using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using TimStreamTools.Services;

namespace TimStreamTools;

public partial class ObsMissingHtmlWindow : Window
{
    private readonly ObsMissingFileService _service;
    private readonly ObservableCollection<ObsMissingFileIssue> _issues = [];

    public ObsMissingHtmlWindow(ObsMissingFileService service) : this(service, true)
    {
    }

    internal ObsMissingHtmlWindow(ObsMissingFileService service, bool scanOnLoad)
    {
        InitializeComponent();
        _service = service;
        IssuesList.ItemsSource = _issues;
        SearchRootBox.Text = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (scanOnLoad) Loaded += async (_, _) => await ScanAsync();
    }

    private async void Scan_Click(object sender, RoutedEventArgs e) => await ScanAsync();

    private async Task ScanAsync()
    {
        SetBusy(true, "Проверяю браузерные источники OBS…");
        _issues.Clear();
        var root = SearchRootBox.Text.Trim();
        var result = await _service.ScanAsync(Directory.Exists(root) ? [root] : []);
        if (!result.Connected)
        {
            EmptyPanel.Visibility = Visibility.Visible;
            EmptyTitle.Text = "OBS не подключён";
            EmptyHint.Text = "Запустите OBS и проверьте, что WebSocket-сервер включён.";
            StatusText.Text = result.Error ?? "Не удалось подключиться к OBS.";
            SetBusy(false);
            return;
        }
        foreach (var issue in result.Issues) _issues.Add(issue);
        EmptyPanel.Visibility = _issues.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_issues.Count == 0)
        {
            EmptyTitle.Text = "Все HTML-файлы на месте";
            EmptyHint.Text = $"Проверено браузерных источников: {result.InputsChecked}";
            StatusText.Text = "Потерянных локальных HTML-файлов не найдено.";
        }
        else
        {
            var found = _issues.Count(x => x.FoundPath is not null);
            StatusText.Text = $"Потеряно HTML: {_issues.Count} · найдено в папке поиска: {found}";
        }
        RepairButton.IsEnabled = _issues.Any(x => x.FoundPath is not null);
        SetBusy(false);
    }

    private async void Repair_Click(object sender, RoutedEventArgs e)
    {
        var fixable = _issues.Where(x => x.FoundPath is not null).ToArray();
        if (fixable.Length == 0 || !ThemedDialog.ConfirmHtmlRepair(this, fixable.Length)) return;
        SetBusy(true, "Обновляю пути в OBS…");
        var result = await _service.RepairAsync(fixable);
        if (!result.Connected) StatusText.Text = result.Error ?? "Не удалось подключиться к OBS.";
        else StatusText.Text = $"Исправлено путей: {result.Fixed}. Проверяю повторно…";
        SetBusy(false);
        if (result.Connected) await ScanAsync();
    }

    private void ChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Где искать перемещённый HTML-файл", InitialDirectory = SearchRootBox.Text };
        if (dialog.ShowDialog(this) == true) SearchRootBox.Text = dialog.FolderName;
    }

    private void SetBusy(bool busy, string? status = null)
    {
        ScanButton.IsEnabled = !busy;
        RepairButton.IsEnabled = !busy && _issues.Any(x => x.FoundPath is not null);
        SearchRootBox.IsEnabled = !busy;
        if (status is not null) StatusText.Text = status;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    internal void LoadPreviewForCheck(IEnumerable<ObsMissingFileIssue> issues)
    {
        _issues.Clear();
        foreach (var issue in issues) _issues.Add(issue);
        EmptyPanel.Visibility = _issues.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        StatusText.Text = $"Потеряно HTML: {_issues.Count} · найдено в папке поиска: {_issues.Count(x => x.FoundPath is not null)}";
        RepairButton.IsEnabled = _issues.Any(x => x.FoundPath is not null);
    }
}
