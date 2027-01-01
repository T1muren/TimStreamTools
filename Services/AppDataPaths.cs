using System.IO;
using System.Text.Json;

namespace TimStreamTools.Services;

public static class AppDataPaths
{
    public static string DataDirectory
    {
        get
        {
            var overrideDirectory = Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_DATA");
            return string.IsNullOrWhiteSpace(overrideDirectory)
                ? Path.Combine(AppContext.BaseDirectory, "data")
                : Path.GetFullPath(overrideDirectory);
        }
    }

    public static void EnsureInitialized()
    {
        var target = DataDirectory;
        Directory.CreateDirectory(target);
        foreach (var folder in new[] { "custom-widgets", "music", "dbd-icons", "camera", "camera\\luts", "logs", "backups", "backups\\obs-scripts" })
            Directory.CreateDirectory(Path.Combine(target, folder));

        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_DATA")))
        {
            var previous = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tim Stream Tools", "data");
            var marker = Path.Combine(target, "portable-data-migrated.v1");
            if (!File.Exists(marker))
            {
                if (Directory.Exists(previous)) CopyLegacyData(previous, target);
                File.WriteAllText(marker, "Portable data folder initialized. Existing user data was imported without overwriting files.");
            }
        }

        var options = Path.Combine(target, "install-options.json");
        if (!File.Exists(options))
            File.WriteAllText(options, JsonSerializer.Serialize(new InstallOptions(), new JsonSerializerOptions { WriteIndented = true }));

        var readme = Path.Combine(target, "README.txt");
        if (!File.Exists(readme))
            File.WriteAllText(readme, "Tim Stream Tools portable data. Keep this folder next to the program to preserve widgets and settings.");
    }

    private static void CopyLegacyData(string sourceRoot, string targetRoot)
    {
        var pending = new Stack<string>();
        pending.Push(sourceRoot);
        while (pending.Count > 0)
        {
            var sourceDirectory = pending.Pop();
            var relativeDirectory = Path.GetRelativePath(sourceRoot, sourceDirectory);
            if (relativeDirectory.Split(Path.DirectorySeparatorChar).Any(x => x.Equals("preview-cache", StringComparison.OrdinalIgnoreCase))) continue;
            var info = new DirectoryInfo(sourceDirectory);
            if (info.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
            var targetDirectory = relativeDirectory == "." ? targetRoot : Path.Combine(targetRoot, relativeDirectory);
            Directory.CreateDirectory(targetDirectory);
            foreach (var child in Directory.EnumerateDirectories(sourceDirectory)) pending.Push(child);
            foreach (var sourceFile in Directory.EnumerateFiles(sourceDirectory))
            {
                var targetFile = Path.Combine(targetDirectory, Path.GetFileName(sourceFile));
                if (!File.Exists(targetFile)) File.Copy(sourceFile, targetFile, overwrite: false);
            }
        }
    }
}
