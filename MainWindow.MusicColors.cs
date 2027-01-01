using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TimStreamTools.Models;
using TimStreamTools.Services;

namespace TimStreamTools;
public partial class MainWindow
{
    private readonly StackPanel _musicColorsPanel = new() { Visibility = Visibility.Collapsed };
    private readonly TextBox _barStart = new(), _barEnd = new(), _barBackground = new(), _timeColor = new();
    private readonly StackPanel _musicLayoutPanel = new() { Visibility = Visibility.Collapsed };
    private readonly ComboBox _musicLayout = new();
    private readonly TextBox _musicGlow = new();
    private readonly CheckBox _musicGlowFromCover = new() { Content = "Брать цвет из обложки", Margin = new Thickness(0,0,0,8) };
    private readonly Button _resetDefaultsButton = new() { Content = "По умолчанию", Margin = new Thickness(0, 14, 0, 20) };

    private void InitializeMusicColors()
    {
        var style = (StackPanel)AnimationBox.Parent;
        style.Children.Insert(Math.Max(0, style.Children.IndexOf(AnimationBox) - 1), _musicLayoutPanel);
        _musicLayoutPanel.Children.Add(new Label { Content = "Расположение" });
        foreach (var value in new[] { "Горизонтально", "Обложка сверху" }) _musicLayout.Items.Add(new ComboBoxItem { Content = value });
        _musicLayout.SelectedIndex = 0; _musicLayout.Margin = new Thickness(0,0,0,22);
        _musicLayout.SelectionChanged += (_, _) =>
        {
            if (!_loading)
            {
                var vertical = (_musicLayout.SelectedItem as ComboBoxItem)?.Content?.ToString() == "Обложка сверху";
                if (vertical && WidthBox.Text == "1400" && HeightBox.Text == "360") { WidthBox.Text = "560"; HeightBox.Text = "680"; }
                else if (!vertical && WidthBox.Text == "560" && HeightBox.Text == "680") { WidthBox.Text = "1400"; HeightBox.Text = "360"; }
            }
            Changed();
        };
        _musicLayoutPanel.Children.Add(_musicLayout);
        var parent = (StackPanel)GoalSettings.Parent;
        parent.Children.Insert(parent.Children.IndexOf(GoalSettings), _musicColorsPanel);
        _musicColorsPanel.Children.Add(new TextBlock { Text = "ВНУТРЕННЕЕ СВЕЧЕНИЕ", FontWeight = FontWeights.Bold, Margin = new Thickness(0,0,0,8) });
        _musicColorsPanel.Children.Add(_musicGlowFromCover);
        _musicGlowFromCover.Checked += (_, _) => Changed();
        _musicGlowFromCover.Unchecked += (_, _) => Changed();
        AddColor("Свой цвет (или без обложки)", _musicGlow);
        _musicColorsPanel.Children.Add(new TextBlock { Text = "ШКАЛА ВРЕМЕНИ", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 8) });
        AddColor("Цвет 1 — начало шкалы", _barStart);
        AddColor("Цвет 2 — конец шкалы", _barEnd);
        AddColor("Фон шкалы", _barBackground);
        AddColor("Цифры времени", _timeColor);
        _musicColorsPanel.Children.Add(new TextBlock { Text = "Одинаковые цвета начала и конца — однотонная полоса.", TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("Muted"), Margin = new Thickness(0,0,0,12) });
        _resetDefaultsButton.Click += ResetWidgetDefaults_Click;
        parent.Children.Add(_resetDefaultsButton);
    }
    private void AddColor(string title, TextBox box)
    {
        _musicColorsPanel.Children.Add(new Label { Content = title });
        var row = new Grid { Margin = new Thickness(0,0,0,8) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
        var sample = new Button
        {
            Width = 36,
            Height = 36,
            Padding = new Thickness(0),
            Margin = new Thickness(0,0,8,0),
            ToolTip = "Открыть полную палитру цветов"
        };
        sample.Click += (_, _) => OpenColorPicker(box);
        row.Children.Add(sample);
        box.MaxLength = 7;
        Grid.SetColumn(box, 1);
        row.Children.Add(box);
        var palette = CreatePaletteButton();
        palette.Margin = new Thickness(8,0,0,0);
        palette.Click += (_, _) => OpenColorPicker(box);
        Grid.SetColumn(palette, 2);
        row.Children.Add(palette);
        box.TextChanged += (_, _) =>
        {
            if (Regex.IsMatch(box.Text.Trim(), "^#[0-9a-fA-F]{6}$")) sample.Background = (Brush)new BrushConverter().ConvertFromString(box.Text.Trim())!;
            Changed();
        };
        _musicColorsPanel.Children.Add(row);
        var swatches = new WrapPanel { Margin = new Thickness(0,0,0,14) };
        foreach (var color in new[] { "#FF7417", "#FFD57A", "#EF5346", "#A785FF", "#49CFFF", "#FFFFFF", "#403630" })
        {
            var button = new Button { Width = 29, Height = 27, Padding = new Thickness(0), Margin = new Thickness(0,0,5,0), Background = (Brush)new BrushConverter().ConvertFromString(color)!, ToolTip = color };
            button.Click += (_, _) => box.Text = color;
            swatches.Children.Add(button);
        }
        _musicColorsPanel.Children.Add(swatches);
    }
    private void LoadMusicColors(WidgetDefinition w)
    {
        _barStart.Text = w.MusicBarStart; _barEnd.Text = w.MusicBarEnd;
        _barBackground.Text = w.MusicBarBackground; _timeColor.Text = w.MusicTimeColor;
        _musicGlow.Text = w.MusicGlowColor;
        _musicGlowFromCover.IsChecked = w.MusicGlowFromCover;
    }
    private void LoadMusicLayout(WidgetDefinition w) => SelectCombo(_musicLayout, w.MusicLayout == "Обложка сверху" ? w.MusicLayout : "Горизонтально");
    private void ValidateMusicColors()
    {
        foreach (var box in new[] { _barStart, _barEnd, _barBackground, _timeColor, _musicGlow })
            if (!Regex.IsMatch(box.Text.Trim(), "^#[0-9a-fA-F]{6}$")) throw new InvalidOperationException("Цвет виджета: # и шесть символов, например #FF7417.");
    }
    private async Task RunMusicColorChecks()
    {
        Directory.CreateDirectory(CheckDirectory());
        var original = _store.All.First(w => w.Kind == MusicRenderer.Kind);
        WidgetList.SelectedItem = WidgetList.Items.Cast<WidgetDefinition>().First(w => w.Id == original.Id);
        SettingsTabs.SelectedIndex = 0;
        _barStart.Text = "#49CFFF"; _barEnd.Text = "#A785FF"; _barBackground.Text = "#102030"; _timeColor.Text = "#ABCDEF";
        _musicGlow.Text = "#7E55C0"; _musicGlowFromCover.IsChecked = true;
        SelectCombo(_musicLayout, "Обложка сверху");
        _debounce.Stop(); await ReloadMusicPreview();
        await PreviewBrowser.ExecuteScriptAsync("window.showDemo()");
        await Task.Delay(900);
        var colors = await PreviewBrowser.ExecuteScriptAsync("JSON.stringify({fill:getComputedStyle(ui.bar).backgroundImage,bg:getComputedStyle(document.querySelector('.progress')).backgroundColor,time:getComputedStyle(document.querySelector('.times')).color})");
        var decoded = JsonSerializer.Deserialize<string>(colors)!;
        if (!decoded.Contains("73, 207, 255") || !decoded.Contains("167, 133, 255") || !decoded.Contains("16, 32, 48") || !decoded.Contains("171, 205, 239")) throw new Exception("Preview colors mismatch: " + decoded);
        var glow = await PreviewBrowser.ExecuteScriptAsync("""
            (() => { try {
              const panel=document.querySelector('.panel');
              const tint=coverTint(Uint8ClampedArray.from([0,65,180,255,0,75,190,255,255,255,255,255]));
              const initial=getComputedStyle(panel,'::before').backgroundImage;
              ui.player.style.setProperty('--inner-glow',tint);
              const sampled=getComputedStyle(panel,'::before').backgroundImage;
              ui.player.style.removeProperty('--inner-glow');
              const [r,g,b]=(tint||'').match(/\d+/g)?.map(Number)||[];
              return JSON.stringify({ok:GLOW_FROM_COVER && r===0 && g>=65 && g<=75 && b>=180 && b<=190 && initial!=='none' && sampled!==initial,mode:GLOW_FROM_COVER,tint,initial,sampled});
            } catch (e) { return JSON.stringify({ok:false,error:String(e)}); } })()
            """);
        var glowText = JsonSerializer.Deserialize<string>(glow) ?? "{}";
        using var glowResult = JsonDocument.Parse(glowText);
        if (!glowResult.RootElement.TryGetProperty("ok", out var glowOk) || !glowOk.GetBoolean()) throw new Exception("Cover glow preview mismatch: " + glowText);
        var layoutRaw = await PreviewBrowser.ExecuteScriptAsync("(()=>{const c=document.querySelector('.cover-wrap').getBoundingClientRect(),t=document.querySelector('.title').getBoundingClientRect(),p=ui.player;return JSON.stringify({layout:p.dataset.layout,coverWidth:c.width,coverBottom:c.bottom,titleTop:t.top})})()");
        var layoutText = JsonSerializer.Deserialize<string>(layoutRaw)!;
        using var layoutDoc = JsonDocument.Parse(layoutText);
        var layoutRoot = layoutDoc.RootElement;
        if (layoutRoot.GetProperty("layout").GetString() != "vertical" || layoutRoot.GetProperty("titleTop").GetDouble() <= layoutRoot.GetProperty("coverBottom").GetDouble() || layoutRoot.GetProperty("coverWidth").GetDouble() <= 100) throw new Exception("Vertical cover/title layout mismatch: " + layoutText);
        if (_store.Find(original.Id)!.MusicBarStart != original.MusicBarStart) throw new Exception("Preview changed saved data");
        if (!SaveCurrent()) throw new Exception("Save colors failed");
        var saved = new WidgetStore().Find(original.Id)!;
        if (!saved.MusicGlowFromCover || saved.MusicGlowColor != "#7E55C0" || !saved.Clone().MusicGlowFromCover || saved.Clone().MusicGlowColor != saved.MusicGlowColor) throw new Exception("Inner glow persistence/clone mismatch");
        if (saved.MusicBarStart != "#49CFFF" || saved.MusicBarEnd != "#A785FF" || saved.MusicBarBackground != "#102030" || saved.MusicTimeColor != "#ABCDEF" || saved.MusicLayout != "Обложка сверху" || saved.Clone().MusicBarEnd != saved.MusicBarEnd || saved.Clone().MusicLayout != saved.MusicLayout) throw new Exception("Music settings persistence/clone mismatch");
        using var http = new System.Net.Http.HttpClient();
        var html = await http.GetStringAsync($"{_server.BaseUrl}/widget/{original.Id}");
        if (!html.Contains("const GLOW_FROM_COVER = true;") || !html.Contains("var(--inner-glow, #7E55C0)")) throw new Exception("OBS glow settings mismatch");
        if (!html.Contains("--bar-start:#49CFFF;--bar-end:#A785FF;--bar-bg:#102030;--time-color:#ABCDEF") || !html.Contains("data-layout=\"vertical\"")) throw new Exception("OBS music settings mismatch");
        _musicLayout.BringIntoView(); await Task.Delay(250); await Capture("music-layout");
        _barStart.BringIntoView(); await Task.Delay(250); await Capture("music-colors");
        var picker = new ColorWheelDialog(_barStart.Text) { Owner = this };
        picker.Show();
        await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        await Task.Delay(250);
        picker.SaveScreenshot(Path.Combine(CheckDirectory(), "window-color-wheel.png"));
        picker.Close();
        _barStart.Text = "invalid";
        try { ReadEditor(); throw new Exception("Invalid color accepted"); } catch (InvalidOperationException) { }
        _store.Save(original); _current = original; ReloadList(original.Id); LoadEditor(original); _debounce.Stop(); _dirty = false;
        File.WriteAllText(Path.Combine(CheckDirectory(), "music-colors-check.json"), JsonSerializer.Serialize(new { preview = true, verticalLayout = true, persisted = true, obs = true, clone = true, validation = true, colors = decoded }));
    }
}
