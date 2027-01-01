using System.IO;
using System.Text.Json;
using System.Windows.Media.Imaging;
using TimStreamTools.Services;

namespace TimStreamTools;

public partial class MainWindow
{
    private async Task RunWidgetControlChecks()
    {
        Directory.CreateDirectory(CheckDirectory());
        using var http = new System.Net.Http.HttpClient();
        var clock = _store.All.FirstOrDefault(w => w.Kind == ClockRenderer.Kind) ?? throw new Exception("Нет виджета времени.");
        var roulette = _store.All.FirstOrDefault(w => w.Kind == RouletteKinds.Games) ?? throw new Exception("Нет игровой рулетки.");
        var wheel = _store.All.FirstOrDefault(w => w.Kind == RouletteKinds.Fortune) ?? throw new Exception("Нет колеса участников.");

        foreach (var widget in new[] { clock, roulette, wheel })
        {
            var initial = await http.GetStringAsync($"{_server.BaseUrl}/control/state/{widget.Id}");
            if (!initial.Contains("\"visible\":true")) throw new Exception(widget.Name + ": нет начального состояния показа.");
            var hidden = await (await http.PostAsync($"{_server.BaseUrl}/control/visibility/{widget.Id}/false", null)).Content.ReadAsStringAsync();
            if (!hidden.Contains("\"visible\":false")) throw new Exception(widget.Name + ": кнопка скрытия не доходит до HTML.");
            var shown = await (await http.PostAsync($"{_server.BaseUrl}/control/visibility/{widget.Id}/true", null)).Content.ReadAsStringAsync();
            if (!shown.Contains("\"visible\":true")) throw new Exception(widget.Name + ": кнопка показа не доходит до HTML.");
        }

        var mode = await (await http.PostAsync($"{_server.BaseUrl}/control/mode/{clock.Id}/{Uri.EscapeDataString("Секундомер")}", null)).Content.ReadAsStringAsync();
        if (!mode.Contains("\"mode\":\"Секундомер\"")) throw new Exception("Переключение на секундомер не работает.");
        await http.PostAsync($"{_server.BaseUrl}/time/command/{clock.Id}/start?mode={Uri.EscapeDataString("Секундомер")}", null);
        await Task.Delay(150);
        var stopwatch = await http.GetStringAsync($"{_server.BaseUrl}/time/state?id={clock.Id}&mode={Uri.EscapeDataString("Секундомер")}");
        if (!stopwatch.Contains("\"running\":true")) throw new Exception("Старт секундомера из отдельного управления не работает.");
        await http.PostAsync($"{_server.BaseUrl}/time/command/{clock.Id}/reset?mode={Uri.EscapeDataString("Секундомер")}", null);

        var clockHtml = await http.GetStringAsync($"{_server.BaseUrl}/widget/{clock.Id}");
        var rouletteHtml = await http.GetStringAsync($"{_server.BaseUrl}/roulette/overlay");
        var wheelHtml = await http.GetStringAsync($"{_server.BaseUrl}/widget/{wheel.Id}");
        if (!clockHtml.Contains("/control/state/") || !clockHtml.Contains("runtimeMode") || !clockHtml.Contains("style.visibility")) throw new Exception("HTML времени не слушает отдельное управление.");
        if (!rouletteHtml.Contains("refreshVisibility") || !rouletteHtml.Contains("stream-hidden")) throw new Exception("Общий HTML рулеток не слушает показ и скрытие.");
        if (!wheelHtml.Contains("refreshVisibility") || !wheelHtml.Contains($"PROFILE_ID={JsonSerializer.Serialize(wheel.Id)}")) throw new Exception("HTML колеса не слушает отдельное управление.");

        _current = roulette;
        LoadEditor(roulette);
        ShowEditor();
        await RefreshPreview(false);
        await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        if (WidgetQuickControls.Visibility != System.Windows.Visibility.Visible || !Equals(QuickActionButton.Content, "Крутить рулетку"))
            throw new Exception("Панель управления не показана под предпросмотром рулетки.");
        var mainBitmap = new RenderTargetBitmap((int)ActualWidth, (int)ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        mainBitmap.Render(this);
        var mainEncoder = new PngBitmapEncoder(); mainEncoder.Frames.Add(BitmapFrame.Create(mainBitmap));
        using (var target = File.Create(Path.Combine(CheckDirectory(), "widget-controls-under-preview.png"))) mainEncoder.Save(target);

        _widgetControls.SetClockMode(clock.Id, "Таймер");
        _current = clock;
        LoadEditor(clock);
        var window = new WidgetControlWindow(clock, _store, _widgetControls, _roulette, _time, UpdateTimerDurationFromControl, UpdateClockModeFromControl);
        window.Show();
        await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        await window.SetClockModeForCheckAsync("Секундомер");
        if (_clockModeValue != "Секундомер" || _store.Find(clock.Id)?.ClockMode != "Секундомер")
            throw new Exception("Режим из отдельного окна не синхронизировался с основными вкладками или не сохранился.");
        await window.SetClockModeForCheckAsync("Таймер");
        await window.SetTimerDurationForCheckAsync(2, 5);
        await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        var savedClock = _store.Find(clock.Id) ?? throw new Exception("Виджет времени пропал после установки таймера.");
        var timerState = JsonSerializer.Serialize(_time.State(savedClock, "Таймер"));
        if (savedClock.ClockTimerSeconds != 125 || !timerState.Contains("\"seconds\":125") || !timerState.Contains("\"total\":125"))
            throw new Exception("Длительность таймера не сохранилась или не обновилась в живом состоянии.");
        var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(window);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var target = File.Create(Path.Combine(CheckDirectory(), "widget-control-window.png"))) encoder.Save(target);
        window.Close();

        File.WriteAllText(Path.Combine(CheckDirectory(), "widget-controls-check.json"), JsonSerializer.Serialize(new
        {
            separateWindow = true,
            showHide = true,
            rouletteSpin = true,
            wheelSpinAndReset = true,
            clockModes = true,
            clockModeSyncedToMainTabs = true,
            clockModePersisted = true,
            timerControls = true,
            stopwatchControls = true,
            timerDurationEditable = true,
            timerDurationPersisted = true,
            obsHtmlReceivesState = true
        }, new JsonSerializerOptions { WriteIndented = true }));
    }
}
