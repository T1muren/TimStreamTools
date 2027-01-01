using System.Text.Json;
using TimStreamTools.Models;

namespace TimStreamTools.Services;

public static class ClockRenderer
{
    public const string Kind = "Время";

    internal static bool IsAutomaticLabel(string? header) =>
        header?.Trim().ToUpperInvariant() is "МЕСТНОЕ ВРЕМЯ" or "ТАЙМЕР" or "СЕКУНДОМЕР";

    internal static string ResolveLabel(string? header, string? mode) =>
        IsAutomaticLabel(header) ? mode switch
        {
            "Таймер" => "ТАЙМЕР",
            "Секундомер" => "СЕКУНДОМЕР",
            _ => "МЕСТНОЕ ВРЕМЯ"
        } : header ?? string.Empty;

    public static string Render(WidgetDefinition widget)
    {
        var transparency = Math.Clamp(widget.ClockBackgroundTransparency, 0, 100);
        var opacity = 1d - transparency / 100d;
        var accentStrength = (22d * opacity).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        var panelStartAlpha = (.96d * opacity).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        var panelEndAlpha = (.94d * opacity).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        var insetAlpha = (.8d * opacity).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        var config = JsonSerializer.Serialize(new
        {
            id = widget.Id,
            mode = widget.ClockMode,
            automaticLabel = IsAutomaticLabel(widget.Header),
            seconds = widget.ClockShowSeconds,
            date = widget.ClockShowDate,
            hour12 = !widget.Clock24Hour
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        return $$$$"""
<!doctype html><html lang="ru"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><style>
*{box-sizing:border-box}html{visibility:hidden}html,body{margin:0;width:100%;height:100%;overflow:hidden;background:transparent;font-family:"Segoe UI",Arial,sans-serif}.stage{width:100%;height:100%;display:grid;place-items:center;padding:4%}.clock{position:relative;min-width:78%;padding:22px 42px 26px;text-align:center;border:2px solid color-mix(in srgb,{{{{widget.AccentColor}}}} 72%,#ffd6a1);border-radius:26px;background:radial-gradient(circle at 50% 120%,color-mix(in srgb,{{{{widget.AccentColor}}}} {{{{accentStrength}}}}%,transparent),transparent 58%),linear-gradient(145deg,rgba(28,24,23,{{{{panelStartAlpha}}}}),rgba(9,10,13,{{{{panelEndAlpha}}}}));box-shadow:0 0 30px color-mix(in srgb,{{{{widget.AccentColor}}}} 42%,transparent),inset 0 0 36px rgba(0,0,0,{{{{insetAlpha}}}})}.clock:before,.clock:after{content:"";position:absolute;left:9%;right:9%;height:2px;background:linear-gradient(90deg,transparent,{{{{widget.AccentColor}}}},transparent);opacity:.8}.clock:before{top:12px}.clock:after{bottom:12px}.label{color:#ffbd79;font-size:clamp(10px,2.2vw,18px);font-weight:850;letter-spacing:.18em;text-transform:uppercase}.time{margin-top:3px;color:#fffaf4;font-size:clamp(54px,16vw,118px);line-height:.96;font-weight:900;letter-spacing:.045em;font-variant-numeric:tabular-nums;text-shadow:0 0 18px color-mix(in srgb,{{{{widget.AccentColor}}}} 45%,transparent),0 3px 3px #000}.date{margin-top:10px;color:#d9c8ba;font-size:clamp(15px,3.6vw,27px);font-weight:650;letter-spacing:.04em}.hidden{display:none}
.clock{--clock-panel-start:{{{{panelStartAlpha}}}};--clock-panel-end:{{{{panelEndAlpha}}}}}
.clock[data-background-transparency="100"]{border-color:transparent;box-shadow:none}.clock[data-background-transparency="100"]:before,.clock[data-background-transparency="100"]:after{opacity:0}
.time{-webkit-text-stroke:clamp(.7px,.18vw,1.8px) {{{{widget.AccentColor}}}};paint-order:stroke fill}
</style></head><body><main class="stage"><section class="clock" data-background-transparency="{{{{transparency}}}}"><div class="label" id="clockLabel">{{{{System.Net.WebUtility.HtmlEncode(ResolveLabel(widget.Header, widget.ClockMode))}}}}</div><div class="time" id="time">00:00:00</div><div class="date" id="date"></div></section></main><script>
const config={{{{config}}}},time=document.getElementById('time'),date=document.getElementById('date');let runtimeMode=config.mode,runtimeVisible=true;
function pad(v){return String(Math.floor(v)).padStart(2,'0')}function formatDuration(value,tenths){const s=Math.max(0,value),h=Math.floor(s/3600),m=Math.floor(s%3600/60),sec=Math.floor(s%60);return(h?pad(h)+':':'')+pad(m)+':'+pad(sec)+(tenths?'.'+Math.floor(s*10)%10:'')}
function updateLabel(){if(!config.automaticLabel)return;const label=document.getElementById('clockLabel'),text=runtimeMode==='Таймер'?'ТАЙМЕР':runtimeMode==='Секундомер'?'СЕКУНДОМЕР':'МЕСТНОЕ ВРЕМЯ';if(label.textContent!==text)label.textContent=text}
async function control(){try{const state=await fetch('/control/state/'+encodeURIComponent(config.id),{cache:'no-store'}).then(x=>{if(!x.ok)throw new Error();return x.json()});runtimeVisible=state.visible!==false;runtimeMode=state.mode||config.mode;updateLabel();document.documentElement.style.visibility=runtimeVisible?'visible':'hidden'}catch{runtimeVisible=false;document.documentElement.style.visibility='hidden'}}
async function update(){if(runtimeMode==='Часы'){const now=new Date();time.textContent=new Intl.DateTimeFormat('ru-RU',{hour:'2-digit',minute:'2-digit',second:config.seconds?'2-digit':undefined,hour12:config.hour12}).format(now);date.classList.toggle('hidden',!config.date);if(config.date)date.textContent=new Intl.DateTimeFormat('ru-RU',{weekday:'long',day:'numeric',month:'long'}).format(now);return}try{const state=await fetch('/time/state?id='+encodeURIComponent(config.id)+'&mode='+encodeURIComponent(runtimeMode),{cache:'no-store'}).then(x=>{if(!x.ok)throw new Error('HTTP '+x.status);return x.json()});time.textContent=formatDuration(state.seconds,runtimeMode==='Секундомер');date.classList.remove('hidden');date.textContent=state.running?'● ИДЁТ':'Ⅱ ПАУЗА'}catch{date.classList.remove('hidden');date.textContent='Нет связи с программой'}}control();update();setInterval(update,100);setInterval(control,200);
</script></body></html>
""";
    }
}
