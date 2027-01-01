using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace TimStreamTools.Services;

// Own read-only media-session monitor. Never controls the existing OBS helper or player.
public sealed class MusicService : IDisposable
{
    private readonly string _directory = Path.Combine(AppDataPaths.DataDirectory, "music");
    private readonly object _gate = new();
    private Process? _monitor;
    private string? _startError;
    private DateTime _lastStartUtc = DateTime.MinValue;
    private readonly StringBuilder _stderr = new();
    private readonly HttpClient _artworkClient = new() { Timeout = TimeSpan.FromSeconds(12) };
    private string? _spotifyLookupKey;
    private string? _spotifyArtworkKey;
    private DateTime _spotifyLookupUtc = DateTime.MinValue;
    private bool _spotifyLookupRunning;
    private DateTime _spotifyWindowReadUtc = DateTime.MinValue;
    private string _spotifyWindowArtist = "";
    private string _spotifyWindowTrack = "";
    public string CoverPath(string? provider) => Path.Combine(_directory, $"cover-{NormalizeProvider(provider)}.jpg");

    public void Start()
    {
        lock (_gate)
        {
            if (_monitor is { HasExited: false }) return;
            StartLocked();
        }
    }

    private void StartLocked()
    {
        try
        {
            Directory.CreateDirectory(_directory);
            var start = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "WindowsPowerShell", "v1.0", "powershell.exe"))
            { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, RedirectStandardError = true, RedirectStandardOutput = true };
            foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(AppContext.BaseDirectory, "Assets", "MusicMonitor.ps1"), "-DataDirectory", _directory, "-ParentProcessId", Environment.ProcessId.ToString() }) start.ArgumentList.Add(arg);
            _monitor?.Dispose();
            _stderr.Clear();
            _monitor = new Process { StartInfo = start, EnableRaisingEvents = true };
            _monitor.ErrorDataReceived += (_, e) =>
            {
                if (string.IsNullOrWhiteSpace(e.Data)) return;
                lock (_gate)
                {
                    _stderr.AppendLine(e.Data);
                    _startError = e.Data.Trim();
                }
            };
            _monitor.Exited += (_, _) => WriteMonitorLog("exit", _stderr.ToString());
            _lastStartUtc = DateTime.UtcNow;
            _monitor.Start();
            _startError = null;
            _monitor.BeginErrorReadLine();
            _monitor.BeginOutputReadLine();
            WriteMonitorLog("start", null);
        }
        catch (Exception ex)
        {
            _startError = ex.Message;
            _lastStartUtc = DateTime.UtcNow;
            WriteMonitorLog("start-failed", ex.ToString());
        }
    }

    public JsonObject State(string? provider = null)
    {
        lock (_gate)
        {
            if (_monitor is null || _monitor.HasExited)
            {
                if (DateTime.UtcNow - _lastStartUtc >= TimeSpan.FromSeconds(3)) StartLocked();
                if (_monitor is null || _monitor.HasExited)
                    return Empty(_startError ?? "Монитор музыки перезапускается…");
            }
        }
        try
        {
            // The monitor replaces this file while the UI and browser sources read it.
            var path = Path.Combine(_directory, $"now-playing-{NormalizeProvider(provider)}.json");
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            if (JsonNode.Parse(reader.ReadToEnd()) is not JsonObject state) return Empty();
            var stamp = state["updatedAt"]?.GetValue<long>() ?? 0;
            if (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - stamp > 5000) return Empty("Данные музыки не обновляются. Нажмите «Переподключить».");
            if (NormalizeProvider(provider) == "spotify" && state["available"]?.GetValue<bool>() == true)
            {
                var windowMetadata = ReadSpotifyWindowMetadata();
                if (!string.IsNullOrWhiteSpace(windowMetadata.Track) && !string.IsNullOrWhiteSpace(windowMetadata.Artist))
                {
                    state["title"] = windowMetadata.Track;
                    state["artist"] = windowMetadata.Artist;
                }
                var title = state["title"]?.GetValue<string>()?.Trim() ?? "";
                var artist = state["artist"]?.GetValue<string>()?.Trim() ?? "";
                var key = $"{title}|{artist}";
                StartSpotifyArtworkLookup(title, artist, key);
                lock (_gate)
                {
                    if (_spotifyArtworkKey == key) state["coverVersion"] = key + "|catalog";
                }
            }
            return state;
        }
        catch (IOException) { return Empty(); }
        catch (UnauthorizedAccessException) { return Empty("Файл текущего трека временно недоступен. Чтение повторится автоматически."); }
        catch (System.Text.Json.JsonException) { return Empty(); }
    }

    private static JsonObject Empty(string? error = null) => new() { ["available"] = false, ["error"] = error, ["updatedAt"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
    private static string NormalizeProvider(string? provider) => string.Equals(provider, "spotify", StringComparison.OrdinalIgnoreCase) ? "spotify" : "yandex";

    private (string Artist, string Track) ReadSpotifyWindowMetadata()
    {
        lock (_gate)
        {
            if (DateTime.UtcNow - _spotifyWindowReadUtc < TimeSpan.FromMilliseconds(100))
                return (_spotifyWindowArtist, _spotifyWindowTrack);
            _spotifyWindowReadUtc = DateTime.UtcNow;
        }
        var artist = "";
        var track = "";
        try
        {
            foreach (var process in Process.GetProcessesByName("Spotify"))
            {
                using (process)
                {
                    var caption = process.MainWindowTitle?.Trim() ?? "";
                    var separator = caption.IndexOf(" - ", StringComparison.Ordinal);
                    if (separator <= 0 || separator + 3 >= caption.Length) continue;
                    artist = caption[..separator].Trim();
                    track = caption[(separator + 3)..].Trim();
                    if (artist.Length > 0 && track.Length > 0) break;
                }
            }
        }
        catch (InvalidOperationException) { }
        lock (_gate)
        {
            _spotifyWindowArtist = artist;
            _spotifyWindowTrack = track;
            return (_spotifyWindowArtist, _spotifyWindowTrack);
        }
    }

    private void StartSpotifyArtworkLookup(string title, string artist, string key)
    {
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(artist)) return;
        lock (_gate)
        {
            if (_spotifyArtworkKey == key || _spotifyLookupRunning) return;
            if (_spotifyLookupKey == key && DateTime.UtcNow - _spotifyLookupUtc < TimeSpan.FromMinutes(1)) return;
            _spotifyLookupKey = key;
            _spotifyLookupUtc = DateTime.UtcNow;
            _spotifyLookupRunning = true;
        }
        _ = Task.Run(async () =>
        {
            try
            {
                var term = Uri.EscapeDataString($"{artist} {title}");
                using var response = await _artworkClient.GetAsync($"https://itunes.apple.com/search?term={term}&entity=song&limit=10&country=RU");
                response.EnsureSuccessStatusCode();
                await using var stream = await response.Content.ReadAsStreamAsync();
                using var document = await JsonDocument.ParseAsync(stream);
                var wantedTitle = NormalizeText(title);
                var wantedArtist = NormalizeText(artist);
                string? artworkUrl = null;
                foreach (var item in document.RootElement.GetProperty("results").EnumerateArray())
                {
                    var resultTitle = item.TryGetProperty("trackName", out var trackName) ? NormalizeText(trackName.GetString() ?? "") : "";
                    var resultArtist = item.TryGetProperty("artistName", out var artistName) ? NormalizeText(artistName.GetString() ?? "") : "";
                    if (resultTitle != wantedTitle || resultArtist != wantedArtist || !item.TryGetProperty("artworkUrl100", out var artwork)) continue;
                    artworkUrl = artwork.GetString()?.Replace("100x100bb", "600x600bb", StringComparison.OrdinalIgnoreCase);
                    break;
                }
                if (string.IsNullOrWhiteSpace(artworkUrl)) return;
                var bytes = await _artworkClient.GetByteArrayAsync(artworkUrl);
                if (bytes.Length is < 1024 or > 5_000_000) return;
                var path = CoverPath("spotify");
                var temporary = path + ".catalog.tmp";
                await File.WriteAllBytesAsync(temporary, bytes);
                File.Move(temporary, path, true);
                lock (_gate) _spotifyArtworkKey = key;
                WriteMonitorLog("spotify-artwork", key);
            }
            catch (Exception ex)
            {
                WriteMonitorLog("spotify-artwork-failed", ex.GetBaseException().Message);
            }
            finally
            {
                lock (_gate) _spotifyLookupRunning = false;
            }
        });
    }

    private static string NormalizeText(string value) => Regex.Replace(value.ToLowerInvariant(), @"[^\p{L}\p{N}]", "");

    public void Restart()
    {
        lock (_gate)
        {
            DisposeLocked();
            _lastStartUtc = DateTime.MinValue;
            StartLocked();
        }
    }

    public void Dispose()
    {
        lock (_gate) DisposeLocked();
        _artworkClient.Dispose();
    }

    private void DisposeLocked()
    {
        if (_monitor is null) return;
        try { if (!_monitor.HasExited) _monitor.Kill(); }
        catch (InvalidOperationException) { }
        _monitor.Dispose(); _monitor = null;
    }

    private void WriteMonitorLog(string action, string? details)
    {
        try
        {
            Directory.CreateDirectory(_directory);
            File.AppendAllText(Path.Combine(_directory, "monitor.log"),
                $"{DateTimeOffset.Now:O}\t{action}\t{details?.Replace(Environment.NewLine, " | ") ?? "-"}{Environment.NewLine}");
        }
        catch { }
    }
}
