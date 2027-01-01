using System.Text.Json;
using System.Globalization;
using TimStreamTools.Models;

namespace TimStreamTools.Services;

public sealed class KeyboardKeyDefinition
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Label { get; set; } = "Клавиша";
    public int VirtualKey { get; set; } = 65;
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; } = 82;
    public double Height { get; set; } = 72;
    public override string ToString() => $"{Label} · {KeyboardLayout.KeyName(VirtualKey)}";
}

public static class KeyboardLayout
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static List<KeyboardKeyDefinition> Parse(string? value)
    {
        try
        {
            var parsed = JsonSerializer.Deserialize<List<KeyboardKeyDefinition>>(value ?? "", Json);
            if (parsed is { Count: > 0 }) return parsed;
        }
        catch { }
        return Defaults();
    }

    public static string Serialize(IEnumerable<KeyboardKeyDefinition> keys) => JsonSerializer.Serialize(keys, Json);

    public static List<KeyboardKeyDefinition> Defaults() =>
    [
        Key("q", "Q", 0x51, 100, 34), Key("w", "W", 0x57, 190, 34), Key("e", "E", 0x45, 280, 34), Key("r", "R", 0x52, 370, 34),
        Key("a", "A", 0x41, 145, 116), Key("s", "S", 0x53, 235, 116), Key("d", "D", 0x44, 325, 116), Key("f", "F", 0x46, 415, 116),
        Key("shift", "SHIFT", 0x10, 36, 204, 170), Key("ctrl", "CTRL", 0x11, 220, 204, 120),
        Key("space", "SPACE", 0x20, 354, 204, 360), Key("alt", "ALT", 0x12, 728, 204, 120),
        Key("esc", "ESC", 0x1B, 862, 204, 102)
    ];

    private static KeyboardKeyDefinition Key(string id, string label, int vk, double x, double y, double width = 78, double height = 68) =>
        new() { Id = id, Label = label, VirtualKey = vk, X = x, Y = y, Width = width, Height = height };

    public static IReadOnlyList<(string Name, int Code)> Bindings { get; } = BuildBindings();
    public static string KeyName(int code) => Bindings.FirstOrDefault(x => x.Code == code).Name ?? $"VK {code}";

    private static List<(string Name, int Code)> BuildBindings()
    {
        var items = new List<(string, int)>
        {
            ("Пробел",0x20),("Shift",0x10),("Ctrl",0x11),("Alt",0x12),("Enter",0x0D),("Tab",0x09),("Esc",0x1B),("Backspace",0x08),
            ("Стрелка вверх",0x26),("Стрелка вниз",0x28),("Стрелка влево",0x25),("Стрелка вправо",0x27)
        };
        items.AddRange(Enumerable.Range('A', 26).Select(x => (((char)x).ToString(), x)));
        items.AddRange(Enumerable.Range('0', 10).Select(x => (((char)x).ToString(), x)));
        items.AddRange(Enumerable.Range(1, 12).Select(x => ($"F{x}", 0x6F + x)));
        return items;
    }
}

