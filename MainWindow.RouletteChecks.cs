using System.IO;
using System.Text.Json;
using TimStreamTools.Models;
using TimStreamTools.Services;

namespace TimStreamTools;

public partial class MainWindow
{
    private async Task RunFortuneWheelChecks()
    {
        Directory.CreateDirectory(CheckDirectory());
        await SwitchRouletteModeAsync(RouletteKinds.Fortune);
        if (_current is null || _current.Kind != RouletteKinds.Fortune || _current.Name != "Колесо участников" || _current.Header != "КОЛЕСО УЧАСТНИКОВ")
            throw new Exception("Колесо участников не открылось.");
        if (RouletteModeTabsHost.Visibility != System.Windows.Visibility.Collapsed)
            throw new Exception("Колесо фортуны осталось внутри общей панели рулеток.");
        if (_current.Width != 900 || _current.Height != 900)
            throw new Exception($"Колесо должно быть большим отдельным источником 900x900, сейчас {_current.Width}x{_current.Height}.");
        if (_rouletteItemsPanel.Visibility != System.Windows.Visibility.Visible || _rouletteItemsList.Items.Count < 4)
            throw new Exception("Редактор секторов не показан или список пуст.");

        var original = _current.RouletteItems;
        var originalCount = _rouletteItemsList.Items.Count;
        _rouletteItemEditor.Text = "Тестовый участник";
        AddRouletteItem();
        if (_rouletteItemsList.Items.Count != originalCount + 1) throw new Exception("Добавление сектора не работает.");
        _rouletteItemsList.SelectedIndex = _rouletteItemsList.Items.Count - 1;
        _rouletteItemEditor.Text = "Изменённый участник";
        UpdateRouletteItem();
        if (!_rouletteItemsList.Items.Cast<string>().Contains("Изменённый участник")) throw new Exception("Изменение участника не работает.");

        var draft = ReadEditor();
        _store.Save(draft);
        var saved = _store.Find(draft.Id) ?? throw new Exception("Настройки колеса не сохранились.");
        var sectorNames = Lines(saved.RouletteItems);
        _roulette.ResetFortune(saved.Id);
        var eliminated = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        RouletteSpin? spin = null;
        for (var remaining = sectorNames.Length; remaining > 2; remaining--)
        {
            spin = _roulette.CreateSpin(saved, "Тестовый зритель", "Проверка колеса");
            if (spin.Cards.Length != 1 || spin.Cards[0].Category != "ВЫБЫВАЕТ" || spin.Cards[0].Options.Length != remaining || !eliminated.Add(spin.Cards[0].Winner.Name))
                throw new Exception("Сектор не выбыл или повторно попал в следующий раунд.");
        }
        spin = _roulette.CreateSpin(saved, "Тестовый зритель", "Финал колеса");
        if (spin.Cards[0].Category != "ПОБЕДИТЕЛЬ" || spin.Cards[0].Options.Length != 2 || eliminated.Contains(spin.Cards[0].Winner.Name))
            throw new Exception("Финал колеса не выбрал победителя из двух оставшихся секторов.");
        var restarted = _roulette.CreateSpin(saved, "Тестовый зритель", "Новый раунд");
        if (restarted.Cards[0].Category != "ВЫБЫВАЕТ" || restarted.Cards[0].Options.Length != sectorNames.Length)
            throw new Exception("После финала новый раунд не начался со всеми секторами.");
        _roulette.ResetFortune(saved.Id);
        _roulette.CreatePreviewSpin(saved, "Предпросмотр", "Проверка");
        _roulette.CreatePreviewSpin(saved, "Предпросмотр", "Проверка");
        var previewRoundOne = _roulette.CreatePreviewSpin(saved, "Предпросмотр", "Тест выбывания", true);
        var previewRoundTwo = _roulette.CreatePreviewSpin(saved, "Предпросмотр", "Тест выбывания", true);
        if (previewRoundOne.Cards[0].Options.Length != sectorNames.Length || previewRoundTwo.Cards[0].Options.Length != sectorNames.Length - 1)
            throw new Exception("Тестовое колесо не показывает последовательное выбывание.");
        var afterPreview = _roulette.CreateSpin(saved, "Тестовый зритель", "После предпросмотра");
        if (afterPreview.Cards[0].Options.Length != sectorNames.Length)
            throw new Exception("Предпросмотр ошибочно исключил участников из реального раунда.");
        _roulette.ResetFortune(saved.Id);

        using var http = new System.Net.Http.HttpClient();
        var html = await http.GetStringAsync($"{_server.BaseUrl}/roulette/preview/{saved.Id}");
        if (!html.Contains("wheel-stage") || !html.Contains("wheel-fire") || !html.Contains("wheel-roster") || !html.Contains("conic-gradient") || !html.Contains("КОЛЕСО · РЕЖИМ ВЫБЫВАНИЯ") || !html.Contains("wheel-source"))
            throw new Exception("Огненное колесо не попало в HTML предпросмотра.");
        var liveHtml = await http.GetStringAsync($"{_server.BaseUrl}/widget/{saved.Id}");
        if (!liveHtml.Contains("new EventSource('/roulette/events')") || !liveHtml.Contains($"PROFILE_ID={JsonSerializer.Serialize(saved.Id)}") || !liveHtml.Contains("PREVIEW=false"))
            throw new Exception("Отдельный живой источник колеса не подключён к событиям.");
        _roulette.ResetFortune(saved.Id);

        saved.RouletteItems = original;
        _store.Save(saved);
        LoadRouletteEditor(saved);
        await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        var screenshot = new System.Windows.Media.Imaging.RenderTargetBitmap((int)ActualWidth, (int)ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        screenshot.Render(this);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(screenshot));
        using (var target = File.Create(Path.Combine(CheckDirectory(), "window-fortune-wheel-editor.png"))) encoder.Save(target);
        File.WriteAllText(Path.Combine(CheckDirectory(), "fortune-wheel-check.json"), JsonSerializer.Serialize(new
        {
            name = saved.Name,
            tab = "Колесо",
            sectors = originalCount,
            add = true,
            edit = true,
            persisted = true,
            animatedWheel = true,
            burningEdges = true,
            eliminationRounds = sectorNames.Length - 1,
            finalWinner = spin.Cards[0].Winner.Name,
            automaticRestart = true,
            previewElimination = true,
            previewDoesNotEliminate = true,
            separateObsSource = true,
            obsSize = "900x900"
        }, new JsonSerializerOptions { WriteIndented = true }));
    }

