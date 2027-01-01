using System.IO;
using System.Windows;
using System.Windows.Controls;
using TimStreamTools.Models;
using TimStreamTools.Services;

namespace TimStreamTools;

public partial class MainWindow
{
    private TabItem _clockTab = null!;
    private readonly CheckBox _clockSeconds = new() { Content = "Показывать секунды", Margin = new Thickness(0, 0, 0, 14) };
    private readonly CheckBox _clockDate = new() { Content = "Показывать дату", Margin = new Thickness(0, 0, 0, 14) };
    private readonly CheckBox _clock24 = new() { Content = "24-часовой формат", Margin = new Thickness(0, 0, 0, 14) };
    private readonly Dictionary<string, Button> _clockModeButtons = new(StringComparer.Ordinal);
    private string _clockModeValue = "Часы";
    private readonly TextBox _clockMinutes = new() { Text = "5", Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBox _clockTimerSeconds = new() { Text = "0" };
    private readonly Slider _clockBackgroundTransparency = new() { Minimum = 0, Maximum = 100, TickFrequency = 1, IsSnapToTickEnabled = true, Value = 100 };
    private readonly TextBlock _clockTransparencyValue = new() { Text = "100% · без фона", Foreground = System.Windows.Media.Brushes.Gray, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 3, 0, 14) };
    private readonly StackPanel _clockFormatPanel = new();
    private readonly StackPanel _clockDurationPanel = new();
    private readonly StackPanel _clockStopwatchPanel = new();
    private readonly StackPanel _clockControlPanel = new();
    private readonly TextBlock _clockStatus = new() { Text = "Готово", Margin = new Thickness(0, 12, 0, 0) };

