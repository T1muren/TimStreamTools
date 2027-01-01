using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using TimStreamTools.Models;
using TimStreamTools.Services;

namespace TimStreamTools;

public sealed class WidgetControlWindow : Window
{
    private readonly string _widgetId;
    private readonly WidgetStore _store;
    private readonly WidgetControlService _controls;
    private readonly RouletteService _roulette;
    private readonly TimeWidgetService _time;
    private readonly Action<int>? _timerDurationChanged;
    private readonly Action<string>? _clockModeChanged;
    private readonly TextBlock _state = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBox _viewer = new() { Text = "Тестовый зритель" };
    private readonly StackPanel _clockCommands = new();
    private readonly StackPanel _timerDurationPanel = new();
    private readonly TextBox _timerMinutes = new();
    private readonly TextBox _timerSeconds = new();
    private readonly TextBlock _counterScore = new() { TextAlignment = TextAlignment.Center, FontSize = 46, FontWeight = FontWeights.Bold };
    private readonly Dictionary<string, Button> _clockModeButtons = new(StringComparer.Ordinal);
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private string _clockMode = "Часы";
    private bool _working;
    private Button? _showButton;
    private Button? _hideButton;

    public WidgetControlWindow(WidgetDefinition widget, WidgetStore store, WidgetControlService controls, RouletteService roulette, TimeWidgetService time, Action<int>? timerDurationChanged = null, Action<string>? clockModeChanged = null)
    {
        _widgetId = widget.Id;
        _store = store;
        _controls = controls;
        _roulette = roulette;
        _time = time;
        _timerDurationChanged = timerDurationChanged;
        _clockModeChanged = clockModeChanged;
        Title = $"Управление — {widget.Name}";
        Width = 520;
        Height = widget.Kind == ClockRenderer.Kind ? 620 : widget.Kind == MatchCounterRenderer.Kind ? 590 : 465;
        MinWidth = 470;
        MinHeight = 390;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = (Brush)Application.Current.Resources["Bg"];
        Foreground = (Brush)Application.Current.Resources["Ink"];
        Content = Build(widget);
        _timer.Tick += (_, _) => UpdateStatus();
        Loaded += (_, _) => { _timer.Start(); UpdateStatus(); };
        Closed += (_, _) => _timer.Stop();
    }

