using System.IO;
using System.Text.Json;

namespace TimStreamTools.Services;

internal sealed record ObsPluginSetEntry(string Dll, string Name, string LastVersion,
    DateTimeOffset? FirstSeenUtc, DateTimeOffset? LastSeenUtc, bool Restore = false);
internal sealed record ObsPluginSetSnapshot(string Format, int Version, List<ObsPluginSetEntry> Plugins);

// The set contains identities and history only, never executable paths or download URLs.
internal sealed class ObsPluginSetStore(string? path = null)
{
    internal string PathName { get; } = path ?? Path.Combine(ObsPluginManager.Folder, "my-plugins.json");
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    internal ObsPluginSetSnapshot Load()
    {
        if (!File.Exists(PathName)) return Empty();
        try { return Read(PathName); }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException)
        {
            if (File.Exists(PathName + ".bak")) return Read(PathName + ".bak");
            throw new InvalidDataException("Не удалось прочитать мой набор плагинов. Файл сохранён без изменений; импортируйте исправную копию.", ex);
        }
    }
    internal static ObsPluginSetSnapshot Empty() => new("TimStreamTools.ObsPluginSet", 1, []);
    internal static ObsPluginSetSnapshot Read(string path)
    {
        if (new FileInfo(path).Length > 2 * 1024 * 1024) throw new InvalidDataException("Файл набора больше 2 МБ.");
        var snapshot = JsonSerializer.Deserialize<ObsPluginSetSnapshot>(File.ReadAllText(path));
        Validate(snapshot);
        return snapshot!;
    }
    private static void Validate(ObsPluginSetSnapshot? snapshot)
    {
        if (snapshot is null || snapshot.Format != "TimStreamTools.ObsPluginSet" || snapshot.Version != 1 ||
            snapshot.Plugins is null || snapshot.Plugins.Count > 1000) throw new InvalidDataException("Это не поддерживаемый набор плагинов Tim Stream Tools.");
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in snapshot.Plugins)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.Dll) || entry.Dll.Length > 200 ||
                Path.GetFileName(entry.Dll) != entry.Dll || entry.Dll.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                !entry.Dll.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || !ids.Add(entry.Dll) ||
                string.IsNullOrWhiteSpace(entry.Name) || entry.Name.Length > 250 || entry.Name.Any(char.IsControl) ||
                entry.LastVersion is null || entry.LastVersion.Length > 120 || entry.LastVersion.Any(char.IsControl) ||
                entry.FirstSeenUtc > entry.LastSeenUtc)
                throw new InvalidDataException("В наборе есть некорректные или повторяющиеся плагины.");
        }
    }
    internal void Save(ObsPluginSetSnapshot snapshot)
    {
        Validate(snapshot);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(PathName))!);
        // Do not replace the last valid backup with a damaged primary file.
        if (File.Exists(PathName))
        {
            try { Read(PathName); File.Copy(PathName, PathName + ".bak", true); }
            catch (Exception ex) when (ex is JsonException or InvalidDataException) { }
        }
        WriteAtomic(PathName, snapshot);
    }
    internal static void Export(string destination, ObsPluginSetSnapshot snapshot)
    {
        Validate(snapshot); WriteAtomic(destination, snapshot);
    }
    private static void WriteAtomic(string destination, ObsPluginSetSnapshot snapshot)
    {
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(snapshot, JsonOptions));
            File.Move(temporary, destination, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    internal static ObsPluginSetSnapshot Observe(ObsPluginSetSnapshot snapshot, IEnumerable<ObsPluginInstallation> inventory, DateTimeOffset now)
    {
        Validate(snapshot);
        var entries = snapshot.Plugins.ToDictionary(entry => entry.Dll, StringComparer.OrdinalIgnoreCase);
        foreach (var plugin in inventory.Where(plugin => plugin.DllPath is not null))
        {
            entries.TryGetValue(plugin.Definition.Dll, out var old);
            entries[plugin.Definition.Dll] = new(plugin.Definition.Dll, plugin.Name,
                string.IsNullOrWhiteSpace(plugin.Version) ? old?.LastVersion ?? "" : plugin.Version,
                old?.FirstSeenUtc ?? now, now, old?.Restore ?? false);
        }
        var result = snapshot with { Plugins = entries.Values.OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase).ToList() };
        Validate(result); return result;
    }
    internal static ObsPluginSetSnapshot Merge(ObsPluginSetSnapshot local, ObsPluginSetSnapshot imported)
    {
        Validate(local); Validate(imported);
        var entries = local.Plugins.ToDictionary(entry => entry.Dll, StringComparer.OrdinalIgnoreCase);
        foreach (var entry in imported.Plugins)
        {
            if (!entries.TryGetValue(entry.Dll, out var old)) { entries[entry.Dll] = entry; continue; }
            var recent = entry.LastSeenUtc > old.LastSeenUtc ? entry : old;
            entries[entry.Dll] = recent with
            {
                FirstSeenUtc = new[] { old.FirstSeenUtc, entry.FirstSeenUtc }.Where(date => date.HasValue).Min(),
                LastVersion = string.IsNullOrEmpty(recent.LastVersion) ? (recent == old ? entry.LastVersion : old.LastVersion) : recent.LastVersion,
                Restore = old.Restore || entry.Restore
            };
        }
        var result = local with { Plugins = entries.Values.OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase).ToList() };
        Validate(result); return result;
    }
}
