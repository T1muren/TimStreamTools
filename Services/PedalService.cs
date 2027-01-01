using System.Runtime.InteropServices;

namespace TimStreamTools.Services;

public sealed record PedalState(bool Connected = false, int Device = -1, string Name = "", double Left = 0, double Right = 0, double[]? Axes = null);
public static class PedalService
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Joy { public uint Size, Flags, X, Y, Z, R, U, V, Buttons, ButtonNumber, Pov, Reserved1, Reserved2; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Caps
    {
        public ushort Mid, Pid;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        public uint Xmin, Xmax, Ymin, Ymax, Zmin, Zmax, NumButtons, PeriodMin, PeriodMax;
        public uint Rmin, Rmax, Umin, Umax, Vmin, Vmax, Capabilities, MaxAxes, NumAxes, MaxButtons;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string RegKey;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Oem;
    }
    [DllImport("winmm.dll")] private static extern uint joyGetPosEx(uint id, ref Joy info);
    [DllImport("winmm.dll", CharSet = CharSet.Unicode, EntryPoint = "joyGetDevCapsW")] private static extern uint GetCaps(nuint id, out Caps caps, uint size);

    public static PedalState Read(int device, int axis = 1, bool swap = false, int deadzone = 5)
    {
        if (device is < 0 or > 15) return new();
        var joy = new Joy { Size = (uint)Marshal.SizeOf<Joy>(), Flags = 0xff };
        if (joyGetPosEx((uint)device, ref joy) != 0) return new();
        var raw = new[] { joy.X, joy.Y, joy.Z, joy.R, joy.U, joy.V };
        var axes = raw.Select(v => Math.Clamp((v - 32767.5) / 32767.5, -1, 1)).ToArray();
        string name = "Устройство " + device;
        if (GetCaps((nuint)device, out var caps, (uint)Marshal.SizeOf<Caps>()) == 0)
        {
            name = caps.Name;
            var min = new[] { caps.Xmin, caps.Ymin, caps.Zmin, caps.Rmin, caps.Umin, caps.Vmin };
            var max = new[] { caps.Xmax, caps.Ymax, caps.Zmax, caps.Rmax, caps.Umax, caps.Vmax };
            for (int i = 0; i < axes.Length; i++) axes[i] = max[i] > min[i] ? Math.Clamp((raw[i] - (double)min[i]) / (max[i] - min[i]) * 2 - 1, -1, 1) : 0;
        }
        var value = axes[Math.Clamp(axis, 0, 5)] * (swap ? -1 : 1);
        var dz = Math.Clamp(deadzone, 0, 40) / 100d;
        var amount = Math.Max(0, (Math.Abs(value) - dz) / (1 - dz));
        return new(true, device, name, value > 0 ? amount : 0, value < 0 ? amount : 0, axes);
    }
    public static PedalState[] Devices() => Enumerable.Range(0, 16).Select(i => Read(i)).Where(s => s.Connected).ToArray();
}
