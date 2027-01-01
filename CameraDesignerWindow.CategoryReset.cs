using System.Windows;
using System.Windows.Controls;
using TimStreamTools.Models;

namespace TimStreamTools;

public partial class CameraDesignerView
{
    private readonly Dictionary<string, string[]> _originalFilterOrders = new(StringComparer.Ordinal);

    private static IEnumerable<T> LogicalNodes<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T node) yield return node;
            foreach (var nested in LogicalNodes<T>(child)) yield return nested;
        }
    }

    private void AddCategoryResetButtons()
    {
        var categories = new Dictionary<string, string>
        {
            ["ФОРМА И КАДРИРОВАНИЕ"] = "Framing", ["ПОЛОЖЕНИЕ И РАЗМЕР"] = "Placement",
            ["РАМКА И ТЕНЬ"] = "FrameShadow", ["КОРРЕКЦИЯ ЦВЕТА"] = "Color",
            ["КИНОМАТИЧЕСКИЕ LUT"] = "Lut", ["ПОРЯДОК ФИЛЬТРОВ OBS"] = "FilterOrder"
        };
        foreach (var section in LogicalNodes<Expander>(this).ToArray())
        {
            if (!categories.TryGetValue(section.Header?.ToString() ?? "", out var category) || section.Content is not StackPanel panel) continue;
            if (category == "Color")
            {
                var existing = LogicalNodes<Button>(panel).First(button => Equals(button.Content, "↻  Сбросить цвет"));
                existing.Tag = "category:Color";
                existing.Content = "↻  Сбросить раздел";
                existing.ToolTip = "Сбросить только коррекцию цвета; LUT, кадрирование и рамка сохраняются";
                continue;
            }
            var reset = new Button
            {
                Content = "↻  Сбросить раздел", Tag = "category:" + category,
                HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 12),
                ToolTip = category == "FilterOrder" ? "Вернуть порядок фильтров, который был при открытии этой камеры; фильтры не удаляются"
                    : category == "Placement" ? "Координаты X/Y и увеличение — 0; остальные разделы сохраняются"
                    : "Сбросить только этот раздел; остальные настройки сохраняются"
            };
            reset.Click += ResetCategory_Click;
            panel.Children.Insert(0, reset);
        }
    }

    private async void ResetCategory_Click(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not Button { Tag: string tag }) return;
        var category = tag["category:".Length..];
        if (category == "FilterOrder")
        {
            if (SourceBox.SelectedItem is not ObsCameraSource source || !_originalFilterOrders.TryGetValue(source.Name, out var original))
            { ActionStatus.Text = "Сначала выберите камеру и загрузите список фильтров."; return; }
            SetBusy(true, "Возвращаем исходный порядок фильтров…");
            try
            {
                var result = await _obs.RestoreFilterOrderAsync(source.Name, original);
                ActionStatus.Text = result.Success ? "Порядок фильтров при открытии камеры восстановлен." : "Ошибка · " + result.Message;
                await RefreshFilterListAsync(source.Name);
            }
            finally { SetBusy(false); }
            return;
        }
        ReadControls();
        _design = CameraDesignDefaults.Category(_design, category);
        WriteDesignToControls();
        UpdateHueSwatches(); UpdateLocalPreview();
        ActionStatus.Text = "Сброшен только выбранный раздел · нажмите «Применить сейчас», чтобы отправить в OBS.";
    }
}
