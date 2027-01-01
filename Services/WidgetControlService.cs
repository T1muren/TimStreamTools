using TimStreamTools.Models;

namespace TimStreamTools.Services;

public sealed class WidgetControlService
{
    private sealed class RuntimeState
    {
        public bool Visible = true;
        public string? ClockMode;
    }

    private readonly object _gate = new();
    private readonly Dictionary<string, RuntimeState> _states = [];

    public object State(WidgetDefinition widget)
    {
        lock (_gate)
        {
            var state = Get(widget.Id);
            return new
            {
                id = widget.Id,
                visible = state.Visible,
                mode = widget.Kind == ClockRenderer.Kind ? NormalizeClockMode(state.ClockMode ?? widget.ClockMode) : null
            };
        }
    }

    public void SetVisible(string id, bool visible)
    {
        lock (_gate) Get(id).Visible = visible;
    }

    public void SetClockMode(string id, string mode)
    {
        lock (_gate) Get(id).ClockMode = NormalizeClockMode(mode);
    }

    public (bool Visible, string Mode) Snapshot(WidgetDefinition widget)
    {
        lock (_gate)
        {
            var state = Get(widget.Id);
            return (state.Visible, NormalizeClockMode(state.ClockMode ?? widget.ClockMode));
        }
    }

    private RuntimeState Get(string id)
    {
        if (!_states.TryGetValue(id, out var state)) _states[id] = state = new RuntimeState();
        return state;
    }

    private static string NormalizeClockMode(string? mode) => mode is "Таймер" or "Секундомер" ? mode : "Часы";
}
