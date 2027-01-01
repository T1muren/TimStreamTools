using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;
using TimStreamTools.Models;
using TimStreamTools.Services;

namespace TimStreamTools;

public partial class MainWindow : Window
{
    private readonly WidgetStore _store = new();
    private readonly MusicService _music = new();
    private readonly DbdCatalogService _dbd = new();
    private readonly TimeWidgetService _time = new();
    private readonly WidgetControlService _widgetControls = new();
    private readonly ObsRefreshService _obsRefresh = new();
    private readonly RouletteService _roulette;
    private readonly DispatcherTimer _musicTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly LocalWidgetServer _server;
    private readonly bool _checkMode;
    private readonly InstallOptions _installOptions = InstallOptions.Load();
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private WidgetDefinition? _current;
    private bool _loading, _dirty, _closing, _closed, _webReady, _allowExit;
    private Task? _previewRecoveryTask;
    private Task? _previewActivationTask;
    private bool _previewWanted;
    private bool _previewUiReady;
    private int _previewInitializationAttempt;
    private bool _musicDemo;
    private bool _musicAnimationChoices;
    private System.Windows.Forms.NotifyIcon? _trayIcon;

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    public MainWindow(bool checkMode = false, bool navigationCheck = false)
    {
        InitializeComponent();
        var styleTab = SettingsTabs.Items.OfType<TabItem>().FirstOrDefault(tab => tab.Header?.ToString() == "Стиль");
        if (styleTab is not null)
        {
            SettingsTabs.Items.Remove(styleTab);
            SettingsTabs.Items.Insert(0, styleTab);
        }
        CameraSectionButton.Visibility = _installOptions.CameraTools ? Visibility.Visible : Visibility.Collapsed;
        RefreshObsButton.Visibility = _installOptions.ObsTools ? Visibility.Visible : Visibility.Collapsed;
        ObsWebSocketPanel.Visibility = _installOptions.ObsTools ? Visibility.Visible : Visibility.Collapsed;
        FindObsHtmlButton.Visibility = _installOptions.ObsTools ? Visibility.Visible : Visibility.Collapsed;
        ObsScriptsSectionButton.Visibility = Visibility.Visible;
        _roulette = new RouletteService(_store, _dbd);
        _server = new LocalWidgetServer(_store, _music, _roulette, _dbd, _time, _widgetControls);
        InitializeMusicColors();
        InitializeInputEditor();
        InitializeKeyboardEditor();
        InitializeClockEditor();
        InitializeRouletteEditor();
        KindBox.Items.Add(new ComboBoxItem { Content = KeyboardRenderer.Kind });
        KindBox.Items.Add(new ComboBoxItem { Content = MusicRenderer.SpotifyKind });
        KindBox.Items.Add(new ComboBoxItem { Content = ClockRenderer.Kind });
        KindBox.Items.Add(new ComboBoxItem { Content = RouletteKinds.Killer });
        KindBox.Items.Add(new ComboBoxItem { Content = RouletteKinds.Survivor });
        KindBox.Items.Add(new ComboBoxItem { Content = RouletteKinds.Viewer });
        KindBox.Items.Add(new ComboBoxItem { Content = RouletteKinds.Games });
        KindBox.Items.Add(new ComboBoxItem { Content = RouletteKinds.Fortune });
        KindBox.Items.Add(new ComboBoxItem { Content = CustomHtmlRenderer.Kind });
        AccentPickerButton.Content = new System.Windows.Controls.Image { Source = ColorWheelDialog.CreateWheelBitmap(30, 1), Width = 30, Height = 30 };
        _checkMode = checkMode;
        SourceInitialized += (_, _) => { int dark = 1; DwmSetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(this).Handle, 20, ref dark, 4); };
        if (!navigationCheck) Loaded += MainWindow_Loaded;
        InitializeStudioSettings();
        if (!navigationCheck) { Closing += MainWindow_Closing; InitializeTrayIcon(); }
        foreach (var box in new[] { NameBox, HeaderBox, MainBox, CounterWinsLabelBox, CounterLossesLabelBox, SubBox, AccentBox, WidthBox, HeightBox, GoalCurrentBox, GoalTargetBox })
            box.TextChanged += (_, _) => Changed();
        KindBox.SelectionChanged += (_, _) => Changed();
        AnimationBox.SelectionChanged += (_, _) => Changed();
        ProgressSlider.ValueChanged += (_, _) => Changed();
        _debounce.Tick += async (_, _) =>
        {
            _debounce.Stop();
            if (_dirty && !SaveCurrent()) return;
            await RefreshPreview(false);
        };
        _musicTimer.Tick += (_, _) => { UpdateMusicStatus(); UpdateInputStatus(); UpdateRouletteStatus(); };
        _obsHtmlTimer.Tick += async (_, _) => await UpdateObsHtmlWarningAsync();
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _dbd.StartAutoUpdate();
        _musicTimer.Start();
        try
        {
            await _server.StartAsync();
            ServerDot.Fill = new SolidColorBrush(Color.FromRgb(111, 208, 163));
            ServerStatus.Text = "Готово к работе";
            if (!_checkMode && _installOptions.ObsTools) _ = UpdateObsWebSocketStatusAsync(false);
        }
        catch (Exception ex)
        {
            ShowError("Не удалось открыть локальную ссылку. Возможно, порт занят другой программой. " + ex.GetBaseException().Message);
            ServerStatus.Text = "Ссылка OBS недоступна";
            ServerDot.Fill = Brushes.Salmon;
        }
        ReloadList();
        if (!_checkMode)
        {
            _obsHtmlTimer.Start();
            _ = UpdateObsHtmlWarningAsync();
        }
        if (WidgetList.Items.Count > 0)
        {
            WidgetList.SelectedItem = Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_FORTUNE") == "1"
                ? WidgetList.Items.Cast<WidgetDefinition>().FirstOrDefault(w => w.Kind == RouletteKinds.Fortune) ?? WidgetList.Items[0]
                : Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_ROULETTE") == "1" || Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_TASK_EDITOR") == "1" || Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_GAME_ROULETTE") == "1"
                ? WidgetList.Items.Cast<WidgetDefinition>().FirstOrDefault(w => RouletteKinds.IsGroupedRoulette(w.Kind)) ?? WidgetList.Items[0]
                : Environment.GetCommandLineArgs().Contains("--music")
                ? WidgetList.Items.Cast<WidgetDefinition>().FirstOrDefault(w => w.Kind == MusicRenderer.Kind) ?? WidgetList.Items[0]
                : Environment.GetCommandLineArgs().Contains("--gamepad") ? WidgetList.Items.Cast<WidgetDefinition>().FirstOrDefault(w=>w.Kind==GamepadRenderer.Kind) ?? WidgetList.Items[0]
                : Environment.GetCommandLineArgs().Contains("--keyboard") ? WidgetList.Items.Cast<WidgetDefinition>().FirstOrDefault(w=>w.Kind==KeyboardRenderer.Kind) ?? WidgetList.Items[0] : WidgetList.Items[0];
        }
        else SetEmpty();
        var directEditor = _checkMode || Environment.GetCommandLineArgs().Contains("--music") || Environment.GetCommandLineArgs().Contains("--gamepad") || Environment.GetCommandLineArgs().Contains("--keyboard");
        _previewUiReady = true;
        if (!directEditor) ShowLibrary();

        try
        {
            if (_checkMode || directEditor)
            {
                await ActivatePreviewBrowserAsync();
            }
            else
            {
                PreviewMessage.Text = "Откройте виджет, чтобы запустить предпросмотр";
                PreviewMessage.Visibility = Visibility.Visible;
            }
        }
        catch (Exception ex)
        {
            PreviewMessage.Text = "Не удалось запустить предпросмотр";
            ShowError("Предпросмотр WebView2 недоступен. Установите или восстановите Microsoft Edge WebView2 Runtime. Остальные локальные ссылки продолжат работать. Подробности: " + ex.GetBaseException().Message);
        }

        if (Environment.GetCommandLineArgs().Contains("--shutdown-check", StringComparer.OrdinalIgnoreCase))
        {
            _dirty = false;
            _allowExit = true;
            Close();
            return;
        }

        if (_checkMode)
        {
            if (Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_OBS_SCRIPTS") == "1")
            {
                try { await RunObsScriptChecks(); }
                catch (Exception ex)
                {
                    var dir = CheckDirectory();
                    Directory.CreateDirectory(dir);
                    File.WriteAllText(Path.Combine(dir, "failure.txt"), ex.ToString());
                }
                _dirty = false;
                Close();
                return;
            }
            if (Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_CONTROLS") == "1")
            {
                try { await RunWidgetControlChecks(); }
                catch (Exception ex)
                {
                    var dir = CheckDirectory();
                    Directory.CreateDirectory(dir);
                    File.WriteAllText(Path.Combine(dir, "failure.txt"), ex.ToString());
                }
                _dirty = false;
                Close();
                return;
            }
            if (Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_CLOCK") == "1")
            {
                try { await RunClockChecks(); }
                catch (Exception ex)
                {
                    var dir = CheckDirectory();
                    Directory.CreateDirectory(dir);
                    File.WriteAllText(Path.Combine(dir, "failure.txt"), ex.ToString());
                }
                _dirty = false;
                Close();
                return;
            }
            if (Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_GOAL") == "1")
            {
                try { await RunGoalChecks(); }
                catch (Exception ex)
                {
                    var dir = CheckDirectory();
                    Directory.CreateDirectory(dir);
                    File.WriteAllText(Path.Combine(dir, "failure.txt"), ex.ToString());
                }
                _dirty = false;
                Close();
                return;
            }
            try { if(Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_OBS_BACKUP")=="1") await RunObsBackupChecks(); else if(Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_CAMERA_OBS")=="1") await RunCameraObsChecks(); else if(Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_CREDITS")=="1") await RunCreditsLinkChecks(); else if(Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_MISSING_HTML")=="1") await RunMissingHtmlChecks(); else if(Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_LIVE_PREVIEW")=="1") await RunLivePreviewChecks(); else if(Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_DBD_CATALOG")=="1") await RunDbdCatalogChecks(); else if(Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_ALL_OBS")=="1") await RunAllObsRefreshCheck(); else if(Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_MUSIC_OBS")=="1") await RunMusicObsRefreshCheck(); else if(Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_ROULETTE_OBS")=="1") await RunRouletteObsRefreshCheck(); else if(Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_TASK_EDITOR")=="1") await RunTaskEditorChecks(); else if(Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_GAME_ROULETTE")=="1") await RunGameRouletteChecks(); else if(Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_FORTUNE")=="1") await RunFortuneWheelChecks(); else if(Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_KEYBOARD")=="1") await RunKeyboardChecks(); else if(Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_ROULETTE")=="1") await RunRouletteChecks(); else if(Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_OBS_COMMAND")=="1") await RunObsCommandChecks(); else if(Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_CUSTOM")=="1") await RunCustomHtmlChecks(); else if(Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_LIBRARY")=="1") await RunLibraryChecks(); else if(Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_MUSIC_COLORS")=="1") await RunMusicColorChecks(); else if(Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_MUSIC_APPEARANCE")=="1") await RunMusicAppearanceChecks(); else if(Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_INPUT")=="1") await RunInputChecks(); else await RunChecks(); }
            catch (Exception ex)
            {
                var dir = CheckDirectory();
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "failure.txt"), ex.ToString());
            }
            _dirty = false;
            Close();
        }
    }

    private void ShowError(string text) { ErrorText.Text = text; ErrorBanner.Visibility = Visibility.Visible; }

    private void OpenCameraDesigner_Click(object sender, RoutedEventArgs e)
    {
        var window = new CameraDesignerWindow { Owner = this };
        window.ShowDialog();
    }

    private void ConfigureMusicEditor(bool music)
    {
        if (music)
        {
            var selected = (KindBox.SelectedItem as ComboBoxItem)?.Content?.ToString();
            var wasLoading = _loading;
            _loading = true;
            for (var index = KindBox.Items.Count - 1; index >= 0; index--)
            {
                if (KindBox.Items[index] is ComboBoxItem item && !MusicRenderer.IsMusicKind(item.Content?.ToString()))
                    KindBox.Items.RemoveAt(index);
            }
            if (!KindBox.Items.Cast<ComboBoxItem>().Any(item => item.Content?.ToString() == MusicRenderer.Kind))
                KindBox.Items.Add(new ComboBoxItem { Content = MusicRenderer.Kind });
            if (!KindBox.Items.Cast<ComboBoxItem>().Any(item => item.Content?.ToString() == MusicRenderer.SpotifyKind))
                KindBox.Items.Add(new ComboBoxItem { Content = MusicRenderer.SpotifyKind });
            SelectCombo(KindBox, MusicRenderer.IsMusicKind(selected) ? selected! : MusicRenderer.Kind);
            _loading = wasLoading;
        }
        KindBox.IsEnabled = music;
        KindBox.ToolTip = music ? "Выберите музыкальный сервис" : "Вид закреплён при создании виджета";
        if (KindBox.Parent is StackPanel stylePanel)
        {
            var kindIndex = stylePanel.Children.IndexOf(KindBox);
            if (kindIndex >= 0 && kindIndex + 1 < stylePanel.Children.Count && stylePanel.Children[kindIndex + 1] is TextBlock hint)
                hint.Text = music ? "♫ Музыкальный сервис можно менять" : "🔒 Вид закреплён и не меняется";
        }
        MusicStatusPanel.Visibility = music ? Visibility.Visible : Visibility.Collapsed;
        foreach (var element in new FrameworkElement[] { MainBox, SubBox, MainTextLabel, SubTextLabel }) element.Visibility = music ? Visibility.Collapsed : Visibility.Visible;
        ConfigureAnimationChoices(music);
        AnimationBox.IsEnabled = true;
        MusicAppearanceTest.Visibility = music ? Visibility.Visible : Visibility.Collapsed;
        _musicColorsPanel.Visibility = music ? Visibility.Visible : Visibility.Collapsed;
        _musicLayoutPanel.Visibility = music ? Visibility.Visible : Visibility.Collapsed;
        PreviewTestButton.Content = music ? "♫  Показать пример" : "↻  Проиграть анимацию";
        var service = MusicRenderer.ServiceName((KindBox.SelectedItem as ComboBoxItem)?.Content?.ToString());
        MusicServiceTitle.Text = $"♫  {service.ToUpperInvariant()}";
        TextHelp.Text = music ? $"Название трека, исполнитель и обложка берутся автоматически из приложения {service}. На паузе карточка остаётся, без трека — скрывается. Звук по-прежнему захватывает OBS." : "Например: ник зрителя и приветствие.";
        PreviewHint.Text = music ? "Живой источник OBS · тот же трек, который сейчас виден на стриме" : "Живой источник OBS · здесь всегда показано то же, что и на стриме";
        UpdateMusicStatus();
        ConfigureInputEditor();
        ConfigureKeyboardEditor((KindBox.SelectedItem as ComboBoxItem)?.Content?.ToString());
        ConfigureClockEditor((KindBox.SelectedItem as ComboBoxItem)?.Content?.ToString());
    }

    private void UpdateMusicStatus()
    {
        if (EditorView.Visibility != Visibility.Visible || MusicStatusPanel.Visibility != Visibility.Visible) return;
        var kind = (KindBox.SelectedItem as ComboBoxItem)?.Content?.ToString();
        var service = MusicRenderer.ServiceName(kind);
        var state = _music.State(MusicRenderer.Provider(kind));
        var available = state["available"]?.GetValue<bool>() == true;
        MusicConnection.Text = available ? (state["status"]?.GetValue<string>() == "Playing" ? "●  Сейчас играет" : "Ⅱ  На паузе") : "Ожидаем трек";
        MusicTrack.Text = available ? $"{state["title"]}\n{state["artist"]}" : state["error"]?.GetValue<string>() ?? $"Откройте приложение {service} и включите песню. Вход в аккаунт здесь не нужен.";
    }

    private async void ReconnectMusic_Click(object sender, RoutedEventArgs e)
    {
        _music.Restart(); UpdateMusicStatus(); await RefreshPreview(false);
    }
    private static string CheckDirectory() => Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_DIR") ?? AppContext.BaseDirectory;

    private async void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_checkMode && !_allowExit)
        {
            var choice = ThemedDialog.ConfirmCloseBehavior(this);
            if (choice == ThemedDialogChoice.Cancel)
            {
                e.Cancel = true;
                return;
            }
            if (choice == ThemedDialogChoice.Secondary)
            {
                e.Cancel = true;
                MinimizeToTray();
                return;
            }
            _allowExit = true;
        }
        if (_closed) return;
        e.Cancel = true;
        if (_closing || !ConfirmLeave()) return;
        _closing = true;
        _debounce.Stop();
        _musicTimer.Stop();
        _obsHtmlTimer.Stop();
        _music.Dispose();
        try { PreviewBrowser.Dispose(); } catch { }
        try { await _server.DisposeAsync(); }
        catch (Exception ex)
        {
            try { File.AppendAllText(Path.Combine(AppDataPaths.DataDirectory, "shutdown.log"), $"{DateTimeOffset.Now:O}\t{ex}{Environment.NewLine}"); }
            catch { }
        }
        _closed = true;
        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }
        Environment.Exit(0);
    }

    private void InitializeTrayIcon()
    {
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app-icon.ico");
        _trayIcon = new System.Windows.Forms.NotifyIcon
        {
            Text = "Tim Stream Tools — виджеты работают",
            Icon = File.Exists(iconPath) ? new System.Drawing.Icon(iconPath) : System.Drawing.SystemIcons.Application,
            Visible = false
        };
        var menu = new System.Windows.Forms.ContextMenuStrip();
        var open = new System.Windows.Forms.ToolStripMenuItem("Открыть");
        open.Click += (_, _) => Dispatcher.Invoke(RestoreFromTray);
        var exit = new System.Windows.Forms.ToolStripMenuItem("Закрыть программу");
        exit.Click += (_, _) => Dispatcher.Invoke(() => { _allowExit = true; Show(); Close(); });
        menu.Items.Add(open);
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add(exit);
        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(RestoreFromTray);
    }

    private void MinimizeToTray()
    {
        ReleasePreviewBrowserResources();
        Hide();
        ShowInTaskbar = false;
        if (_trayIcon is not null) _trayIcon.Visible = true;
        FooterStatus.Text = "Программа в трее · виджеты продолжают работать";
    }

    private void RestoreFromTray()
    {
        if (_trayIcon is not null) _trayIcon.Visible = false;
        ShowInTaskbar = true;
        Show();
        WindowState = WindowState.Normal;
        Activate();
        if (_previewUiReady && EditorView.Visibility == Visibility.Visible) _ = ActivatePreviewBrowserAsync();
    }

    private async Task InitializePreviewBrowserAsync()
    {
        var cacheName = _previewInitializationAttempt == 0
            ? "preview-cache"
            : $"preview-cache-recovery-{Environment.ProcessId}-{_previewInitializationAttempt}";
        var options = _checkMode
            ? new CoreWebView2EnvironmentOptions("--use-angle=swiftshader --enable-unsafe-swiftshader")
            : new CoreWebView2EnvironmentOptions("--disable-gpu --disable-gpu-compositing");
        var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(AppDataPaths.DataDirectory, cacheName), options);
        await PreviewBrowser.EnsureCoreWebView2Async(env);
        PreviewBrowser.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
        PreviewBrowser.CoreWebView2.Settings.AreDevToolsEnabled = _checkMode;
        PreviewBrowser.CoreWebView2.Settings.IsStatusBarEnabled = false;
        PreviewBrowser.CoreWebView2.NewWindowRequested += (_, args) => args.Handled = true;
        PreviewBrowser.CoreWebView2.WebMessageReceived += (_, args) => HandleKeyboardWebMessage(args);
        PreviewBrowser.CoreWebView2.ProcessFailed += (_, args) =>
        {
            try
            {
                File.AppendAllText(Path.Combine(AppDataPaths.DataDirectory, "webview2-recovery.log"),
                    $"{DateTimeOffset.Now:O}\tkind={args.ProcessFailedKind}\treason={args.Reason}\texit={args.ExitCode}\t{args.ProcessDescription}{Environment.NewLine}");
            }
            catch { }
            var mustRecreate = args.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited
                or CoreWebView2ProcessFailedKind.RenderProcessExited
                or CoreWebView2ProcessFailedKind.FrameRenderProcessExited;
            if (mustRecreate && !_closing && _previewRecoveryTask is null)
                _previewRecoveryTask = RecoverPreviewBrowserAsync();
        };
        _webReady = true;
    }

    private async Task StartPreviewBrowserWithRetryAsync()
    {
        Exception? lastError = null;
        var firstAttempt = _previewInitializationAttempt;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            _previewInitializationAttempt = firstAttempt + attempt;
            try { await InitializePreviewBrowserAsync(); return; }
            catch (Exception ex)
            {
                lastError = ex;
                ReplacePreviewBrowserControl();
                await Task.Delay(350);
            }
        }
        throw new InvalidOperationException("Microsoft Edge WebView2 не удалось запустить после трёх попыток.", lastError);
    }

    private void ReplacePreviewBrowserControl()
    {
        _webReady = false;
        var old = PreviewBrowser;
        if (old.Parent is not Panel parent) throw new InvalidOperationException("Не удалось пересоздать окно предпросмотра.");
        var index = parent.Children.IndexOf(old);
        parent.Children.Remove(old);
        old.Dispose();
        PreviewBrowser = new WebView2
        {
            Visibility = Visibility.Hidden,
            DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 25, 28, 34)
        };
        parent.Children.Insert(Math.Max(0, index), PreviewBrowser);
    }

    private Task ActivatePreviewBrowserAsync()
    {
        if (!StudioPreviewAllowed) return Task.CompletedTask;
        _previewWanted = true;
        if (_webReady)
        {
            PreviewBrowser.Visibility = Visibility.Visible;
            PreviewMessage.Visibility = Visibility.Collapsed;
            return RefreshPreview(false);
        }
        return _previewActivationTask ??= ActivatePreviewBrowserCoreAsync();
    }

    private async Task ActivatePreviewBrowserCoreAsync()
    {
        try
        {
            PreviewMessage.Text = "Запускаем безопасный предпросмотр…";
            PreviewMessage.Visibility = Visibility.Visible;
            await StartPreviewBrowserWithRetryAsync();
            if (_previewWanted && StudioPreviewAllowed && EditorView.Visibility == Visibility.Visible)
            {
                PreviewBrowser.Visibility = Visibility.Visible;
                await RefreshPreview(false);
            }
        }
        catch (Exception ex)
        {
            PreviewMessage.Text = "Предпросмотр временно недоступен";
            ActionStatus.Text = "WebView2 запустить не удалось: " + ex.GetBaseException().Message;
        }
        finally
        {
            _previewActivationTask = null;
            if (!_previewWanted) ReleasePreviewBrowserResources();
        }
    }

    private void ReleasePreviewBrowserResources()
    {
        _previewWanted = false;
        PreviewBrowser.Visibility = Visibility.Hidden;
        if (_checkMode || _previewActivationTask is not null || !_webReady) return;
        ReplacePreviewBrowserControl();
        PreviewMessage.Text = "Откройте виджет, чтобы запустить предпросмотр";
        PreviewMessage.Visibility = Visibility.Visible;
    }

    private async Task RecoverPreviewBrowserAsync()
    {
        _webReady = false;
        try
        {
            PreviewMessage.Text = "Перезапускаем предпросмотр…";
            PreviewMessage.Visibility = Visibility.Visible;
            ReplacePreviewBrowserControl();
            await Task.Delay(250);
            _previewInitializationAttempt++;
            await StartPreviewBrowserWithRetryAsync();
            PreviewMessage.Text = "Готовим предпросмотр…";
            await RefreshPreview(false);
        }
        catch (Exception ex)
        {
            PreviewMessage.Text = "Предпросмотр временно недоступен";
            ActionStatus.Text = "WebView2 перезапустить не удалось: " + ex.GetBaseException().Message;
        }
        finally { _previewRecoveryTask = null; }
    }

    private bool ConfirmLeave()
    {
        if (!_dirty) return true;
        var reply = ThemedDialog.ConfirmUnsaved(this);
        if (reply == ThemedDialogChoice.Cancel) return false;
        if (reply == ThemedDialogChoice.Primary) return SaveCurrent();
        _dirty = false;
        return true;
    }

    private void ReloadList(string? selectId = null)
    {
        _loading = true;
        var items = _store.All.ToList();
        var sidebarItems = new List<WidgetDefinition>();
        var sidebarRouletteAdded = false;
        var sidebarInputAdded = false;
        foreach (var widget in items)
        {
            if (RouletteKinds.IsGroupedRoulette(widget.Kind))
            {
                if (!sidebarRouletteAdded)
                {
                    sidebarItems.Add(items.FirstOrDefault(x => x.Kind == RouletteKinds.Killer) ?? widget);
                    sidebarRouletteAdded = true;
                }
                continue;
            }
            if (InputWidgetKinds.IsGrouped(widget.Kind))
            {
                if (!sidebarInputAdded)
                {
                    sidebarItems.Add(items.FirstOrDefault(x => x.Kind == GamepadRenderer.Kind) ?? widget);
                    sidebarInputAdded = true;
                }
                continue;
            }
            sidebarItems.Add(widget);
        }
        WidgetList.ItemsSource = sidebarItems;
        var tiles = new List<LibraryTileItem>();
        var rouletteAdded = false;
        var inputAdded = false;
        foreach (var widget in items)
        {
            if (RouletteKinds.IsGroupedRoulette(widget.Kind))
            {
                if (!rouletteAdded)
                {
                    var anchor = items.FirstOrDefault(x => x.Kind == RouletteKinds.Killer) ?? widget;
                    tiles.Add(new LibraryTileItem { Widget = anchor, IsRouletteGroup = true });
                    rouletteAdded = true;
                }
                continue;
            }
            if (InputWidgetKinds.IsGrouped(widget.Kind))
            {
                if (!inputAdded)
                {
                    var anchor = items.FirstOrDefault(x => x.Kind == GamepadRenderer.Kind) ?? widget;
                    tiles.Add(new LibraryTileItem { Widget = anchor, IsInputGroup = true });
                    inputAdded = true;
                }
                continue;
            }
            tiles.Add(new LibraryTileItem { Widget = widget });
        }
        LibraryCount.Text = items.Count + " виджетов";
        tiles.Add(new LibraryTileItem());
        LibraryTiles.ItemsSource = tiles;
        if (selectId != null)
        {
            var selected = items.FirstOrDefault(x => x.Id == selectId);
            WidgetList.SelectedItem = selected is not null && RouletteKinds.IsGroupedRoulette(selected.Kind)
                ? sidebarItems.FirstOrDefault(x => RouletteKinds.IsGroupedRoulette(x.Kind))
                : selected is not null && InputWidgetKinds.IsGrouped(selected.Kind)
                    ? sidebarItems.FirstOrDefault(x => InputWidgetKinds.IsGrouped(x.Kind))
                : sidebarItems.FirstOrDefault(x => x.Id == selectId);
        }
        _loading = false;
    }

    private async void WidgetList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || WidgetList.SelectedItem is not WidgetDefinition next) return;
        if (_current?.Id == next.Id) return;
        if (!ConfirmLeave())
        {
            _loading = true;
            WidgetList.SelectedItem = WidgetList.Items.Cast<WidgetDefinition>().FirstOrDefault(x => x.Id == _current?.Id);
            _loading = false;
            return;
        }
        _current = _store.Find(next.Id);
        if (_current == null) return;
        LoadEditor(_current);
        ShowEditor();
        WidgetList.ScrollIntoView(WidgetList.SelectedItem);
        await RefreshPreview(false);
    }

    private void LoadEditor(WidgetDefinition widget)
    {
        _loading = true;
        _debounce.Stop();
        EditorTitle.Text = widget.Name;
        NameBox.Text = widget.Name;
        HeaderBox.Text = widget.Header;
        MainBox.Text = widget.MainText;
        var counterLabels = ResolveCounterLabels(widget);
        CounterWinsLabelBox.Text = counterLabels.Wins;
        CounterLossesLabelBox.Text = counterLabels.Losses;
        SubBox.Text = widget.SubText;
        AccentBox.Text = widget.AccentColor;
        LoadMusicColors(widget);
        LoadMusicLayout(widget);
        WidthBox.Text = widget.Width.ToString();
        HeightBox.Text = widget.Height.ToString();
        var (goalCurrent, goalTarget) = ResolveGoalValues(widget);
        GoalCurrentBox.Text = goalCurrent.ToString();
        GoalTargetBox.Text = goalTarget.ToString();
        ProgressSlider.Value = widget.Kind == "Полоса цели" ? CalculateGoalProgress(goalCurrent, goalTarget) : widget.Progress;
        SelectCombo(KindBox, widget.Kind);
        ConfigureAnimationChoices(MusicRenderer.IsMusicKind(widget.Kind));
        SelectCombo(AnimationBox, MusicRenderer.IsMusicKind(widget.Kind) ? MusicRenderer.NormalizeAppearance(widget.Animation) : widget.Animation);
        LoadInputEditor(widget);
        LoadKeyboardEditor(widget);
        LoadClockEditor(widget);
        LoadRouletteEditor(widget);
        SettingsTabs.IsEnabled = true;
        _loading = false;
        _dirty = false;
        ActionStatus.Text = "Все изменения сохранены";
        SaveButton.IsEnabled = false;
        ObsButton.IsEnabled = _server.IsRunning;
        UpdateSize(widget);
        ConfigureMusicEditor(MusicRenderer.IsMusicKind(widget.Kind));
        ConfigureRouletteEditor(widget.Kind);
        ConfigureKeyboardEditor(widget.Kind);
        ConfigureInputModeTabs(widget.Kind);
        ConfigureClockEditor(widget.Kind);
        ConfigureCounterEditor(widget.Kind);
        var supportsControl = widget.Kind == ClockRenderer.Kind || widget.Kind == MatchCounterRenderer.Kind || RouletteKinds.IsRoulette(widget.Kind);
        WidgetQuickControls.Visibility = supportsControl ? Visibility.Visible : Visibility.Collapsed;
        QuickActionButton.Content = widget.Kind == ClockRenderer.Kind ? "Управлять временем" : widget.Kind == MatchCounterRenderer.Kind ? "Управлять счётом" : widget.Kind == RouletteKinds.Fortune ? "Крутить колесо" : "Крутить рулетку";
        if (supportsControl)
        {
            var runtime = _widgetControls.Snapshot(widget);
            QuickShowButton.Style = (Style)FindResource(runtime.Visible ? "Primary" : typeof(Button));
            QuickHideButton.Style = (Style)FindResource(runtime.Visible ? typeof(Button) : "Primary");
        }
        if(widget.Kind == KeyboardRenderer.Kind) SettingsTabs.SelectedItem = _keyboardTab;
        else if(widget.Kind == ClockRenderer.Kind) SettingsTabs.SelectedItem = _clockTab;
        else if(IsInputKind(widget.Kind)) SettingsTabs.SelectedItem=_inputTab;
        else if (RouletteKinds.IsRoulette(widget.Kind)) SettingsTabs.SelectedItem = _rouletteTab;
    }

    private static void SelectCombo(ComboBox combo, string value)
    {
        var item = combo.Items.Cast<ComboBoxItem>().FirstOrDefault(x => (string?)x.Content == value);
        if (item is null)
        {
            item = new ComboBoxItem { Content = value };
            combo.Items.Add(item);
        }
        combo.SelectedItem = item;
    }

    private WidgetDefinition ReadEditor()
    {
        if (_current == null) throw new InvalidOperationException("Сначала создайте виджет.");
        if (!int.TryParse(WidthBox.Text, out var width) || width is < 320 or > 2560) throw new InvalidOperationException("Ширина: от 320 до 2560 px.");
        if (!int.TryParse(HeightBox.Text, out var height) || height is < 120 or > 1440) throw new InvalidOperationException("Высота: от 120 до 1440 px.");
        if (string.IsNullOrWhiteSpace(NameBox.Text)) throw new InvalidOperationException("Введите название виджета.");
        if (!Regex.IsMatch(AccentBox.Text.Trim(), "^#[0-9a-fA-F]{6}$")) throw new InvalidOperationException("Цвет: # и шесть символов, например #FF7417.");
        ValidateMusicColors();
        var goalCurrent = _current.GoalCurrent;
        var goalTarget = _current.GoalTarget;
        var subText = SubBox.Text.Trim();
        var progress = (int)ProgressSlider.Value;
        if (_current.Kind == "Полоса цели")
        {
            if (!int.TryParse(GoalCurrentBox.Text, out goalCurrent) || goalCurrent < 0)
                throw new InvalidOperationException("Сейчас: введите целое число от 0.");
            if (!int.TryParse(GoalTargetBox.Text, out goalTarget) || goalTarget < 1)
                throw new InvalidOperationException("Цель: введите целое число от 1.");
            subText = $"{goalCurrent} / {goalTarget}";
            progress = CalculateGoalProgress(goalCurrent, goalTarget);
        }
        var stored = _store.Find(_current.Id) ?? _current;
        var counterWinsLabel = _current.Kind == MatchCounterRenderer.Kind ? CounterWinsLabelBox.Text.Trim() : stored.CounterWinsLabel;
        var counterLossesLabel = _current.Kind == MatchCounterRenderer.Kind ? CounterLossesLabelBox.Text.Trim() : stored.CounterLossesLabel;
        var mainText = _current.Kind == MatchCounterRenderer.Kind ? $"{counterWinsLabel} / {counterLossesLabel}" : MainBox.Text.Trim();
        var selectedKind = (KindBox.SelectedItem as ComboBoxItem)?.Content?.ToString();
        var result = new WidgetDefinition
        {
            Id = _current.Id, Name = NameBox.Text.Trim(), Header = HeaderBox.Text.Trim(),
            MainText = mainText, SubText = subText, AccentColor = AccentBox.Text.Trim(),
            MusicBarStart = _barStart.Text.Trim(), MusicBarEnd = _barEnd.Text.Trim(),
            MusicBarBackground = _barBackground.Text.Trim(), MusicTimeColor = _timeColor.Text.Trim(),
            MusicGlowColor = _musicGlow.Text.Trim(), MusicGlowFromCover = _musicGlowFromCover.IsChecked == true,
            MusicLayout = ((ComboBoxItem)_musicLayout.SelectedItem).Content.ToString()!,
            Width = width, Height = height, Progress = progress, GoalCurrent = goalCurrent, GoalTarget = goalTarget,
            GamepadPlayer = _playerBox.SelectedIndex-1, GamepadDeadzone = (int)_deadzoneSlider.Value, GamepadHideDisconnected = _disconnectBox.SelectedIndex==0,
            PedalDevice = _pedalDeviceBox.SelectedIndex, PedalAxis = _pedalAxisBox.SelectedIndex, PedalSwap = _pedalSwapBox.SelectedIndex==1,
            KeyboardLayout = _current.KeyboardLayout,
            Kind = MusicRenderer.IsMusicKind(_current.Kind) && MusicRenderer.IsMusicKind(selectedKind) ? selectedKind! : _current.Kind,
            Animation = ((ComboBoxItem)AnimationBox.SelectedItem).Content.ToString()!,
            CustomHtmlEntry = _current.CustomHtmlEntry,
            CustomHtmlSourcePath = _current.CustomHtmlSourcePath,
            CounterWins = stored.CounterWins,
            CounterLosses = stored.CounterLosses,
            CounterHistory = stored.CounterHistory,
            CounterWinsLabel = counterWinsLabel,
            CounterLossesLabel = counterLossesLabel,
            RouletteTriggerMode = _current.RouletteTriggerMode,
            RouletteRewardTitle = _current.RouletteRewardTitle,
            RoulettePointCost = _current.RoulettePointCost,
            RouletteDonationMinimum = _current.RouletteDonationMinimum,
            RouletteShowSeconds = _current.RouletteShowSeconds,
            RouletteItems = _current.RouletteItems
        };
        ReadKeyboardEditor(result);
        ReadClockEditor(result);
        ReadRouletteEditor(result);
        return result;
    }

    private void Changed()
    {
        if (_loading || _current == null) return;
        _dirty = true;
        SaveButton.IsEnabled = true;
        ActionStatus.Text = "Есть несохранённые изменения";
        GoalSettings.Visibility = (KindBox.SelectedItem as ComboBoxItem)?.Content?.ToString() == "Полоса цели" ? Visibility.Visible : Visibility.Collapsed;
        _debounce.Stop(); _debounce.Start();
        ConfigureMusicEditor(MusicRenderer.IsMusicKind((KindBox.SelectedItem as ComboBoxItem)?.Content?.ToString()));
        ConfigureRouletteEditor((KindBox.SelectedItem as ComboBoxItem)?.Content?.ToString());
        ConfigureClockEditor((KindBox.SelectedItem as ComboBoxItem)?.Content?.ToString());
        ConfigureCounterEditor((KindBox.SelectedItem as ComboBoxItem)?.Content?.ToString());
    }

    private void ConfigureCounterEditor(string? kind)
    {
        var counter = kind == MatchCounterRenderer.Kind;
        CounterLabelsPanel.Visibility = counter ? Visibility.Visible : Visibility.Collapsed;
        if (!counter) return;
        MainTextLabel.Visibility = Visibility.Collapsed;
        MainBox.Visibility = Visibility.Collapsed;
        TextHelp.Text = "Каждая подпись редактируется отдельно и сразу отображается над своим числом.";
    }

    private static (string Wins, string Losses) ResolveCounterLabels(WidgetDefinition widget)
    {
        var parts = (widget.MainText ?? "").Split('/', 2, StringSplitOptions.TrimEntries);
        var wins = string.IsNullOrWhiteSpace(widget.CounterWinsLabel)
            ? parts.Length > 0 && !string.IsNullOrWhiteSpace(parts[0]) ? parts[0] : "ПОБЕДЫ"
            : widget.CounterWinsLabel;
        var losses = string.IsNullOrWhiteSpace(widget.CounterLossesLabel)
            ? parts.Length > 1 && !string.IsNullOrWhiteSpace(parts[1]) ? parts[1] : "ПОРАЖЕНИЯ"
            : widget.CounterLossesLabel;
        return (wins, losses);
    }

    private static (int Current, int Target) ResolveGoalValues(WidgetDefinition widget)
    {
        if (widget.GoalTarget > 0) return (Math.Max(0, widget.GoalCurrent), widget.GoalTarget);
        var match = Regex.Match(widget.SubText ?? "", @"(?<current>\d+)\s*/\s*(?<target>\d+)");
        if (match.Success && int.TryParse(match.Groups["current"].Value, out var current) &&
            int.TryParse(match.Groups["target"].Value, out var target) && target > 0)
            return (current, target);
        return (Math.Clamp(widget.Progress, 0, 100), 100);
    }

    private static int CalculateGoalProgress(int current, int target) =>
        target <= 0 ? 0 : Math.Clamp((int)Math.Round(current * 100d / target), 0, 100);


    private void UpdateSize(WidgetDefinition widget)
    {
        CanvasSize.Text = $"{widget.Width} × {widget.Height} px";
        ObsSize.Text = $"Размер в OBS\n{widget.Width} × {widget.Height} px";
        GoalSettings.Visibility = widget.Kind == "Полоса цели" ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task RefreshPreview(bool replay)
    {
        if (!_webReady || _current == null || !StudioPreviewAllowed) return;
        try
        {
            var draft = ReadEditor();
            UpdateSize(draft);
            EditorTitle.Text = draft.Name;
            PreviewBrowser.Visibility = EditorView.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Hidden;
            PreviewMessage.Visibility = Visibility.Collapsed;
            if (!replay && !(MusicRenderer.IsMusicKind(draft.Kind) && _dirty))
            {
                _musicDemo = false;
                PreviewTestButton.Content = MusicRenderer.IsMusicKind(draft.Kind) ? "♫  Показать пример" : "↻  Проиграть анимацию";
                if (draft.Kind == KeyboardRenderer.Kind)
                {
                    await RefreshKeyboardPreview(draft, false);
                    return;
                }
                var path = RouletteKinds.IsGroupedRoulette(draft.Kind)
                    ? "/roulette/overlay"
                    : $"/widget/{Uri.EscapeDataString(draft.Id)}";
                PreviewBrowser.Source = new Uri($"{_server.BaseUrl}{path}?studio={DateTime.UtcNow.Ticks}");
                return;
            }
            if (RouletteKinds.IsRoulette(draft.Kind))
            {
                var spin = _roulette.CreatePreviewSpin(draft, "Тестовый зритель", "Тест предпросмотра", replay && draft.Kind == RouletteKinds.Fortune);
                PreviewBrowser.NavigateToString(WidgetSeason.Render(RouletteRenderer.Render(draft, spin, _server.BaseUrl), listen: false));
            }
            else if (draft.Kind == KeyboardRenderer.Kind) await RefreshKeyboardPreview(draft, replay);
            else if (IsInputKind(draft.Kind)) await RefreshInputPreview(draft,replay);
            else if (draft.Kind == ClockRenderer.Kind)
                PreviewBrowser.NavigateToString(WidgetSeason.Render(ClockRenderer.Render(draft).Replace("<head>", $"<head><base href=\"{_server.BaseUrl}/\">"), listen: false));
            else if (draft.Kind == MatchCounterRenderer.Kind)
                PreviewBrowser.Source = new Uri($"{_server.BaseUrl}/widget/{draft.Id}?v={DateTime.UtcNow.Ticks}");
            else if (MusicRenderer.IsMusicKind(draft.Kind))
            {
                if (replay)
                {
                    if (!_musicDemo)
                    {
                        await PreviewBrowser.ExecuteScriptAsync("window.showDemo && window.showDemo()");
                        _musicDemo = true;
                        PreviewTestButton.Content = "↩  К живому треку";
                        return;
                    }
                }
                _musicDemo = false;
                PreviewTestButton.Content = "♫  Показать пример";
                PreviewBrowser.Source = new Uri($"{_server.BaseUrl}/music/preview/{draft.Id}?kind={Uri.EscapeDataString(draft.Kind)}&header={Uri.EscapeDataString(draft.Header)}&accent={Uri.EscapeDataString(draft.AccentColor)}&appearance={Uri.EscapeDataString(draft.Animation)}&barStart={Uri.EscapeDataString(draft.MusicBarStart)}&barEnd={Uri.EscapeDataString(draft.MusicBarEnd)}&barBg={Uri.EscapeDataString(draft.MusicBarBackground)}&timeColor={Uri.EscapeDataString(draft.MusicTimeColor)}&glow={Uri.EscapeDataString(draft.MusicGlowColor)}&glowFromCover={draft.MusicGlowFromCover}&layout={Uri.EscapeDataString(draft.MusicLayout)}&v={DateTime.UtcNow.Ticks}");
            }
            else if (draft.Kind == CustomHtmlRenderer.Kind) PreviewBrowser.Source = new Uri($"{_server.BaseUrl}/widget/{draft.Id}?v={DateTime.UtcNow.Ticks}");
            else PreviewBrowser.NavigateToString(WidgetSeason.Render(WidgetRenderer.RenderPreview(draft, replay), listen: false));
            await Task.CompletedTask;
        }
        catch (Exception ex) { ActionStatus.Text = ex.Message; }
    }

    private bool SaveCurrent()
    {
        try
        {
            var widget = ReadEditor();
            _store.Save(widget);
            _current = widget;
            ReloadList(widget.Id);
            _dirty = false;
            SaveButton.IsEnabled = false;
            ActionStatus.Text = "Сохранено";
            if (!_checkMode || Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_OBS_COMMAND") == "1") _ = RefreshObsWidgetAsync(widget.Id);
            return true;
        }
        catch (Exception ex) { ActionStatus.Text = ex.Message; return false; }
    }

    private async Task RefreshObsWidgetAsync(string widgetId)
    {
        var widget = _store.Find(widgetId);
        var result = await _obsRefresh.RefreshWidgetAsync(
            _server.BaseUrl,
            widgetId,
            RouletteKinds.IsGroupedRoulette(widget?.Kind),
            widget?.Width,
            widget?.Height,
            widget?.Name,
            widget?.Kind);
        try
        {
            var data = AppDataPaths.DataDirectory;
            Directory.CreateDirectory(data);
            await File.AppendAllTextAsync(Path.Combine(data, "obs-refresh.log"), $"{DateTimeOffset.Now:O}\twidget={widgetId}\tconnected={result.Connected}\trefreshed={result.Refreshed}\terror={result.Error ?? "-"}{Environment.NewLine}");
        }
        catch { }
        await Dispatcher.InvokeAsync(() =>
        {
            if (_dirty || _current?.Id != widgetId) return;
            ActionStatus.Text = result.Refreshed > 0
                ? $"Сохранено · OBS обновлён ({result.Refreshed})"
                : result.Connected ? "Сохранено · источник в OBS не найден" : "Сохранено · OBS сейчас не подключён";
        });
    }

    private async void SaveWidget_Click(object sender, RoutedEventArgs e)
    {
        if (SaveCurrent()) await RefreshPreview(false);
    }
    private async void ResetWidgetText_Click(object sender, RoutedEventArgs e)
    {
        if (_current is null) return;
        var defaults = WidgetDefaults.CreateFor(_store.Find(_current.Id) ?? _current);
        HeaderBox.Text = defaults.Header;
        MainBox.Text = defaults.MainText;
        CounterWinsLabelBox.Text = defaults.CounterWinsLabel;
        CounterLossesLabelBox.Text = defaults.CounterLossesLabel;
        SubBox.Text = defaults.SubText;
        Changed();
        await RefreshPreview(false);
        ActionStatus.Text = "Надписи возвращены по умолчанию · нажмите «Сохранить изменения»";
    }
    private async void ResetWidgetDefaults_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null || !ThemedDialog.ConfirmReset(this, _current.Name)) return;
        await ResetCurrentToDefaultsAsync();
    }

    private async Task ResetCurrentToDefaultsAsync()
    {
        if (_current == null) return;
        _debounce.Stop();
        var defaults = WidgetDefaults.CreateFor(_store.Find(_current.Id) ?? _current);
        _store.Save(defaults);
        _current = defaults;
        ReloadList(defaults.Id);
        LoadEditor(defaults);
        ShowEditor();
        await RefreshPreview(false);
        if (!_checkMode) await RefreshObsWidgetAsync(defaults.Id);
        if (!_dirty) ActionStatus.Text = "Настройки по умолчанию восстановлены";
    }
    private async void TestAnimation_Click(object sender, RoutedEventArgs e) { _debounce.Stop(); await RefreshPreview(true); }
    private void Swatch_Click(object sender, RoutedEventArgs e) => AccentBox.Text = ((Button)sender).Tag.ToString();
    private void AccentPicker_Click(object sender, RoutedEventArgs e) => OpenColorPicker(AccentBox);

    private void OpenColorPicker(TextBox target)
    {
        var dialog = new ColorWheelDialog(target.Text.Trim()) { Owner = this };
        if (dialog.ShowDialog() == true) target.Text = dialog.SelectedHex;
    }

    private Button CreatePaletteButton() => new()
    {
        Width = 36,
        Height = 36,
        Padding = new Thickness(1),
        Content = new System.Windows.Controls.Image { Source = ColorWheelDialog.CreateWheelBitmap(30, 1), Width = 30, Height = 30 },
        ToolTip = "Открыть цветовой круг"
    };

    private void NewWidget_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmLeave()) return;
        var dialog = new Window { Owner = this, Title = "Создать виджет", Width = 480, Height = 440, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var stack = new StackPanel { Margin = new Thickness(28) };
        stack.Children.Add(new TextBlock { Text = "С чего начнём?", FontSize = 25, FontWeight = FontWeights.SemiBold });
        stack.Children.Add(new TextBlock { Text = "Выберите основу. Текст, цвет и анимацию\nможно изменить в редакторе.", Margin = new Thickness(0,10,0,24), Foreground = (Brush)FindResource("Muted") });
        dialog.Height = 700;
        var options = new (string Label, string Kind)[]
        {
            ("Огненная табличка", "Огненная табличка"), ("Полоса цели", "Полоса цели"),
            ("Компактный статус", "Компактный статус"), ("Музыка", MusicRenderer.Kind),
            (GamepadRenderer.Kind, GamepadRenderer.Kind), (PedalRenderer.Kind, PedalRenderer.Kind),
            (KeyboardRenderer.Kind, KeyboardRenderer.Kind),
            (ClockRenderer.Kind, ClockRenderer.Kind),
            (MatchCounterRenderer.Kind, MatchCounterRenderer.Kind),
            ("DBD — рулетка убийцы", RouletteKinds.Killer), ("DBD — рулетка выжившего", RouletteKinds.Survivor),
            ("Рулетка заданий", RouletteKinds.Viewer),
            ("Рулетка игр для зрителей", RouletteKinds.Games),
            ("Колесо участников", RouletteKinds.Fortune),
            ("＋  Добавить свой HTML", CustomHtmlRenderer.Kind)
        };
        foreach (var option in options)
        {
            var kind = option.Kind;
            if (!WidgetStore.IsKindAvailable(kind)) continue;
            var button = new Button { Content = option.Label, Margin = new Thickness(0,0,0,12), HorizontalContentAlignment = HorizontalAlignment.Left };
            if (kind == CustomHtmlRenderer.Kind) button.Foreground = (Brush)FindResource("Fire");
            button.Click += (_, _) =>
            {
                WidgetDefinition widget;
                if (kind == CustomHtmlRenderer.Kind)
                {
                    var picker = new OpenFileDialog
                    {
                        Title = "Выберите главный HTML-файл виджета",
                        Filter = "HTML-виджет (*.html;*.htm)|*.html;*.htm",
                        CheckFileExists = true, Multiselect = false
                    };
                    if (picker.ShowDialog(dialog) != true) return;
                    try { widget = _store.ImportCustomHtml(picker.FileName); }
                    catch (Exception ex) { ShowError("Импорт HTML: " + ex.GetBaseException().Message); return; }
                }
                else widget = new WidgetDefinition { Name = kind, Kind = kind, Height = kind == "Компактный статус" ? 160 : 260 };
                if (kind == "Полоса цели") { widget.MainText = "МОЯ ЦЕЛЬ"; widget.GoalCurrent = 0; widget.GoalTarget = 100; widget.Progress = 0; widget.SubText = "0 / 100"; }
                if (kind == MusicRenderer.Kind) { widget.Name = "Музыка"; widget.Width = 1400; widget.Height = 360; widget.Header = "Сейчас играет"; widget.MainText = "♫  СЕЙЧАС ИГРАЕТ"; }
                if (kind == GamepadRenderer.Kind) {widget.Width=800;widget.Height=520;widget.MainText="ОГНЕННЫЙ ГЕЙМПАД";}
                if (kind == PedalRenderer.Kind) {widget.Width=600;widget.Height=440;widget.MainText="ЛЕВАЯ";widget.SubText="ПРАВАЯ";widget.GamepadDeadzone=5;}
                if (kind == KeyboardRenderer.Kind) { widget.Width=1000;widget.Height=420;widget.MainText="⌨  КЛАВИАТУРА";widget.SubText="Настраиваемые клавиши";widget.KeyboardLayout=KeyboardLayout.Serialize(KeyboardLayout.Defaults()); }
                if (kind == ClockRenderer.Kind) { widget.Width=700;widget.Height=260;widget.Header="МЕСТНОЕ ВРЕМЯ";widget.MainText="◷  ЖИВОЕ ВРЕМЯ";widget.SubText="Часы, таймер и секундомер";widget.Animation="Плавно"; }
                if (kind == MatchCounterRenderer.Kind) { widget.Width=760;widget.Height=300;widget.Header="СЧЁТ СЕССИИ";widget.MainText="ПОБЕДЫ / ПОРАЖЕНИЯ";widget.SubText="Результаты текущего стрима";widget.Animation="Пульсация";widget.CounterWinsLabel="ПОБЕДЫ";widget.CounterLossesLabel="ПОРАЖЕНИЯ"; }
                if (RouletteKinds.IsRoulette(kind))
                {
                    widget.Width=1920;widget.Height=390;widget.Header=kind==RouletteKinds.Killer?"РУЛЕТКА УБИЙЦЫ":kind==RouletteKinds.Survivor?"РУЛЕТКА ВЫЖИВШЕГО":kind==RouletteKinds.Games?"ИГРОВАЯ РУЛЕТКА":kind==RouletteKinds.Fortune?"КОЛЕСО УЧАСТНИКОВ":"РУЛЕТКА ЗАДАНИЙ";
                    widget.MainText=kind==RouletteKinds.Viewer?"Случайное задание":kind==RouletteKinds.Games?"Приз — игра на выбранную сумму":kind==RouletteKinds.Fortune?"Колесо на выбывание":"Dead by Daylight";
                    widget.RouletteRewardTitle=kind==RouletteKinds.Killer?"Рулетка убийцы":kind==RouletteKinds.Survivor?"Рулетка выжившего":kind==RouletteKinds.Games?"Рулетка игр":kind==RouletteKinds.Fortune?"Колесо участников":"Получить задание";
                    if(kind==RouletteKinds.Games){widget.RouletteTriggerMode="Только вручную";widget.RouletteItems="Любая игра до 500 ₽\nЛюбая игра до 1 000 ₽\nЛюбая игра до 1 500 ₽\nЛюбая игра до 3 000 ₽\nЛюбая игра до 5 000 ₽";}
                    if(kind==RouletteKinds.Fortune){widget.RouletteTriggerMode="Только вручную";widget.RouletteItems="Участник 1\nУчастник 2\nУчастник 3\nУчастник 4\nУчастник 5\nУчастник 6";}
                    if(kind==RouletteKinds.Fortune){widget.Width=900;widget.Height=900;widget.SubText="Отдельный большой источник OBS";}
                }
                _store.Save(widget);
                _current = widget;
                ReloadList(widget.Id);
                LoadEditor(widget);
                ShowEditor();
                _ = RefreshPreview(false);
                dialog.Close();
            };
            stack.Children.Add(button);
        }
        dialog.Content = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }; dialog.ShowDialog();
    }

    private void DuplicateWidget_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null || !ConfirmLeave()) return;
        var copy = (_store.Find(_current.Id) ?? _current).Clone();
        if (_current.Kind == CustomHtmlRenderer.Kind) _store.DuplicateCustomFiles(_current.Id, copy.Id);
        _store.Save(copy); _current = copy; ReloadList(copy.Id); LoadEditor(copy); ShowEditor(); _ = RefreshPreview(false);
    }

    private void DeleteWidget_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null) return;
        if (!ThemedDialog.ConfirmDelete(this, _current.Name)) return;
        try
        {
            _store.Delete(_current.Id);
            _current = null; _dirty = false; ReloadList();
            if (WidgetList.Items.Count == 0) SetEmpty();
            ShowLibrary();
        }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    private void SetEmpty()
    {
        _debounce.Stop(); EditorTitle.Text = "Создайте первый виджет";
        PreviewBrowser.Visibility = Visibility.Hidden; PreviewMessage.Visibility = Visibility.Visible;
        PreviewMessage.Text = "Нажмите «Создать виджет» в библиотеке";
        SettingsTabs.IsEnabled = false; SaveButton.IsEnabled = false; ObsButton.IsEnabled = false;
        CanvasSize.Text = ""; ObsSize.Text = ""; ActionStatus.Text = "";
    }

    private void CopyUrl_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null || !_server.IsRunning) return;
        if (_dirty && !SaveCurrent()) return;
        Clipboard.SetText(RouletteKinds.IsGroupedRoulette(_current.Kind) ? $"{_server.BaseUrl}/roulette/overlay" : $"{_server.BaseUrl}/widget/{_current.Id}");
        ActionStatus.Text = RouletteKinds.IsGroupedRoulette(_current.Kind) ? "Общая ссылка рулеток скопирована — один источник для четырёх рулеток" : _current.Kind == RouletteKinds.Fortune ? "Отдельная ссылка большого колеса скопирована" : "Ссылка скопирована — вставьте в OBS";
    }

    private void OpenBrowser_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null || !_server.IsRunning) return;
        if (_dirty && !SaveCurrent()) return;
        Process.Start(new ProcessStartInfo($"{_server.BaseUrl}/widget/{_current.Id}") { UseShellExecute = true });
    }

    private async Task WaitPreview()
    {
        for (var i = 0; i < 100; i++)
        {
            if (_previewRecoveryTask is { } recovery)
            {
                await recovery;
                continue;
            }
            try
            {
                if (_webReady && await PreviewBrowser.ExecuteScriptAsync("document.readyState==='complete' && !!document.querySelector('.widget, .player, .gamepad, .pedals, .keyboard, .overlay, .clock')") == "true") { await Task.Delay(100); return; }
            }
            catch (InvalidOperationException)
            {
                if (_previewRecoveryTask is { } pending) await pending;
            }
            await Task.Delay(100);
        }
        throw new Exception("Предпросмотр не загрузился.");
    }

    private async Task Capture(string suffix)
    {
        await WaitPreview();
        var dir = CheckDirectory(); Directory.CreateDirectory(dir);
        using var stream = new MemoryStream();
        await PreviewBrowser.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream);
        File.WriteAllBytes(Path.Combine(dir, $"preview-{suffix}.png"), stream.ToArray());
        stream.Position = 0;
        var bmp = new BitmapImage(); bmp.BeginInit(); bmp.CacheOption = BitmapCacheOption.OnLoad; bmp.StreamSource = stream; bmp.EndInit();
        // WPF bitmap capture cannot include the child browser HWND; composite its own captured pixels at the exact layout bounds.
        var visual = new DrawingVisual();
        var native = new RenderTargetBitmap((int)ActualWidth,(int)ActualHeight,96,96,PixelFormats.Pbgra32);
        native.Render(this);
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(native, new Rect(0,0,ActualWidth,ActualHeight));
            if (EditorView.Visibility == Visibility.Visible && PreviewBrowser.Visibility == Visibility.Visible)
            {
                var pos = PreviewBrowser.TranslatePoint(new Point(0,0), this);
                dc.DrawImage(bmp, new Rect(pos.X,pos.Y,PreviewBrowser.ActualWidth,PreviewBrowser.ActualHeight));
            }
        }
        var image = new RenderTargetBitmap((int)ActualWidth,(int)ActualHeight,96,96,PixelFormats.Pbgra32);
        image.Render(visual);
        var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(image));
        using var target = File.Create(Path.Combine(dir, $"window-{suffix}.png")); enc.Save(target);
    }

    private async Task CaptureWindowOnly(string suffix)
    {
        await Dispatcher.InvokeAsync(() => { InvalidateVisual(); UpdateLayout(); }, DispatcherPriority.Render);
        var dir = CheckDirectory(); Directory.CreateDirectory(dir);
        var dpi = VisualTreeHelper.GetDpi(this);
        var width = Math.Max(1, (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX));
        var height = Math.Max(1, (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY));
        var bitmap = new RenderTargetBitmap(width, height, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        bitmap.Render(this);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var target = File.Create(Path.Combine(dir, $"window-{suffix}.png")); encoder.Save(target);
    }

    private async Task RunChecks()
    {
        if (!_server.IsRunning || !_webReady) throw new Exception("Студия не готова.");
        await WaitPreview();
        var original = _store.Find(_current!.Id)!;
        MainBox.Text = "Проверка живого редактора";
        _debounce.Stop();
        if (!SaveCurrent()) throw new Exception("Не удалось сохранить тест живого источника.");
        await RefreshPreview(false); await WaitPreview();
        var draftVisible = await PreviewBrowser.ExecuteScriptAsync("document.querySelector('.main').textContent") == JsonSerializer.Serialize("Проверка живого редактора", new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        if (!draftVisible || _store.Find(original.Id)!.MainText != "Проверка живого редактора") throw new Exception("Живой источник редактора не совпадает с сохранённым источником OBS.");
        MainBox.Text = original.MainText; _debounce.Stop();
        if (!SaveCurrent()) throw new Exception("Не удалось сохранить.");
        await RefreshPreview(false); await WaitPreview();
        using var http = new HttpClient();
        var html = await http.GetStringAsync($"{_server.BaseUrl}/widget/{_current.Id}");
        if (!html.Contains(System.Net.WebUtility.HtmlEncode(original.MainText))) throw new Exception("Ссылка OBS не содержит сохранённый текст.");
        if (new WidgetStore().Find(original.Id)?.MainText != original.MainText) throw new Exception("Сохранение на диск не прошло.");
        await Capture("text");
        SettingsTabs.SelectedIndex = 0;
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        await Capture("style");
        var goal = _store.All.FirstOrDefault(w => w.Kind == "Полоса цели");
        if (goal != null)
        {
            WidgetList.SelectedItem = WidgetList.Items.Cast<WidgetDefinition>().First(w => w.Id == goal.Id);
            await RefreshPreview(true); await WaitPreview();
            var track = await PreviewBrowser.ExecuteScriptAsync("!!document.querySelector('.track') && getComputedStyle(document.querySelector('.widget')).animationName !== 'none'");
            if (track != "true") throw new Exception("Цель или анимация не отрисовались.");
            await Capture("goal");
            WidgetList.SelectedItem = WidgetList.Items.Cast<WidgetDefinition>().First(w => w.Id == original.Id);
            await RefreshPreview(false); await WaitPreview();
        }
        Width = 1100; Height = 700; SettingsTabs.SelectedIndex = 2;
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        await Task.Delay(200);
        await Capture("compact");
        var music = _store.All.First(w => w.Kind == MusicRenderer.Kind);
        Width = 1400; Height = 870; SettingsTabs.SelectedIndex = 0;
        WidgetList.SelectedItem = WidgetList.Items.Cast<WidgetDefinition>().First(w => w.Id == music.Id);
        await RefreshPreview(false); await WaitPreview();
        for (var i = 0; i < 30; i++)
        {
            var state = _music.State();
            if (state["error"] != null) throw new Exception("Music monitor: " + state["error"]);
            var statePath = Path.Combine(Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_DATA")!, "music", "now-playing-yandex.json");
            if (File.Exists(statePath)) break;
            await Task.Delay(500);
            if (i == 29) throw new Exception("Music monitor did not produce fresh data.");
        }
        await Task.Delay(800);
        await Capture("music-live");
        await PreviewBrowser.ExecuteScriptAsync("window.showDemo && window.showDemo()");
        var demoRendered = false;
        for (var i = 0; i < 20; i++)
        {
            demoRendered = await PreviewBrowser.ExecuteScriptAsync("document.querySelector('.player').classList.contains('visible') && document.querySelector('#title').textContent==='Ваш любимый трек'") == "true";
            if (demoRendered) break;
            await Task.Delay(100);
        }
        if (!demoRendered) throw new Exception("Music demo did not render.");
        await Task.Delay(700);
        await Capture("music-demo");
        var firstProgress = await PreviewBrowser.ExecuteScriptAsync("document.querySelector('#current').textContent");
        await Task.Delay(1200);
        if (await PreviewBrowser.ExecuteScriptAsync("document.querySelector('#current').textContent") == firstProgress) throw new Exception("Playing progress did not advance.");
        var liveHtml = await http.GetStringAsync($"{_server.BaseUrl}/widget/{music.Id}");
        if (!liveHtml.Contains("const PREVIEW = false") || !liveHtml.Contains("/music/state")) throw new Exception("Music OBS endpoint invalid.");
        if (await PreviewBrowser.ExecuteScriptAsync("document.querySelector('.title').getBoundingClientRect().right <= innerWidth && document.querySelector('.cover-wrap').getBoundingClientRect().left >= 0") != "true") throw new Exception("Music preview clipped.");
        await PreviewBrowser.ExecuteScriptAsync("applyData({available:true,title:'Пауза',artist:'Исполнитель',status:'Paused',position:42,duration:180,coverVersion:''})");
        await Task.Delay(700);
        if (await PreviewBrowser.ExecuteScriptAsync("document.querySelector('#current').textContent==='0:42' && document.querySelector('.brand').textContent==='ПАУЗА'") != "true") throw new Exception("Pause progress drift.");
        await PreviewBrowser.ExecuteScriptAsync("applyData({available:false})");
        if (await PreviewBrowser.ExecuteScriptAsync("!document.querySelector('.player').classList.contains('visible')") != "true") throw new Exception("Empty music not hidden.");
        Width = 1100; Height = 700;
        await Task.Delay(300);
        await RefreshPreview(false); await WaitPreview();
        await Task.Delay(800);
        await Capture("music-compact");
        if (await PreviewBrowser.ExecuteScriptAsync("document.querySelector('.title').getBoundingClientRect().right <= innerWidth && document.querySelector('.cover-wrap').getBoundingClientRect().left >= 0") != "true") throw new Exception("Compact music preview clipped.");
        if (Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_OBS_CONNECTION") == "1")
        {
            var obsConnection = await _obsRefresh.CheckConnectionAsync();
            if (!obsConnection.Connected) throw new Exception("OBS WebSocket: " + obsConnection.Error);
            File.WriteAllText(Path.Combine(CheckDirectory(), "obs-websocket-check.json"), JsonSerializer.Serialize(obsConnection, new JsonSerializerOptions { WriteIndented=true }));
        }
        File.WriteAllText(Path.Combine(CheckDirectory(), "music-check.json"), JsonSerializer.Serialize(new { monitorFresh=true, endpoint=true, demoRendered=true, fitsCompact=true, playingProgress=true, pausedProgress=true, emptyHidden=true, state=_music.State() }, new JsonSerializerOptions { WriteIndented=true }));
        File.WriteAllText(Path.Combine(CheckDirectory(),"check.json"), JsonSerializer.Serialize(new { serverRunning=true, webViewReady=true, liveDraft=true, isolatedDraft=true, savedHtml=true, persistence=true, widgetCount=_store.All.Count, url=_server.BaseUrl }, new JsonSerializerOptions { WriteIndented=true }));
    }
}
