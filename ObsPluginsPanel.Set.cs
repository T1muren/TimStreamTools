using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using TimStreamTools.Services;

namespace TimStreamTools;

internal sealed partial class ObsPluginsPanel
{
    private readonly ObsPluginSetStore _setStore = new();
    private ObsPluginSetSnapshot _pluginSet = ObsPluginSetStore.Empty();
    private bool _setLoadFailed;
    private bool _restoringSet;
    private string? _setError;
    private readonly CheckBox _setOnly = new() { Content = "Мой набор", Margin = new Thickness(0, 0, 18, 0) };
    private readonly CheckBox _missingOnly = new() { Content = "Только недостающие из набора" };
    private readonly TextBlock _setSummary = new() { TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromRgb(164, 174, 190)), FontSize = 12 };
    private readonly Button _addPlugin = new() { Content = "+ Добавить по DLL…" };
    private readonly Button _addAllInstalled = new() { Content = "+ Все установленные в набор" };
    private readonly Button _exportSet = new() { Content = "Экспорт набора…" };
    private readonly Button _importSet = new() { Content = "Импорт набора…" };
    private readonly Button _downloadMissing = new() { Content = "Скачать недостающие" };

    private void ConfigurePluginSet(Panel panel)
    {
        BuildPluginSetSurface(panel);
        _grid.AddHandler(Button.ClickEvent, new RoutedEventHandler((_, e) =>
        {
            if (e.OriginalSource is not Button { Tag: "TogglePluginSet", DataContext: Row row }) return;
            e.Handled = true;
            TogglePluginInSet(row);
        }));
        _setOnly.Click += (_, _) => { if (_setOnly.IsChecked == true) _installedOnly.IsChecked = false; else _missingOnly.IsChecked = false; FilterRows(); };
        _missingOnly.Click += (_, _) => { if (_missingOnly.IsChecked == true) { _installedOnly.IsChecked = false; _setOnly.IsChecked = true; } FilterRows(); };
        _addPlugin.Click += (_, _) => AddPluginDll();
        _addAllInstalled.Click += (_, _) => AddAllInstalledToSet();
        _exportSet.Click += (_, _) => ExportPluginSet();
        _importSet.Click += (_, _) => ImportPluginSet();
        _downloadMissing.Click += async (_, _) => await DownloadMissingAsync();
    }
    private void LoadAndObserveSet(IEnumerable<ObsPluginInstallation> inventory)
    {
        try
        {
            _pluginSet = _setStore.Load();
            _pluginSet = ObsPluginSetStore.Observe(_pluginSet, inventory, DateTimeOffset.UtcNow);
            _setStore.Save(_pluginSet);
            _setLoadFailed = false; _setError = null;
        }
        catch (Exception ex) { _setLoadFailed = true; _setError = ex.GetBaseException().Message; }
    }
    private void UpdateSetSummary()
    {
        var managed = _pluginSet.Plugins.Where(entry => !ObsPluginManager.UpdatedByStreamDeck(entry.Dll)).ToArray();
        var selected = managed.Count(entry => entry.Restore);
        var missing = _rows.Count(row => row.InSet && row.Installation.DllPath is null);
        _setSummary.Text = _setError ?? $"В моём наборе: {selected} · Не хватает в OBS: {missing} · В истории: {managed.Length}";
        _setSavedCount.Text = selected.ToString();
        _setMissingCount.Text = missing.ToString();
        _setHistoryCount.Text = managed.Length.ToString();
        _setSummary.Visibility = _setError is null ? Visibility.Collapsed : Visibility.Visible;
    }
    private void UpdateSetButtons()
    {
        _addPlugin.IsEnabled = _importSet.IsEnabled = !_busy && !HasDownloads && !_restoringSet;
        _addAllInstalled.IsEnabled = !_busy && !HasDownloads && !_restoringSet && !_setLoadFailed &&
            _rows.Any(row => row.Installation.DllPath is not null && !row.InSet);
        _exportSet.IsEnabled = !_busy && !_setLoadFailed;
        _downloadMissing.IsEnabled = !_busy && !_restoringSet && !_setLoadFailed && _root is not null &&
            _rows.Any(row => row.InSet && row.Installation.DllPath is null && row.HasOfficialSource && row.DownloadCancellation is null);
        _downloadMissing.Visibility = _rows.Any(row => row.InSet && row.Installation.DllPath is null) ? Visibility.Visible : Visibility.Collapsed;
    }
    private void ApplySetToRows()
    {
        foreach (var row in _rows)
        {
            row.History = _pluginSet.Plugins.FirstOrDefault(entry => entry.Dll.Equals(row.Installation.Definition.Dll, StringComparison.OrdinalIgnoreCase));
            row.Notify();
        }
        UpdateSetSummary(); FilterRows(); UpdateButtons();
    }
    private void TogglePluginInSet(Row row)
    {
        if (_setLoadFailed) { _status.Text = _setError; return; }
        try
        {
            var entries = _pluginSet.Plugins.ToList();
            var old = entries.FirstOrDefault(entry => entry.Dll.Equals(row.Installation.Definition.Dll, StringComparison.OrdinalIgnoreCase));
            var entry = old is null ? new ObsPluginSetEntry(row.Installation.Definition.Dll, row.Name, row.Installation.Version, null, null, true) : old with { Restore = !old.Restore };
            entries.RemoveAll(item => item.Dll.Equals(entry.Dll, StringComparison.OrdinalIgnoreCase)); entries.Add(entry);
            var next = _pluginSet with { Plugins = entries };
            _setStore.Save(next); _pluginSet = next; ApplySetToRows();
            _status.Text = row.Name + (entry.Restore ? " добавлен в мой набор." : " убран из моего набора; история сохранена.");
        }
        catch (Exception ex) { _status.Text = "Не удалось сохранить набор: " + ex.GetBaseException().Message; }
    }
    private void AddAllInstalledToSet()
    {
        if (_busy || HasDownloads || _restoringSet || _setLoadFailed) return;
        try
        {
            // Use every detected row, not only cards visible through the current filter.
            var installed = _rows.Where(row => row.Installation.DllPath is not null).ToArray();
            var ids = installed.Select(row => row.Installation.Definition.Dll).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var added = installed.Count(row => !row.InSet);
            if (ids.Count == 0) { _status.Text = "Установленные плагины не обнаружены. Выберите OBS и перечитайте список."; return; }
            var observed = ObsPluginSetStore.Observe(_pluginSet, installed.Select(row => row.Installation), DateTimeOffset.UtcNow);
            var next = observed with { Plugins = observed.Plugins.Select(entry => ids.Contains(entry.Dll) ? entry with { Restore = true } : entry).ToList() };
            _setStore.Save(next); _pluginSet = next; ApplySetToRows();
            _status.Text = $"Добавлено в набор: {added}. Все обнаруженные установленные плагины ({ids.Count}) сохранены; прежние записи и история не удалены.";
        }
        catch (Exception ex) { _status.Text = "Не удалось добавить плагины: " + ex.GetBaseException().Message; }
    }
    private void AddPluginDll()
    {
        var dialog = new OpenFileDialog { Title = "Выберите DLL плагина — сохраняется только название и версия", Filter = "Плагин OBS|*.dll" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            if (_setLoadFailed) throw new InvalidDataException(_setError);
            var dll = Path.GetFileName(dialog.FileName);
            if (ObsPluginManager.UpdatedByStreamDeck(dll)) { _status.Text = "Этот компонент управляется приложением Elgato Stream Deck."; return; }
            var existing = _rows.FirstOrDefault(row => row.Installation.Definition.Dll.Equals(dll, StringComparison.OrdinalIgnoreCase));
            if (existing is { InSet: true }) { _status.Text = existing.Name + " уже есть в наборе."; return; }
            var definition = ObsPluginManager.Catalog.FirstOrDefault(plugin => plugin.Dll.Equals(dll, StringComparison.OrdinalIgnoreCase)) ?? new(Path.GetFileNameWithoutExtension(dll), dll, "", "");
            var row = existing ?? new Row(new(definition, null, System.Diagnostics.FileVersionInfo.GetVersionInfo(dialog.FileName).ProductVersion ?? ""));
            if (existing is null) _rows.Add(row);
            TogglePluginInSet(row);
            _installedOnly.IsChecked = false; _setOnly.IsChecked = true; _missingOnly.IsChecked = false; FilterRows(); _grid.SelectedItem = row;
        }
        catch (Exception ex) { _status.Text = "Не удалось добавить плагин: " + ex.GetBaseException().Message; }
    }
    private void ExportPluginSet()
    {
        var dialog = new SaveFileDialog { Title = "Сохраните набор вне папки программы", FileName = "Tim-Stream-Tools-мои-плагины.json", Filter = "Набор плагинов|*.json" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try { ObsPluginSetStore.Export(dialog.FileName, _pluginSet); _status.Text = "Набор и история экспортированы. Файл не содержит DLL, паролей и путей установки."; }
        catch (Exception ex) { _status.Text = "Ошибка экспорта: " + ex.GetBaseException().Message; }
    }
    private void ImportPluginSet()
    {
        var dialog = new OpenFileDialog { Title = "Импорт набора плагинов", Filter = "Набор плагинов|*.json" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            var imported = ObsPluginSetStore.Read(dialog.FileName);
            var next = ObsPluginSetStore.Merge(_pluginSet, imported);
            _setStore.Save(next); _pluginSet = next; _setLoadFailed = false;
            _installedOnly.IsChecked = false; _setOnly.IsChecked = true; _missingOnly.IsChecked = false;
            RefreshLocal(); _status.Text = "Набор объединён с текущим. Для отсутствующих плагинов нажмите «Скачать недостающие». Импорт ничего не устанавливает.";
        }
        catch (Exception ex) { _status.Text = "Ошибка импорта: " + ex.GetBaseException().Message; }
    }
    private async Task DownloadMissingAsync()
    {
        if (_busy || _restoringSet || _root is null || _setLoadFailed) return;
        var missing = _rows.Where(row => row.InSet && row.Installation.DllPath is null && row.HasOfficialSource && row.DownloadCancellation is null).ToArray();
        _restoringSet = true; UpdateButtons();
        var transfers = new List<Task>();
        try
        {
            foreach (var row in missing)
            {
                try
                {
                    SetDownloadStatus(row, "Проверяем выпуск…", "Проверяем официальный выпуск для восстановления набора…");
                    var release = await _manager.CheckAsync(row.Installation.Definition, CancellationToken.None);
                    row.Release = release; row.Notify();
                    var legacy = release.Assets.Any(asset => asset.Name.Contains("legacy", StringComparison.OrdinalIgnoreCase));
                    var asset = release.Assets.Where(asset => ObsPluginManager.CompatibleAsset(asset.Name, _obsVersion, legacy))
                        .OrderByDescending(asset => asset.IsInstaller).ThenBy(asset => asset.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
                    if (asset is null) { SetDownloadStatus(row, "Нет подходящего пакета", "У автора нет подходящего Windows-пакета для выбранного OBS."); continue; }
                    row.SelectedAssetUrl = asset.Url;
                    transfers.Add(DownloadRowAsync(row, release, asset));
                }
                catch (Exception ex) { SetDownloadStatus(row, "Ошибка проверки", ex.GetBaseException().Message); }
            }
            await Task.WhenAll(transfers);
            var completed = missing.Count(row => row.DownloadStatus == "Скачано");
            _status.Text = $"Скачано из набора: {completed}. Пропущено или не скачано: {missing.Length - completed}. Установка выполняется отдельно; OBS не изменён.";
        }
        finally { _restoringSet = false; UpdateButtons(); }
    }
}
