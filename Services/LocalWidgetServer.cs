using Microsoft.AspNetCore.Builder;
using System.IO;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.AspNetCore.StaticFiles;

namespace TimStreamTools.Services;

public sealed class LocalWidgetServer : IAsyncDisposable
{
    private readonly WidgetStore _store;
    private readonly MusicService _music;
    private readonly RouletteService _roulette;
    private readonly DbdCatalogService _dbd;
    private readonly TimeWidgetService _time;
    private readonly WidgetControlService _controls;
    private WebApplication? _app;
    public static int Port => int.TryParse(Environment.GetEnvironmentVariable("TIM_STREAM_TOOLS_PORT"), out var port) ? port : 17880;
    public string BaseUrl => $"http://127.0.0.1:{Port}";
    public bool IsRunning => _app is not null;

    public LocalWidgetServer(WidgetStore store, MusicService music, RouletteService roulette, DbdCatalogService dbd, TimeWidgetService time, WidgetControlService controls) { _store = store; _music = music; _roulette = roulette; _dbd = dbd; _time = time; _controls = controls; }

    public async Task StartAsync()
    {
        if (_app is not null) return;

        var options = new WebApplicationOptions
        {
            ApplicationName = typeof(LocalWidgetServer).Assembly.FullName,
            ContentRootPath = AppContext.BaseDirectory,
            Args = []
        };
        var builder = WebApplication.CreateBuilder(options);
        builder.WebHost.UseUrls(BaseUrl);
        builder.Services.AddRouting();
        var app = builder.Build();
        app.Use(async (context, next) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            if (context.Request.Path.StartsWithSegments("/camera"))
            {
                context.Response.Headers["Cross-Origin-Resource-Policy"] = "same-origin";
                context.Response.Headers["X-Frame-Options"] = "DENY";
                if (context.Request.Headers["Sec-Fetch-Site"] == "cross-site") { context.Response.StatusCode = 403; return; }
            }
            await next(context);
        });
        app.MapGet("/music/state", (string? provider) => Results.Json(_music.State(provider)));
        app.MapGet("/goal/state/{id}", (string id) =>
        {
            var goal = _store.Find(id);
            return goal is null || goal.Kind != "Полоса цели"
                ? Results.NotFound()
                : Results.Json(new { current = goal.GoalCurrent, target = goal.GoalTarget, progress = goal.Progress, text = goal.SubText });
        });
        app.MapGet("/counter/state/{id}", (string id) =>
        {
            var counter = _store.Find(id);
            return counter is null || counter.Kind != MatchCounterRenderer.Kind
                ? Results.NotFound()
                : Results.Json(new { wins = Math.Max(0, counter.CounterWins), losses = Math.Max(0, counter.CounterLosses) });
        });
        app.MapGet("/control/state/{id}", (string id) =>
        {
            var widget = _store.Find(id);
            return widget is null ? Results.NotFound() : Results.Json(_controls.State(widget));
        });
        app.MapPost("/control/visibility/{id}/{visible}", (string id, bool visible) =>
        {
            var widget = _store.Find(id);
            if (widget is null) return Results.NotFound();
            _controls.SetVisible(id, visible);
            return Results.Json(_controls.State(widget));
        });
        app.MapPost("/control/mode/{id}/{mode}", (string id, string mode) =>
        {
            var widget = _store.Find(id);
            if (widget is null || widget.Kind != ClockRenderer.Kind) return Results.NotFound();
            _controls.SetClockMode(id, mode);
            return Results.Json(_controls.State(widget));
        });
        app.MapGet("/time/state", (string? id, string? mode) =>
        {
            var widget = _store.Find(id ?? "");
            return widget is null || widget.Kind != ClockRenderer.Kind ? Results.NotFound() : Results.Json(_time.State(widget, mode));
        });
        app.MapPost("/time/command/{id}/{command}", (string id, string command, string? mode) =>
        {
            var widget = _store.Find(id);
            if (widget is null || widget.Kind != ClockRenderer.Kind) return Results.NotFound();
            try { return Results.Json(_time.Command(widget, command, mode)); }
            catch (ArgumentOutOfRangeException) { return Results.BadRequest(); }
        });
        app.MapGet("/roulette/overlay", () => Results.Content(AddLivenessGuard(WidgetSeason.Render(RouletteRenderer.Render())), "text/html; charset=utf-8"));
        app.MapGet("/roulette/status", () => Results.Json(new { lastSpin = _roulette.LastSpin }));
        app.MapGet("/dbd/catalog", () => Results.Json(_dbd.Current));
        app.MapGet("/dbd/icon", async (string? file) =>
        {
            var icon = await _dbd.GetIconAsync(file ?? "");
            return icon is null ? Results.NotFound() : Results.Bytes(icon.Value.Data, icon.Value.ContentType);
        });
        app.MapGet("/roulette/events", async (HttpContext context) =>
        {
            context.Response.ContentType = "text/event-stream";
            context.Response.Headers.CacheControl = "no-store";
            context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpResponseBodyFeature>()?.DisableBuffering();
            var subscription = _roulette.Subscribe();
            var json = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);
            try
            {
                await context.Response.WriteAsync(": Tim Stream Tools roulette\n\n", context.RequestAborted);
                await context.Response.Body.FlushAsync(context.RequestAborted);
                await foreach (var spin in subscription.Reader.ReadAllAsync(context.RequestAborted))
                {
                    await context.Response.WriteAsync("data: " + System.Text.Json.JsonSerializer.Serialize(spin, json) + "\n\n", context.RequestAborted);
                    await context.Response.Body.FlushAsync(context.RequestAborted);
                }
            }
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { }
            finally { _roulette.Unsubscribe(subscription.Id); }
        });
        app.MapGet("/roulette/preview/{id}", (string id) =>
        {
            var widget = _store.Find(id);
            if (widget is null || !RouletteKinds.IsRoulette(widget.Kind)) return Results.NotFound();
            return Results.Content(WidgetSeason.Render(RouletteRenderer.Render(widget, _roulette.CreatePreviewSpin(widget))), "text/html; charset=utf-8");
        });
        app.MapPost("/api/roulette/reset/{id}", (string id) =>
        {
            var widget = _store.Find(id);
            if (widget is null || widget.Kind != RouletteKinds.Fortune) return Results.NotFound(new { ok = false });
            _roulette.ResetFortune(id);
            return Results.Json(new { ok = true, profileId = id });
        });
        async Task<IResult> TriggerRoulette(string id, string? viewer, string? source, decimal? amount)
        {
            var trigger = string.IsNullOrWhiteSpace(source) ? "Ручной запуск" : source.Trim();
            if (amount is > 0) trigger += $" · {amount:0.##}";
            var spin = await _roulette.SpinAsync(id, viewer, trigger);
            return spin is null ? Results.NotFound(new { ok = false, error = "Roulette profile not found" }) : Results.Json(new { ok = true, spin });
        }
        app.MapGet("/api/roulette/spin/{id}", TriggerRoulette);
        app.MapPost("/api/roulette/spin/{id}", TriggerRoulette);
        app.MapGet("/gamepad/state", (int? player) => Results.Json(GamepadService.Read(Math.Clamp(player ?? -1, -1, 3))));
        app.MapGet("/gamepad/events", async (HttpContext context, int? player) =>
        {
            context.Response.ContentType = "text/event-stream";
            context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpResponseBodyFeature>()?.DisableBuffering();
            var options = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);
            GamepadState? previous = null;
            var heartbeat = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(16));
                do
                {
                    var state = GamepadService.Read(Math.Clamp(player ?? -1, -1, 3));
                    if (state != previous || heartbeat.ElapsedMilliseconds >= 250)
                    {
                        var json = System.Text.Json.JsonSerializer.Serialize(new { state, sampledAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() }, options);
                        await context.Response.WriteAsync("data: " + json + "\n\n", context.RequestAborted);
                        await context.Response.Body.FlushAsync(context.RequestAborted);
                        previous = state; heartbeat.Restart();
                    }
                } while (await timer.WaitForNextTickAsync(context.RequestAborted));
            }
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { }
        });
        app.MapGet("/keyboard/events", async (HttpContext context, string? id) =>
        {
            var widget = string.IsNullOrWhiteSpace(id) ? null : _store.Find(id);
            if (widget is null || widget.Kind != KeyboardRenderer.Kind) { context.Response.StatusCode = 404; return; }
            var virtualKeys = KeyboardLayout.Parse(widget.KeyboardLayout).Select(x => x.VirtualKey).Distinct().ToArray();
            context.Response.ContentType = "text/event-stream";
            context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpResponseBodyFeature>()?.DisableBuffering();
            var options = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);
            int[] previous = [];
            var heartbeat = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(8));
                do
                {
                    var state = KeyboardService.Read(virtualKeys);
                    if (!state.Pressed.SequenceEqual(previous) || heartbeat.ElapsedMilliseconds >= 250)
                    {
                        await context.Response.WriteAsync("data: " + System.Text.Json.JsonSerializer.Serialize(state, options) + "\n\n", context.RequestAborted);
                        await context.Response.Body.FlushAsync(context.RequestAborted);
                        previous = state.Pressed; heartbeat.Restart();
                    }
                } while (await timer.WaitForNextTickAsync(context.RequestAborted));
            }
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { }
        });
        app.MapGet("/keyboard/preview/{id}", (string id, HttpRequest request) =>
        {
            var widget = _store.Find(id);
            if (widget is null || widget.Kind != KeyboardRenderer.Kind) return Results.NotFound();
            if (request.Query.ContainsKey("accent")) widget.AccentColor = request.Query["accent"].ToString();
            if (request.Query.ContainsKey("layout")) widget.KeyboardLayout = request.Query["layout"].ToString();
            if (request.Query.ContainsKey("buttonsOnly")) widget.KeyboardButtonsOnly = request.Query["buttonsOnly"] == "1";
            return Results.Content(WidgetSeason.Render(KeyboardRenderer.Render(widget, true, true)), "text/html; charset=utf-8");
        });
        app.MapGet("/pedals/devices", () => Results.Json(PedalService.Devices()));
        app.MapGet("/pedals/state", (int? device, int? axis, bool? swap, int? deadzone) => Results.Json(PedalService.Read(device ?? 1, axis ?? 1, swap ?? false, deadzone ?? 5)));
        app.MapGet("/pedals/events", async (HttpContext context, int? device, int? axis, bool? swap, int? deadzone) =>
        {
            context.Response.ContentType = "text/event-stream";
            context.Response.Headers.CacheControl = "no-store";
            context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpResponseBodyFeature>()?.DisableBuffering();
            var options = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);
            PedalState? previous = null;
            var heartbeat = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(16));
                do
                {
                    var state = PedalService.Read(device ?? 1, axis ?? 1, swap ?? false, deadzone ?? 5);
                    var changed = previous is null || state.Connected != previous.Connected || state.Device != previous.Device ||
                        Math.Abs(state.Left - previous.Left) >= .001 || Math.Abs(state.Right - previous.Right) >= .001;
                    if (changed || heartbeat.ElapsedMilliseconds >= 250)
                    {
                        await context.Response.WriteAsync("data: " + System.Text.Json.JsonSerializer.Serialize(state, options) + "\n\n", context.RequestAborted);
                        await context.Response.Body.FlushAsync(context.RequestAborted);
                        previous = state;
                        heartbeat.Restart();
                    }
                } while (await timer.WaitForNextTickAsync(context.RequestAborted));
            }
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { }
        });
        app.MapGet("/pedals/preview/{id}", (string id, HttpRequest request) =>
        {
            var w = _store.Find(id);
            if (w is null) return Results.NotFound();
            if (request.Query.ContainsKey("accent")) w.AccentColor = request.Query["accent"].ToString();
            if (request.Query.ContainsKey("left")) w.MainText = request.Query["left"].ToString();
            if (request.Query.ContainsKey("right")) w.SubText = request.Query["right"].ToString();
            if (int.TryParse(request.Query["device"],out var device)) w.PedalDevice = device;
            if (int.TryParse(request.Query["axis"],out var axis)) w.PedalAxis = axis;
            if (int.TryParse(request.Query["deadzone"],out var dz)) w.GamepadDeadzone = dz;
            if (bool.TryParse(request.Query["swap"],out var swap)) w.PedalSwap = swap;
            return Results.Content(WidgetSeason.Render(PedalRenderer.Render(w,true)),"text/html; charset=utf-8");
        });
        app.MapGet("/gamepad/preview/{id}", (string id, HttpRequest request) =>
        {
            var widget = _store.Find(id);
            if (widget is null) return Results.NotFound();
            if (request.Query.ContainsKey("accent")) widget.AccentColor = request.Query["accent"].ToString();
            if (int.TryParse(request.Query["player"], out var player)) widget.GamepadPlayer = player;
            if (int.TryParse(request.Query["deadzone"], out var deadzone)) widget.GamepadDeadzone = deadzone;
            return Results.Content(WidgetSeason.Render(GamepadRenderer.Render(widget, true)), "text/html; charset=utf-8");
        });
        app.MapGet("/music/preview/{id}", (string id, HttpRequest request) =>
        {
            var widget = _store.Find(id);
            if (widget is null) return Results.NotFound();
            if (request.Query.ContainsKey("kind") && MusicRenderer.IsMusicKind(request.Query["kind"].ToString())) widget.Kind = request.Query["kind"].ToString();
            if (request.Query.ContainsKey("header")) widget.Header = request.Query["header"].ToString();
            if (request.Query.ContainsKey("accent")) widget.AccentColor = request.Query["accent"].ToString();
            if (request.Query.ContainsKey("appearance")) widget.Animation = request.Query["appearance"].ToString();
            if (request.Query.ContainsKey("barStart")) widget.MusicBarStart = request.Query["barStart"].ToString();
            if (request.Query.ContainsKey("barEnd")) widget.MusicBarEnd = request.Query["barEnd"].ToString();
            if (request.Query.ContainsKey("barBg")) widget.MusicBarBackground = request.Query["barBg"].ToString();
            if (request.Query.ContainsKey("timeColor")) widget.MusicTimeColor = request.Query["timeColor"].ToString();
            if (request.Query.ContainsKey("glow")) widget.MusicGlowColor = request.Query["glow"].ToString();
            if (bool.TryParse(request.Query["glowFromCover"].ToString(), out var glowFromCover)) widget.MusicGlowFromCover = glowFromCover;
            if (request.Query.ContainsKey("layout")) widget.MusicLayout = request.Query["layout"].ToString();
            return widget is null || !MusicRenderer.IsMusicKind(widget.Kind)
                ? Results.NotFound()
                : Results.Content(WidgetSeason.Render(MusicRenderer.Render(widget, true)), "text/html; charset=utf-8");
        });
        app.MapGet("/music/cover", (string? provider) =>
        {
            try
            {
                using var file = new FileStream(_music.CoverPath(provider), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var content = new MemoryStream();
                file.CopyTo(content);
                return Results.Bytes(content.ToArray(), "image/jpeg");
            }
            catch (System.IO.IOException) { return Results.NotFound(); }
            catch (UnauthorizedAccessException) { return Results.NotFound(); }
        });

        app.MapGet("/", () => Results.Text("Tim Stream Tools is running", "text/plain; charset=utf-8"));
        app.MapGet("/health", () => Results.Json(new { ok = true, widgets = _store.All.Count, port = Port }));
        app.MapGet("/appearance/state", () => Results.Json(new { winter = WinterTheme.Active }));
        app.MapGet("/custom/{id}/{**assetPath}", (string id, string? assetPath) =>
        {
            var widget = _store.Find(id);
            if (widget is null || widget.Kind != CustomHtmlRenderer.Kind) return Results.NotFound();
            var relative = string.IsNullOrWhiteSpace(assetPath) ? widget.CustomHtmlEntry : assetPath;
            var file = _store.ResolveCustomFile(id, relative);
            if (file is null) return Results.NotFound();
            var provider = new FileExtensionContentTypeProvider();
            if (!provider.TryGetContentType(file, out var contentType)) contentType = "application/octet-stream";
            return Results.File(file, contentType, enableRangeProcessing: true);
        });
        app.MapGet("/widget/{id}", (string id, HttpRequest request) =>
        {
            var widget = _store.Find(id);
            if (widget is null && (id.Equals("spotify", StringComparison.OrdinalIgnoreCase) || id.Equals("yandex-music", StringComparison.OrdinalIgnoreCase)))
                widget = _store.All.FirstOrDefault(w => MusicRenderer.IsMusicKind(w.Kind));
            var preview = request.Query["preview"] == "1";
            if (widget != null && preview)
            {
                if (request.Query.ContainsKey("header")) widget.Header = request.Query["header"].ToString();
                if (request.Query.ContainsKey("accent")) widget.AccentColor = request.Query["accent"].ToString();
            }
            if (widget is null) return Results.NotFound("Widget not found");
            if (widget.Kind == CustomHtmlRenderer.Kind)
            {
                var entry = string.Join("/", widget.CustomHtmlEntry.Replace('\\', '/').Split('/').Select(Uri.EscapeDataString));
                return Results.Redirect($"/custom/{Uri.EscapeDataString(widget.Id)}/{entry}");
            }
            var html =
                MusicRenderer.IsMusicKind(widget.Kind) ? MusicRenderer.Render(widget, preview) : widget.Kind == GamepadRenderer.Kind ? GamepadRenderer.Render(widget, preview) : widget.Kind == PedalRenderer.Kind ? PedalRenderer.Render(widget, preview) : widget.Kind == KeyboardRenderer.Kind ? KeyboardRenderer.Render(widget, preview, false) : widget.Kind == ClockRenderer.Kind ? ClockRenderer.Render(widget) : widget.Kind == MatchCounterRenderer.Kind ? MatchCounterRenderer.Render(widget) : RouletteKinds.IsRoulette(widget.Kind) ? RouletteRenderer.Render(widget) : WidgetRenderer.Render(widget);
            html = WidgetSeason.Render(html);
            return Results.Content(widget.Kind == ClockRenderer.Kind ? AddActivityGuard(html) : AddLivenessGuard(html), "text/html; charset=utf-8");
        });

        try { await app.StartAsync(); }
        catch { await app.DisposeAsync(); throw; }
        _app = app;
    }

    public async ValueTask DisposeAsync()
    {
        var app = _app;
        _app = null;
        if (app is null) return;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try { await app.StopAsync(timeout.Token); }
        catch (OperationCanceledException) { }
        try { await app.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3)); }
        catch (TimeoutException) { }
    }

    internal static string AddLivenessGuard(string html)
    {
        html = AddActivityGuard(html);
        const string style = "<style id=\"tim-stream-tools-liveness\">body{visibility:hidden!important}</style>";
        const string script = """
<script id="tim-stream-tools-liveness-script">
(()=>{const guard=document.getElementById('tim-stream-tools-liveness');let checking=false;async function check(){if(checking||window.tstSourceVisible===false)return;checking=true;let timeout;try{const controller=new AbortController();timeout=setTimeout(()=>controller.abort(),1500);const response=await fetch('/health',{cache:'no-store',signal:controller.signal});if(!response.ok)throw new Error();guard.disabled=true}catch{guard.disabled=false}finally{clearTimeout(timeout);checking=false}}window.addEventListener('tstvisibilitychange',e=>{if(e.detail.visible)check()});check();setInterval(check,2000)})();
</script>
""";
        if (html.Contains("tim-stream-tools-liveness-script", StringComparison.Ordinal)) return html;
        var withStyle = html.Contains("</head>", StringComparison.OrdinalIgnoreCase)
            ? html.Replace("</head>", style + "</head>", StringComparison.OrdinalIgnoreCase)
            : style + html;
        return withStyle.Contains("</body>", StringComparison.OrdinalIgnoreCase)
            ? withStyle.Replace("</body>", script + "</body>", StringComparison.OrdinalIgnoreCase)
            : withStyle + script;
    }

    internal static string AddActivityGuard(string html)
    {
        if (html.Contains("id=\"tim-stream-tools-activity\"", StringComparison.Ordinal)) return html;
        var script = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Assets", "widget-activity.js"));
        var markup = "<style>html.tst-inactive *,html.tst-inactive *::before,html.tst-inactive *::after{animation-play-state:paused!important}</style>" +
                     "<script id=\"tim-stream-tools-activity\">" + script + "</script>";
        var head = html.IndexOf("<head", StringComparison.OrdinalIgnoreCase);
        var start = head < 0 ? -1 : html.IndexOf('>', head);
        return start >= 0 ? html.Insert(start + 1, markup) : markup + html;
    }
}
