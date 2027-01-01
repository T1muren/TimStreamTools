using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TimStreamTools.Services;

internal sealed record ObsPluginDefinition(string Name, string Dll, string Repository, string LogName);
internal sealed record ObsPluginInstallation(ObsPluginDefinition Definition, string? DllPath, string Version)
{
    public string Name => Definition.Name;
    public string Installed => DllPath is null ? "Не установлен" : string.IsNullOrEmpty(Version) ? "Версия неизвестна" : Version;
}
internal sealed record ObsPluginAsset(string Name, string Url, long Size, string? Sha256)
{
    public bool IsInstaller => Path.GetExtension(Name).ToLowerInvariant() is ".exe" or ".msi";
    public override string ToString() => $"{Name} · {Size / 1048576d:0.#} МБ";
}
internal sealed record ObsPluginRelease(string Tag, string Notes, DateTimeOffset Published, IReadOnlyList<ObsPluginAsset> Assets);
internal sealed record ObsPluginDownload(string Path, string Sha256, ObsPluginAsset Asset);

internal sealed class ObsPluginManager
{
    internal static readonly ObsPluginDefinition[] Catalog =
    [
        new("Move Transition", "move-transition.dll", "exeldro/obs-move-transition", "Move Transition"),
        new("ShaderFilter", "obs-shaderfilter.dll", "exeldro/obs-shaderfilter", "obs-shaderfilter"),
        new("Source Clone", "source-clone.dll", "exeldro/obs-source-clone", "Source Clone"),
        new("Freeze Filter", "freeze-filter.dll", "exeldro/obs-freeze-filter", "Freeze Filter"),
        new("Gradient Source", "gradient-source.dll", "exeldro/obs-gradient-source", "Gradient Source"),
        new("Advanced Scene Switcher", "advanced-scene-switcher.dll", "WarmUpTill/SceneSwitcher", "adv-ss"),
        new("Composite Blur", "obs-composite-blur.dll", "FiniteSingularity/obs-composite-blur", "Composite Blur"),
        new("Advanced Masks", "obs-advanced-masks.dll", "FiniteSingularity/obs-advanced-masks", "Advanced Masks"),
        new("Retro Effects", "obs-retro-effects.dll", "FiniteSingularity/obs-retro-effects", "Retro Effects"),
        new("Stroke / Glow / Shadow", "obs-stroke-glow-shadow.dll", "FiniteSingularity/obs-stroke-glow-shadow", "Stroke Glow Shadow"),
        new("3D Effect", "3d-effect.dll", "exeldro/obs-3d-effect", "3D Effect"),
        new("Aitum Stream Suite", "aitum-stream-suite.dll", "Aitum/obs-aitum-stream-suite", "Aitum Stream Suite"),
        new("Multiple RTMP Outputs", "obs-multi-rtmp.dll", "sorayuki/obs-multi-rtmp", "obs-multi-rtmp"),
        new("Noise", "obs-noise.dll", "FiniteSingularity/obs-noise", "obs-noise"),
        new("Scene Notes Dock", "scene-notes-dock.dll", "exeldro/obs-scene-notes-dock", "Scene Notes Dock"),
        new("SVG Source", "svg-source.dll", "FiniteSingularity/svg-source", "svg-source"),
        new("Tuna", "tuna.dll", "univrsal/tuna", "tuna")
    ];
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = true }) { Timeout = TimeSpan.FromMinutes(10) };
    private readonly HttpClient _http;
    internal ObsPluginManager(HttpClient? http = null) => _http = http ?? Http;
    internal static string Folder => Path.Combine(AppDataPaths.DataDirectory, "obs-plugins");
    private static string SettingsPath => Path.Combine(Folder, "obs-path.json");
    private static string ProgramDataPlugins => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "obs-studio", "plugins");

    internal static string? FindObsRoot()
    {
        try
        {
            var saved = JsonSerializer.Deserialize<string>(File.ReadAllText(SettingsPath));
            if (IsObsRoot(saved)) return saved;
        }
        catch (Exception ex) when (ex is IOException or JsonException) { }
        foreach (var process in Process.GetProcessesByName("obs64"))
        {
            try
            {
                var file = process.MainModule?.FileName;
                var root = file is null ? null : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));
                if (IsObsRoot(root)) return root;
            }
            catch (Exception) { /* An elevated OBS may not expose its path. */ }
            finally { process.Dispose(); }
        }
        var standard = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "obs-studio");
        return IsObsRoot(standard) ? standard : null;
    }
    internal static bool IsObsRoot(string? root) => !string.IsNullOrWhiteSpace(root) && File.Exists(Path.Combine(root, "bin", "64bit", "obs64.exe"));
    internal static bool IsPortable(string root) => File.Exists(Path.Combine(root, "portable_mode.txt")) || File.Exists(Path.Combine(root, "bin", "64bit", "portable_mode.txt"));
    internal static string ObsVersion(string root) => FileVersionInfo.GetVersionInfo(Path.Combine(root, "bin", "64bit", "obs64.exe")).ProductVersion ?? "";
    internal static void SaveObsPath(string exe)
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(exe)!, "..", ".."));
        if (!Path.GetFileName(exe).Equals("obs64.exe", StringComparison.OrdinalIgnoreCase) || !IsObsRoot(root)) throw new InvalidDataException("Выберите bin\\64bit\\obs64.exe из установленного OBS.");
        Directory.CreateDirectory(Folder); File.WriteAllText(SettingsPath, JsonSerializer.Serialize(root));
    }
    internal static bool ObsRunning()
    {
        var processes = Process.GetProcessesByName("obs64");
        try { return processes.Length > 0; } finally { foreach (var process in processes) process.Dispose(); }
    }
    internal static Version? NumericVersion(string? text)
    {
        var match = Regex.Match(text ?? "", @"\d+\.\d+(?:\.\d+)?(?:\.\d+)?");
        if (!Version.TryParse(match.Value, out var version)) return null;
        return new Version(version.Major, version.Minor, Math.Max(0, version.Build), Math.Max(0, version.Revision));
    }
    internal static string UpdateStatus(ObsPluginInstallation installation, ObsPluginRelease release)
    {
        if (installation.DllPath is null) return "Можно установить";
        var current = NumericVersion(installation.Version); var latest = NumericVersion(release.Tag);
        return current is null || latest is null ? "Сравните версии" : latest > current ? "Есть обновление" : latest == current ? "Актуальная" : "Установлена новее";
    }
    internal static IReadOnlyList<ObsPluginInstallation> Inventory(string root)
    {
        if (!IsObsRoot(root)) throw new DirectoryNotFoundException("Не найдена папка OBS.");
        var dirs = PluginSearchDirectories(root, ObsVersion(root), IsPortable(root), ProgramDataPlugins);
        return Catalog.Select(plugin =>
        {
            var file = dirs.Select(dir => Path.Combine(dir, plugin.Dll)).FirstOrDefault(File.Exists);
            var version = file is null ? "" : FileVersionInfo.GetVersionInfo(file).ProductVersion ?? FileVersionInfo.GetVersionInfo(file).FileVersion ?? "";
            if (NumericVersion(version) is { Major: 0, Minor: 0, Build: 0 }) version = "";
            return new ObsPluginInstallation(plugin, file, version);
        }).ToArray();
    }
    internal static IReadOnlyList<string> PluginSearchDirectories(string root, string obsVersion, bool portable, string sharedPlugins)
    {
        var dirs = new List<string>();
        void AddPackages(string parent, bool flat)
        {
            if (!Directory.Exists(parent)) return;
            foreach (var plugin in Directory.EnumerateDirectories(parent).Order(StringComparer.OrdinalIgnoreCase))
                dirs.Add(flat ? plugin : Path.Combine(plugin, "bin", "64bit"));
        }
        // OBS 33 tries its flat layout before legacy copies, regardless of their versions.
        if (NumericVersion(obsVersion)?.Major >= 33)
            AddPackages(portable ? Path.Combine(root, "plugins") : sharedPlugins, true);
        dirs.Add(Path.Combine(root, "obs-plugins", "64bit"));
        AddPackages(Path.Combine(root, "data", "plugins"), false);
        if (!portable) AddPackages(sharedPlugins, false);
        return dirs.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
    internal static IReadOnlyList<ObsPluginInstallation> UnknownInstallations(string root)
    {
        if (!IsObsRoot(root)) throw new DirectoryNotFoundException("Не найдена папка OBS.");
        var core = new HashSet<string>(("aja-output-ui aja coreaudio-encoder decklink-captions decklink-output-ui decklink frontend-tools image-source obs-browser obs-ffmpeg obs-filters obs-nvenc obs-outputs obs-qsv11 obs-text obs-transitions obs-vst obs-webrtc obs-websocket obs-x264 rtmp-services text-freetype2 vlc-video win-capture win-dshow win-wasapi chrome_elf libcef libEGL libGLESv2 advanced-scene-switcher-lib").Split(' '), StringComparer.OrdinalIgnoreCase);
        var known = Catalog.Select(item => item.Dll).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return PluginSearchDirectories(root, ObsVersion(root), IsPortable(root), ProgramDataPlugins)
            .Where(Directory.Exists).SelectMany(dir => Directory.EnumerateFiles(dir, "*.dll"))
            .Where(file => !known.Contains(Path.GetFileName(file)) && !core.Contains(Path.GetFileNameWithoutExtension(file))
                && !UpdatedByStreamDeck(Path.GetFileName(file)))
            .DistinctBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .Select(file => new ObsPluginInstallation(new(Path.GetFileNameWithoutExtension(file), Path.GetFileName(file), "", ""), file,
                FileVersionInfo.GetVersionInfo(file).ProductVersion ?? FileVersionInfo.GetVersionInfo(file).FileVersion ?? ""))
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }
    internal static IReadOnlyList<string> UntrackedDlls(string root) => UnknownInstallations(root).Select(item => item.Definition.Dll).ToArray();
    internal static bool UpdatedByStreamDeck(string dll) =>
        Regex.IsMatch(dll, @"^StreamDeckPlugin(?:OBS32|Qt5|Qt6)?\.dll$", RegexOptions.IgnoreCase);
    internal static bool CompatibleAsset(string name, string obsVersion, bool hasLegacyVariants)
    {
        var lower = name.ToLowerInvariant(); var major = NumericVersion(obsVersion)?.Major;
        if (lower.StartsWith("obs-portable-", StringComparison.Ordinal)) return false; // Full OBS bundle, not a plugin package.
        if (lower.Contains("arm64") || lower.Contains("x86.") || lower.Contains("win32") || lower.Contains("32bit")) return false;
        if (!Regex.IsMatch(lower, @"(?:windows?|win64|win-x64).*\.(exe|msi|zip)$")) return false;
        if (major is null) return !hasLegacyVariants && !lower.Contains("obs33") && !lower.Contains("obs32");
        if (major < 33 && Regex.IsMatch(lower, @"obs[-_]?33")) return false;
        if (major >= 33 && Regex.IsMatch(lower, @"obs[-_]?(?:32|30[-_]32)")) return false;
        if (hasLegacyVariants && lower.Contains("legacy") != (major < 33)) return false;
        return true;
    }
    internal async Task<ObsPluginRelease> CheckAsync(ObsPluginDefinition plugin, CancellationToken token)
    {
        if (!Catalog.Contains(plugin)) throw new InvalidDataException("Неизвестный источник плагина.");
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{plugin.Repository}/releases/latest");
        request.Headers.UserAgent.ParseAdd("TimStreamTools/1.0.0"); request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(25));
        using var response = await _http.SendAsync(request, timeout.Token);
        if ((int)response.StatusCode is 403 or 429) throw new IOException("Лимит GitHub API. Повторите проверку позже.");
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
        var data = json.RootElement;
        if (data.GetProperty("prerelease").GetBoolean() || data.GetProperty("draft").GetBoolean()) throw new InvalidDataException("Предварительный выпуск пропущен.");
        var assets = data.GetProperty("assets").EnumerateArray().Select(asset =>
        {
            var digest = asset.TryGetProperty("digest", out var d) ? d.GetString() : null;
            return new ObsPluginAsset(asset.GetProperty("name").GetString() ?? "", asset.GetProperty("browser_download_url").GetString() ?? "", asset.GetProperty("size").GetInt64(), digest?.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) == true ? digest[7..] : null);
        }).Where(asset => ValidAssetUrl(plugin, asset.Url)).ToArray();
        return new(data.GetProperty("tag_name").GetString() ?? "", data.GetProperty("body").GetString() ?? "Нет описания изменений.", data.GetProperty("published_at").GetDateTimeOffset(), assets);
    }
    internal static bool ValidAssetUrl(ObsPluginDefinition plugin, string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) && uri.AbsolutePath.StartsWith('/' + plugin.Repository + "/releases/download/", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(uri.UserInfo);

    internal async Task<ObsPluginDownload> DownloadAsync(ObsPluginDefinition plugin, ObsPluginRelease release, ObsPluginAsset asset, IProgress<string> progress, CancellationToken token)
    {
        if (!Catalog.Contains(plugin) || !release.Assets.Contains(asset) || !ValidAssetUrl(plugin, asset.Url)) throw new InvalidDataException("Пакет не принадлежит официальному выпуску.");
        var name = Path.GetFileName(asset.Name);
        if (name != asset.Name || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || Path.GetExtension(name).ToLowerInvariant() is not (".exe" or ".msi" or ".zip")) throw new InvalidDataException("Неподдерживаемое имя пакета.");
        if (asset.Size <= 0 || asset.Size > 1024L * 1024 * 1024) throw new InvalidDataException("Размер пакета должен быть не более 1 ГБ.");
        var folder = Path.Combine(Folder, "downloads", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, name); var temporary = file + ".part";
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, asset.Url); request.Headers.UserAgent.ParseAdd("TimStreamTools/1.0.0");
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token); response.EnsureSuccessStatusCode();
            var host = response.RequestMessage?.RequestUri?.Host ?? "";
            if (host != "github.com" && host != "release-assets.githubusercontent.com" && host != "objects.githubusercontent.com") throw new InvalidDataException("Неожиданный сервер загрузки.");
            await using (var source = await response.Content.ReadAsStreamAsync(token))
            await using (var target = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            {
                var buffer = new byte[81920]; long total = 0; var last = -1;
                int count;
                while ((count = await source.ReadAsync(buffer, token)) > 0)
                {
                    total += count; if (total > asset.Size) throw new InvalidDataException("Размер загрузки не совпадает с выпуском.");
                    await target.WriteAsync(buffer.AsMemory(0, count), token);
                    var percent = (int)(100 * total / asset.Size);
                    if (percent != last) { last = percent; progress.Report($"Скачивание: {percent}% · {total / 1048576d:0.#} МБ"); }
                }
                if (total != asset.Size) throw new InvalidDataException("Файл скачан не полностью.");
            }
            await using var input = File.OpenRead(temporary);
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(input, token));
            if (asset.Sha256 is not null && !hash.Equals(asset.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Контрольная сумма автора не совпала.");
            input.Close(); File.Move(temporary, file);
            File.WriteAllText(file + ".json", JsonSerializer.Serialize(new { plugin.Repository, release.Tag, asset.Url, SHA256 = hash }, new JsonSerializerOptions { WriteIndented = true }));
            return new(file, hash, asset);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    internal static string Backup(ObsPluginInstallation plugin, string root)
    {
        var folder = Path.Combine(Folder, "backups", DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..6]); Directory.CreateDirectory(folder);
        void CopyTree(string source, string destination)
        {
            if (!Directory.Exists(source) || File.GetAttributes(source).HasFlag(FileAttributes.ReparsePoint)) return;
            Directory.CreateDirectory(destination);
            foreach (var file in Directory.EnumerateFiles(source))
            {
                if (File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint)) continue;
                File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), false);
            }
            foreach (var child in Directory.EnumerateDirectories(source)) CopyTree(child, Path.Combine(destination, Path.GetFileName(child)));
        }
        if (plugin.DllPath is not null)
        {
            File.Copy(plugin.DllPath, Path.Combine(folder, plugin.Definition.Dll));
            var stem = Path.GetFileNameWithoutExtension(plugin.Definition.Dll);
            foreach (var companion in Directory.EnumerateFiles(Path.GetDirectoryName(plugin.DllPath)!, stem + "-*.dll"))
                File.Copy(companion, Path.Combine(folder, Path.GetFileName(companion)));
            foreach (var (source, label) in new[]
            {
                (Path.Combine(root, "data", "obs-plugins", stem), "legacy-data"),
                (Path.Combine(ProgramDataPlugins, stem), "programdata-plugin"),
                (Path.Combine(root, "data", "plugins", stem), "obs-plugin")
            }) CopyTree(source, Path.Combine(folder, label));
            var config = IsPortable(root) ? Path.Combine(root, "config", "obs-studio", "plugin_config") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "obs-studio", "plugin_config");
            CopyTree(config, Path.Combine(folder, "plugin-settings"));
        }
        File.WriteAllText(Path.Combine(folder, "backup.json"), JsonSerializer.Serialize(new { plugin.Name, plugin.DllPath, plugin.Version, ObsRoot = root, Created = DateTimeOffset.Now }));
        return folder;
    }
    internal static async Task<string> InstallAsync(ObsPluginDownload download, ObsPluginInstallation plugin, string root)
    {
        if (!IsObsRoot(root)) throw new InvalidOperationException("Сначала выберите OBS.");
        if (ObsRunning()) throw new InvalidOperationException("Закройте OBS перед установкой. Программа сама OBS не закрывает.");
        if (!download.Asset.IsInstaller) throw new InvalidOperationException("Этот пакет — ZIP-архив. Скачайте установщик EXE/MSI, если автор его предоставляет.");
        if (IsPortable(root)) throw new InvalidOperationException("Для портативного OBS скачайте ZIP-пакет и установите в его папку. Обычный установщик может выбрать другой OBS.");
        var full = Path.GetFullPath(download.Path);
        if (!full.StartsWith(Path.GetFullPath(Path.Combine(Folder, "downloads")) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Неизвестный файл загрузки.");
        await using (var stream = File.OpenRead(full))
            if (!Convert.ToHexString(await SHA256.HashDataAsync(stream)).Equals(download.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Скачанный файл изменился. Скачайте его заново.");
        var backup = await Task.Run(() => Backup(plugin, root));
        if (ObsRunning()) throw new InvalidOperationException("OBS снова запущен. Закройте его перед установкой.");
        var start = Path.GetExtension(full).Equals(".msi", StringComparison.OrdinalIgnoreCase)
            ? new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe"), "/i \"" + full + "\"") { UseShellExecute = true }
            : new ProcessStartInfo(full) { UseShellExecute = true };
        using var process = Process.Start(start) ?? throw new IOException("Не удалось запустить установщик.");
        await process.WaitForExitAsync();
        if (process.ExitCode is not (0 or 3010 or 1641)) throw new IOException($"Установщик завершён с кодом {process.ExitCode}. Резервная копия: {backup}");
        return backup;
    }
}