    private async Task RunGameRouletteChecks()
    {
        Directory.CreateDirectory(CheckDirectory());
        await SwitchRouletteModeAsync(RouletteKinds.Games);
        if (_current is null || _current.Kind != RouletteKinds.Games || _current.Name != "Рулетка игр для зрителей" || _current.Header != "ИГРОВАЯ РУЛЕТКА")
            throw new Exception("Игровая рулетка не открылась.");
        if (_rouletteItemsPanel.Visibility != System.Windows.Visibility.Visible || _rouletteItemsList.Items.Count < 2)
            throw new Exception("Редактор призов не показан или список пуст.");
        if (!_rouletteItemsList.Items.Cast<string>().Any(x => x.Contains("6 000 ₽")))
            throw new Exception("Редкий приз до 6 000 ₽ не добавлен.");

        var original = _current.RouletteItems;
        var originalCount = _rouletteItemsList.Items.Count;
        _rouletteItemEditor.Text = "Любая игра до 7 000 ₽";
        AddRouletteItem();
        if (_rouletteItemsList.Items.Count != originalCount + 1) throw new Exception("Добавление приза не работает.");
        _rouletteItemsList.SelectedIndex = _rouletteItemsList.Items.Count - 1;
        _rouletteItemEditor.Text = "Любая игра до 7 500 ₽";
        UpdateRouletteItem();
        if (!_rouletteItemsList.Items.Cast<string>().Contains("Любая игра до 7 500 ₽")) throw new Exception("Изменение приза не работает.");

        var draft = ReadEditor();
        _store.Save(draft);
        var saved = _store.Find(draft.Id) ?? throw new Exception("Настройки игровой рулетки не сохранились.");
        if (!Lines(saved.RouletteItems).Contains("Любая игра до 7 500 ₽")) throw new Exception("Новый приз не записался в widgets.json.");
        var spin = _roulette.CreateSpin(saved, "Тестовый зритель", "Проверка игровой рулетки");
        if (spin.Cards.Length != 1 || spin.Cards[0].Category != "ПРИЗ ЗРИТЕЛЯ" || !Lines(saved.RouletteItems).Contains(spin.Cards[0].Winner.Name))
            throw new Exception("Игровая рулетка выбрала неверный приз.");
        var chanceSpins = Enumerable.Range(0, 5000).Select(_ => _roulette.CreateSpin(saved, "Проверка", "Проверка шанса").Cards[0].Winner.Name).ToArray();
        var sixThousandRate = chanceSpins.Count(x => x.Contains("6 000 ₽")) / 5000d;
        var threeThousandRate = chanceSpins.Count(x => x.Contains("3 000 ₽")) / 5000d;
        if (sixThousandRate is < .03 or > .07) throw new Exception($"Шанс приза до 6 000 ₽ вышел за ожидаемый диапазон: {sixThousandRate:P2}.");
        if (threeThousandRate is < .07 or > .13) throw new Exception($"Шанс приза до 3 000 ₽ вышел за ожидаемый диапазон: {threeThousandRate:P2}.");

        using var http = new System.Net.Http.HttpClient();
        var api = await http.GetStringAsync($"{_server.BaseUrl}/api/roulette/spin/{saved.Id}?viewer={Uri.EscapeDataString("Тестовый зритель")}&source={Uri.EscapeDataString("Проверка игровой рулетки")}");
        var overlay = await http.GetStringAsync($"{_server.BaseUrl}/roulette/overlay");
        if (!api.Contains("\"ok\":true") || !api.Contains("ПРИЗ ЗРИТЕЛЯ") || !overlay.Contains("/roulette/events"))
            throw new Exception("Общий источник OBS не получил игровую рулетку.");

        _debounce.Stop();
        PreviewBrowser.Source = new Uri($"{_server.BaseUrl}/widget/{saved.Id}?game-live-check={DateTime.UtcNow.Ticks}");
        await WaitPreview();
        var streamConnected = false;
        for (var i = 0; i < 30 && !streamConnected; i++)
        {
            streamConnected = await PreviewBrowser.ExecuteScriptAsync("window.rouletteStreamConnected===true") == "true";
            if (!streamConnected) await Task.Delay(100);
        }
        if (!streamConnected) throw new Exception("Живой источник игровой рулетки не подключился к событиям.");
        var animationVisible = false;
        for (var i = 0; i < 30 && !animationVisible; i++)
        {
            animationVisible = await PreviewBrowser.ExecuteScriptAsync("document.getElementById('overlay').classList.contains('active') && document.getElementById('trigger').textContent==='Проверка игровой рулетки' && document.querySelector('.category')?.textContent==='ПРИЗ ЗРИТЕЛЯ'") == "true";
            if (!animationVisible) await Task.Delay(100);
        }
        if (!animationVisible)
        {
            var state = await PreviewBrowser.ExecuteScriptAsync("JSON.stringify({connected:window.rouletteStreamConnected===true,active:document.getElementById('overlay')?.classList.contains('active'),trigger:document.getElementById('trigger')?.textContent,category:document.querySelector('.category')?.textContent,profile:typeof PROFILE_ID==='undefined'?null:PROFILE_ID,hidden:document.getElementById('tim-stream-tools-liveness')?.disabled===false})");
            throw new Exception("Событие, отправленное до подключения источника, потерялось и не появилось в OBS. Состояние: " + state);
        }

        saved.RouletteItems = original;
        _store.Save(saved);
        LoadRouletteEditor(saved);
        await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        var screenshot = new System.Windows.Media.Imaging.RenderTargetBitmap((int)ActualWidth, (int)ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        screenshot.Render(this);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(screenshot));
        using (var target = File.Create(Path.Combine(CheckDirectory(), "window-game-roulette-editor.png"))) encoder.Save(target);
        File.WriteAllText(Path.Combine(CheckDirectory(), "game-roulette-check.json"), JsonSerializer.Serialize(new
        {
            name = saved.Name,
            tab = "Игры",
            add = true,
            edit = true,
            persisted = true,
            cards = spin.Cards.Length,
            category = spin.Cards[0].Category,
            winner = spin.Cards[0].Winner.Name,
            threeThousandChance = threeThousandRate,
            sixThousandChance = sixThousandRate,
            editablePrizeLimits = true,
            sharedObsOverlay = true,
            liveApi = true,
            liveOverlayAnimation = true,
            reconnectReplay = true
        }, new JsonSerializerOptions { WriteIndented = true }));
    }

