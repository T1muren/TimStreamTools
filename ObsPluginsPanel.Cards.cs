using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace TimStreamTools;

internal sealed partial class ObsPluginsPanel
{
    internal static void CheckCards(string directory)
    {
        System.IO.Directory.CreateDirectory(directory);
        var panel = new ObsPluginsPanel();
        panel.RefreshLocal();
        if (panel._rows.Count == 0) throw new InvalidOperationException("No local plugin cards to render.");
        var statuses = new[] { "Актуальная", "Есть обновление", "Ошибка проверки" };
        for (var i = 0; i < panel._rows.Count; i++) panel._rows[i].Status = statuses[i % statuses.Length];
        using var transfer = new CancellationTokenSource();
        panel._rows[0].IsInstalling = true;
        panel._rows[1].DownloadCancellation = transfer;
        panel.SetDownloadStatus(panel._rows[1], "Скачивание: 42% · 86,5 МБ", "Скачивание: 42% · 86,5 МБ");
        panel._grid.Items.Refresh();
        panel._grid.SelectedIndex = 1;
        foreach (var width in new[] { 1150, 650 })
        foreach (var mode in new[] { "idle", "ready", "busy" })
        {
            panel._busy = mode == "busy";
            panel._rows[0].IsInstalling = mode != "idle";
            panel._rows[1].DownloadCancellation = mode == "idle" ? null : transfer;
            panel._rows[1].DownloadStatus = mode == "idle" ? null : "Скачивание: 42% · 86,5 МБ";
            panel._rows[0].Notify(); panel._rows[1].Notify();
            panel.UpdateButtons();
            panel.Width = width; panel.Height = 860;
            panel.Background = new SolidColorBrush(Color.FromRgb(15, 17, 22));
            panel.Measure(new Size(width, 860)); panel.Arrange(new Rect(0, 0, width, 860)); panel.UpdateLayout();
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(width, 860, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(panel);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            var frame = (Border)panel._grid.Template.FindName("ListFrame", panel._grid);
            if (frame.Background is not SolidColorBrush { Color.A: 0 })
                throw new InvalidOperationException("The list background changed while disabled.");
            var firstCard = (ListBoxItem)panel._grid.ItemContainerGenerator.ContainerFromIndex(0);
            var secondCard = (ListBoxItem)panel._grid.ItemContainerGenerator.ContainerFromIndex(1);
            static ProgressBar FindBar(DependencyObject item)
            {
                for (var i = 0; i < VisualTreeHelper.GetChildrenCount(item); i++)
                {
                    var child = VisualTreeHelper.GetChild(item, i);
                    if (child is ProgressBar bar) return bar;
                    try { return FindBar(child); } catch (InvalidOperationException) { }
                }
                throw new InvalidOperationException("Progress bar missing.");
            }
            if (mode != "idle" && (FindBar(firstCard) is not { IsIndeterminate: true, Visibility: Visibility.Visible } ||
                FindBar(secondCard) is not { Value: 42, IsIndeterminate: false, Visibility: Visibility.Visible }))
                throw new InvalidOperationException("Install/download progress bindings failed.");
            using var output = System.IO.File.Create(System.IO.Path.Combine(directory, $"plugins-{width}-{mode}.png"));
            encoder.Save(output);
        }
        if (panel._grid.ItemContainerGenerator.ContainerFromIndex(1) is not ListBoxItem { IsSelected: true })
            throw new InvalidOperationException("Card selection was lost.");
        System.IO.File.WriteAllText(System.IO.Path.Combine(directory, "result.txt"), $"PASS: {panel._rows.Count} cards; selection; wide/narrow and enabled/disabled layouts; install animation and 42% download bar bindings; transparent background retained; no network or OBS changes.");
    }

    private void ConfigureCards()
    {
        _grid.Background = Brushes.Transparent;
        _grid.BorderThickness = new Thickness(0);
        _grid.Padding = new Thickness(0);
        _grid.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
        _grid.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
        _grid.SetValue(ScrollViewer.CanContentScrollProperty, false);
        // The Windows ListBox template paints SystemColors.ControlBrush when disabled.
        // Keep our own transparent frame in both ready and download/check states.
        _grid.Template = (ControlTemplate)XamlReader.Parse("""
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ListBox">
              <Border x:Name="ListFrame" Background="{TemplateBinding Background}"
                      BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}">
                <ScrollViewer x:Name="PART_ScrollViewer" Padding="{TemplateBinding Padding}"
                              Focusable="False" CanContentScroll="False"
                              HorizontalScrollBarVisibility="Disabled" VerticalScrollBarVisibility="Auto">
                  <ItemsPresenter/>
                </ScrollViewer>
              </Border>
            </ControlTemplate>
            """);
        _grid.ItemContainerStyle = (Style)XamlReader.Parse("""
            <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                   xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ListBoxItem">
              <Setter Property="HorizontalContentAlignment" Value="Stretch"/>
              <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
              <Setter Property="Margin" Value="0,0,10,10"/>
              <Setter Property="Template">
                <Setter.Value>
                  <ControlTemplate TargetType="ListBoxItem">
                    <Border x:Name="Card" Background="#191D24" BorderBrush="#303540"
                            BorderThickness="1" CornerRadius="12" Padding="15,14">
                      <ContentPresenter HorizontalAlignment="Stretch"/>
                    </Border>
                    <ControlTemplate.Triggers>
                      <Trigger Property="IsMouseOver" Value="True">
                        <Setter TargetName="Card" Property="Background" Value="#222730"/>
                        <Setter TargetName="Card" Property="BorderBrush" Value="#59606C"/>
                      </Trigger>
                      <Trigger Property="IsSelected" Value="True">
                        <Setter TargetName="Card" Property="Background" Value="#30231B"/>
                        <Setter TargetName="Card" Property="BorderBrush" Value="#FF8A28"/>
                      </Trigger>
                      <Trigger Property="IsKeyboardFocusWithin" Value="True">
                        <Setter TargetName="Card" Property="BorderBrush" Value="#FFB56D"/>
                      </Trigger>
                    </ControlTemplate.Triggers>
                  </ControlTemplate>
                </Setter.Value>
              </Setter>
            </Style>
            """);
        _grid.ItemTemplate = (DataTemplate)XamlReader.Parse("""
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                          xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
              <Grid>
                <Grid.ColumnDefinitions><ColumnDefinition Width="46"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions>
                <Border Width="34" Height="34" VerticalAlignment="Top" HorizontalAlignment="Left"
                        CornerRadius="9" Background="#37291F" BorderBrush="#725033" BorderThickness="1">
                  <TextBlock Text="{Binding Monogram}" Foreground="#FFAD66" FontSize="12" FontWeight="SemiBold"
                             HorizontalAlignment="Center" VerticalAlignment="Center"/>
                </Border>
                <StackPanel Grid.Column="1">
                  <TextBlock Text="{Binding Name}" Foreground="#F3F3F5" FontWeight="SemiBold"
                             FontSize="15" TextTrimming="CharacterEllipsis" ToolTip="{Binding Name}"/>
                  <WrapPanel Margin="0,6,0,8">
                    <TextBlock Text="{Binding InstalledLabel}" Foreground="#A5AEBE" FontSize="12" Margin="0,0,18,0"/>
                    <TextBlock Text="{Binding LatestLabel}" Foreground="#A5AEBE" FontSize="12"/>
                  </WrapPanel>
                  <Border HorizontalAlignment="Left" CornerRadius="6" Background="#13161B" Padding="8,4">
                    <StackPanel Orientation="Horizontal">
                      <Ellipse Width="6" Height="6" Fill="{Binding StatusColor}" Margin="0,0,6,0"/>
                      <TextBlock Text="{Binding DisplayStatus}" Foreground="{Binding StatusColor}" FontSize="11"/>
                    </StackPanel>
                  </Border>
                  <ProgressBar Minimum="0" Maximum="100" Value="{Binding TransferProgress}"
                               IsIndeterminate="{Binding IsInstalling}" Height="5" Margin="0,10,0,0"
                               Foreground="#FF912F" Background="#101318" BorderThickness="0">
                    <ProgressBar.Style>
                      <Style TargetType="ProgressBar">
                        <Setter Property="Visibility" Value="Collapsed"/>
                        <Style.Triggers>
                          <DataTrigger Binding="{Binding ShowProgress}" Value="True">
                            <Setter Property="Visibility" Value="Visible"/>
                          </DataTrigger>
                        </Style.Triggers>
                      </Style>
                    </ProgressBar.Style>
                    <ProgressBar.Template>
                      <ControlTemplate TargetType="ProgressBar">
                        <Grid ClipToBounds="True">
                          <Border x:Name="PART_Track" Background="{TemplateBinding Background}" CornerRadius="2"/>
                          <Border x:Name="PART_Indicator" Background="{TemplateBinding Foreground}"
                                  HorizontalAlignment="Left" CornerRadius="2">
                            <Grid ClipToBounds="True">
                              <Border x:Name="PART_GlowRect" Width="70" HorizontalAlignment="Left" Background="#FFD2A2" Opacity="0"/>
                            </Grid>
                          </Border>
                        </Grid>
                        <ControlTemplate.Triggers>
                          <Trigger Property="IsIndeterminate" Value="True">
                            <Setter TargetName="PART_GlowRect" Property="Opacity" Value="0.7"/>
                          </Trigger>
                        </ControlTemplate.Triggers>
                      </ControlTemplate>
                    </ProgressBar.Template>
                  </ProgressBar>
                  <TextBlock Text="{Binding HistoryLabel}" FontSize="11" Foreground="#A5AEBE" TextWrapping="Wrap" Margin="0,7,0,0"/>
                  <Button Content="{Binding SetButtonText}" Tag="TogglePluginSet" HorizontalAlignment="Left"
                          FontSize="11" Padding="8,5" Margin="0,8,0,0"/>
                </StackPanel>
              </Grid>
            </DataTemplate>
            """);
        var columns = 0;
        void ResizeCards()
        {
            var next = _grid.ActualWidth >= 760 ? 2 : 1;
            if (next == columns) return;
            columns = next;
            _grid.ItemsPanel = (ItemsPanelTemplate)XamlReader.Parse($"""
                <ItemsPanelTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                  <UniformGrid Columns="{columns}"/>
                </ItemsPanelTemplate>
                """);
        }
        _grid.SizeChanged += (_, _) => ResizeCards();
        ResizeCards();
    }
}
