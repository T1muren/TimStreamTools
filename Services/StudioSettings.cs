using System.IO;
using System.Text.Json;

namespace TimStreamTools.Services;

public sealed record StudioSettings(bool PausePreviewWhenMinimized = true, bool DisablePreview = false)
{
    private static string FilePath => Path.Combine(AppDataPaths.DataDirectory, "studio-settings.json");
    public static StudioSettings Load()
    {
        try { return JsonSerializer.Deserialize<StudioSettings>(File.ReadAllText(FilePath)) ?? new(); }
        catch (IOException) { return new(); }
        catch (JsonException) { return new(); }
    }
    public void Save()
    {
        Directory.CreateDirectory(AppDataPaths.DataDirectory);
        File.WriteAllText(FilePath + ".tmp", JsonSerializer.Serialize(this));
        File.Move(FilePath + ".tmp", FilePath, true);
    }
}
