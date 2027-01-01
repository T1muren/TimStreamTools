using System.Windows;
using System.IO;
using System.Text.Json;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using TimStreamTools.Services;

namespace TimStreamTools;

public partial class MainWindow
{
    private readonly ObsMissingFileService _obsMissingFiles = new();
    private readonly DispatcherTimer _obsHtmlTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private bool _checkingObsHtml;

    private async void CheckObsHtml_Click(object sender, RoutedEventArgs e)
    {
        new ObsMissingHtmlWindow(_obsMissingFiles) { Owner = this }.ShowDialog();
        await UpdateObsHtmlWarningAsync();
    }

    private async Task UpdateObsHtmlWarningAsync()
    {
        if (_checkingObsHtml || _checkMode || _closing) return;
        _checkingObsHtml = true;
        try
        {
            var result = await _obsMissingFiles.ScanAsync([]);
            SetObsHtmlWarning(result.Connected ? result.Issues.Count : 0);
        }
        finally { _checkingObsHtml = false; }
    }

    private async Task RunMissingHtmlChecks()
    {
        var root = Path.Combine(Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_DATA")!, "html-search");
        Directory.CreateDirectory(root);
        var foundHtml = Path.Combine(root, "overlay.html");
        File.WriteAllText(foundHtml, "<!doctype html><title>Recovered</title>");
        var missingHtml = Path.Combine(root, "old", "overlay.html");
        var settings = JsonSerializer.Serialize(new { is_local_file = true, local_file = missingHtml, url = "" });
        var issues = ObsMissingFileService.InspectForCheck("Потерянный HTML", settings, [root]);
        if (issues.Count != 1 || issues[0].FoundPath != foundHtml || !issues[0].MissingPath.EndsWith("overlay.html", StringComparison.OrdinalIgnoreCase))
            throw new Exception("Поиск перемещённого HTML не сработал.");
        var replaced = ObsMissingFileService.ReplaceForCheck(settings, issues[0]);
        if (!replaced.Contains(foundHtml.Replace("\\", "\\\\"), StringComparison.Ordinal)) throw new Exception("Новый путь HTML не записан в настройки источника.");

        SetObsHtmlWarning(issues.Count);
        if (ObsHtmlWarningButton.Visibility != Visibility.Visible) throw new Exception("Предупреждение о потерянном HTML не показано.");

        var window = new ObsMissingHtmlWindow(_obsMissingFiles, false) { Owner = this };
        window.LoadPreviewForCheck(issues);
        window.Show();
        await window.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        await Task.Delay(200);
        var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(window);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(CheckDirectory());
        using (var stream = File.Create(Path.Combine(CheckDirectory(), "missing-html-window.png"))) encoder.Save(stream);
        window.Close();
        File.WriteAllText(Path.Combine(CheckDirectory(), "missing-html-check.json"), JsonSerializer.Serialize(new { detected = true, candidateFound = true, pathReplaced = true, warningVisible = true, missingHtml, foundHtml }, new JsonSerializerOptions { WriteIndented = true }));
    }

    private void SetObsHtmlWarning(int count)
    {
        ObsHtmlWarningButton.Content = count == 1 ? "⚠  OBS потерял HTML" : $"⚠  OBS потерял HTML: {count}";
        ObsHtmlWarningButton.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
