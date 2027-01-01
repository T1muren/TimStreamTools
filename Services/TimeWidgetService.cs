using TimStreamTools.Models;

namespace TimStreamTools.Services;

public sealed class TimeWidgetService
{
    private sealed class Counter
    {
        public bool Running;
        public double Elapsed;
        public DateTimeOffset StartedAt;
    }

    private sealed class Runtime
    {
        public int TimerSeconds;
        public Counter Timer { get; } = new();
        public Counter Stopwatch { get; } = new();
    }

    private readonly object _gate = new();
    private readonly Dictionary<string, Runtime> _states = [];

    public object State(WidgetDefinition widget, string? requestedMode = null)
    {
        lock (_gate)
        {
            var state = Get(widget);
            var mode = NormalizeMode(requestedMode ?? widget.ClockMode);
            var counter = mode == "Таймер" ? state.Timer : state.Stopwatch;
            var elapsed = CurrentElapsed(counter);
            if (mode == "Таймер" && elapsed >= state.TimerSeconds)
            {
                elapsed = state.TimerSeconds;
                counter.Elapsed = elapsed;
                counter.Running = false;
            }
            var shown = mode == "Таймер" ? Math.Max(0, state.TimerSeconds - elapsed) : elapsed;
            return new { mode, running = counter.Running, seconds = shown, total = state.TimerSeconds };
        }
    }

    public object Command(WidgetDefinition widget, string command, string? requestedMode = null)
    {
        lock (_gate)
        {
            var state = Get(widget);
            var mode = NormalizeMode(requestedMode ?? widget.ClockMode);
            var counter = mode == "Таймер" ? state.Timer : state.Stopwatch;
            switch (command.ToLowerInvariant())
            {
                case "start":
                    if (!counter.Running)
                    {
                        if (mode == "Таймер" && counter.Elapsed >= state.TimerSeconds) counter.Elapsed = 0;
                        counter.StartedAt = DateTimeOffset.UtcNow;
                        counter.Running = true;
                    }
                    break;
                case "pause":
                    if (counter.Running) counter.Elapsed = CurrentElapsed(counter);
                    counter.Running = false;
                    break;
                case "reset":
                    counter.Running = false;
                    counter.Elapsed = 0;
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(command));
            }
            return State(widget, mode);
        }
    }

    private Runtime Get(WidgetDefinition widget)
    {
        if (!_states.TryGetValue(widget.Id, out var state))
        {
            state = new Runtime();
            _states[widget.Id] = state;
        }
        if (state.TimerSeconds != widget.ClockTimerSeconds)
        {
            state.TimerSeconds = widget.ClockTimerSeconds;
            state.Timer.Running = false;
            state.Timer.Elapsed = 0;
        }
        return state;
    }

    private static string NormalizeMode(string? mode) => mode == "Таймер" ? "Таймер" : "Секундомер";
    private static double CurrentElapsed(Counter counter) => counter.Elapsed + (counter.Running ? (DateTimeOffset.UtcNow - counter.StartedAt).TotalSeconds : 0);
}
