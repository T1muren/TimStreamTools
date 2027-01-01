using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using TimStreamTools.Models;

namespace TimStreamTools.Services;

public static partial class WidgetRenderer
{
    public static string RenderPreview(WidgetDefinition widget, bool replay)
    {
        var width = Math.Clamp(widget.Width, 320, 2560);
        var height = Math.Clamp(widget.Height, 120, 1440);
        var html = Render(widget);
        var css = "body{background-color:#191c22;background-image:linear-gradient(45deg,#20242b 25%,transparent 25%),linear-gradient(-45deg,#20242b 25%,transparent 25%),linear-gradient(45deg,transparent 75%,#20242b 75%),linear-gradient(-45deg,transparent 75%,#20242b 75%);background-size:24px 24px;background-position:0 0,0 12px,12px -12px,-12px 0}#stage{position:absolute;display:flex;align-items:center;justify-content:center;width:" + width + "px;height:" + height + "px;transform-origin:center;overflow:visible}.widget{width:calc(100% - 48px)}";
        if (!replay) css += ".widget{animation:none!important}";
        html = html.Replace("</style>", css + "</style>")
            .Replace("<main class=", "<div id=\"stage\"><main class=")
            .Replace("</main>", "</main></div>");
        return html.Replace("</body>", "<script>const stage=document.getElementById('stage');function resizeStage(){stage.style.transform='scale('+Math.max(.05,Math.min((innerWidth-48)/" + width + ",(innerHeight-48)/" + height + ",1))+')'}addEventListener('resize',resizeStage);resizeStage();</script></body>");
    }
    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex ColorPattern();

