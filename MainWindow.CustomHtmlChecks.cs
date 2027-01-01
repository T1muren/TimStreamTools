using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Threading;

namespace TimStreamTools;

public partial class MainWindow
{
    private async Task RunCreditsLinkChecks()
    {
        if (!_server.IsRunning) throw new Exception("Локальный сервер не запущен.");
        var credits = _store.Find("thanks-for-stream");
        if (credits is null)
        {
            Directory.CreateDirectory(CheckDirectory());
            File.WriteAllText(Path.Combine(CheckDirectory(), "credits-link-check.json"), JsonSerializer.Serialize(new
            {
                linked = false, cleanInstall = true, externalFileRequired = true
            }, new JsonSerializerOptions { WriteIndented = true }));
            return;
        }
        if (credits.Width != 2560 || credits.Height != 1440) throw new Exception("Размер сцены не совпадает с OBS.");
        if (!File.Exists(credits.CustomHtmlSourcePath)) throw new Exception("Исходный HTML титров не найден.");
        using var http = new HttpClient();
        var html = await http.GetStringAsync($"{_server.BaseUrl}/widget/{credits.Id}");
        var css = await http.GetStringAsync($"{_server.BaseUrl}/custom/{credits.Id}/style.css");
        if (!html.Contains("СПАСИБО ЗА СТРИМ", StringComparison.OrdinalIgnoreCase) || !css.Contains("body", StringComparison.OrdinalIgnoreCase))
            throw new Exception("HTML титров или его ресурсы не открылись через программу.");
        Directory.CreateDirectory(CheckDirectory());
        File.WriteAllText(Path.Combine(CheckDirectory(), "credits-link-check.json"), JsonSerializer.Serialize(new
        {
            linked = true, liveOriginal = true, relativeAssets = true,
            credits.Name, credits.Width, credits.Height, credits.CustomHtmlSourcePath,
            url = $"{_server.BaseUrl}/widget/{credits.Id}"
        }, new JsonSerializerOptions { WriteIndented = true }));
    }

    private async Task RunCustomHtmlChecks()
    {
        if (!_server.IsRunning || !_webReady) throw new Exception("Студия не готова.");
        var checkDir = CheckDirectory();
        var source = Path.Combine(checkDir, "custom-source");
        Directory.CreateDirectory(Path.Combine(source, "assets"));
        File.WriteAllText(Path.Combine(source, "index.html"), """
<!doctype html><html><head><meta charset="utf-8"><link rel="stylesheet" href="assets/style.css"></head>
<body><div class="widget"><b>СВОЙ HTML</b><span>Импорт работает</span></div></body></html>
""");
        File.WriteAllText(Path.Combine(source, "assets", "style.css"), "body{margin:0;background:transparent;color:white}.widget{width:100vw;height:100vh;display:grid;place-content:center;text-align:center;background:linear-gradient(135deg,#23150f,#51230e);font:64px Segoe UI;border:8px solid #ff7417;box-sizing:border-box}.widget span{font-size:28px;color:#ffbb55}");

        var widget = _store.ImportCustomHtml(Path.Combine(source, "index.html"));
        _current = widget;
        ReloadList(widget.Id);
        LoadEditor(widget);
        ShowEditor();
        await RefreshPreview(false);
        await WaitPreview();
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        using var http = new HttpClient();
        var html = await http.GetStringAsync($"{_server.BaseUrl}/widget/{widget.Id}");
        var css = await http.GetStringAsync($"{_server.BaseUrl}/custom/{widget.Id}/assets/style.css");
        if (!html.Contains("Импорт работает") || !css.Contains("#ff7417")) throw new Exception("HTML или соседние ресурсы не открылись через локальный сервер.");
        var renderedText = JsonSerializer.Deserialize<string>(await PreviewBrowser.ExecuteScriptAsync("document.querySelector('.widget span').textContent"));
        if (renderedText != "Импорт работает") throw new Exception("HTML-виджет не отрисовался в предпросмотре.");
        await Capture("custom-html");
        File.WriteAllText(Path.Combine(checkDir, "custom-html-check.json"), JsonSerializer.Serialize(new { import = true, relativeAssets = true, preview = true, cleanInstall = true, obsUrl = $"{_server.BaseUrl}/widget/{widget.Id}" }, new JsonSerializerOptions { WriteIndented = true }));
    }
}
