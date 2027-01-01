using System.IO;

namespace TimStreamTools.Services;

internal static class WidgetSeason
{
    private static readonly Lazy<string> Css = new(() =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Assets", "widget-winter.css")));

    internal static string Render(string html, bool listen = true)
    {
        var index = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        if (index < 0) return html;
        var initial = WinterTheme.Active ? "true" : "false";
        var script = """
<script>
(() => {
    const root = document.documentElement;
    const apply = enabled => root.classList.toggle('tst-winter', enabled);
    apply(INITIAL_THEME);
    if (!FOLLOW_THEME) return;
    let checking = false;
    async function update() {
        if (checking || document.hidden || window.tstSourceVisible === false) return;
        checking = true;
        try {
            const response = await fetch('/appearance/state', {cache:'no-store', signal:AbortSignal.timeout(1800)});
            if (response.ok) {
                const state = await response.json();
                if (typeof state.winter === 'boolean') apply(state.winter);
            }
        } catch { } finally { checking = false; }
    }
    setInterval(update, 5000);
    document.addEventListener('visibilitychange', update);
    window.addEventListener('tstvisibilitychange', update);
})();
</script>
""".Replace("INITIAL_THEME", initial).Replace("FOLLOW_THEME", listen ? "true" : "false");
        return html.Insert(index, "<style id=\"tst-widget-winter\">" + Css.Value + "</style>" + script);
    }
}
