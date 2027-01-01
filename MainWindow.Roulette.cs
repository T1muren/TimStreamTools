using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TimStreamTools.Models;
using TimStreamTools.Services;

namespace TimStreamTools;

public partial class MainWindow
{
    private TabItem _rouletteTab = null!;
    private readonly TextBox _rouletteItemEditor = new();
    private readonly Slider _rouletteSeconds = new() { Minimum = 7, Maximum = 30, TickFrequency = 1, IsSnapToTickEnabled = true };
    private readonly TextBlock _rouletteStatus = new(), _rouletteItemsHelp = new(), _rouletteItemsCount = new(), _rouletteItemsTitle = new(), _fortuneRoundStatus = new();
    private readonly Label _rouletteItemEditorLabel = new();
    private readonly ListBox _rouletteItemsList = new();
    private readonly Button _rouletteItemAdd = new(), _rouletteItemUpdate = new(), _rouletteItemRemove = new(), _fortuneResetButton = new(), _fortuneSpinButton = new(), _rouletteLiveTestButton = new(), _rouletteCopyButton = new();
    private readonly StackPanel _rouletteItemsPanel = new(), _fortuneControlsPanel = new();
    private readonly Dictionary<string, Button> _rouletteModeButtons = new(StringComparer.Ordinal);

