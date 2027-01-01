using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TimStreamTools.Services;

public sealed record CinematicLutPreset(string Name, string Path)
{
    public override string ToString() => Name;
}

public static class CinematicLutService
{
    private sealed record Definition(string Name, string FileName, Func<double, double, double, (double R, double G, double B)> Transform);

    public static IReadOnlyList<CinematicLutPreset> EnsurePresets()
    {
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TimStreamTools", "LUTs", "Cinematic-v1");
        Directory.CreateDirectory(directory);
        var definitions = new[]
        {
            new Definition("Кино — Teal & Orange", "01-teal-orange.png", TealOrange),
            new Definition("Тёплая киноплёнка", "02-warm-film.png", WarmFilm),
            new Definition("Холодный триллер", "03-cold-thriller.png", ColdThriller),
            new Definition("Ночная сцена", "04-night-scene.png", NightScene),
            new Definition("Винтажная плёнка", "05-vintage-film.png", VintageFilm),
            new Definition("Контрастный блокбастер", "06-blockbuster.png", Blockbuster),
            new Definition("Мягкий портрет", "07-soft-portrait.png", SoftPortrait),
            new Definition("Чёрно-белое кино", "08-monochrome-cinema.png", Monochrome)
        };
        var result = new List<CinematicLutPreset>
        {
            new("По умолчанию — без LUT", "")
        };
        foreach (var definition in definitions)
        {
            var path = Path.Combine(directory, definition.FileName);
            if (!File.Exists(path)) WriteLut(path, definition.Transform);
            result.Add(new CinematicLutPreset(definition.Name, path));
        }
        return result;
    }

    private static void WriteLut(string path, Func<double, double, double, (double R, double G, double B)> transform)
    {
        const int size = 64;
        const int imageSize = 512;
        var pixels = new byte[imageSize * imageSize * 4];
        for (var blue = 0; blue < size; blue++)
        for (var green = 0; green < size; green++)
        for (var red = 0; red < size; red++)
        {
            var x = (blue % 8) * size + red;
            var y = (blue / 8) * size + green;
            var offset = (y * imageSize + x) * 4;
            var color = transform(red / 63d, green / 63d, blue / 63d);
            pixels[offset] = Byte(color.B);
            pixels[offset + 1] = Byte(color.G);
            pixels[offset + 2] = Byte(color.R);
            pixels[offset + 3] = 255;
        }
        var bitmap = BitmapSource.Create(imageSize, imageSize, 96, 96, PixelFormats.Bgra32, null, pixels, imageSize * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private static (double R, double G, double B) TealOrange(double r, double g, double b)
    {
        var l = Luma(r, g, b);
        var shadow = 1 - Smooth(.25, .72, l);
        var light = Smooth(.38, .9, l);
        r += .10 * light - .06 * shadow; g += .035 * shadow + .018 * light; b += .10 * shadow - .075 * light;
        return Grade(r, g, b, 1.12, 1.12, .005);
    }

    private static (double R, double G, double B) WarmFilm(double r, double g, double b)
    {
        r += .065; g += .018; b -= .055;
        return Grade(r, g, b, 1.07, 1.03, .018);
    }

    private static (double R, double G, double B) ColdThriller(double r, double g, double b)
    {
        var l = Luma(r, g, b); r -= .055 * (1 - l); g += .018; b += .075;
        return Grade(r, g, b, 1.18, .92, -.01);
    }

    private static (double R, double G, double B) NightScene(double r, double g, double b)
    {
        var l = Luma(r, g, b); r = r * .72 - .03; g = g * .82 + .015; b = b * .98 + .08 * (1 - l);
        return Grade(r, g, b, 1.2, .82, -.018);
    }

    private static (double R, double G, double B) VintageFilm(double r, double g, double b)
    {
        var l = Luma(r, g, b); r = r * .92 + .075; g = g * .88 + .045; b = b * .76 + .035;
        return Grade(Mix(l, r, .82), Mix(l, g, .82), Mix(l, b, .82), .91, .88, .045);
    }

    private static (double R, double G, double B) Blockbuster(double r, double g, double b) => Grade(r + .025, g, b + .012, 1.28, 1.18, -.012);

    private static (double R, double G, double B) SoftPortrait(double r, double g, double b)
    {
        var l = Luma(r, g, b); r = Mix(l, r + .045, .9); g = Mix(l, g + .012, .88); b = Mix(l, b - .012, .84);
        return Grade(r, g, b, .94, .92, .035);
    }

    private static (double R, double G, double B) Monochrome(double r, double g, double b)
    {
        var l = Luma(r, g, b);
        l = Curve(l, 1.18, .008);
        return (l * 1.02, l, l * .96);
    }

    private static (double R, double G, double B) Grade(double r, double g, double b, double contrast, double saturation, double lift)
    {
        r = Curve(r, contrast, lift); g = Curve(g, contrast, lift); b = Curve(b, contrast, lift);
        var l = Luma(r, g, b);
        return (Clamp(Mix(l, r, saturation)), Clamp(Mix(l, g, saturation)), Clamp(Mix(l, b, saturation)));
    }

    private static double Curve(double value, double contrast, double lift) => Clamp((value - .5) * contrast + .5 + lift);
    private static double Luma(double r, double g, double b) => r * .2126 + g * .7152 + b * .0722;
    private static double Mix(double a, double b, double amount) => a + (b - a) * amount;
    private static double Smooth(double edge0, double edge1, double value) { var x = Clamp((value - edge0) / (edge1 - edge0)); return x * x * (3 - 2 * x); }
    private static double Clamp(double value) => Math.Clamp(value, 0, 1);
    private static byte Byte(double value) => (byte)Math.Round(Clamp(value) * 255);
}
