using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;

namespace TimStreamTools;

internal sealed partial class ObsPluginsPanel
{
    private readonly TextBlock _setSavedCount = new(), _setMissingCount = new(), _setHistoryCount = new();
    private readonly List<Button> _pluginFilters = [];
    private readonly List<Button> _pluginSetMenus = [];
    private static SolidColorBrush PluginBrush(string color) => (SolidColorBrush)new BrushConverter().ConvertFromString(color)!;

    private static void CompactPluginButton(Button button)
    {
        button.Padding = new Thickness(13, 9, 13, 9);
        button.FontSize = 12;
        button.Margin = new Thickness(0, 0, 8, 6);
    }
    private void ConfigurePluginHeader(Panel panel)
    {
        panel.Children.Add(new TextBlock { Text = "Плагины OBS", FontSize = 25, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 4) });
        panel.Children.Add(new TextBlock { Text = "Обновления, установка и ваш набор плагинов", FontSize = 12, Foreground = PluginBrush("#939CAB"), Margin = new Thickness(0, 0, 0, 18) });
        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition()); header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); header.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var connection = new Grid { Margin = new Thickness(0, 0, 16, 4) };
        connection.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); connection.ColumnDefinitions.Add(new ColumnDefinition());
        var badge = new Border { Width = 38, Height = 38, CornerRadius = new CornerRadius(10), Background = PluginBrush("#242934"), Margin = new Thickness(0, 0, 12, 0), Child = new TextBlock { Text = "OBS", FontSize = 11, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        connection.Children.Add(badge);
        var obsDetails = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        obsDetails.Children.Add(new TextBlock { Text = "РАСПОЛОЖЕНИЕ OBS", FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = PluginBrush("#8993A4"), Margin = new Thickness(0, 0, 0, 4) });
        _path.FontSize = 12; _path.Foreground = PluginBrush("#C1C7D1"); _path.TextWrapping = TextWrapping.NoWrap; _path.TextTrimming = TextTrimming.CharacterEllipsis;
        _path.SetBinding(ToolTipProperty, new Binding(nameof(TextBlock.Text)) { Source = _path });
        obsDetails.Children.Add(_path); Grid.SetColumn(obsDetails, 1); connection.Children.Add(obsDetails); header.Children.Add(connection);
        var manage = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        _choose.Content = "Изменить…"; _refresh.Content = "↻ Перечитать";
        foreach (var button in new[] { _choose, _refresh }) { CompactPluginButton(button); manage.Children.Add(button); }
        Grid.SetColumn(manage, 1); header.Children.Add(manage);
        _updateAll.Content = "Обновить и установить всё"; _updateAll.ToolTip = "Проверить обновления установленных плагинов с известным источником, скачать и установить их по очереди. OBS должен быть закрыт.";
        _updateAll.Style = (Style)FindResource("Primary");
        _check.Content = "Проверить обновления";
        header.SizeChanged += (_, _) =>
        {
            var narrow = header.ActualWidth < 620;
            Grid.SetRow(manage, narrow ? 1 : 0); Grid.SetColumn(manage, narrow ? 0 : 1); Grid.SetColumnSpan(manage, narrow ? 2 : 1);
            manage.HorizontalAlignment = narrow ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            Grid.SetColumnSpan(connection, narrow ? 2 : 1);
        };
        panel.Children.Add(header);
        _batchSummary.Margin = new Thickness(0, 3, 0, 12); _batchSummary.Foreground = PluginBrush("#FFB570");
        _batchSummary.Style = (Style)XamlReader.Parse("""
            <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="TextBlock">
              <Style.Triggers><Trigger Property="Text" Value=""><Setter Property="Visibility" Value="Collapsed"/></Trigger></Style.Triggers>
            </Style>
            """);
        panel.Children.Add(_batchSummary);
    }
    private void BuildPluginSetSurface(Panel panel)
    {
        var content = new StackPanel();
        content.Children.Add(new TextBlock { Text = "Мой набор", FontSize = 17, FontWeight = FontWeights.SemiBold });
        content.Children.Add(new TextBlock { Text = "Сохраните нужные плагины и перенесите их на другой компьютер", FontSize = 12, Foreground = PluginBrush("#939CAB"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 14) });
        var stats = new WrapPanel();
        foreach (var (count, caption, color) in new[] { (_setSavedCount, "в наборе", "#FFAE6D"), (_setMissingCount, "не хватает", "#E9EBEF"), (_setHistoryCount, "в истории", "#A6AFBE") })
        {
            count.FontSize = 18; count.FontWeight = FontWeights.SemiBold; count.Foreground = PluginBrush(color);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(count); row.Children.Add(new TextBlock { Text = caption, FontSize = 11, Foreground = PluginBrush("#A6AFBE"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 1, 0, 0) });
            stats.Children.Add(new Border { Child = row, Background = PluginBrush("#14171D"), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 8, 10) });
        }
        content.Children.Add(stats);
        var actions = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
        var addMenu = CreatePluginMenu("Добавить в набор  ▾", (_addPlugin, "Выбрать отдельный DLL…"), (_addAllInstalled, "Все установленные плагины"));
        var transferMenu = CreatePluginMenu("Перенести набор  ▾", (_exportSet, "Экспортировать в файл…"), (_importSet, "Импортировать из файла…"));
        _pluginSetMenus.Add(addMenu); _pluginSetMenus.Add(transferMenu); actions.Children.Add(addMenu); actions.Children.Add(transferMenu);
        _downloadMissing.Content = "Скачать недостающие"; CompactPluginButton(_downloadMissing); actions.Children.Add(_downloadMissing);
        content.Children.Add(actions);
        _setSummary.Foreground = PluginBrush("#FFB570"); content.Children.Add(_setSummary);
        var help = new Expander
        {
            Header = "Как это работает", Foreground = PluginBrush("#8993A4"), FontSize = 11, Margin = new Thickness(0, 6, 0, 0),
            Content = new TextBlock { Text = "Добавляйте плагины по одному на карточках или все установленные через меню «Добавить в набор». На старом ПК экспортируйте JSON, на новом — импортируйте. Файл содержит список и историю, но не DLL и настройки плагинов.\n\n«Обновить всё» обрабатывает установленные плагины с известным официальным источником по очереди. OBS должен быть закрыт; установщики и Windows могут запросить подтверждение.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 9, 0, 3), Foreground = PluginBrush("#A6AFBE"), LineHeight = 18 }
        };
        content.Children.Add(help);
        panel.Children.Add(new Border { Child = content, Background = PluginBrush("#191D24"), BorderBrush = PluginBrush("#303540"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(18, 16, 18, 14), Margin = new Thickness(0, 12, 0, 18) });
    }
    private static Button CreatePluginMenu(string title, params (Button Action, string Title)[] actions)
    {
        var menu = new ContextMenu { Background = PluginBrush("#20252E"), Foreground = PluginBrush("#F3F3F5"), BorderBrush = PluginBrush("#3C4350"), BorderThickness = new Thickness(1), Padding = new Thickness(5), MinWidth = 240 };
        menu.Template = (ControlTemplate)XamlReader.Parse("""
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="ContextMenu">
              <Border Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1" CornerRadius="9" Padding="{TemplateBinding Padding}"><StackPanel IsItemsHost="True" KeyboardNavigation.DirectionalNavigation="Cycle"/></Border>
            </ControlTemplate>
            """);
        var itemStyle = (Style)XamlReader.Parse("""
            <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="MenuItem">
              <Setter Property="FontSize" Value="12"/><Setter Property="Foreground" Value="#E9EBEF"/>
              <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="MenuItem">
                <Border x:Name="Frame" Background="Transparent" CornerRadius="5" Padding="12,10"><ContentPresenter ContentSource="Header"/></Border>
                <ControlTemplate.Triggers>
                  <Trigger Property="IsHighlighted" Value="True"><Setter TargetName="Frame" Property="Background" Value="#3B2B20"/><Setter Property="Foreground" Value="#FFB570"/></Trigger>
                  <Trigger Property="IsEnabled" Value="False"><Setter TargetName="Frame" Property="Opacity" Value="0.35"/></Trigger>
                </ControlTemplate.Triggers>
              </ControlTemplate></Setter.Value></Setter>
            </Style>
            """);
        foreach (var (action, caption) in actions)
        {
            var item = new MenuItem { Header = caption, Style = itemStyle };
            item.SetBinding(IsEnabledProperty, new Binding(nameof(IsEnabled)) { Source = action });
            item.Click += (_, _) => action.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); menu.Items.Add(item);
        }
        var button = new Button { Content = title, ContextMenu = menu }; CompactPluginButton(button);
        button.Click += (_, _) => { menu.PlacementTarget = button; menu.Placement = PlacementMode.Bottom; menu.IsOpen = true; };
        return button;
    }
    private void ConfigurePluginFilters(Panel panel)
    {
        var toolbar = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        toolbar.ColumnDefinitions.Add(new ColumnDefinition()); toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        toolbar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); toolbar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var filters = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (var caption in new[] { "Все", "Установленные", "Мой набор", "Недостающие" })
        {
            var index = _pluginFilters.Count;
            var button = new Button { Content = caption, ToolTip = caption == "Недостающие" ? "Плагины из набора, которые не обнаружены в OBS" : caption };
            CompactPluginButton(button); button.Padding = new Thickness(13, 7, 13, 7);
            button.Click += (_, _) =>
            {
                _installedOnly.IsChecked = index == 1; _setOnly.IsChecked = index is 2 or 3; _missingOnly.IsChecked = index == 3;
                FilterRows();
            };
            _pluginFilters.Add(button); filters.Children.Add(button);
        }
        toolbar.Children.Add(filters);
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        foreach (var button in new[] { _check, _updateAll, _cancel }) { CompactPluginButton(button); actions.Children.Add(button); }
        Grid.SetColumn(actions, 1); toolbar.Children.Add(actions);
        toolbar.SizeChanged += (_, _) =>
        {
            var narrow = toolbar.ActualWidth < 940;
            Grid.SetColumnSpan(filters, narrow ? 2 : 1);
            Grid.SetRow(actions, narrow ? 1 : 0); Grid.SetColumn(actions, narrow ? 0 : 1); Grid.SetColumnSpan(actions, narrow ? 2 : 1);
            actions.Margin = narrow ? new Thickness(0, 4, 0, 0) : new Thickness(12, 0, 0, 0);
        };
        panel.Children.Add(toolbar); SyncPluginFilters();
    }
    private void SyncPluginFilters()
    {
        var active = _missingOnly.IsChecked == true ? 3 : _setOnly.IsChecked == true ? 2 : _installedOnly.IsChecked == true ? 1 : 0;
        for (var i = 0; i < _pluginFilters.Count; i++)
        {
            _pluginFilters[i].Background = PluginBrush(i == active ? "#39291E" : "#171B22");
            _pluginFilters[i].BorderBrush = PluginBrush(i == active ? "#A36534" : "#2D333E");
            _pluginFilters[i].Foreground = PluginBrush(i == active ? "#FFB570" : "#9CA6B6");
            _pluginFilters[i].IsEnabled = !_busy;
        }
    }
    private void UpdatePluginLayoutState()
    {
        _cancel.Visibility = _cancel.IsEnabled || _batchRunning ? Visibility.Visible : Visibility.Collapsed;
        SyncPluginFilters();
    }
}