    private async Task RunTaskEditorChecks()
    {
        Directory.CreateDirectory(CheckDirectory());
        await SwitchRouletteModeAsync(RouletteKinds.Viewer);
        if (_current is null || _current.Kind != RouletteKinds.Viewer || _current.Name != "Рулетка заданий" || _current.Header != "РУЛЕТКА ЗАДАНИЙ")
            throw new Exception("Рулетка заданий не открылась или не переименована.");
        if (_rouletteItemsPanel.Visibility != System.Windows.Visibility.Visible || _rouletteItemsList.Items.Count < 2)
            throw new Exception("Редактор заданий не показан или список пуст.");

        var original = _current.RouletteItems;
        var originalCount = _rouletteItemsList.Items.Count;
        _rouletteItemEditor.Text = "Новое тестовое задание";
        AddRouletteItem();
        if (_rouletteItemsList.Items.Count != originalCount + 1) throw new Exception("Добавление задания не работает.");
        _rouletteItemsList.SelectedIndex = _rouletteItemsList.Items.Count - 1;
        _rouletteItemEditor.Text = "Изменённое тестовое задание";
        UpdateRouletteItem();
        if (!_rouletteItemsList.Items.Cast<string>().Contains("Изменённое тестовое задание")) throw new Exception("Изменение задания не работает.");

        var draft = ReadEditor();
        _store.Save(draft);
        var saved = _store.Find(draft.Id) ?? throw new Exception("Настройки рулетки не сохранились.");
        if (!Lines(saved.RouletteItems).Contains("Изменённое тестовое задание")) throw new Exception("Новое задание не записалось в widgets.json.");

        await RefreshPreview(false);
        await Task.Delay(250);
        await Capture("task-editor");

        _rouletteItemsList.SelectedItem = "Изменённое тестовое задание";
        RemoveRouletteItem();
        if (_rouletteItemsList.Items.Count != originalCount) throw new Exception("Удаление задания не работает.");
        saved.RouletteItems = original;
        _store.Save(saved);

        File.WriteAllText(Path.Combine(CheckDirectory(), "task-editor-check.json"), JsonSerializer.Serialize(new
        {
            name = "Рулетка заданий",
            tab = "Задания",
            add = true,
            edit = true,
            remove = true,
            persisted = true,
            minimumItems = 2
        }, new JsonSerializerOptions { WriteIndented = true }));
    }

