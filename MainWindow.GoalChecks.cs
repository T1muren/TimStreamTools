using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace TimStreamTools;

public partial class MainWindow
{
    private async Task RunGoalChecks()
    {
        var goal = _store.All.FirstOrDefault(x => x.Kind == "Полоса цели")
            ?? throw new Exception("В библиотеке нет полосы цели.");
        _current = goal;
        LoadEditor(goal);
        var (loadedCurrent, loadedTarget) = ResolveGoalValues(goal);
        if (GoalCurrentBox.Text != loadedCurrent.ToString() || GoalTargetBox.Text != loadedTarget.ToString())
            throw new Exception("Старые значения цели не загрузились в ручные поля.");

        GoalCurrentBox.Text = "50";
        GoalTargetBox.Text = "200";
        _debounce.Stop();
        var updated = ReadEditor();
        if (updated.GoalCurrent != 50 || updated.GoalTarget != 200 || updated.Progress != 25 || updated.SubText != "50 / 200")
            throw new Exception("Ручная цель рассчитана неверно.");
        _store.Save(updated);

        using var http = new HttpClient();
        var html = await http.GetStringAsync($"{_server.BaseUrl}/widget/{updated.Id}");
        var goalHtmlChecks = new
        {
            text = html.Contains("50 / 200", StringComparison.Ordinal),
            aria = html.Contains("aria-valuenow=\"25\"", StringComparison.Ordinal),
            width = html.Contains("width:25%", StringComparison.Ordinal),
            liveState = html.Contains("/goal/state/", StringComparison.Ordinal),
            liveness = html.Contains("tim-stream-tools-liveness-script", StringComparison.Ordinal)
        };
        if (!goalHtmlChecks.text || !goalHtmlChecks.aria || !goalHtmlChecks.width || !goalHtmlChecks.liveState || !goalHtmlChecks.liveness)
            throw new Exception("Локальный источник OBS не получил рассчитанную цель: " + JsonSerializer.Serialize(new { updated.Id, updated.Kind, goalHtmlChecks, sample = html[..Math.Min(html.Length, 500)] }));

        PreviewBrowser.Source = new Uri($"{_server.BaseUrl}/widget/{updated.Id}?liveness-check={DateTime.UtcNow.Ticks}");
        await WaitPreview();
        if (await PreviewBrowser.ExecuteScriptAsync("document.getElementById('tim-stream-tools-liveness').disabled===true") != "true")
            throw new Exception("Цель не появилась при работающей программе.");
        GoalCurrentBox.Text = "51";
        _debounce.Stop();
        var followed = ReadEditor();
        _store.Save(followed);
        var state = await http.GetStringAsync($"{_server.BaseUrl}/goal/state/{updated.Id}");
        if (!state.Contains("\"current\":51", StringComparison.Ordinal))
            throw new Exception("Живое состояние цели не обновилось после ручной правки.");
        var goalUpdatedInBrowser = false;
        for (var i = 0; i < 20 && !goalUpdatedInBrowser; i++)
        {
            await Task.Delay(150);
            goalUpdatedInBrowser = await PreviewBrowser.ExecuteScriptAsync("document.getElementById('goalText').textContent==='51 / 200' && document.getElementById('goalTrack').getAttribute('aria-valuenow')==='26'") == "true";
        }
        if (!goalUpdatedInBrowser) throw new Exception("Открытый источник OBS не показал новую цель без перезагрузки.");
        await _server.DisposeAsync();
        var hiddenAfterClose = false;
        for (var i = 0; i < 25 && !hiddenAfterClose; i++)
        {
            await Task.Delay(200);
            hiddenAfterClose = await PreviewBrowser.ExecuteScriptAsync("document.getElementById('tim-stream-tools-liveness').disabled===false") == "true";
        }
        if (!hiddenAfterClose) throw new Exception("Цель осталась видимой после закрытия программы.");

        Directory.CreateDirectory(CheckDirectory());
        File.WriteAllText(Path.Combine(CheckDirectory(), "goal-check.json"), JsonSerializer.Serialize(new
        {
            standalone = true,
            liveUpdateWithoutReload = true,
            current = followed.GoalCurrent,
            target = followed.GoalTarget,
            progress = followed.Progress,
            hidesAfterAppClose = true,
            obsSource = HttpStatusCode.OK.ToString()
        }, new JsonSerializerOptions { WriteIndented = true }));
        _dirty = false;
    }
}
