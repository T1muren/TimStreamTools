using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using TimStreamTools.Models;

namespace TimStreamTools.Services;

public sealed record CameraDecorationAsset(string Path, int Padding, int Width, int Height, bool Animated);

public static class CameraFrameGradientService
{
    public static CameraDecorationAsset GetOrCreateFrame(CameraDesignOptions design, int visibleWidth, int visibleHeight)
    {
        visibleWidth = Math.Max(2, visibleWidth);
        visibleHeight = Math.Max(2, visibleHeight);
        var thickness = Math.Clamp((float)design.FrameSize, 1, 80);
        var shadowSize = design.ShadowEnabled ? Math.Clamp((float)design.ShadowSize, 1, 80) : 0;
        var shadowDistance = design.ShadowEnabled ? Math.Clamp((float)design.ShadowDistance, 0, 50) : 0;
        var padding = (int)Math.Ceiling(Math.Max(thickness, shadowSize + shadowDistance) + 4);
        var sourceWidth = visibleWidth + padding * 2;
        var sourceHeight = visibleHeight + padding * 2;
        var first = Parse(design.FrameColor, Color.FromArgb(255, 255, 145, 71));
        var second = Parse(design.FrameGradientColor, Color.FromArgb(255, 122, 60, 255));
        var shadow = Parse(design.ShadowColor, Color.Black);
        var signature = string.Join('|', sourceWidth, sourceHeight, visibleWidth, visibleHeight,
            design.Shape, design.CornerRadius.ToString("0.###", CultureInfo.InvariantCulture),
            thickness.ToString("0.###", CultureInfo.InvariantCulture), first.ToArgb(), second.ToArgb(), design.FrameEnabled,
            design.FrameGradientEnabled, design.FrameGradientAnimated, "browser-v1", shadow.ToArgb(), shadowSize, shadowDistance, design.ShadowEnabled);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(signature)))[..20].ToLowerInvariant();
        var directory = Path.Combine(AppDataPaths.DataDirectory, "camera", "frames");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"tst-camera-frame-{hash}.png");
        if (design.FrameGradientEnabled && design.FrameGradientAnimated)
            return GetOrCreateAnimated(design, visibleWidth, visibleHeight, padding, sourceWidth, sourceHeight, first, second, shadow, hash);
        if (File.Exists(path) && new FileInfo(path).Length > 0) return new(path, padding, sourceWidth, sourceHeight, false);

        using var bitmap = new Bitmap(sourceWidth, sourceHeight, PixelFormat.Format32bppArgb);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.Clear(Color.Transparent);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        var half = thickness / 2f;
        var bounds = new RectangleF(padding + half, padding + half,
            Math.Max(1, visibleWidth - thickness), Math.Max(1, visibleHeight - thickness));
        var radius = design.Shape == "Круг"
            ? Math.Min(bounds.Width, bounds.Height) / 2f
            : Math.Min(visibleWidth, visibleHeight) * (float)Math.Clamp(design.CornerRadius, 0, 50) / 100f;
        using var shape = design.Shape == "Круг" ? null : RoundedRectangle(bounds, Math.Max(0, radius - half));
        if (design.ShadowEnabled)
        {
            for (var spread = (int)Math.Ceiling(shadowSize); spread >= 1; spread--)
            {
                var alpha = Math.Clamp((int)Math.Round(55d * spread / Math.Max(1, shadowSize)), 5, 55);
                using var shadowBrush = new SolidBrush(Color.FromArgb(alpha, shadow));
                using var shadowPen = new Pen(shadowBrush, Math.Max(1, spread * 2)) { LineJoin = LineJoin.Round };
                var state = graphics.Save();
                graphics.TranslateTransform(shadowDistance, shadowDistance);
                if (design.Shape == "Круг") graphics.DrawEllipse(shadowPen, bounds);
                else graphics.DrawPath(shadowPen, shape!);
                graphics.Restore(state);
            }
        }
        if (design.FrameEnabled)
        {
            using Brush brush = design.FrameGradientEnabled
                ? new LinearGradientBrush(bounds, first, second, LinearGradientMode.Horizontal)
                : new SolidBrush(first);
            using var pen = new Pen(brush, thickness) { Alignment = PenAlignment.Center, LineJoin = LineJoin.Round };
            if (design.Shape == "Круг")
                graphics.DrawEllipse(pen, bounds);
            else
                graphics.DrawPath(pen, shape!);
        }
        var temporaryPath = path + ".tmp";
        bitmap.Save(temporaryPath, ImageFormat.Png);
        File.Move(temporaryPath, path, true);
        return new(path, padding, sourceWidth, sourceHeight, false);
    }

    private static CameraDecorationAsset GetOrCreateAnimated(
        CameraDesignOptions design,
        int visibleWidth,
        int visibleHeight,
        int padding,
        int sourceWidth,
        int sourceHeight,
        Color first,
        Color second,
        Color shadow,
        string hash)
    {
        var directory = Path.Combine(AppDataPaths.DataDirectory, "camera", "frames");
        var path = Path.Combine(directory, $"tst-camera-frame-{hash}.html");
        if (File.Exists(path) && new FileInfo(path).Length > 0)
            return new(path, padding, sourceWidth, sourceHeight, true);
        var thickness = Math.Clamp(design.FrameSize, 1, 80);
        var radius = design.Shape == "Круг"
            ? "50%"
            : $"{Math.Min(visibleWidth, visibleHeight) * Math.Clamp(design.CornerRadius, 0, 50) / 100d:0.###}px";
        var shadowDistance = Math.Clamp(design.ShadowDistance, 0, 50).ToString("0.###", CultureInfo.InvariantCulture);
        var shadowSize = Math.Clamp(design.ShadowSize, 1, 80).ToString("0.###", CultureInfo.InvariantCulture);
        var shadowCss = design.ShadowEnabled
            ? $"box-shadow:{shadowDistance}px {shadowDistance}px {shadowSize}px {CssColor(shadow)};"
            : "box-shadow:none;";
        var frameDisplay = design.FrameEnabled ? "block" : "none";
        var html = $$$"""
            <!doctype html><html><head><meta charset="utf-8"><style>
            html,body{width:100%;height:100%;margin:0;overflow:hidden;background:transparent}
            .shape{position:absolute;left:{{{padding}}}px;top:{{{padding}}}px;width:{{{visibleWidth}}}px;height:{{{visibleHeight}}}px;box-sizing:border-box;border-radius:{{{radius}}}}
            .shadow{background:rgba(0,0,0,.001);{{{shadowCss}}}}
            .frame{display:{{{frameDisplay}}};padding:{{{thickness.ToString("0.###", CultureInfo.InvariantCulture)}}}px;background:linear-gradient(90deg,{{{CssColor(first)}}},{{{CssColor(second)}}},{{{CssColor(first)}}});background-size:200% 100%;animation:tst-gradient 3s linear infinite;-webkit-mask:linear-gradient(#000 0 0) content-box,linear-gradient(#000 0 0);-webkit-mask-composite:xor}
            @keyframes tst-gradient{from{background-position:0% 50%}to{background-position:200% 50%}}
            </style></head><body><div class="shape shadow"></div><div class="shape frame"></div></body></html>
            """;
        File.WriteAllText(path, html, new UTF8Encoding(false));
        return new(path, padding, sourceWidth, sourceHeight, true);
    }

    private static GraphicsPath RoundedRectangle(RectangleF bounds, float radius)
    {
        var path = new GraphicsPath();
        if (radius <= .01f)
        {
            path.AddRectangle(bounds);
            path.CloseFigure();
            return path;
        }
        radius = Math.Min(radius, Math.Min(bounds.Width, bounds.Height) / 2f);
        var diameter = radius * 2;
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static Color Parse(string? hex, Color fallback)
    {
        var value = (hex ?? "").Trim().TrimStart('#');
        return value.Length == 6 && int.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)
            ? Color.FromArgb(255, (rgb >> 16) & 0xff, (rgb >> 8) & 0xff, rgb & 0xff)
            : fallback;
    }

    private static string CssColor(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";
}
