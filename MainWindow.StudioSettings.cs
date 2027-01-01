using System.Windows;
using TimStreamTools.Services;

namespace TimStreamTools;

public partial class MainWindow
{
    private StudioSettings _studioSettings = StudioSettings.Load();
    private bool StudioPreviewAllowed => !_studioSettings.DisablePreview &&
        (!_studioSettings.PausePreviewWhenMinimized || (IsVisible && WindowState != WindowState.Minimized));
    private void InitializeStudioSettings()
    {
        StateChanged += (_, _) => ApplyStudioPreviewSettings();
        IsVisibleChanged += (_, _) => ApplyStudioPreviewSettings();
    }
    private void ApplyStudioPreviewSettings()
    {
        if (_closed || _closing) return;
        if (!StudioPreviewAllowed)
        {
            ReleasePreviewBrowserResources();
            PreviewMessage.Text = _studioSettings.DisablePreview ? "Предпросмотр отключён в настройках" : "Предпросмотр приостановлен";
        }
        else if (_previewUiReady && EditorView.Visibility == Visibility.Visible && _current is not null)
            _ = ActivatePreviewBrowserAsync();
    }
    private void OpenStudioSettings_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmLeave()) return;
        void Save(StudioSettings settings)
        {
            settings.Save();
            _studioSettings = settings;
            ApplyStudioPreviewSettings();
        }
        async Task<string> Connections()
        {
            var obs = await _obsRefresh.CheckConnectionAsync();
            return $"OBS: {(obs.Connected ? "подключён" : "нет подключения")} · {obs.Endpoint}\n" +
                $"Локальные виджеты: {_server.BaseUrl}";
        }
        void Restore(List<Models.WidgetDefinition> widgets)
        {
            _debounce.Stop();
            _store.RestoreDefinitions(widgets);
            _dirty = false;
            _current = null;
            ReloadList();
            ShowLibrary();
        }
        new StudioSettingsWindow(_studioSettings,Save,Connections,Restore) { Owner = this }.ShowDialog();
    }
}
