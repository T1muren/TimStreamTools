using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using TimStreamTools.Models;

namespace TimStreamTools.Services;

public static class CameraMaskService
{
    public static string GetOrCreateMask(
        CameraDesignOptions design,
        int left,
        int top,
        double visibleWidth,
        double visibleHeight)
    {
        var sourceWidth = Math.Max(2, (int)Math.Round(design.SourceWidth));
        var sourceHeight = Math.Max(2, (int)Math.Round(design.SourceHeight));
        var maskWidth = Math.Clamp((int)Math.Round(visibleWidth), 2, sourceWidth);
        var maskHeight = Math.Clamp((int)Math.Round(visibleHeight), 2, sourceHeight);
        left = Math.Clamp(left, 0, sourceWidth - maskWidth);
        top = Math.Clamp(top, 0, sourceHeight - maskHeight);

        var radius = design.Shape == "Круг"
            ? Math.Min(maskWidth, maskHeight) / 2f
            : Math.Min(maskWidth, maskHeight) * (float)Math.Clamp(design.CornerRadius, 0, 50) / 100f;
        var signature = string.Join('|',
            sourceWidth.ToString(CultureInfo.InvariantCulture),
            sourceHeight.ToString(CultureInfo.InvariantCulture),
            left.ToString(CultureInfo.InvariantCulture),
            top.ToString(CultureInfo.InvariantCulture),
            maskWidth.ToString(CultureInfo.InvariantCulture),
            maskHeight.ToString(CultureInfo.InvariantCulture),
            design.Shape,
            radius.ToString("0.###", CultureInfo.InvariantCulture));
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(signature)))[..20].ToLowerInvariant();
        var directory = Path.Combine(AppDataPaths.DataDirectory, "camera", "masks");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"tst-camera-mask-{hash}.png");
        if (File.Exists(path) && new FileInfo(path).Length > 0) return path;

        using var bitmap = new Bitmap(sourceWidth, sourceHeight, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        using (var brush = new SolidBrush(Color.White))
        {
            graphics.Clear(Color.Transparent);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            var bounds = new RectangleF(left, top, maskWidth, maskHeight);
            if (design.Shape == "Круг")
            {
                graphics.FillEllipse(brush, bounds);
            }
            else
            {
                using var rounded = RoundedRectangle(bounds, radius);
                graphics.FillPath(brush, rounded);
            }
        }

        var temporaryPath = path + ".tmp";
        bitmap.Save(temporaryPath, ImageFormat.Png);
        File.Move(temporaryPath, path, true);
        return path;
    }

    private static GraphicsPath RoundedRectangle(RectangleF bounds, float radius)
    {
        var path = new GraphicsPath();
        if (radius <= 0.01f)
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
}
