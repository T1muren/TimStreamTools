using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using TimStreamTools.Services;

namespace TimStreamTools;

internal sealed partial class ObsPluginsPanel
{
    internal static async Task CheckParallelDownloadsAsync(string directory)
    {
        Directory.CreateDirectory(directory);
        using var handler = new DownloadCheckHandler();
        using var http = new HttpClient(handler);
        var panel = new ObsPluginsPanel(new ObsPluginManager(http)) { _root = "offline-test", _obsVersion = "32.2.2", _loaded = true };
        panel._installedOnly.IsChecked = false;
        foreach (var plugin in ObsPluginManager.Catalog.Take(2))
        {
            var asset = new ObsPluginAsset("test-windows-x64.exe", $"https://github.com/{plugin.Repository}/releases/download/v1/test-windows-x64.exe", 8, null);
            panel._rows.Add(new Row(new(plugin, "fixture-only.dll", "0.0.1"))
                { Release = new("1.0.0", "Offline fixture", DateTimeOffset.Now, [asset]) });
        }
        void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
        panel._grid.SelectedIndex = 0;
        var first = panel.DownloadAsync();
        Require(!first.IsCompleted && panel._grid.IsEnabled, "First transfer blocked navigation.");
        panel._grid.SelectedIndex = 1;
        Require(panel._downloadButton.IsEnabled && panel._assets.IsEnabled, "Cannot start another plugin download.");
        var second = panel.DownloadAsync();
        Require(!second.IsCompleted && handler.Requests == 2 && panel._rows.All(row => row.DownloadCancellation is not null), "Transfers are not independent.");
        panel.SetDownloadStatus(panel._rows[0], "Скачивание: 37% · 3 МБ", "First transfer progress");
        Require(panel._rows[0].TransferProgress == 37 && panel._rows[1].TransferProgress == 0 && panel._rows.All(row => row.ShowProgress), "Progress bars are not independent.");
        await panel.DownloadAsync();
        Require(handler.Requests == 2, "Duplicate transfer started for the same plugin.");
        handler.Gates[0].SetResult();
        await first.WaitAsync(TimeSpan.FromSeconds(5));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Require(panel._grid.SelectedIndex == 1 && panel._rows[1].DownloadCancellation is not null, "Completing first transfer changed the second.");
        Require(panel._rows[0].Downloads.Count == 1 && panel._rows[1].Downloads.Count == 0, "Package attached to the wrong row.");
        Require(!panel._status.Text.StartsWith("Скачано"), "Background transfer overwrote selected plugin status.");
        panel._grid.SelectedIndex = 0;
        Require(!panel._install.IsEnabled, "Installation allowed while another download is active.");
        panel._grid.SelectedIndex = 1;
        panel._cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await second.WaitAsync(TimeSpan.FromSeconds(5));
        Require(panel._rows[1].DownloadStatus == "Отменено" && !panel.HasDownloads, "Selected transfer cancellation failed.");
        panel._grid.SelectedIndex = 0;
        Require(panel._install.IsEnabled && panel._downloadButton.Content.Equals("Скачать заново"), "Downloaded package lost on selection change.");
        Require(File.Exists(panel._rows[0].Downloads.Values.Single().Path), "Completed package was removed when cancelling another plugin.");
        panel._grid.SelectedIndex = 1;
        var retry = panel.DownloadAsync();
        handler.Gates[1].SetResult();
        await retry.WaitAsync(TimeSpan.FromSeconds(5));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Require(panel._rows.All(row => row.Downloads.Count == 1) && panel._rows[1].DownloadStatus == "Скачано", "Retry or stale progress handling failed.");
        Require(panel._rows.All(row => row.TransferProgress == 100), "Completed progress did not reach 100%.");
        panel._rows[0].Installation = panel._rows[0].Installation with { Version = "1.0.0" };
        panel._grid.SelectedIndex = 0; panel.UpdateButtons();
        Require(!panel._install.IsEnabled && panel._install.Content.Equals("Уже установлено"), "Confirmed installed version still offers installation.");
        Require(!Directory.EnumerateFiles(ObsPluginManager.Folder, "*.part", SearchOption.AllDirectories).Any(), "Cancelled partial file retained.");
        File.WriteAllText(Path.Combine(directory, "result.txt"), "PASS: two concurrent downloads; navigation; duplicate guard; per-plugin progress/package; selected cancellation; retry; partial cleanup; no network or plugin installation.");
    }

    private sealed class DownloadCheckHandler : HttpMessageHandler
    {
        internal TaskCompletionSource[] Gates { get; } = [new(TaskCreationOptions.RunContinuationsAsynchronously), new(TaskCreationOptions.RunContinuationsAsynchronously)];
        internal int Requests { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            var index = request.RequestUri!.AbsolutePath.Contains("obs-move-transition", StringComparison.Ordinal) ? 0 : 1;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { RequestMessage = request, Content = new StreamContent(new DownloadCheckStream(Gates[index].Task)) });
        }
    }
    private sealed class DownloadCheckStream(Task gate) : MemoryStream("fixture!"u8.ToArray())
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await gate.WaitAsync(cancellationToken);
            return await base.ReadAsync(buffer, cancellationToken);
        }
    }
}
