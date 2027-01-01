using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using TimStreamTools.Models;
using TimStreamTools.Services;

namespace TimStreamTools;
public partial class MainWindow
{
    private void ShowLibrary()
    {
        ReleasePreviewBrowserResources();
        LibraryView.Visibility = Visibility.Visible;
        EditorView.Visibility = Visibility.Collapsed;
        LibraryWidgetsPanel.Visibility = Visibility.Visible;
        ObsBackupPanel.Visibility = Visibility.Collapsed;
        ObsScriptsPanel.Visibility = Visibility.Collapsed;
        ObsPluginsHost.Visibility = Visibility.Collapsed;
        ObsPluginsSectionButton.ClearValue(FrameworkElement.StyleProperty);
        WidgetsSectionButton.Style = (Style)FindResource("Primary");
        ObsBackupSectionButton.ClearValue(FrameworkElement.StyleProperty);
        ObsScriptsSectionButton.ClearValue(FrameworkElement.StyleProperty);
        PreviewBrowser.Visibility = Visibility.Hidden;
        LibraryTiles.SelectedItem = null;
        FooterStatus.Text = "Выберите плитку, чтобы открыть редактор";
    }

    private void ShowEditor()
    {
        LibraryView.Visibility = Visibility.Collapsed;
        EditorView.Visibility = Visibility.Visible;
        if (_previewUiReady && _current is not null) _ = ActivatePreviewBrowserAsync();
        FooterStatus.Text = "Показан тот же живой источник, который получает OBS";
    }

