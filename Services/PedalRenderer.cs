using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using TimStreamTools.Models;

namespace TimStreamTools.Services;
public static class PedalRenderer
{
    public const string Kind = "Педали";
    public static string Render(WidgetDefinition w, bool preview = false) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Assets","pedals.html"))
        .Replace("__CONFIG__", JsonSerializer.Serialize(new { preview, device = Math.Clamp(w.PedalDevice,0,15), axis = Math.Clamp(w.PedalAxis,0,5), swap = w.PedalSwap, deadzone = Math.Clamp(w.GamepadDeadzone,0,40), hideDisconnected = w.GamepadHideDisconnected, leftLabel = w.MainText, rightLabel = w.SubText, accent = Regex.IsMatch(w.AccentColor,"^#[0-9a-fA-F]{6}$") ? w.AccentColor : "#ff7417" }));
}
