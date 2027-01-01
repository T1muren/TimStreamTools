using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Microsoft.Win32;
using TimStreamTools.Services;

namespace TimStreamTools;

internal sealed partial class ObsPluginsPanel : Grid
{
    private sealed class Row(ObsPluginInstallation installation) : INotifyPropertyChanged
    {
        public ObsPluginInstallation Installation { get; set; } = installation;
        public string Name => Installation.Name;
        public string Installed => Installation.Installed;
        public string Latest => Release?.Tag ?? "—";
        public string Monogram => new string(Name.Split([' ', '/', '-'], StringSplitOptions.RemoveEmptyEntries).Take(2).Select(word => char.ToUpperInvariant(word[0])).ToArray());
        public string InstalledLabel => "Установлен: " + Installed;
        public string LatestLabel => "Последний: " + Latest;
        public ObsPluginSetEntry? History { get; set; }
        public bool InSet => History?.Restore == true;
        public bool HasOfficialSource => ObsPluginManager.Catalog.Contains(Installation.Definition);
        public string SetButtonText => InSet ? "✓ В моём наборе · убрать" : "+ В мой набор";
        public string HistoryLabel => History is null ? "" : History.LastSeenUtc is null ? "Добавлен в набор вручную" : Installation.DllPath is null
            ? $"Был установлен: {History.LastVersion} · {History.LastSeenUtc?.LocalDateTime:d}"
            : InSet ? "Включён в мой набор" : "Можно добавить в мой набор";
        public string StatusColor => DownloadCancellation is not null || IsInstalling || DownloadStatus == "Скачано" ? "#FF912F" : Status switch
        {
            "Есть обновление" or "Можно установить" => "#FF912F",
            "Актуальная" or "Установлена новее" => "#69D5A6",
            "Ошибка проверки" => "#FF817C",
            _ => "#9DA5B5"
        };
        private string _status = "Не проверено";
        public string Status { get => _status; set { _status = value; Notify(); } }
        public string DisplayStatus => IsInstalling ? "Устанавливается…" : DownloadStatus ??
            (InSet && Installation.DllPath is null ? "Не хватает в OBS" : !HasOfficialSource ? "Источник обновлений не настроен" : Status);
        public double TransferProgress { get; set; }
        public bool IsInstalling { get; set; }
        public bool IsBatchDownloading { get; set; }
        public bool ShowProgress => DownloadCancellation is not null || IsBatchDownloading || IsInstalling || DownloadStatus is "Скачано" or "Установка завершена" or "Обновлён";
        public string? DownloadStatus { get; set; }
        public string? OperationMessage { get; set; }
        public string? SelectedAssetUrl { get; set; }
        public CancellationTokenSource? DownloadCancellation { get; set; }
        public Dictionary<string, ObsPluginDownload> Downloads { get; } = new(StringComparer.Ordinal);
        public event PropertyChangedEventHandler? PropertyChanged;
        public void Notify() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        public ObsPluginRelease? Release { get; set; }
    }
    private readonly ObsPluginManager _manager;
    private readonly ObservableCollection<Row> _rows = [];
    private readonly TextBlock _path = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _other = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), FontSize = 11 };
    private readonly CheckBox _installedOnly = new() { Content = "Только установленные", IsChecked = true, Margin = new Thickness(0, 10, 0, 8) };
    private readonly ListBox _grid = new() { SelectionMode = SelectionMode.Single, MinHeight = 160, Height = 340 };
    private readonly TextBox _notes = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Height = 110, Margin = new Thickness(0, 7, 0, 7) };
    private readonly ComboBox _assets = new() { Margin = new Thickness(0, 6, 0, 8), MinWidth = 280 };
    private readonly Button _choose = new() { Content = "Выбрать OBS…" };
    private readonly Button _refresh = new() { Content = "Перечитать список" };
    private readonly Button _check = new() { Content = "Проверить обновления" };
    private readonly Button _downloadButton = new() { Content = "Скачать" };
    private readonly Button _install = new() { Content = "Установить / обновить" };
    private readonly Button _cancel = new() { Content = "Отмена", IsEnabled = false };
    private readonly Button _openDownloads = new() { Content = "Загрузки" };
    private readonly Button _openBackups = new() { Content = "Резервные копии" };
    private string? _root;
    private string _obsVersion = "";
    private bool _busy;
    private bool _loaded;
    private CancellationTokenSource? _cancellation;
    private bool _changingSelection;
    private bool HasDownloads => _rows.Any(row => row.DownloadCancellation is not null);

    internal ObsPluginsPanel(ObsPluginManager? manager = null)
    {
        _manager = manager ?? new();
        var panel = new StackPanel { Margin = new Thickness(4, 8, 14, 4) };
        Children.Add(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        ConfigurePluginHeader(panel);
        ConfigurePluginSet(panel);
        ConfigurePluginFilters(panel);
        ConfigureCards();
        _grid.ItemsSource = _rows; panel.Children.Add(_grid);
        panel.Children.Add(new TextBlock { Text = "Изменения и совместимость — описание автора", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 0) });
        panel.Children.Add(_notes); panel.Children.Add(_assets);
        AddButtons(panel, _downloadButton, _install, _openDownloads, _openBackups);
        panel.Children.Add(new TextBlock
        {
            Text = "Стабильные выпуски из официальных репозиториев. Установка EXE/MSI запускается здесь, без браузера, при закрытом OBS. ZIP можно скачать и открыть в папке загрузок. Совместимость также проверьте по описанию автора.",
            TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 6, 0, 0)
        });
        panel.Children.Add(_status); panel.Children.Add(_other);
        _installedOnly.Click += (_, _) =>
        {
            if (_installedOnly.IsChecked == true) { _setOnly.IsChecked = false; _missingOnly.IsChecked = false; }
            FilterRows();
        };
        _grid.SelectionChanged += (_, _) => ShowSelection();
        _assets.SelectionChanged += (_, _) =>
        {
            if (_changingSelection) return;
            if (_grid.SelectedItem is Row row) row.SelectedAssetUrl = (_assets.SelectedItem as ObsPluginAsset)?.Url;
            UpdateButtons();
        };
        _choose.Click += (_, _) =>
        {
            var dialog = new OpenFileDialog { Title = "Выберите bin\\64bit\\obs64.exe", Filter = "OBS Studio|obs64.exe" };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
            try { ObsPluginManager.SaveObsPath(dialog.FileName); RefreshLocal(); }
            catch (Exception ex) { _status.Text = ex.GetBaseException().Message; }
        };
        _refresh.Click += (_, _) => RefreshLocal();
        _check.Click += async (_, _) => await CheckUpdatesAsync();
        _downloadButton.Click += async (_, _) => await DownloadAsync();
        _install.Click += async (_, _) => await InstallAsync();
        _updateAll.Click += async (_, _) => await UpdateAllSequentiallyAsync();
        _cancel.Click += (_, _) =>
        {
            if (_cancellation is not null) _cancellation.Cancel();
            else if (_grid.SelectedItem is Row row) row.DownloadCancellation?.Cancel();
            UpdateButtons();
        };
        _openDownloads.Click += (_, _) => OpenFolder("downloads");
        _openBackups.Click += (_, _) => OpenFolder("backups");
        Loaded += (_, _) => { if (!_loaded) { _loaded = true; RefreshLocal(); } };
        Unloaded += (_, _) => { if (!_batchRunning) _cancellation?.Cancel(); };
        UpdateButtons();
    }
    private static void AddButtons(Panel panel, params Button[] buttons)
    {
        var row = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        foreach (var button in buttons) { button.Margin = new Thickness(0, 0, 7, 7); button.Padding = new Thickness(10, 7, 10, 7); row.Children.Add(button); }
        panel.Children.Add(row);
    }
    private void RefreshLocal()
    {
        if (HasDownloads || _restoringSet) return; // Do not discard rows owning running transfers.
        try
        {
            _root = ObsPluginManager.FindObsRoot();
            _obsVersion = _root is null ? "" : ObsPluginManager.ObsVersion(_root);
            _path.Text = _root is null ? "OBS не найден. Мой набор доступен; выберите obs64.exe для проверки установки." : $"OBS {_obsVersion} · {_root}";
            var inventory = _root is null
                ? ObsPluginManager.Catalog.Select(plugin => new ObsPluginInstallation(plugin, null, "")).ToList()
                : ObsPluginManager.Inventory(_root).ToList();
            if (_root is not null) inventory.AddRange(ObsPluginManager.UnknownInstallations(_root));
            LoadAndObserveSet(inventory);
            foreach (var entry in _pluginSet.Plugins.Where(entry => !ObsPluginManager.UpdatedByStreamDeck(entry.Dll)
                && !inventory.Any(item => item.Definition.Dll.Equals(entry.Dll, StringComparison.OrdinalIgnoreCase))))
                inventory.Add(new(new(entry.Name, entry.Dll, "", ""), null, ""));
            var previous = _rows.ToDictionary(row => row.Installation.Definition.Dll);
            _rows.Clear();
            foreach (var item in inventory)
            {
                var row = previous.GetValueOrDefault(item.Definition.Dll) ?? new Row(item);
                row.Installation = item;
                row.History = _pluginSet.Plugins.FirstOrDefault(entry => entry.Dll.Equals(item.Definition.Dll, StringComparison.OrdinalIgnoreCase));
                if (row.Release is not null) row.Status = ObsPluginManager.UpdateStatus(item, row.Release);
                if (row.Release is not null && (row.Status is "Актуальная" or "Установлена новее") &&
                    (row.DownloadStatus is "Проверьте установку" or "Ошибка обновления" or "Ручная установка"))
                {
                    row.DownloadStatus = null;
                    row.OperationMessage = "Версия подтверждена по DLL: " + item.Version;
                }
                _rows.Add(row);
            }
            var others = _root is null ? [] : ObsPluginManager.UntrackedDlls(_root);
            _other.Text = others.Count == 0 ? "" : "Другие DLL без настроенного источника обновлений (не изменяются): " + string.Join(", ", others);
            _status.Text = "Список прочитан. Проверка версий запускается по кнопке.";
            FilterRows();
            UpdateSetSummary();
        }
        catch (Exception ex) { _status.Text = "Не удалось прочитать OBS: " + ex.GetBaseException().Message; }
        finally { UpdateButtons(); }
    }
    private void FilterRows()
    {
        var view = CollectionViewSource.GetDefaultView(_rows);
        view.Filter = value => value is Row row && (_installedOnly.IsChecked != true || row.Installation.DllPath is not null)
            && (_setOnly.IsChecked != true || row.InSet) && (_missingOnly.IsChecked != true || row.InSet && row.Installation.DllPath is null);
        if (_grid.SelectedItem is null) _grid.SelectedItem = view.Cast<Row>().FirstOrDefault();
        SyncPluginFilters();
        ShowSelection();
    }
    private void ShowSelection()
    {
        _changingSelection = true;
        try
        {
        _assets.ItemsSource = null; _notes.Text = "Выберите плагин и проверьте обновления.";
        if (_grid.SelectedItem is Row selected)
        {
            _notes.Text = selected.HasOfficialSource ? "Проверьте обновления, чтобы выбрать пакет для скачивания." :
                "Плагин сохранён в истории. Автоматическое скачивание для него не настроено; установите его вручную из официального источника автора.";
            _status.Text = selected.OperationMessage ?? selected.HistoryLabel;
        }
        if (_grid.SelectedItem is Row { Release: { } release } row)
        {
            var hasLegacy = release.Assets.Any(asset => asset.Name.Contains("legacy", StringComparison.OrdinalIgnoreCase));
            var assets = release.Assets.Where(asset => ObsPluginManager.CompatibleAsset(asset.Name, _obsVersion, hasLegacy)).OrderByDescending(asset => asset.IsInstaller).ToArray();
            _assets.ItemsSource = assets;
            _assets.SelectedItem = assets.FirstOrDefault(asset => asset.Url == row.SelectedAssetUrl) ?? assets.FirstOrDefault();
            row.SelectedAssetUrl = (_assets.SelectedItem as ObsPluginAsset)?.Url;
            var notes = release.Notes.Length > 40000 ? release.Notes[..40000] : release.Notes;
            _notes.Text = $"Выпуск {release.Tag} · {release.Published.LocalDateTime:d}\n\n{notes}";
            if (assets.Length == 0) _status.Text = "В этом выпуске нет подходящего Windows-пакета для выбранного OBS.";
            else _status.Text = row.OperationMessage ?? "Выберите пакет и нажмите «Скачать». Можно скачивать несколько плагинов одновременно.";
        }
        }
        finally { _changingSelection = false; }
        UpdateButtons();
    }
    private void UpdateButtons()
    {
        var selected = _grid.SelectedItem as Row;
        _choose.IsEnabled = _refresh.IsEnabled = !_busy && !HasDownloads && !_restoringSet;
        _installedOnly.IsEnabled = _grid.IsEnabled = !_busy;
        _assets.IsEnabled = !_busy && selected?.DownloadCancellation is null;
        _check.IsEnabled = !_busy && !HasDownloads && !_restoringSet && _root is not null;
        _updateAll.IsEnabled = !_busy && !HasDownloads && !_restoringSet && _root is not null && _rows.Any(row => row.HasOfficialSource && row.Installation.DllPath is not null);
        UpdateSetButtons();
        _cancel.IsEnabled = _cancellation is { IsCancellationRequested: false } || selected?.DownloadCancellation is not null;
        _cancel.Content = _batchRunning ? (_cancellation?.IsCancellationRequested == true ? "Останавливаем очередь…" : _batchInstalling ? "Остановить после установки" : "Остановить очередь") : _cancellation is not null ? "Отменить проверку" : "Отменить загрузку";
        var asset = _assets.SelectedItem as ObsPluginAsset;
        var downloaded = asset is null ? null : selected?.Downloads.GetValueOrDefault(asset.Url);
        var alreadyInstalled = selected?.Release is { } release &&
            (ObsPluginManager.UpdateStatus(selected.Installation, release) is "Актуальная" or "Установлена новее");
        _downloadButton.IsEnabled = !_busy && selected is { Release: not null, DownloadCancellation: null } && asset is not null;
        _downloadButton.Content = selected?.DownloadCancellation is not null ? "Скачивается…" : downloaded is not null ? "Скачать заново" : "Скачать";
        _install.Content = alreadyInstalled ? "Уже установлено" : "Установить / обновить";
        _install.IsEnabled = !_busy && !HasDownloads && !alreadyInstalled && downloaded is { Asset.IsInstaller: true };
        UpdatePluginLayoutState();
    }
    private async Task CheckUpdatesAsync()
    {
        if (_busy || HasDownloads || _restoringSet || _root is null) return;
        _busy = true; _cancellation = new(); UpdateButtons();
        var succeeded = 0; var failed = 0;
        try
        {
            var rows = CollectionViewSource.GetDefaultView(_rows).Cast<Row>().Where(row => row.HasOfficialSource).ToArray();
            foreach (var row in rows)
            {
                _cancellation.Token.ThrowIfCancellationRequested();
                _status.Text = "Проверяем " + row.Name + "…";
                try
                {
                    row.Release = await _manager.CheckAsync(row.Installation.Definition, _cancellation.Token);
                    row.Status = ObsPluginManager.UpdateStatus(row.Installation, row.Release); succeeded++;
                }
                catch (OperationCanceledException) when (_cancellation.IsCancellationRequested) { throw; }
                catch (Exception ex) { row.Status = "Ошибка проверки"; _notes.Text = row.Name + ": " + ex.GetBaseException().Message; failed++; }
            }
            _grid.Items.Refresh(); ShowSelection();
            _status.Text = $"Проверено: {succeeded}; ошибок: {failed}. OBS и плагины не изменены.";
        }
        catch (OperationCanceledException) { _status.Text = "Проверка отменена."; }
        finally { _cancellation.Dispose(); _cancellation = null; _busy = false; UpdateButtons(); }
    }
    private async Task DownloadAsync()
    {
        if (_busy || _grid.SelectedItem is not Row { Release: { } release, DownloadCancellation: null } row || _assets.SelectedItem is not ObsPluginAsset asset) return;
        await DownloadRowAsync(row, release, asset);
    }
    private async Task DownloadRowAsync(Row row, ObsPluginRelease release, ObsPluginAsset asset)
    {
        if (row.DownloadCancellation is not null) return;
        using var cancellation = new CancellationTokenSource();
        row.DownloadCancellation = cancellation;
        row.TransferProgress = 0;
        SetDownloadStatus(row, "Подключение…", "Подключаемся к серверу загрузки…");
        UpdateButtons();
        try
        {
            var download = await _manager.DownloadAsync(row.Installation.Definition, release, asset, new Progress<string>(text =>
            {
                if (ReferenceEquals(row.DownloadCancellation, cancellation) && !cancellation.IsCancellationRequested)
                    SetDownloadStatus(row, text, text);
            }), cancellation.Token);
            row.Downloads[asset.Url] = download;
            SetDownloadStatus(row, "Скачано", asset.IsInstaller ? "Скачано. Для установки закройте OBS и нажмите «Установить / обновить»." : "ZIP скачан. Нажмите «Загрузки», чтобы открыть архив; автоматическая распаковка не выполняется.");
        }
        catch (OperationCanceledException) { SetDownloadStatus(row, "Отменено", "Загрузка отменена."); }
        catch (Exception ex) { SetDownloadStatus(row, "Ошибка загрузки", "Ошибка загрузки: " + ex.GetBaseException().Message); }
        finally { row.DownloadCancellation = null; row.Notify(); UpdateButtons(); }
    }
    private void SetDownloadStatus(Row row, string status, string message)
    {
        var match = System.Text.RegularExpressions.Regex.Match(status, @"^Скачивание: (\d+)%");
        if (match.Success && int.TryParse(match.Groups[1].Value, out var percent)) row.TransferProgress = Math.Clamp(percent, 0, 100);
        else if (status == "Скачано") row.TransferProgress = 100;
        row.DownloadStatus = status; row.OperationMessage = message; row.Notify();
        if (ReferenceEquals(_grid.SelectedItem, row)) _status.Text = message;
    }
    private async Task InstallAsync()
    {
        if (_busy || HasDownloads || _root is null || _grid.SelectedItem is not Row row ||
            _assets.SelectedItem is not ObsPluginAsset asset || !row.Downloads.TryGetValue(asset.Url, out var download)) return;
        if (row.Release is { } release && (ObsPluginManager.UpdateStatus(row.Installation, release) is "Актуальная" or "Установлена новее"))
        { _status.Text = "Эта или более новая версия уже установлена."; UpdateButtons(); return; }
        _busy = true; row.IsInstalling = true; row.Notify(); UpdateButtons();
        try
        {
            _status.Text = "Резервная копия и запуск официального установщика…";
            var backup = await ObsPluginManager.InstallAsync(download, row.Installation, _root);
            RefreshLocal();
            SetDownloadStatus(row, "Установка завершена", "Установщик завершён. Версия перечитана из DLL; запустите OBS для проверки плагина. Копия: " + backup);
        }
        catch (Exception ex) { SetDownloadStatus(row, "Ошибка установки", ex.GetBaseException().Message); }
        finally { row.IsInstalling = false; row.Notify(); _busy = false; UpdateButtons(); }
    }
    private void OpenFolder(string child)
    {
        try { var path = Path.Combine(ObsPluginManager.Folder, child); Directory.CreateDirectory(path); Process.Start(new ProcessStartInfo("explorer.exe", path) { UseShellExecute = true }); }
        catch (Exception ex) { _status.Text = ex.GetBaseException().Message; }
    }
}