    public static string Render(WidgetDefinition widget)
    {
        static string H(string value) => WebUtility.HtmlEncode(value ?? string.Empty);
        var accent = ColorPattern().IsMatch(widget.AccentColor ?? string.Empty) ? widget.AccentColor : "#ff7417";
        var width = Math.Clamp(widget.Width, 320, 2560);
        var height = Math.Clamp(widget.Height, 120, 1440);
        var progress = Math.Clamp(widget.Progress, 0, 100);
        var animation = widget.Animation switch
        {
            "Въезд" => "slide-in",
            "Пульсация" => "pulse-in",
            "Без анимации" => "none",
            _ => "blast-in"
        };
        var isGoal = widget.Kind == "Полоса цели";
        var isCompact = widget.Kind == "Компактный статус";

        var html = new StringBuilder();
        html.Append("""
<!doctype html>
<html lang="ru">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<style>
*{box-sizing:border-box}html,body{margin:0;width:100%;height:100%;overflow:hidden;background:transparent;font-family:Segoe UI,Arial,sans-serif}
body{display:flex;align-items:center;justify-content:center;color:#fff}
.widget{position:relative;width:min(calc(100vw - 24px),VAR_WIDTHpx);min-height:VAR_HEIGHTpx;padding:28px 42px;display:flex;flex-direction:column;align-items:center;justify-content:center;text-align:center;background:linear-gradient(180deg,rgba(46,19,11,.96),rgba(13,7,6,.97));border:2px solid VAR_ACCENT;clip-path:polygon(24px 0,calc(100% - 24px) 0,100% 24px,100% calc(100% - 24px),calc(100% - 24px) 100%,24px 100%,0 calc(100% - 24px),0 24px);box-shadow:0 0 18px VAR_ACCENT,0 0 54px rgba(255,91,12,.4),inset 0 0 40px rgba(255,77,0,.18);animation:VAR_ANIMATION .8s cubic-bezier(.16,.84,.31,1.12) both}
.widget:before,.widget:after{content:"";position:absolute;inset:8px;border:1px solid rgba(255,190,91,.5);clip-path:inherit;pointer-events:none}.widget:after{inset:auto 10% -8px;height:18px;border:0;background:radial-gradient(ellipse,VAR_ACCENT 0,rgba(255,94,0,.55) 30%,transparent 72%);filter:blur(7px)}
.ember{position:absolute;width:5px;height:5px;border-radius:50%;background:#ffd36c;box-shadow:0 0 10px #ff7b19;animation:ember 2.3s ease-in infinite}.e1{left:12%;bottom:9%;animation-delay:-.6s}.e2{left:83%;bottom:7%;animation-delay:-1.4s}.e3{left:71%;bottom:13%;animation-delay:-2s}
.header{letter-spacing:.32em;font-size:14px;font-weight:700;color:#ffcb8a;text-transform:uppercase;margin-bottom:14px;text-shadow:0 0 10px VAR_ACCENT}.main{font-size:VAR_MAIN_SIZEpx;font-weight:900;line-height:1.05;text-transform:uppercase;text-shadow:0 3px 0 #7b2604,0 0 18px rgba(255,137,43,.8)}.sub{margin-top:11px;font-size:20px;font-weight:650;color:#ffe4c2}.track{position:relative;width:100%;height:18px;margin-top:22px;background:rgba(0,0,0,.72);box-shadow:inset 0 0 9px #000}.fill{height:100%;width:VAR_PROGRESS%;background:linear-gradient(90deg,#8f1d06,#ff4d0b 60%,#ffd067);box-shadow:0 0 18px VAR_ACCENT;position:relative}.fill:after{content:"";position:absolute;right:-7px;top:-9px;width:17px;height:34px;background:radial-gradient(circle,#fff6bf 0,#ffae32 26%,#ff4a0a 52%,transparent 72%);filter:drop-shadow(0 0 8px VAR_ACCENT);animation:flame .45s ease-in-out infinite alternate}
@keyframes blast-in{0%{opacity:0;transform:scale(.4);filter:brightness(5) blur(8px)}55%{opacity:1;transform:scale(1.06);filter:brightness(1.7) blur(0)}100%{transform:scale(1);filter:brightness(1)}}
@keyframes slide-in{0%{opacity:0;transform:translateX(110%)}70%{transform:translateX(-2%)}100%{opacity:1;transform:translateX(0)}}
@keyframes pulse-in{0%{opacity:0;transform:scale(.85)}55%{opacity:1;transform:scale(1.04)}100%{transform:scale(1)}}
@keyframes ember{0%{opacity:0;transform:translateY(0) scale(.6)}25%{opacity:1}100%{opacity:0;transform:translateY(-120px) translateX(22px) scale(1.2)}}
@keyframes flame{to{transform:scale(.82) rotate(4deg);filter:drop-shadow(0 0 12px VAR_ACCENT) brightness(1.35)}}
@media(prefers-reduced-motion:reduce){*{animation:none!important}}
.widget{width:calc(100% - 48px);min-height:0;height:calc(100% - 48px);padding:clamp(10px,3vh,28px) clamp(12px,4vw,42px);overflow:hidden;border-radius:12px}
.widget{padding:16px 32px}.header,.main,.sub{max-width:100%;overflow-wrap:anywhere;flex-shrink:0;min-height:0}.header{font-size:14px;margin-bottom:10px}.main{font-size:VAR_MAIN_SIZEpx}.sub{font-size:20px;margin-top:8px;white-space:pre-wrap}.track{flex-shrink:0;height:14px;margin-top:12px;border-radius:4px}
</style>
</head>
<body>
<main class="widget" aria-label="VAR_ARIA">
  <i class="ember e1"></i><i class="ember e2"></i><i class="ember e3"></i>
  <div class="header">VAR_HEADER</div>
  <div class="main">VAR_MAIN</div>
  <div class="sub" id="goalText">VAR_SUB</div>
  VAR_GOAL
</main>
<script>
function fitText(){const card=document.querySelector('.widget');const texts=[...card.querySelectorAll('.header,.main,.sub')];texts.forEach(t=>t.style.fontSize='');const base=texts.map(t=>parseFloat(getComputedStyle(t).fontSize));const style=getComputedStyle(card);const available=card.clientHeight-parseFloat(style.paddingTop)-parseFloat(style.paddingBottom);const children=[...card.children].filter(t=>!t.matches('.ember'));for(let i=0;i<70;i++){const used=children.reduce((n,t)=>{const s=getComputedStyle(t);return n+t.offsetHeight+parseFloat(s.marginTop)+parseFloat(s.marginBottom)},0);if(used<=available && texts.every(t=>t.scrollWidth<=t.clientWidth+1))break;const factor=1-(i+1)*.01;texts.forEach((t,j)=>t.style.fontSize=(base[j]*factor)+'px')}}addEventListener('resize',fitText);requestAnimationFrame(fitText);
VAR_GOAL_SCRIPT
</script>
</body>
</html>
""");

        return html.ToString()
            .Replace("VAR_WIDTH", width.ToString())
            .Replace("VAR_HEIGHT", (isCompact ? Math.Min(height, 160) : height).ToString())
            .Replace("VAR_ACCENT", accent)
            .Replace("VAR_ANIMATION", animation)
            .Replace("VAR_MAIN_SIZE", (isCompact ? 32 : isGoal ? 34 : 48).ToString())
            .Replace("VAR_PROGRESS", progress.ToString())
            .Replace("VAR_ARIA", H(widget.Name))
            .Replace("VAR_HEADER", H(widget.Header))
            .Replace("VAR_MAIN", H(widget.MainText))
            .Replace("VAR_SUB", H(widget.SubText))
            .Replace("VAR_GOAL_SCRIPT", isGoal ? "const goalId=" + System.Text.Json.JsonSerializer.Serialize(widget.Id) + ";let goalUpdating=false;async function updateGoal(){if(goalUpdating||window.tstSourceVisible===false)return;goalUpdating=true;try{const s=await fetch('/goal/state/'+encodeURIComponent(goalId),{cache:'no-store',signal:AbortSignal.timeout(2000)}).then(r=>{if(!r.ok)throw new Error('HTTP '+r.status);return r.json()});const text=document.getElementById('goalText'),fill=document.getElementById('goalFill'),track=document.getElementById('goalTrack');if(text.textContent!==s.text){text.textContent=s.text;fitText()}if(track.getAttribute('aria-valuenow')!==String(s.progress)){fill.style.width=s.progress+'%';track.setAttribute('aria-valuenow',s.progress)}}catch{}finally{goalUpdating=false}}window.addEventListener('tstvisibilitychange',e=>{if(e.detail.visible)updateGoal()});updateGoal();setInterval(updateGoal,500);" : string.Empty)
            .Replace("VAR_GOAL", isGoal ? "<div class=\"track\" id=\"goalTrack\" role=\"progressbar\" aria-valuenow=\"" + progress + "\" aria-valuemin=\"0\" aria-valuemax=\"100\"><div class=\"fill\" id=\"goalFill\"></div></div>" : string.Empty);
    }
}
