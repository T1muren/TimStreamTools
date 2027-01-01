using System.IO;
using System.Net.Http;
using System.Text.Json;
using TimStreamTools.Services;

namespace TimStreamTools;

public partial class MainWindow
{
    private async Task RunAllObsRefreshCheck()
    {
        if (!_server.IsRunning) throw new Exception("Локальный сервер не запущен.");
        var rows = new List<object>();
        var linked = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var widget in _store.All)
        {
            var result = await _obsRefresh.RefreshWidgetAsync(
                _server.BaseUrl,
                widget.Id,
                RouletteKinds.IsGroupedRoulette(widget.Kind),
                widget.Width,
                widget.Height,
                widget.Name,
                widget.Kind);
            if (!result.Connected)
                throw new Exception($"OBS не подключён при проверке «{widget.Name}»: {result.Error}");
            rows.Add(new { widget.Id, widget.Name, widget.Kind, result.Refreshed, result.Error });
            linked[widget.Id] = result.Refreshed;
        }

        var rouletteRefreshed = _store.All
            .Where(w => RouletteKinds.IsGroupedRoulette(w.Kind))
            .Any(w => linked.TryGetValue(w.Id, out var count) && count > 0);
        linked.TryGetValue("gamepad", out var gamepadRefreshed);
        linked.TryGetValue("yandex-music", out var musicRefreshed);
        if (gamepadRefreshed < 1 || musicRefreshed < 1 || !rouletteRefreshed)
            throw new Exception($"Связанные источники обновились не все: gamepad={gamepadRefreshed}, music={musicRefreshed}, roulette={rouletteRefreshed}");

        Directory.CreateDirectory(CheckDirectory());
        File.WriteAllText(Path.Combine(CheckDirectory(), "all-obs-refresh.json"), JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true }));
    }

    private async Task RunMusicObsRefreshCheck()
    {
        if (!_server.IsRunning) throw new Exception("Локальный сервер не запущен.");
        var widget = _store.All.First(w => w.Id == "yandex-music");
        var result = await _obsRefresh.RefreshWidgetAsync(_server.BaseUrl, widget.Id, false, widget.Width, widget.Height, widget.Name, widget.Kind);
        if (!result.Connected || result.Refreshed < 1)
            throw new Exception($"Музыкальный источник в OBS не обновлён: connected={result.Connected}, refreshed={result.Refreshed}, error={result.Error}");
        Directory.CreateDirectory(CheckDirectory());
        File.WriteAllText(Path.Combine(CheckDirectory(), "music-obs-refresh.json"), JsonSerializer.Serialize(new
        {
            connected = result.Connected,
            refreshed = result.Refreshed,
            url = $"{_server.BaseUrl}/widget/{widget.Id}",
            widget.Width,
            widget.Height
        }, new JsonSerializerOptions { WriteIndented = true }));
    }

    private async Task RunObsCommandChecks()
    {
        if (!_server.IsRunning) throw new Exception("Локальный сервер не запущен.");
        const string widgetId = "gamepad";
        using var http = new HttpClient();
        var html = await http.GetStringAsync($"{_server.BaseUrl}/widget/{widgetId}");
        if (html.Contains("data-tst-live-reload") || html.Contains("/version?t="))
            throw new Exception("Скрипт обновления всё ещё встроен в HTML-виджет.");
        var gamepad = WidgetList.Items.Cast<TimStreamTools.Models.WidgetDefinition>().First(w => w.Id == widgetId);
        WidgetList.SelectedItem = gamepad;
        await Task.Delay(350);
        var before = _store.Find(widgetId)!.GamepadDeadzone;
        _deadzoneSlider.Value = before == 40 ? 39 : before + 1;
        var expected = (int)_deadzoneSlider.Value;
        var data = Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_DATA")!;
        var log = Path.Combine(data, "obs-refresh.log");
        var autoSaved = false;
        var sourceRefreshed = false;
        for (var attempt = 0; attempt < 60; attempt++)
        {
            await Task.Delay(150);
            autoSaved = _store.Find(widgetId)?.GamepadDeadzone == expected;
            sourceRefreshed = File.Exists(log) && (await File.ReadAllTextAsync(log)).Contains($"widget={widgetId}\tconnected=True\trefreshed=1");
            if (autoSaved && sourceRefreshed) break;
        }
        if (!autoSaved || !sourceRefreshed) throw new Exception($"Автосохранение/обновление не прошло: saved={autoSaved}, refreshed={sourceRefreshed}");
        Directory.CreateDirectory(CheckDirectory());
        File.WriteAllText(Path.Combine(CheckDirectory(), "obs-command-check.json"), JsonSerializer.Serialize(new { htmlIsClean = true, autoSaved, sourceRefreshed, deadzoneBefore = before, deadzoneAfter = expected }, new JsonSerializerOptions { WriteIndented = true }));
    }
}
