using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TimStreamTools.Services;

public sealed record ObsScriptInfo(string Name, string FullPath, string Type, bool Enabled)
{
    public string StateText => Enabled ? "Подключён" : "Не подключён";
    public string ActionText => Enabled ? "Отключить" : "Включить";
}

public sealed class ObsScriptService
{
    private readonly Func<bool> _isObsRunning;

    public string ConfigDirectory { get; }
    public string ScriptsDirectory { get; }
    public string BackupDirectory { get; }
    public string BuiltinScriptPath => Path.Combine(AppContext.BaseDirectory, "Assets", "obs-scripts", "tim-browser-refresh.lua");

    public ObsScriptService(string? configDirectory = null, string? dataDirectory = null, Func<bool>? isObsRunning = null)
    {
        ConfigDirectory = configDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "obs-studio");
        ScriptsDirectory = Path.Combine(ConfigDirectory, "scripts");
        BackupDirectory = Path.Combine(dataDirectory ?? AppDataPaths.DataDirectory, "backups", "obs-scripts");
        _isObsRunning = isObsRunning ?? (() => ObsBackupService.FindRunningObs() is not null);
    }

    public IReadOnlyList<ObsScriptInfo> List()
    {
        Directory.CreateDirectory(ScriptsDirectory);
        var enabled = ReadEnabledPaths();
        return Directory.EnumerateFiles(ScriptsDirectory)
            .Where(IsSupportedScript)
            .OrderBy(path => Path.GetFileName(path), StringComparer.CurrentCultureIgnoreCase)
            .Select(path => new ObsScriptInfo(
                Path.GetFileName(path),
                Path.GetFullPath(path),
                Path.GetExtension(path).Equals(".lua", StringComparison.OrdinalIgnoreCase) ? "Lua" : "Python",
                enabled.Contains(Normalize(path))))
            .ToArray();
    }

    public ObsScriptInfo Install(string sourcePath)
    {
        EnsureObsClosed();
        if (!File.Exists(sourcePath)) throw new FileNotFoundException("Файл скрипта не найден.", sourcePath);
        if (!IsSupportedScript(sourcePath)) throw new InvalidDataException("Поддерживаются только скрипты OBS .lua и .py.");
        if (new FileInfo(sourcePath).Length > 5 * 1024 * 1024) throw new InvalidDataException("Скрипт больше 5 МБ. Установка отменена.");
        Directory.CreateDirectory(ScriptsDirectory);
        var target = Path.Combine(ScriptsDirectory, Path.GetFileName(sourcePath));
        if (!Path.GetFullPath(sourcePath).Equals(Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
        {
            BackupFileIfPresent(target);
            File.Copy(sourcePath, target, true);
        }
        SetEnabled(target, true);
        return List().Single(item => item.FullPath.Equals(Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase));
    }

    public ObsScriptInfo InstallBuiltin()
    {
        if (!File.Exists(BuiltinScriptPath)) throw new FileNotFoundException("Встроенный скрипт отсутствует в сборке.", BuiltinScriptPath);
        return Install(BuiltinScriptPath);
    }

    public void SetEnabled(string path, bool enabled)
    {
        EnsureObsClosed();
        var fullPath = ValidateManagedPath(path);
        if (!File.Exists(fullPath)) throw new FileNotFoundException("Скрипт не найден.", fullPath);
        var sceneCollection = ResolveActiveSceneCollection();
        var root = JsonNode.Parse(File.ReadAllText(sceneCollection)) as JsonObject
            ?? throw new InvalidDataException("Коллекция сцен OBS повреждена.");
        var modules = root["modules"] as JsonObject;
        if (modules is null)
        {
            modules = new JsonObject();
            root["modules"] = modules;
        }
        var scripts = modules["scripts-tool"] as JsonArray;
        if (scripts is null)
        {
            scripts = new JsonArray();
            if (modules["scripts-tool"] is JsonObject previous) scripts.Add(previous.DeepClone());
            modules["scripts-tool"] = scripts;
        }
        var normalized = Normalize(fullPath);
        var existing = scripts
            .Select((node, index) => (node, index))
            .Where(item => item.node is JsonObject obj && Normalize(obj["path"]?.GetValue<string>() ?? "").Equals(normalized, StringComparison.OrdinalIgnoreCase))
            .Select(item => item.index)
            .Reverse()
            .ToArray();
        if (enabled && existing.Length == 0)
            scripts.Add(new JsonObject { ["path"] = fullPath.Replace('\\', '/'), ["settings"] = new JsonObject() });
        if (!enabled)
            foreach (var index in existing) scripts.RemoveAt(index);
        SaveSceneCollection(sceneCollection, root);
    }

    public void Delete(string path)
    {
        EnsureObsClosed();
        var fullPath = ValidateManagedPath(path);
        if (!File.Exists(fullPath)) return;
        SetEnabled(fullPath, false);
        BackupFileIfPresent(fullPath);
        File.Delete(fullPath);
    }

    public string ResolveActiveSceneCollection()
    {
        var globalIni = Path.Combine(ConfigDirectory, "global.ini");
        if (!File.Exists(globalIni)) throw new DirectoryNotFoundException("Настройки OBS не найдены.");
        var collection = File.ReadLines(globalIni)
            .Select(line => line.Split('=', 2))
            .FirstOrDefault(parts => parts.Length == 2 && parts[0].Trim().Equals("SceneCollectionFile", StringComparison.OrdinalIgnoreCase))?[1].Trim();
        if (string.IsNullOrWhiteSpace(collection) || collection.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new InvalidDataException("Не удалось определить активную коллекцию сцен OBS.");
        var path = Path.Combine(ConfigDirectory, "basic", "scenes", collection + ".json");
        if (!File.Exists(path)) throw new FileNotFoundException("Активная коллекция сцен OBS не найдена.", path);
        return path;
    }

    private HashSet<string> ReadEnabledPaths()
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var root = JsonNode.Parse(File.ReadAllText(ResolveActiveSceneCollection())) as JsonObject;
            if (root?["modules"]?["scripts-tool"] is not JsonArray scripts) return result;
            foreach (var node in scripts)
                if (node is JsonObject item && item["path"]?.GetValue<string>() is { Length: > 0 } path)
                    result.Add(Normalize(path));
        }
        catch { }
        return result;
    }

    private void SaveSceneCollection(string path, JsonObject root)
    {
        Directory.CreateDirectory(BackupDirectory);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
        File.Copy(path, Path.Combine(BackupDirectory, $"{Path.GetFileNameWithoutExtension(path)}-{stamp}.json"), true);
        var temporary = path + ".tim-stream-tools.tmp";
        File.WriteAllText(temporary, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
        File.Move(temporary, path, true);
    }

    private void BackupFileIfPresent(string path)
    {
        if (!File.Exists(path)) return;
        Directory.CreateDirectory(BackupDirectory);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
        File.Copy(path, Path.Combine(BackupDirectory, $"{Path.GetFileName(path)}.{stamp}.bak"), true);
    }

    private string ValidateManagedPath(string path)
    {
        var root = Path.GetFullPath(ScriptsDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var fullPath = Path.GetFullPath(path);
        if (!fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("Можно управлять только скриптами из папки OBS.");
        if (!IsSupportedScript(fullPath)) throw new InvalidDataException("Поддерживаются только .lua и .py.");
        return fullPath;
    }

    private void EnsureObsClosed()
    {
        if (_isObsRunning()) throw new InvalidOperationException("Закройте OBS перед изменением списка скриптов. Эфир и запись не будут остановлены программой автоматически.");
    }

    private static bool IsSupportedScript(string path) =>
        Path.GetExtension(path).Equals(".lua", StringComparison.OrdinalIgnoreCase) ||
        Path.GetExtension(path).Equals(".py", StringComparison.OrdinalIgnoreCase);

    private static string Normalize(string path)
    {
        try { return Path.GetFullPath(path.Replace('/', Path.DirectorySeparatorChar)); }
        catch { return path.Replace('/', Path.DirectorySeparatorChar); }
    }
}
