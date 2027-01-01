using System.IO;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TimStreamTools.Services;

public sealed record ObsMissingFileIssue(
    string InputName,
    string InputKind,
    string SettingPath,
    string MissingPath,
    string? FoundPath)
{
    public string Status => FoundPath is null ? "Не найден" : "Найден";
}

public sealed record ObsMissingFileScanResult(bool Connected, int InputsChecked, IReadOnlyList<ObsMissingFileIssue> Issues, string? Error = null);
public sealed record ObsMissingFileRepairResult(bool Connected, int Fixed, string? Error = null);

public sealed class ObsMissingFileService
{
    private static readonly HashSet<string> DirectFileKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "local_file"
    };

    public async Task<ObsMissingFileScanResult> ScanAsync(IEnumerable<string> searchRoots)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var socket = await ConnectAsync(timeout.Token);
            var list = await RequestAsync(socket, "GetInputList", null, timeout.Token);
            if (!RequestSucceeded(list)) return new(true, 0, [], "OBS не отдал список источников.");

            var issues = new List<ObsMissingFileIssue>();
            var inputs = list.GetProperty("d").GetProperty("responseData").GetProperty("inputs").EnumerateArray().ToArray();
            var inputsChecked = 0;
            foreach (var input in inputs)
            {
                var name = input.GetProperty("inputName").GetString() ?? "Источник";
                var kind = input.GetProperty("inputKind").GetString() ?? "";
                if (!kind.Equals("browser_source", StringComparison.OrdinalIgnoreCase)) continue;
                inputsChecked++;
                var response = await RequestAsync(socket, "GetInputSettings", new { inputName = name }, timeout.Token);
                if (!RequestSucceeded(response)) continue;
                var settings = response.GetProperty("d").GetProperty("responseData").GetProperty("inputSettings");
                CollectMissing(settings, name, kind, "", null, issues);
            }

            var roots = searchRoots.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var names = issues.Select(x => Path.GetFileName(x.MissingPath)).Where(x => !string.IsNullOrWhiteSpace(x)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var found = await Task.Run(() => BuildCandidateIndex(roots, names));
            var completed = issues.Select(issue => issue with
            {
                FoundPath = found.TryGetValue(Path.GetFileName(issue.MissingPath), out var candidate) ? candidate : null
            }).ToArray();
            try { await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Done", CancellationToken.None); } catch { }
            return new(true, inputsChecked, completed);
        }
        catch (Exception ex) { return new(false, 0, [], ex.GetBaseException().Message); }
    }

    public async Task<ObsMissingFileRepairResult> RepairAsync(IEnumerable<ObsMissingFileIssue> selected)
    {
        var fixable = selected.Where(x => !string.IsNullOrWhiteSpace(x.FoundPath) && File.Exists(x.FoundPath)).ToArray();
        if (fixable.Length == 0) return new(true, 0);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var socket = await ConnectAsync(timeout.Token);
            var fixedCount = 0;
            foreach (var group in fixable.GroupBy(x => x.InputName, StringComparer.OrdinalIgnoreCase))
            {
                var response = await RequestAsync(socket, "GetInputSettings", new { inputName = group.Key }, timeout.Token);
                if (!RequestSucceeded(response)) continue;
                var json = response.GetProperty("d").GetProperty("responseData").GetProperty("inputSettings").GetRawText();
                var settings = JsonNode.Parse(json) ?? new JsonObject();
                var changed = 0;
                foreach (var issue in group)
                    if (SetPointer(settings, issue.SettingPath, issue.FoundPath!)) changed++;
                if (changed == 0) continue;
                var update = await RequestAsync(socket, "SetInputSettings", new { inputName = group.Key, inputSettings = settings, overlay = true }, timeout.Token);
                if (RequestSucceeded(update)) fixedCount += changed;
            }
            try { await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Done", CancellationToken.None); } catch { }
            return new(true, fixedCount);
        }
        catch (Exception ex) { return new(false, 0, ex.GetBaseException().Message); }
    }

    internal static IReadOnlyList<ObsMissingFileIssue> InspectForCheck(string inputName, string inputSettingsJson, IEnumerable<string> searchRoots)
    {
        using var document = JsonDocument.Parse(inputSettingsJson);
        var issues = new List<ObsMissingFileIssue>();
        CollectMissing(document.RootElement, inputName, "browser_source", "", null, issues);
        var names = issues.Select(x => Path.GetFileName(x.MissingPath)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var found = BuildCandidateIndex(searchRoots, names);
        return issues.Select(issue => issue with { FoundPath = found.TryGetValue(Path.GetFileName(issue.MissingPath), out var candidate) ? candidate : null }).ToArray();
    }

    internal static string ReplaceForCheck(string inputSettingsJson, ObsMissingFileIssue issue)
    {
        var root = JsonNode.Parse(inputSettingsJson) ?? new JsonObject();
        if (issue.FoundPath is null || !SetPointer(root, issue.SettingPath, issue.FoundPath)) throw new InvalidOperationException("Тестовый путь не заменён.");
        return root.ToJsonString();
    }

    private static void CollectMissing(JsonElement node, string inputName, string inputKind, string pointer, string? parentName, List<ObsMissingFileIssue> issues)
    {
        if (node.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in node.EnumerateObject())
            {
                var childPointer = pointer + "/" + EscapePointer(property.Name);
                if (property.Value.ValueKind == JsonValueKind.String && DirectFileKeys.Contains(property.Name))
                    AddIfMissing(property.Value.GetString(), inputName, inputKind, childPointer, issues);
                else CollectMissing(property.Value, inputName, inputKind, childPointer, property.Name, issues);
            }
        }
        else if (node.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var item in node.EnumerateArray())
            {
                var childPointer = pointer + "/" + index++;
                if (item.ValueKind == JsonValueKind.String && parentName is "files" or "playlist")
                    AddIfMissing(item.GetString(), inputName, inputKind, childPointer, issues);
                else if (item.ValueKind == JsonValueKind.Object && parentName is "files" or "playlist" && item.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.String)
                    AddIfMissing(value.GetString(), inputName, inputKind, childPointer + "/value", issues);
                else CollectMissing(item, inputName, inputKind, childPointer, parentName, issues);
            }
        }
    }

    private static void AddIfMissing(string? raw, string inputName, string inputKind, string pointer, List<ObsMissingFileIssue> issues)
    {
        var path = NormalizePath(raw);
        if (path is null || File.Exists(path)) return;
        var extension = Path.GetExtension(path);
        if (!extension.Equals(".html", StringComparison.OrdinalIgnoreCase) && !extension.Equals(".htm", StringComparison.OrdinalIgnoreCase)) return;
        if (issues.Any(x => x.InputName == inputName && x.SettingPath == pointer && x.MissingPath.Equals(path, StringComparison.OrdinalIgnoreCase))) return;
        issues.Add(new(inputName, inputKind, pointer, path, null));
    }

    private static string? NormalizePath(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var value = Uri.UnescapeDataString(raw.Trim());
        if (Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.IsFile) value = uri.LocalPath;
        if (!Path.IsPathFullyQualified(value)) return null;
        try { return Path.GetFullPath(value); } catch { return null; }
    }

    private static Dictionary<string, string> BuildCandidateIndex(IEnumerable<string> roots, HashSet<string> wantedNames)
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots)
        {
            var pending = new Stack<string>();
            pending.Push(root);
            while (pending.Count > 0 && found.Count < wantedNames.Count)
            {
                var directory = pending.Pop();
                try
                {
                    foreach (var file in Directory.EnumerateFiles(directory))
                    {
                        var name = Path.GetFileName(file);
                        if (wantedNames.Contains(name) && !found.ContainsKey(name)) found[name] = file;
                    }
                    foreach (var child in Directory.EnumerateDirectories(directory)) pending.Push(child);
                }
                catch (UnauthorizedAccessException) { }
                catch (IOException) { }
            }
        }
        return found;
    }

    private static bool SetPointer(JsonNode root, string pointer, string value)
    {
        var parts = pointer.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(UnescapePointer).ToArray();
        if (parts.Length == 0) return false;
        JsonNode? current = root;
        for (var i = 0; i < parts.Length - 1; i++)
        {
            current = current switch
            {
                JsonObject obj => obj[parts[i]],
                JsonArray array when int.TryParse(parts[i], out var index) && index >= 0 && index < array.Count => array[index],
                _ => null
            };
            if (current is null) return false;
        }
        var last = parts[^1];
        if (current is JsonObject parentObject && parentObject.ContainsKey(last)) { parentObject[last] = value; return true; }
        if (current is JsonArray parentArray && int.TryParse(last, out var lastIndex) && lastIndex >= 0 && lastIndex < parentArray.Count) { parentArray[lastIndex] = value; return true; }
        return false;
    }

    private static string EscapePointer(string value) => value.Replace("~", "~0").Replace("/", "~1");
    private static string UnescapePointer(string value) => value.Replace("~1", "/").Replace("~0", "~");

    private static async Task<ClientWebSocket> ConnectAsync(CancellationToken token)
    {
        var config = ReadConfig();
        var socket = new ClientWebSocket();
        try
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
            return socket;
        }
        catch { socket.Dispose(); throw; }
    }

    private static bool RequestSucceeded(JsonElement response) => response.TryGetProperty("op", out var op) && op.GetInt32() == 7 && response.GetProperty("d").GetProperty("requestStatus").GetProperty("result").GetBoolean();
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
    private static async Task SendAsync(ClientWebSocket socket, object payload, CancellationToken token) => await socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(payload), WebSocketMessageType.Text, true, token);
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
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: token);
        return document.RootElement.Clone();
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
            return (root.TryGetProperty("server_port", out var port) ? port.GetInt32() : 4455, root.TryGetProperty("server_password", out var password) ? password.GetString() ?? "" : "");
        }
        catch { return (4455, ""); }
    }
}
