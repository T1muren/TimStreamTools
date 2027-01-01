using System.Runtime.InteropServices;

namespace TimStreamTools.Services;

public sealed record KeyboardState(int[] Pressed, long SampledAt);

public static class KeyboardService
{
    private static readonly KeyboardModifierFilter ModifierFilter = new();

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);

    public static KeyboardState Read(IEnumerable<int> virtualKeys)
    {
        var pressed = ModifierFilter.Normalize(virtualKeys, vk => (GetAsyncKeyState(vk) & 0x8000) != 0, Environment.TickCount64);
        return new KeyboardState(pressed, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }
}

internal sealed class KeyboardModifierFilter
{
    private const int VirtualControl = 0x11;
    private const int VirtualLeftControl = 0xA2;
    private const int VirtualRightAlt = 0xA5;
    private const long ControlDelayMs = 45;
    private const long RightAltReleaseGraceMs = 80;
    private readonly object _gate = new();
    private long _controlPressedAt = -1;
    private long _rightAltSeenAt = -1;

    internal int[] Normalize(IEnumerable<int> virtualKeys, Func<int, bool> isPressed, long sampledAt)
    {
        lock (_gate)
        {
            var pressed = virtualKeys.Distinct().Where(vk => vk is > 0 and < 256 && isPressed(vk)).ToList();
            var rightAlt = isPressed(VirtualRightAlt);
            if (rightAlt) _rightAltSeenAt = sampledAt;

            var control = pressed.Contains(VirtualControl) || pressed.Contains(VirtualLeftControl);
            if (!control) _controlPressedAt = -1;
            else if (_controlPressedAt < 0) _controlPressedAt = sampledAt;

            var waitingForAltGr = control && sampledAt - _controlPressedAt < ControlDelayMs;
            var rightAltGrace = _rightAltSeenAt >= 0 && sampledAt - _rightAltSeenAt <= RightAltReleaseGraceMs;
            if (rightAlt || waitingForAltGr || rightAltGrace)
            {
                // AltGr arrives as Left Ctrl first and Right Alt a few milliseconds later.
                // Delay Ctrl briefly so that synthetic Ctrl never flashes in the overlay.
                pressed.Remove(VirtualControl);
                pressed.Remove(VirtualLeftControl);
            }
            return pressed.ToArray();
        }
    }
}
