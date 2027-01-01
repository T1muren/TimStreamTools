using System.Runtime.InteropServices;

namespace TimStreamTools.Services;

public sealed record GamepadState(bool Connected = false, int Player = -1, uint Packet = 0,
    ushort Buttons = 0, double Lt = 0, double Rt = 0, double Lx = 0, double Ly = 0, double Rx = 0, double Ry = 0);

public static class GamepadService
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Pad { public ushort Buttons; public byte Lt, Rt; public short Lx, Ly, Rx, Ry; }
    [StructLayout(LayoutKind.Sequential)]
    private struct State { public uint Packet; public Pad Pad; }
    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
    private static extern uint GetState(uint index, out State state);

    // Read only: no key injection, rumble, or changes to the game's controller.
    public static GamepadState Read(int player = -1)
    {
        for (var i = 0; i < 4; i++)
        {
            if (player >= 0 && i != player) continue;
            if (GetState((uint)i, out var state) != 0) continue;
            var p = state.Pad;
            return new(true, i, state.Packet, p.Buttons, p.Lt / 255d, p.Rt / 255d,
                Axis(p.Lx), Axis(p.Ly), Axis(p.Rx), Axis(p.Ry));
        }
        return new();
    }
    private static double Axis(short value) => value / (value < 0 ? 32768d : 32767d);
}
