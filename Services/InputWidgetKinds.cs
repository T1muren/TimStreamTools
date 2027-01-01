namespace TimStreamTools.Services;

public static class InputWidgetKinds
{
    public static bool IsGrouped(string? kind) =>
        kind is GamepadRenderer.Kind or PedalRenderer.Kind or KeyboardRenderer.Kind;
}