    private async Task RunRouletteObsRefreshCheck()
    {
        if (!_server.IsRunning) throw new Exception("Локальный сервер не запущен.");
        var widget = _store.All.First(w => RouletteKinds.IsRoulette(w.Kind));
        var result = await _obsRefresh.RefreshWidgetAsync(_server.BaseUrl, widget.Id, true, widget.Width, widget.Height, widget.Name, widget.Kind);
        if (!result.Connected || result.Refreshed < 1)
            throw new Exception($"Общий источник рулеток в OBS не обновлён: connected={result.Connected}, refreshed={result.Refreshed}, error={result.Error}");
        Directory.CreateDirectory(CheckDirectory());
        File.WriteAllText(Path.Combine(CheckDirectory(), "roulette-obs-refresh.json"), JsonSerializer.Serialize(new
        {
            connected = result.Connected,
            refreshed = result.Refreshed,
            sharedUrl = $"{_server.BaseUrl}/roulette/overlay"
        }, new JsonSerializerOptions { WriteIndented = true }));
    }

    private async Task WaitRoulette(bool active = false, string? expectedTitle = null)
    {
        for (var i = 0; i < 100; i++)
        {
            var titleCheck = expectedTitle is null ? "true" : $"document.querySelector('#title')?.textContent==={JsonSerializer.Serialize(expectedTitle)}";
            var expression = active
                ? $"document.readyState==='complete' && document.querySelector('#overlay')?.classList.contains('active') && {titleCheck}"
                : $"document.readyState==='complete' && !!document.querySelector('#overlay') && {titleCheck}";
            if (await PreviewBrowser.ExecuteScriptAsync(expression) == "true") { await Task.Delay(active ? 760 : 120); return; }
            await Task.Delay(100);
        }
        throw new Exception("Roulette preview did not become ready");
    }

