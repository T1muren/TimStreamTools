using System.Text.RegularExpressions;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace TimStreamTools;

public sealed class ColorWheelDialog : Window
{
    private const int WheelSize = 250;
    private readonly Image _wheel = new();
    private readonly Canvas _overlay = new();
    private readonly Ellipse _marker = new() { Width = 16, Height = 16, Stroke = Brushes.White, StrokeThickness = 3, Fill = Brushes.Transparent };
    private readonly Slider _brightness = new() { Minimum = 0.08, Maximum = 1 };
    private readonly TextBox _hex = new() { MaxLength = 7, FontSize = 17 };
    private readonly Border _preview = new() { Width = 50, CornerRadius = new CornerRadius(7), Margin = new Thickness(0, 0, 10, 0) };
    private double _hue, _saturation, _value = 1;
    private bool _syncing;

    public string SelectedHex => _hex.Text.ToUpperInvariant();

    public ColorWheelDialog(string initial)
    {
        Title = "Цветовой круг";
        Width = 390;
        Height = 570;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(20, 22, 28));
        Foreground = Brushes.White;

        if (!TryParse(initial, out var color)) color = Color.FromRgb(255, 116, 23);
        RgbToHsv(color, out _hue, out _saturation, out _value);

        var root = new StackPanel { Margin = new Thickness(24) };
        root.Children.Add(new TextBlock { Text = "ВЫБЕРИТЕ ЦВЕТ", FontWeight = FontWeights.Bold, FontSize = 18, Margin = new Thickness(0, 0, 0, 14) });

        var wheelGrid = new Grid { Width = WheelSize, Height = WheelSize, HorizontalAlignment = HorizontalAlignment.Center };
        _wheel.Width = WheelSize; _wheel.Height = WheelSize;
        _wheel.MouseLeftButtonDown += WheelMouse;
        _wheel.MouseMove += WheelMouse;
        wheelGrid.Children.Add(_wheel);
        _overlay.Width = WheelSize; _overlay.Height = WheelSize; _overlay.IsHitTestVisible = false;
        _overlay.Children.Add(_marker);
        wheelGrid.Children.Add(_overlay);
        root.Children.Add(wheelGrid);

        root.Children.Add(new TextBlock { Text = "Яркость", Margin = new Thickness(0, 16, 0, 5), Foreground = new SolidColorBrush(Color.FromRgb(180, 183, 192)) });
        _brightness.Value = _value;
        _brightness.ValueChanged += (_, _) => { if (!_syncing) { _value = _brightness.Value; RefreshWheel(); UpdateHex(); } };
        root.Children.Add(_brightness);

        var colorRow = new Grid { Margin = new Thickness(0, 14, 0, 18) };
        colorRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
        colorRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        colorRow.Children.Add(_preview);
        Grid.SetColumn(_hex, 1); colorRow.Children.Add(_hex);
        _hex.TextChanged += (_, _) =>
        {
            if (_syncing || !TryParse(_hex.Text, out var parsed)) return;
            RgbToHsv(parsed, out _hue, out _saturation, out _value);
            _syncing = true; _brightness.Value = _value; _syncing = false;
            RefreshWheel(); UpdatePreview(parsed);
        };
        root.Children.Add(colorRow);

        var buttons = new Grid();
        buttons.ColumnDefinitions.Add(new ColumnDefinition());
        buttons.ColumnDefinitions.Add(new ColumnDefinition());
        var cancel = new Button { Content = "Отмена", Height = 42, Margin = new Thickness(0, 0, 6, 0), IsCancel = true };
        var ok = new Button { Content = "Выбрать цвет", Height = 42, Margin = new Thickness(6, 0, 0, 0), IsDefault = true, Background = new SolidColorBrush(Color.FromRgb(255, 116, 23)), Foreground = Brushes.White };
        ok.Click += (_, _) => { if (TryParse(_hex.Text, out _)) DialogResult = true; };
        buttons.Children.Add(cancel); Grid.SetColumn(ok, 1); buttons.Children.Add(ok); root.Children.Add(buttons);
        Content = root;

