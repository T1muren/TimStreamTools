using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using TimStreamTools.Models;

namespace TimStreamTools.Services;

public static class GamepadRenderer
{
    public const string Kind = "Геймпад";
    public static string Render(WidgetDefinition widget, bool preview = false)
    {
        var config = JsonSerializer.Serialize(new {
            preview, player = Math.Clamp(widget.GamepadPlayer, -1, 3),
            deadzone = Math.Clamp(widget.GamepadDeadzone, 0, 40) / 100d,
            hideDisconnected = widget.GamepadHideDisconnected,
            accent = Regex.IsMatch(widget.AccentColor, "^#[0-9a-fA-F]{6}$") ? widget.AccentColor : "#ff7417"
        });
        return File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Assets", "gamepad.html")).Replace("__CONFIG__", config);
    }
}
