using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using TimStreamTools.Services;

namespace TimStreamTools;

internal sealed class UpdateNotesWindow : Window
{
    internal UpdateNotesWindow(string version, IReadOnlyList<string> notes)
    {
        Title = "Что нового";
        Width = 650;
        Height = 570;
        MinHeight = 430;
        MaxHeight = 760;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        FontFamily = new FontFamily("Segoe UI");

        SetResourceReference(IconProperty, "StudioWindowIcon");
        SetResourceReference(ForegroundProperty, "Ink");

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new Grid { Height = 78, Margin = new Thickness(8, 4, 8, 0), Cursor = Cursors.SizeAll };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        var badge = new Border
        {
            Width = 46, Height = 46, CornerRadius = new CornerRadius(12), Margin = new Thickness(18, 16, 15, 12),
            Background = ThemeBrush("Theme362216"),
            BorderBrush = ThemeBrush("Theme91552D"), BorderThickness = new Thickness(1)
        };
        var icon = new Image { Width = 38, Height = 38 };
        icon.SetResourceReference(Image.SourceProperty, "StudioWindowIcon");
        badge.Child = icon;
        header.Children.Add(badge);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = "Что нового", FontSize = 24, FontWeight = FontWeights.SemiBold });
        titles.Children.Add(new TextBlock { Text = "Tim Stream Tools · версия " + version, FontSize = 14, Margin = new Thickness(0, 4, 0, 0), Foreground = ThemeBrush("Muted") });
        Grid.SetColumn(titles, 1);
        header.Children.Add(titles);
        root.Children.Add(header);

        var list = new StackPanel { Margin = new Thickness(28, 8, 28, 20) };
        list.Children.Add(new TextBlock { Text = "Изменения, которые вы ещё не видели", FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = ThemeBrush("Fire"), Margin = new Thickness(0, 0, 0, 12) });
        foreach (var group in UpdateNotesLayout.Group(version, notes))
        {
            list.Children.Add(new TextBlock
            {
                Text = "Версия " + group.Version, TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                FontSize = 18, FontWeight = FontWeights.SemiBold,
                Foreground = ThemeBrush("Fire"),
                Margin = new Thickness(0, 12, 0, 14)
            });
            foreach (var note in group.Notes)
            {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 11) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.Children.Add(new TextBlock { Text = "•", FontSize = 21, Foreground = ThemeBrush("Fire"), VerticalAlignment = VerticalAlignment.Top });
            var text = new TextBlock { Text = note, TextWrapping = TextWrapping.Wrap, FontSize = 16, LineHeight = 23, Foreground = ThemeBrush("Ink") };
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            list.Children.Add(row);
            }
        }
        var scroll = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(0, 0, 10, 0) };
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);

        var footer = new Border { Padding = new Thickness(24, 16, 24, 19), BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = ThemeBrush("Line"), Background = ThemeBrush("Bg") };
        var button = new Button
        {
            Content = "Понятно", Width = 140, Height = 44, HorizontalAlignment = HorizontalAlignment.Right,
            Style = (Style)Application.Current.FindResource("Primary"), FontSize = 15, FontWeight = FontWeights.SemiBold, Cursor = Cursors.Hand
        };
        button.Click += (_, _) => Close();
        footer.Child = button;
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);

        Content = new Border
        {
            Margin = new Thickness(16), Padding = new Thickness(1), CornerRadius = new CornerRadius(16),
            Background = ThemeBrush("Fire"),
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 28, ShadowDepth = 8, Opacity = .6 },
            Child = new Border { CornerRadius = new CornerRadius(15), Background = ThemeBrush("Theme191C22"), Child = root }
        };
    }

    private static Brush ThemeBrush(string key) => (Brush)Application.Current.FindResource(key);

    internal async Task SaveScreenshotAsync(string path)
    {
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        await Task.Delay(180);
        UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(this);
        var width = Math.Max(1, (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX));
        var height = Math.Max(1, (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY));
        var bitmap = new RenderTargetBitmap(width, height, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        bitmap.Render(this);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