    private void InitializeClockEditor()
    {
        var stack = new StackPanel { Margin = new Thickness(0, 6, 5, 12) };
        foreach (var mode in new[] { "Часы", "Таймер", "Секундомер" })
        {
            var button = new Button { Content = mode, Tag = mode, Padding = new Thickness(15, 9, 15, 9), Margin = new Thickness(0, 0, 9, 0), MinWidth = 118, Style = (Style)FindResource("Quiet") };
            button.Click += (_, _) => SelectClockMode(mode, true);
            _clockModeButtons[mode] = button;
            ClockModeTabsHost.Children.Add(button);
        }
        stack.Children.Add(new TextBlock { Text = "Оформление", FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 10) });
        stack.Children.Add(new Label { Content = "Прозрачность фона" });
        stack.Children.Add(_clockBackgroundTransparency);
        stack.Children.Add(_clockTransparencyValue);
        _clockFormatPanel.Children.Add(new TextBlock { Text = "Формат часов", FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 14) });
        _clockFormatPanel.Children.Add(_clockSeconds);
        _clockFormatPanel.Children.Add(_clockDate);
        _clockFormatPanel.Children.Add(_clock24);

        _clockDurationPanel.Children.Add(new TextBlock { Text = "Время таймера", FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 10) });
        var duration = new Grid(); duration.ColumnDefinitions.Add(new ColumnDefinition()); duration.ColumnDefinitions.Add(new ColumnDefinition());
        var minutes = new StackPanel(); minutes.Children.Add(new Label { Content = "Минуты" }); minutes.Children.Add(_clockMinutes);
        var seconds = new StackPanel(); seconds.Children.Add(new Label { Content = "Секунды" }); seconds.Children.Add(_clockTimerSeconds); Grid.SetColumn(seconds, 1);
        duration.Children.Add(minutes); duration.Children.Add(seconds); _clockDurationPanel.Children.Add(duration); _clockDurationPanel.Margin = new Thickness(0, 0, 0, 14);
        _clockStopwatchPanel.Children.Add(new TextBlock { Text = "Секундомер считает вверх с точностью до десятых долей секунды.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 14) });
        stack.Children.Add(_clockFormatPanel);
        stack.Children.Add(_clockDurationPanel);
        stack.Children.Add(_clockStopwatchPanel);

        var controls = new Grid(); controls.ColumnDefinitions.Add(new ColumnDefinition()); controls.ColumnDefinitions.Add(new ColumnDefinition()); controls.ColumnDefinitions.Add(new ColumnDefinition());
        var start = new Button { Content = "▶ Старт", Style = (Style)FindResource("Primary"), Margin = new Thickness(0, 0, 4, 0) };
        var pause = new Button { Content = "Ⅱ Пауза", Margin = new Thickness(4, 0, 4, 0) }; Grid.SetColumn(pause, 1);
        var reset = new Button { Content = "↺ Сброс", Margin = new Thickness(4, 0, 0, 0) }; Grid.SetColumn(reset, 2);
        start.Click += async (_, _) => await ClockCommand("start"); pause.Click += async (_, _) => await ClockCommand("pause"); reset.Click += async (_, _) => await ClockCommand("reset");
        controls.Children.Add(start); controls.Children.Add(pause); controls.Children.Add(reset); _clockControlPanel.Children.Add(controls); _clockControlPanel.Children.Add(_clockStatus);
        stack.Children.Add(_clockControlPanel);
        stack.Children.Add(new TextBlock { Text = "Часы берут время с этого компьютера. Таймер и секундомер управляются здесь и сразу меняются в OBS. Интернет не нужен.", Style = (Style)FindResource("Hint"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 0) });
        foreach (var box in new[] { _clockSeconds, _clockDate, _clock24 }) box.Checked += (_, _) => Changed();
        foreach (var box in new[] { _clockSeconds, _clockDate, _clock24 }) box.Unchecked += (_, _) => Changed();
        _clockBackgroundTransparency.ValueChanged += (_, _) => { _clockTransparencyValue.Text = _clockBackgroundTransparency.Value >= 99.5 ? "100% · без фона" : $"{_clockBackgroundTransparency.Value:0}%"; Changed(); };
        _clockMinutes.TextChanged += (_, _) => Changed(); _clockTimerSeconds.TextChanged += (_, _) => Changed();
        _clockTab = new TabItem { Header = "Управление", Visibility = Visibility.Collapsed, Content = stack };
        SettingsTabs.Items.Add(_clockTab);
    }

    private void LoadClockEditor(WidgetDefinition widget)
    {
        _clockSeconds.IsChecked = widget.ClockShowSeconds;
        _clockDate.IsChecked = widget.ClockShowDate;
        _clock24.IsChecked = widget.Clock24Hour;
        _clockBackgroundTransparency.Value = Math.Clamp(widget.ClockBackgroundTransparency, 0, 100);
        SelectClockMode(_widgetControls.Snapshot(widget).Mode, false);
        _clockMinutes.Text = (widget.ClockTimerSeconds / 60).ToString();
        _clockTimerSeconds.Text = (widget.ClockTimerSeconds % 60).ToString();
        UpdateClockPanels();
    }

    private void ReadClockEditor(WidgetDefinition widget)
    {
        if (widget.Kind != ClockRenderer.Kind) return;
        widget.ClockShowSeconds = _clockSeconds.IsChecked == true;
        widget.ClockShowDate = _clockDate.IsChecked == true;
        widget.Clock24Hour = _clock24.IsChecked == true;
        widget.ClockMode = _clockModeValue;
        widget.ClockBackgroundTransparency = (int)Math.Round(_clockBackgroundTransparency.Value);
        if (!int.TryParse(_clockMinutes.Text, out var minutes) || minutes is < 0 or > 999) throw new InvalidOperationException("Минуты таймера: от 0 до 999.");
        if (!int.TryParse(_clockTimerSeconds.Text, out var seconds) || seconds is < 0 or > 59) throw new InvalidOperationException("Секунды таймера: от 0 до 59.");
        widget.ClockTimerSeconds = Math.Max(1, minutes * 60 + seconds);
    }

    private void ConfigureClockEditor(string? kind)
    {
        var clock = kind == ClockRenderer.Kind;
        _clockTab.Visibility = clock ? Visibility.Visible : Visibility.Collapsed;
        ClockModeTabsHost.Visibility = clock ? Visibility.Visible : Visibility.Collapsed;
        if (!clock)
        {
            PreviewTestButton.Visibility = Visibility.Visible;
            HeaderTextLabel.Content = "Верхняя надпись";
            if (SettingsTabs.SelectedItem == _clockTab) SettingsTabs.SelectedIndex = 0;
            return;
        }
        foreach (var element in new FrameworkElement[] { MainBox, SubBox, MainTextLabel, SubTextLabel }) element.Visibility = Visibility.Collapsed;
        HeaderTextLabel.Content = "Надпись над временем";
        TextHelp.Text = "Например: местное время, Москва или время стрима.";
        PreviewHint.Text = "Живой источник OBS · часы, таймер и секундомер показаны как на стриме";
        PreviewTestButton.Visibility = Visibility.Collapsed;
    }

    private void UpdateClockPanels()
    {
        _clockFormatPanel.Visibility = _clockModeValue == "Часы" ? Visibility.Visible : Visibility.Collapsed;
        _clockDurationPanel.Visibility = _clockModeValue == "Таймер" ? Visibility.Visible : Visibility.Collapsed;
        _clockStopwatchPanel.Visibility = _clockModeValue == "Секундомер" ? Visibility.Visible : Visibility.Collapsed;
        _clockControlPanel.Visibility = _clockModeValue == "Часы" ? Visibility.Collapsed : Visibility.Visible;
    }

    private void SelectClockMode(string? mode, bool changed)
    {
        _clockModeValue = mode is "Таймер" or "Секундомер" ? mode : "Часы";
        foreach (var item in _clockModeButtons)
            item.Value.Style = (Style)FindResource(item.Key == _clockModeValue ? "Primary" : "Quiet");
        UpdateClockPanels();
        if (changed)
        {
            if (_current?.Kind == ClockRenderer.Kind) _widgetControls.SetClockMode(_current.Id, _clockModeValue);
            Changed();
        }
    }

    private async Task ClockCommand(string command)
    {
        if (_current?.Kind != ClockRenderer.Kind) return;
        _debounce.Stop();
        if (_dirty && !SaveCurrent()) return;
        try
        {
            using var http = new System.Net.Http.HttpClient();
            var response = await http.PostAsync($"{_server.BaseUrl}/time/command/{Uri.EscapeDataString(_current.Id)}/{command}?mode={Uri.EscapeDataString(_clockModeValue)}", null);
            response.EnsureSuccessStatusCode();
            _clockStatus.Text = command == "start" ? "● Запущено — OBS обновляется" : command == "pause" ? "Ⅱ Пауза" : "↺ Сброшено";
        }
        catch (Exception ex) { _clockStatus.Text = "Ошибка: " + ex.GetBaseException().Message; }
    }

    private async Task RunClockChecks()
    {
        Directory.CreateDirectory(CheckDirectory());
        var widget = _store.All.FirstOrDefault(x => x.Kind == ClockRenderer.Kind) ?? throw new Exception("Виджет времени не создан.");
        await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        _loading = true;
        WidgetList.SelectedItem = WidgetList.Items.Cast<WidgetDefinition>().FirstOrDefault(x => x.Id == widget.Id);
        _loading = false;
        _current = widget; LoadEditor(widget); ShowEditor();
        await RefreshPreview(false);
        await WaitPreview();
        if (await PreviewBrowser.ExecuteScriptAsync("document.documentElement.style.visibility==='visible'") != "true")
            throw new Exception("Виджет времени не появился при работающей программе.");
        if (_clockModeButtons.Count != 3) throw new Exception("Вкладки часов, таймера и секундомера не созданы.");
        SelectClockMode("Секундомер", true);
        if (_clockModeValue != "Секундомер" || _clockControlPanel.Visibility != Visibility.Visible || ClockModeTabsHost.Visibility != Visibility.Visible)
            throw new Exception("Вкладка секундомера не открывает управление.");
        var screenshot = new System.Windows.Media.Imaging.RenderTargetBitmap((int)ActualWidth, (int)ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        screenshot.Render(this);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder(); encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(screenshot));
        using (var target = File.Create(Path.Combine(CheckDirectory(), "clock-tabs.png"))) encoder.Save(target);
        _debounce.Stop(); _dirty = false;
        var html = ClockRenderer.Render(widget);
        if (!html.Contains("Intl.DateTimeFormat") || !html.Contains("setInterval(update,100)") || !html.Contains("background:transparent") || !html.Contains("/time/state") || !html.Contains("/control/state/"))
            throw new Exception("Живые часы сформированы неверно.");
        if (!html.Contains("data-background-transparency=\"100\"") || !html.Contains("inset 0 0 36px rgba(0,0,0,0)") ||
            !html.Contains(".clock[data-background-transparency=\"100\"]{border-color:transparent;box-shadow:none}") ||
            !html.Contains(".clock[data-background-transparency=\"100\"]:before,.clock[data-background-transparency=\"100\"]:after{opacity:0}"))
            throw new Exception("Фон времени не стал полностью прозрачным по умолчанию.");
        widget.ClockBackgroundTransparency = 63;
        html = ClockRenderer.Render(widget);
        if (!html.Contains("data-background-transparency=\"63\"") || !html.Contains("rgba(28,24,23,0.355)"))
            throw new Exception("Прозрачность фона времени не попала в HTML.");
        widget.ClockShowSeconds = false; widget.ClockShowDate = false; widget.Clock24Hour = false; _store.Save(widget);
        using var http = new System.Net.Http.HttpClient();
        var live = await http.GetStringAsync($"{_server.BaseUrl}/widget/{widget.Id}");
        if (!live.Contains("\"seconds\":false") || !live.Contains("\"date\":false") || !live.Contains("\"hour12\":true"))
            throw new Exception("Настройки часов не попали в источник OBS.");
        widget.ClockMode = "Таймер"; widget.ClockTimerSeconds = 3; _store.Save(widget);
        await http.PostAsync($"{_server.BaseUrl}/time/command/{widget.Id}/start", null);
        await Task.Delay(250);
        var timer = await http.GetStringAsync($"{_server.BaseUrl}/time/state?id={widget.Id}&mode={Uri.EscapeDataString("Таймер")}");
        if (!timer.Contains("\"running\":true") || !timer.Contains("\"mode\":\"Таймер\"")) throw new Exception("Таймер не запускается.");
        await http.PostAsync($"{_server.BaseUrl}/time/command/{widget.Id}/pause", null);
        widget.ClockMode = "Секундомер"; _store.Save(widget);
        await http.PostAsync($"{_server.BaseUrl}/time/command/{widget.Id}/start", null);
        await Task.Delay(150);
        var stopwatch = await http.GetStringAsync($"{_server.BaseUrl}/time/state?id={widget.Id}&mode={Uri.EscapeDataString("Секундомер")}");
        if (!stopwatch.Contains("\"running\":true") || !stopwatch.Contains("\"mode\":\"Секундомер\"")) throw new Exception("Секундомер не запускается.");
        var timerAfterSwitch = await http.GetStringAsync($"{_server.BaseUrl}/time/state?id={widget.Id}&mode={Uri.EscapeDataString("Таймер")}");
        if (!timerAfterSwitch.Contains("\"mode\":\"Таймер\"")) throw new Exception("Состояние таймера потерялось после переключения вкладки.");
        await _server.DisposeAsync();
        var hiddenAfterClose = false;
        for (var i = 0; i < 25 && !hiddenAfterClose; i++)
        {
            await Task.Delay(200);
            hiddenAfterClose = await PreviewBrowser.ExecuteScriptAsync("document.documentElement.style.visibility==='hidden'") == "true";
        }
        if (!hiddenAfterClose)
            throw new Exception("Виджет времени остался видимым после закрытия программы.");
        File.WriteAllText(Path.Combine(CheckDirectory(), "clock-check.json"), System.Text.Json.JsonSerializer.Serialize(new { live = true, transparent = true, frameHiddenAtFullTransparency = true, backgroundTransparency = 63, clock = true, timer = true, stopwatch = true, controls = true, hidesAfterAppClose = true }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }
}
