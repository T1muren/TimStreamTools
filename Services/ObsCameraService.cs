using System.Globalization;
using System.IO;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TimStreamTools.Models;

namespace TimStreamTools.Services;

public sealed partial class ObsCameraService : IDisposable
{
    private const double MaxCameraLongEdge = 2560;
    private const double MaxCameraShortEdge = 1440;
    private const string BuiltInMaskFilterKind = "mask_filter_v2";
    private const string LegacyShapeFilterKind = "advanced_masks_filter_v2";
    public const string ShapeFilter = "TST · Форма камеры";
    public const string ColorFilter = "TST · Цвет камеры";
    public const string LutFilter = "TST · LUT камеры";
    public const string FrameFilter = "TST · Рамка камеры";
    public const string FrameOverlayPrefix = "TST · Рамка камеры · ";
    public const string ShadowFilter = "TST · Тень камеры";

    private readonly SemaphoreSlim _gate = new(1, 1);
    private ClientWebSocket? _previewSocket;
    public string? LastScreenshotError { get; private set; }

    public async Task<ObsCameraResult> RunIntegrationCheckAsync()
    {
        var sourceName = "TST Camera Check " + Guid.NewGuid().ToString("N")[..8];
        try
        {
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8)))
            using (var socket = await ConnectAsync(timeout.Token))
            {
                var scene = ResponseData(await RequestAsync(socket, "GetCurrentProgramScene", null, timeout.Token))
                    .GetProperty("currentProgramSceneName").GetString() ?? "";
                var create = await RequestAsync(socket, "CreateInput", new
                {
                    sceneName = scene,
                    inputName = sourceName,
                    inputKind = "color_source_v3",
                    inputSettings = new { width = 640, height = 360, color = 0xff4791ffu },
                    sceneItemEnabled = false
                }, timeout.Token);
                EnsureSucceeded(create, "OBS не создал скрытый тестовый источник.");
                await CloseQuietly(socket);
            }

            var initial = await GetStateAsync(sourceName);
            if (!initial.Connected || initial.Design.Shape != "Полный кадр" || Math.Abs(initial.Design.CornerRadius) > .01)
                throw new InvalidOperationException("Камера без фильтра TST должна читаться из OBS как полный кадр без скругления.");

            var apply = await ApplyAsync(sourceName, new CameraDesignOptions
            {
                SourceWidth = 640,
                SourceHeight = 360,
                Shape = "Круг",
                CornerRadius = 50,
                PositionX = 0,
                PositionY = 0,
                ScalePercent = 50,
                FrameEnabled = true,
                FrameColor = "#FF9147",
                FrameGradientEnabled = true,
                FrameGradientAnimated = true,
                FrameGradientColor = "#7A3CFF",
                FrameSize = 6,
                ShadowEnabled = true,
                ShadowSize = 12,
                ShadowDistance = 5,
                Temperature = 18,
                Hue = -12,
                Brightness = 12,
                Contrast = 10,
                Saturation = -8,
                Gamma = 6,
                LutPath = CinematicLutService.EnsurePresets().First(x => !string.IsNullOrWhiteSpace(x.Path)).Path,
                LutAmount = 63
            });
            if (!apply.Success) return apply;

            var beforeLut = await GetStateAsync(sourceName);
            if (!beforeLut.Connected || Math.Abs(beforeLut.Design.ScalePercent - 50) > .5)
                throw new InvalidOperationException($"OBS сохранил неверное увеличение кадра: {beforeLut.Design.ScalePercent:0.##}% вместо 50%.");
            if (Math.Abs(beforeLut.Design.SceneScaleX - 1) > .01 || Math.Abs(beforeLut.Design.SceneScaleY - 1) > .01)
                throw new InvalidOperationException("Внутреннее увеличение кадра изменило внешний размер тестового источника.");
            if (Math.Abs(beforeLut.Design.Temperature - 18) > .5
                || Math.Abs(beforeLut.Design.Hue + 12) > .5
                || Math.Abs(beforeLut.Design.Brightness - 12) > .5
                || Math.Abs(beforeLut.Design.Contrast - 10) > .5
                || Math.Abs(beforeLut.Design.Saturation + 8) > .5
                || Math.Abs(beforeLut.Design.Gamma - 6) > .5)
                throw new InvalidOperationException("OBS сохранил неверные значения коррекции цвета камеры.");
            var appearanceOnly = beforeLut.Design.Copy();
            appearanceOnly.PositionX = 777;
            appearanceOnly.PositionY = -555;
            appearanceOnly.Mirror = !beforeLut.Design.Mirror;
            appearanceOnly.CropHorizontal = 34;
            appearanceOnly.CropVertical = 21;
            appearanceOnly.Shape = "Вертикально 9:16";
            appearanceOnly.HorizontalFramingOffset = 60;
            appearanceOnly.FrameColor = "#38D996";
            appearanceOnly.FrameGradientColor = "#5E7CFF";
            appearanceOnly.FrameSize = 11;
            var appearanceResult = await ApplyAppearanceAsync(sourceName, appearanceOnly);
            if (!appearanceResult.Success) return appearanceResult;
            var afterAppearance = await GetStateAsync(sourceName);
            if (!afterAppearance.Connected
                || Math.Abs(beforeLut.Design.PositionX - afterAppearance.Design.PositionX) > .01
                || Math.Abs(beforeLut.Design.PositionY - afterAppearance.Design.PositionY) > .01
                || Math.Abs(beforeLut.Design.ScalePercent - afterAppearance.Design.ScalePercent) > .01
                || afterAppearance.Design.Shape != "Вертикально 9:16"
                || Math.Abs(appearanceOnly.CropHorizontal - afterAppearance.Design.CropHorizontal) > .5
                || Math.Abs(appearanceOnly.CropVertical - afterAppearance.Design.CropVertical) > .5
                || Math.Abs(appearanceOnly.HorizontalFramingOffset - afterAppearance.Design.HorizontalFramingOffset) > 1
                || beforeLut.Design.Mirror != afterAppearance.Design.Mirror)
                throw new InvalidOperationException("Обрезка камеры не применилась либо изменила положение, размер или отражение в OBS.");
            var presetPath = CinematicLutService.EnsurePresets().First(x => !string.IsNullOrWhiteSpace(x.Path)).Path;
            var lutOnly = await ApplyLutAsync(sourceName, presetPath, 37);
            if (!lutOnly.Success) return lutOnly;
            var afterLut = await GetStateAsync(sourceName);
            if (!beforeLut.Connected || !afterLut.Connected
                || Math.Abs(beforeLut.Design.PositionX - afterLut.Design.PositionX) > .01
                || Math.Abs(beforeLut.Design.PositionY - afterLut.Design.PositionY) > .01
                || Math.Abs(beforeLut.Design.ScalePercent - afterLut.Design.ScalePercent) > .01
                || Math.Abs(beforeLut.Design.CropHorizontal - afterLut.Design.CropHorizontal) > .01
                || Math.Abs(beforeLut.Design.CropVertical - afterLut.Design.CropVertical) > .01
                || beforeLut.Design.Mirror != afterLut.Design.Mirror)
                throw new InvalidOperationException("Смена LUT изменила положение, размер или обрезку камеры.");
            var restoreLut = await ApplyLutAsync(sourceName, presetPath, 63);
            if (!restoreLut.Success) return restoreLut;

            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8)))
            using (var socket = await ConnectAsync(timeout.Token))
            {
                var list = await RequestAsync(socket, "GetSourceFilterList", new { sourceName }, timeout.Token);
                EnsureSucceeded(list, "Не удалось проверить созданные фильтры.");
                var names = ResponseData(list).GetProperty("filters").EnumerateArray().Select(x => x.GetProperty("filterName").GetString()).ToHashSet();
                foreach (var required in new[] { ShapeFilter, ColorFilter, LutFilter })
                    if (!names.Contains(required)) throw new InvalidOperationException($"После применения отсутствует фильтр «{required}».");
                var lut = ResponseData(list).GetProperty("filters").EnumerateArray().First(x => x.GetProperty("filterName").GetString() == LutFilter);
                var amount = Number(lut.GetProperty("filterSettings"), "clut_amount", -1);
                if (Math.Abs(amount - .63) > .02) throw new InvalidOperationException("OBS не сохранил интенсивность LUT.");
                var frameInput = await RequestAsync(socket, "GetInputSettings", new { inputName = FrameOverlaySourceName(sourceName) }, timeout.Token);
                EnsureSucceeded(frameInput, "OBS не сохранил штатный слой рамки камеры.");
                var frameInputSettings = ResponseData(frameInput).GetProperty("inputSettings");
                if (Text(frameInputSettings, "tst_frame_color") != "#38D996"
                    || Text(frameInputSettings, "tst_frame_gradient_color") != "#5E7CFF"
                    || Number(frameInputSettings, "tst_frame_gradient_enabled", 0) != 1
                    || Number(frameInputSettings, "tst_frame_gradient_animated", 0) != 1
                    || Math.Abs(Number(frameInputSettings, "tst_frame_size", -1) - 11) > .01
                    || Number(frameInputSettings, "tst_shadow_enabled", 0) != 1
                    || Math.Abs(Number(frameInputSettings, "tst_shadow_size", -1) - 12) > .01
                    || Math.Abs(Number(frameInputSettings, "tst_shadow_distance", -1) - 5) > .01
                    || (string.IsNullOrWhiteSpace(Text(frameInputSettings, "file"))
                        && string.IsNullOrWhiteSpace(Text(frameInputSettings, "local_file"))))
                    throw new InvalidOperationException("OBS сохранил неверные настройки штатного слоя рамки и тени камеры.");
                EnsureSucceeded(await RequestAsync(socket, "SetSourceFilterIndex", new { sourceName, filterName = LutFilter, filterIndex = 0 }, timeout.Token), "OBS не переместил LUT в списке фильтров.");
                var reordered = await RequestAsync(socket, "GetSourceFilterList", new { sourceName }, timeout.Token);
                var lutAfterMove = ResponseData(reordered).GetProperty("filters").EnumerateArray().First(x => x.GetProperty("filterName").GetString() == LutFilter);
                if (lutAfterMove.GetProperty("filterIndex").GetInt32() != 0) throw new InvalidOperationException("Порядок фильтров OBS не изменился.");
                await CloseQuietly(socket);
            }

            var reset = await ApplyAsync(sourceName, new CameraDesignOptions
            {
                SourceWidth = 640,
                SourceHeight = 360,
                Shape = "Полный кадр",
                CornerRadius = 0,
                PositionX = 0,
                PositionY = 0,
                ScalePercent = 0
            });
            if (!reset.Success) return reset;

            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8)))
            using (var socket = await ConnectAsync(timeout.Token))
            {
                var list = await RequestAsync(socket, "GetSourceFilterList", new { sourceName }, timeout.Token);
                EnsureSucceeded(list, "Не удалось проверить сброс фильтров.");
                var remaining = ResponseData(list).GetProperty("filters").EnumerateArray()
                    .Select(x => x.GetProperty("filterName").GetString())
                    .Where(x => x is ShapeFilter or ColorFilter or LutFilter or FrameFilter or ShadowFilter)
                    .ToArray();
                if (remaining.Length > 0) throw new InvalidOperationException("Общий сброс оставил фильтры: " + string.Join(", ", remaining));
                EnsureSucceeded(await RequestAsync(socket, "RemoveInput", new { inputName = sourceName }, timeout.Token), "Не удалось убрать тестовый источник.");
                await RemoveFrameOverlayIfPresentAsync(socket, sourceName, timeout.Token);
                var inputList = await RequestAsync(socket, "GetInputList", null, timeout.Token);
                if (RequestSucceeded(inputList) && ResponseData(inputList).GetProperty("inputs").EnumerateArray()
                    .Any(x => string.Equals(x.GetProperty("inputName").GetString(), FrameOverlaySourceName(sourceName), StringComparison.Ordinal)))
                    throw new InvalidOperationException("Общий сброс оставил служебный слой рамки.");
                await CloseQuietly(socket);
            }
            return new(true, "Форма, цвет, LUT и штатный слой рамки с тенью проверены через OBS WebSocket; изменение оформления не меняет transform камеры; тестовые источники удалены.");
        }
        catch (Exception ex)
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
                using var socket = await ConnectAsync(timeout.Token);
                await RequestAsync(socket, "RemoveInput", new { inputName = sourceName }, timeout.Token);
                await RemoveFrameOverlayIfPresentAsync(socket, sourceName, timeout.Token);
                await CloseQuietly(socket);
            }
            catch { }
            return new(false, ex.GetBaseException().Message);
        }
    }

    public async Task<ObsCameraInventory> GetInventoryAsync()
    {
        await _gate.WaitAsync();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            using var socket = await ConnectAsync(timeout.Token);
            var scene = ResponseData(await RequestAsync(socket, "GetCurrentProgramScene", null, timeout.Token))
                .GetProperty("currentProgramSceneName").GetString() ?? "";
            var inputList = ResponseData(await RequestAsync(socket, "GetInputList", null, timeout.Token));
            var sourceCandidates = inputList.GetProperty("inputs").EnumerateArray()
                .Where(x => string.Equals(x.GetProperty("inputKind").GetString(), "dshow_input", StringComparison.OrdinalIgnoreCase))
                .Select(x => new ObsCameraSource(x.GetProperty("inputName").GetString() ?? "Камера", x.GetProperty("inputKind").GetString() ?? "dshow_input"))
                .ToList();
            var sources = new List<ObsCameraSource>();
            foreach (var source in sourceCandidates)
            {
                var active = false;
                try
                {
                    var activeResponse = await RequestAsync(socket, "GetInputActiveState", new { inputName = source.Name }, timeout.Token);
                    active = RequestSucceeded(activeResponse) && ResponseData(activeResponse).TryGetProperty("videoActive", out var value) && value.GetBoolean();
                }
                catch { }
                sources.Add(source with { Active = active });
            }
            sources = sources.OrderByDescending(x => x.Active).ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

            var devices = new List<ObsCameraDevice>();
            try
            {
                var response = await RequestAsync(socket, "GetInputPropertiesListPropertyItems", new
                {
                    inputKind = "dshow_input",
                    propertyName = "video_device_id"
                }, timeout.Token);
                if (RequestSucceeded(response))
                {
                    AppendDevices(devices, ResponseData(response));
                }
                if (devices.Count == 0 && sources.Count > 0)
                {
                    response = await RequestAsync(socket, "GetInputPropertiesListPropertyItems", new
                    {
                        inputName = sources[0].Name,
                        propertyName = "video_device_id"
                    }, timeout.Token);
                    if (RequestSucceeded(response)) AppendDevices(devices, ResponseData(response));
                }
            }
            catch { }

            await CloseQuietly(socket);
            return new ObsCameraInventory(true, scene, sources, devices);
        }
        catch (Exception ex)
        {
            return new ObsCameraInventory(false, "", [], [], ex.GetBaseException().Message);
        }
        finally { _gate.Release(); }
    }

    public async Task<ObsCameraResult> CreateCameraAsync(string sourceName, ObsCameraDevice device)
    {
        if (string.IsNullOrWhiteSpace(sourceName)) return new(false, "Введите название камеры.");
        await _gate.WaitAsync();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(7));
            using var socket = await ConnectAsync(timeout.Token);
            var scene = ResponseData(await RequestAsync(socket, "GetCurrentProgramScene", null, timeout.Token))
                .GetProperty("currentProgramSceneName").GetString() ?? "";
            var response = await RequestAsync(socket, "CreateInput", new
            {
                sceneName = scene,
                inputName = sourceName.Trim(),
                inputKind = "dshow_input",
                inputSettings = new Dictionary<string, object?> { ["video_device_id"] = device.Id },
                sceneItemEnabled = true
            }, timeout.Token);
            if (!RequestSucceeded(response)) return new(false, RequestError(response, "OBS не добавил камеру."));
            await CloseQuietly(socket);
            return new(true, $"Камера «{sourceName.Trim()}» добавлена в сцену «{scene}».", sourceName.Trim());
        }
        catch (Exception ex) { return new(false, ex.GetBaseException().Message); }
        finally { _gate.Release(); }
    }

    public async Task<ObsCameraState> GetStateAsync(string sourceName, bool includeScreenshot = false)
    {
        await _gate.WaitAsync();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(7));
            using var socket = await ConnectAsync(timeout.Token);
            var scene = ResponseData(await RequestAsync(socket, "GetCurrentProgramScene", null, timeout.Token))
                .GetProperty("currentProgramSceneName").GetString() ?? "";
            var item = await GetSceneItemIdAsync(socket, scene, sourceName, timeout.Token);
            var transformResponse = await RequestAsync(socket, "GetSceneItemTransform", new { sceneName = scene, sceneItemId = item }, timeout.Token);
            EnsureSucceeded(transformResponse, "Не удалось прочитать положение камеры.");
            var transform = ResponseData(transformResponse).GetProperty("sceneItemTransform");
            var width = Number(transform, "sourceWidth", 1920);
            var height = Number(transform, "sourceHeight", 1080);
            if (width < 2 || height < 2)
            {
                var settingsResponse = await RequestAsync(socket, "GetInputSettings", new { inputName = sourceName }, timeout.Token);
                if (RequestSucceeded(settingsResponse))
                {
                    var settings = ResponseData(settingsResponse).GetProperty("inputSettings");
                    width = Number(settings, "width", 1920);
                    height = Number(settings, "height", 1080);
                    var resolution = Text(settings, "resolution");
                    var parts = resolution.Split('x', '×');
                    if (parts.Length == 2 && double.TryParse(parts[0], out var rw) && double.TryParse(parts[1], out var rh)) { width = rw; height = rh; }
                }
                if (width < 2) width = 1920;
                if (height < 2) height = 1080;
            }
            if (!IsSupportedCameraResolution(width, height))
                return new(false, scene, new CameraDesignOptions(), null,
                    $"Разрешение камеры {width:0} × {height:0} выше безопасного предела 2560 × 1440. 4K отключено — выберите в OBS разрешение 2K или ниже.");
            var scaleX = Number(transform, "scaleX", 1);
            var cropLeft = Number(transform, "cropLeft", 0);
            var cropRight = Number(transform, "cropRight", 0);
            var cropTop = Number(transform, "cropTop", 0);
            var cropBottom = Number(transform, "cropBottom", 0);
            var visibleWidth = Math.Max(1, width - cropLeft - cropRight);
            var visibleHeight = Math.Max(1, height - cropTop - cropBottom);
            var visibleAspect = visibleWidth / visibleHeight;
            var vertical = Math.Abs(visibleAspect - 9d / 16) < .03;
            var square = Math.Abs(visibleAspect - 1) < .03;
            var horizontalCrop = width <= 0 ? 0 : (cropLeft + cropRight) / width * 100;
            var verticalCrop = height <= 0 ? 0 : (cropTop + cropBottom) / height * 100;
            var design = new CameraDesignOptions
            {
                Shape = vertical ? "Вертикально 9:16" : square ? "Квадрат 1:1" : "Полный кадр",
                CornerRadius = 0,
                SourceWidth = width,
                SourceHeight = height,
                PositionX = Number(transform, "positionX", 0),
                PositionY = Number(transform, "positionY", 0),
                ScalePercent = 0,
                SceneScaleX = Math.Abs(scaleX),
                SceneScaleY = Math.Abs(Number(transform, "scaleY", scaleX)),
                Mirror = scaleX < 0,
                CropHorizontal = horizontalCrop,
                CropVertical = verticalCrop
            };
            await ReadManagedFiltersAsync(socket, sourceName, design, timeout.Token);
            await ReadManagedFrameOverlayAsync(socket, sourceName, design, timeout.Token);
            var storedZoom = 1 + Math.Clamp(design.ScalePercent, 0, 250) / 100d;
            design.SceneScaleX = Math.Max(.0001, design.SceneScaleX / storedZoom);
            design.SceneScaleY = Math.Max(.0001, design.SceneScaleY / storedZoom);
            var framingTarget = design.Shape switch
            {
                "Вертикально 9:16" => 9d / 16,
                "Квадрат 1:1" or "Круг" => 1d,
                _ => 0
            };
            if (framingTarget > 0 && design.CornerRadius <= .01)
            {
                var baseVisibleWidth = Math.Min(width, height * framingTarget);
                var baseVisibleHeight = Math.Min(height, width / framingTarget);
                var automaticHorizontalCrop = Math.Max(0, width - baseVisibleWidth);
                design.CropHorizontal = baseVisibleWidth <= 0 ? 0 : Math.Clamp((baseVisibleWidth - visibleWidth) / baseVisibleWidth * 100, 0, 90);
                design.CropVertical = baseVisibleHeight <= 0 ? 0 : Math.Clamp((baseVisibleHeight - visibleHeight) / baseVisibleHeight * 100, 0, 90);
                if (automaticHorizontalCrop > .5)
                    design.HorizontalFramingOffset = Math.Clamp((cropLeft - cropRight) / automaticHorizontalCrop * 100, -100, 100);
            }
            await CloseQuietly(socket);
            // Do not call GetSourceScreenshot for DirectShow cameras. Some camera
            // drivers and OBS filter combinations can become unstable while OBS
            // renders and encodes a source frame outside the normal output path.
            // The editor intentionally reads settings only.
            return new(true, scene, design, null);
        }
        catch (Exception ex)
        {
            return new(false, "", new CameraDesignOptions(), null, ex.GetBaseException().Message);
        }
        finally { _gate.Release(); }
    }

    public async Task<ObsFilterInventory> GetFiltersAsync(string sourceName)
    {
        await _gate.WaitAsync();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var socket = await ConnectAsync(timeout.Token);
            var response = await RequestAsync(socket, "GetSourceFilterList", new { sourceName }, timeout.Token);
            EnsureSucceeded(response, "OBS не вернул список фильтров камеры.");
            var filters = ResponseData(response).GetProperty("filters").EnumerateArray()
                .Select((filter, fallbackIndex) => new ObsFilterInfo(
                    filter.GetProperty("filterName").GetString() ?? "Фильтр",
                    filter.TryGetProperty("filterKind", out var kind) ? kind.GetString() ?? "" : "",
                    filter.TryGetProperty("filterIndex", out var index) && index.TryGetInt32(out var value) ? value : fallbackIndex))
                .OrderBy(x => x.Index)
                .ToList();
            await CloseQuietly(socket);
            return new(true, filters);
        }
        catch (Exception ex) { return new(false, [], ex.GetBaseException().Message); }
        finally { _gate.Release(); }
    }

    public async Task<ObsCameraPreviewResult> GetPreviewAsync(string sourceName)
    {
        await _gate.WaitAsync();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            using var socket = await ConnectAsync(timeout.Token);
            var resolution = await GetInputResolutionAsync(socket, sourceName, timeout.Token);
            if (resolution is { } size && !IsSupportedCameraResolution(size.Width, size.Height))
            {
                await CloseQuietly(socket);
                return new(false, null,
                    $"Снимок заблокирован: камера работает в {size.Width:0} × {size.Height:0}. 4K отключено — установите в OBS 2560 × 1440 или ниже.");
            }
            var sourceUuid = await FindSourceUuidAsync(socket, sourceName, timeout.Token);
            // A single explicitly requested 320x180 JPEG keeps the encoded result
            // small for supported cameras up to 2K. There is no timer
            // and the request is made only after an explicit button click. Do not
            // preflight with GetInputActiveState: older obs-websocket builds reject
            // that request type even though GetSourceScreenshot is supported.
            var requestData = new Dictionary<string, object?>
            {
                ["imageFormat"] = "jpg",
                ["imageWidth"] = 320,
                ["imageHeight"] = 180,
                ["imageCompressionQuality"] = 35
            };
            if (!string.IsNullOrWhiteSpace(sourceUuid)) requestData["sourceUuid"] = sourceUuid;
            else requestData["sourceName"] = sourceName;
            var response = await RequestAsync(socket, "GetSourceScreenshot", requestData, timeout.Token);
            EnsureSucceeded(response, "OBS не создал уменьшенный кадр камеры.");
            var dataUrl = Text(ResponseData(response), "imageData");
            if (string.IsNullOrWhiteSpace(dataUrl) || dataUrl.Length > 750_000)
                return new(false, null, "OBS вернул слишком большой или пустой кадр. Предпросмотр отменён ради безопасности.");
            await CloseQuietly(socket);
            return new(true, dataUrl, "Кадр 320 × 180 получен один раз. Фоновый захват выключен.");
        }
        catch (OperationCanceledException)
        {
            return new(false, null, "OBS не ответил за 4 секунды. Запрос кадра остановлен.");
        }
        catch (Exception ex)
        {
            return new(false, null, ex.GetBaseException().Message);
        }
        finally { _gate.Release(); }
    }

    public async Task<string?> GetScreenshotAsync(string sourceName)
    {
        if (!await _gate.WaitAsync(TimeSpan.FromMilliseconds(250)))
        {
            LastScreenshotError = "предыдущий запрос OBS ещё выполняется";
            return null;
        }
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            if (_previewSocket is null || _previewSocket.State != WebSocketState.Open)
            {
                _previewSocket?.Dispose();
                _previewSocket = await ConnectAsync(timeout.Token);
            }
            var response = await RequestAsync(_previewSocket, "GetSourceScreenshot", new
            {
                sourceName,
                imageFormat = "jpg",
                imageWidth = 640,
                imageCompressionQuality = 65
            }, timeout.Token);
            var shot = RequestSucceeded(response) ? Text(ResponseData(response), "imageData") : null;
            LastScreenshotError = string.IsNullOrWhiteSpace(shot) ? "OBS не вернул изображение выбранного источника" : null;
            return shot;
        }
        catch (Exception ex)
        {
            LastScreenshotError = ex.GetBaseException().Message;
            _previewSocket?.Dispose();
            _previewSocket = null;
            return null;
        }
        finally { _gate.Release(); }
    }

    private static async Task<string?> FindSourceUuidAsync(ClientWebSocket socket, string sourceName, CancellationToken token)
    {
        // OBS 32 can keep a source outside the Main canvas. Looking it up by
        // UUID avoids canvas/name resolution entirely and also disambiguates
        // equal source names. Older OBS builds omit inputUuid, so name remains
        // a backwards-compatible fallback.
        var inputList = await RequestAsync(socket, "GetInputList", null, token);
        if (!RequestSucceeded(inputList)) return null;
        var inputsData = ResponseData(inputList);
        if (!inputsData.TryGetProperty("inputs", out var inputs) || inputs.ValueKind != JsonValueKind.Array) return null;
        foreach (var input in inputs.EnumerateArray())
            if (string.Equals(Text(input, "inputName"), sourceName, StringComparison.Ordinal))
            {
                var inputUuid = Text(input, "inputUuid");
                if (!string.IsNullOrWhiteSpace(inputUuid)) return inputUuid;
                return null;
            }
        return null;
    }

    private static async Task<(double Width, double Height)?> GetInputResolutionAsync(ClientWebSocket socket, string sourceName, CancellationToken token)
    {
        var response = await RequestAsync(socket, "GetInputSettings", new { inputName = sourceName }, token);
        if (!RequestSucceeded(response)) return null;
        var settings = ResponseData(response).GetProperty("inputSettings");
        var width = Number(settings, "width", 0);
        var height = Number(settings, "height", 0);
        var resolution = Text(settings, "resolution");
        var parts = resolution.Split('x', '×');
        if (parts.Length == 2
            && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedWidth)
            && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedHeight))
        {
            width = parsedWidth;
            height = parsedHeight;
        }
        return width >= 2 && height >= 2 ? (width, height) : null;
    }

    private static bool IsSupportedCameraResolution(double width, double height) =>
        double.IsFinite(width) && double.IsFinite(height)
        && width >= 2 && height >= 2
        && Math.Max(width, height) <= MaxCameraLongEdge
        && Math.Min(width, height) <= MaxCameraShortEdge;

    public async Task<ObsCameraResult> ApplyLutAsync(string sourceName, string lutPath, double amount)
    {
        await _gate.WaitAsync();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            using var socket = await ConnectAsync(timeout.Token);
            var kindsResponse = await RequestAsync(socket, "GetSourceFilterKindList", null, timeout.Token);
            EnsureSucceeded(kindsResponse, "OBS не вернул список доступных фильтров.");
            var supportedKinds = ResponseData(kindsResponse).GetProperty("sourceFilterKinds").EnumerateArray()
                .Select(x => x.GetString() ?? "").Where(x => !string.IsNullOrWhiteSpace(x))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var listResponse = await RequestAsync(socket, "GetSourceFilterList", new { sourceName }, timeout.Token);
            EnsureSucceeded(listResponse, "Не удалось прочитать фильтры камеры.");
            var currentFilters = ResponseData(listResponse).GetProperty("filters").EnumerateArray()
                .Where(x => x.TryGetProperty("filterName", out _) && x.TryGetProperty("filterKind", out _))
                .ToDictionary(x => x.GetProperty("filterName").GetString() ?? "", x => x.GetProperty("filterKind").GetString() ?? "", StringComparer.Ordinal);
            var enabled = !string.IsNullOrWhiteSpace(lutPath) && File.Exists(lutPath);
            ValidateFilterChange(currentFilters, supportedKinds, LutFilter, "clut_filter", enabled);
            await UpsertValidatedFilterAsync(socket, currentFilters, sourceName, LutFilter, "clut_filter",
                new Dictionary<string, object?> { ["image_path"] = lutPath, ["clut_amount"] = Math.Clamp(amount, 0, 100) / 100d }, enabled, timeout.Token);
            await CloseQuietly(socket);
            return new(true, string.IsNullOrWhiteSpace(lutPath) ? "LUT убран." : $"LUT применён с интенсивностью {amount:0}%.");
        }
        catch (Exception ex) { return new(false, ex.GetBaseException().Message); }
        finally { _gate.Release(); }
    }

    public async Task<ObsCameraResult> ApplyColorCorrectionAsync(
        string sourceName,
        double temperature,
        double hue,
        double brightness,
        double contrast,
        double saturation,
        double gamma)
    {
        await _gate.WaitAsync();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            using var socket = await ConnectAsync(timeout.Token);
            var kindsResponse = await RequestAsync(socket, "GetSourceFilterKindList", null, timeout.Token);
            EnsureSucceeded(kindsResponse, "OBS не вернул список доступных фильтров.");
            var supportedKinds = ResponseData(kindsResponse).GetProperty("sourceFilterKinds").EnumerateArray()
                .Select(x => x.GetString() ?? "")
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var listResponse = await RequestAsync(socket, "GetSourceFilterList", new { sourceName }, timeout.Token);
            EnsureSucceeded(listResponse, "Не удалось прочитать фильтры камеры.");
            var currentFilters = ResponseData(listResponse).GetProperty("filters").EnumerateArray()
                .Where(x => x.TryGetProperty("filterName", out _) && x.TryGetProperty("filterKind", out _))
                .ToDictionary(
                    x => x.GetProperty("filterName").GetString() ?? "",
                    x => x.GetProperty("filterKind").GetString() ?? "",
                    StringComparer.Ordinal);
            var enabled = new[] { temperature, hue, brightness, contrast, saturation, gamma }.Any(v => Math.Abs(v) > .01);
            ValidateFilterChange(currentFilters, supportedKinds, ColorFilter, "color_filter_v2", enabled);
            await UpsertValidatedFilterAsync(socket, currentFilters, sourceName, ColorFilter, "color_filter_v2",
                new Dictionary<string, object?>
                {
                    ["brightness"] = Math.Clamp(brightness, -100, 100) / 400,
                    ["contrast"] = Math.Clamp(contrast, -100, 100) / 100,
                    ["saturation"] = Math.Clamp(saturation, -100, 100) / 100,
                    ["gamma"] = Math.Clamp(gamma, -100, 100) / 100,
                    ["hue_shift"] = Math.Clamp(hue, -180, 180),
                    ["opacity"] = 1.0,
                    ["color_multiply"] = TemperatureColor(temperature),
                    ["color_add"] = 0u,
                    ["tst_temperature"] = Math.Clamp(temperature, -100, 100)
                }, enabled, timeout.Token);
            await CloseQuietly(socket);
            return new(true, enabled ? "Цветокоррекция применена." : "Цветокоррекция сброшена.");
        }
        catch (Exception ex) { return new(false, ex.GetBaseException().Message); }
        finally { _gate.Release(); }
    }

    public async Task<ObsCameraResult> MoveFilterAsync(string sourceName, string filterName, int direction)
    {
        await _gate.WaitAsync();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var socket = await ConnectAsync(timeout.Token);
            var listResponse = await RequestAsync(socket, "GetSourceFilterList", new { sourceName }, timeout.Token);
            EnsureSucceeded(listResponse, "OBS не вернул список фильтров камеры.");
            var filters = ResponseData(listResponse).GetProperty("filters").EnumerateArray()
                .Select((filter, fallbackIndex) => new ObsFilterInfo(
                    filter.GetProperty("filterName").GetString() ?? "Фильтр",
                    filter.TryGetProperty("filterKind", out var kind) ? kind.GetString() ?? "" : "",
                    filter.TryGetProperty("filterIndex", out var index) && index.TryGetInt32(out var value) ? value : fallbackIndex))
                .OrderBy(x => x.Index).ToList();
            var selected = filters.FirstOrDefault(x => x.Name == filterName);
            if (selected is null) return new(false, $"Фильтр «{filterName}» не найден в OBS.");
            var targetIndex = Math.Clamp(selected.Index + Math.Sign(direction), 0, Math.Max(0, filters.Count - 1));
            if (targetIndex == selected.Index) return new(true, "Фильтр уже находится у края списка.");
            var response = await RequestAsync(socket, "SetSourceFilterIndex", new { sourceName, filterName, filterIndex = targetIndex }, timeout.Token);
            EnsureSucceeded(response, $"OBS не переместил фильтр «{filterName}».");
            await CloseQuietly(socket);
            return new(true, $"Фильтр «{filterName}» перемещён.");
        }
        catch (Exception ex) { return new(false, ex.GetBaseException().Message); }
        finally { _gate.Release(); }
    }

    public async Task<ObsCameraResult> RestoreFilterOrderAsync(string sourceName, IReadOnlyList<string> original)
    {
        await _gate.WaitAsync();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var socket = await ConnectAsync(timeout.Token);
            var response = await RequestAsync(socket, "GetSourceFilterList", new { sourceName }, timeout.Token);
            EnsureSucceeded(response, "OBS не вернул список фильтров камеры.");
            var current = ResponseData(response).GetProperty("filters").EnumerateArray()
                .OrderBy(filter => filter.TryGetProperty("filterIndex", out var index) ? index.GetInt32() : 0)
                .Select(filter => filter.GetProperty("filterName").GetString() ?? "").ToList();
            var target = CameraFilterOrder.Restore(current, original);
            for (var index = 0; index < target.Count; index++)
            {
                if (current[index] == target[index]) continue;
                var filterName = target[index];
                EnsureSucceeded(await RequestAsync(socket, "SetSourceFilterIndex", new { sourceName, filterName, filterIndex = index }, timeout.Token), "Не удалось восстановить порядок фильтров.");
                current.Remove(filterName); current.Insert(index, filterName);
            }
            await CloseQuietly(socket);
            return new(true, "Порядок фильтров восстановлен.");
        }
        catch (Exception ex) { return new(false, ex.GetBaseException().Message); }
        finally { _gate.Release(); }
    }

    public void Dispose()
    {
        _previewSocket?.Dispose();
        _previewSocket = null;
    }

    public Task<ObsCameraResult> ApplyAsync(string sourceName, CameraDesignOptions design, string? sceneName = null) =>
        ApplyCoreAsync(sourceName, design, true, sceneName);

    public Task<ObsCameraResult> ApplyAppearanceAsync(string sourceName, CameraDesignOptions design, string? sceneName = null) =>
        ApplyCoreAsync(sourceName, design, false, sceneName);

    public async Task<ObsCameraResult> RestoreVisibleCropAsync(string sourceName, string? sceneName = null)
    {
        await _gate.WaitAsync();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            using var socket = await ConnectAsync(timeout.Token);
            var scene = string.IsNullOrWhiteSpace(sceneName)
                ? ResponseData(await RequestAsync(socket, "GetCurrentProgramScene", null, timeout.Token)).GetProperty("currentProgramSceneName").GetString() ?? ""
                : sceneName;
            var item = await GetSceneItemIdAsync(socket, scene, sourceName, timeout.Token);
            var filters = await RequestAsync(socket, "GetSourceFilterList", new { sourceName }, timeout.Token);
            if (RequestSucceeded(filters))
            {
                var hasManagedShape = ResponseData(filters).GetProperty("filters").EnumerateArray()
                    .Any(filter => string.Equals(
                        filter.TryGetProperty("filterName", out var name) ? name.GetString() : null,
                        ShapeFilter,
                        StringComparison.Ordinal));
                if (hasManagedShape)
                    EnsureSucceeded(
                        await RequestAsync(socket, "RemoveSourceFilter", new { sourceName, filterName = ShapeFilter }, timeout.Token),
                        "OBS не убрал маску формы камеры.");
            }
            var response = await RequestAsync(socket, "SetSceneItemTransform", new
            {
                sceneName = scene,
                sceneItemId = item,
                sceneItemTransform = new { cropLeft = 0, cropRight = 0, cropTop = 0, cropBottom = 0 }
            }, timeout.Token);
            EnsureSucceeded(response, "OBS не вернул полный кадр камеры.");
            await RemoveFrameOverlayIfPresentAsync(socket, sourceName, timeout.Token);
            await CloseQuietly(socket);
            return new(true, $"Полный кадр камеры «{sourceName}» возвращён без изменения позиции и масштаба. Служебный слой рамки и тени убран; при необходимости примените оформление заново.");
        }
        catch (Exception ex) { return new(false, ex.GetBaseException().Message); }
        finally { _gate.Release(); }
    }

    private async Task<ObsCameraResult> ApplyCoreAsync(string sourceName, CameraDesignOptions design, bool applySceneTransform, string? sceneName)
    {
        await _gate.WaitAsync();
        try
        {
            if (!IsSupportedCameraResolution(design.SourceWidth, design.SourceHeight))
                return new(false, "Разрешение камеры выше безопасного предела 2560 × 1440. 4K отключено, оформление не применено.");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var socket = await ConnectAsync(timeout.Token);
            var scene = string.IsNullOrWhiteSpace(sceneName)
                ? ResponseData(await RequestAsync(socket, "GetCurrentProgramScene", null, timeout.Token)).GetProperty("currentProgramSceneName").GetString() ?? ""
                : sceneName;
            var (left, right, top, bottom) = CameraCropCalculator.CalculateWithContentZoom(design);

            var kindsResponse = await RequestAsync(socket, "GetSourceFilterKindList", null, timeout.Token);
            EnsureSucceeded(kindsResponse, "OBS не вернул список доступных фильтров.");
            var supportedKinds = ResponseData(kindsResponse).GetProperty("sourceFilterKinds").EnumerateArray()
                .Select(x => x.GetString() ?? "")
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var inputKindsResponse = await RequestAsync(socket, "GetInputKindList", new { unversioned = true }, timeout.Token);
            EnsureSucceeded(inputKindsResponse, "OBS не вернул список доступных источников.");
            var supportedInputKinds = ResponseData(inputKindsResponse).GetProperty("inputKinds").EnumerateArray()
                .Select(x => x.GetString() ?? "")
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var decorationKind = design.FrameGradientEnabled && design.FrameGradientAnimated ? "browser_source" : "image_source";
            if ((design.FrameEnabled || design.ShadowEnabled) && !supportedInputKinds.Contains(decorationKind))
                throw new InvalidOperationException(decorationKind == "browser_source"
                    ? "OBS не поддерживает Browser Source, необходимый для анимированного градиента. Установите компонент OBS Browser или выключите анимацию; камера оставлена без изменений."
                    : "OBS не поддерживает штатный источник изображения для рамки и тени; камера оставлена без изменений.");
            var filterListResponse = await RequestAsync(socket, "GetSourceFilterList", new { sourceName }, timeout.Token);
            EnsureSucceeded(filterListResponse, "Не удалось прочитать фильтры камеры.");
            var currentFilters = ResponseData(filterListResponse).GetProperty("filters").EnumerateArray()
                .Where(x => x.TryGetProperty("filterName", out _) && x.TryGetProperty("filterKind", out _))
                .ToDictionary(
                    x => x.GetProperty("filterName").GetString() ?? "",
                    x => x.GetProperty("filterKind").GetString() ?? "",
                    StringComparer.Ordinal);
            var visibleWidth = Math.Max(2, design.SourceWidth - left - right);
            var visibleHeight = Math.Max(2, design.SourceHeight - top - bottom);
            var circle = design.Shape == "Круг";
            var needsMask = circle || design.CornerRadius > 0.1 || design.ScalePercent > .1;
            var replaceLegacyShapeFilter = currentFilters.TryGetValue(ShapeFilter, out var currentShapeKind)
                && string.Equals(currentShapeKind, LegacyShapeFilterKind, StringComparison.OrdinalIgnoreCase);
            if (!replaceLegacyShapeFilter)
                ValidateFilterChange(currentFilters, supportedKinds, ShapeFilter, BuiltInMaskFilterKind, needsMask);
            else if (needsMask && !supportedKinds.Contains(BuiltInMaskFilterKind))
                throw new InvalidOperationException("OBS не поддерживает штатный фильтр маски изображения. Обновите OBS; камера оставлена без изменений.");

            var colorSettings = new Dictionary<string, object?>
            {
                ["brightness"] = Math.Clamp(design.Brightness, -100, 100) / 400,
                ["contrast"] = design.Contrast / 100,
                ["saturation"] = design.Saturation / 100,
                ["gamma"] = design.Gamma / 100,
                ["hue_shift"] = Math.Clamp(design.Hue, -180, 180),
                ["opacity"] = 1.0,
                ["color_multiply"] = TemperatureColor(design.Temperature),
                ["color_add"] = 0u,
                ["tst_temperature"] = Math.Clamp(design.Temperature, -100, 100)
            };
            var hasColor = new[] { design.Temperature, design.Hue, design.Brightness, design.Contrast, design.Saturation, design.Gamma }.Any(v => Math.Abs(v) > .01);
            ValidateFilterChange(currentFilters, supportedKinds, ColorFilter, "color_filter_v2", hasColor);

            var lutEnabled = !string.IsNullOrWhiteSpace(design.LutPath) && File.Exists(design.LutPath);
            ValidateFilterChange(currentFilters, supportedKinds, LutFilter, "clut_filter", lutEnabled);

            // Only after every requested filter has passed compatibility checks do
            // we send mutations to OBS. This avoids half-applied filter chains and
            // never sends settings to a same-named filter of another plugin kind.
            var maskSettings = new Dictionary<string, object?>();
            if (needsMask)
            {
                var maskPath = CameraMaskService.GetOrCreateMask(design, left, top, visibleWidth, visibleHeight);
                maskSettings = new Dictionary<string, object?>
                {
                    ["type"] = "mask_alpha_filter.effect",
                    ["image_path"] = maskPath,
                    ["color"] = 0xFFFFFFu,
                    ["opacity"] = 1.0,
                    ["stretch"] = true,
                    ["tst_shape"] = design.Shape,
                    ["tst_corner_radius"] = design.CornerRadius,
                    ["tst_crop_horizontal"] = design.CropHorizontal,
                    ["tst_crop_vertical"] = design.CropVertical,
                    ["tst_framing_offset"] = design.HorizontalFramingOffset,
                    ["tst_content_zoom"] = Math.Clamp(design.ScalePercent, 0, 250)
                };
            }
            if (replaceLegacyShapeFilter)
            {
                EnsureSucceeded(
                    await RequestAsync(socket, "RemoveSourceFilter", new { sourceName, filterName = ShapeFilter }, timeout.Token),
                    "OBS не убрал старую маску формы камеры.");
                currentFilters.Remove(ShapeFilter);
            }
            if (currentFilters.ContainsKey(FrameFilter))
            {
                EnsureSucceeded(
                    await RequestAsync(socket, "RemoveSourceFilter", new { sourceName, filterName = FrameFilter }, timeout.Token),
                    "OBS не убрал старый внешний фильтр рамки камеры.");
                currentFilters.Remove(FrameFilter);
            }
            if (currentFilters.ContainsKey(ShadowFilter))
            {
                EnsureSucceeded(
                    await RequestAsync(socket, "RemoveSourceFilter", new { sourceName, filterName = ShadowFilter }, timeout.Token),
                    "OBS не убрал старый внешний фильтр тени камеры.");
                currentFilters.Remove(ShadowFilter);
            }
            await RemoveFrameGradientSourceIfPresentAsync(socket, sourceName, timeout.Token);
            await UpsertValidatedFilterAsync(socket, currentFilters, sourceName, ShapeFilter, BuiltInMaskFilterKind, maskSettings, needsMask, timeout.Token);
            await UpsertValidatedFilterAsync(socket, currentFilters, sourceName, ColorFilter, "color_filter_v2", colorSettings, hasColor, timeout.Token);
            await UpsertValidatedFilterAsync(socket, currentFilters, sourceName, LutFilter, "clut_filter",
                new Dictionary<string, object?> { ["image_path"] = design.LutPath, ["clut_amount"] = Math.Clamp(design.LutAmount, 0, 100) / 100d }, lutEnabled, timeout.Token);

            // Scene transform is deliberately the final mutation. If a required
            // plugin is unavailable, validation above fails before crop, position
            // or scale can make the live camera disappear from the OBS scene.
            var item = await GetSceneItemIdAsync(socket, scene, sourceName, timeout.Token);
            var transform = new Dictionary<string, object?>
            {
                ["cropLeft"] = left,
                ["cropRight"] = right,
                ["cropTop"] = top,
                ["cropBottom"] = bottom
            };
            if (applySceneTransform)
            {
                var zoom = 1 + Math.Clamp(design.ScalePercent, 0, 250) / 100d;
                var sx = Math.Max(.0001, design.SceneScaleX) * zoom * (design.Mirror ? -1 : 1);
                var sy = Math.Max(.0001, design.SceneScaleY) * zoom;
                transform["positionX"] = design.PositionX;
                transform["positionY"] = design.PositionY;
                transform["boundsType"] = "OBS_BOUNDS_NONE";
                transform["scaleX"] = sx;
                transform["scaleY"] = sy;
            }
            EnsureSucceeded(
                await RequestAsync(socket, "SetSceneItemTransform", new { sceneName = scene, sceneItemId = item, sceneItemTransform = transform }, timeout.Token),
                "OBS не применил кадрирование камеры.");
            var actualTransformResponse = await RequestAsync(socket, "GetSceneItemTransform", new { sceneName = scene, sceneItemId = item }, timeout.Token);
            EnsureSucceeded(actualTransformResponse, "OBS применил камеру, но не вернул её итоговый transform.");
            var actualTransform = ResponseData(actualTransformResponse).GetProperty("sceneItemTransform");
            if (design.FrameEnabled || design.ShadowEnabled)
                await UpsertFrameOverlayAsync(socket, scene, sourceName, design, (int)Math.Round(visibleWidth), (int)Math.Round(visibleHeight), actualTransform, item, timeout.Token);
            else
                await RemoveFrameOverlayIfPresentAsync(socket, sourceName, timeout.Token);

            double? confirmedScale = null;
            double? confirmedX = null;
            double? confirmedY = null;
            if (applySceneTransform)
            {
                var actualScaleX = Math.Abs(Number(actualTransform, "scaleX", double.NaN)) * 100;
                var actualScaleY = Math.Abs(Number(actualTransform, "scaleY", double.NaN)) * 100;
                var actualX = Number(actualTransform, "positionX", double.NaN);
                var actualY = Number(actualTransform, "positionY", double.NaN);
                var zoom = 1 + Math.Clamp(design.ScalePercent, 0, 250) / 100d;
                var requestedScaleX = Math.Max(.0001, design.SceneScaleX) * zoom * 100;
                var requestedScaleY = Math.Max(.0001, design.SceneScaleY) * zoom * 100;
                if (!double.IsFinite(actualScaleX)
                    || !double.IsFinite(actualScaleY)
                    || Math.Abs(actualScaleX - requestedScaleX) > .5
                    || Math.Abs(actualScaleY - requestedScaleY) > .5)
                    throw new InvalidOperationException($"OBS не сохранил внутреннее увеличение {design.ScalePercent:0.#}% (масштаб scene item: X {actualScaleX:0.#}%, Y {actualScaleY:0.#}%).");
                if (!double.IsFinite(actualX)
                    || !double.IsFinite(actualY)
                    || Math.Abs(actualX - design.PositionX) > .5
                    || Math.Abs(actualY - design.PositionY) > .5)
                    throw new InvalidOperationException($"OBS не сохранил позицию X {design.PositionX:0.#}, Y {design.PositionY:0.#} (получено X {actualX:0.#}, Y {actualY:0.#}).");
                confirmedScale = Math.Clamp(design.ScalePercent, 0, 250);
                confirmedX = actualX;
                confirmedY = actualY;
            }

            await CloseQuietly(socket);
            return new(true, applySceneTransform
                ? $"Камера «{sourceName}» обновлена в сцене «{scene}» · X {confirmedX:0.#}, Y {confirmedY:0.#}, увеличение внутри рамки {confirmedScale:0.#}%."
                : $"Оформление камеры «{sourceName}» обновлено без изменения положения в сцене «{scene}».");
        }
        catch (Exception ex) { return new(false, ex.GetBaseException().Message); }
        finally { _gate.Release(); }
    }

    private static async Task ReadManagedFiltersAsync(ClientWebSocket socket, string sourceName, CameraDesignOptions design, CancellationToken token)
    {
        var response = await RequestAsync(socket, "GetSourceFilterList", new { sourceName }, token);
        if (!RequestSucceeded(response)) return;
        foreach (var filter in ResponseData(response).GetProperty("filters").EnumerateArray())
        {
            var name = filter.GetProperty("filterName").GetString();
            var settings = filter.GetProperty("filterSettings");
            if (name == ShapeFilter)
            {
                var storedShape = Text(settings, "tst_shape");
                design.Shape = storedShape is "Вертикально 9:16" or "Квадрат 1:1" or "Круг" or "Прямоугольник 16:9" or "Полный кадр"
                    ? storedShape
                    : design.Shape;
                if (settings.TryGetProperty("tst_crop_horizontal", out _))
                    design.CropHorizontal = Math.Clamp(Number(settings, "tst_crop_horizontal", design.CropHorizontal), 0, 90);
                if (settings.TryGetProperty("tst_crop_vertical", out _))
                    design.CropVertical = Math.Clamp(Number(settings, "tst_crop_vertical", design.CropVertical), 0, 90);
                if (settings.TryGetProperty("tst_framing_offset", out _))
                    design.HorizontalFramingOffset = Math.Clamp(Number(settings, "tst_framing_offset", design.HorizontalFramingOffset), -100, 100);
                design.ScalePercent = Math.Clamp(Number(settings, "tst_content_zoom", 0), 0, 250);
                design.CornerRadius = Math.Clamp(Number(settings, "tst_corner_radius", design.Shape == "Круг" ? 50 : 0), 0, 50);
            }
            else if (name == ColorFilter)
            {
                design.Temperature = Number(settings, "tst_temperature", 0);
                design.Hue = Number(settings, "hue_shift", 0);
                design.Brightness = Number(settings, "brightness", 0) * 400;
                design.Contrast = Number(settings, "contrast", 0) * 100;
                design.Saturation = Number(settings, "saturation", 0) * 100;
                design.Gamma = Number(settings, "gamma", 0) * 100;
            }
            else if (name == LutFilter)
            {
                design.LutPath = Text(settings, "image_path");
                var amount = Number(settings, "clut_amount", 1);
                design.LutAmount = amount <= 1.001 ? amount * 100 : amount;
            }
            else if (name == FrameFilter)
            {
                design.FrameEnabled = true;
                design.FrameSize = Number(settings, "stroke_size", Number(settings, "stroke_thickness", 8));
                design.FrameColor = ObsColorToHex(Number(settings, "stroke_fill_color", ObsColor(design.FrameColor)), design.FrameColor);
                design.FrameGradientEnabled = Number(settings, "tst_frame_gradient_enabled", 0) > .5
                    || Number(settings, "stroke_fill_type", 1) == 2;
                var gradientColor = Text(settings, "tst_frame_gradient_color");
                if (!string.IsNullOrWhiteSpace(gradientColor)) design.FrameGradientColor = gradientColor;
            }
            else if (name == ShadowFilter)
            {
                design.ShadowEnabled = true;
                design.ShadowSize = Number(settings, "glow_size", 16);
                design.ShadowDistance = Number(settings, "glow_offset_distance", 8);
                design.ShadowColor = ObsColorToHex(Number(settings, "glow_fill_color", ObsColor(design.ShadowColor)), design.ShadowColor);
            }
        }
    }

    private static async Task ReadManagedFrameOverlayAsync(ClientWebSocket socket, string sourceName, CameraDesignOptions design, CancellationToken token)
    {
        var response = await RequestAsync(socket, "GetInputSettings", new { inputName = FrameOverlaySourceName(sourceName) }, token);
        if (!RequestSucceeded(response)) return;
        var settings = ResponseData(response).GetProperty("inputSettings");
        design.FrameEnabled = Number(settings, "tst_frame_enabled", 1) > .5;
        var frameColor = Text(settings, "tst_frame_color");
        if (!string.IsNullOrWhiteSpace(frameColor)) design.FrameColor = frameColor;
        design.FrameGradientEnabled = Number(settings, "tst_frame_gradient_enabled", 0) > .5;
        design.FrameGradientAnimated = Number(settings, "tst_frame_gradient_animated", 0) > .5;
        var gradientColor = Text(settings, "tst_frame_gradient_color");
        if (!string.IsNullOrWhiteSpace(gradientColor)) design.FrameGradientColor = gradientColor;
        design.FrameSize = Number(settings, "tst_frame_size", design.FrameSize);
        design.ShadowEnabled = Number(settings, "tst_shadow_enabled", 0) > .5;
        var shadowColor = Text(settings, "tst_shadow_color");
        if (!string.IsNullOrWhiteSpace(shadowColor)) design.ShadowColor = shadowColor;
        design.ShadowSize = Number(settings, "tst_shadow_size", design.ShadowSize);
        design.ShadowDistance = Number(settings, "tst_shadow_distance", design.ShadowDistance);
    }

    private static void ValidateFilterChange(
        IReadOnlyDictionary<string, string> currentFilters,
        IReadOnlySet<string> supportedKinds,
        string filterName,
        string kind,
        bool enabled)
    {
        if (currentFilters.TryGetValue(filterName, out var existingKind)
            && !string.Equals(existingKind, kind, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Фильтр «{filterName}» уже существует, но принадлежит другому типу ({existingKind}). Программа не будет менять его ради безопасности OBS.");
        if (enabled && !supportedKinds.Contains(kind))
            throw new InvalidOperationException($"OBS не поддерживает фильтр «{filterName}» ({kind}). Установите совместимую версию нужного плагина. Камера оставлена без изменений.");
    }

    private static async Task UpsertValidatedFilterAsync(
        ClientWebSocket socket,
        IDictionary<string, string> currentFilters,
        string sourceName,
        string filterName,
        string kind,
        Dictionary<string, object?> settings,
        bool enabled,
        CancellationToken token)
    {
        var exists = currentFilters.ContainsKey(filterName);
        if (!enabled)
        {
            if (exists) EnsureSucceeded(await RequestAsync(socket, "RemoveSourceFilter", new { sourceName, filterName }, token), $"Не удалось убрать фильтр «{filterName}».");
            currentFilters.Remove(filterName);
            return;
        }
        var response = exists
            ? await RequestAsync(socket, "SetSourceFilterSettings", new { sourceName, filterName, filterSettings = settings, overlay = true }, token)
            : await RequestAsync(socket, "CreateSourceFilter", new { sourceName, filterName, filterKind = kind, filterSettings = settings }, token);
        EnsureSucceeded(response, $"OBS не применил фильтр «{filterName}». Возможно, нужный плагин OBS не установлен.");
        currentFilters[filterName] = kind;
    }

    private static async Task UpsertFrameOverlayAsync(
        ClientWebSocket socket,
        string sceneName,
        string cameraSourceName,
        CameraDesignOptions design,
        int visibleWidth,
        int visibleHeight,
        JsonElement cameraTransform,
        int cameraItemId,
        CancellationToken token)
    {
        var inputName = FrameOverlaySourceName(cameraSourceName);
        var asset = CameraFrameGradientService.GetOrCreateFrame(design, visibleWidth, visibleHeight);
        var desiredKind = asset.Animated ? "browser_source" : "image_source";
        var inputSettings = new Dictionary<string, object?>
        {
            ["tst_frame_enabled"] = design.FrameEnabled ? 1 : 0,
            ["tst_frame_color"] = design.FrameColor,
            ["tst_frame_gradient_enabled"] = design.FrameGradientEnabled ? 1 : 0,
            ["tst_frame_gradient_animated"] = design.FrameGradientAnimated ? 1 : 0,
            ["tst_frame_gradient_color"] = design.FrameGradientColor,
            ["tst_frame_size"] = design.FrameSize,
            ["tst_shadow_enabled"] = design.ShadowEnabled ? 1 : 0,
            ["tst_shadow_color"] = design.ShadowColor,
            ["tst_shadow_size"] = design.ShadowSize,
            ["tst_shadow_distance"] = design.ShadowDistance
        };
        if (asset.Animated)
        {
            inputSettings["is_local_file"] = true;
            inputSettings["local_file"] = asset.Path;
            inputSettings["width"] = asset.Width;
            inputSettings["height"] = asset.Height;
            inputSettings["reroute_audio"] = false;
            inputSettings["restart_when_active"] = false;
            inputSettings["shutdown"] = false;
        }
        else
        {
            inputSettings["file"] = asset.Path;
            inputSettings["unload"] = false;
        }
        var list = await RequestAsync(socket, "GetInputList", null, token);
        EnsureSucceeded(list, "OBS не вернул список источников для рамки.");
        var existing = ResponseData(list).GetProperty("inputs").EnumerateArray()
            .FirstOrDefault(x => string.Equals(x.GetProperty("inputName").GetString(), inputName, StringComparison.Ordinal));
        int overlayItemId;
        if (existing.ValueKind != JsonValueKind.Undefined
            && !string.Equals(existing.GetProperty("inputKind").GetString(), desiredKind, StringComparison.OrdinalIgnoreCase))
        {
            EnsureSucceeded(await RequestAsync(socket, "RemoveInput", new { inputName }, token), "OBS не заменил служебный слой рамки для анимации.");
            existing = default;
        }
        if (existing.ValueKind != JsonValueKind.Undefined)
        {
            var kind = existing.GetProperty("inputKind").GetString() ?? "";
            if (!string.Equals(kind, desiredKind, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Служебный слой рамки «{inputName}» уже занят другим типом ({kind}). Камера оставлена без изменений.");
            EnsureSucceeded(
                await RequestAsync(socket, "SetInputSettings", new { inputName, inputSettings, overlay = true }, token),
                "OBS не обновил изображение рамки.");
            var itemResponse = await RequestAsync(socket, "GetSceneItemId", new { sceneName, sourceName = inputName }, token);
            if (RequestSucceeded(itemResponse))
                overlayItemId = ResponseData(itemResponse).GetProperty("sceneItemId").GetInt32();
            else
            {
                var createItem = await RequestAsync(socket, "CreateSceneItem", new { sceneName, sourceName = inputName, sceneItemEnabled = true }, token);
                EnsureSucceeded(createItem, "OBS не добавил слой рамки в текущую сцену.");
                overlayItemId = ResponseData(createItem).GetProperty("sceneItemId").GetInt32();
            }
        }
        else
        {
            var create = await RequestAsync(socket, "CreateInput", new
            {
                sceneName,
                inputName,
                inputKind = desiredKind,
                inputSettings,
                sceneItemEnabled = true
            }, token);
            EnsureSucceeded(create, "OBS не создал штатный слой рамки.");
            overlayItemId = ResponseData(create).GetProperty("sceneItemId").GetInt32();
        }
        var scaleX = Math.Abs(Number(cameraTransform, "scaleX", 1));
        var scaleY = Math.Abs(Number(cameraTransform, "scaleY", 1));
        var positionX = Number(cameraTransform, "positionX", 0);
        var positionY = Number(cameraTransform, "positionY", 0);
        var alignment = (int)Number(cameraTransform, "alignment", 5);
        var displayWidth = visibleWidth * scaleX;
        var displayHeight = visibleHeight * scaleY;
        var visibleLeft = (alignment & 1) != 0 ? positionX : (alignment & 2) != 0 ? positionX - displayWidth : positionX - displayWidth / 2;
        var visibleTop = (alignment & 4) != 0 ? positionY : (alignment & 8) != 0 ? positionY - displayHeight : positionY - displayHeight / 2;
        var overlayTransform = new Dictionary<string, object?>
        {
            ["positionX"] = visibleLeft - asset.Padding * scaleX,
            ["positionY"] = visibleTop - asset.Padding * scaleY,
            ["alignment"] = 5,
            ["boundsType"] = "OBS_BOUNDS_NONE",
            ["scaleX"] = scaleX,
            ["scaleY"] = scaleY,
            ["cropLeft"] = 0,
            ["cropRight"] = 0,
            ["cropTop"] = 0,
            ["cropBottom"] = 0
        };
        EnsureSucceeded(await RequestAsync(socket, "SetSceneItemEnabled", new { sceneName, sceneItemId = overlayItemId, sceneItemEnabled = true }, token), "OBS не включил слой рамки и тени.");
        EnsureSucceeded(await RequestAsync(socket, "SetSceneItemTransform", new { sceneName, sceneItemId = overlayItemId, sceneItemTransform = overlayTransform }, token), "OBS не совместил рамку и тень с камерой.");
        await RequestAsync(socket, "SetSceneItemLocked", new { sceneName, sceneItemId = overlayItemId, sceneItemLocked = true }, token);
        var sceneItems = await RequestAsync(socket, "GetSceneItemList", new { sceneName }, token);
        var cameraIndexResponse = await RequestAsync(socket, "GetSceneItemIndex", new { sceneName, sceneItemId = cameraItemId }, token);
        if (RequestSucceeded(sceneItems) && RequestSucceeded(cameraIndexResponse))
        {
            var count = ResponseData(sceneItems).GetProperty("sceneItems").GetArrayLength();
            var cameraIndex = ResponseData(cameraIndexResponse).GetProperty("sceneItemIndex").GetInt32();
            var targetIndex = Math.Min(Math.Max(0, count - 1), cameraIndex + 1);
            await RequestAsync(socket, "SetSceneItemIndex", new { sceneName, sceneItemId = overlayItemId, sceneItemIndex = targetIndex }, token);
        }
    }

    private static async Task RemoveFrameOverlayIfPresentAsync(ClientWebSocket socket, string cameraSourceName, CancellationToken token)
    {
        var inputName = FrameOverlaySourceName(cameraSourceName);
        var list = await RequestAsync(socket, "GetInputList", null, token);
        if (!RequestSucceeded(list)) return;
        if (ResponseData(list).GetProperty("inputs").EnumerateArray()
            .Any(x => string.Equals(x.GetProperty("inputName").GetString(), inputName, StringComparison.Ordinal)))
            await RequestAsync(socket, "RemoveInput", new { inputName }, token);
    }

    private static string FrameOverlaySourceName(string cameraSourceName)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(cameraSourceName)))[..10].ToLowerInvariant();
        return FrameOverlayPrefix + hash;
    }

    private static async Task RemoveFrameGradientSourceIfPresentAsync(ClientWebSocket socket, string cameraSourceName, CancellationToken token)
    {
        var inputName = FrameGradientSourceName(cameraSourceName);
        var list = await RequestAsync(socket, "GetInputList", null, token);
        if (!RequestSucceeded(list)) return;
        var exists = ResponseData(list).GetProperty("inputs").EnumerateArray()
            .Any(x => string.Equals(x.GetProperty("inputName").GetString(), inputName, StringComparison.Ordinal));
        if (exists) await RequestAsync(socket, "RemoveInput", new { inputName }, token);
    }

    private static string FrameGradientSourceName(string cameraSourceName)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(cameraSourceName)))[..10].ToLowerInvariant();
        return $"TST · Градиент рамки · {hash}";
    }

    private static async Task<int> GetSceneItemIdAsync(ClientWebSocket socket, string scene, string sourceName, CancellationToken token)
    {
        var response = await RequestAsync(socket, "GetSceneItemId", new { sceneName = scene, sourceName }, token);
        EnsureSucceeded(response, $"Источник «{sourceName}» не найден прямо в текущей сцене «{scene}». Добавьте его в эту сцену или выберите другую сцену в OBS.");
        return ResponseData(response).GetProperty("sceneItemId").GetInt32();
    }

    private static uint ObsColor(string hex)
    {
        var value = (hex ?? "").Trim().TrimStart('#');
        if (value.Length != 6 || !uint.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)) rgb = 0xFF9147;
        var r = (rgb >> 16) & 0xff; var g = (rgb >> 8) & 0xff; var b = rgb & 0xff;
        return 0xff000000u | (b << 16) | (g << 8) | r;
    }

    private static uint TemperatureColor(double temperature)
    {
        var value = Math.Clamp(temperature, -100, 100) / 100d;
        var r = value >= 0 ? 255 : (int)Math.Round(255 + 42 * value);
        var g = (int)Math.Round(255 - 12 * Math.Abs(value));
        var b = value <= 0 ? 255 : (int)Math.Round(255 - 42 * value);
        return (uint)(Math.Clamp(b, 0, 255) << 16 | Math.Clamp(g, 0, 255) << 8 | Math.Clamp(r, 0, 255));
    }

    private static string ObsColorToHex(double value, string fallback)
    {
        if (!double.IsFinite(value) || value < 0 || value > uint.MaxValue) return fallback;
        var abgr = (uint)Math.Round(value);
        var r = abgr & 0xff;
        var g = (abgr >> 8) & 0xff;
        var b = (abgr >> 16) & 0xff;
        return $"#{r:X2}{g:X2}{b:X2}";
    }

    private static string JsonValue(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : value.GetRawText();
    private static void AppendDevices(List<ObsCameraDevice> devices, JsonElement responseData)
    {
        if (!responseData.TryGetProperty("propertyItems", out var items)) return;
        foreach (var item in items.EnumerateArray())
        {
            var name = item.TryGetProperty("itemName", out var n) ? n.GetString() : null;
            var id = item.TryGetProperty("itemValue", out var v) ? JsonValue(v) : null;
            if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(id) && devices.All(x => x.Id != id))
                devices.Add(new ObsCameraDevice(name!, id!));
        }
    }
    private static string Text(JsonElement parent, string name) => parent.TryGetProperty(name, out var node) && node.ValueKind == JsonValueKind.String ? node.GetString() ?? "" : "";
    private static double Number(JsonElement parent, string name, double fallback) => parent.TryGetProperty(name, out var node) && node.TryGetDouble(out var value) ? value : fallback;
    private static JsonElement ResponseData(JsonElement response) => response.GetProperty("d").GetProperty("responseData");
    private static bool RequestSucceeded(JsonElement response) => response.TryGetProperty("op", out var op) && op.GetInt32() == 7 && response.GetProperty("d").GetProperty("requestStatus").GetProperty("result").GetBoolean();
    private static string RequestError(JsonElement response, string fallback)
    {
        try { return response.GetProperty("d").GetProperty("requestStatus").GetProperty("comment").GetString() ?? fallback; }
        catch { return fallback; }
    }
    private static void EnsureSucceeded(JsonElement response, string message)
    {
        if (!RequestSucceeded(response)) throw new InvalidOperationException(RequestError(response, message));
    }

    private static async Task<ClientWebSocket> ConnectAsync(CancellationToken token)
    {
        var (port, password) = ReadConfig();
        var socket = new ClientWebSocket();
        await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{port}"), token);
        var hello = await ReceiveAsync(socket, token);
        if (hello.GetProperty("op").GetInt32() != 0) throw new InvalidDataException("OBS не прислал приветствие WebSocket.");
        object identification;
        if (hello.GetProperty("d").TryGetProperty("authentication", out var auth))
        {
            if (string.IsNullOrEmpty(password)) throw new InvalidDataException("В OBS включён пароль WebSocket, но программа не нашла его в настройках OBS.");
            identification = new { op = 1, d = new { rpcVersion = 1, authentication = CreateAuthentication(password, auth.GetProperty("salt").GetString()!, auth.GetProperty("challenge").GetString()!) } };
        }
        else identification = new { op = 1, d = new { rpcVersion = 1 } };
        await SendAsync(socket, identification, token);
        var identified = await ReceiveAsync(socket, token);
        if (identified.GetProperty("op").GetInt32() != 2) throw new InvalidDataException("OBS отклонил подключение WebSocket.");
        return socket;
    }

    private static async Task<JsonElement> RequestAsync(ClientWebSocket socket, string requestType, object? requestData, CancellationToken token)
    {
        var id = Guid.NewGuid().ToString("N");
        await SendAsync(socket, new { op = 6, d = new { requestType, requestId = id, requestData } }, token);
        while (true)
        {
            var response = await ReceiveAsync(socket, token);
            if (response.TryGetProperty("op", out var op) && op.GetInt32() == 7 && response.GetProperty("d").GetProperty("requestId").GetString() == id) return response;
        }
    }

    private static async Task SendAsync(ClientWebSocket socket, object payload, CancellationToken token) =>
        await socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(payload), WebSocketMessageType.Text, true, token);

    private static async Task<JsonElement> ReceiveAsync(ClientWebSocket socket, CancellationToken token)
    {
        using var stream = new MemoryStream();
        var buffer = new byte[8192];
        WebSocketReceiveResult result;
        do
        {
            result = await socket.ReceiveAsync(buffer, token);
            if (result.MessageType == WebSocketMessageType.Close) throw new WebSocketException("OBS закрыл WebSocket-соединение.");
            stream.Write(buffer, 0, result.Count);
        } while (!result.EndOfMessage);
        stream.Position = 0;
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: token);
        return json.RootElement.Clone();
    }

    private static string CreateAuthentication(string password, string salt, string challenge)
    {
        var secret = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(password + salt)));
        return Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(secret + challenge)));
    }

    private static (int Port, string Password) ReadConfig()
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "obs-studio", "plugin_config", "obs-websocket", "config.json");
        if (!File.Exists(path)) return (4455, "");
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            return (root.TryGetProperty("server_port", out var p) ? p.GetInt32() : 4455, root.TryGetProperty("server_password", out var w) ? w.GetString() ?? "" : "");
        }
        catch { return (4455, ""); }
    }

    private static async Task CloseQuietly(ClientWebSocket socket)
    {
        try { await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Done", CancellationToken.None); } catch { }
    }
}
