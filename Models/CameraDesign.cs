namespace TimStreamTools.Models;

public sealed record ObsCameraSource(string Name, string Kind, bool Active = false)
{
    public override string ToString() => Name;
}

public sealed record ObsCameraDevice(string Name, string Id)
{
    public override string ToString() => Name;
}

public sealed record ObsFilterInfo(string Name, string Kind, int Index)
{
    public override string ToString() => Name;
}

public sealed record ObsFilterInventory(bool Success, IReadOnlyList<ObsFilterInfo> Filters, string? Error = null);

public sealed record ObsCameraInventory(
    bool Connected,
    string SceneName,
    IReadOnlyList<ObsCameraSource> Sources,
    IReadOnlyList<ObsCameraDevice> Devices,
    string? Error = null);

public sealed class CameraDesignOptions
{
    public string Shape { get; set; } = "Прямоугольник 16:9";
    public double CornerRadius { get; set; } = 12;
    public double CropHorizontal { get; set; }
    public double CropVertical { get; set; }
    public double HorizontalFramingOffset { get; set; }
    public bool Mirror { get; set; }
    public double PositionX { get; set; }
    public double PositionY { get; set; }
    public double ScalePercent { get; set; }
    public double SceneScaleX { get; set; } = 1;
    public double SceneScaleY { get; set; } = 1;
    public bool FrameEnabled { get; set; }
    public string FrameColor { get; set; } = "#FF9147";
    public bool FrameGradientEnabled { get; set; }
    public bool FrameGradientAnimated { get; set; }
    public string FrameGradientColor { get; set; } = "#7A3CFF";
    public double FrameSize { get; set; } = 8;
    public bool ShadowEnabled { get; set; }
    public double ShadowSize { get; set; } = 16;
    public double ShadowDistance { get; set; } = 8;
    public string ShadowColor { get; set; } = "#000000";
    public double Temperature { get; set; }
    public double Hue { get; set; }
    public double Brightness { get; set; }
    public double Contrast { get; set; }
    public double Saturation { get; set; }
    public double Gamma { get; set; }
    public string LutPath { get; set; } = "";
    public double LutAmount { get; set; } = 100;
    public double SourceWidth { get; set; } = 1920;
    public double SourceHeight { get; set; } = 1080;

    public CameraDesignOptions Copy() => (CameraDesignOptions)MemberwiseClone();
}

public readonly record struct CameraCrop(int Left, int Right, int Top, int Bottom);

public static class CameraCropCalculator
{
    public static CameraCrop Calculate(CameraDesignOptions design)
    {
        var width = Math.Max(2, design.SourceWidth);
        var height = Math.Max(2, design.SourceHeight);
        var target = design.Shape switch
        {
            "Вертикально 9:16" => 9d / 16,
            "Квадрат 1:1" or "Круг" => 1d,
            "Полный кадр" => width / height,
            _ => 16d / 9
        };
        var left = 0d;
        var right = 0d;
        var top = 0d;
        var bottom = 0d;
        var current = width / height;
        if (current > target)
        {
            var totalExtra = width - height * target;
            var offset = design.Shape is "Вертикально 9:16" or "Квадрат 1:1" or "Круг"
                ? Math.Clamp(design.HorizontalFramingOffset, -100, 100)
                : 0;
            var leftShare = (offset + 100) / 200;
            left += totalExtra * leftShare;
            right += totalExtra * (1 - leftShare);
        }
        else if (current < target)
        {
            var extra = (height - width / target) / 2;
            top += extra;
            bottom += extra;
        }
        var baseVisibleWidth = Math.Max(2, width - left - right);
        var baseVisibleHeight = Math.Max(2, height - top - bottom);
        var additionalHorizontal = baseVisibleWidth * Math.Clamp(design.CropHorizontal, 0, 90) / 100;
        var additionalVertical = baseVisibleHeight * Math.Clamp(design.CropVertical, 0, 90) / 100;
        left += additionalHorizontal / 2;
        right += additionalHorizontal / 2;
        top += additionalVertical / 2;
        bottom += additionalVertical / 2;
        return new CameraCrop(
            (int)Math.Round(left),
            (int)Math.Round(right),
            (int)Math.Round(top),
            (int)Math.Round(bottom));
    }

