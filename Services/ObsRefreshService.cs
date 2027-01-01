using System.Net.WebSockets;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TimStreamTools.Models;

namespace TimStreamTools.Services;

public sealed record ObsRefreshResult(bool Connected, int Refreshed, string? Error = null);
public sealed record ObsConnectionResult(bool Connected, string Endpoint, string? ObsVersion = null, string? Error = null);

public sealed class ObsRefreshService
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Func<(int Port, string Password)> _readConfig;

    public ObsRefreshService() : this(ReadConfig) { }
    internal ObsRefreshService(Func<(int Port, string Password)> readConfig) => _readConfig = readConfig;

    public async Task<ObsConnectionResult> CheckConnectionAsync()
    {
        await _gate.WaitAsync();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var config = _readConfig();
            var endpoint = $"127.0.0.1:{config.Port}";
            using var socket = new ClientWebSocket();
            await ConnectAndIdentifyAsync(socket, config, timeout.Token);
            var version = await RequestAsync(socket, "GetVersion", null, timeout.Token);
            var obsVersion = RequestSucceeded(version) &&
                             version.GetProperty("d").GetProperty("responseData").TryGetProperty("obsVersion", out var value)
                ? value.GetString()
                : null;
            try { await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Done", CancellationToken.None); } catch { }
            return new ObsConnectionResult(true, endpoint, obsVersion);
        }
        catch (Exception ex)
        {
            var config = _readConfig();
            return new ObsConnectionResult(false, $"127.0.0.1:{config.Port}", Error: ex.GetBaseException().Message);
        }
        finally { _gate.Release(); }
    }

    public async Task<ObsRefreshResult> RefreshAllWidgetsAsync(string baseUrl, IReadOnlyList<WidgetDefinition> widgets)
    {
        var refreshed = 0;
        var processed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var refreshedInputs = new HashSet<string>(StringComparer.Ordinal);
        foreach (var widget in widgets)
        {
            var sharedRoulette = RouletteKinds.IsGroupedRoulette(widget.Kind);
            var key = sharedRoulette ? "__shared_roulette__" : widget.Id;
            if (!processed.Add(key)) continue;
            var result = await RefreshWidgetCoreAsync(
                baseUrl,
                widget.Id,
                sharedRoulette,
                widget.Width,
                widget.Height,
                widget.Name,
                widget.Kind, refreshedInputs);
            if (!result.Connected) return new ObsRefreshResult(false, refreshed, result.Error);
            refreshed += result.Refreshed;
        }
        return new ObsRefreshResult(true, refreshed);
    }

    public async Task<ObsRefreshResult> RefreshWidgetAsync(
        string baseUrl,
        string widgetId,
        bool sharedRoulette = false,
        int? width = null,
        int? height = null,
        string? widgetName = null,
        string? widgetKind = null) => await RefreshWidgetCoreAsync(
            baseUrl, widgetId, sharedRoulette, width, height, widgetName, widgetKind,
            new HashSet<string>(StringComparer.Ordinal));

    private async Task<ObsRefreshResult> RefreshWidgetCoreAsync(
        string baseUrl, string widgetId, bool sharedRoulette, int? width, int? height,
        string? widgetName, string? widgetKind, HashSet<string> refreshedInputs)
    {
        await _gate.WaitAsync();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var config = _readConfig();
            using var socket = new ClientWebSocket();
            await ConnectAndIdentifyAsync(socket, config, timeout.Token);

            var list = await RequestAsync(socket, "GetInputList", null, timeout.Token);
            if (!RequestSucceeded(list)) return new ObsRefreshResult(true, 0, "OBS не отдал список источников");
            var target = sharedRoulette
                ? $"{baseUrl.TrimEnd('/')}/roulette/overlay"
                : $"{baseUrl.TrimEnd('/')}/widget/{widgetId}";
            var refreshed = 0;
            foreach (var input in list.GetProperty("d").GetProperty("responseData").GetProperty("inputs").EnumerateArray())
            {
                var kind = input.GetProperty("inputKind").GetString();
                if (!string.Equals(kind, "browser_source", StringComparison.OrdinalIgnoreCase)) continue;
                var name = input.GetProperty("inputName").GetString()!;
                if (refreshedInputs.Contains(name)) continue;
                var settings = await RequestAsync(socket, "GetInputSettings", new { inputName = name }, timeout.Token);
                if (!RequestSucceeded(settings)) continue;
                var inputSettings = settings.GetProperty("d").GetProperty("responseData").GetProperty("inputSettings");
                if (!inputSettings.TryGetProperty("url", out var urlNode)) continue;
                var url = urlNode.GetString();
                var urlMatches = MatchesWidgetUrl(url, target);
                // A name alone must not repoint a different, already linked widget.
                var linkedWidget = Uri.TryCreate(url, UriKind.Absolute, out var existingUri) &&
                    existingUri.IsLoopback && (existingUri.AbsolutePath.StartsWith("/widget/", StringComparison.Ordinal) ||
                    existingUri.AbsolutePath == "/roulette/overlay");
                var legacySource = !linkedWidget && NameMatchesWidget(name, widgetId, widgetName, widgetKind);
                if (!urlMatches && !legacySource) continue;
                var updatedSettings = new Dictionary<string, object?>();
                if (!urlMatches) updatedSettings["url"] = target;
                if (inputSettings.TryGetProperty("is_local_file", out var local) && local.ValueKind == JsonValueKind.True)
                    updatedSettings["is_local_file"] = false;
                if (width.HasValue && !HasNumber(inputSettings, "width", width.Value)) updatedSettings["width"] = width.Value;
                if (height.HasValue && !HasNumber(inputSettings, "height", height.Value)) updatedSettings["height"] = height.Value;
                if (updatedSettings.Count > 0)
                {
                    var update = await RequestAsync(socket, "SetInputSettings", new { inputName = name, inputSettings = updatedSettings, overlay = true }, timeout.Token);
                    if (!RequestSucceeded(update)) continue;
                    // OBS recreates/navigates the browser when these settings change.
                    // Do not immediately reload that newly created browser a second time.
                    refreshedInputs.Add(name);
                    refreshed++;
                    continue;
                }
                var refresh = await RequestAsync(socket, "PressInputPropertiesButton", new { inputName = name, propertyName = "refreshnocache" }, timeout.Token);
                if (RequestSucceeded(refresh)) { refreshedInputs.Add(name); refreshed++; }
            }
            try { await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Done", CancellationToken.None); } catch { }
            return new ObsRefreshResult(true, refreshed);
        }
        catch (Exception ex)
        {
            return new ObsRefreshResult(false, 0, ex.GetBaseException().Message);
        }
        finally { _gate.Release(); }
    }

    internal static bool MatchesWidgetUrl(string? url, string target) =>
        Uri.TryCreate(url, UriKind.Absolute, out var actual) &&
        Uri.TryCreate(target, UriKind.Absolute, out var expected) &&
        actual.Scheme == expected.Scheme && actual.Host == expected.Host && actual.Port == expected.Port &&
        actual.AbsolutePath == expected.AbsolutePath;

    private static bool HasNumber(JsonElement settings, string name, int expected) =>
        settings.TryGetProperty(name, out var value) && value.TryGetInt32(out var number) && number == expected;

    private static bool NameMatchesWidget(string sourceName, string widgetId, string? widgetName, string? widgetKind)
    {
        if (!string.IsNullOrWhiteSpace(widgetName) &&
            sourceName.Equals(widgetName, StringComparison.OrdinalIgnoreCase)) return true;

        if (widgetId.Equals("yandex-music", StringComparison.OrdinalIgnoreCase))
            return sourceName.Contains("Яндекс Музыка", StringComparison.OrdinalIgnoreCase);
        if (widgetId.Equals("spotify", StringComparison.OrdinalIgnoreCase))
            return sourceName.Contains("Spotify", StringComparison.OrdinalIgnoreCase);
        if (widgetId.Equals("gamepad", StringComparison.OrdinalIgnoreCase))
            return sourceName.Equals("Джойстик", StringComparison.OrdinalIgnoreCase) ||
                   sourceName.Equals("Геймпад", StringComparison.OrdinalIgnoreCase) ||
                   sourceName.Equals("Огненный геймпад", StringComparison.OrdinalIgnoreCase);
        if (widgetId.Equals("pedals", StringComparison.OrdinalIgnoreCase))
            return sourceName.Equals("Педали", StringComparison.OrdinalIgnoreCase);
        if (string.Equals(widgetKind, "Полоса цели", StringComparison.OrdinalIgnoreCase))
            return sourceName.Equals("Цель по фолловерам", StringComparison.OrdinalIgnoreCase);
        if (string.Equals(widgetKind, "Огненная табличка", StringComparison.OrdinalIgnoreCase))
            return sourceName.Equals("Огненная табличка", StringComparison.OrdinalIgnoreCase);

        return false;
    }

    private static bool RequestSucceeded(JsonElement response) =>
        response.TryGetProperty("op", out var op) && op.GetInt32() == 7 &&
        response.GetProperty("d").GetProperty("requestStatus").GetProperty("result").GetBoolean();


    private static async Task ConnectAndIdentifyAsync(ClientWebSocket socket, (int Port, string Password) config, CancellationToken token)
    {
        await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{config.Port}"), token);
        var hello = await ReceiveAsync(socket, token);
        if (hello.GetProperty("op").GetInt32() != 0) throw new InvalidDataException("OBS не прислал приветствие WebSocket.");
        var helloData = hello.GetProperty("d");
        var identifyData = new Dictionary<string, object?> { ["rpcVersion"] = 1, ["eventSubscriptions"] = 0 };
        if (helloData.TryGetProperty("authentication", out var authentication))
        {
            if (string.IsNullOrEmpty(config.Password)) throw new InvalidDataException("В OBS включён пароль WebSocket, но программа не нашла его в настройках OBS.");
            identifyData["authentication"] = CreateAuthentication(config.Password, authentication.GetProperty("salt").GetString()!, authentication.GetProperty("challenge").GetString()!);
        }
        await SendAsync(socket, new { op = 1, d = identifyData }, token);
        var identified = await ReceiveAsync(socket, token);
        if (identified.GetProperty("op").GetInt32() != 2) throw new InvalidDataException("OBS отклонил подключение WebSocket.");
    }

    private static async Task<JsonElement> RequestAsync(ClientWebSocket socket, string requestType, object? requestData, CancellationToken token)
    {
        var id = Guid.NewGuid().ToString("N");
        await SendAsync(socket, new { op = 6, d = new { requestType, requestId = id, requestData } }, token);
        while (true)
        {
            var response = await ReceiveAsync(socket, token);
            if (response.TryGetProperty("op", out var op) && op.GetInt32() == 7 &&
                response.GetProperty("d").GetProperty("requestId").GetString() == id) return response;
        }
    }

    private static async Task SendAsync(ClientWebSocket socket, object payload, CancellationToken token)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload);
        await socket.SendAsync(bytes, WebSocketMessageType.Text, true, token);
    }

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
            var port = root.TryGetProperty("server_port", out var portNode) ? portNode.GetInt32() : 4455;
            var password = root.TryGetProperty("server_password", out var passwordNode) ? passwordNode.GetString() ?? "" : "";
            return (port, password);
        }
        catch { return (4455, ""); }
    }
}
