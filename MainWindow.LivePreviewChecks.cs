using System.IO;
using System.Net.Http;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using TimStreamTools.Models;
using TimStreamTools.Services;

namespace TimStreamTools;

public partial class MainWindow
{
    private async Task RunLivePreviewChecks()
    {
        Directory.CreateDirectory(CheckDirectory());
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        var checkedWidgets = new List<object>();

        foreach (var stored in _store.All)
        {
            var widget = _store.Find(stored.Id) ?? throw new Exception($"Виджет {stored.Name} не найден.");
            _current = widget;
            LoadEditor(widget);
            ShowEditor();

            var expectedPath = RouletteKinds.IsGroupedRoulette(widget.Kind)
                ? "/roulette/overlay"
                : $"/widget/{Uri.EscapeDataString(widget.Id)}";
            var completed = new TaskCompletionSource<CoreWebView2NavigationCompletedEventArgs>();
            void Done(object? sender, CoreWebView2NavigationCompletedEventArgs args)
            {
                if (args.IsSuccess && PreviewBrowser.Source?.AbsolutePath == expectedPath) completed.TrySetResult(args);
            }
            PreviewBrowser.CoreWebView2.NavigationCompleted += Done;
            try
            {
                await RefreshPreview(false);
                if (PreviewBrowser.Source?.AbsolutePath != expectedPath)
                    throw new Exception($"{widget.Name}: предпросмотр открыл не источник OBS, а {PreviewBrowser.Source}.");
                var result = await completed.Task.WaitAsync(TimeSpan.FromSeconds(10));
                var response = await http.GetAsync(_server.BaseUrl + expectedPath);
                if (!response.IsSuccessStatusCode) throw new Exception($"{widget.Name}: источник OBS вернул {(int)response.StatusCode}.");
                checkedWidgets.Add(new { widget.Id, widget.Name, widget.Kind, url = expectedPath, live = true });
            }
            finally { PreviewBrowser.CoreWebView2.NavigationCompleted -= Done; }
        }

        File.WriteAllText(Path.Combine(CheckDirectory(), "live-preview-check.json"), JsonSerializer.Serialize(new
        {
            widgets = checkedWidgets.Count,
            allUseObsSource = checkedWidgets.Count == _store.All.Count,
            checkedWidgets
        }, new JsonSerializerOptions { WriteIndented = true }));
        _dirty = false;
    }
}
