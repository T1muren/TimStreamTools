using System.IO;
using System.Windows;
using TimStreamTools.Services;

namespace TimStreamTools;

public partial class MainWindow
{
    private bool _refreshingObsSources;

    private async void CheckObsWebSocket_Click(object sender, RoutedEventArgs e)
    {
        await UpdateObsWebSocketStatusAsync(true);
    }

    private async Task UpdateObsWebSocketStatusAsync(bool showFooter)
    {
        CheckObsWebSocketButton.IsEnabled = false;
        ObsWebSocketStatusText.Text = "OBS WebSocket: подключаемся…";
        try
        {
            var result = await _obsRefresh.CheckConnectionAsync();
            ObsWebSocketStatusText.Text = result.Connected
                ? $"● Подключено · {result.Endpoint}" + (string.IsNullOrWhiteSpace(result.ObsVersion) ? "" : $" · OBS {result.ObsVersion}")
                : $"● Нет подключения · {result.Endpoint}";
            ObsWebSocketStatusText.Foreground = result.Connected
                ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(111, 208, 163))
                : System.Windows.Media.Brushes.Salmon;
            if (showFooter)
                FooterStatus.Text = result.Connected
                    ? "OBS WebSocket подключён"
                    : "OBS WebSocket недоступен · " + (result.Error ?? "проверьте настройки OBS");
        }
        finally
        {
            CheckObsWebSocketButton.IsEnabled = true;
        }
    }

    private async void RefreshObsSources_Click(object sender, RoutedEventArgs e)
    {
        await RefreshAllObsSourcesAsync(true);
    }

    private async Task RefreshAllObsSourcesAsync(bool showResult)
    {
        if (_refreshingObsSources || _closing) return;
        _refreshingObsSources = true;
        RefreshObsButton.IsEnabled = false;
        var oldContent = RefreshObsButton.Content;
        RefreshObsButton.Content = "↻  Обновляем…";
        if (showResult) FooterStatus.Text = "Подключаемся к OBS и обновляем источники Tim Stream Tools…";
        try
        {
            // Refresh browser pages only. Music has its own explicit reconnect
            // action; restarting it here needlessly tears down media sessions.
            var result = await _obsRefresh.RefreshAllWidgetsAsync(_server.BaseUrl, _store.All);
            await UpdateObsWebSocketStatusAsync(false);
            await WriteObsRefreshLogAsync(result.Connected, result.Refreshed, result.Error);
            if (!showResult) return;
            FooterStatus.Text = !result.Connected
                ? "OBS сейчас не подключён · " + (result.Error ?? "WebSocket недоступен")
                : result.Refreshed > 0
                    ? $"OBS обновлён · источников: {result.Refreshed}"
                    : "Источники Tim Stream Tools в OBS не найдены";
        }
        catch (Exception ex)
        {
            if (showResult) FooterStatus.Text = "Не удалось обновить OBS · " + ex.GetBaseException().Message;
        }
        finally
        {
            _refreshingObsSources = false;
            RefreshObsButton.IsEnabled = true;
            RefreshObsButton.Content = oldContent;
        }
    }

    private static async Task WriteObsRefreshLogAsync(bool connected, int refreshed, string? error)
    {
        try
        {
            var data = AppDataPaths.DataDirectory;
            Directory.CreateDirectory(data);
            await File.AppendAllTextAsync(
                Path.Combine(data, "obs-refresh.log"),
                $"{DateTimeOffset.Now:O}\tall=true\tconnected={connected}\trefreshed={refreshed}\terror={error ?? "-"}{Environment.NewLine}");
        }
        catch { }
    }
}
