using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using TimStreamTools.Models;
using TimStreamTools.Services;

namespace TimStreamTools;

public sealed class CameraDesignerWindow : Window
{
    public CameraDesignerView View { get; } = new();
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd,int attr,ref int value,int size);
    public CameraDesignerWindow()
    {
        Title="Tim Stream Tools — Камера OBS";
        Width=1220; Height=820; MinWidth=1040; MinHeight=700;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        SetResourceReference(IconProperty,"StudioWindowIcon");
        Content=View;
        SourceInitialized+=(_,_)=>{int dark=1;DwmSetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(this).Handle,20,ref dark,4);};
        Closed+=(_,_)=>View.Dispose();
    }
}

public partial class CameraDesignerView : UserControl, IDisposable
{
    private const string PreferredCameraFallback = "ВЕБЬка Broadcast";
    private readonly ObsCameraService _obs = new();
    private readonly DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly DispatcherTimer _colorApplyTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private bool _loading = true;
    private bool _previewRefreshing;
    private bool _colorApplying;
    private bool _colorApplyPending;
    private bool _closed;
    private bool _initializedInventory;
    private CameraDesignOptions _design = new();
    private BitmapSource? _previewSource;
    private string? _loadedSceneName;
    private bool _sourceSupported;
    private IReadOnlyList<CinematicLutPreset> _lutPresets = [];
    public int CinematicLutPresetCount => _lutPresets.Count;
    public int VisibleObsFilterCount => FilterListBox.Items.Count;
    public int LivePreviewFrameCount { get; private set; }
    public string? SelectedCameraName => (SourceBox.SelectedItem as ObsCameraSource)?.Name;
    public void SelectPreviewSource(string namePart)
    {
        var match = SourceBox.Items.OfType<ObsCameraSource>()
            .FirstOrDefault(x => x.Name.Contains(namePart, StringComparison.CurrentCultureIgnoreCase));
        if (match is not null) SourceBox.SelectedItem = match;
    }

    public CameraDesignerView() : this(false) {}

    internal CameraDesignerView(bool layoutOnly)
    {
        InitializeComponent();
        UpdateHueSwatches();
        AddCategoryResetButtons();
        try
        {
            if(!layoutOnly) _lutPresets = CinematicLutService.EnsurePresets();
            LutPresetBox.ItemsSource = _lutPresets;
        }
        catch (Exception ex) { ActionStatus.Text = "Не удалось подготовить LUT: " + ex.GetBaseException().Message; }
        _loading = false;
        if(!layoutOnly) Loaded += async (_, _) =>
        {
            if(_initializedInventory || _closed) return;
            _initializedInventory=true;
            await RefreshInventoryAsync();
        };
        IsVisibleChanged+=(_,_)=>{
            if (IsVisible && _sourceSupported && !_closed) _previewTimer.Start();
            else _previewTimer.Stop();
        };
        _previewTimer.Tick += async (_, _) => await RefreshLivePreviewAsync();
        _colorApplyTimer.Tick += async (_, _) => { _colorApplyTimer.Stop(); await ApplyColorCorrectionAsync(); };
    }

    public void Dispose()
    {
        if(_closed) return;
        _closed=true; _previewTimer.Stop(); _colorApplyTimer.Stop(); _obs.Dispose();
    }

