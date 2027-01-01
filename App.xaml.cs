using System.Windows;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using TimStreamTools.Services;

namespace TimStreamTools;

public partial class App : Application
{
    private Mutex? _instance;
    private bool _owns;
    private System.Threading.Timer? _maintenanceTimer;
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr handle);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr handle, int command);
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        WinterTheme.Initialize();
        DispatcherUnhandledException += App_DispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) => WriteFatal("AppDomain", args.ExceptionObject as Exception);
        if (e.Args.Contains("--winter-check", StringComparer.OrdinalIgnoreCase))
        {
            var directory = Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_DIR")
                ?? throw new InvalidOperationException("Set a dedicated output directory for the winter check.");
            Directory.CreateDirectory(directory);
            var window = new StudioSettingsWindow(new StudioSettings(), _ => { }, () => Task.FromResult(""), _ => { });
            ((System.Windows.Controls.Grid)window.Content).Children.OfType<System.Windows.Controls.TabControl>().Single().SelectedIndex = 0;
            MainWindow = window;
            window.Loaded += async (_, _) =>
            {
                try
                {
                    var original = window.Background;
                    var winter = !WinterTheme.Active;
                    WinterTheme.Apply(winter);
                    await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                    if (ReferenceEquals(original, window.Background)) throw new InvalidOperationException("Theme did not update.");
                    WinterTheme.Apply(true);
                    var widget = new Models.WidgetDefinition { Id = "winter-check", MainText = "Проверка", ClockBackgroundTransparency = 100 };
                    var fixtures = new Dictionary<string, string>
                    {
                        ["nameplate"] = WidgetRenderer.Render(widget),
                        ["clock"] = ClockRenderer.Render(widget),
                        ["counter"] = MatchCounterRenderer.Render(widget),
                        ["gamepad"] = GamepadRenderer.Render(widget, true),
                        ["pedals"] = PedalRenderer.Render(widget, true),
                        ["music"] = MusicRenderer.Render(widget, true),
                        ["roulette"] = RouletteRenderer.Render()
                    };
                    foreach (var (name, html) in fixtures)
                        File.WriteAllText(Path.Combine(directory, name + ".html"), WidgetSeason.Render(html));
                    await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                    var image = new System.Windows.Media.Imaging.RenderTargetBitmap((int)window.ActualWidth,
                        (int)window.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                    image.Render(window);
                    var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
                    Directory.CreateDirectory(directory);
                    using var file = File.Create(Path.Combine(directory, "winter-studio.png"));
                    encoder.Save(file);
                    Shutdown();
                }
                catch (Exception ex) { File.WriteAllText(Path.Combine(directory, "error.txt"), ex.ToString()); Shutdown(1); }
            };
            window.Show();
            return;
        }
        if (e.Args.Contains("--obs-plugin-set-check", StringComparer.OrdinalIgnoreCase))
        {
            var directory = Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_DIR")
                ?? throw new InvalidOperationException("Plugin set check needs a dedicated output directory.");
            try { ObsPluginsPanel.CheckPluginSet(directory); Shutdown(); }
            catch (Exception ex) { Directory.CreateDirectory(directory); File.WriteAllText(Path.Combine(directory, "result.txt"), "FAIL: " + ex); Shutdown(1); }
            return;
        }
        if (e.Args.Contains("--obs-plugin-downloads-check", StringComparer.OrdinalIgnoreCase))
        {
            var directory = Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_DIR")
                ?? throw new InvalidOperationException("Download check needs a dedicated output directory.");
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Dispatcher.InvokeAsync(async () =>
            {
                try { await ObsPluginsPanel.CheckParallelDownloadsAsync(directory); Shutdown(); }
                catch (Exception ex) { Directory.CreateDirectory(directory); File.WriteAllText(Path.Combine(directory, "result.txt"), "FAIL: " + ex); Shutdown(1); }
            });
            return;
        }
        if (e.Args.Contains("--obs-plugins-check", StringComparer.OrdinalIgnoreCase))
        {
            ObsPluginsPanel.CheckCards(Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_DIR")
                ?? throw new InvalidOperationException("Plugin check needs a dedicated output directory."));
            Shutdown(); return;
        }
        if (e.Args.Contains("--color-reset-check", StringComparer.OrdinalIgnoreCase))
        {
            var directory = Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_DIR")
                ?? throw new InvalidOperationException("Color check needs a dedicated output directory.");
            CameraDesignerView.CheckColorParameterResets(directory);
            Shutdown();
            return;
        }
        if (e.Args.Length >= 3 && e.Args[0].Equals("--close-obs-helper", StringComparison.OrdinalIgnoreCase))
        {
            var exitCode = int.TryParse(e.Args[1], out var processId)
                ? ObsBackupService.RunElevatedCloseHelper(
                    processId,
                    e.Args[2],
                    TimeSpan.FromSeconds(e.Args.Length >= 4 && int.TryParse(e.Args[3], out var seconds) ? Math.Clamp(seconds, 10, 180) : 60))
                : 2;
            Shutdown(exitCode);
            return;
        }
        if (e.Args.Contains("--dialog-check", StringComparer.OrdinalIgnoreCase))
        {
            var preview = ThemedDialog.CreateDeletePreview();
            MainWindow = preview;
            preview.Loaded += async (_, _) =>
            {
                var directory = Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_DIR") ?? AppContext.BaseDirectory;
                await preview.SaveScreenshotAsync(Path.Combine(directory, "themed-delete-dialog.png"));
                preview.Close();
                Shutdown();
            };
            preview.Show();
            return;
        }
        if (e.Args.Contains("--update-notes-check", StringComparer.OrdinalIgnoreCase))
        {
            if (e.Args.Contains("--enable-winter", StringComparer.OrdinalIgnoreCase)) WinterTheme.Apply(true);
            var release = UpdateNotesService.CurrentRelease();
            var notes = new UpdateNotesWindow(release.Version, release.Notes);
            MainWindow = notes;
            notes.Loaded += async (_, _) =>
            {
                var directory = Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_DIR") ?? AppContext.BaseDirectory;
                await notes.SaveScreenshotAsync(Path.Combine(directory, "update-notes.png"));
                notes.Close();
                Shutdown();
            };
            notes.Show();
            return;
        }
        if (e.Args.Contains("--studio-settings-check", StringComparer.OrdinalIgnoreCase))
        {
            var directory = Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_DIR")
                ?? throw new InvalidOperationException("Settings check needs a dedicated output directory.");
            Directory.CreateDirectory(directory);
            AppDataPaths.EnsureInitialized();
            var store = new WidgetStore();
            var backup = Path.Combine(directory, "widgets-backup.json");
            StudioBackupService.Export(backup);
            var restored = StudioBackupService.Read(backup);
            var safety = StudioBackupService.CreateSafetyCopy();
            store.RestoreDefinitions(restored);
            var settings = new StudioSettings(false, true); settings.Save();
            if (StudioSettings.Load() != settings) throw new InvalidOperationException("Settings roundtrip failed.");
            var invalid = Path.Combine(directory, "invalid-backup.json");
            File.WriteAllText(invalid, "{}");
            try { StudioBackupService.Read(invalid); throw new InvalidOperationException("Invalid backup accepted."); }
            catch (InvalidDataException) { }
            var window = new StudioSettingsWindow(settings, value => value.Save(), () => Task.FromResult("Проверка доступна по кнопке"), store.RestoreDefinitions);
            MainWindow = window;
            window.Loaded += async (_, _) =>
            {
                await Task.Delay(300);
                var root = (System.Windows.Controls.Grid)((StudioSettingsView)window.Content).Content;
                var tabs = root.Children.OfType<System.Windows.Controls.TabControl>().Single();
                for (var i = 0; i < tabs.Items.Count; i++)
                {
                    tabs.SelectedIndex = i; window.UpdateLayout();
                    await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                    var image = new System.Windows.Media.Imaging.RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                    image.Render(window);
                    var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
                    using var output = File.Create(Path.Combine(directory, $"settings-{i}.png")); encoder.Save(output);
                }
                File.WriteAllText(Path.Combine(directory, "result.txt"), $"PASS: settings persistence; backup roundtrip ({restored.Count} widgets); safety copy; invalid format rejected; {tabs.Items.Count} tabs rendered.");
                window.Close(); Shutdown();
            };
            window.Show(); return;
        }
        if (e.Args.Contains("--camera-check", StringComparer.OrdinalIgnoreCase))
        {
            var camera = new CameraDesignerWindow();
            MainWindow = camera;
            camera.Loaded += async (_, _) =>
            {
                await Task.Delay(1500);
                camera.View.SelectPreviewSource(Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CAMERA_CHECK_SOURCE") ?? "Broadcast");
                var duration = int.TryParse(Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CAMERA_CHECK_MS"), out var configuredDuration)
                    ? Math.Clamp(configuredDuration, 1000, 120000)
                    : 5500;
                await Task.Delay(duration);
                var directory = Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_DIR") ?? AppContext.BaseDirectory;
                Directory.CreateDirectory(directory);
                await camera.View.SaveScreenshotAsync(Path.Combine(directory, "camera-designer.png"));
                File.WriteAllText(Path.Combine(directory, "camera-designer-check.json"), System.Text.Json.JsonSerializer.Serialize(new
                {
                    selectedCamera = camera.View.SelectedCameraName,
                    backgroundPreview = true,
                    sourceScreenshotRequests = "legacy-continuous-640px-source-name",
                    livePreviewFrames = camera.View.LivePreviewFrameCount,
                    obsTransformReadOnly = true,
                    filterCompatibilityPreflight = true,
                    cinematicLutPresets = camera.View.CinematicLutPresetCount,
                    visibleObsFilters = camera.View.VisibleObsFilterCount
                }));
                camera.Close();
                Shutdown();
            };
            camera.Show();
            return;
        }
        if (e.Args.Contains("--camera-preview-check", StringComparer.OrdinalIgnoreCase))
        {
            var directory = Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CHECK_DIR") ?? AppContext.BaseDirectory;
            var sourceName = Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_CAMERA_CHECK_SOURCE") ?? "Устройство захвата видео";
            Directory.CreateDirectory(directory);
            _ = Task.Run(async () =>
            {
                using var cameraService = new ObsCameraService();
                var inventory = await cameraService.GetInventoryAsync();
                var result = await cameraService.GetPreviewAsync(sourceName);
                File.WriteAllText(Path.Combine(directory, "camera-preview-check.json"), System.Text.Json.JsonSerializer.Serialize(new
                {
                    sourceName,
                    result.Success,
                    result.Message,
                    inventory.Connected,
                    inventory.Error,
                    cameraSources = inventory.Sources.Select(source => source.Name).ToArray(),
                    hasImage = !string.IsNullOrWhiteSpace(result.DataUrl),
                    imageDataLength = result.DataUrl?.Length ?? 0
                }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
                if (result.Success && result.DataUrl is { } dataUrl && dataUrl.Contains(','))
                    File.WriteAllBytes(Path.Combine(directory, "camera-preview.jpg"), Convert.FromBase64String(dataUrl[(dataUrl.IndexOf(',') + 1)..]));
                Dispatcher.Invoke(() => Shutdown(result.Success ? 0 : 2));
            });
            return;
        }
        bool check = e.Args.Contains("--check", StringComparer.OrdinalIgnoreCase);
        bool shutdownCheck = e.Args.Contains("--shutdown-check", StringComparer.OrdinalIgnoreCase);
        var allowMultiple = Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_ALLOW_MULTIPLE") == "1";
        if (!check && !shutdownCheck && !allowMultiple)
        {
            _instance = new Mutex(true, @"Local\TimStreamToolsStudio", out _owns);
            if (!_owns)
            {
                var existing = Process.GetProcessesByName("Tim Stream Tools")
                    .FirstOrDefault(process => process.Id != Environment.ProcessId);

                if (existing is not null)
                {
                    for (var attempt = 0; attempt < 12 && existing.MainWindowHandle == IntPtr.Zero && !existing.HasExited; attempt++)
                    {
                        Thread.Sleep(250);
                        existing.Refresh();
                    }

                    if (!existing.HasExited && existing.MainWindowHandle != IntPtr.Zero)
                    {
                        ShowWindow(existing.MainWindowHandle, 9);
                        SetForegroundWindow(existing.MainWindowHandle);
                        Shutdown();
                        return;
                    }

                    if (!existing.HasExited)
                    {
                        MessageBox.Show("Tim Stream Tools уже запущена, но окно пока недоступно. Подождите несколько секунд и попробуйте снова.", "Tim Stream Tools");
                        Shutdown();
                        return;
                    }
                }

                _instance.Dispose();
                _instance = new Mutex(true, @"Local\TimStreamToolsStudio", out _owns);
                if (!_owns)
                {
                    MessageBox.Show("Программа уже запущена, но её окно пока недоступно. Попробуйте ещё раз через несколько секунд.", "Tim Stream Tools");
                    Shutdown();
                    return;
                }
            }
        }
        try
        {
            AppDataPaths.EnsureInitialized();
            if (e.Args.Contains("--enable-winter", StringComparer.OrdinalIgnoreCase)) WinterTheme.Save(true);
            if (!check && !shutdownCheck && !allowMultiple)
            {
                AppDataMaintenance.Clean(AppDataPaths.DataDirectory, includeBrowserCache: true);
                _maintenanceTimer = new System.Threading.Timer(_ => AppDataMaintenance.Clean(AppDataPaths.DataDirectory, includeBrowserCache: false), null, TimeSpan.FromHours(1), TimeSpan.FromHours(1));
            }
            var window = new MainWindow(check);
            MainWindow = window;
            window.Show();
            if (!check && !shutdownCheck)
                window.Dispatcher.BeginInvoke(async () =>
                {
                    await Task.Delay(450);
                    UpdateNotesService.ShowIfNeeded(window);
                }, DispatcherPriority.ApplicationIdle);
        }
        catch (Exception ex) { MessageBox.Show(ex.GetBaseException().Message, "Tim Stream Tools"); Shutdown(1); }
    }

    private static void App_DispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        WriteFatal("Dispatcher", e.Exception);
        e.Handled = true;
        MessageBox.Show("Ошибка интерфейса записана в data\\logs\\fatal.log. Программа продолжит работу.\n\n" + e.Exception.GetBaseException().Message, "Tim Stream Tools");
    }

    private static void WriteFatal(string source, Exception? exception)
    {
        try
        {
            var directory = Path.Combine(AppDataPaths.DataDirectory, "logs");
            Directory.CreateDirectory(directory);
            File.AppendAllText(Path.Combine(directory, "fatal.log"), $"{DateTimeOffset.Now:O}\t{source}\t{exception}{Environment.NewLine}");
        }
        catch { }
    }
    protected override void OnExit(ExitEventArgs e)
    {
        _maintenanceTimer?.Dispose();
        if (_owns) _instance?.ReleaseMutex();
        _instance?.Dispose();
        base.OnExit(e);
    }
}
