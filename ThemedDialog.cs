using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace TimStreamTools;

internal enum ThemedDialogChoice
{
    Primary,
    Secondary,
    Cancel
}

internal sealed class ThemedDialog : Window
{
    private readonly Grid _surface;
    private ThemedDialogChoice _choice = ThemedDialogChoice.Cancel;

    private ThemedDialog(string title, string message, string primaryText, string? secondaryText, bool destructive, double? buttonWidth = null)
    {
        Title = title;
        Width = 510;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        FontFamily = new FontFamily("Segoe UI");
        Foreground = new SolidColorBrush(Color.FromRgb(245, 242, 238));

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app-icon.ico");
        if (File.Exists(iconPath)) Icon = new BitmapImage(new Uri(iconPath));

        _surface = new Grid();
        _surface.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _surface.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _surface.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var titleBar = new Grid { Height = 58, Margin = new Thickness(4, 2, 4, 0), Cursor = Cursors.SizeAll };
        titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titleBar.ColumnDefinitions.Add(new ColumnDefinition());
        titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titleBar.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };

        var badge = new Border
        {
            Width = 34, Height = 34, CornerRadius = new CornerRadius(9), Margin = new Thickness(14, 10, 12, 10),
            Background = new SolidColorBrush(Color.FromRgb(58, 35, 24)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(181, 91, 35)), BorderThickness = new Thickness(1)
        };
        badge.Child = File.Exists(iconPath)
            ? new Image { Source = new BitmapImage(new Uri(iconPath)), Width = 28, Height = 28 }
            : new TextBlock { Text = "◇", Foreground = new SolidColorBrush(Color.FromRgb(255, 126, 35)), FontSize = 24, HorizontalAlignment = HorizontalAlignment.Center };
        Grid.SetColumn(badge, 0);
        titleBar.Children.Add(badge);

