using System.Windows.Media;

namespace TimStreamTools.Services;

// RGB rotation around the neutral axis used by OBS color_filter_v2.
// These are reference swatches, not a promised tint for every camera pixel.
internal static class HueShiftPreview
{
    internal static readonly Color[] ReferenceColors =
    [
        Color.FromRgb(224, 153, 112), Colors.Red, Colors.Yellow,
        Colors.Lime, Colors.Cyan, Colors.Blue, Colors.Magenta
    ];

    internal static Color Rotate(Color source, double degrees)
        => Adjust(source, degrees, 0);

    internal static Color Adjust(Color source, double degrees, double saturation)
    {
        if (!double.IsFinite(degrees)) degrees = 0;
        var angle = Math.Clamp(degrees, -180, 180) * Math.PI / 180;
        var cosine = Math.Cos(angle);
        var common = (1 - cosine) / 3;
        var sine = Math.Sin(angle) / Math.Sqrt(3);
        var diagonal = cosine + common;
        static double Linear(byte value)
        {
            var c = value / 255d;
            return c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4);
        }
        static byte Srgb(double value)
        {
            var c = Math.Clamp(value, 0, 1);
            return (byte)Math.Round(255 * (c <= .0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1 / 2.4) - .055));
        }
        var r = Linear(source.R); var g = Linear(source.G); var b = Linear(source.B);
        var amount = 1 + Math.Clamp(double.IsFinite(saturation) ? saturation : 0, -100, 100) / 100;
        var luminance = .299 * r + .587 * g + .114 * b;
        r = luminance + (r - luminance) * amount;
        g = luminance + (g - luminance) * amount;
        b = luminance + (b - luminance) * amount;
        return Color.FromArgb(source.A,
            Srgb(diagonal * r + (common + sine) * g + (common - sine) * b),
            Srgb((common - sine) * r + diagonal * g + (common + sine) * b),
            Srgb((common + sine) * r + (common - sine) * g + diagonal * b));
    }
}
