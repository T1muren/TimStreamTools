using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using TimStreamTools.Models;
using TimStreamTools.Services;

namespace TimStreamTools;

internal sealed class StudioSettingsWindow : Window
{
    internal StudioSettingsWindow(StudioSettings settings, Action<StudioSettings> save,
        Func<Task<string>> connections, Action<List<WidgetDefinition>> restore)
    {
        Title="Настройки — Tim Stream Tools";
        Width=850; Height=650; MinWidth=720; MinHeight=560;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Content=new StudioSettingsView(settings,save,connections,restore);
    }
}

internal sealed class StudioSettingsView : UserControl
{
    private readonly TextBlock _status = new() { Text = "Личная сборка · настройки сохраняются на этом компьютере", TextWrapping = TextWrapping.Wrap };
    private readonly Action<StudioSettings> _save;
    private StudioSettings _settings;

    internal StudioSettingsView(StudioSettings settings, Action<StudioSettings> save,
        Func<Task<string>> connections, Action<List<WidgetDefinition>> restore)
    {
        _settings = settings;
        _save = save;
        SetResourceReference(BackgroundProperty, "Bg");
        SetResourceReference(ForegroundProperty, "Ink");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;
        var root = new Grid { Margin = new Thickness(28) };
        root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        root.RowDefinitions.Add(new());
        root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        root.Children.Add(new TextBlock { Text = "Настройки", FontSize = 28, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 18) });
        var tabs = new TabControl(); Grid.SetRow(tabs, 1); root.Children.Add(tabs);
        Grid.SetRow(_status, 2); _status.Margin = new Thickness(0, 18, 0, 0);
        _status.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); root.Children.Add(_status);
        Content = root;

        var appearance = Page(tabs, "Оформление");
        Heading(appearance, "❄  Зимняя тема");
        Hint(appearance, "Ледяные цвета в студии и зимнее оформление существующих встроенных виджетов. Их размеры, ссылки, тексты и настройки не меняются.");
        var winter = Toggle(appearance, "Зимняя тема для программы и виджетов", WinterTheme.Active);
        Hint(appearance, "Можно вернуть обычное оформление в любой момент. Импортированные HTML-виджеты и сторонние источники в OBS остаются как есть.");
        winter.Click += (_, _) =>
        {
            try
            {
                WinterTheme.Save(winter.IsChecked == true);
                _status.Text = WinterTheme.Active ? "Зимняя тема включена" : "Обычная тема включена";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                winter.IsChecked = WinterTheme.Active;
                _status.Text = "Не удалось сохранить тему: " + ex.Message;
            }
        };

        var performance = Page(tabs, "Производительность");
        Heading(performance, "Предпросмотр без лишней нагрузки");
        Hint(performance, "Эти настройки относятся к окну программы. Виджеты в OBS продолжают работать.");
        var pause = Toggle(performance, "Отключать предпросмотр при сворачивании и в трее", settings.PausePreviewWhenMinimized);
        var disable = Toggle(performance, "Полностью отключить предпросмотр в программе", settings.DisablePreview);
        Hint(performance, "При возвращении в редактор предпросмотр запускается снова. Отключение освобождает его браузерный процесс.");
        void SavePerformance()
        {
            var next = new StudioSettings(pause.IsChecked == true, disable.IsChecked == true);
            try { _save(next); _settings = next; _status.Text = "✓ Настройки сохранены"; }
            catch (Exception ex)
            {
                pause.IsChecked = _settings.PausePreviewWhenMinimized;
                disable.IsChecked = _settings.DisablePreview;
                _status.Text = "Не удалось сохранить настройки: " + ex.GetBaseException().Message;
            }
        }
        pause.Click += (_, _) => SavePerformance(); disable.Click += (_, _) => SavePerformance();
        Heading(performance, "Папка данных");
        Hint(performance, AppDataPaths.DataDirectory);
        ActionButton(performance, "Открыть папку данных", () => OpenFolder(AppDataPaths.DataDirectory));

        var backup = Page(tabs, "Резервные копии");
        Heading(backup, "Настройки всех виджетов");
        Hint(backup, "В JSON сохраняются названия, размеры, оформление и параметры виджетов, включая временно скрытые. Ключи и пароли не включаются.");
        Hint(backup, "Файлы своих HTML-виджетов, изображения и музыка в эту копию не входят. Для переноса на другой ПК сохраните также папку данных.");
        ActionButton(backup, "Сохранить копию виджетов…", () =>
        {
            Directory.CreateDirectory(StudioBackupService.Folder);
            var dialog = new SaveFileDialog { Filter = "Копия виджетов (*.json)|*.json", FileName = $"TimStreamTools-widgets-{DateTime.Now:yyyyMMdd-HHmmss}.json", InitialDirectory = StudioBackupService.Folder };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
            StudioBackupService.Export(dialog.FileName);
            _status.Text = "Копия сохранена: " + dialog.FileName;
        }, true);
        ActionButton(backup, "Восстановить настройки виджетов…", () =>
        {
            var dialog = new OpenFileDialog { Filter = "Копия виджетов (*.json)|*.json" };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
            var widgets = StudioBackupService.Read(dialog.FileName);
            if (MessageBox.Show(Window.GetWindow(this), $"Заменить текущую библиотеку на {widgets.Count} виджетов из копии?\nТекущая библиотека будет автоматически сохранена перед заменой. Файлы HTML останутся на месте.", "Восстановление виджетов", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            var safety = StudioBackupService.CreateSafetyCopy();
            restore(widgets);
            _status.Text = "Восстановлено. Предыдущая библиотека: " + safety;
        });
        ActionButton(backup, "Открыть папку резервных копий", () => OpenFolder(StudioBackupService.Folder));

        var connectionPage = Page(tabs, "Подключения");
        Heading(connectionPage, "Состояние подключений");
        var result = new TextBlock { Text = "Нажмите «Проверить подключения»", TextWrapping = TextWrapping.Wrap, LineHeight = 27, Margin = new Thickness(0, 12, 0, 18) };
        connectionPage.Children.Add(result);
        var check = new Button { Content = "Проверить подключения", HorizontalAlignment = HorizontalAlignment.Left, Style = (Style)FindResource("Primary") };
        connectionPage.Children.Add(check);
        check.Click += async (_, _) =>
        {
            check.IsEnabled = false; result.Text = "Проверяем…";
            try { result.Text = await connections(); }
            catch (Exception ex) { result.Text = "Проверка не выполнена: " + ex.GetBaseException().Message; }
            finally { check.IsEnabled = true; }
        };
        Heading(connectionPage, "Как подключить OBS");
        Hint(connectionPage, "1. Запустите OBS Studio на этом компьютере.\n2. В OBS откройте «Сервис → Настройки сервера WebSocket».\n3. Включите сервер WebSocket. Стандартный порт — 4455. Оставьте аутентификацию включённой.\n4. Нажмите «Применить», затем «ОК».\n5. Здесь нажмите «Проверить подключения».");
        Hint(connectionPage, "Порт и пароль считываются автоматически из настроек обычной установки OBS на этом ПК. Вводить их в Tim Stream Tools не нужно. Портативный OBS автоматически не определяется.");
        Heading(connectionPage, "Как показать виджет на стриме");
        Hint(connectionPage, "Откройте виджет и нажмите «Копировать ссылку». В OBS добавьте источник «Браузер», вставьте ссылку в поле URL и укажите ширину и высоту из редактора виджета. Tim Stream Tools должна оставаться запущенной.");
        Hint(connectionPage, "Проверка подключения не обновляет источники OBS. Музыкальный сервис выбирается в настройках виджета «Музыка».");
    }

    private static StackPanel Page(TabControl tabs, string title)
    {
        var panel = new StackPanel { Margin = new Thickness(4, 8, 14, 4) };
        tabs.Items.Add(new TabItem { Header = title, Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = panel } });
        return panel;
    }
    private static void Heading(Panel panel, string text) => panel.Children.Add(new TextBlock { Text = text, FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 10) });
    private void Hint(Panel panel, string text) => panel.Children.Add(new TextBlock { Text = text, Style = (Style)FindResource("Hint"), Margin = new Thickness(0, 4, 0, 14) });
    private static CheckBox Toggle(Panel panel, string text, bool value)
    {
        var check = new CheckBox { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, IsChecked = value, Foreground = Brushes.WhiteSmoke, Margin = new Thickness(0, 12, 0, 12) };
        panel.Children.Add(check); return check;
    }
    private void ActionButton(Panel panel, string text, Action action, bool primary = false)
    {
        var button = new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 5, 0, 9) };
        if (primary) button.Style = (Style)FindResource("Primary");
        button.Click += (_, _) => { try { action(); } catch (Exception ex) { _status.Text = "Не удалось выполнить действие: " + ex.GetBaseException().Message; } };
        panel.Children.Add(button);
    }
    private static void OpenFolder(string folder)
    {
        Directory.CreateDirectory(folder);
        Process.Start(new ProcessStartInfo("explorer.exe", folder) { UseShellExecute = true });
    }
}