    private void InitializeRouletteEditor()
    {
        foreach (var (kind, label) in new[]
        {
            (RouletteKinds.Killer, "☠  Убийца"),
            (RouletteKinds.Survivor, "♟  Выживший"),
            (RouletteKinds.Viewer, "★  Задания"),
            (RouletteKinds.Games, "🎮  Игры")
        })
        {
            var button = new Button
            {
                Content = label,
                Tag = kind,
                Padding = new Thickness(15, 9, 15, 9),
                Margin = new Thickness(0, 0, 9, 0),
                MinWidth = 118,
                Style = (Style)FindResource("Quiet")
            };
            button.Click += RouletteMode_Click;
            _rouletteModeButtons[kind] = button;
            RouletteModeTabsHost.Children.Add(button);
        }
        var stack = new StackPanel { Margin = new Thickness(0, 0, 5, 12) };
        _rouletteStatus.Foreground = (Brush)FindResource("Fire");
        _rouletteStatus.TextWrapping = TextWrapping.Wrap;
        _rouletteStatus.Margin = new Thickness(0, 0, 0, 14);
        stack.Children.Add(_rouletteStatus);
        var fortuneControlsBorder = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(43, 28, 20)),
            BorderBrush = (Brush)FindResource("Fire"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14),
            Margin = new Thickness(0, 0, 0, 16),
            Child = _fortuneControlsPanel,
            Visibility = Visibility.Collapsed
        };
        _fortuneControlsPanel.Tag = fortuneControlsBorder;
        _fortuneControlsPanel.Children.Add(new TextBlock { Text = "УПРАВЛЕНИЕ КОЛЕСОМ", FontWeight = FontWeights.Bold, Foreground = (Brush)FindResource("Fire"), Margin = new Thickness(0, 0, 0, 6) });
        _fortuneRoundStatus.Foreground = (Brush)FindResource("Ink");
        _fortuneRoundStatus.FontSize = 14;
        _fortuneRoundStatus.Margin = new Thickness(0, 0, 0, 12);
        _fortuneControlsPanel.Children.Add(_fortuneRoundStatus);
        _fortuneSpinButton.Content = "🔥  Крутить на стриме и исключить";
        _fortuneSpinButton.Style = (Style)FindResource("Primary");
        _fortuneSpinButton.Padding = new Thickness(12, 10, 12, 10);
        _fortuneSpinButton.Margin = new Thickness(0, 0, 0, 8);
        _fortuneSpinButton.Click += LiveRouletteTest_Click;
        _fortuneControlsPanel.Children.Add(_fortuneSpinButton);
        _fortuneResetButton.Content = "↻  Вернуть всех и начать заново";
        _fortuneResetButton.Style = (Style)FindResource("Quiet");
        _fortuneResetButton.Padding = new Thickness(9);
        _fortuneResetButton.Click += async (_, _) =>
        {
            if (_current?.Kind != RouletteKinds.Fortune) return;
            _roulette.ResetFortune(_current.Id);
            UpdateFortuneControlStatus();
            ActionStatus.Text = "Колесо сброшено — все участники снова участвуют";
            await RefreshPreview(false);
        };
        _fortuneControlsPanel.Children.Add(_fortuneResetButton);
        stack.Children.Add(fortuneControlsBorder);
        stack.Children.Add(_rouletteItemsPanel);
        AddField(stack, "Сколько секунд показывать", _rouletteSeconds);
        var seconds = new TextBlock { Foreground = (Brush)FindResource("Fire"), Margin = new Thickness(0, -10, 0, 15) };
        seconds.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Value") { Source = _rouletteSeconds, StringFormat = "{0:0} сек." });
        stack.Children.Add(seconds);
        var itemsHeader = new Grid { Margin = new Thickness(0, 4, 0, 8) };
        itemsHeader.ColumnDefinitions.Add(new ColumnDefinition());
        itemsHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _rouletteItemsTitle.Text = "Список заданий";
        _rouletteItemsTitle.FontWeight = FontWeights.SemiBold;
        _rouletteItemsTitle.VerticalAlignment = VerticalAlignment.Center;
        itemsHeader.Children.Add(_rouletteItemsTitle);
        _rouletteItemsCount.Foreground = (Brush)FindResource("Fire");
        _rouletteItemsCount.FontSize = 11;
        _rouletteItemsCount.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_rouletteItemsCount, 1);
        itemsHeader.Children.Add(_rouletteItemsCount);
        _rouletteItemsList.MinHeight = 145;
        _rouletteItemsList.MaxHeight = 230;
        _rouletteItemsList.Margin = new Thickness(0, 0, 0, 12);
        _rouletteItemsList.SelectionChanged += (_, _) =>
        {
            if (_rouletteItemsList.SelectedItem is string selected) _rouletteItemEditor.Text = selected;
            UpdateRouletteItemButtons();
        };
        _rouletteItemEditorLabel.Content = "Добавить своё или изменить выбранное";
        _rouletteItemsPanel.Children.Add(_rouletteItemEditorLabel);
        _rouletteItemEditor.MaxLength = 140;
        _rouletteItemEditor.Margin = new Thickness(0, 0, 0, 10);
        _rouletteItemEditor.TextChanged += (_, _) => UpdateRouletteItemButtons();
        _rouletteItemEditor.KeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Enter) return;
            AddRouletteItem();
            e.Handled = true;
        };
        _rouletteItemsPanel.Children.Add(_rouletteItemEditor);

        var itemButtons = new Grid();
        itemButtons.ColumnDefinitions.Add(new ColumnDefinition());
        itemButtons.ColumnDefinitions.Add(new ColumnDefinition());
        _rouletteItemAdd.Content = "＋ Добавить своё";
        _rouletteItemAdd.Style = (Style)FindResource("Primary");
        _rouletteItemAdd.Padding = new Thickness(10, 8, 10, 8);
        _rouletteItemAdd.Margin = new Thickness(0, 0, 5, 0);
        _rouletteItemAdd.Click += (_, _) => AddRouletteItem();
        itemButtons.Children.Add(_rouletteItemAdd);
        _rouletteItemUpdate.Content = "Изменить";
        _rouletteItemUpdate.Padding = new Thickness(10, 8, 10, 8);
        _rouletteItemUpdate.Margin = new Thickness(5, 0, 0, 0);
        _rouletteItemUpdate.Click += (_, _) => UpdateRouletteItem();
        Grid.SetColumn(_rouletteItemUpdate, 1);
        itemButtons.Children.Add(_rouletteItemUpdate);
        _rouletteItemsPanel.Children.Add(itemButtons);

        itemsHeader.Margin = new Thickness(0, 15, 0, 8);
        _rouletteItemsPanel.Children.Add(itemsHeader);
        _rouletteItemsPanel.Children.Add(_rouletteItemsList);

        _rouletteItemRemove.Content = "Удалить выбранное";
        _rouletteItemRemove.Style = (Style)FindResource("Quiet");
        _rouletteItemRemove.Padding = new Thickness(8);
        _rouletteItemRemove.Margin = new Thickness(0, 5, 0, 0);
        _rouletteItemRemove.Click += (_, _) => RemoveRouletteItem();
        _rouletteItemsPanel.Children.Add(_rouletteItemRemove);

        _rouletteItemsHelp.Text = "Выберите задание, чтобы изменить или удалить его. Минимум — два задания.";
        _rouletteItemsHelp.Style = (Style)FindResource("Hint");
        _rouletteItemsHelp.TextWrapping = TextWrapping.Wrap;
        _rouletteItemsHelp.Margin = new Thickness(0, 6, 0, 18);
        _rouletteItemsPanel.Children.Add(_rouletteItemsHelp);
        _rouletteLiveTestButton.Content = "▶  Запустить тест на стриме";
        _rouletteLiveTestButton.Margin = new Thickness(0, 6, 0, 10);
        _rouletteLiveTestButton.Click += LiveRouletteTest_Click;
        stack.Children.Add(_rouletteLiveTestButton);
        _rouletteCopyButton.Content = "Копировать общую ссылку для OBS";
        _rouletteCopyButton.Style = (Style)FindResource("Quiet");
        _rouletteCopyButton.Padding = new Thickness(9);
        _rouletteCopyButton.Click += (_, _) =>
        {
            var wheel = _current?.Kind == RouletteKinds.Fortune;
            Clipboard.SetText(wheel ? $"{_server.BaseUrl}/widget/{_current!.Id}" : $"{_server.BaseUrl}/roulette/overlay");
            ActionStatus.Text = wheel ? "Отдельная ссылка колеса для OBS скопирована" : "Общая ссылка рулеток скопирована";
        };
        stack.Children.Add(_rouletteCopyButton);
        _rouletteTab = new TabItem { Header = "Рулетка", Visibility = Visibility.Collapsed, Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = stack } };
        SettingsTabs.Items.Add(_rouletteTab);
        _rouletteSeconds.ValueChanged += (_, _) => Changed();
    }

    private static void AddField(Panel parent, string label, Control control)
    {
        parent.Children.Add(new Label { Content = label });
        control.Margin = new Thickness(0, 0, 0, 16);
        parent.Children.Add(control);
    }

    private void LoadRouletteEditor(WidgetDefinition widget)
    {
        _rouletteSeconds.Value = Math.Clamp(widget.RouletteShowSeconds, 7, 30);
        _rouletteItemsList.Items.Clear();
        foreach (var item in Lines(widget.RouletteItems)) _rouletteItemsList.Items.Add(item);
        _rouletteItemsList.SelectedIndex = -1;
        _rouletteItemEditor.Clear();
        UpdateRouletteItemButtons();
    }

    private void ReadRouletteEditor(WidgetDefinition widget)
    {
        if (!RouletteKinds.IsRoulette(widget.Kind)) return;
        var items = _rouletteItemsList.Items.Cast<string>().Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
        if (widget.Kind is RouletteKinds.Viewer or RouletteKinds.Games or RouletteKinds.Fortune && items.Distinct(StringComparer.OrdinalIgnoreCase).Count() < 2)
            throw new InvalidOperationException(widget.Kind == RouletteKinds.Fortune ? "Добавьте минимум двух участников." : widget.Kind == RouletteKinds.Games ? "Добавьте минимум два приза." : "Добавьте минимум два задания.");
        widget.RouletteTriggerMode = "Только вручную";
        widget.RouletteShowSeconds = (int)_rouletteSeconds.Value;
        widget.RouletteItems = string.Join(Environment.NewLine, items);
    }

    private static string[] Lines(string? text) => (text ?? "").Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private void AddRouletteItem()
    {
        var games = _current?.Kind == RouletteKinds.Games;
        var wheel = _current?.Kind == RouletteKinds.Fortune;
        var value = _rouletteItemEditor.Text.Trim();
        if (value.Length == 0) { _rouletteItemsHelp.Text = wheel ? "Введите имя участника." : games ? "Введите приз или лимит стоимости." : "Введите текст задания."; return; }
        if (_rouletteItemsList.Items.Cast<string>().Any(x => x.Equals(value, StringComparison.OrdinalIgnoreCase)))
        { _rouletteItemsHelp.Text = wheel ? "Такой участник уже есть." : games ? "Такой приз уже есть." : "Такое задание уже есть."; return; }
        _rouletteItemsList.Items.Add(value);
        _rouletteItemsList.SelectedIndex = _rouletteItemsList.Items.Count - 1;
        _rouletteItemEditor.Clear();
        _rouletteItemsList.SelectedIndex = -1;
        _rouletteItemsHelp.Text = (wheel ? "Участник добавлен. " : games ? "Приз добавлен. " : "Задание добавлено. ") + "Нажмите «Сохранить изменения».";
        Changed();
        UpdateRouletteItemButtons();
    }

    private void UpdateRouletteItem()
    {
        var games = _current?.Kind == RouletteKinds.Games;
        var wheel = _current?.Kind == RouletteKinds.Fortune;
        if (_rouletteItemsList.SelectedIndex < 0) return;
        var value = _rouletteItemEditor.Text.Trim();
        if (value.Length == 0) { _rouletteItemsHelp.Text = wheel ? "Имя участника не может быть пустым." : games ? "Приз не может быть пустым." : "Текст задания не может быть пустым."; return; }
        var index = _rouletteItemsList.SelectedIndex;
        if (_rouletteItemsList.Items.Cast<string>().Where((_, i) => i != index).Any(x => x.Equals(value, StringComparison.OrdinalIgnoreCase)))
        { _rouletteItemsHelp.Text = wheel ? "Такой участник уже есть." : games ? "Такой приз уже есть." : "Такое задание уже есть."; return; }
        _rouletteItemsList.Items[index] = value;
        _rouletteItemsList.SelectedIndex = index;
        _rouletteItemsHelp.Text = (wheel ? "Участник изменён. " : games ? "Приз изменён. " : "Задание изменено. ") + "Нажмите «Сохранить изменения».";
        Changed();
        UpdateRouletteItemButtons();
    }

    private void RemoveRouletteItem()
    {
        var games = _current?.Kind == RouletteKinds.Games;
        var wheel = _current?.Kind == RouletteKinds.Fortune;
        if (_rouletteItemsList.SelectedIndex < 0) return;
        if (_rouletteItemsList.Items.Count <= 2) { _rouletteItemsHelp.Text = wheel ? "В списке должно остаться минимум два участника." : games ? "В рулетке должно остаться минимум два приза." : "В рулетке должно остаться минимум два задания."; return; }
        var index = _rouletteItemsList.SelectedIndex;
        _rouletteItemsList.Items.RemoveAt(index);
        _rouletteItemsList.SelectedIndex = Math.Min(index, _rouletteItemsList.Items.Count - 1);
        _rouletteItemsHelp.Text = (wheel ? "Участник удалён. " : games ? "Приз удалён. " : "Задание удалено. ") + "Нажмите «Сохранить изменения».";
        Changed();
        UpdateRouletteItemButtons();
    }

    private void UpdateRouletteItemButtons()
    {
        var hasText = !string.IsNullOrWhiteSpace(_rouletteItemEditor.Text);
        _rouletteItemAdd.IsEnabled = hasText;
        _rouletteItemUpdate.IsEnabled = hasText && _rouletteItemsList.SelectedIndex >= 0;
        _rouletteItemRemove.IsEnabled = _rouletteItemsList.SelectedIndex >= 0 && _rouletteItemsList.Items.Count > 2;
        _rouletteItemsCount.Text = $"{_rouletteItemsList.Items.Count} шт.";
    }

    private void ConfigureRouletteEditor(string? kind)
    {
        var roulette = RouletteKinds.IsRoulette(kind);
        _rouletteTab.Visibility = roulette ? Visibility.Visible : Visibility.Collapsed;
        RouletteModeTabsHost.Visibility = RouletteKinds.IsGroupedRoulette(kind) ? Visibility.Visible : Visibility.Collapsed;
        UpdateRouletteModeButtons(kind);
        var editableList = kind is RouletteKinds.Viewer or RouletteKinds.Games or RouletteKinds.Fortune;
        _rouletteItemsPanel.Visibility = editableList ? Visibility.Visible : Visibility.Collapsed;
        var fortune = kind == RouletteKinds.Fortune;
        if (_fortuneControlsPanel.Tag is UIElement fortuneControls) fortuneControls.Visibility = fortune ? Visibility.Visible : Visibility.Collapsed;
        _rouletteLiveTestButton.Visibility = fortune ? Visibility.Collapsed : Visibility.Visible;
        _rouletteCopyButton.Content = fortune ? "Копировать отдельную ссылку колеса для OBS" : "Копировать общую ссылку для OBS";
        if (fortune)
        {
            UpdateFortuneControlStatus();
            SettingsTabs.SelectedItem = _rouletteTab;
        }
        if (editableList)
        {
            var games = kind == RouletteKinds.Games;
            var wheel = kind == RouletteKinds.Fortune;
            _rouletteItemsTitle.Text = wheel ? "Участники" : games ? "Призы и лимиты" : "Список заданий";
            _rouletteItemEditorLabel.Content = wheel ? "Добавить участника или изменить выбранного" : games ? "Добавить лимит или изменить выбранный" : "Добавить своё или изменить выбранное";
            _rouletteItemAdd.Content = wheel ? "＋ Добавить участника" : games ? "＋ Добавить приз" : "＋ Добавить своё";
            _rouletteItemRemove.Content = wheel ? "Удалить выбранного участника" : games ? "Удалить выбранный приз" : "Удалить выбранное";
            _rouletteItemsHelp.Text = wheel
                ? "Как в PointAuc: каждый запуск исключает выпавшего участника. Из двух последних колесо выберет победителя."
                : games
                ? "Каждая строка — возможный приз зрителю. До 3 000 ₽ — около 10%, до 6 000 ₽ — около 5%. Минимум — два приза."
                : "Выберите задание, чтобы изменить или удалить его. Минимум — два задания.";
        }
        if (!roulette)
        {
            if (SettingsTabs.SelectedItem == _rouletteTab) SettingsTabs.SelectedIndex = 0;
            return;
        }
        _rouletteStatus.Text = kind == RouletteKinds.Killer ? "☠ Маньяк + 4 разных перка · список обновляется автоматически" : kind == RouletteKinds.Survivor ? "♟ Выживший + 4 разных перка · список обновляется автоматически" : kind == RouletteKinds.Games ? "🎮 Зрителю выпадает лимит стоимости игры-подарка" : kind == RouletteKinds.Fortune ? "🎡 Большое огненное колесо участников на выбывание" : "★ Один случайный результат из вашего списка";
        AnimationBox.IsEnabled = false;
        PreviewTestButton.Content = kind == RouletteKinds.Fortune ? "▶  Проверить выбывание" : "▶  Проверить прокрутку";
        PreviewHint.Text = kind == RouletteKinds.Fortune
            ? "Живой источник OBS · здесь видно то же колесо и результат, что на стриме"
            : "Живой источник OBS · здесь видна та же рулетка и прокрутка, что на стриме";
        TextHelp.Text = "Название сверху выводится на рулетке. Запуск вручную.";
    }

    private void UpdateRouletteModeButtons(string? selectedKind)
    {
        foreach (var pair in _rouletteModeButtons)
        {
            var selected = pair.Key == selectedKind;
            pair.Value.Style = (Style)FindResource(selected ? "Primary" : "Quiet");
            pair.Value.IsEnabled = !selected;
            pair.Value.Opacity = selected ? 1 : .82;
        }
    }

    private async void RouletteMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string kind } || _current?.Kind == kind) return;
        await SwitchRouletteModeAsync(kind);
    }

    private async Task SwitchRouletteModeAsync(string kind)
    {
        if (!RouletteKinds.IsRoulette(kind)) return;
        if (_current?.Kind == kind)
        {
            UpdateRouletteModeButtons(kind);
            return;
        }
        _debounce.Stop();
        if (_dirty && !SaveCurrent()) return;
        var target = _store.All.FirstOrDefault(x => x.Kind == kind);
        if (target is null)
        {
            ActionStatus.Text = "Не найдены настройки этой рулетки";
            return;
        }
        _current = target;
        LoadEditor(target);
        ShowEditor();
        await RefreshPreview(false);
    }

    private async void LiveRouletteTest_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _debounce.Stop();
            var draft = ReadEditor();
            if (_dirty && !SaveCurrent()) return;
            await _roulette.SpinAsync(draft.Id, "Тестовый зритель", "Тест из Tim Stream Tools");
            if (draft.Kind == RouletteKinds.Fortune)
            {
                UpdateFortuneControlStatus();
                ActionStatus.Text = "Колесо запущено в отдельном источнике OBS · выпавший участник исключён";
            }
            else ActionStatus.Text = "Тест отправлен в общий оверлей OBS";
            await Task.Delay(50);
        }
        catch (Exception ex) { ActionStatus.Text = ex.Message; }
    }

    private void UpdateRouletteStatus()
    {
        if (_rouletteTab.Visibility != Visibility.Visible) return;
        UpdateFortuneControlStatus();
    }

    private void UpdateFortuneControlStatus()
    {
        if (_current?.Kind != RouletteKinds.Fortune) return;
        var progress = _roulette.GetFortuneProgress(_current.Id);
        _fortuneRoundStatus.Text = progress.Remaining <= 2
            ? $"Финал: осталось {progress.Remaining} из {progress.Total}"
            : $"В игре: {progress.Remaining} из {progress.Total} участников";
    }
}