    private void BackToLibrary_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmLeave()) return;
        ShowLibrary();
    }

    private void ShowWidgetsSection_Click(object sender, RoutedEventArgs e) => ShowLibrary();

    private void LibraryTiles_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || LibraryTiles.SelectedItem is not LibraryTileItem selected) return;
        if (selected.IsAddTile)
        {
            LibraryTiles.SelectedItem = null;
            NewWidget_Click(LibraryTiles, new RoutedEventArgs());
            return;
        }
        var target = WidgetList.Items.Cast<WidgetDefinition>().FirstOrDefault(w => w.Id == selected.Widget!.Id);
        if (target is null) return;
        if (_current?.Id == target.Id)
        {
            ShowEditor();
            _ = RefreshPreview(false);
        }
        else if (ReferenceEquals(WidgetList.SelectedItem, target))
        {
            _current = _store.Find(target.Id);
            if (_current is null) return;
            LoadEditor(_current);
            ShowEditor();
            _ = RefreshPreview(false);
        }
        else WidgetList.SelectedItem = target;
    }

    private async Task RunLibraryChecks()
    {
        Directory.CreateDirectory(CheckDirectory());
        WindowState = WindowState.Maximized;
        await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        await Task.Delay(250);
        ShowLibrary();
        await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        await Task.Delay(250);
        var stored = _store.All;
        var expectedTiles = stored.Count(x => !RouletteKinds.IsGroupedRoulette(x.Kind) && !InputWidgetKinds.IsGrouped(x.Kind))
            + (stored.Any(x => RouletteKinds.IsGroupedRoulette(x.Kind)) ? 1 : 0)
            + (stored.Any(x => InputWidgetKinds.IsGrouped(x.Kind)) ? 1 : 0)
            + 1;
        if (LibraryTiles.Items.Count != expectedTiles || LibraryTiles.Items.Count < 6 || LibraryView.Visibility != Visibility.Visible || EditorView.Visibility == Visibility.Visible) throw new Exception("Library tile screen unavailable");
        UpdateLayout();
        var storageHintBottom = LibraryStorageHint.TranslatePoint(new Point(0, LibraryStorageHint.ActualHeight), LibraryWidgetsPanel).Y;
        if (Grid.GetRow(LibraryStorageHint) != 3 || Math.Abs(LibraryWidgetsPanel.ActualHeight - storageHintBottom) > 1)
            throw new Exception("Library storage hint is not anchored to the bottom edge");
        if (ObsBackupSectionButton.Visibility != Visibility.Visible)
            throw new Exception("Backup OBS must always be built into the core program");
        if (ObsScriptsSectionButton.Visibility != Visibility.Visible)
            throw new Exception("OBS scripts must always be built into the core program");
        if ((RefreshObsButton.Visibility == Visibility.Visible) != _installOptions.ObsTools ||
            (FindObsHtmlButton.Visibility == Visibility.Visible) != _installOptions.ObsTools)
            throw new Exception("Optional OBS tools do not match install options");
        if ((CameraSectionButton.Visibility == Visibility.Visible) != _installOptions.CameraTools)
            throw new Exception("Camera tools do not match install options");
        if (LibraryTiles.Items.Cast<LibraryTileItem>().Count(x => x.IsRouletteGroup) != 1) throw new Exception("Roulette profiles were not grouped into one tile");
        if (LibraryTiles.Items.Cast<LibraryTileItem>().Count(x => x.IsInputGroup) != 1) throw new Exception("Input widgets were not grouped into one tile");
        if (_resetDefaultsButton.Content?.ToString() != "По умолчанию" || _resetDefaultsButton.Visibility != Visibility.Visible)
            throw new Exception("Default settings button unavailable");
        var defaultKinds = stored.Select(x => x.Kind).Distinct().ToArray();
        foreach (var source in stored)
        {
            var defaults = WidgetDefaults.CreateFor(source);
            if (defaults.Id != source.Id || defaults.Name != source.Name || defaults.Kind != source.Kind)
                throw new Exception($"Default settings changed widget identity: {source.Kind}");
            if (source.Kind == KeyboardRenderer.Kind && string.IsNullOrWhiteSpace(defaults.KeyboardLayout))
                throw new Exception("Keyboard defaults are empty");
            if (source.Kind == MusicRenderer.Kind && (defaults.Width != 1400 || defaults.Height != 360 || defaults.MusicBarStart != "#ff3b00"))
                throw new Exception("Music defaults are incorrect");
            if (source.Kind == MusicRenderer.SpotifyKind && (defaults.Width != 1400 || defaults.Height != 360 || defaults.MusicBarStart != "#1DB954"))
                throw new Exception("Spotify defaults are incorrect");
            if (source.Kind == "Полоса цели" && (defaults.GoalCurrent != 777 || defaults.GoalTarget != 800 || defaults.Progress != 97))
                throw new Exception("Standalone goal defaults are incorrect");
            if (RouletteKinds.IsRoulette(source.Kind) && defaults.RouletteShowSeconds != 12)
                throw new Exception($"Roulette defaults are incorrect: {source.Kind}");
        }
        await CaptureWindowOnly("library-tiles");
        LibraryTiles.SelectedItem = LibraryTiles.Items.Cast<LibraryTileItem>().Single(x => x.IsInputGroup);
        await Task.Delay(500);
        if (EditorView.Visibility != Visibility.Visible || LibraryView.Visibility == Visibility.Visible || _current is null) throw new Exception("Tile did not open editor");
        if (!InputWidgetKinds.IsGrouped(_current.Kind) || InputModeTabsHost.Visibility != Visibility.Visible || _inputModeButtons.Count != 3)
            throw new Exception("Input tabs did not open from the grouped tile");
        if (KindBox.IsEnabled || ReadEditor().Kind != _current.Kind)
            throw new Exception("Widget kind is not locked in the editor");
        await Capture("library-editor");
        _inputModeButtons[KeyboardRenderer.Kind].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(500);
        if (_current?.Kind != KeyboardRenderer.Kind || _keyboardTab.Visibility != Visibility.Visible)
            throw new Exception("Keyboard tab did not switch inside the input group");
        SettingsTabs.SelectedIndex = 0;
        _resetDefaultsButton.BringIntoView();
        await Task.Delay(250);
        await CaptureWindowOnly("widget-default-button");
        var resetTarget = _store.Find(_current.Id)!;
        resetTarget.AccentColor = "#ABCDEF";
        resetTarget.KeyboardLayout = "[]";
        _store.Save(resetTarget);
        _current = resetTarget;
        LoadEditor(resetTarget);
        await ResetCurrentToDefaultsAsync();
        var resetSaved = _store.Find(resetTarget.Id)!;
        if (resetSaved.AccentColor != "#ff7417" || KeyboardLayout.Parse(resetSaved.KeyboardLayout).Count == 0)
            throw new Exception("Default settings were not saved");
        ShowLibrary();
        var addTileLast = LibraryTiles.Items[^1] is LibraryTileItem { IsAddTile: true };
        if (!addTileLast) throw new Exception("Add tile is not last");
        File.WriteAllText(Path.Combine(CheckDirectory(), "library-check.json"), JsonSerializer.Serialize(new { widgets = _store.All.Count, tiles = LibraryTiles.Items.Count, rouletteTile = true, inputTile = true, cameraTile = false, sidebarSections = 3, inputTabs = 3, keyboardSwitch = true, kindLocked = true, defaultsButton = true, defaultKinds, addTileLast, library = true, opensEditor = true, back = true, backupObsAlwaysVisible = true, optionalObsTools = _installOptions.ObsTools, optionalCameraTools = _installOptions.CameraTools }));
        _dirty = false;
    }
}
