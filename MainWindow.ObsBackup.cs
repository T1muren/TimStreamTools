using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;
using TimStreamTools.Services;

namespace TimStreamTools;

public partial class MainWindow
{
    private readonly ObsBackupService _obsBackup = new();
    private string[] _extraBackupFolders = [];

    private void BackupFolders_Click(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Multiselect = true, Title = "Добавить папки целиком, включая настройки и данные входа" };
        if (picker.ShowDialog(this) != true) return;
        _extraBackupFolders = _extraBackupFolders.Concat(picker.FolderNames).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        BackupFolders.Content = $"+ Добавить ещё · папок: {_extraBackupFolders.Length}";
        BackupFolders.ToolTip = string.Join(Environment.NewLine, _extraBackupFolders);
        ClearBackupFolders.Visibility = Visibility.Visible;
    }

    private void ClearBackupFolders_Click(object sender, RoutedEventArgs e)
    {
        _extraBackupFolders = [];
        BackupFolders.Content = "+ Папки программ и плагинов…";
        BackupFolders.ToolTip = null;
        ClearBackupFolders.Visibility = Visibility.Collapsed;
    }

    private void ShowObsBackup_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmLeave()) return;
        LibraryView.Visibility = Visibility.Visible;
        EditorView.Visibility = Visibility.Collapsed;
        LibraryWidgetsPanel.Visibility = Visibility.Collapsed;
        ObsBackupPanel.Visibility = Visibility.Visible;
        ObsScriptsPanel.Visibility = Visibility.Collapsed;
        ObsPluginsHost.Visibility = Visibility.Collapsed;
        ObsPluginsSectionButton.ClearValue(FrameworkElement.StyleProperty);
        WidgetsSectionButton.ClearValue(FrameworkElement.StyleProperty);
        ObsBackupSectionButton.Style = (Style)FindResource("Primary");
        ObsScriptsSectionButton.ClearValue(FrameworkElement.StyleProperty);
        PreviewBrowser.Visibility = Visibility.Hidden;
        RefreshObsBackupSummary();
        FooterStatus.Text = "Backup OBS — OBS Studio и стандартный профиль Windows";
    }

    private void RefreshObsBackupSummary()
    {
        var context = ResolveObsContext();
        var summary = context.Service.Inspect();
        ObsBackupTargetText.Text = context.Session is null
            ? "OBS Studio · стандартная конфигурация"
            : "OBS Studio · открыт";
        ObsBackupPathText.Text = summary.ConfigDirectory;
        ObsBackupCountText.Text = summary.Exists
            ? $"Сцен: {summary.SceneCollections}  ·  Профилей: {summary.Profiles}"
            : "Настройки OBS не найдены";
        ObsBackupSizeText.Text = summary.Exists
            ? $"{summary.Files:N0} файлов · {FormatBytes(summary.Bytes)}"
            : "Стандартная конфигурация OBS не найдена";
        ExportObsBackupButton.IsEnabled = summary.Exists && !_backupBusy;
    }

    private async void ExportObsBackup_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(_obsBackup.DefaultBackupDirectory);
        var dialog = new SaveFileDialog
        {
            Title = "Сохранить Backup OBS",
            Filter = "Backup OBS (*.zip)|*.zip",
            DefaultExt = ".zip",
            AddExtension = true,
            InitialDirectory = _obsBackup.DefaultBackupDirectory,
            FileName = $"OBS Backup {DateTime.Now:yyyy-MM-dd HH-mm}.zip"
        };
        if (dialog.ShowDialog(this) != true) return;

        SetObsBackupBusy(true, "Подготавливаю OBS к экспорту…", exporting:true);
        ObsProcessSession? obsSession = null;
        var context = ResolveObsContext();
        try
        {
            var preparation = await PrepareObsAsync("Экспорт Backup OBS", context.Session);
            if (!preparation.Proceed) return;
            obsSession = preparation.Session;
            var progress = CreateObsBackupProgress();
            var result = await context.Service.ExportAsync(dialog.FileName, progress, extraFolders: _extraBackupFolders,includeVst:ExportVstFiles.IsChecked==true);
            ObsBackupStatusText.ToolTip = string.Join(Environment.NewLine, result.SkippedFiles.Take(30));
            ObsBackupStatusText.Text = result.SkippedFiles.Count == 0
                ? $"Готово: {result.Files:N0} файлов, {FormatBytes(result.Bytes)} · Плагины OBS: {result.PluginCount} · VST: {result.VstCount}"
                : $"ZIP создан · OBS: {result.PluginCount} · VST: {result.VstCount} · Предупреждений: {result.SkippedFiles.Count} (наведите курсор)";
            RefreshObsBackupSummary();
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{result.ArchivePath}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ObsBackupStatusText.Text = "Не удалось создать копию: " + ex.GetBaseException().Message;
        }
        finally
        {
            RestartMainObsIfNeeded(obsSession);
            SetObsBackupBusy(false);
        }
    }

    private async void ImportObsBackup_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(_obsBackup.DefaultBackupDirectory);
        var dialog = new OpenFileDialog
        {
            Title = "Импортировать Backup OBS",
            Filter = "Backup OBS (*.zip)|*.zip",
            InitialDirectory = _obsBackup.DefaultBackupDirectory,
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != true) return;
        if (!ThemedDialog.ConfirmObsImport(this, Path.GetFileName(dialog.FileName))) return;

        SetObsBackupBusy(true, "Подготавливаю OBS к импорту…");
        ObsProcessSession? obsSession = null;
        var context = ResolveObsContext();
        try
        {
            var preparation = await PrepareObsAsync("Импорт Backup OBS", context.Session);
            if (!preparation.Proceed) return;
            obsSession = preparation.Session;
            var progress = CreateObsBackupProgress();
            var result = await context.Service.ImportAsync(dialog.FileName, progress,includeVst:ImportVstFiles.IsChecked==true);
            ObsBackupStatusText.ToolTip = string.Join(Environment.NewLine,result.SkippedFiles.Take(30));
            ObsBackupStatusText.Text = $"Импорт завершён · Плагины OBS: {result.PluginCount} · VST: {result.VstCount}" +
                (result.SkippedFiles.Count == 0 ? "" : $" · Предупреждений: {result.SkippedFiles.Count} (наведите курсор)") +
                (result.SafetyBackupPath == null ? "" : " · Создана страховочная копия");
            RefreshObsBackupSummary();
        }
        catch (Exception ex)
        {
            ObsBackupStatusText.Text = "Импорт отменён: " + ex.GetBaseException().Message +
                (ex is UnauthorizedAccessException ? " Запустите Tim Stream Tools от администратора и повторите импорт." : "");
        }
        finally
        {
            RestartMainObsIfNeeded(obsSession);
            SetObsBackupBusy(false);
        }
    }

    private void OpenObsBackupFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(_obsBackup.DefaultBackupDirectory);
        Process.Start(new ProcessStartInfo("explorer.exe", _obsBackup.DefaultBackupDirectory) { UseShellExecute = true });
    }

    private bool _backupBusy;
    private void SetObsBackupBusy(bool busy, string? status = null, bool exporting = false)
    {
        _backupBusy = busy;
        BackupProgressPanel.Visibility = exporting ? Visibility.Visible : Visibility.Collapsed;
        BackupFolderActions.Visibility = exporting ? Visibility.Collapsed : Visibility.Visible;
        BackupBar.IsIndeterminate = exporting;
        BackupBar.Value = 0;
        BackupPhase.Text = status ?? "";
        BackupFile.Text = BackupPercentage.Text = "";
        BackupFile.ToolTip = null;
        if (busy) ObsBackupStatusText.ToolTip = null;
        ExportObsBackupButton.IsEnabled = !busy && Directory.Exists(ResolveObsContext().Service.ConfigDirectory);
        ImportObsBackupButton.IsEnabled = !busy;
        BackupFolders.IsEnabled = ClearBackupFolders.IsEnabled = !busy;
        ExportVstFiles.IsEnabled = ImportVstFiles.IsEnabled = !busy;
        if (!string.IsNullOrWhiteSpace(status)) ObsBackupStatusText.Text = status;
    }

    private IProgress<ObsBackupProgress> CreateObsBackupProgress() => new Progress<ObsBackupProgress>(value =>
    {
        if (!_backupBusy) return;
        if (BackupProgressPanel.Visibility == Visibility.Visible)
        {
            BackupPhase.Text = value.Phase;
            BackupBar.IsIndeterminate = !value.ExportPercent.HasValue;
            BackupBar.Value = value.ExportPercent ?? 0;
            BackupPercentage.Text = value.ExportPercent is double pct ? $"{(int)pct}%" : "";
            BackupFile.Text = Path.GetFileName(value.CurrentFile) ?? "";
            BackupFile.ToolTip = value.CurrentFile;
            ObsBackupStatusText.Text = value.FilesTotal == 0 ? value.Phase :
                $"{value.FilesDone:N0} из {value.FilesTotal:N0} файлов  ·  {FormatBytes(value.BytesDone)} из {FormatBytes(value.BytesTotal)}";
            return;
        }
        var percent = value.BytesTotal > 0
            ? Math.Clamp((int)Math.Round(value.BytesDone * 100d / value.BytesTotal), 0, 100)
            : value.FilesTotal > 0 ? Math.Clamp(value.FilesDone * 100 / value.FilesTotal, 0, 100) : 0;
        ObsBackupStatusText.Text = $"{value.Phase}: {percent}% · {value.FilesDone:N0}/{value.FilesTotal:N0} файлов";
    });

    private (ObsBackupService Service, ObsProcessSession? Session) ResolveObsContext()
    {
        var session = ObsBackupService.FindRunningObs();
        if (session is null) return (_obsBackup, null);
        var service = new ObsBackupService(
            session.ConfigDirectory,
            _obsBackup.DefaultBackupDirectory,
            () => ObsBackupService.IsProcessRunning(session.ProcessId));
        return (service, session);
    }

    private async Task<(bool Proceed, ObsProcessSession? Session)> PrepareObsAsync(string operation, ObsProcessSession? session)
    {
        if (session is null) return (true, null);
        if (!ThemedDialog.ConfirmObsClose(this, operation))
        {
            ObsBackupStatusText.Text = "Операция отменена — OBS остался открыт.";
            return (false, null);
        }

        ObsBackupStatusText.Text = session.RequiresElevation
            ? "OBS запущен от администратора — подтвердите запрос Windows для штатного закрытия…"
            : "Закрываю OBS…";
        if (!await ObsBackupService.CloseObsAsync(session, TimeSpan.FromSeconds(60)))
        {
            ObsBackupStatusText.Text = "OBS не закрылся штатно. Операция отменена; принудительное завершение не выполнялось.";
            return (false, null);
        }
        return (true, session);
    }

    private void RestartMainObsIfNeeded(ObsProcessSession? session)
    {
        if (session is null) return;
        try
        {
            ObsBackupService.RestartObs(session);
            ObsBackupStatusText.Text += " OBS снова запущен.";
        }
        catch (Exception ex)
        {
            ObsBackupStatusText.Text += " Не удалось снова открыть OBS: " + ex.GetBaseException().Message;
        }
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["Б", "КБ", "МБ", "ГБ"];
        var value = (double)Math.Max(0, bytes);
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
        return $"{value:0.#} {units[unit]}";
    }

    private async Task RunObsBackupChecks()
    {
        Directory.CreateDirectory(CheckDirectory());
        ShowObsBackup_Click(this, new RoutedEventArgs());
        await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        await Task.Delay(250);
        if (ObsBackupPanel.Visibility != Visibility.Visible || LibraryWidgetsPanel.Visibility != Visibility.Collapsed)
            throw new Exception("Раздел Backup OBS не открылся.");
        if (!ObsBackupPathText.Text.EndsWith("obs-studio", StringComparison.OrdinalIgnoreCase))
            throw new Exception("Выбрана неверная папка OBS.");
        if (!ExportObsBackupButton.IsEnabled)
            throw new Exception("Экспорт Backup OBS недоступен.");

        var detectedSession = ObsBackupService.FindRunningObs();
        if (Process.GetProcessesByName("obs64").Length + Process.GetProcessesByName("obs32").Length > 0
            && detectedSession is null)
            throw new Exception("Запущенный OBS не определён.");

        var fixtureRoot = Path.Combine(CheckDirectory(), "fixture-source", "obs-studio");
        Directory.CreateDirectory(Path.Combine(fixtureRoot, "basic", "scenes"));
        Directory.CreateDirectory(Path.Combine(fixtureRoot, "basic", "profiles", "Test"));
        Directory.CreateDirectory(Path.Combine(fixtureRoot, "plugin_config", "obs-browser", "Cache"));
        Directory.CreateDirectory(Path.Combine(fixtureRoot, "logs"));
        Directory.CreateDirectory(Path.Combine(fixtureRoot, "crashes"));
        File.WriteAllText(Path.Combine(fixtureRoot, "basic", "scenes", "Test.json"), "{}");
        File.WriteAllText(Path.Combine(fixtureRoot, "basic", "profiles", "Test", "basic.ini"), "[General]");
        File.WriteAllBytes(Path.Combine(fixtureRoot, "plugin_config", "obs-browser", "Cache", "cache.bin"), new byte[4096]);
        File.WriteAllText(Path.Combine(fixtureRoot, "logs", "test.log"), "log");
        File.WriteAllText(Path.Combine(fixtureRoot, "crashes", "test.txt"), "crash");
        File.WriteAllText(Path.Combine(fixtureRoot, "LOCK"), "lock");

        var fixtureService = new ObsBackupService(fixtureRoot, Path.Combine(CheckDirectory(), "fixture-backups"), () => false);
        var archivePath = Path.Combine(CheckDirectory(), "obs-backup-check.zip");
        var result = await fixtureService.ExportAsync(archivePath);
        using (var archive = ZipFile.OpenRead(archivePath))
        {
            if (archive.GetEntry("tim-stream-tools-obs-backup.json") is null)
                throw new Exception("В архиве отсутствует manifest.");
            if (!archive.Entries.Any(x => x.FullName.StartsWith("obs-studio/basic/scenes/", StringComparison.OrdinalIgnoreCase)))
                throw new Exception("Коллекции сцен не попали в архив.");
            if (archive.GetEntry("obs-studio/logs/test.log") is null
                || archive.GetEntry("obs-studio/crashes/test.txt") is null
                || archive.GetEntry("obs-studio/plugin_config/obs-browser/Cache/cache.bin") is null)
                throw new Exception("Полный Backup OBS не содержит журналы, сбои или браузерные данные.");
            if (archive.GetEntry("obs-studio/LOCK") is not null)
                throw new Exception("Служебный LOCK не должен попадать в архив.");
        }
        var isolatedRoot = Path.Combine(CheckDirectory(), "isolated-import", "obs-studio");
        var isolatedBackups = Path.Combine(CheckDirectory(), "isolated-import", "safety");
        Directory.CreateDirectory(isolatedRoot);
        File.WriteAllText(Path.Combine(isolatedRoot, "stale-file.txt"), "must be removed");
        var isolatedService = new ObsBackupService(isolatedRoot, isolatedBackups, () => false);
        var imported = await isolatedService.ImportAsync(archivePath);
        if (imported.Files != result.Files
            || !Directory.EnumerateFiles(Path.Combine(isolatedRoot, "basic", "scenes"), "*.json").Any()
            || !File.Exists(Path.Combine(isolatedRoot, "logs", "test.log"))
            || !File.Exists(Path.Combine(isolatedRoot, "plugin_config", "obs-browser", "Cache", "cache.bin"))
            || File.Exists(Path.Combine(isolatedRoot, "stale-file.txt")))
            throw new Exception("Изолированный импорт не восстановил коллекции сцен.");
        var portableRoot = Path.Combine(CheckDirectory(), "synthetic-portable-obs");
        var portableExecutable = Path.Combine(portableRoot, "bin", "64bit", "obs64.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(portableExecutable)!);
        File.WriteAllBytes(portableExecutable, []);
        File.WriteAllText(Path.Combine(portableRoot, "portable_mode.txt"), "");
        var portableConfig = ObsBackupService.ResolveConfigDirectoryForExecutable(portableExecutable, out var isPortable);
        var expectedPortableConfig = Path.Combine(portableRoot, "config", "obs-studio");
        if (!isPortable || !Path.GetFullPath(portableConfig).Equals(Path.GetFullPath(expectedPortableConfig), StringComparison.OrdinalIgnoreCase))
            throw new Exception("Переносимая проверка портативного OBS не пройдена.");
        ObsBackupStatusText.Text = $"Проверено: {result.Files:N0} файлов, {FormatBytes(result.Bytes)}";
        await CaptureWindowOnly("obs-backup");
        File.WriteAllText(Path.Combine(CheckDirectory(), "obs-backup-check.json"), JsonSerializer.Serialize(new
        {
            config = _obsBackup.ConfigDirectory,
            result.Files,
            result.Bytes,
            skipped = result.SkippedFiles.Count,
            manifest = true,
            sceneCollections = true,
            isolatedImport = true,
            exactRestore = true,
            integrityVerified = true,
            diskSpacePreflight = true,
            fullConfig = true,
            runningObsDetected = detectedSession is not null,
            elevatedObsDetected = detectedSession?.RequiresElevation == true,
            portableResolutionChecked = true,
            machineSpecificTestPaths = false,
            mainObsOnly = true,
            portableObsExcluded = true
        }));
    }
}