        RefreshWheel();
        UpdateHex();
    }

    private void WheelMouse(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        var p = e.GetPosition(_wheel);
        var dx = p.X - WheelSize / 2.0;
        var dy = p.Y - WheelSize / 2.0;
        var radius = WheelSize / 2.0;
        var distance = Math.Sqrt(dx * dx + dy * dy);
        if (distance > radius) return;
        _saturation = Math.Clamp(distance / radius, 0, 1);
        _hue = (Math.Atan2(dy, dx) * 180 / Math.PI + 360) % 360;
        UpdateMarker();
        UpdateHex();
    }

    private void RefreshWheel()
    {
        _wheel.Source = CreateWheelBitmap(WheelSize, _value);
        UpdateMarker();
    }

    private void UpdateMarker()
    {
        var angle = _hue * Math.PI / 180;
        var radius = _saturation * WheelSize / 2.0;
        Canvas.SetLeft(_marker, WheelSize / 2.0 + Math.Cos(angle) * radius - _marker.Width / 2);
        Canvas.SetTop(_marker, WheelSize / 2.0 + Math.Sin(angle) * radius - _marker.Height / 2);
    }

    private void UpdateHex()
    {
        var c = HsvToRgb(_hue, _saturation, _value);
        _syncing = true;
        _hex.Text = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        _syncing = false;
        UpdatePreview(c);
    }

    private void UpdatePreview(Color c) => _preview.Background = new SolidColorBrush(c);

    public static BitmapSource CreateWheelBitmap(int size, double value)
    {
        var pixels = new byte[size * size * 4];
        var center = (size - 1) / 2.0;
        var radius = size / 2.0;
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var dx = x - center; var dy = y - center;
            var sat = Math.Sqrt(dx * dx + dy * dy) / radius;
            var index = (y * size + x) * 4;
            if (sat > 1) continue;
            var hue = (Math.Atan2(dy, dx) * 180 / Math.PI + 360) % 360;
            var c = HsvToRgb(hue, sat, value);
            pixels[index] = c.B; pixels[index + 1] = c.G; pixels[index + 2] = c.R;
            pixels[index + 3] = (byte)Math.Clamp((1.04 - sat) * 255 / .04, 0, 255);
        }
        var bitmap = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, size * 4);
        bitmap.Freeze();
        return bitmap;
    }

    private static Color HsvToRgb(double hue, double saturation, double value)
    {
        var chroma = value * saturation;
        var part = hue / 60;
        var x = chroma * (1 - Math.Abs(part % 2 - 1));
        var (r, g, b) = part switch
        {
            < 1 => (chroma, x, 0d), < 2 => (x, chroma, 0d), < 3 => (0d, chroma, x),
            < 4 => (0d, x, chroma), < 5 => (x, 0d, chroma), _ => (chroma, 0d, x)
        };
        var m = value - chroma;
        return Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }

    private static void RgbToHsv(Color c, out double hue, out double saturation, out double value)
    {
        var r = c.R / 255d; var g = c.G / 255d; var b = c.B / 255d;
        var max = Math.Max(r, Math.Max(g, b)); var min = Math.Min(r, Math.Min(g, b)); var delta = max - min;
        hue = delta == 0 ? 0 : max == r ? 60 * (((g - b) / delta) % 6) : max == g ? 60 * ((b - r) / delta + 2) : 60 * ((r - g) / delta + 4);
        if (hue < 0) hue += 360;
        saturation = max == 0 ? 0 : delta / max; value = max;
    }

    private static bool TryParse(string value, out Color color)
    {
        color = default;
        if (!Regex.IsMatch(value ?? "", "^#[0-9a-fA-F]{6}$")) return false;
        color = (Color)ColorConverter.ConvertFromString(value)!;
        return true;
    }

    public void SaveScreenshot(string path)
    {
        UpdateLayout();
        var width = Math.Max(1, (int)Math.Ceiling(ActualWidth));
        var height = Math.Max(1, (int)Math.Ceiling(ActualHeight));
        var image = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        image.Render(this);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var output = File.Create(path);
        encoder.Save(output);
    }
}