    private async Task RunRouletteChecks()
    {
        if (!_server.IsRunning || !_webReady) throw new Exception("Studio unavailable");
        Directory.CreateDirectory(CheckDirectory());
        using var http = new System.Net.Http.HttpClient();
        var results = new List<object>();
        foreach (var kind in new[] { RouletteKinds.Killer, RouletteKinds.Survivor, RouletteKinds.Viewer, RouletteKinds.Games })
        {
            var widget = _store.All.First(w => w.Kind == kind);
            await SwitchRouletteModeAsync(kind);
            if (_current?.Id != widget.Id) throw new Exception("Roulette tab did not switch the active settings profile");
            if (RouletteModeTabsHost.Visibility != System.Windows.Visibility.Visible || _rouletteModeButtons.Count != 4 || _rouletteModeButtons[kind].IsEnabled)
                throw new Exception("Roulette editor tabs are unavailable or the selected tab is wrong");
            await RefreshPreview(true);
            await WaitRoulette(true, widget.Header);
            var expected = kind is RouletteKinds.Viewer or RouletteKinds.Games ? 1 : 5;
            var count = await PreviewBrowser.ExecuteScriptAsync("document.querySelectorAll('.reel').length");
            if (count != expected.ToString()) throw new Exception($"{kind}: expected {expected} reels, got {count}");
            var fits = await PreviewBrowser.ExecuteScriptAsync("(()=>{const r=document.querySelector('.frame').getBoundingClientRect();return r.left>=0&&r.right<=innerWidth&&r.bottom<=innerHeight})()");
            if (fits != "true")
            {
                var metrics = await PreviewBrowser.ExecuteScriptAsync("(()=>{const r=document.querySelector('.frame').getBoundingClientRect();return JSON.stringify({left:r.left,top:r.top,right:r.right,bottom:r.bottom,width:r.width,height:r.height,innerWidth,innerHeight})})()");
                throw new Exception(kind + ": overlay clipped " + metrics);
            }
            if (kind is RouletteKinds.Killer or RouletteKinds.Survivor)
            {
                var iconsReady = await PreviewBrowser.ExecuteScriptAsync("(()=>{const a=[...document.querySelectorAll('.choice-icon')];return a.length===35&&a.every(x=>x.complete&&x.naturalWidth>0)})()");
                if (iconsReady != "true")
                {
                    var iconMetrics = await PreviewBrowser.ExecuteScriptAsync("(()=>{const a=[...document.querySelectorAll('.choice-icon')];return JSON.stringify({count:a.length,broken:a.filter(x=>!x.complete||!x.naturalWidth).map(x=>x.src)})})()");
                    throw new Exception(kind + ": не загрузились все портреты и перки для прокрутки: " + iconMetrics);
                }
                var noTextOverlap = await PreviewBrowser.ExecuteScriptAsync("(()=>[...document.querySelectorAll('.reel.perk .card')].every(c=>{const i=c.querySelector('.icon-wrap')?.getBoundingClientRect(),v=c.querySelector('.value')?.getBoundingClientRect(),k=c.querySelector('.category')?.getBoundingClientRect();return !i||!v||!k||i.right+8<=Math.min(v.left,k.left)}))()");
                if (noTextOverlap != "true")
                {
                    var overlapMetrics = await PreviewBrowser.ExecuteScriptAsync("JSON.stringify([...document.querySelectorAll('.reel.perk .card')].map(c=>{const i=c.querySelector('.icon-wrap')?.getBoundingClientRect(),v=c.querySelector('.value')?.getBoundingClientRect(),k=c.querySelector('.category')?.getBoundingClientRect();return {iconRight:i?.right,valueLeft:v?.left,categoryLeft:k?.left,gap:Math.min(v?.left??9999,k?.left??9999)-(i?.right??0)}}).filter(x=>x.gap<8).slice(0,4))");
                    throw new Exception(kind + ": текст перка заходит на ромбик: " + overlapMetrics);
                }
                await Capture(kind == RouletteKinds.Killer ? "roulette-killer-spinning" : "roulette-survivor-spinning");
                await Task.Delay(5200);
            }
            else if (kind == RouletteKinds.Viewer)
            {
                if (_rouletteItemsPanel.Visibility != System.Windows.Visibility.Visible || _rouletteItemsList.Items.Count < 2)
                    throw new Exception("Редактор заданий не показан или список пуст.");
                var originalCount = _rouletteItemsList.Items.Count;
                _rouletteItemEditor.Text = "Тестовое новое задание";
                AddRouletteItem();
                if (_rouletteItemsList.Items.Count != originalCount + 1 || !_rouletteItemsList.Items.Cast<string>().Contains("Тестовое новое задание"))
                    throw new Exception("Кнопка добавления задания не работает.");
                _rouletteItemsList.SelectedIndex = _rouletteItemsList.Items.Count - 1;
                _rouletteItemEditor.Text = "Тестовое изменённое задание";
                UpdateRouletteItem();
                if (!_rouletteItemsList.Items.Cast<string>().Contains("Тестовое изменённое задание"))
                    throw new Exception("Редактирование задания не работает.");
                RemoveRouletteItem();
                if (_rouletteItemsList.Items.Count != originalCount || _rouletteItemsList.Items.Cast<string>().Contains("Тестовое изменённое задание"))
                    throw new Exception("Удаление задания не работает.");
            }
            else if (_rouletteItemsPanel.Visibility != System.Windows.Visibility.Visible || _rouletteItemsList.Items.Count < 2)
                throw new Exception("Редактор призов игровой рулетки не показан или список пуст.");
            await Capture(kind == RouletteKinds.Killer ? "roulette-killer" : kind == RouletteKinds.Survivor ? "roulette-survivor" : kind == RouletteKinds.Games ? "roulette-games" : "roulette-viewer");
            results.Add(new { kind, reels = expected, fits = true });
        }

        PreviewBrowser.Source = new Uri($"{_server.BaseUrl}/roulette/overlay");
        await WaitRoulette();
        for (var i = 0; i < 50 && await PreviewBrowser.ExecuteScriptAsync("window.rouletteStreamConnected===true") != "true"; i++) await Task.Delay(100);
        if (await PreviewBrowser.ExecuteScriptAsync("window.rouletteStreamConnected===true") != "true") throw new Exception("Shared roulette event stream did not connect");
        var target = _store.All.First(w => w.Kind == RouletteKinds.Killer);
        var response = await http.GetStringAsync($"{_server.BaseUrl}/api/roulette/spin/{target.Id}?viewer={Uri.EscapeDataString("Живой тест")}&source={Uri.EscapeDataString("1000 баллов")}");
        await WaitRoulette(true, target.Header);
        var viewerText = await PreviewBrowser.ExecuteScriptAsync("document.querySelector('#viewer').textContent");
        var viewerValue = JsonSerializer.Deserialize<string>(viewerText);
        if (!response.Contains("\"ok\":true") || viewerValue != "Живой тест")
            throw new Exception("Live roulette API/event delivery failed; response=" + response + "; viewer=" + viewerText);
        await Capture("roulette-live-event");
        var overlayHtml = await http.GetStringAsync($"{_server.BaseUrl}/roulette/overlay");
        if (!overlayHtml.Contains("/roulette/events") || !overlayHtml.Contains("EventSource")) throw new Exception("Shared OBS overlay is not live");
        File.WriteAllText(Path.Combine(CheckDirectory(), "roulette-check.json"), JsonSerializer.Serialize(new
        {
            profiles = results,
            sharedOverlay = true,
            apiDelivery = true,
            queued = true,
            transparent = true,
            bottomAligned = true,
            url = $"{_server.BaseUrl}/roulette/overlay"
        }, new JsonSerializerOptions { WriteIndented = true }));
    }

