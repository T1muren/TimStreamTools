using System.Windows;
using System.Windows.Controls;
using TimStreamTools.Services;

namespace TimStreamTools;

public partial class MainWindow
{
    private readonly Dictionary<string, WidgetControlWindow> _controlWindows = new(StringComparer.Ordinal);

    private void OpenWidgetControl_Click(object sender, RoutedEventArgs e)
    {
        if (_current is null || (_current.Kind != ClockRenderer.Kind && _current.Kind != MatchCounterRenderer.Kind && !RouletteKinds.IsRoulette(_current.Kind))) return;
        _debounce.Stop();
        if (_dirty && !SaveCurrent()) return;
        if (_controlWindows.TryGetValue(_current.Id, out var existing))
        {
            if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
            existing.Activate();
            return;
        }
        var id = _current.Id;
        var window = new WidgetControlWindow(_current, _store, _widgetControls, _roulette, _time, UpdateTimerDurationFromControl, UpdateClockModeFromControl);
        _controlWindows[id] = window;
        window.Closed += (_, _) => _controlWindows.Remove(id);
        window.Show();
        window.Activate();
    }

    private void UpdateTimerDurationFromControl(int totalSeconds)
    {
        if (_current?.Kind != ClockRenderer.Kind) return;
        _current.ClockTimerSeconds = totalSeconds;
        _loading = true;
        _clockMinutes.Text = (totalSeconds / 60).ToString();
        _clockTimerSeconds.Text = (totalSeconds % 60).ToString();
        _loading = false;
        ActionStatus.Text = $"Таймер установлен: {totalSeconds / 60:00}:{totalSeconds % 60:00}";
    }

    private void UpdateClockModeFromControl(string mode)
    {
        if (_current?.Kind != ClockRenderer.Kind) return;
        _current.ClockMode = mode;
        _loading = true;
        SelectClockMode(mode, false);
        _loading = false;
        ActionStatus.Text = $"Режим «{mode}» выбран в основном окне и OBS";
    }

    private void QuickShowWidget_Click(object sender, RoutedEventArgs e)
    {
        if (_current is null) return;
        _widgetControls.SetVisible(_current.Id, true);
        QuickShowButton.Style = (Style)FindResource("Primary");
        QuickHideButton.Style = (Style)FindResource(typeof(Button));
        ActionStatus.Text = "Показ разрешён · предпросмотр и OBS обновляются";
    }

    private void QuickHideWidget_Click(object sender, RoutedEventArgs e)
    {
        if (_current is null) return;
        _widgetControls.SetVisible(_current.Id, false);
        QuickShowButton.Style = (Style)FindResource(typeof(Button));
        QuickHideButton.Style = (Style)FindResource("Primary");
        ActionStatus.Text = "Скрыто в предпросмотре и OBS";
    }

    private async void QuickWidgetAction_Click(object sender, RoutedEventArgs e)
    {
        if (_current is null) return;
        if (_current.Kind == ClockRenderer.Kind || _current.Kind == MatchCounterRenderer.Kind)
        {
            OpenWidgetControl_Click(sender, e);
            return;
        }
        if (!RouletteKinds.IsRoulette(_current.Kind)) return;
        _debounce.Stop();
        if (_dirty && !SaveCurrent()) return;
        try
        {
            _widgetControls.SetVisible(_current.Id, true);
            var spin = await _roulette.SpinAsync(_current.Id, "Ручной запуск", "Панель управления");
            if (spin is null) throw new InvalidOperationException("Рулетка не найдена.");
            QuickShowButton.Style = (Style)FindResource("Primary");
            QuickHideButton.Style = (Style)FindResource(typeof(Button));
            ActionStatus.Text = _current.Kind == RouletteKinds.Fortune ? "Колесо запущено · видно здесь и в OBS" : "Рулетка запущена · видно здесь и в OBS";
        }
        catch (Exception ex) { ActionStatus.Text = "Ошибка: " + ex.GetBaseException().Message; }
    }
}
