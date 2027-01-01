using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace TimStreamTools.Services;

public sealed record ObsBackupSummary(
    string ConfigDirectory,
    bool Exists,
    int SceneCollections,
    int Profiles,
    int Files,
    long Bytes);

public sealed record ObsBackupResult(
    string ArchivePath,
    int Files,
    long Bytes,
    IReadOnlyList<string> SkippedFiles,
    string? SafetyBackupPath = null, int PluginCount = 0, int VstCount = 0);

public sealed record ObsBackupProgress(
    string Phase,
    int FilesDone,
    int FilesTotal,
    long BytesDone,
    long BytesTotal,
    string? CurrentFile = null,
    double? ExportPercent = null);

public sealed record ObsProcessSession(
    int ProcessId,
    string ExecutablePath,
    string WorkingDirectory,
    string ConfigDirectory,
    bool IsPortable,
    bool RequiresElevation);

public sealed class ObsBackupService
{
    private const string ManifestName = "tim-stream-tools-obs-backup.json";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly Func<bool> _isObsRunning;
    internal ObsPluginBackup? Plugins { get; set; }
    internal string? VstRoot { get; set; }

    public string ConfigDirectory { get; }

    public string DefaultBackupDirectory { get; }

    public ObsBackupService(string? configDirectory = null, string? backupDirectory = null, Func<bool>? isObsRunning = null)
    {
        ConfigDirectory = configDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "obs-studio");
        DefaultBackupDirectory = backupDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Tim Stream Tools", "OBS Backups");
        _isObsRunning = isObsRunning ?? (() => FindRunningObs() is not null);
        if (string.Equals(Path.GetFullPath(ConfigDirectory), StandardConfigDirectory(), StringComparison.OrdinalIgnoreCase))
            VstRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Steinberg","VstPlugins");
        if (string.Equals(Path.GetFullPath(ConfigDirectory), StandardConfigDirectory(), StringComparison.OrdinalIgnoreCase)
            && FindStandardObsExecutable() is string exe
            && int.TryParse(FileVersionInfo.GetVersionInfo(exe).ProductVersion?.Split('.')[0], out var major))
            Plugins = new ObsPluginBackup(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"obs-studio","plugins"),
                Path.GetFullPath(Path.Combine(Path.GetDirectoryName(exe)!,"..","..")),major);
    }

    public bool IsObsRunning() => _isObsRunning();

    public static ObsProcessSession? FindRunningObs()
    {
        var candidates = new List<(int Id, string Executable, string Config, bool Visible, DateTime Started, bool RequiresElevation)>();
        var standardExecutable = FindStandardObsExecutable();
        foreach (var processName in new[] { "obs64", "obs32" })
        {
            foreach (var process in Process.GetProcessesByName(processName))
            {
                using (process)
                {
                    try
                    {
                        var executable = process.MainModule?.FileName;
                        if (string.IsNullOrWhiteSpace(executable)) continue;
                        var config = ResolveConfigDirectoryForExecutable(executable, out var portable);
                        if (portable) continue;
                        candidates.Add((process.Id, executable, config, process.MainWindowHandle != IntPtr.Zero, process.StartTime, false));
                    }
                    catch
                    {
                        if (standardExecutable is not null)
                            candidates.Add((process.Id, standardExecutable, StandardConfigDirectory(), SafeHasWindow(process), SafeStartTime(process), true));
                    }
                }
            }
        }
        var selected = candidates.OrderByDescending(x => x.Visible).ThenByDescending(x => x.Started).FirstOrDefault();
        if (selected.Id == 0) return null;
        return new ObsProcessSession(selected.Id, selected.Executable, Path.GetDirectoryName(selected.Executable)!, selected.Config, false, selected.RequiresElevation);
    }

    public static bool IsProcessRunning(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return !process.HasExited;
        }
        catch { return false; }
    }

    public static async Task<bool> CloseObsAsync(ObsProcessSession session, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        if (session.RequiresElevation)
            return await CloseObsElevatedAsync(session, timeout, cancellationToken);
        try
        {
            using var process = Process.GetProcessById(session.ProcessId);
            var executable = process.MainModule?.FileName;
            if (string.IsNullOrWhiteSpace(executable)
                || !Path.GetFullPath(executable).Equals(Path.GetFullPath(session.ExecutablePath), StringComparison.OrdinalIgnoreCase)) return false;
            if (!RequestGracefulClose(process)) return false;
            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutSource.CancelAfter(timeout);
            try { await process.WaitForExitAsync(timeoutSource.Token); }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return false; }
            return true;
        }
        catch { return false; }
    }

    public static Process? RestartObs(ObsProcessSession session) => Process.Start(new ProcessStartInfo(session.ExecutablePath)
    {
        WorkingDirectory = session.WorkingDirectory,
        UseShellExecute = true,
        Verb = session.RequiresElevation ? "runas" : ""
    });

    public static int RunElevatedCloseHelper(int processId, string expectedExecutable, TimeSpan timeout)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            var actualExecutable = process.MainModule?.FileName;
            if (string.IsNullOrWhiteSpace(actualExecutable)
                || !Path.GetFullPath(actualExecutable).Equals(Path.GetFullPath(expectedExecutable), StringComparison.OrdinalIgnoreCase)) return 3;
            if (!RequestGracefulClose(process)) return 4;
            return process.WaitForExit((int)Math.Clamp(timeout.TotalMilliseconds, 1000, int.MaxValue)) ? 0 : 5;
        }
        catch { return 6; }
    }

    private static async Task<bool> CloseObsElevatedAsync(ObsProcessSession session, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var helperExecutable = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "Tim Stream Tools.exe");
        var start = new ProcessStartInfo(helperExecutable)
        {
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = AppContext.BaseDirectory
        };
        start.ArgumentList.Add("--close-obs-helper");
        start.ArgumentList.Add(session.ProcessId.ToString());
        start.ArgumentList.Add(session.ExecutablePath);
        start.ArgumentList.Add(((int)timeout.TotalSeconds).ToString());
        try
        {
            using var helper = Process.Start(start);
            if (helper is null) return false;
            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutSource.CancelAfter(timeout + TimeSpan.FromSeconds(30));
            try { await helper.WaitForExitAsync(timeoutSource.Token); }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return false; }
            return helper.ExitCode == 0;
        }
        catch { return false; }
    }

    private static string? FindStandardObsExecutable()
    {
        var candidates = new List<string?>
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "obs-studio", "bin", "64bit", "obs64.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "obs-studio", "bin", "32bit", "obs32.exe")
        };
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var appPath = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\obs64.exe");
                candidates.Add(NormalizeExecutableCandidate(appPath?.GetValue(null)?.ToString()));
                using var uninstall = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                if (uninstall is null) continue;
                foreach (var keyName in uninstall.GetSubKeyNames())
                {
                    using var item = uninstall.OpenSubKey(keyName);
                    var name = item?.GetValue("DisplayName")?.ToString();
                    if (name?.Contains("OBS Studio", StringComparison.OrdinalIgnoreCase) != true) continue;
                    var install = item?.GetValue("InstallLocation")?.ToString();
                    if (!string.IsNullOrWhiteSpace(install))
                        candidates.Add(Path.Combine(install.Trim(' ', '"'), "bin", "64bit", "obs64.exe"));
                    candidates.Add(NormalizeExecutableCandidate(item?.GetValue("DisplayIcon")?.ToString()));
                }
            }
            catch { }
        }
        return candidates.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => Path.GetFullPath(x!)).FirstOrDefault(File.Exists);
    }

    private static string? NormalizeExecutableCandidate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var candidate = value.Trim().Trim('"');
        var comma = candidate.LastIndexOf(',');
        if (comma > 2 && int.TryParse(candidate[(comma + 1)..], out _)) candidate = candidate[..comma].Trim(' ', '"');
        return candidate;
    }

    private static string StandardConfigDirectory() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "obs-studio");

    private static bool SafeHasWindow(Process process)
    {
        try { return process.MainWindowHandle != IntPtr.Zero; }
        catch { return false; }
    }

    private static DateTime SafeStartTime(Process process)
    {
        try { return process.StartTime; }
        catch { return DateTime.MinValue; }
    }

    private static bool RequestGracefulClose(Process process)
    {
        try
        {
            process.Refresh();
            if (process.CloseMainWindow()) return true;
            var requested = false;
            EnumWindows((window, _) =>
            {
                GetWindowThreadProcessId(window, out var windowProcessId);
                if (windowProcessId != (uint)process.Id) return true;
                requested |= PostMessage(window, 0x0010, IntPtr.Zero, IntPtr.Zero);
                return true;
            }, IntPtr.Zero);
            return requested;
        }
        catch { return false; }
    }

    private delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    internal static string ResolveConfigDirectoryForExecutable(string executable, out bool portable)
    {
        var path = Path.GetFullPath(executable);
        var directory = new DirectoryInfo(Path.GetDirectoryName(path)!);
        for (var level = 0; directory is not null && level < 5; level++, directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "portable_mode.txt"))
                || Directory.Exists(Path.Combine(directory.FullName, "portable_mode")))
            {
                portable = true;
                return Path.Combine(directory.FullName, "config", "obs-studio");
            }
        }
        if (path.Contains("portable", StringComparison.OrdinalIgnoreCase)
            || path.Contains("портабал", StringComparison.OrdinalIgnoreCase))
        {
            portable = true;
            var executableDirectory = new DirectoryInfo(Path.GetDirectoryName(path)!);
            var root = executableDirectory.Parent?.Name.Equals("bin", StringComparison.OrdinalIgnoreCase) == true
                ? executableDirectory.Parent.Parent
                : executableDirectory.Parent?.Parent;
            return Path.Combine(root?.FullName ?? executableDirectory.FullName, "config", "obs-studio");
        }
        portable = false;
        return StandardConfigDirectory();
    }

    public ObsBackupSummary Inspect()
    {
        if (!Directory.Exists(ConfigDirectory))
            return new ObsBackupSummary(ConfigDirectory, false, 0, 0, 0, 0);

        var sceneDirectory = Path.Combine(ConfigDirectory, "basic", "scenes");
        var profileDirectory = Path.Combine(ConfigDirectory, "basic", "profiles");
        var files = EnumerateBackupFiles(strict: false).ToArray();
        return new ObsBackupSummary(
            ConfigDirectory,
            true,
            Directory.Exists(sceneDirectory) ? Directory.EnumerateFiles(sceneDirectory, "*.json", SearchOption.TopDirectoryOnly).Count() : 0,
            Directory.Exists(profileDirectory) ? Directory.EnumerateDirectories(profileDirectory).Count() : 0,
            files.Length,
            files.Sum(x => SafeLength(x)));
    }

    public Task<ObsBackupResult> ExportAsync(string archivePath, IProgress<ObsBackupProgress>? progress = null, CancellationToken cancellationToken = default, string[]? extraFolders = null, bool includeVst = true) =>
        Task.Run(() => Export(archivePath, progress, cancellationToken, extraFolders ?? [], includeVst), cancellationToken);

    public Task<ObsBackupResult> ImportAsync(string archivePath, IProgress<ObsBackupProgress>? progress = null, CancellationToken cancellationToken = default, bool includeVst = true) =>
        Task.Run(() => Import(archivePath, progress, cancellationToken, includeVst), cancellationToken);

    private ObsBackupResult Export(string archivePath, IProgress<ObsBackupProgress>? progress, CancellationToken cancellationToken, string[] extraFolders, bool includeVst)
    {
        if (!Directory.Exists(ConfigDirectory))
            throw new DirectoryNotFoundException($"Папка настроек OBS не найдена: {ConfigDirectory}");

        var fullArchivePath = Path.GetFullPath(archivePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullArchivePath)!);
        var portable = new ObsPortableFiles(ConfigDirectory);
        progress?.Report(new("Собираю список файлов OBS", 0, 0, 0, 0));
        var configFiles = EnumerateBackupFiles(strict: true).Where(f=>includeVst ||
            !Path.GetRelativePath(ConfigDirectory,f).StartsWith("TST-VST\\",StringComparison.OrdinalIgnoreCase)).ToArray();
        progress?.Report(new ObsBackupProgress("Ищу файлы сцен и скриптов", 0, 0, 0, 0));
        portable.Scan(configFiles, extraFolders, fullArchivePath, cancellationToken,includeVst);
        if(VstRoot!=null) portable.Files.RemoveWhere(f=>f.StartsWith(VstRoot+"\\",StringComparison.OrdinalIgnoreCase));
        if (Plugins == null && string.Equals(Path.GetFullPath(ConfigDirectory), StandardConfigDirectory(), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Не удалось определить версию OBS для копирования плагинов. Проверьте установку OBS.");
        progress?.Report(new("Проверяю плагины и размер копии", 0, 0, 0, 0));
        var plugins = Plugins?.Collect() ?? new Dictionary<string,string>();
        if (plugins.Values.Contains(fullArchivePath,StringComparer.OrdinalIgnoreCase))
            throw new IOException("Выберите путь ZIP вне файлов плагинов.");
        var pluginHashes = new Dictionary<string,string>();
        if (VstRoot!=null && fullArchivePath.StartsWith(VstRoot+"\\",StringComparison.OrdinalIgnoreCase))
            throw new IOException("Сохраните ZIP вне папки VST.");
        var emptyVstFolders=new List<string>();
        var vstTree=ObsPluginBackup.CollectVstTree(includeVst ? VstRoot : null,emptyVstFolders);
        var vstPaths=vstTree.Values.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var steinbergHashes=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        portable.Files.ExceptWith(vstPaths);
        var files = configFiles.Concat(portable.Files).Concat(portable.ExternalVst.Where(path=>!vstPaths.Contains(path)))
            .Concat(vstTree.Values).Select(path => (Path: path, Bytes: SafeLength(path), Package: (string?)null))
            .Concat(plugins.Select(p => (Path:p.Value,Bytes:SafeLength(p.Value),Package:(string?)p.Key))).ToArray();
        var totalBytes = files.Sum(x => x.Bytes);
        EnsureFreeSpace(fullArchivePath, totalBytes, "экспорта");
        var temporaryPath = fullArchivePath + "." + Guid.NewGuid().ToString("N") + ".tmp";

        var written = 0;
        long bytes = 0;
        var skipped = new List<string>();
        try
        {
            using var output = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            using var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: false);
            var buffer = new byte[128 * 1024];
            long nextUpdate = 0;
            foreach (var fileInfo in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var file = fileInfo.Path;
                var treeFile=vstPaths.Contains(file);
                var relative = treeFile ? Path.GetRelativePath(VstRoot!,file).Replace('\\','/') : fileInfo.Package ?? portable.Relative(file).Replace('\\', '/');
                try
                {
                    var entry = archive.CreateEntry((treeFile ? ObsPluginBackup.VstPrefix : fileInfo.Package == null ? "obs-studio/" : ObsPluginBackup.Prefix) + relative, CompressionLevel.Optimal);
                    var modified = File.GetLastWriteTime(file);
                    if (modified.Year is >=1980 and <=2107) entry.LastWriteTime = modified;
                    using var source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    var isVst = portable.VstHashes.TryGetValue(file,out var vstHash);
                    using var digest = fileInfo.Package == null && !isVst && !treeFile ? null :
                        System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
                    using var destination = entry.Open();
                    var phase = treeFile ? "VST · " + relative.Split('/')[0]
                        : isVst ? "VST · " + Path.GetFileNameWithoutExtension(file)
                        : fileInfo.Package != null ? "Плагин · " + relative.Split('/')[0]
                        : file.Contains("титры", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(file).StartsWith("credits", StringComparison.OrdinalIgnoreCase) ? "Титры"
                        : relative.StartsWith("basic/scenes/") ? "Коллекции сцен"
                        : relative.StartsWith("basic/profiles/") ? "Профили OBS"
                        : relative.StartsWith("scripts/") || Path.GetExtension(file).ToLowerInvariant() is ".ps1" or ".lua" or ".py" or ".vbs" ? "Скрипты"
                        : relative.StartsWith("plugin_config/") ? "Настройки плагинов"
                        : relative.StartsWith("TST-Media-") ? "Файлы оформления" : "Конфигурация OBS";
                    int read;
                    do
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (progress != null && Environment.TickCount64 >= nextUpdate)
                        {
                            nextUpdate = Environment.TickCount64 + 90;
                            progress.Report(new("Сохраняю: " + phase, written, files.Length, bytes, totalBytes, file,
                                85d * Math.Min(1d, bytes / (double)Math.Max(1,totalBytes))));
                        }
                        read = source.Read(buffer,0,buffer.Length);
                        digest?.AppendData(buffer,0,read);
                        if (read > 0) destination.Write(buffer,0,read);
                        bytes += read;
                    } while (read > 0);
                    if (digest != null)
                    {
                        var actual=Convert.ToHexString(digest.GetHashAndReset());
                        if (isVst && actual!=vstHash) throw new IOException("VST изменился при сохранении: "+file);
                        if(fileInfo.Package!=null) pluginHashes.Add(relative,actual);
                        if(treeFile) steinbergHashes.Add(relative,actual);
                    }
                    written++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    skipped.Add(relative + " — " + ex.Message);
                }
            }

            if (skipped.Count > 0)
                throw new IOException($"Не удалось прочитать {skipped.Count} файлов OBS. Частичный архив не сохранён. Первый файл: {skipped[0]}");

            progress?.Report(new("Завершаю упаковку ZIP",written,files.Length,bytes,totalBytes,fullArchivePath,85));
            var manifest = archive.CreateEntry(ManifestName, CompressionLevel.Optimal);
            using var manifestStream = manifest.Open();
            JsonSerializer.Serialize(manifestStream, new
            {
                format = "tim-stream-tools-obs-backup",
                version = 5,
                steinbergRoot = includeVst ? VstRoot : null,
                includeVst,
                steinbergHashes,
                emptyVstFolders,
                vstHashes = portable.VstHashes,
                obsMajor = Plugins?.Major ?? 0,
                pluginHashes,
                originalConfig = Path.GetFullPath(ConfigDirectory),
                mediaFolder = portable.Folder,
                externalFiles = portable.Files.Count,
                missing = portable.Missing,
                createdUtc = DateTimeOffset.UtcNow,
                machine = Environment.MachineName,
                files = written,
                bytes,
                skipped
            }, JsonOptions);
        }
        catch
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            throw;
        }

        try
        {
            VerifyArchiveFile(temporaryPath, cancellationToken, progress);
            File.Move(temporaryPath, fullArchivePath, true);
            progress?.Report(new("Архив сохранён",written,files.Length,bytes,totalBytes,fullArchivePath,100));
        }
        catch
        {
            try { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); } catch { }
            throw;
        }
        return new ObsBackupResult(fullArchivePath, written, bytes, portable.Missing.ToArray(),
            PluginCount: plugins.Keys.Select(k=>k.Split('/')[0]).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
            VstCount: vstTree.Keys.Count(k=>k.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)) + portable.VstHashes.Keys.Count(k=>!vstPaths.Contains(k)));
    }

    private ObsBackupResult Import(string archivePath, IProgress<ObsBackupProgress>? progress, CancellationToken cancellationToken, bool includeVst)
    {
        if (IsObsRunning())
            throw new InvalidOperationException("Закройте OBS перед импортом. Это защищает коллекции сцен и профили от повреждения.");
        if (!File.Exists(archivePath))
            throw new FileNotFoundException("Архив резервной копии не найден.", archivePath);

        using var archive = ZipFile.OpenRead(archivePath);
        ValidateArchive(archive);
        using(var meta=archive.GetEntry(ManifestName)!.Open())
        using(var doc=JsonDocument.Parse(meta))
            includeVst &= doc.RootElement.TryGetProperty("includeVst",out var flag) ? flag.GetBoolean() : doc.RootElement.TryGetProperty("vstHashes",out _);
        var configEntries = archive.Entries
            .Where(x=>includeVst || !x.FullName.Replace('\\','/').StartsWith("obs-studio/TST-VST/",StringComparison.OrdinalIgnoreCase))
            .Where(x => x.FullName.StartsWith("obs-studio/", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(x.Name))
            .ToArray();
        if (configEntries.Length == 0) throw new InvalidDataException("В архиве нет файлов конфигурации OBS.");
        var archiveBytes = configEntries.Sum(x => x.Length);
        var treeEntries=archive.Entries.Where(e=>includeVst && e.FullName.StartsWith(ObsPluginBackup.VstPrefix,StringComparison.Ordinal)).ToArray();
        if(treeEntries.Length>0 && VstRoot==null) throw new InvalidDataException("Не определена системная папка VST.");
        var packageBytes = archive.Entries.Where(e=>e.FullName.StartsWith(ObsPluginBackup.Prefix,StringComparison.Ordinal)).Sum(e=>e.Length);
        if (packageBytes>0 && Plugins==null) throw new InvalidOperationException("Не найдена стандартная установка OBS для восстановления плагинов.");
        if (packageBytes>0) EnsureFreeSpace(Plugins!.Root,packageBytes,"восстановления плагинов");
        EnsureFreeSpace(ConfigDirectory, archiveBytes, "импорта");
        VerifyEntries(configEntries, progress, "Проверяю архив", cancellationToken);

        Directory.CreateDirectory(DefaultBackupDirectory);
        string? safetyBackup = null;
        if (Directory.Exists(ConfigDirectory) && EnumerateBackupFiles(strict: true).Any())
        {
            safetyBackup = Path.Combine(DefaultBackupDirectory, $"OBS до импорта {DateTime.Now:yyyy-MM-dd HH-mm-ss-fff}.zip");
            progress?.Report(new("Сохраняю текущую конфигурацию",0,0,0,0));
            Export(safetyBackup, null, cancellationToken, [],includeVst);
        }

        var configParent = Path.GetDirectoryName(Path.GetFullPath(ConfigDirectory))
            ?? throw new InvalidOperationException("Не удалось определить родительскую папку OBS.");
        var operationId = Guid.NewGuid().ToString("N");
        var temporaryDirectory = Path.Combine(configParent, ".tim-stream-tools-import-" + operationId);
        var stagedConfig = Path.Combine(temporaryDirectory, "obs-studio");
        var rollbackDirectory = Path.Combine(configParent, ".tim-stream-tools-before-import-" + operationId);
        Directory.CreateDirectory(stagedConfig);
        var restoredFiles = 0;
        var vstCount = 0;
        string[] warnings = [];
        long restoredBytes = 0;
        var oldMoved = false;
        var newMoved = false;
        using var changes = new ObsPluginBackup.Changes();
        try
        {
            foreach (var entry in configEntries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var relative = entry.FullName["obs-studio/".Length..].Replace('/', Path.DirectorySeparatorChar);
                var destination = SafeDestination(stagedConfig, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                entry.ExtractToFile(destination, true);
                restoredFiles++;
                restoredBytes += entry.Length;
                progress?.Report(new ObsBackupProgress("Распаковываю настройки", restoredFiles, configEntries.Length, restoredBytes, archiveBytes));
            }

            using (var info = archive.GetEntry(ManifestName)!.Open())
            using (var metadata = JsonDocument.Parse(info))
            {
                progress?.Report(new("Проверяю VST и обновляю пути фильтров",0,0,0,0));
                if (metadata.RootElement.TryGetProperty("missing",out var missing)) warnings=missing.Deserialize<string[]>() ?? [];
                if(IsObsRunning()) throw new IOException("Закройте OBS перед восстановлением VST.");
                if(includeVst && VstRoot!=null)
                {
                    progress?.Report(new("Восстанавливаю Steinberg VstPlugins",0,0,0,0));
                    new ObsPluginBackup(VstRoot,null,0).Restore(archive,metadata.RootElement,changes,cancellationToken,vst:true);
                }
                vstCount=ObsPortableFiles.Relink(metadata.RootElement, stagedConfig, ConfigDirectory, cancellationToken,VstRoot,changes,includeVst);
                vstCount+=treeEntries.Count(e=>e.Name.EndsWith(".dll",StringComparison.OrdinalIgnoreCase));
                if(!includeVst)
                {
                    var local=Path.Combine(ConfigDirectory,"TST-VST");
                    foreach(var pair in ObsPluginBackup.CollectVstTree(local))
                    {
                        var copy=SafeDestination(Path.Combine(stagedConfig,"TST-VST"),pair.Key);
                        Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                        File.Copy(pair.Value,copy);
                    }
                }
                if (IsObsRunning()) throw new IOException("Закройте OBS перед восстановлением плагинов.");
                progress?.Report(new ObsBackupProgress("Проверяю и восстанавливаю плагины",0,0,0,0));
                Plugins?.Restore(archive,metadata.RootElement,changes,cancellationToken);
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (IsObsRunning()) throw new IOException("OBS снова запущен. Закройте OBS перед импортом.");
            progress?.Report(new ObsBackupProgress("Заменяю конфигурацию OBS", restoredFiles, configEntries.Length, restoredBytes, archiveBytes));
            if (Directory.Exists(ConfigDirectory)) { Directory.Move(ConfigDirectory, rollbackDirectory); oldMoved = true; }
            Directory.Move(stagedConfig, ConfigDirectory);
            newMoved = true;
            if (!File.Exists(Path.Combine(ConfigDirectory, "basic", "scenes", configEntries
                .FirstOrDefault(x => x.FullName.StartsWith("obs-studio/basic/scenes/", StringComparison.OrdinalIgnoreCase))?.Name ?? "__none__"))
                && configEntries.Any(x => x.FullName.StartsWith("obs-studio/basic/scenes/", StringComparison.OrdinalIgnoreCase)))
                throw new IOException("Контрольная проверка восстановленной коллекции сцен не пройдена.");
            changes.Commit();
        }
        catch
        {
            try
            {
                if (newMoved && Directory.Exists(ConfigDirectory)) Directory.Delete(ConfigDirectory, true);
                if (oldMoved && Directory.Exists(rollbackDirectory)) Directory.Move(rollbackDirectory, ConfigDirectory);
            }
            catch (Exception rollbackError)
            {
                throw new IOException($"Импорт не завершён, автоматический откат не удался. Старая конфигурация сохранена здесь: {rollbackDirectory}", rollbackError);
            }
            throw;
        }
        finally
        {
            try { if (Directory.Exists(temporaryDirectory)) Directory.Delete(temporaryDirectory, true); } catch { }
        }

        try { if (Directory.Exists(rollbackDirectory)) Directory.Delete(rollbackDirectory, true); } catch { }

        var packages = archive.Entries.Where(e=>e.FullName.StartsWith(ObsPluginBackup.Prefix,StringComparison.Ordinal)).ToArray();
        return new ObsBackupResult(Path.GetFullPath(archivePath), restoredFiles+packages.Length+treeEntries.Length, restoredBytes+packageBytes+treeEntries.Sum(e=>e.Length), warnings, safetyBackup,
            packages.Select(e=>e.FullName.Split('/')[1]).Distinct(StringComparer.OrdinalIgnoreCase).Count(),vstCount);
    }

    private static void EnsureFreeSpace(string destinationPath, long sourceBytes, string operation)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(destinationPath));
            if (string.IsNullOrWhiteSpace(root)) return;
            var drive = new DriveInfo(root);
            if (!drive.IsReady) return;
            var required = checked(sourceBytes + 256L * 1024 * 1024);
            if (drive.AvailableFreeSpace < required)
                throw new IOException($"Недостаточно места для {operation}: нужно не менее {FormatSize(required)}, доступно {FormatSize(drive.AvailableFreeSpace)}.");
        }
        catch (ArgumentException) { }
        catch (NotSupportedException) { }
    }

    private static string FormatSize(long bytes) => bytes >= 1024L * 1024 * 1024
        ? $"{bytes / 1024d / 1024 / 1024:0.0} ГБ"
        : $"{bytes / 1024d / 1024:0.0} МБ";

    private static void VerifyArchiveFile(string archivePath, CancellationToken cancellationToken, IProgress<ObsBackupProgress>? progress)
    {
        using var archive = ZipFile.OpenRead(archivePath);
        ValidateArchive(archive);
        VerifyEntries(archive.Entries, progress, "Проверяю целостность ZIP", cancellationToken, true);
    }

    private static void VerifyEntries(IEnumerable<ZipArchiveEntry> entries, IProgress<ObsBackupProgress>? progress, string phase, CancellationToken cancellationToken, bool exporting = false)
    {
        var list = entries.Where(x => !string.IsNullOrEmpty(x.Name)).ToArray();
        var totalBytes = list.Sum(x => x.Length);
        var buffer = new byte[128 * 1024];
        long readBytes = 0;
        long nextUpdate = 0;
        for (var index = 0; index < list.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var stream = list[index].Open();
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                readBytes += read;
                if (progress == null || Environment.TickCount64 < nextUpdate) continue;
                nextUpdate = Environment.TickCount64 + 90;
                progress.Report(new(phase,index,list.Length,readBytes,totalBytes,list[index].FullName,
                    exporting ? 85d + 14d * readBytes / Math.Max(totalBytes,1) : null));
            }
        }
    }

    private static void ValidateArchive(ZipArchive archive)
    {
        var manifest = archive.GetEntry(ManifestName)
            ?? throw new InvalidDataException("Это не архив Backup OBS из Tim Stream Tools: отсутствует служебный файл.");
        using (var stream = manifest.Open())
        using (var document = JsonDocument.Parse(stream))
        {
            if (!document.RootElement.TryGetProperty("format", out var format)
                || format.GetString() != "tim-stream-tools-obs-backup")
                throw new InvalidDataException("Формат архива OBS не поддерживается.");
        }

        foreach (var entry in archive.Entries.Where(x => x.FullName.StartsWith("obs-studio/", StringComparison.OrdinalIgnoreCase)))
        {
            var relative = entry.FullName["obs-studio/".Length..].Replace('/', Path.DirectorySeparatorChar);
            _ = SafeDestination(Path.GetTempPath(), relative);
        }
    }

    private IEnumerable<string> EnumerateBackupFiles(bool strict)
    {
        if (!Directory.Exists(ConfigDirectory)) yield break;
        var pending = new Stack<string>();
        pending.Push(ConfigDirectory);
        while (pending.Count > 0)
        {
            var directory = pending.Pop();
            IEnumerable<string> directories;
            IEnumerable<string> files;
            try
            {
                directories = Directory.EnumerateDirectories(directory).ToArray();
                files = Directory.EnumerateFiles(directory).ToArray();
            }
            catch (UnauthorizedAccessException) when (!strict) { continue; }
            catch (IOException) when (!strict) { continue; }

            foreach (var child in directories)
            {
                var relative = Path.GetRelativePath(ConfigDirectory, child).Replace('\\', '/');
                var attributes = File.GetAttributes(child);
                if (!ShouldSkip(relative, isDirectory: true) && !attributes.HasFlag(FileAttributes.ReparsePoint)) pending.Push(child);
            }
            foreach (var file in files)
            {
                var relative = Path.GetRelativePath(ConfigDirectory, file).Replace('\\', '/');
                if (!ShouldSkip(relative, isDirectory: false)) yield return file;
            }
        }
    }

    private static bool ShouldSkip(string relative, bool isDirectory)
    {
        if (isDirectory) return false;
        var name = Path.GetFileName(relative);
        if (name.Equals("LOCK", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".lock", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static string SafeDestination(string root, string relative)
    {
        if (Path.IsPathRooted(relative) || relative.Contains(':') || relative.Split('\\','/').Contains("..")) throw new InvalidDataException("Архив содержит небезопасный путь.");
        var fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var destination = Path.GetFullPath(Path.Combine(fullRoot, relative));
        if (!destination.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Архив содержит путь за пределами папки OBS.");
        return destination;
    }

    private static long SafeLength(string path)
    {
        try { return new FileInfo(path).Length; }
        catch { return 0; }
    }
}
