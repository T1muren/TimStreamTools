using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using TimStreamTools.Models;

namespace TimStreamTools.Services;

public static class MusicRenderer
{
    public const string Kind = "Яндекс Музыка";
    public const string SpotifyKind = "Spotify";
    public static bool IsMusicKind(string? kind) => kind is Kind or SpotifyKind;
    public static string Provider(string? kind) => kind == SpotifyKind ? "spotify" : "yandex";
    public static string ServiceName(string? kind) => kind == SpotifyKind ? "Spotify" : "Яндекс Музыка";
    public static readonly string[] Appearances = ["Въезд слева", "Въезд справа", "Въезд сверху", "Въезд снизу", "Плавное появление", "Вспышка", "Без анимации"];
    public static string NormalizeAppearance(string value) => value switch
    {
        "Въезд" => "Въезд слева", "Взрыв" => "Вспышка", "Пульсация" => "Плавное появление",
        _ => Appearances.Contains(value) ? value : "Въезд слева"
    };
    public static string AppearanceKey(string value) => NormalizeAppearance(value) switch
    {
        "Въезд справа" => "right", "Въезд сверху" => "top", "Въезд снизу" => "bottom",
        "Плавное появление" => "fade", "Вспышка" => "flash", "Без анимации" => "none", _ => "left"
    };
    public static string Render(WidgetDefinition widget, bool preview = false)
    {
        static string Color(string value, string fallback) => value is not null && Regex.IsMatch(value, "^#[0-9a-fA-F]{6}$") ? value : fallback;
        var accent = Regex.IsMatch(widget.AccentColor, "^#[0-9a-fA-F]{6}$") ? widget.AccentColor : "#ff7417";
        var provider = Provider(widget.Kind);
        var service = ServiceName(widget.Kind);
        return File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Assets", "music.html"))
            .Replace("__PREVIEW__", preview ? "true" : "false")
            .Replace("__BRAND_JSON__", JsonSerializer.Serialize(widget.Header))
            .Replace("__PROVIDER_JSON__", JsonSerializer.Serialize(provider))
            .Replace("__SERVICE_JSON__", JsonSerializer.Serialize(service))
            .Replace("__APPEARANCE__", AppearanceKey(widget.Animation))
            .Replace("__GLOW_FROM_COVER__", widget.MusicGlowFromCover ? "true" : "false")
            .Replace("__GLOW_COLOR__", Color(widget.MusicGlowColor, accent))
            .Replace("__LAYOUT__", widget.MusicLayout == "Обложка сверху" ? "vertical" : "horizontal")
            .Replace("__PREVIEW_CSS__", $":root{{--accent:{accent};--bar-start:{Color(widget.MusicBarStart,"#ff3b00")};--bar-end:{Color(widget.MusicBarEnd,"#ffd57a")};--bar-bg:{Color(widget.MusicBarBackground,"#403630")};--time-color:{Color(widget.MusicTimeColor,"#fff5e9")}}}" + (preview ? "body{background-color:#191c22;background-image:conic-gradient(#20242b 25%,transparent 0 50%,#20242b 0 75%,transparent 0);background-size:24px 24px}" : ""));
    }
}