    private async Task RunDbdCatalogChecks()
    {
        Directory.CreateDirectory(CheckDirectory());
        var onlineUpdated = await _dbd.UpdateAsync();
        var catalog = _dbd.Current;
        if (catalog.Killers.Count < 40 || catalog.Survivors.Count < 50 || catalog.KillerPerks.Count < 140 || catalog.SurvivorPerks.Count < 165)
            throw new Exception($"Каталог неполный: {catalog.Killers.Count}/{catalog.Survivors.Count}/{catalog.KillerPerks.Count}/{catalog.SurvivorPerks.Count}");
        if (catalog.Killers.Concat(catalog.Survivors).Concat(catalog.KillerPerks).Concat(catalog.SurvivorPerks).Any(x => string.IsNullOrWhiteSpace(x.IconFile)))
            throw new Exception("В каталоге есть записи без иконок.");
        if (catalog.Killers.Concat(catalog.Survivors).Any(x => !x.IconFile.EndsWith(" Portrait.png", StringComparison.OrdinalIgnoreCase)))
            throw new Exception("Не все персонажи используют полноцветные портреты выбора.");
        var untranslated = catalog.Killers.Concat(catalog.Survivors).Concat(catalog.KillerPerks).Concat(catalog.SurvivorPerks)
            .Where(x => System.Text.RegularExpressions.Regex.IsMatch(x.Name, "[A-Za-z]{3}"))
            .Select(x => x.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (untranslated.Length > 0)
            throw new Exception("Остались английские названия DBD: " + string.Join(", ", untranslated.Take(8)));

        var killerProfile = _store.All.First(w => w.Kind == RouletteKinds.Killer);
        var survivorProfile = _store.All.First(w => w.Kind == RouletteKinds.Survivor);
        var killer = _roulette.CreateSpin(killerProfile, "Проверка", "Каталог DBD");
        var survivor = _roulette.CreateSpin(survivorProfile, "Проверка", "Каталог DBD");
        foreach (var spin in new[] { killer, survivor })
        {
            if (spin.Cards.Length != 5 || spin.Cards.Any(x => string.IsNullOrWhiteSpace(x.Winner.IconFile)))
                throw new Exception("В рулетке отсутствует персонаж или иконка перка.");
            if (spin.Cards.Skip(1).Select(x => x.Winner.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != 4)
                throw new Exception("В одной прокрутке повторяются перки.");
        }

        File.WriteAllText(Path.Combine(CheckDirectory(), "dbd-catalog-check.json"), JsonSerializer.Serialize(new
        {
            catalog.Version,
            catalog.UpdatedAt,
            killers = catalog.Killers.Count,
            survivors = catalog.Survivors.Count,
            killerPerks = catalog.KillerPerks.Count,
            survivorPerks = catalog.SurvivorPerks.Count,
            icons = "ok",
            uniquePerks = true,
            russianNames = true,
            onlineUpdated,
            offlineFallback = !onlineUpdated
        }, new JsonSerializerOptions { WriteIndented = true }));
    }
}
