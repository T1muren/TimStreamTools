using System.IO;
using System.Text.Json;

namespace TimStreamTools.Services;

public sealed class InstallOptions
{
    public bool BasicWidgets { get; set; } = true;
    public bool MusicWidget { get; set; } = true;
    public bool InputWidgets { get; set; } = true;
    public bool ClockWidget { get; set; } = true;
    public bool DbdRoulettes { get; set; } = true;
    public bool AudienceRoulettes { get; set; } = true;
    public bool CameraTools { get; set; } = true;
    public bool ObsTools { get; set; } = true;

    public static InstallOptions Load()
    {
        var path = Path.Combine(AppDataPaths.DataDirectory, "install-options.json");
        if (!File.Exists(path)) return new InstallOptions();

        try
        {
            return JsonSerializer.Deserialize<InstallOptions>(File.ReadAllText(path), new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            }) ?? new InstallOptions();
        }
        catch
        {
            // A damaged optional file must never prevent the studio from starting.
            return new InstallOptions();
        }
    }
}
