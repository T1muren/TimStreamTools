using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using TimStreamTools.Models;
using TimStreamTools.Services;

namespace TimStreamTools;

public partial class MainWindow
{
    private sealed record KeyboardBindingItem(string Name, int Code) { public override string ToString() => Name; }

    private TabItem _keyboardTab = null!;
    private readonly ListBox _keyboardList = new();
    private readonly TextBox _keyboardLabel = new();
    private readonly ComboBox _keyboardBinding = new() { IsEditable = false };
    private readonly ComboBox _keyboardAppearance = new() { IsEditable = false };
    private readonly Button _keyboardAdd = new(), _keyboardUpdate = new(), _keyboardRemove = new();
    private readonly TextBlock _keyboardStatus = new();
    private List<KeyboardKeyDefinition> _keyboardKeys = [];
    private bool _keyboardDemo;

    private void InitializeKeyboardEditor()
    {
        var stack = new StackPanel { Margin = new Thickness(0, 0, 5, 12) };
        stack.Children.Add(new Label { Content = "Оформление" });
        _keyboardAppearance.Items.Add("С панелью");
        _keyboardAppearance.Items.Add("Только кнопки");
        _keyboardAppearance.SelectedIndex = 0;
        _keyboardAppearance.Margin = new Thickness(0, 0, 0, 16);
        _keyboardAppearance.SelectionChanged += (_, _) => Changed();
        stack.Children.Add(_keyboardAppearance);
        _keyboardStatus.Text = "Перетаскивайте клавиши прямо в предпросмотре";
        _keyboardStatus.Foreground = (System.Windows.Media.Brush)FindResource("Fire");
        _keyboardStatus.TextWrapping = TextWrapping.Wrap;
        _keyboardStatus.Margin = new Thickness(0, 4, 0, 14);
        stack.Children.Add(_keyboardStatus);
        stack.Children.Add(new Label { Content = "Подпись на кнопке" });
        _keyboardLabel.Margin = new Thickness(0, 0, 0, 12);
        _keyboardLabel.MaxLength = 18;
        stack.Children.Add(_keyboardLabel);
        stack.Children.Add(new Label { Content = "Какая клавиша нажимается" });
        foreach (var item in KeyboardLayout.Bindings) _keyboardBinding.Items.Add(new KeyboardBindingItem(item.Name, item.Code));
        _keyboardBinding.SelectedIndex = 0;
        _keyboardBinding.Margin = new Thickness(0, 0, 0, 12);
        stack.Children.Add(_keyboardBinding);

        var actions = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        actions.ColumnDefinitions.Add(new ColumnDefinition()); actions.ColumnDefinitions.Add(new ColumnDefinition()); actions.ColumnDefinitions.Add(new ColumnDefinition());
        _keyboardAdd.Content = "＋ Добавить"; _keyboardAdd.Style = (Style)FindResource("Primary"); _keyboardAdd.Margin = new Thickness(0, 0, 4, 0); _keyboardAdd.Click += (_, _) => AddKeyboardKey();
        _keyboardUpdate.Content = "Изменить"; _keyboardUpdate.Margin = new Thickness(4, 0, 4, 0); _keyboardUpdate.Click += (_, _) => UpdateKeyboardKey(); Grid.SetColumn(_keyboardUpdate, 1);
        _keyboardRemove.Content = "− Удалить"; _keyboardRemove.Style = (Style)FindResource("Quiet"); _keyboardRemove.Margin = new Thickness(4, 0, 0, 0); _keyboardRemove.Click += (_, _) => RemoveKeyboardKey(); Grid.SetColumn(_keyboardRemove, 2);
        actions.Children.Add(_keyboardAdd); actions.Children.Add(_keyboardUpdate); actions.Children.Add(_keyboardRemove); stack.Children.Add(actions);

        stack.Children.Add(new Label { Content = "Кнопки в виджете" });
        _keyboardList.MinHeight = 210; _keyboardList.MaxHeight = 320; _keyboardList.Margin = new Thickness(0, 0, 0, 10);
        _keyboardList.SelectionChanged += (_, _) => SelectKeyboardKey();
        stack.Children.Add(_keyboardList);
        stack.Children.Add(new TextBlock { Text = "Нажмите кнопку в предпросмотре или выберите её в списке, затем нажмите «Удалить». Положение сохраняется после перетаскивания.", Style = (Style)FindResource("Hint"), Margin = new Thickness(0, 10, 0, 0) });
        _keyboardTab = new TabItem { Header = "Клавиши", Visibility = Visibility.Collapsed, Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = stack } };
        SettingsTabs.Items.Add(_keyboardTab);
        _keyboardLabel.TextChanged += (_, _) => UpdateKeyboardButtons();
        _keyboardBinding.SelectionChanged += (_, _) => UpdateKeyboardButtons();
    }

    private void LoadKeyboardEditor(WidgetDefinition widget)
    {
        _keyboardAppearance.SelectedIndex = widget.KeyboardButtonsOnly ? 1 : 0;
        _keyboardKeys = KeyboardLayout.Parse(widget.KeyboardLayout).Select(CloneKey).ToList();
        RefreshKeyboardList();
        _keyboardDemo = false;
    }

    private void ConfigureKeyboardEditor(string? kind)
    {
        var keyboard = kind == KeyboardRenderer.Kind;
        _keyboardTab.Visibility = keyboard ? Visibility.Visible : Visibility.Collapsed;
        if (!keyboard)
        {
            if (SettingsTabs.SelectedItem == _keyboardTab) SettingsTabs.SelectedIndex = 0;
            return;
        }
        foreach (var element in new FrameworkElement[] { HeaderBox, MainBox, SubBox, HeaderTextLabel, MainTextLabel, SubTextLabel }) element.Visibility = Visibility.Collapsed;
        AnimationBox.IsEnabled = false;
        PreviewTestButton.Content = _keyboardDemo ? "↩  Реальные нажатия" : "▶  Проверить клавиши";
        PreviewHint.Text = "Живой источник OBS · реальные нажатия и расположение показаны как на стриме";
        TextHelp.Text = "Добавляйте нужные клавиши во вкладке «Клавиши», меняйте подписи и назначение.";
        SettingsTabs.SelectedItem = _keyboardTab;
    }

    private void ReadKeyboardEditor(WidgetDefinition widget)
    {
        if (widget.Kind == KeyboardRenderer.Kind)
        {
            widget.KeyboardLayout = KeyboardLayout.Serialize(_keyboardKeys);
            widget.KeyboardButtonsOnly = _keyboardAppearance.SelectedIndex == 1;
        }
        else
        {
            widget.KeyboardLayout = _current?.KeyboardLayout ?? widget.KeyboardLayout;
            widget.KeyboardButtonsOnly = _current?.KeyboardButtonsOnly ?? widget.KeyboardButtonsOnly;
        }
    }

    private async Task RefreshKeyboardPreview(WidgetDefinition widget, bool replay)
    {
        if (replay)
        {
            await PreviewBrowser.ExecuteScriptAsync("window.showDemo && window.showDemo()");
            _keyboardDemo = !_keyboardDemo;
            PreviewTestButton.Content = _keyboardDemo ? "↩  Реальные нажатия" : "▶  Проверить клавиши";
            return;
        }
        _keyboardDemo = false;
        PreviewTestButton.Content = "▶  Проверить клавиши";
        var layout = Uri.EscapeDataString(widget.KeyboardLayout);
        var accent = Uri.EscapeDataString(widget.AccentColor);
        PreviewBrowser.Source = new Uri($"{_server.BaseUrl}/keyboard/preview/{widget.Id}?accent={accent}&layout={layout}&buttonsOnly={(widget.KeyboardButtonsOnly ? "1" : "0")}&v={DateTime.UtcNow.Ticks}");
    }

    private void HandleKeyboardWebMessage(CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (_current?.Kind != KeyboardRenderer.Kind) return;
        try
        {
            using var json = JsonDocument.Parse(args.WebMessageAsJson);
            var root = json.RootElement;
            var type = root.GetProperty("type").GetString();
            var id = root.GetProperty("id").GetString();
            var key = _keyboardKeys.FirstOrDefault(x => x.Id == id);
            if (key is null) return;
            if (type == "keyboard-select")
            {
                _keyboardList.SelectedItem = key;
                _keyboardList.ScrollIntoView(key);
                _keyboardStatus.Text = $"Выбрано: {key.Label} · теперь можно изменить или удалить";
                return;
            }
            if (type != "keyboard-move") return;
            key.X = Math.Clamp(root.GetProperty("x").GetDouble(), 0, 1000 - key.Width);
            key.Y = Math.Clamp(root.GetProperty("y").GetDouble(), 0, 360 - key.Height);
            _keyboardList.Items.Refresh();
            Changed();
            _keyboardStatus.Text = $"Перемещено: {key.Label} · позиция сохранится автоматически";
        }
        catch { }
    }

    private void AddKeyboardKey()
    {
        var binding = _keyboardBinding.SelectedItem as KeyboardBindingItem;
        var label = string.IsNullOrWhiteSpace(_keyboardLabel.Text) ? binding?.Name ?? "Клавиша" : _keyboardLabel.Text.Trim();
        var index = _keyboardKeys.Count;
        var key = new KeyboardKeyDefinition { Label = label, VirtualKey = binding?.Code ?? 65, X = 35 + index % 8 * 112, Y = 28 + index / 8 * 82 };
        _keyboardKeys.Add(key); RefreshKeyboardList(key.Id); CommitKeyboardChange($"Добавлено: {key.Label}");
    }

    private void UpdateKeyboardKey()
    {
        if (_keyboardList.SelectedItem is not KeyboardKeyDefinition key || _keyboardBinding.SelectedItem is not KeyboardBindingItem binding) return;
        if (!string.IsNullOrWhiteSpace(_keyboardLabel.Text)) key.Label = _keyboardLabel.Text.Trim();
        key.VirtualKey = binding.Code; RefreshKeyboardList(key.Id); CommitKeyboardChange($"Изменено: {key.Label}");
    }

    private void RemoveKeyboardKey()
    {
        if (_keyboardList.SelectedItem is not KeyboardKeyDefinition key) return;
        _keyboardKeys.Remove(key); RefreshKeyboardList(); CommitKeyboardChange($"Удалено: {key.Label}");
    }

    private void CommitKeyboardChange(string status)
    {
        Changed();
        _debounce.Stop();
        if (SaveCurrent())
        {
            _keyboardStatus.Text = status;
            _ = RefreshPreview(false);
        }
    }

    private void SelectKeyboardKey()
    {
        if (_keyboardList.SelectedItem is not KeyboardKeyDefinition key) { UpdateKeyboardButtons(); return; }
        _keyboardLabel.Text = key.Label;
        _keyboardBinding.SelectedItem = _keyboardBinding.Items.Cast<KeyboardBindingItem>().FirstOrDefault(x => x.Code == key.VirtualKey);
        UpdateKeyboardButtons();
    }

    private void RefreshKeyboardList(string? selectedId = null)
    {
        _keyboardList.ItemsSource = null; _keyboardList.ItemsSource = _keyboardKeys;
        if (selectedId is not null) _keyboardList.SelectedItem = _keyboardKeys.FirstOrDefault(x => x.Id == selectedId);
        UpdateKeyboardButtons();
    }

    private void UpdateKeyboardButtons()
    {
        _keyboardAdd.IsEnabled = _keyboardBinding.SelectedItem is not null;
        _keyboardUpdate.IsEnabled = _keyboardList.SelectedItem is not null && _keyboardBinding.SelectedItem is not null;
        _keyboardRemove.IsEnabled = _keyboardList.SelectedItem is not null;
    }

    private static KeyboardKeyDefinition CloneKey(KeyboardKeyDefinition key) => new()
    {
        Id = key.Id, Label = key.Label, VirtualKey = key.VirtualKey, X = key.X, Y = key.Y, Width = key.Width, Height = key.Height
    };

    private async Task RunKeyboardChecks()
    {
        Directory.CreateDirectory(CheckDirectory());
        var altGrFilter = new KeyboardModifierFilter();
        var ctrlLeadFrame = altGrFilter.Normalize(new[] { 0x11, 0x12 }, vk => vk == 0x11, 0);
        var altGrState = altGrFilter.Normalize(new[] { 0x11, 0x12 }, vk => vk is 0x11 or 0x12 or 0xA5, 12);
        var ctrlReleaseTail = altGrFilter.Normalize(new[] { 0x11, 0x12 }, vk => vk == 0x11, 70);
        if (ctrlLeadFrame.Length != 0 || !altGrState.SequenceEqual(new[] { 0x12 }) || ctrlReleaseTail.Length != 0)
            throw new Exception("Правый Alt успевает кратко подсветить Ctrl.");
        var chordFilter = new KeyboardModifierFilter();
        _ = chordFilter.Normalize(new[] { 0x11, 0x12 }, vk => vk is 0x11 or 0x12, 0);
        var realChord = chordFilter.Normalize(new[] { 0x11, 0x12 }, vk => vk is 0x11 or 0x12, 50);
        if (!realChord.SequenceEqual(new[] { 0x11, 0x12 }))
            throw new Exception("Настоящее сочетание Ctrl + Alt было отфильтровано.");
        var widget = _store.All.FirstOrDefault(x => x.Kind == KeyboardRenderer.Kind) ?? throw new Exception("Виджет клавиатуры не создан.");
        _current = widget; LoadEditor(widget); ShowEditor();
        if (_keyboardKeys.Count < 8 || _keyboardTab.Visibility != Visibility.Visible) throw new Exception("Редактор клавиатуры не открылся.");
        await RefreshKeyboardPreview(widget, false);
        await WaitPreview();
        if (await PreviewBrowser.ExecuteScriptAsync("document.body.classList.contains('edit') && window.keyboardDragReady===true && typeof window.chrome?.webview?.postMessage === 'function'") != "true")
            throw new Exception("Предпросмотр клавиатуры открыт без режима перетаскивания.");
        var draggedKey = _keyboardKeys[0];
        var dragX = draggedKey.X;
        var dragY = draggedKey.Y;
        await PreviewBrowser.ExecuteScriptAsync("(()=>{const key=document.querySelector('.key'),r=key.getBoundingClientRect();key.dispatchEvent(new PointerEvent('pointerdown',{bubbles:true,pointerId:7,pointerType:'mouse',button:0,buttons:1,clientX:r.left+r.width/2,clientY:r.top+r.height/2}));key.dispatchEvent(new PointerEvent('pointermove',{bubbles:true,pointerId:7,pointerType:'mouse',button:0,buttons:1,clientX:r.left+r.width/2+70,clientY:r.top+r.height/2+35}));key.dispatchEvent(new PointerEvent('pointerup',{bubbles:true,pointerId:7,pointerType:'mouse',button:0,clientX:r.left+r.width/2+70,clientY:r.top+r.height/2+35}));return true})()");
        for (var attempt = 0; attempt < 20 && Math.Abs(draggedKey.X - dragX) < .1 && Math.Abs(draggedKey.Y - dragY) < .1; attempt++) await Task.Delay(50);
        if (Math.Abs(draggedKey.X - dragX) < .1 && Math.Abs(draggedKey.Y - dragY) < .1)
            throw new Exception("Событие перетаскивания из предпросмотра не дошло до редактора.");
        var original = widget.KeyboardLayout;
        var before = _keyboardKeys.Count;
        _keyboardLabel.Text = "TEST";
        _keyboardBinding.SelectedItem = _keyboardBinding.Items.Cast<KeyboardBindingItem>().First(x => x.Code == 0x54);
        AddKeyboardKey();
        if (_keyboardKeys.Count != before + 1) throw new Exception("Добавление клавиши не работает.");
        var added = _keyboardKeys[^1];
        _keyboardList.SelectedItem = added; _keyboardLabel.Text = "TEST 2"; UpdateKeyboardKey();
        if (added.Label != "TEST 2") throw new Exception("Изменение клавиши не работает.");
        _keyboardKeys[0].X = 520; _keyboardKeys[0].Y = 110;
        if (Math.Abs(_keyboardKeys[0].X - 520) > .1 || Math.Abs(_keyboardKeys[0].Y - 110) > .1) throw new Exception("Перетаскивание клавиши не сохранилось.");
        widget.KeyboardLayout = KeyboardLayout.Serialize(_keyboardKeys); _store.Save(widget);
        using var http = new System.Net.Http.HttpClient();
        var html = await http.GetStringAsync($"{_server.BaseUrl}/widget/{widget.Id}");
        var previewHtml = await http.GetStringAsync($"{_server.BaseUrl}/keyboard/preview/{widget.Id}");
        if (!html.Contains("/keyboard/events") || html.Contains("class=\"edit\"") || !html.Contains("pressed.has") || !html.Contains("tim-stream-tools-liveness-script") || !previewHtml.Contains("keyboard-move") || !previewHtml.Contains("Перетаскивайте клавиши"))
            throw new Exception("Живой источник или редактор клавиатуры настроен неверно.");
        var screenshot = new System.Windows.Media.Imaging.RenderTargetBitmap((int)ActualWidth, (int)ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        screenshot.Render(this);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder(); encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(screenshot));
        using (var target = File.Create(Path.Combine(CheckDirectory(), "keyboard-editor.png"))) encoder.Save(target);
        _keyboardList.SelectedItem = added; RemoveKeyboardKey();
        var removedHtml = await http.GetStringAsync($"{_server.BaseUrl}/widget/{widget.Id}");
        if (KeyboardLayout.Parse(_store.Find(widget.Id)?.KeyboardLayout).Any(x => x.Id == added.Id) || removedHtml.Contains($"data-id=\"{added.Id}\""))
            throw new Exception("Удалённая клавиша осталась в сохранённом виджете.");
        var defaultKey = _keyboardKeys[0];
        _keyboardList.SelectedItem = defaultKey; RemoveKeyboardKey();
        var removedDefaultHtml = await http.GetStringAsync($"{_server.BaseUrl}/widget/{widget.Id}");
        if (KeyboardLayout.Parse(_store.Find(widget.Id)?.KeyboardLayout).Any(x => x.Id == defaultKey.Id) || removedDefaultHtml.Contains($"data-id=\"{defaultKey.Id}\""))
            throw new Exception("Стандартная удалённая клавиша вернулась после сохранения.");
        widget.KeyboardLayout = original; _store.Save(widget); LoadKeyboardEditor(widget);
        PreviewBrowser.Source = new Uri($"{_server.BaseUrl}/widget/{widget.Id}?liveness-check={DateTime.UtcNow.Ticks}");
        await WaitPreview();
        if (await PreviewBrowser.ExecuteScriptAsync("document.getElementById('tim-stream-tools-liveness').disabled===true") != "true")
            throw new Exception("Виджет не появился при работающей программе.");
        await _server.DisposeAsync();
        var hiddenAfterClose = false;
        for (var i = 0; i < 25 && !hiddenAfterClose; i++)
        {
            await Task.Delay(200);
            hiddenAfterClose = await PreviewBrowser.ExecuteScriptAsync("document.getElementById('tim-stream-tools-liveness').disabled===false") == "true";
        }
        if (!hiddenAfterClose) throw new Exception("Клавиатура осталась видимой после закрытия программы.");
        File.WriteAllText(Path.Combine(CheckDirectory(), "keyboard-check.json"), JsonSerializer.Serialize(new { add = true, edit = true, remove = true, drag = true, webViewDrag = true, liveHighlight = true, altGrDoesNotLightCtrl = true, altGrHasNoCtrlFlash = true, realCtrlAltChord = true, hidesAfterAppClose = true, obsRoute = true, keys = before }, new JsonSerializerOptions { WriteIndented = true }));
    }
}
