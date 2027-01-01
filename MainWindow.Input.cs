using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using TimStreamTools.Models;
using TimStreamTools.Services;

namespace TimStreamTools;
public partial class MainWindow
{
    private TabItem _inputTab = null!;
    private readonly ComboBox _playerBox = new(), _pedalDeviceBox = new(), _pedalAxisBox = new(), _pedalSwapBox = new(), _disconnectBox = new();
    private readonly Slider _deadzoneSlider = new() { Minimum=0, Maximum=40, TickFrequency=1, IsSnapToTickEnabled=true };
    private readonly TextBlock _inputStatus = new(), _inputHelp = new();
    private readonly StackPanel _gamepadFields = new(), _pedalFields = new();
    private readonly Dictionary<string, Button> _inputModeButtons = new(StringComparer.Ordinal);
    private bool _inputDemo;

    private void InitializeInputEditor()
    {
        foreach (var (kind, label) in new[]
        {
            (GamepadRenderer.Kind, "🎮  Геймпад"),
            (PedalRenderer.Kind, "▣  Педали"),
            (KeyboardRenderer.Kind, "⌨  Клавиатура")
        })
        {
            var button = new Button
            {
                Content = label,
                Tag = kind,
                Padding = new Thickness(15, 9, 15, 9),
                Margin = new Thickness(0, 0, 9, 0),
                MinWidth = 128,
                Style = (Style)FindResource("Quiet")
            };
            button.Click += InputMode_Click;
            _inputModeButtons[kind] = button;
            InputModeTabsHost.Children.Add(button);
        }
        var stack = new StackPanel { Margin=new Thickness(0,0,5,12) };
        _inputStatus.TextWrapping=TextWrapping.Wrap;
        _inputStatus.Margin=new Thickness(0,5,0,15);
        _inputStatus.Foreground=(System.Windows.Media.Brush)FindResource("Fire");
        stack.Children.Add(_inputStatus);
        void Field(StackPanel parent,string label,Control control) { parent.Children.Add(new Label{Content=label}); control.Margin=new Thickness(0,0,0,16); parent.Children.Add(control); }
        foreach (var text in new[]{"Автоматически","Контроллер 1","Контроллер 2","Контроллер 3","Контроллер 4"}) _playerBox.Items.Add(text);
        Field(_gamepadFields,"Какой геймпад показывать",_playerBox); stack.Children.Add(_gamepadFields);
        for(var i=0;i<16;i++) _pedalDeviceBox.Items.Add("Устройство "+i);
        foreach(var axis in new[]{"X","Y","Z","R","U","V"}) _pedalAxisBox.Items.Add(axis);
        _pedalSwapBox.Items.Add("Левая + / правая −");_pedalSwapBox.Items.Add("Левая − / правая +");
        Field(_pedalFields,"Устройство педалей",_pedalDeviceBox);
        Field(_pedalFields,"Общая ось двух педалей",_pedalAxisBox);
        Field(_pedalFields,"Направление",_pedalSwapBox);
        var refresh=new Button{Content="Найти устройства",Margin=new Thickness(0,0,0,16)};
        refresh.Click+=(_,_)=>RefreshPedalDevices();_pedalFields.Children.Add(refresh);stack.Children.Add(_pedalFields);
        Field(stack,"Мёртвая зона, %",_deadzoneSlider);
        var dz=new TextBlock(); dz.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding("Value"){Source=_deadzoneSlider,StringFormat="{0:0}%"});stack.Children.Add(dz);
        _disconnectBox.Items.Add("Скрывать виджет");_disconnectBox.Items.Add("Показывать неактивным");Field(stack,"Когда устройство отключено",_disconnectBox);
        _inputHelp.Style=(Style)FindResource("Hint");stack.Children.Add(_inputHelp);
        _inputTab=new TabItem{Header="Ввод",Visibility=Visibility.Collapsed,Content=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=stack}};SettingsTabs.Items.Add(_inputTab);
        foreach(var c in new[]{_playerBox,_pedalDeviceBox,_pedalAxisBox,_pedalSwapBox,_disconnectBox}) c.SelectionChanged+=(_,_)=>Changed();
        _deadzoneSlider.ValueChanged+=(_,_)=>Changed();
    }
    private void RefreshPedalDevices()
    {
        var selected=_pedalDeviceBox.SelectedIndex; var wasLoading=_loading;_loading=true;
        var devices=PedalService.Devices();
        _pedalDeviceBox.Items.Clear();
        for(int i=0;i<16;i++){var d=devices.FirstOrDefault(d=>d.Device==i);_pedalDeviceBox.Items.Add(d==null?$"Устройство {i} — нет связи":$"{i} · {d.Name}");}
        _pedalDeviceBox.SelectedIndex=selected;_loading=wasLoading;
        UpdateInputStatus();
    }
    private void LoadInputEditor(WidgetDefinition w)
    {
        _playerBox.SelectedIndex=Math.Clamp(w.GamepadPlayer+1,0,4);_pedalDeviceBox.SelectedIndex=Math.Clamp(w.PedalDevice,0,15);
        _pedalAxisBox.SelectedIndex=Math.Clamp(w.PedalAxis,0,5);_pedalSwapBox.SelectedIndex=w.PedalSwap?1:0;
        _disconnectBox.SelectedIndex=w.GamepadHideDisconnected?0:1;_deadzoneSlider.Value=w.GamepadDeadzone;
        _inputDemo=false;
    }
    private static bool IsInputKind(string? kind)=>kind==GamepadRenderer.Kind||kind==PedalRenderer.Kind;
    private void ConfigureInputModeTabs(string? kind)
    {
        var grouped = InputWidgetKinds.IsGrouped(kind);
        InputModeTabsHost.Visibility = grouped ? Visibility.Visible : Visibility.Collapsed;
        foreach (var pair in _inputModeButtons)
        {
            var selected = pair.Key == kind;
            pair.Value.Style = (Style)FindResource(selected ? "Primary" : "Quiet");
            pair.Value.IsEnabled = !selected;
            pair.Value.Opacity = selected ? 1 : .82;
        }
    }

    private async void InputMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string kind } || _current?.Kind == kind) return;
        _debounce.Stop();
        if (_dirty && !SaveCurrent()) return;
        var target = _store.All.FirstOrDefault(x => x.Kind == kind);
        if (target is null)
        {
            ActionStatus.Text = "Не найдены настройки этого индикатора";
            return;
        }
        _current = target;
        LoadEditor(target);
        ShowEditor();
        await RefreshPreview(false);
    }

    private void ConfigureInputEditor()
    {
        var kind=(KindBox.SelectedItem as ComboBoxItem)?.Content?.ToString();var input=IsInputKind(kind);var pedals=kind==PedalRenderer.Kind;
        _inputTab.Visibility=input?Visibility.Visible:Visibility.Collapsed;
        _gamepadFields.Visibility=pedals?Visibility.Collapsed:Visibility.Visible;_pedalFields.Visibility=pedals?Visibility.Visible:Visibility.Collapsed;
        MainTextLabel.Content=pedals?"Подпись левой педали":"Главная надпись";SubTextLabel.Content=pedals?"Подпись правой педали":"Подпись под ней";
        HeaderBox.Visibility=input?Visibility.Collapsed:Visibility.Visible;HeaderTextLabel.Visibility=HeaderBox.Visibility;
        if(!input){if(SettingsTabs.SelectedItem==_inputTab)SettingsTabs.SelectedIndex=0;return;}
        foreach(var el in new FrameworkElement[]{MainBox,SubBox,MainTextLabel,SubTextLabel})el.Visibility=pedals?Visibility.Visible:Visibility.Collapsed;
        AnimationBox.IsEnabled=false;
        PreviewTestButton.Content=_inputDemo?"↩  К реальным нажатиям":"▶  Проверить подсветку";
        TextHelp.Text=pedals?"Подписи видны на стриме. Устройство и ось выбираются во вкладке «Ввод».":"Кнопки, стики и курки подсвечиваются по реальным нажатиям. Выбор контроллера — во вкладке «Ввод».";
        _inputHelp.Text=pedals?"Две педали на общей оси, как в Tim Controller: покой по центру, левая в плюс, правая в минус. Назначения клавиш не меняются.":"Xbox / XInput. Работает в фоне, когда вы играете. Мёртвая зона убирает дрожание стиков. Центральная системная кнопка Xbox не отображается.";
        PreviewHint.Text="Живой источник OBS · реальные нажатия показаны как на стриме";UpdateInputStatus();
    }
    private void UpdateInputStatus()
    {
        if(_inputTab.Visibility!=Visibility.Visible)return;
        if((KindBox.SelectedItem as ComboBoxItem)?.Content?.ToString()==GamepadRenderer.Kind){var s=GamepadService.Read(_playerBox.SelectedIndex-1);_inputStatus.Text=s.Connected?$"● Xbox · контроллер {s.Player+1}\nПодключён":"Подключите Xbox / XInput-геймпад";}
        else{var s=PedalService.Read(_pedalDeviceBox.SelectedIndex,_pedalAxisBox.SelectedIndex,_pedalSwapBox.SelectedIndex==1,(int)_deadzoneSlider.Value);_inputStatus.Text=s.Connected?$"● {s.Name}\nЛевая: {s.Left:P0} · правая: {s.Right:P0}":"Нет связи с выбранным устройством";}
    }
    private async Task RefreshInputPreview(WidgetDefinition w,bool replay)
    {
        if(replay&&!_inputDemo){await PreviewBrowser.ExecuteScriptAsync("window.showDemo && window.showDemo()");_inputDemo=true;PreviewTestButton.Content="↩  К реальным нажатиям";return;}
        _inputDemo=false;PreviewTestButton.Content="▶  Проверить подсветку";
        var args=$"accent={Uri.EscapeDataString(w.AccentColor)}&deadzone={w.GamepadDeadzone}&v={DateTime.UtcNow.Ticks}";
        var url=w.Kind==GamepadRenderer.Kind?$"gamepad/preview/{w.Id}?{args}&player={w.GamepadPlayer}":$"pedals/preview/{w.Id}?{args}&device={w.PedalDevice}&axis={w.PedalAxis}&swap={w.PedalSwap}&left={Uri.EscapeDataString(w.MainText)}&right={Uri.EscapeDataString(w.SubText)}";
        PreviewBrowser.Source=new Uri(_server.BaseUrl+"/"+url);
    }

    private async Task WaitInput(string selector)
    {
        for(int i=0;i<80;i++)
        {
            if(await PreviewBrowser.ExecuteScriptAsync($"document.readyState==='complete' && !!document.querySelector('{selector}') && typeof applyState==='function'")=="true"){await Task.Delay(150);return;}
            await Task.Delay(100);
        }
        throw new Exception("Input preview failed: "+selector);
    }
    private async Task RunInputChecks()
    {
        if(!_server.IsRunning||!_webReady)throw new Exception("Studio unavailable");
        Directory.CreateDirectory(CheckDirectory());
        File.WriteAllText(Path.Combine(CheckDirectory(),"devices.json"),JsonSerializer.Serialize(new{gamepad=GamepadService.Read(),pedals=PedalService.Devices()},new JsonSerializerOptions{WriteIndented=true}));
        using var http=new System.Net.Http.HttpClient();
        foreach(var kind in new[]{GamepadRenderer.Kind,PedalRenderer.Kind})
        {
            var w=_store.All.First(w=>w.Kind==kind);var pedal=kind==PedalRenderer.Kind;string selector=pedal?".pedals":".gamepad";
            WidgetList.SelectedItem=WidgetList.Items.Cast<WidgetDefinition>().First(item=>item.Id==w.Id);
            await RefreshPreview(false);await WaitInput(selector);await Task.Delay(300);
            if(!pedal)
            {
                for(int attempt=0;attempt<30;attempt++){if(await PreviewBrowser.ExecuteScriptAsync("streamConnected")=="true")break;await Task.Delay(100);}
                if(await PreviewBrowser.ExecuteScriptAsync("streamConnected && transportAgeMs < 250")!="true")throw new Exception("Gamepad event stream unavailable or delayed");
                if(await PreviewBrowser.ExecuteScriptAsync("stick(.5,0)[0]===.5 && stick(.1,0)[0]===.1 && stick(.6,.8)[0]===.6")!="true")throw new Exception("Stick position was rescaled");
                var timing=await PreviewBrowser.ExecuteScriptAsync("JSON.stringify({streamConnected,transportAgeMs,deadzone:config.deadzone,buttonTransition:getComputedStyle(document.querySelector('.button .face')).transitionDuration})");
                File.WriteAllText(Path.Combine(CheckDirectory(),"gamepad-timing.json"),JsonSerializer.Deserialize<string>(timing));
            }
            await Capture(pedal?"pedals-live":"gamepad-live");
            await RefreshPreview(true);await Task.Delay(550);await Capture(pedal?"pedals-demo":"gamepad-demo");
            if(pedal)
            {
                var result=await PreviewBrowser.ExecuteScriptAsync("(()=>{demo=false;applyState({connected:true,left:.75,right:.25});return document.querySelector('#leftValue').textContent==='75%' && document.querySelector('#rightValue').textContent==='25%' && document.querySelectorAll('.pressed').length===2})()");
                if(result!="true")throw new Exception("Pedal fill/labels invalid");
            }
            else
            {
                var result=await PreviewBrowser.ExecuteScriptAsync("(()=>{demo=false;for(const m of masks){applyState({connected:true,buttons:m});if(document.querySelectorAll('[data-bit].active').length!==1||!document.querySelector('[data-bit=\"'+m+'\"]').classList.contains('active'))return false}applyState({connected:true,buttons:0,lt:1,rt:.5,lx:1,ly:0,rx:0,ry:1});return document.querySelector('#lt').getAttribute('width')==='115'&&document.querySelector('#rt').getAttribute('width')==='57.5'&&document.querySelector('#leftStick').getAttribute('transform')==='translate(243 210)'&&stick(.02,0)[0]===0})()");
                if(result!="true")throw new Exception("Gamepad buttons/sticks/triggers invalid");
            }
            var reset=await PreviewBrowser.ExecuteScriptAsync("(()=>{applyState({connected:false});return !document.querySelector('.active,.pressed')&&pad.classList.contains('offline')})()");
            if(reset!="true")throw new Exception("Disconnected state not reset");
            await RefreshPreview(false);await WaitInput(selector);
            Width=1100;Height=700;await Task.Delay(300);await Capture(pedal?"pedals-compact":"gamepad-compact");
            var fits=await PreviewBrowser.ExecuteScriptAsync($"(()=>{{const r=document.querySelector('{(pedal?".plate":".shell")}').getBoundingClientRect();return r.left>=0&&r.top>=0&&r.right<=innerWidth&&r.bottom<=innerHeight}})()");
            if(fits!="true")throw new Exception("Input artwork clipped");
            Width=1400;Height=870;
            var html=await http.GetStringAsync($"{_server.BaseUrl}/widget/{w.Id}");
            if(!html.Contains("\"preview\":false")||!html.Contains(pedal?"/pedals/state":"/gamepad/state"))throw new Exception("OBS route not live");
            // Exported page must hide disconnected devices and refuse demo activation.
            PreviewBrowser.Source=new Uri($"{_server.BaseUrl}/widget/{w.Id}");await WaitInput(selector);
            var production=await PreviewBrowser.ExecuteScriptAsync("(()=>{showDemo();applyState({connected:false});return !demo && pad.classList.contains('hidden')})()");
            if(production!="true")throw new Exception("Demo isolation or OBS disconnection invalid");
            if(!pedal && Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_COMPACT_BASELINE") is string baseline)
            {
                var oldHtml=File.ReadAllText(baseline).Replace("__CONFIG__","{\"preview\":false,\"player\":-1,\"deadzone\":0.03,\"hideDisconnected\":true,\"accent\":\"#ff7417\"}");
                await CaptureSmallGamepad(oldHtml,"gamepad-before-140px");
                await CaptureSmallGamepad(html,"gamepad-after-140px");
                PreviewBrowser.Width=double.NaN;PreviewBrowser.Height=double.NaN;
            }
        }
        var packets=new HashSet<uint>();ushort buttonsSeen=0;double leftMax=0,rightMax=0;
        for(int i=0;i<100;i++){var g=GamepadService.Read();if(g.Connected){packets.Add(g.Packet);buttonsSeen|=g.Buttons;}var p=PedalService.Read(1);leftMax=Math.Max(leftMax,p.Left);rightMax=Math.Max(rightMax,p.Right);await Task.Delay(50);}
        File.WriteAllText(Path.Combine(CheckDirectory(),"input-check.json"),JsonSerializer.Serialize(new{rendered=true,allButtons=true,sticks=true,triggers=true,pedalPercent=true,deadzone=true,disconnectReset=true,demoIsolated=true,obsRoutes=true,fitsCompact=true,livePackets=packets.Count,buttonsSeen,leftMax,rightMax,gamepad=GamepadService.Read(),pedals=PedalService.Devices()},new JsonSerializerOptions{WriteIndented=true}));
    }

    private async Task CaptureSmallGamepad(string html,string name)
    {
        var dpi=System.Windows.Media.VisualTreeHelper.GetDpi(PreviewBrowser);
        PreviewBrowser.Width=140/dpi.DpiScaleX;PreviewBrowser.Height=91/dpi.DpiScaleY;
        var loaded=new TaskCompletionSource();
        void Completed(object? sender,Microsoft.Web.WebView2.Core.CoreWebView2NavigationCompletedEventArgs e)=>loaded.TrySetResult();
        PreviewBrowser.CoreWebView2.NavigationCompleted+=Completed;
        try {PreviewBrowser.NavigateToString(html.Replace("<head>",$"<head><base href=\"{_server.BaseUrl}/\">"));await loaded.Task.WaitAsync(TimeSpan.FromSeconds(10));}
        finally {PreviewBrowser.CoreWebView2.NavigationCompleted-=Completed;}
        await PreviewBrowser.ExecuteScriptAsync("stream.onmessage=null;stream.close();streamConnected=true;demo=false;lastGood=Date.now();document.body.style.background='#090b10';applyState({connected:true,player:0,buttons:4096,lt:0,rt:.4,lx:.5,ly:.4,rx:0,ry:0})");
        await Task.Delay(150);
        using var file=File.Create(Path.Combine(CheckDirectory(),name+".png"));
        await PreviewBrowser.CoreWebView2.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png,file);
    }
}
