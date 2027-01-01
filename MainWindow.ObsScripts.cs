using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using TimStreamTools.Services;

namespace TimStreamTools;

public partial class MainWindow
{
    private readonly ObsScriptService _obsScripts = new();

    private void ShowObsScripts_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmLeave()) return;
        LibraryView.Visibility = Visibility.Visible;
        EditorView.Visibility = Visibility.Collapsed;
        LibraryWidgetsPanel.Visibility = Visibility.Collapsed;
        ObsBackupPanel.Visibility = Visibility.Collapsed;
        ObsScriptsPanel.Visibility = Visibility.Visible;
        ObsPluginsHost.Visibility = Visibility.Collapsed;
        ObsPluginsSectionButton.ClearValue(FrameworkElement.StyleProperty);
        WidgetsSectionButton.ClearValue(FrameworkElement.StyleProperty);
        ObsBackupSectionButton.ClearValue(FrameworkElement.StyleProperty);
        ObsScriptsSectionButton.Style = (Style)FindResource("Primary");
        PreviewBrowser.Visibility = Visibility.Hidden;
        RefreshObsScripts();
        FooterStatus.Text = "Скрипты OBS — установка и подключение с резервной копией";
    }

    private void RefreshObsScripts_Click(object sender, RoutedEventArgs e) => RefreshObsScripts();

    private void RefreshObsScripts()
    {
        try
        {
            var scripts = _obsScripts.List();
            ObsScriptsList.ItemsSource = scripts;
            ObsScriptsCountText.Text = scripts.Count == 0 ? "Скрипты не установлены" : $"Установлено: {scripts.Count} · подключено: {scripts.Count(x => x.Enabled)}";
            ObsScriptsPathText.Text = _obsScripts.ScriptsDirectory;
            ObsScriptsStatusText.Text = ObsBackupService.FindRunningObs() is null
                ? "OBS закрыт · список можно изменять"
                : "OBS открыт · просмотр доступен, для изменений сначала закройте OBS";
        }
        catch (Exception ex)
        {
            ObsScriptsStatusText.Text = "Не удалось прочитать скрипты: " + ex.GetBaseException().Message;
        }
    }

    private void InstallBuiltinObsScript_Click(object sender, RoutedEventArgs e) => RunObsScriptChange(() =>
    {
        var item = _obsScripts.InstallBuiltin();
        return $"«{item.Name}» установлен и подключён. Запустите OBS.";
    });

    private void AddObsScript_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Добавить скрипт OBS",
            Filter = "Скрипты OBS (*.lua;*.py)|*.lua;*.py|Lua (*.lua)|*.lua|Python (*.py)|*.py",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != true) return;
        RunObsScriptChange(() =>
        {
            var item = _obsScripts.Install(dialog.FileName);
            return $"«{item.Name}» установлен и подключён. Запустите OBS.";
        });
    }

    private void ToggleObsScript_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string path }) return;
        var item = _obsScripts.List().FirstOrDefault(x => x.FullPath.Equals(path, StringComparison.OrdinalIgnoreCase));
        if (item is null) return;
        RunObsScriptChange(() =>
        {
            _obsScripts.SetEnabled(path, !item.Enabled);
            return item.Enabled ? $"«{item.Name}» отключён." : $"«{item.Name}» подключён. Запустите OBS.";
        });
    }

    private void DeleteObsScript_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string path }) return;
        var name = Path.GetFileName(path);
        if (!ThemedDialog.ConfirmScriptDelete(this, name)) return;
        RunObsScriptChange(() =>
        {
            _obsScripts.Delete(path);
            return $"«{name}» удалён. Резервная копия сохранена.";
        });
    }

    private void OpenObsScriptsFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(_obsScripts.ScriptsDirectory);
        Process.Start(new ProcessStartInfo("explorer.exe", _obsScripts.ScriptsDirectory) { UseShellExecute = true });
    }

    private void RunObsScriptChange(Func<string> action)
    {
        try
        {
            ObsScriptsStatusText.Text = action();
            RefreshObsScripts();
        }
        catch (Exception ex)
        {
            ObsScriptsStatusText.Text = ex.GetBaseException().Message;
        }
    }

    private async Task RunObsScriptChecks()
    {
        var root = Path.Combine(CheckDirectory(), "obs-script-fixture");
        var config = Path.Combine(root, "obs-studio");
        var scenes = Path.Combine(config, "basic", "scenes");
        Directory.CreateDirectory(scenes);
        Directory.CreateDirectory(Path.Combine(config, "scripts"));
        File.WriteAllText(Path.Combine(config, "global.ini"), "[Basic]\nSceneCollectionFile=Test\n");
        File.WriteAllText(Path.Combine(scenes, "Test.json"), "{\"modules\":{\"scripts-tool\":[]}}");
        var fixture = Path.Combine(root, "sample.lua");
        File.WriteAllText(fixture, "obs = obslua\nfunction script_description() return 'test' end\n");
        var service = new ObsScriptService(config, Path.Combine(root, "data"), () => false);
        var installed = service.Install(fixture);
        if (!installed.Enabled || service.List().Count != 1) throw new Exception("Установка скрипта не прошла.");
        service.SetEnabled(installed.FullPath, false);
        if (service.List().Single().Enabled) throw new Exception("Отключение скрипта не прошло.");
        service.SetEnabled(installed.FullPath, true);
        service.Delete(installed.FullPath);
        if (service.List().Count != 0 || !Directory.EnumerateFiles(service.BackupDirectory).Any()) throw new Exception("Удаление или резервная копия скрипта не прошли.");
        var builtin = service.InstallBuiltin();
        if (!builtin.Enabled || !File.ReadAllText(builtin.FullPath).Contains("refresh_browser_sources"))
            throw new Exception("Встроенный скрипт не установился.");
        service.Delete(builtin.FullPath);
        ShowObsScripts_Click(this, new RoutedEventArgs());
        await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        await CaptureWindowOnly("obs-scripts");
        File.WriteAllText(Path.Combine(CheckDirectory(), "obs-scripts-check.json"), System.Text.Json.JsonSerializer.Serialize(new { install = true, builtin = true, enable = true, disable = true, deleteBackup = true, ui = ObsScriptsPanel.Visibility == Visibility.Visible }));
    }
}