public static class KeyboardRenderer
{
    public const string Kind = "Клавиатура";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string Render(WidgetDefinition widget, bool preview = false, bool edit = false)
    {
        var keys = KeyboardLayout.Parse(widget.KeyboardLayout);
        var config = JsonSerializer.Serialize(new { widget.Id, preview, edit, accent = widget.AccentColor }, Json);
        var keyHtml = string.Join("", keys.Select(k => $"<button class=\"key\" data-id=\"{E(k.Id)}\" data-vk=\"{k.VirtualKey}\" style=\"left:{F(k.X / 10)}%;top:{F(k.Y / 3.6)}%;width:{F(k.Width / 10)}%;height:{F(k.Height / 3.6)}%\"><span>{E(k.Label)}</span><small>{E(KeyboardLayout.KeyName(k.VirtualKey))}</small></button>"));
        return $$$$"""
<!doctype html><html lang="ru"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><style>
*{box-sizing:border-box}html,body{margin:0;width:100%;height:100%;overflow:hidden;background:transparent;font-family:"Segoe UI",Arial,sans-serif}.stage{width:100%;height:100%;display:grid;place-items:center;padding:2.2%}.keyboard{position:relative;width:min(100%,1000px);aspect-ratio:25/9;border-radius:26px;background:linear-gradient(155deg,rgba(29,31,36,.97),rgba(9,10,13,.97));border:2px solid color-mix(in srgb,{{{{widget.AccentColor}}}} 65%,#555);box-shadow:0 0 28px color-mix(in srgb,{{{{widget.AccentColor}}}} 42%,transparent),inset 0 0 48px #000}.keyboard:before{content:"";position:absolute;inset:12px;border:1px solid rgba(255,255,255,.07);border-radius:18px;pointer-events:none}.key{position:absolute;appearance:none;border:1px solid #555b65;border-radius:12px;background:linear-gradient(145deg,#30343c,#17191e);color:#f7f2ec;box-shadow:0 6px 0 #090a0d,0 8px 15px rgba(0,0,0,.65),inset 0 1px rgba(255,255,255,.12);display:flex;flex-direction:column;align-items:center;justify-content:center;gap:3px;font-weight:900;font-size:clamp(10px,2.4vw,24px);transition:transform 45ms linear,background 45ms linear,box-shadow 45ms linear,border-color 45ms linear;user-select:none}.key small{color:#9299a6;font-size:clamp(6px,.9vw,11px);font-weight:600}.key.active{transform:translateY(5px);border-color:#ffd29b;background:linear-gradient(145deg,color-mix(in srgb,{{{{widget.AccentColor}}}} 88%,#fff),color-mix(in srgb,{{{{widget.AccentColor}}}} 72%,#260b00));box-shadow:0 1px 0 #381405,0 0 22px {{{{widget.AccentColor}}}},inset 0 0 12px rgba(255,255,255,.35)}.key.active small{color:#fff1df}.edit .keyboard{background-image:linear-gradient(rgba(255,255,255,.035) 1px,transparent 1px),linear-gradient(90deg,rgba(255,255,255,.035) 1px,transparent 1px),linear-gradient(155deg,rgba(29,31,36,.97),rgba(9,10,13,.97));background-size:20px 20px,20px 20px,auto}.edit .key{cursor:grab;touch-action:none;-webkit-user-drag:none}.edit .key.dragging{cursor:grabbing;z-index:20;transition:none;filter:brightness(1.2)}.hint{position:absolute;left:50%;bottom:3.5%;transform:translateX(-50%);padding:6px 12px;border-radius:99px;background:rgba(0,0,0,.65);color:#b9bec7;font-size:12px;opacity:0}.edit .hint{opacity:1}
.buttons-only .keyboard{background:transparent;border-color:transparent;box-shadow:none}.buttons-only .keyboard:before,.buttons-only .hint{display:none}
</style></head><body class="{{{{(edit ? "edit" : "") + (widget.KeyboardButtonsOnly ? " buttons-only" : "")}}}}"><main class="stage"><section class="keyboard" id="board">{{{{keyHtml}}}}<div class="hint">Перетаскивайте клавиши мышью</div></section></main><script>
const config={{{{config}}}},board=document.getElementById('board'),buttons=[...document.querySelectorAll('.key')];let demo=false,drag=null,streamConnected=false;
function applyState(state){const pressed=new Set(state.pressed||[]);buttons.forEach(x=>x.classList.toggle('active',pressed.has(+x.dataset.vk)))}
const stream=new EventSource(`/keyboard/events?id=${encodeURIComponent(config.id)}`);stream.onopen=()=>streamConnected=true;stream.onerror=()=>streamConnected=false;stream.onmessage=e=>{if(!demo)try{applyState(JSON.parse(e.data))}catch{}};
window.showDemo=()=>{if(!config.preview)return;demo=!demo;if(demo){let i=0;const pulse=()=>{if(!demo)return;applyState({pressed:[+buttons[i++%buttons.length].dataset.vk]});setTimeout(pulse,180)};pulse()}else applyState({pressed:[]})};
if(config.edit){const moveDrag=e=>{if(!drag||e.pointerId!==drag.pointerId)return;e.preventDefault();const {key,dx,dy}=drag,b=board.getBoundingClientRect(),r=key.getBoundingClientRect(),w=r.width,h=r.height;const x=Math.max(0,Math.min(b.width-w,e.clientX-b.left-dx)),y=Math.max(0,Math.min(b.height-h,e.clientY-b.top-dy));key.style.left=(x/b.width*100)+'%';key.style.top=(y/b.height*100)+'%'};const finishDrag=e=>{if(!drag||e.pointerId!==drag.pointerId)return;const {key}=drag;moveDrag(e);key.classList.remove('dragging');const x=parseFloat(key.style.left)/100*1000,y=parseFloat(key.style.top)/100*360;window.chrome?.webview?.postMessage({type:'keyboard-move',id:key.dataset.id,x,y});try{key.releasePointerCapture(e.pointerId)}catch{}drag=null};buttons.forEach(key=>{key.draggable=false;key.addEventListener('pointerdown',e=>{if(e.button!==0)return;e.preventDefault();e.stopPropagation();window.chrome?.webview?.postMessage({type:'keyboard-select',id:key.dataset.id});const r=key.getBoundingClientRect();drag={key,pointerId:e.pointerId,dx:e.clientX-r.left,dy:e.clientY-r.top};key.classList.add('dragging');key.setPointerCapture(e.pointerId)});key.addEventListener('pointermove',moveDrag);key.addEventListener('pointerup',finishDrag);key.addEventListener('pointercancel',finishDrag)});window.keyboardDragReady=true}
</script></body></html>
""";
    }

    private static string E(string? value) => System.Net.WebUtility.HtmlEncode(value ?? "");
    private static string F(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
