using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TimStreamTools.Services;

namespace TimStreamTools;

internal static class WinterTheme
{
    private static readonly Dictionary<string, Brush> Classic = new();
    private static BitmapSource? _winterIcon;
    private static volatile bool _active;
    public static bool Active => _active;
    private static string Preference => Path.Combine(AppDataPaths.DataDirectory, "appearance.txt");

    public static void Initialize()
    {
        var winter = true;
        try { winter = !File.ReadAllText(Preference).Trim().Equals("classic", StringComparison.OrdinalIgnoreCase); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        Apply(winter);
    }

    public static void Save(bool winter)
    {
        Directory.CreateDirectory(AppDataPaths.DataDirectory);
        File.WriteAllText(Preference, winter ? "winter" : "classic");
        Apply(winter);
    }

    internal static void Apply(bool winter)
    {
        var resources = Application.Current.Resources;
        var keys = resources.Keys.OfType<string>()
            .Where(k => k.StartsWith("Theme", StringComparison.Ordinal) || k is "Bg" or "Panel" or "Line" or "Ink" or "Muted" or "Fire").ToArray();
        foreach (var key in keys)
        {
            if (!Classic.ContainsKey(key)) Classic.Add(key, (Brush)resources[key]);
            resources[key] = winter ? resources["Winter" + key] : Classic[key];
        }
        resources["StudioBrandMark"] = winter ? "❄" : "◈";
        resources["StudioBrandCaption"] = winter ? "Зимняя студия оформления" : "Студия оформления";
        resources["StudioWindowIcon"] = winter ? (_winterIcon ??= CreateWinterIcon()) : resources["ClassicWindowIcon"];
        _active = winter;
    }

    private static BitmapSource CreateWinterIcon()
    {
        var artwork = new DrawingVisual();
        using (var context = artwork.RenderOpen())
        {
            var surface = new LinearGradientBrush(Color.FromRgb(42, 84, 121), Color.FromRgb(13, 36, 61), 55);
            var outline = new Pen(new SolidColorBrush(Color.FromRgb(112, 184, 224)), 3.5);
            context.DrawRoundedRectangle(surface, outline, new Rect(3, 3, 58, 58), 14, 14);
            var ice = new Pen(new SolidColorBrush(Color.FromRgb(220, 248, 255)), 3.4)
                { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            for (int i = 0; i < 6; i++)
            {
                context.PushTransform(new RotateTransform(i * 60, 32, 32));
                context.DrawLine(ice, new Point(32, 32), new Point(32, 14));
                context.DrawLine(ice, new Point(32, 23), new Point(26, 18));
                context.DrawLine(ice, new Point(32, 23), new Point(38, 18));
                context.Pop();
            }
        }
        var icon = new RenderTargetBitmap(64, 64, 96, 96, PixelFormats.Pbgra32);
        icon.Render(artwork);
        icon.Freeze();
        return icon;
    }
}