    private async Task RefreshInventoryAsync(string? selectName = null)
    {
        ClearLivePreview();
        SetBusy(true, "Подключаемся к OBS…");
        var inventory = await _obs.GetInventoryAsync();
        _loading = true;
        SourceBox.ItemsSource = inventory.Sources;
        DeviceBox.ItemsSource = inventory.Devices;
        if (DeviceBox.Items.Count > 0) DeviceBox.SelectedIndex = 0;
        _loading = false;
        if (!inventory.Connected)
        {
            ObsDot.Fill = Brushes.IndianRed;
            ObsStatus.Text = "OBS не подключён";
            SceneText.Text = "Запустите OBS и включите WebSocket-сервер";
            ActionStatus.Text = inventory.Error ?? "OBS недоступен";
            SetBusy(false);
            return;
        }
        ObsDot.Fill = new SolidColorBrush(Color.FromRgb(111, 208, 163));
        ObsStatus.Text = $"OBS подключён · {inventory.Sources.Count} камер";
        SceneText.Text = $"Текущая сцена: {inventory.SceneName}";
        AddCameraButton.IsEnabled = inventory.Devices.Count > 0;
        ActionStatus.Text = inventory.Sources.Count == 0 ? "В OBS пока нет источников камеры. Добавьте устройство слева." : "Выберите существующую камеру.";
        var preferredName = ReadPreferredCameraName();
        var selected = inventory.Sources.FirstOrDefault(x => x.Name == selectName)
            ?? inventory.Sources.FirstOrDefault(x => x.Name == preferredName)
            ?? inventory.Sources.FirstOrDefault(x => x.Name == PreferredCameraFallback)
            ?? inventory.Sources.FirstOrDefault(x => x.Active)
            ?? inventory.Sources.FirstOrDefault();
        if (selected is not null) SourceBox.SelectedItem = selected;
        SetBusy(false);
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshInventoryAsync((SourceBox.SelectedItem as ObsCameraSource)?.Name);

    private async void AddCamera_Click(object sender, RoutedEventArgs e)
    {
        ClearLivePreview();
        if (DeviceBox.SelectedItem is not ObsCameraDevice device) { ActionStatus.Text = "OBS не вернул список устройств камеры."; return; }
        SetBusy(true, "Добавляем камеру…");
        var result = await _obs.CreateCameraAsync(NewSourceName.Text, device);
        ActionStatus.Text = result.Message;
        SetBusy(false);
        if (result.Success) await RefreshInventoryAsync(result.SourceName);
    }

    private async void SourceBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || SourceBox.SelectedItem is not ObsCameraSource source) return;
        SavePreferredCameraName(source.Name);
        await LoadSourceAsync(source.Name);
    }

    private static string PreferencePath()
    {
        return Path.Combine(AppDataPaths.DataDirectory, "primary-camera.txt");
    }

    private static string? ReadPreferredCameraName()
    {
        try
        {
            var path = PreferencePath();
            return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8).Trim() : null;
        }
        catch { return null; }
    }

    private static void SavePreferredCameraName(string sourceName)
    {
        try
        {
            var path = PreferencePath();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, sourceName, Encoding.UTF8);
        }
        catch { }
    }

    private async Task LoadSourceAsync(string sourceName)
    {
        ClearLivePreview();
        _sourceSupported = false;
        _loadedSceneName = null;
        SetBusy(true, "Читаем настройки камеры…");
        var state = await _obs.GetStateAsync(sourceName, false);
        if (!state.Connected)
        {
            ActionStatus.Text = state.Error ?? "Не удалось прочитать камеру.";
            SetBusy(false);
            return;
        }
        _design = state.Design;
        _sourceSupported = true;
        _loadedSceneName = state.SceneName;
        WriteDesignToControls();
        PreviewTitle.Text = sourceName;
        SceneText.Text = $"Текущая сцена: {state.SceneName}";
        SetPreviewImage(null);
        LivePreviewStatus.Visibility = Visibility.Collapsed;
        PreviewSize.Text = $"{_design.SourceWidth:0} × {_design.SourceHeight:0} px · живая камера из OBS";
        UpdateLocalPreview();
        ApplyButton.IsEnabled = true;
        RecoverCameraButton.IsEnabled = true;
        ResetCameraButton.IsEnabled = true;
        ActionStatus.Text = "Настройки прочитаны из OBS · изменения применятся только по кнопке «Применить сейчас».";
        await RefreshFilterListAsync(sourceName, ObsCameraService.LutFilter);
        SetBusy(false);
        _previewTimer.Start();
        await RefreshLivePreviewAsync();
    }

    private void BuiltinCamera_Click(object sender, RoutedEventArgs e)
    {
    }

    private void WriteDesignToControls()
    {
        _loading = true;
        SelectShape(_design.Shape);
        CornerSlider.Value = _design.CornerRadius;
        CropHorizontalSlider.Value = _design.CropHorizontal;
        CropVerticalSlider.Value = _design.CropVertical;
        HorizontalFramingSlider.Value = _design.HorizontalFramingOffset;
        MirrorBox.IsChecked = _design.Mirror;
        PositionXBox.Text = _design.PositionX.ToString("0.##", CultureInfo.InvariantCulture);
        PositionYBox.Text = _design.PositionY.ToString("0.##", CultureInfo.InvariantCulture);
        ScaleSlider.Value = Math.Clamp(_design.ScalePercent, ScaleSlider.Minimum, ScaleSlider.Maximum);
        FrameBox.IsChecked = _design.FrameEnabled;
        FrameColorBox.Text = _design.FrameColor;
        FrameGradientBox.IsChecked = _design.FrameGradientEnabled;
        FrameGradientAnimatedBox.IsChecked = _design.FrameGradientAnimated;
        FrameGradientColorBox.Text = _design.FrameGradientColor;
        FrameSizeSlider.Value = _design.FrameSize;
        ShadowBox.IsChecked = _design.ShadowEnabled;
        ShadowColorBox.Text = _design.ShadowColor;
        ShadowSizeSlider.Value = _design.ShadowSize;
        ShadowDistanceSlider.Value = _design.ShadowDistance;
        TemperatureSlider.Value = _design.Temperature;
        HueSlider.Value = _design.Hue;
        BrightnessSlider.Value = _design.Brightness;
        ContrastSlider.Value = _design.Contrast;
        SaturationSlider.Value = _design.Saturation;
        GammaSlider.Value = _design.Gamma;
        LutPathBox.Text = _design.LutPath;
        LutAmountSlider.Value = Math.Clamp(_design.LutAmount, 0, 100);
        LutPresetBox.SelectedItem = _lutPresets.FirstOrDefault(x => string.Equals(x.Path, _design.LutPath, StringComparison.OrdinalIgnoreCase));
        _loading = false;
    }

    private async void ReloadPreview_Click(object sender, RoutedEventArgs e)
    {
        if (SourceBox.SelectedItem is ObsCameraSource source) await LoadSourceAsync(source.Name);
    }

    private async Task RefreshLivePreviewAsync()
    {
        if (_closed || _previewRefreshing || !_sourceSupported || SourceBox.SelectedItem is not ObsCameraSource source || !IsVisible) return;
        _previewRefreshing = true;
        try
        {
            var image = await _obs.GetScreenshotAsync(source.Name);
            if (_closed || SourceBox.SelectedItem is not ObsCameraSource selected || !string.Equals(selected.Name, source.Name, StringComparison.Ordinal)) return;
            if (!string.IsNullOrWhiteSpace(image))
            {
                SetPreviewImage(image);
                LivePreviewFrameCount++;
                LivePreviewStatus.Foreground = new SolidColorBrush(Color.FromRgb(111, 208, 163));
                LivePreviewStatus.Visibility = Visibility.Visible;
                LivePreviewStatus.Text = $"  ● ЖИВОЙ · кадр {LivePreviewFrameCount}";
            }
            else if (!string.IsNullOrWhiteSpace(_obs.LastScreenshotError))
            {
                LivePreviewStatus.Foreground = Brushes.Orange;
                LivePreviewStatus.Visibility = Visibility.Visible;
                LivePreviewStatus.Text = "  ● переподключение…";
                ActionStatus.Text = "Живая камера: " + _obs.LastScreenshotError;
            }
        }
        finally { _previewRefreshing = false; }
    }

    private void ClearLivePreview()
    {
        _previewTimer.Stop();
        LivePreviewFrameCount = 0;
        LivePreviewStatus.Visibility = Visibility.Collapsed;
        PreviewPlaceholderText.Text = "Здесь появится живая камера из OBS";
        SetPreviewImage(null);
    }

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        ClearLivePreview();
        if (SourceBox.SelectedItem is not ObsCameraSource source) return;
        ReadControls();
        SetBusy(true, "Применяем в OBS…");
        var result = await _obs.ApplyAsync(source.Name, _design.Copy(), _loadedSceneName);
        ActionStatus.Text = result.Success ? "Готово · " + result.Message : "Ошибка · " + result.Message;
        SetBusy(false);
        if (result.Success)
        {
            _previewTimer.Start();
            await RefreshFilterListAsync(source.Name, ObsCameraService.ShapeFilter);
            await RefreshLivePreviewAsync();
        }
        else
        {
            _previewTimer.Start();
            await RefreshLivePreviewAsync();
        }
    }

    private async void ResetCamera_Click(object sender, RoutedEventArgs e)
    {
        ClearLivePreview();
        if (SourceBox.SelectedItem is not ObsCameraSource source) return;
        _design = CameraDesignDefaults.AppearanceOnly(_design);
        WriteDesignToControls();
        UpdateLocalPreview();
        SetBusy(true, "Возвращаем оформление камеры по умолчанию…");
        var result = await _obs.ApplyAppearanceAsync(source.Name, _design, _loadedSceneName);
        ActionStatus.Text = result.Success ? "Готово · оформление сброшено, положение и размер сохранены." : "Ошибка · " + result.Message;
        SetBusy(false);
        if (result.Success) await LoadSourceAsync(source.Name);
        else
        {
            _previewTimer.Start();
            await RefreshLivePreviewAsync();
        }
    }

    private async void RecoverCamera_Click(object sender, RoutedEventArgs e)
    {
        if (SourceBox.SelectedItem is not ObsCameraSource source) return;
        SetBusy(true, "Возвращаем полный кадр камеры…");
        var result = await _obs.RestoreVisibleCropAsync(source.Name, _loadedSceneName);
        ActionStatus.Text = result.Success ? "Готово · " + result.Message : "Ошибка · " + result.Message;
        SetBusy(false);
        if (result.Success) await LoadSourceAsync(source.Name);
    }

    private void ReadControls()
    {
        _design.Shape = (ShapeBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Прямоугольник 16:9";
        _design.CornerRadius = CornerSlider.Value;
        _design.CropHorizontal = CropHorizontalSlider.Value;
        _design.CropVertical = CropVerticalSlider.Value;
        _design.HorizontalFramingOffset = HorizontalFramingSlider.Value;
        _design.Mirror = MirrorBox.IsChecked == true;
        _design.PositionX = Parse(PositionXBox.Text, _design.PositionX);
        _design.PositionY = Parse(PositionYBox.Text, _design.PositionY);
        _design.ScalePercent = ScaleSlider.Value;
        _design.FrameEnabled = FrameBox.IsChecked == true;
        _design.FrameColor = FrameColorBox.Text;
        _design.FrameGradientEnabled = FrameGradientBox.IsChecked == true;
        _design.FrameGradientAnimated = FrameGradientAnimatedBox.IsChecked == true;
        _design.FrameGradientColor = FrameGradientColorBox.Text;
        _design.FrameSize = FrameSizeSlider.Value;
        _design.ShadowEnabled = ShadowBox.IsChecked == true;
        _design.ShadowColor = ShadowColorBox.Text;
        _design.ShadowSize = ShadowSizeSlider.Value;
        _design.ShadowDistance = ShadowDistanceSlider.Value;
        _design.Temperature = TemperatureSlider.Value;
        _design.Hue = HueSlider.Value;
        _design.Brightness = BrightnessSlider.Value;
        _design.Contrast = ContrastSlider.Value;
        _design.Saturation = SaturationSlider.Value;
        _design.Gamma = GammaSlider.Value;
        _design.LutPath = LutPathBox.Text;
        _design.LutAmount = LutAmountSlider.Value;
    }

    private void DesignChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        ReadControls();
        UpdateLocalPreview();
        ActionStatus.Text = "Изменения только в предпросмотре · нажмите «Применить сейчас», чтобы отправить их в OBS.";
    }

    private void DesignChanged(object sender, TextChangedEventArgs e) => DesignChanged(sender, new RoutedEventArgs());

    private async void SoftColorPreset_Click(object sender, RoutedEventArgs e)
    {
        SetColorCorrection(3, 0, 0, 3, 3, 0);
        _colorApplyPending = true;
        await ApplyColorCorrectionAsync("Деликатная цветокоррекция применена сразу.");
    }

    private async void ResetColorCorrection_Click(object sender, RoutedEventArgs e)
    {
        SetColorCorrection(0, 0, 0, 0, 0, 0);
        _colorApplyPending = true;
        await ApplyColorCorrectionAsync("Цветокоррекция камеры сброшена.");
    }

    private void SetColorCorrection(double temperature, double hue, double brightness, double contrast, double saturation, double gamma)
    {
        _loading = true;
        TemperatureSlider.Value = temperature;
        HueSlider.Value = hue;
        UpdateHueSwatches();
        BrightnessSlider.Value = brightness;
        ContrastSlider.Value = contrast;
        SaturationSlider.Value = saturation;
        GammaSlider.Value = gamma;
        _loading = false;
        ReadControls();
        UpdateLocalPreview();
    }

    private void ColorCorrectionChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        UpdateHueSwatches();
        if (_loading) return;
        ReadControls();
        UpdateLocalPreview();
        _colorApplyPending = true;
        _colorApplyTimer.Stop();
        _colorApplyTimer.Start();
        ActionStatus.Text = "Применяем цветокоррекцию к OBS…";
    }

    private void UpdateHueSwatches()
    {
        if (HueReferenceSwatches is null || HueSlider is null) return;
        HueReferenceSwatches.Children.Clear();
        foreach (var shifted in new[] { false, true })
        foreach (var original in HueShiftPreview.ReferenceColors)
        {
            var color = shifted ? HueShiftPreview.Adjust(original, HueSlider.Value, SaturationSlider?.Value ?? 0) : original;
            HueReferenceSwatches.Children.Add(new Border
            {
                Height = 13, Margin = new Thickness(1, 2, 1, 2), CornerRadius = new CornerRadius(3),
                Background = new SolidColorBrush(color),
                ToolTip = $"#{original.R:X2}{original.G:X2}{original.B:X2} → #{color.R:X2}{color.G:X2}{color.B:X2}"
            });
        }
    }

    private void SliderValueBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading || sender is not TextBox box || box.Tag is not string sliderName || FindName(sliderName) is not Slider slider) return;
        if (!double.TryParse(box.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) return;
        slider.Value = Math.Clamp(value, slider.Minimum, slider.Maximum);
    }

    internal static void CheckColorParameterResets(string directory)
    {
        // Never show the window: Loaded connects to OBS. This check is local only.
        var window = new CameraDesignerView();
        var buttons = LogicalNodes<Button>(window).Where(button => button.Tag is string tag && tag.StartsWith("category:")).ToArray();
        if (buttons.Length != 6) throw new InvalidOperationException("Expected six category reset buttons");
        window.ShapeBox.SelectedIndex = 3; window.CropHorizontalSlider.Value = 18;
        window.PositionXBox.Text = "123"; window.FrameBox.IsChecked = true; window.HueSlider.Value = 30;
        buttons.Single(button => Equals(button.Tag, "category:Framing")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (window.ShapeBox.SelectedIndex != 4 || window.CropHorizontalSlider.Value != 0 || window.PositionXBox.Text != "123" || window.FrameBox.IsChecked != true || window.HueSlider.Value != 30)
            throw new InvalidOperationException("Framing reset changed another category");
        buttons.Single(button => Equals(button.Tag, "category:Placement")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (window.PositionXBox.Text != "0" || window.FrameBox.IsChecked != true || window.HueSlider.Value != 30)
            throw new InvalidOperationException("Placement reset changed another category");
        window._colorApplyTimer.Stop(); window._previewTimer.Stop(); window._loading = true;
        var panel = (FrameworkElement)((Expander)((FrameworkElement)window.HueSlider.Parent).Parent).Parent;
        ((ScrollViewer)panel.Parent).Content = null;
        foreach (var expander in LogicalNodes<Expander>(panel)) expander.IsExpanded = true;
        var surface = new Border { Background = new SolidColorBrush(Color.FromRgb(25, 27, 33)), Padding = new Thickness(18), Child = panel, Width = 370 };
        System.Windows.Documents.TextElement.SetForeground(surface, Brushes.White);
        surface.Measure(new Size(370, double.PositiveInfinity));
        surface.Arrange(new Rect(new Point(), surface.DesiredSize)); surface.UpdateLayout();
        var image = new RenderTargetBitmap(370, (int)Math.Ceiling(surface.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        image.Render(surface);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
        Directory.CreateDirectory(directory);
        using (var stream = File.Create(Path.Combine(directory, "color-resets.png"))) encoder.Save(stream);
        File.WriteAllText(Path.Combine(directory, "result.txt"), "PASS: six category buttons; framing and placement reset independently; offline panel rendered.");
        window.Dispose();
    }

    private async Task ApplyColorCorrectionAsync(string? successText = null)
    {
        if (_colorApplying || SourceBox.SelectedItem is not ObsCameraSource source) return;
        _colorApplying = true;
        _previewTimer.Stop();
        try
        {
            do
            {
                _colorApplyPending = false;
                ReadControls();
                var result = await _obs.ApplyColorCorrectionAsync(
                    source.Name,
                    _design.Temperature,
                    _design.Hue,
                    _design.Brightness,
                    _design.Contrast,
                    _design.Saturation,
                    _design.Gamma);
                ActionStatus.Text = result.Success
                    ? successText ?? "Цветокоррекция применена к OBS."
                    : "Ошибка цветокоррекции · " + result.Message;
                if (result.Success) await RefreshFilterListAsync(source.Name, ObsCameraService.ColorFilter);
            }
            while (_colorApplyPending && !_closed);
        }
        finally
        {
            _colorApplying = false;
            if (!_closed && _sourceSupported) _previewTimer.Start();
        }
    }

    private void UpdateLocalPreview()
    {
        if (!IsLoaded) return;
        var shape = _design.Shape;
        FramingPanel.Visibility = shape is "Вертикально 9:16" or "Квадрат 1:1" or "Круг"
            ? Visibility.Visible
            : Visibility.Collapsed;
        var width = 640d; var height = 360d;
        if (shape == "Вертикально 9:16") { width = 260; height = 462; }
        else if (shape is "Квадрат 1:1" or "Круг") { width = 430; height = 430; }
        PreviewViewport.Width = width;
        PreviewViewport.Height = height;
        var radius = shape == "Круг" ? Math.Min(width, height) / 2 : Math.Min(width, height) * _design.CornerRadius / 100;
        PreviewGlow.CornerRadius = new CornerRadius(radius);
        PreviewGlow.BorderThickness = _design.FrameEnabled ? new Thickness(Math.Max(1, _design.FrameSize)) : new Thickness(0);
        if (_design.FrameGradientEnabled)
        {
            var first = ParseColor(_design.FrameColor, Color.FromRgb(255, 145, 71));
            var second = ParseColor(_design.FrameGradientColor, Color.FromRgb(122, 60, 255));
            var gradient = new LinearGradientBrush
            {
                StartPoint = new Point(0, .5),
                EndPoint = new Point(1, .5),
                SpreadMethod = GradientSpreadMethod.Repeat
            };
            gradient.GradientStops.Add(new GradientStop(first, 0));
            gradient.GradientStops.Add(new GradientStop(second, .5));
            gradient.GradientStops.Add(new GradientStop(first, 1));
            if (_design.FrameGradientAnimated)
            {
                var duration = new Duration(TimeSpan.FromSeconds(3));
                gradient.BeginAnimation(LinearGradientBrush.StartPointProperty,
                    new PointAnimation(new Point(-1, .5), new Point(0, .5), duration) { RepeatBehavior = RepeatBehavior.Forever });
                gradient.BeginAnimation(LinearGradientBrush.EndPointProperty,
                    new PointAnimation(new Point(0, .5), new Point(1, .5), duration) { RepeatBehavior = RepeatBehavior.Forever });
            }
            PreviewGlow.BorderBrush = gradient;
        }
        else
            PreviewGlow.BorderBrush = Brush(_design.FrameColor, Color.FromRgb(255, 145, 71));
        PreviewGlow.Effect = _design.ShadowEnabled ? new DropShadowEffect { Color = ParseColor(_design.ShadowColor, Colors.Black), BlurRadius = _design.ShadowSize, ShadowDepth = _design.ShadowDistance, Direction = 315, Opacity = .85 } : null;
        // Content zoom is rendered by the cropped image. The outer frame stays
        // fixed, matching the compensated transform sent to OBS.
        PreviewGlow.RenderTransform = Transform.Identity;
        CameraPreview.ClearValue(FrameworkElement.WidthProperty);
        CameraPreview.ClearValue(FrameworkElement.HeightProperty);
        // The cropped bitmap must keep its aspect ratio. Stretch.Fill makes a
        // narrow crop look like a horizontally stretched full frame, which does
        // not match how OBS renders a cropped scene item.
        CameraPreview.Stretch = Stretch.Uniform;
        CameraPreview.RenderTransform = new ScaleTransform(_design.Mirror ? -1 : 1, 1);
        UpdatePreviewCrop();
        UpdateClip();
    }

    private void PreviewViewport_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateClip();

    private void UpdateClip()
    {
        if (PreviewViewport.ActualWidth <= 0 || PreviewViewport.ActualHeight <= 0) return;
        if (_design.Shape == "Круг") PreviewViewport.Clip = new EllipseGeometry(new Point(PreviewViewport.ActualWidth / 2, PreviewViewport.ActualHeight / 2), PreviewViewport.ActualWidth / 2, PreviewViewport.ActualHeight / 2);
        else PreviewViewport.Clip = new RectangleGeometry(new Rect(0, 0, PreviewViewport.ActualWidth, PreviewViewport.ActualHeight), PreviewGlow.CornerRadius.TopLeft, PreviewGlow.CornerRadius.TopLeft);
    }

    private void SetPreviewImage(string? dataUrl)
    {
        if (string.IsNullOrWhiteSpace(dataUrl) || !dataUrl.Contains(','))
        {
            _previewSource = null;
            CameraPreview.Source = null;
            PreviewPlaceholder.Visibility = Visibility.Visible;
            return;
        }
        try
        {
            var bytes = Convert.FromBase64String(dataUrl[(dataUrl.IndexOf(',') + 1)..]);
            var image = new BitmapImage();
            using var stream = new MemoryStream(bytes);
            image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.StreamSource = stream; image.EndInit(); image.Freeze();
            _previewSource = image;
            UpdatePreviewCrop();
            PreviewPlaceholder.Visibility = Visibility.Collapsed;
        }
        catch { _previewSource = null; CameraPreview.Source = null; PreviewPlaceholder.Visibility = Visibility.Visible; }
    }

    private void UpdatePreviewCrop()
    {
        if (_previewSource is null) return;
        var previewDesign = _design.Copy();
        previewDesign.SourceWidth = _previewSource.PixelWidth;
        previewDesign.SourceHeight = _previewSource.PixelHeight;
        var crop = CameraCropCalculator.CalculateWithContentZoom(previewDesign);
        var outerCrop = CameraCropCalculator.Calculate(previewDesign);
        var baseDesign = previewDesign.Copy();
        baseDesign.CropHorizontal = 0;
        baseDesign.CropVertical = 0;
        var baseCrop = CameraCropCalculator.Calculate(baseDesign);
        var x = Math.Clamp(crop.Left, 0, _previewSource.PixelWidth - 1);
        var y = Math.Clamp(crop.Top, 0, _previewSource.PixelHeight - 1);
        var right = Math.Clamp(crop.Right, 0, _previewSource.PixelWidth - x - 1);
        var bottom = Math.Clamp(crop.Bottom, 0, _previewSource.PixelHeight - y - 1);
        var visibleWidth = Math.Max(1, _previewSource.PixelWidth - x - right);
        var visibleHeight = Math.Max(1, _previewSource.PixelHeight - y - bottom);
        var cropped = new CroppedBitmap(_previewSource, new Int32Rect(
            x,
            y,
            visibleWidth,
            visibleHeight));
        cropped.Freeze();
        CameraPreview.Source = cropped;
        var outerVisibleWidth = Math.Max(1, _previewSource.PixelWidth - outerCrop.Left - outerCrop.Right);
        var outerVisibleHeight = Math.Max(1, _previewSource.PixelHeight - outerCrop.Top - outerCrop.Bottom);
        var baseVisibleWidth = Math.Max(1, _previewSource.PixelWidth - baseCrop.Left - baseCrop.Right);
        var baseVisibleHeight = Math.Max(1, _previewSource.PixelHeight - baseCrop.Top - baseCrop.Bottom);
        var viewportWidth = Math.Max(1, PreviewViewport.Width);
        var viewportHeight = Math.Max(1, PreviewViewport.Height);
        CameraPreview.Width = viewportWidth * outerVisibleWidth / baseVisibleWidth;
        CameraPreview.Height = viewportHeight * outerVisibleHeight / baseVisibleHeight;
        CameraPreview.HorizontalAlignment = HorizontalAlignment.Left;
        CameraPreview.VerticalAlignment = VerticalAlignment.Top;
        CameraPreview.Margin = new Thickness(
            viewportWidth * Math.Max(0, outerCrop.Left - baseCrop.Left) / baseVisibleWidth,
            viewportHeight * Math.Max(0, outerCrop.Top - baseCrop.Top) / baseVisibleHeight,
            0,
            0);
        CameraPreview.Stretch = Stretch.Fill;
    }

    private void ChooseLut_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Выберите LUT для OBS", Filter = "PNG LUT (*.png)|*.png|Все файлы (*.*)|*.*" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) { _loading = true; LutPresetBox.SelectedItem = null; _loading = false; LutPathBox.Text = dialog.FileName; _design.LutPath = dialog.FileName; DesignChanged(sender, e); }
    }

    private void LutPreset_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || LutPresetBox.SelectedItem is not CinematicLutPreset preset) return;
        LutPathBox.Text = preset.Path;
        _design.LutPath = preset.Path;
        _design.LutAmount = LutAmountSlider.Value;
        DesignChanged(sender, e);
    }

    private void ClearLut_Click(object sender, RoutedEventArgs e) { _loading = true; LutPresetBox.SelectedItem = null; _loading = false; LutPathBox.Text = ""; _design.LutPath = ""; DesignChanged(sender, e); }

    private void LutAmount_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        DesignChanged(sender, e);
    }

    private async Task RefreshFilterListAsync(string sourceName, string? selectName = null)
    {
        var inventory = await _obs.GetFiltersAsync(sourceName);
        if (!inventory.Success)
        {
            ActionStatus.Text = "Не удалось прочитать фильтры OBS: " + inventory.Error;
            return;
        }
        FilterListBox.ItemsSource = inventory.Filters;
        _originalFilterOrders.TryAdd(sourceName, inventory.Filters.OrderBy(filter => filter.Index).Select(filter => filter.Name).ToArray());
        FilterListBox.SelectedItem = inventory.Filters.FirstOrDefault(x => x.Name == selectName) ?? inventory.Filters.FirstOrDefault();
    }

    private async Task MoveSelectedFilterAsync(int direction)
    {
        if (SourceBox.SelectedItem is not ObsCameraSource source || FilterListBox.SelectedItem is not ObsFilterInfo filter) return;
        SetBusy(true, "Перемещаем фильтр в OBS…");
        var result = await _obs.MoveFilterAsync(source.Name, filter.Name, direction);
        ActionStatus.Text = result.Success ? result.Message : "Ошибка · " + result.Message;
        await RefreshFilterListAsync(source.Name, filter.Name);
        SetBusy(false);
    }

    private async void MoveFilterUp_Click(object sender, RoutedEventArgs e) => await MoveSelectedFilterAsync(-1);
    private async void MoveFilterDown_Click(object sender, RoutedEventArgs e) => await MoveSelectedFilterAsync(1);
    private async void RefreshFilters_Click(object sender, RoutedEventArgs e)
    {
        if (SourceBox.SelectedItem is ObsCameraSource source) await RefreshFilterListAsync(source.Name, (FilterListBox.SelectedItem as ObsFilterInfo)?.Name);
    }
    private void FrameColor_Click(object sender, RoutedEventArgs e) => PickColor(FrameColorBox);
    private void FrameGradientColor_Click(object sender, RoutedEventArgs e) => PickColor(FrameGradientColorBox);
    private void ShadowColor_Click(object sender, RoutedEventArgs e) => PickColor(ShadowColorBox);

    private void PickColor(TextBox target)
    {
        var dialog = new ColorWheelDialog(target.Text) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) target.Text = dialog.SelectedHex;
    }

    private void SelectShape(string value)
    {
        ShapeBox.SelectedItem = ShapeBox.Items.Cast<ComboBoxItem>().FirstOrDefault(x => x.Content?.ToString() == value) ?? ShapeBox.Items[0];
    }

    private void SetBusy(bool busy, string? text = null)
    {
        if (!string.IsNullOrWhiteSpace(text)) ActionStatus.Text = text;
        ApplyButton.IsEnabled = !busy && _sourceSupported && SourceBox.SelectedItem is ObsCameraSource;
        RecoverCameraButton.IsEnabled = !busy && _sourceSupported && SourceBox.SelectedItem is ObsCameraSource;
        ResetCameraButton.IsEnabled = !busy && _sourceSupported && SourceBox.SelectedItem is ObsCameraSource;
        PreviewRefreshButton.IsEnabled = !busy && _sourceSupported && SourceBox.SelectedItem is ObsCameraSource;
        AddCameraButton.IsEnabled = !busy && DeviceBox.Items.Count > 0;
    }

    private static double Parse(string text, double fallback) => double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : fallback;
    private static Color ParseColor(string text, Color fallback) { try { return (Color)ColorConverter.ConvertFromString(text); } catch { return fallback; } }
    private static Brush Brush(string text, Color fallback) => new SolidColorBrush(ParseColor(text, fallback));

    public async Task SaveScreenshotAsync(string path)
    {
        await Dispatcher.InvokeAsync(() =>
        {
            InvalidateVisual();
            UpdateLayout();
            var dpi = VisualTreeHelper.GetDpi(this);
            var width = Math.Max(1, (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX));
            var height = Math.Max(1, (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY));
            var bitmap = new RenderTargetBitmap(width, height, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
            bitmap.Render(this);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(path);
            encoder.Save(stream);
        });
    }
}
