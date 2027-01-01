using System.Windows;

namespace TimStreamTools;

public partial class MainWindow
{
    private ObsPluginsPanel? _obsPluginsPanel;

    private void ShowObsPlugins_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmLeave()) return;
        ReleasePreviewBrowserResources();
        LibraryView.Visibility = Visibility.Visible;
        EditorView.Visibility = Visibility.Collapsed;
        LibraryWidgetsPanel.Visibility = Visibility.Collapsed;
        ObsBackupPanel.Visibility = Visibility.Collapsed;
        ObsScriptsPanel.Visibility = Visibility.Collapsed;
        ObsPluginsHost.Content = _obsPluginsPanel ??= new ObsPluginsPanel();
        ObsPluginsHost.Visibility = Visibility.Visible;
        WidgetsSectionButton.ClearValue(FrameworkElement.StyleProperty);
        ObsBackupSectionButton.ClearValue(FrameworkElement.StyleProperty);
        ObsScriptsSectionButton.ClearValue(FrameworkElement.StyleProperty);
        ObsPluginsSectionButton.Style = (Style)FindResource("Primary");
        PreviewBrowser.Visibility = Visibility.Hidden;
        FooterStatus.Text = "Плагины OBS — версии, обновления и загрузка без браузера";
    }
}
