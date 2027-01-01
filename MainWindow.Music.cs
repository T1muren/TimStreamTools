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
    private void ConfigureAnimationChoices(bool music)
    {
        if(_musicAnimationChoices==music)return;
        var old=(AnimationBox.SelectedItem as ComboBoxItem)?.Content?.ToString()??"Въезд";
        var wasLoading=_loading;_loading=true;
        AnimationBox.Items.Clear();
        foreach(var name in music?MusicRenderer.Appearances:new[]{"Взрыв","Въезд","Пульсация","Без анимации"})AnimationBox.Items.Add(new ComboBoxItem{Content=name});
        SelectCombo(AnimationBox,music?MusicRenderer.NormalizeAppearance(old):old=="Без анимации"?old:"Въезд");
        _musicAnimationChoices=music;_loading=wasLoading;
    }
    private async Task ReloadMusicPreview()
    {
        var ready=new TaskCompletionSource();
        void Done(object? sender,CoreWebView2NavigationCompletedEventArgs e)=>ready.TrySetResult();
        PreviewBrowser.CoreWebView2.NavigationCompleted+=Done;
        try{await RefreshPreview(false);await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));}
        finally{PreviewBrowser.CoreWebView2.NavigationCompleted-=Done;}
    }
    private async void MusicAppearanceTest_Click(object sender,RoutedEventArgs e)
    {
        if(!_webReady||_current is null)return;
        _debounce.Stop();MusicAppearanceTest.IsEnabled=false;
        try
        {
            await ReloadMusicPreview();
            _musicDemo=await PreviewBrowser.ExecuteScriptAsync("window.previewAppearance()")=="true";
            PreviewTestButton.Content=_musicDemo?"↩  К живому треку":"♫  Показать пример";
        }
        catch(Exception ex){ActionStatus.Text=ex.Message;}
        finally{MusicAppearanceTest.IsEnabled=true;}
    }
    private async Task RunMusicAppearanceChecks()
    {
        if(!_server.IsRunning||!_webReady)throw new Exception("Studio unavailable");
        Directory.CreateDirectory(CheckDirectory());
        var original=_store.All.First(w=>w.Kind==MusicRenderer.Kind);
        WidgetList.SelectedItem=WidgetList.Items.Cast<WidgetDefinition>().First(w=>w.Id==original.Id);
        SettingsTabs.SelectedIndex=0;
        if(!AnimationBox.IsEnabled||AnimationBox.Items.Count!=7)throw new Exception("Music choices unavailable");
        using var http=new System.Net.Http.HttpClient();
        var results=new List<object>();
        foreach(var choice in MusicRenderer.Appearances)
        {
            SelectCombo(AnimationBox,choice);_debounce.Stop();await ReloadMusicPreview();
            // Use isolated preview data for deterministic timing checks, never send it to OBS.
            await PreviewBrowser.ExecuteScriptAsync("demo=true;applyData({available:false});applyData({available:true,title:'Тест появления',artist:'Только предпросмотр',status:'Paused',position:40,duration:200,coverVersion:''})");
            var key=MusicRenderer.AppearanceKey(choice);
            var expected=key=="none"?"none":"music-"+key;
            var got=await PreviewBrowser.ExecuteScriptAsync("getComputedStyle(ui.player).animationName");
            if(JsonSerializer.Deserialize<string>(got)!=expected)throw new Exception("Wrong effect: "+choice);
            // CSS keyframes themselves must move along the requested axis.
            var direction=await PreviewBrowser.ExecuteScriptAsync("(()=>{const a=ui.player.getAnimations()[0];if(!a)return 'none';a.pause();a.currentTime=0;const m=new DOMMatrixReadOnly(getComputedStyle(ui.player).transform);const result=JSON.stringify({x:m.m41,y:m.m42,opacity:getComputedStyle(ui.player).opacity});a.play();return result})()");
            if(key is "left" or "right" or "top" or "bottom")
            {
                using var d=JsonDocument.Parse(JsonSerializer.Deserialize<string>(direction)!);
                var x=d.RootElement.GetProperty("x").GetDouble();var y=d.RootElement.GetProperty("y").GetDouble();
                if(key=="left"&&x>=0||key=="right"&&x<=0||key=="top"&&y>=0||key=="bottom"&&y<=0)throw new Exception("Wrong direction");
            }
            await Task.Delay(850);
            var stable=await PreviewBrowser.ExecuteScriptAsync("(()=>{const a=ui.player.getAnimations()[0];applyData({...track,available:true});return getComputedStyle(ui.player).opacity==='1' && (!a || a===ui.player.getAnimations()[0]&&a.playState==='finished')})()");
            if(stable!="true")throw new Exception("Polling restarted effect or hid music");
            var oldStored=_store.Find(original.Id)!.Animation;
            if(!SaveCurrent())throw new Exception("Save failed");
            if(new WidgetStore().Find(original.Id)!.Animation!=choice)throw new Exception("Appearance not persisted");
            var html=await http.GetStringAsync($"{_server.BaseUrl}/widget/{original.Id}");
            if(!html.Contains($"data-appearance=\"{key}\""))throw new Exception("OBS does not use selected appearance");
            results.Add(new{choice,key,direction,stable=true,persisted=true,obs=true});
            if(key=="right")await Capture("music-appearance");
        }
        _store.Save(original);_current=original;ReloadList(original.Id);LoadEditor(original);
        await ReloadMusicPreview();
        AnimationBox.IsDropDownOpen=true;await Task.Delay(200);await Capture("music-appearance-menu");AnimationBox.IsDropDownOpen=false;
        File.WriteAllText(Path.Combine(CheckDirectory(),"music-appearance-check.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
        _dirty=false;
    }
}