    private UIElement Build(WidgetDefinition widget)
    {
        var root = new Grid { Margin = new Thickness(24) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var heading = new StackPanel();
        heading.Children.Add(new TextBlock { Text = "ОТДЕЛЬНОЕ УПРАВЛЕНИЕ", Foreground = (Brush)Application.Current.Resources["Fire"], FontSize = 11, FontWeight = FontWeights.Bold });
        heading.Children.Add(new TextBlock { Text = widget.Name, FontSize = 26, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 7, 0, 4), TextTrimming = TextTrimming.CharacterEllipsis });
        heading.Children.Add(new TextBlock { Text = "Изменения сразу видны в OBS", Style = (Style)Application.Current.Resources["Hint"] });
        root.Children.Add(heading);

        var visibility = new Grid { Margin = new Thickness(0, 22, 0, 16) };
        visibility.ColumnDefinitions.Add(new ColumnDefinition());
        visibility.ColumnDefinitions.Add(new ColumnDefinition());
        var show = Button("Показать на стриме", true, async () => { _controls.SetVisible(_widgetId, true); await Task.CompletedTask; });
        _showButton = show;
        show.Margin = new Thickness(0, 0, 6, 0);
        var hide = Button("Скрыть со стрима", false, async () => { _controls.SetVisible(_widgetId, false); await Task.CompletedTask; });
        _hideButton = hide;
        hide.Margin = new Thickness(6, 0, 0, 0); Grid.SetColumn(hide, 1);
        visibility.Children.Add(show); visibility.Children.Add(hide); Grid.SetRow(visibility, 1); root.Children.Add(visibility);

        var body = new Border { Background = new SolidColorBrush(Color.FromRgb(25, 28, 34)), BorderBrush = new SolidColorBrush(Color.FromRgb(48, 52, 62)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(18) };
        body.Child = widget.Kind == ClockRenderer.Kind ? BuildClock(widget) : widget.Kind == MatchCounterRenderer.Kind ? BuildCounter(widget) : BuildRoulette(widget);
        Grid.SetRow(body, 2); root.Children.Add(body);

        _state.Margin = new Thickness(0, 16, 0, 0);
        _state.Foreground = (Brush)Application.Current.Resources["Muted"];
        Grid.SetRow(_state, 3); root.Children.Add(_state);
        return root;
    }

    private UIElement BuildRoulette(WidgetDefinition widget)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = widget.Kind == RouletteKinds.Fortune ? "Колесо участников" : "Рулетка", FontSize = 18, FontWeight = FontWeights.SemiBold });
        stack.Children.Add(new Label { Content = "Имя зрителя", Margin = new Thickness(0, 16, 0, 0) });
        stack.Children.Add(_viewer);
        var spin = Button(widget.Kind == RouletteKinds.Fortune ? "Крутить колесо" : "Крутить рулетку", true, SpinAsync);
        spin.Margin = new Thickness(0, 16, 0, 0);
        stack.Children.Add(spin);
        if (widget.Kind == RouletteKinds.Fortune)
        {
            var reset = Button("Сбросить выбывание", false, async () => { _roulette.ResetFortune(_widgetId); await Task.CompletedTask; });
            reset.Margin = new Thickness(0, 10, 0, 0);
            stack.Children.Add(reset);
        }
        return stack;
    }

    private UIElement BuildCounter(WidgetDefinition widget)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = "Счёт текущей сессии", FontSize = 18, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center });
        _counterScore.Text = $"{Math.Max(0, widget.CounterWins)}  :  {Math.Max(0, widget.CounterLosses)}";
        _counterScore.Margin = new Thickness(0, 18, 0, 18);
        stack.Children.Add(_counterScore);

        var add = new Grid();
        add.ColumnDefinitions.Add(new ColumnDefinition());
        add.ColumnDefinitions.Add(new ColumnDefinition());
        var win = Button("＋ Победа", true, () => ChangeCounterAsync('W'));
        win.Margin = new Thickness(0, 0, 6, 0);
        var loss = Button("＋ Поражение", false, () => ChangeCounterAsync('L'));
        loss.Margin = new Thickness(6, 0, 0, 0);
        Grid.SetColumn(loss, 1);
        add.Children.Add(win);
        add.Children.Add(loss);
        stack.Children.Add(add);

        var tools = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        tools.ColumnDefinitions.Add(new ColumnDefinition());
        tools.ColumnDefinitions.Add(new ColumnDefinition());
        var undo = Button("↶ Отменить последнее", false, UndoCounterAsync);
        undo.Margin = new Thickness(0, 0, 6, 0);
        var reset = Button("↺ Сбросить счёт", false, ResetCounterAsync);
        reset.Margin = new Thickness(6, 0, 0, 0);
        Grid.SetColumn(reset, 1);
        tools.Children.Add(undo);
        tools.Children.Add(reset);
        stack.Children.Add(tools);
        stack.Children.Add(new TextBlock { Text = "Кнопки сразу обновляют виджет в OBS. Счёт сохраняется после закрытия программы.", Style = (Style)Application.Current.Resources["Hint"], TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 16, 0, 0) });
        return stack;
    }

    private Task ChangeCounterAsync(char result)
    {
        var widget = CounterWidget();
        if (result == 'W') widget.CounterWins = Math.Max(0, widget.CounterWins) + 1;
        else widget.CounterLosses = Math.Max(0, widget.CounterLosses) + 1;
        widget.CounterHistory = ((widget.CounterHistory ?? "") + result);
        if (widget.CounterHistory.Length > 500) widget.CounterHistory = widget.CounterHistory[^500..];
        _store.Save(widget);
        return Task.CompletedTask;
    }

    private Task UndoCounterAsync()
    {
        var widget = CounterWidget();
        var history = widget.CounterHistory ?? "";
        if (history.Length == 0) return Task.CompletedTask;
        var last = history[^1];
        widget.CounterHistory = history[..^1];
        if (last == 'W') widget.CounterWins = Math.Max(0, widget.CounterWins - 1);
        else if (last == 'L') widget.CounterLosses = Math.Max(0, widget.CounterLosses - 1);
        _store.Save(widget);
        return Task.CompletedTask;
    }

    private Task ResetCounterAsync()
    {
        var widget = CounterWidget();
        widget.CounterWins = 0;
        widget.CounterLosses = 0;
        widget.CounterHistory = "";
        _store.Save(widget);
        return Task.CompletedTask;
    }

    private WidgetDefinition CounterWidget()
    {
        var widget = _store.Find(_widgetId);
        if (widget is null || widget.Kind != MatchCounterRenderer.Kind) throw new InvalidOperationException("Виджет счёта не найден.");
        return widget;
    }

    private UIElement BuildClock(WidgetDefinition widget)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = "Что показывать", FontSize = 18, FontWeight = FontWeights.SemiBold });
        var modes = new Grid { Margin = new Thickness(0, 15, 0, 18) };
        for (var i = 0; i < 3; i++) modes.ColumnDefinitions.Add(new ColumnDefinition());
        var values = new[] { "Часы", "Таймер", "Секундомер" };
        for (var i = 0; i < values.Length; i++)
        {
            var mode = values[i];
            var button = Button(mode, mode == _controls.Snapshot(widget).Mode, () => SetClockModeAsync(mode));
            _clockModeButtons[mode] = button;
            button.Margin = new Thickness(i == 0 ? 0 : 4, 0, i == 2 ? 0 : 4, 0);
            Grid.SetColumn(button, i); modes.Children.Add(button);
        }
        stack.Children.Add(modes);
        _clockMode = _controls.Snapshot(widget).Mode;

        _timerDurationPanel.Children.Add(new TextBlock { Text = "Настроить таймер", FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) });
        var duration = new Grid();
        duration.ColumnDefinitions.Add(new ColumnDefinition());
        duration.ColumnDefinitions.Add(new ColumnDefinition());
        var minutes = new StackPanel { Margin = new Thickness(0, 0, 6, 0) };
        minutes.Children.Add(new Label { Content = "Минуты" });
        _timerMinutes.Text = (widget.ClockTimerSeconds / 60).ToString();
        minutes.Children.Add(_timerMinutes);
        var seconds = new StackPanel { Margin = new Thickness(6, 0, 0, 0) };
        seconds.Children.Add(new Label { Content = "Секунды" });
        _timerSeconds.Text = (widget.ClockTimerSeconds % 60).ToString();
        seconds.Children.Add(_timerSeconds);
        Grid.SetColumn(seconds, 1);
        duration.Children.Add(minutes); duration.Children.Add(seconds);
        _timerDurationPanel.Children.Add(duration);
        var applyDuration = Button("Установить таймер", true, ApplyTimerDurationAsync);
        applyDuration.Margin = new Thickness(0, 12, 0, 16);
        _timerDurationPanel.Children.Add(applyDuration);
        _clockCommands.Children.Add(_timerDurationPanel);

        var commands = new Grid();
        for (var i = 0; i < 3; i++) commands.ColumnDefinitions.Add(new ColumnDefinition());
        var start = Button("▶ Старт", true, () => ClockCommandAsync("start")); start.Margin = new Thickness(0, 0, 4, 0);
        var pause = Button("Ⅱ Пауза", false, () => ClockCommandAsync("pause")); pause.Margin = new Thickness(4, 0, 4, 0); Grid.SetColumn(pause, 1);
        var reset = Button("↺ Сброс", false, () => ClockCommandAsync("reset")); reset.Margin = new Thickness(4, 0, 0, 0); Grid.SetColumn(reset, 2);
        commands.Children.Add(start); commands.Children.Add(pause); commands.Children.Add(reset);
        _clockCommands.Children.Add(commands);
        _clockCommands.Children.Add(new TextBlock { Text = "Таймер и секундомер продолжают работать, даже если это окно закрыть.", Style = (Style)Application.Current.Resources["Hint"], Margin = new Thickness(0, 14, 0, 0) });
        stack.Children.Add(_clockCommands);
        UpdateClockCommandVisibility();
        return stack;
    }

    private Button Button(string text, bool primary, Func<Task> action)
    {
        var button = new Button { Content = text, Padding = new Thickness(14, 11, 14, 11) };
        if (primary) button.Style = (Style)Application.Current.Resources["Primary"];
        button.Click += async (_, _) =>
        {
            if (_working) return;
            _working = true;
            try { await action(); UpdateStatus(); }
            catch (Exception ex) { _state.Text = "Ошибка: " + ex.GetBaseException().Message; }
            finally { _working = false; }
        };
        return button;
    }

    private async Task SpinAsync()
    {
        var spin = await _roulette.SpinAsync(_widgetId, string.IsNullOrWhiteSpace(_viewer.Text) ? "Зритель" : _viewer.Text.Trim(), "Окно управления");
        if (spin is null) throw new InvalidOperationException("Виджет рулетки не найден.");
    }

    private Task ClockCommandAsync(string command)
    {
        var widget = _store.Find(_widgetId) ?? throw new InvalidOperationException("Виджет времени не найден.");
        _time.Command(widget, command, _clockMode);
        return Task.CompletedTask;
    }

    private Task SetClockModeAsync(string mode)
    {
        _clockMode = mode;
        _controls.SetClockMode(_widgetId, mode);
        var widget = _store.Find(_widgetId) ?? throw new InvalidOperationException("Виджет времени не найден.");
        widget.ClockMode = mode;
        _store.Save(widget);
        _clockModeChanged?.Invoke(mode);
        UpdateClockCommandVisibility();
        return Task.CompletedTask;
    }

    internal Task SetClockModeForCheckAsync(string mode) => SetClockModeAsync(mode);

    private Task ApplyTimerDurationAsync()
    {
        if (!int.TryParse(_timerMinutes.Text, out var minutes) || minutes is < 0 or > 999)
            throw new InvalidOperationException("Минуты: от 0 до 999.");
        if (!int.TryParse(_timerSeconds.Text, out var seconds) || seconds is < 0 or > 59)
            throw new InvalidOperationException("Секунды: от 0 до 59.");
        var total = minutes * 60 + seconds;
        if (total < 1) throw new InvalidOperationException("Укажите хотя бы одну секунду.");
        var widget = _store.Find(_widgetId) ?? throw new InvalidOperationException("Виджет времени не найден.");
        widget.ClockTimerSeconds = total;
        _store.Save(widget);
        _time.Command(widget, "reset", "Таймер");
        _timerDurationChanged?.Invoke(total);
        _state.Text = $"Таймер установлен: {minutes:00}:{seconds:00} · обновлено в OBS";
        return Task.CompletedTask;
    }

    internal Task SetTimerDurationForCheckAsync(int minutes, int seconds)
    {
        _timerMinutes.Text = minutes.ToString();
        _timerSeconds.Text = seconds.ToString();
        return ApplyTimerDurationAsync();
    }

    private void UpdateClockCommandVisibility()
    {
        _clockCommands.Visibility = _clockMode == "Часы" ? Visibility.Collapsed : Visibility.Visible;
        _timerDurationPanel.Visibility = _clockMode == "Таймер" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateStatus()
    {
        var widget = _store.Find(_widgetId);
        if (widget is null) { _state.Text = "Виджет удалён"; return; }
        var snapshot = _controls.Snapshot(widget);
        if (_showButton is not null) _showButton.Style = (Style)Application.Current.Resources[snapshot.Visible ? "Primary" : typeof(Button)];
        if (_hideButton is not null) _hideButton.Style = (Style)Application.Current.Resources[snapshot.Visible ? typeof(Button) : "Primary"];
        var shown = snapshot.Visible ? "● Показ разрешён" : "○ Скрыто со стрима";
        if (widget.Kind == ClockRenderer.Kind)
        {
            _clockMode = snapshot.Mode;
            foreach (var pair in _clockModeButtons)
                pair.Value.Style = (Style)Application.Current.Resources[pair.Key == _clockMode ? "Primary" : typeof(Button)];
            var duration = _clockMode == "Таймер" ? $" · {widget.ClockTimerSeconds / 60:00}:{widget.ClockTimerSeconds % 60:00}" : "";
            _state.Text = shown + " · " + _clockMode + duration + (_clockMode == "Часы" ? "" : " · управление активно");
            UpdateClockCommandVisibility();
        }
        else if (widget.Kind == MatchCounterRenderer.Kind)
        {
            _counterScore.Text = $"{Math.Max(0, widget.CounterWins)}  :  {Math.Max(0, widget.CounterLosses)}";
            _state.Text = $"{shown} · побед {Math.Max(0, widget.CounterWins)}, поражений {Math.Max(0, widget.CounterLosses)}";
        }
        else if (widget.Kind == RouletteKinds.Fortune)
        {
            var progress = _roulette.GetFortuneProgress(widget.Id);
            _state.Text = $"{shown} · в игре {progress.Remaining} из {progress.Total}";
        }
        else _state.Text = shown + " · готово к прокрутке";
    }
}
