using System.IO;
using System.Text.Json;
using TimStreamTools.Models;

namespace TimStreamTools.Services;

public static class StudioBackupService
{
    public static string Folder => Path.Combine(AppDataPaths.DataDirectory, "backups", "studio");
    private sealed record Snapshot(string Format, int Version, DateTime CreatedUtc, List<WidgetDefinition> Widgets);
    public static void Export(string destination)
    {
        var widgets = JsonSerializer.Deserialize<List<WidgetDefinition>>(
            File.ReadAllText(Path.Combine(AppDataPaths.DataDirectory, "widgets.json")))
            ?? throw new InvalidDataException("Библиотека виджетов повреждена.");
        File.WriteAllText(destination, JsonSerializer.Serialize(new Snapshot("TimStreamTools.Widgets", 1, DateTime.UtcNow, widgets),
            new JsonSerializerOptions { WriteIndented = true }));
    }
    public static List<WidgetDefinition> Read(string path)
    {
        if (new FileInfo(path).Length > 16 * 1024 * 1024) throw new InvalidDataException("Копия превышает 16 МБ.");
        var snapshot = JsonSerializer.Deserialize<Snapshot>(File.ReadAllText(path));
        if (snapshot is null || snapshot.Format != "TimStreamTools.Widgets" || snapshot.Version != 1 || snapshot.Widgets is null)
            throw new InvalidDataException("Это не резервная копия виджетов Tim Stream Tools.");
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var w in snapshot.Widgets)
            if (w is null || string.IsNullOrWhiteSpace(w.Id) || !ids.Add(w.Id) ||
                w.Id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || w.Id is "." or ".." ||
                string.IsNullOrWhiteSpace(w.Kind) || w.Width is < 1 or > 16384 || w.Height is < 1 or > 16384)
                throw new InvalidDataException("В копии есть некорректные или повторяющиеся виджеты.");
        return snapshot.Widgets;
    }
    public static string CreateSafetyCopy()
    {
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, $"before-restore-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.json");
        Export(path);
        return path;
    }
}
