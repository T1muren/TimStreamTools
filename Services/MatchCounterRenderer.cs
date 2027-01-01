using System.Net;
using System.Text.Json;
using TimStreamTools.Models;

namespace TimStreamTools.Services;

public static class MatchCounterRenderer
{
    public const string Kind = "Победы и поражения";

    public static string Render(WidgetDefinition widget)
    {
        var id = JsonSerializer.Serialize(widget.Id);
        var header = WebUtility.HtmlEncode(widget.Header);
        var parts = (widget.MainText ?? "").Split('/', 2, StringSplitOptions.TrimEntries);
        var winsLabelValue = string.IsNullOrWhiteSpace(widget.CounterWinsLabel) ? (parts.Length > 0 && !string.IsNullOrWhiteSpace(parts[0]) ? parts[0] : "ПОБЕДЫ") : widget.CounterWinsLabel;
        var lossesLabelValue = string.IsNullOrWhiteSpace(widget.CounterLossesLabel) ? (parts.Length > 1 && !string.IsNullOrWhiteSpace(parts[1]) ? parts[1] : "ПОРАЖЕНИЯ") : widget.CounterLossesLabel;
        var winsLabel = WebUtility.HtmlEncode(winsLabelValue);
        var lossesLabel = WebUtility.HtmlEncode(lossesLabelValue);
        var sub = WebUtility.HtmlEncode(widget.SubText);
        var accent = System.Text.RegularExpressions.Regex.IsMatch(widget.AccentColor ?? "", "^#[0-9a-fA-F]{6}$") ? widget.AccentColor : "#ff7417";
        return $$$$"""
<!doctype html><html lang="ru"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><style>
*{box-sizing:border-box}html,body{margin:0;width:100%;height:100%;overflow:hidden;background:transparent;font-family:"Segoe UI",Arial,sans-serif;color:#fff}body{display:grid;place-items:center}.card{position:relative;width:calc(100% - 34px);height:calc(100% - 34px);min-height:190px;display:flex;flex-direction:column;justify-content:center;padding:22px 34px;border:2px solid {{{{accent}}}};border-radius:24px;background:radial-gradient(circle at 50% 115%,color-mix(in srgb,{{{{accent}}}} 25%,transparent),transparent 60%),linear-gradient(145deg,rgba(35,24,21,.96),rgba(8,10,14,.97));box-shadow:0 0 30px color-mix(in srgb,{{{{accent}}}} 42%,transparent),inset 0 0 36px rgba(0,0,0,.72)}.card:before,.card:after{content:"";position:absolute;left:9%;right:9%;height:2px;background:linear-gradient(90deg,transparent,{{{{accent}}}},transparent)}.card:before{top:12px}.card:after{bottom:12px}.header{text-align:center;color:#ffbd79;font-size:clamp(11px,2.5vw,18px);font-weight:850;letter-spacing:.2em;text-transform:uppercase}.score{display:grid;grid-template-columns:1fr auto 1fr;align-items:center;gap:24px;margin:10px 0 5px}.side{text-align:center}.label{font-size:clamp(13px,3vw,22px);font-weight:800;letter-spacing:.12em}.wins .label{color:#8df0b5}.losses .label{color:#ff9990}.value{font-size:clamp(64px,18vw,132px);line-height:.9;font-weight:950;font-variant-numeric:tabular-nums;text-shadow:0 0 22px color-mix(in srgb,{{{{accent}}}} 45%,transparent),0 4px 4px #000}.divider{font-size:clamp(42px,10vw,76px);font-weight:300;color:{{{{accent}}}};text-shadow:0 0 15px {{{{accent}}}}}.sub{text-align:center;color:#cbbdb1;font-size:clamp(12px,2.6vw,19px);font-weight:600}.bump{animation:bump .28s ease-out}@keyframes bump{45%{transform:scale(1.16);filter:brightness(1.5)}to{transform:scale(1)}}
</style></head><body><main class="card"><div class="header">{{{{header}}}}</div><div class="score"><section class="side wins"><div class="label">{{{{winsLabel}}}}</div><div class="value" id="wins">{{{{Math.Max(0, widget.CounterWins)}}}}</div></section><div class="divider">:</div><section class="side losses"><div class="label">{{{{lossesLabel}}}}</div><div class="value" id="losses">{{{{Math.Max(0, widget.CounterLosses)}}}}</div></section></div><div class="sub">{{{{sub}}}}</div></main><script>
const widgetId={{{{id}}}},wins=document.getElementById('wins'),losses=document.getElementById('losses');let last=wins.textContent+':'+losses.textContent;
function setValue(node,value){if(node.textContent===String(value))return;node.textContent=value;node.classList.remove('bump');void node.offsetWidth;node.classList.add('bump')}
async function update(){try{const [score,control]=await Promise.all([fetch('/counter/state/'+encodeURIComponent(widgetId),{cache:'no-store'}),fetch('/control/state/'+encodeURIComponent(widgetId),{cache:'no-store'})]);if(!score.ok||!control.ok)throw new Error();const data=await score.json(),state=await control.json();document.body.style.visibility=state.visible===false?'hidden':'visible';const current=data.wins+':'+data.losses;if(current!==last){setValue(wins,data.wins);setValue(losses,data.losses);last=current}}catch{document.body.style.visibility='hidden'}}update();setInterval(update,250);
</script></body></html>
""";
    }
}