    public static CameraCrop CalculateWithContentZoom(CameraDesignOptions design)
    {
        var baseCrop = Calculate(design);
        var width = Math.Max(2, design.SourceWidth);
        var height = Math.Max(2, design.SourceHeight);
        var visibleWidth = Math.Max(2, width - baseCrop.Left - baseCrop.Right);
        var visibleHeight = Math.Max(2, height - baseCrop.Top - baseCrop.Bottom);
        var zoom = 1 + Math.Clamp(design.ScalePercent, 0, 250) / 100d;
        var horizontalZoomCrop = Math.Max(0, visibleWidth - visibleWidth / zoom) / 2;
        var verticalZoomCrop = Math.Max(0, visibleHeight - visibleHeight / zoom) / 2;
        return new CameraCrop(
            (int)Math.Round(baseCrop.Left + horizontalZoomCrop),
            (int)Math.Round(baseCrop.Right + horizontalZoomCrop),
            (int)Math.Round(baseCrop.Top + verticalZoomCrop),
            (int)Math.Round(baseCrop.Bottom + verticalZoomCrop));
    }
}

public static class CameraDesignDefaults
{
    public static CameraDesignOptions Category(CameraDesignOptions current, string category)
    {
        var result = current.Copy();
        var defaults = new CameraDesignOptions();
        switch (category)
        {
            case "Framing":
                result.Shape = "Полный кадр"; result.CornerRadius = 0;
                result.CropHorizontal = 0; result.CropVertical = 0; result.HorizontalFramingOffset = 0;
                break;
            case "Placement":
                result.PositionX = 0; result.PositionY = 0; result.ScalePercent = 0;
                break;
            case "FrameShadow":
                result.FrameEnabled = false; result.FrameColor = defaults.FrameColor;
                result.FrameGradientEnabled = false; result.FrameGradientAnimated = false;
                result.FrameGradientColor = defaults.FrameGradientColor; result.FrameSize = defaults.FrameSize;
                result.ShadowEnabled = false; result.ShadowColor = defaults.ShadowColor;
                result.ShadowSize = defaults.ShadowSize; result.ShadowDistance = defaults.ShadowDistance;
                break;
            case "Color":
                result.Temperature = 0; result.Hue = 0; result.Brightness = 0;
                result.Contrast = 0; result.Saturation = 0; result.Gamma = 0;
                break;
            case "Lut": result.LutPath = ""; result.LutAmount = 100; break;
            default: throw new ArgumentException("Unknown camera category", nameof(category));
        }
        return result;
    }

    public static CameraDesignOptions AppearanceOnly(CameraDesignOptions current) => new()
    {
        Shape = "Полный кадр",
        CornerRadius = 0,
        CropHorizontal = current.CropHorizontal,
        CropVertical = current.CropVertical,
        HorizontalFramingOffset = current.HorizontalFramingOffset,
        Mirror = current.Mirror,
        PositionX = current.PositionX,
        PositionY = current.PositionY,
        ScalePercent = current.ScalePercent,
        SceneScaleX = current.SceneScaleX,
        SceneScaleY = current.SceneScaleY,
        SourceWidth = current.SourceWidth,
        SourceHeight = current.SourceHeight,
        LutAmount = 100
    };
}

public static class CameraFilterOrder
{
    // Restore known filters in their existing slots; newly added filters keep their slots.
    public static IReadOnlyList<string> Restore(IReadOnlyList<string> current, IReadOnlyList<string> original)
    {
        var available = current.ToHashSet(StringComparer.Ordinal);
        var known = original.Where(available.Contains).Distinct(StringComparer.Ordinal).ToArray();
        var knownSet = known.ToHashSet(StringComparer.Ordinal);
        var index = 0;
        return current.Select(name => knownSet.Contains(name) ? known[index++] : name).ToArray();
    }
}

public sealed record ObsCameraState(
    bool Connected,
    string SceneName,
    CameraDesignOptions Design,
    string? ScreenshotDataUrl = null,
    string? Error = null);

public sealed record ObsCameraResult(bool Success, string Message, string? SourceName = null);

public sealed record ObsCameraPreviewResult(bool Success, string? DataUrl, string Message);