        var titleText = new TextBlock
        {
            Text = title, FontSize = 18, FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(titleText, 1);
        titleBar.Children.Add(titleText);

        var close = MakeButton("×", false);
        close.Width = 38;
        close.Height = 38;
        close.Margin = new Thickness(8, 10, 10, 10);
        close.FontSize = 22;
        close.Padding = new Thickness(0, 0, 0, 3);
        close.Click += (_, _) => Finish(ThemedDialogChoice.Cancel, false);
        Grid.SetColumn(close, 2);
        titleBar.Children.Add(close);
        _surface.Children.Add(titleBar);

        var body = new Grid { Margin = new Thickness(28, 18, 28, 24) };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58) });
        body.ColumnDefinitions.Add(new ColumnDefinition());
        var warning = new Border
        {
            Width = 46, Height = 46, CornerRadius = new CornerRadius(23), VerticalAlignment = VerticalAlignment.Top,
            Background = new SolidColorBrush(Color.FromArgb(45, 255, 116, 23)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(255, 116, 23)), BorderThickness = new Thickness(1)
        };
        warning.Child = new TextBlock
        {
            Text = "!", FontSize = 26, FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(255, 150, 68)),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        body.Children.Add(warning);
        var messageText = new TextBlock
        {
            Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 17, LineHeight = 25,
            Foreground = new SolidColorBrush(Color.FromRgb(224, 218, 211)),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 1, 0, 0)
        };
        Grid.SetColumn(messageText, 1);
        body.Children.Add(messageText);
        Grid.SetRow(body, 1);
        _surface.Children.Add(body);

        var footer = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(20, 22, 28)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(47, 50, 59)), BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(22, 16, 22, 18)
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = MakeButton("Отмена", false);
        if (buttonWidth.HasValue) cancel.Width = buttonWidth.Value;
        cancel.Click += (_, _) => Finish(ThemedDialogChoice.Cancel, false);
        buttons.Children.Add(cancel);
        if (secondaryText != null)
        {
            var secondary = MakeButton(secondaryText, false);
            if (buttonWidth.HasValue) secondary.Width = buttonWidth.Value;
            secondary.Click += (_, _) => Finish(ThemedDialogChoice.Secondary, true);
            buttons.Children.Add(secondary);
        }
        var primary = MakeButton(primaryText, true, destructive);
        if (buttonWidth.HasValue) primary.Width = buttonWidth.Value;
        primary.Click += (_, _) => Finish(ThemedDialogChoice.Primary, true);
        buttons.Children.Add(primary);
        footer.Child = buttons;
        Grid.SetRow(footer, 2);
        _surface.Children.Add(footer);

        Content = new Border
        {
            Margin = new Thickness(14), Padding = new Thickness(1), CornerRadius = new CornerRadius(15),
            Background = new SolidColorBrush(Color.FromRgb(255, 116, 23)),
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 24, ShadowDepth = 8, Opacity = .55 },
            Child = new Border { CornerRadius = new CornerRadius(14), Background = new SolidColorBrush(Color.FromRgb(25, 27, 33)), Child = _surface }
        };
    }

    internal static bool ConfirmDelete(Window owner, string widgetName)
    {
        var dialog = new ThemedDialog("Удаление виджета", $"Удалить «{widgetName}» из библиотеки?\nЭто действие нельзя отменить.", "Удалить", null, true) { Owner = owner };
        return dialog.ShowDialog() == true && dialog._choice == ThemedDialogChoice.Primary;
    }

    internal static bool ConfirmReset(Window owner, string widgetName)
    {
        var dialog = new ThemedDialog(
            "Настройки по умолчанию",
            $"Вернуть настройки «{widgetName}» к исходным?\nТекущие настройки этого виджета будут заменены.",
            "Вернуть",
            null,
            false) { Owner = owner };
        return dialog.ShowDialog() == true && dialog._choice == ThemedDialogChoice.Primary;
    }

    internal static ThemedDialogChoice ConfirmUnsaved(Window owner)
    {
        var dialog = new ThemedDialog("Несохранённые изменения", "Сохранить изменения виджета перед выходом?", "Сохранить", "Не сохранять", false) { Owner = owner };
        dialog.ShowDialog();
        return dialog._choice;
    }

    internal static ThemedDialogChoice ConfirmCloseBehavior(Window owner)
    {
        var dialog = new ThemedDialog(
            "Закрытие Tim Stream Tools",
            "Закрыть программу полностью или оставить виджеты работающими в системном трее?",
            "Закрыть программу",
            "Свернуть в трей",
            true,
            165) { Owner = owner, Width = 610 };
        dialog.ShowDialog();
        return dialog._choice;
    }

    internal static bool ConfirmHtmlRepair(Window owner, int count)
    {
        var dialog = new ThemedDialog("Восстановление HTML в OBS", $"Заменить потерянные пути у HTML-источников?\nБудет исправлено: {count}.", "Исправить пути", null, false) { Owner = owner };
        return dialog.ShowDialog() == true && dialog._choice == ThemedDialogChoice.Primary;
    }

    internal static bool ConfirmObsImport(Window owner, string archiveName)
    {
        var dialog = new ThemedDialog(
            "Импорт Backup OBS",
            $"Восстановить OBS из «{archiveName}»? Плагины OBS, VST и скрипты из архива могут выполняться при запуске OBS. Используйте только доверенный ZIP.\nПеред заменой сохраним текущую конфигурацию.",
            "Импортировать",
            null,
            false) { Owner = owner };
        return dialog.ShowDialog() == true && dialog._choice == ThemedDialogChoice.Primary;
    }

    internal static bool ConfirmScriptDelete(Window owner, string scriptName)
    {
        var dialog = new ThemedDialog(
            "Удаление скрипта OBS",
            $"Удалить «{scriptName}» из OBS?\nПеред удалением Tim Stream Tools сохранит резервную копию.",
            "Удалить",
            null,
            true) { Owner = owner };
        return dialog.ShowDialog() == true && dialog._choice == ThemedDialogChoice.Primary;
    }

    internal static bool ConfirmObsClose(Window owner, string operation)
    {
        var dialog = new ThemedDialog(
            "OBS открыт",
            $"Для операции «{operation}» OBS нужно закрыть.\nTim Stream Tools закроет его штатно и снова запустит после завершения. Продолжить?",
            "Закрыть OBS и продолжить",
            null,
            false) { Owner = owner };
        return dialog.ShowDialog() == true && dialog._choice == ThemedDialogChoice.Primary;
    }

    internal static ThemedDialog CreateDeletePreview() =>
        new("Удаление виджета", "Удалить «Педали» из библиотеки?\nЭто действие нельзя отменить.", "Удалить", null, true);

    internal async Task SaveScreenshotAsync(string path)
    {
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        await Task.Delay(180);
        UpdateLayout();
        var width = Math.Max(1, (int)Math.Ceiling(ActualWidth));
        var height = Math.Max(1, (int)Math.Ceiling(ActualHeight));
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(this);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private void Finish(ThemedDialogChoice choice, bool result)
    {
        _choice = choice;
        DialogResult = result;
        Close();
    }

    private static Button MakeButton(string text, bool primary, bool destructive = false)
    {
        var background = primary
            ? new SolidColorBrush(destructive ? Color.FromRgb(217, 79, 52) : Color.FromRgb(255, 116, 23))
            : new SolidColorBrush(Color.FromRgb(39, 42, 51));
        var border = primary
            ? background
            : new SolidColorBrush(Color.FromRgb(67, 70, 81));
        return new Button
        {
            Content = text, MinWidth = text == "×" ? 38 : 116, Height = 42,
            Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(18, 0, 18, 0),
            Background = background, BorderBrush = border, BorderThickness = new Thickness(1),
            Foreground = Brushes.White, FontSize = 15, FontWeight = FontWeights.SemiBold,
            Cursor = Cursors.Hand
        };
    }
}
