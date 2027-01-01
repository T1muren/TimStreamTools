using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace TimStreamTools.Services;

// Only disposable browser cache and explicitly named application logs are eligible.
internal static class AppDataMaintenance
{
    private static readonly string[] LogPaths = ["obs-refresh.log", "webview2-recovery.log", "shutdown.log", "logs/fatal.log", "music/monitor.log"];
    private static readonly string[] CachePaths = ["Default/Cache", "Default/Code Cache", "Default/GPUCache", "GPUCache", "ShaderCache", "GrShaderCache", "DawnCache"];
    private const long MaximumLogBytes = 2 * 1024 * 1024;
    private const int RetainedLogBytes = 512 * 1024;
    private static int _running;

    public static void Clean(string dataDirectory, bool includeBrowserCache)
    {
        if (Interlocked.Exchange(ref _running, 1) != 0) return;
        try
        {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataDirectory));
            if (!Directory.Exists(root) || HasLinkInPath(root)) return;
            var now = DateTime.UtcNow;
            foreach (var relative in LogPaths)
            {
                var path = SafePath(root, relative);
                if (path is null) continue;
                Try(() => CleanLog(path, now));
            }
            if (!includeBrowserCache) return;
            foreach (var path in Directory.EnumerateDirectories(root, "preview-cache-recovery-*", SearchOption.TopDirectoryOnly))
            {
                var match = Regex.Match(Path.GetFileName(path), @"^preview-cache-recovery-(\d+)-(\d+)$");
                if (!match.Success || !int.TryParse(match.Groups[1].Value, out var processId) || IsAlive(processId)) continue;
                var safe = SafePath(root, Path.GetFileName(path));
                if (safe is not null) Try(() => DeleteCacheTree(safe, null));
            }
            foreach (var relative in CachePaths)
            {
                var path = SafePath(root, "preview-cache/" + relative);
                if (path is not null) Try(() => DeleteCacheTree(path, now.AddDays(-7)));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        finally { Volatile.Write(ref _running, 0); }
    }

    private static string? SafePath(string root, string relative)
    {
        var path = Path.GetFullPath(Path.Combine(root, relative));
        return path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && !HasLinkInPath(path) ? path : null;
    }

    private static bool HasLinkInPath(string path)
    {
        for (var current = path; !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
            if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return true;
        return false;
    }

    private static bool IsAlive(int processId)
    {
        try { using var process = Process.GetProcessById(processId); return !process.HasExited; }
        catch (ArgumentException) { return false; }
        catch { return true; } // If ownership cannot be checked, leave the cache alone.
    }

    private static void DeleteCacheTree(string path, DateTime? olderThan)
    {
        if (!Directory.Exists(path) || HasLinkInPath(path)) return;
        foreach (var file in Directory.EnumerateFiles(path))
            Try(() => { if (!HasLinkInPath(file) && (olderThan is null || File.GetLastWriteTimeUtc(file) < olderThan)) File.Delete(file); });
        foreach (var child in Directory.EnumerateDirectories(path)) Try(() => DeleteCacheTree(child, olderThan));
        // Never use recursive deletion: junctions and locked files must remain untouched.
        if (!Directory.EnumerateFileSystemEntries(path).Any()) Directory.Delete(path, recursive: false);
    }

    private static void CleanLog(string path, DateTime now)
    {
        if (!File.Exists(path)) return;
        if (File.GetLastWriteTimeUtc(path) < now.AddDays(-14)) { File.Delete(path); return; }
        if (new FileInfo(path).Length <= MaximumLogBytes) return;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        if (stream.Length <= MaximumLogBytes) return;
        stream.Seek(-RetainedLogBytes, SeekOrigin.End);
        var tail = new byte[RetainedLogBytes];
        stream.ReadExactly(tail);
        // Discard the partial first UTF-8 line, keeping the newest complete records.
        var newline = Array.IndexOf(tail, (byte)'\n');
        var start = newline + 1;
        if (newline < 0)
            while (start < tail.Length && (tail[start] & 0xC0) == 0x80) start++;
        stream.Position = 0;
        stream.Write(tail.AsSpan(start));
        stream.SetLength(tail.Length - start);
    }

    private static void Try(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
