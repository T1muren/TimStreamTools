using System.Windows;
using System.Windows.Controls;
using TimStreamTools.Services;

namespace TimStreamTools;

internal sealed partial class ObsPluginsPanel
{
    private readonly Button _updateAll = new() { Content = "Обновить всё по очереди" };
    private readonly TextBlock _batchSummary = new()
    {
        Text = "",
        TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 2, 0, 8)
    };
    private bool _batchRunning;
    private bool _batchInstalling;
    private async Task UpdateAllSequentiallyAsync()
    {
        if (_busy || HasDownloads || _restoringSet || _root is null) return;
        var root = _root;
        var plugins = _rows.Where(row => row.Installation.DllPath is not null && row.HasOfficialSource).Select(row => row.Installation).ToArray();
        if (plugins.Length == 0) return;
        _busy = _batchRunning = true;
        _cancellation = new();
        _installedOnly.IsChecked = true; _setOnly.IsChecked = _missingOnly.IsChecked = false; FilterRows(); UpdateButtons();
        var log = new List<string>();
        try
        {
            var updater = new ObsPluginBatchUpdater(_manager);
            var result = await updater.RunAsync(root, _obsVersion, plugins, item =>
            {
                var row = _rows.First(candidate => candidate.Installation.Definition.Dll == item.Plugin.Definition.Dll);
                row.Release = item.Release ?? row.Release;
                row.Installation = item.Plugin;
                row.IsInstalling = item.Stage == "Installing";
                if (item.Stage == "Downloading" && !row.IsBatchDownloading) row.TransferProgress = 0;
                row.IsBatchDownloading = item.Stage == "Downloading";
                _batchInstalling = row.IsInstalling;
                if (item.Download is { } download) { row.Downloads[download.Asset.Url] = download; row.SelectedAssetUrl = download.Asset.Url; row.TransferProgress = 100; }
                var label = item.Stage switch
                {
                    "Checking" => "Проверяем выпуск…", "Downloading" => item.Message.StartsWith("Скачивание:") ? item.Message : "Подключение…",
                    "Downloaded" => "Скачано", "Installing" => "Устанавливается…", "Updated" => "Обновлён",
                    "Current" => "Без обновлений", "Skipped" => "Ручная установка", "Cancelled" => "Остановлено",
                    "Unconfirmed" => "Проверьте установку", _ => "Ошибка обновления"
                };
                _grid.SelectedItem = row;
                _grid.ScrollIntoView(row);
                SetDownloadStatus(row, label, item.Message);
                row.Notify(); UpdateButtons();
                _batchSummary.Text = row.Name + " · " + item.Message;
                if (item.Stage is "Updated" or "Skipped" or "Failed" or "Unconfirmed" or "Cancelled" or "Current") log.Add(row.Name + ": " + item.Message);
            }, _cancellation.Token);
            var updated = result.Outcomes.Count(item => item.State == "Updated");
            _batchSummary.Text = $"{(result.Stopped ? "Очередь остановлена" : "Готово")}. Обновлено: {updated}; без обновлений: {result.Outcomes.Count(item => item.State == "Current")}; пропущено: {result.Outcomes.Count(item => item.State == "Skipped")}; ошибок/не подтверждено: {result.Outcomes.Count(item => item.State is "Failed" or "Unconfirmed")}.";
        }
        catch (Exception ex) { _batchSummary.Text = ex.GetBaseException().Message; }
        finally
        {
            foreach (var row in _rows) { row.IsInstalling = row.IsBatchDownloading = false; row.Notify(); }
            _batchRunning = _batchInstalling = false; _busy = false;
            _cancellation.Dispose(); _cancellation = null;
            RefreshLocal();
            if (log.Count > 0) _notes.Text = string.Join("\n\n", log);
            _status.Text = _batchSummary.Text;
            UpdateButtons();
        }
    }
}
