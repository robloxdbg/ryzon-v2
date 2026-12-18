using System.Text;
using System.Text.RegularExpressions;

namespace Rbx.Api.Infrastructure;

// Roblox's pages are the same bundles on every device, but www.roblox.com writes the visitor's device into the HTML:
// <meta name="device-meta"> (phone / tablet / computer, which the bundles read through Roblox.DeviceMeta), the
// "touch on-phone" classes on <main id="container-main"> (the CSS behind the phone layout), and the launcher panel's
// data-os-name. The captured pages all hold the desktop version, so phones got the desktop layout squeezed onto a
// small screen. For phones and tablets this rewrites those three spots to exactly what Roblox serves them
// (captured from www.roblox.com with iPhone, Android and iPad user agents). Desktop responses are not touched.
public partial class DeviceMetaMiddleware(RequestDelegate next)
{
    enum Kind { Computer, Phone, Tablet }

    /// <summary>The Android app and its web views ("... ROBLOX Android App 2.742.1059 Phone Hybrid() ... RobloxApp/..."), not a phone's browser.</summary>
    internal static bool IsAndroidApp(string ua) => ua.Contains("ROBLOX Android App", StringComparison.Ordinal);

    /// <summary>The iOS app and its web views ("... ROBLOX iOS App 2.742.1053 Hybrid RobloxApp/..."), not Safari.</summary>
    internal static bool IsIosApp(string ua) => ua.Contains("ROBLOX iOS App", StringComparison.Ordinal);

    /// <summary>Either phone app (Android or iOS), whose Lua screens and web views send the app's own agent, not "Roblox/".</summary>
    internal static bool IsMobileApp(string ua) => IsAndroidApp(ua) || IsIosApp(ua);

    static (Kind Kind, string Os) Detect(string ua)
    {
        if (IsAndroidApp(ua)) return (ua.Contains(" Tablet ", StringComparison.Ordinal) ? Kind.Tablet : Kind.Phone, "android");
        if (ua.Contains("iPhone", StringComparison.Ordinal) || ua.Contains("iPod", StringComparison.Ordinal)) return (Kind.Phone, "ios");
        if (ua.Contains("iPad", StringComparison.Ordinal)) return (Kind.Tablet, "ios");
        if (ua.Contains("Android", StringComparison.Ordinal)) return (ua.Contains("Mobile", StringComparison.Ordinal) ? Kind.Phone : Kind.Tablet, "android");
        return (Kind.Computer, "");
    }

    static string Meta(Kind kind, string os, bool app)
    {
        static string B(bool v) => v ? "true" : "false";
        var type = kind == Kind.Phone ? "phone" : "tablet";
        return $"<meta name=\"device-meta\" data-device-type=\"{type}\" data-operating-system=\"{os}\" data-is-in-app=\"{B(app)}\" data-is-desktop=\"false\" "
            + $"data-is-phone=\"{B(kind == Kind.Phone)}\" data-is-tablet=\"{B(kind == Kind.Tablet)}\" data-is-console=\"false\" data-is-android-app=\"{B(app && os == "android")}\" "
            + $"data-is-ios-app=\"{B(app && os == "ios")}\" data-is-uwp-app=\"false\" data-is-xbox-app=\"false\" data-is-amazon-app=\"false\" data-is-win32-app=\"false\" "
            + "data-is-studio=\"false\" data-is-game-client-browser=\"false\" "
            + $"data-is-ios-device=\"{B(os == "ios")}\" data-is-android-device=\"{B(os == "android")}\" data-is-universal-app=\"{B(app)}\" "
            + $"data-app-type=\"{(app ? os : "unknown")}\" data-is-chrome-os=\"false\" data-is-pcgdk-app=\"false\" data-is-samsung-galaxy-store-app=\"false\" />";
    }

    [GeneratedRegex("<meta\\b(?=[^>]*\\bname=\"device-meta\")[^>]*>", RegexOptions.Singleline)]
    private static partial Regex DeviceMetaTag();

    [GeneratedRegex("(<main\\b[^>]*\\bclass=\")(container-main\\b[^\"]*)\"", RegexOptions.Singleline)]
    private static partial Regex MainClass();

    [GeneratedRegex("(<div id=\"PlaceLauncherStatusPanel\"[^>]*?data-os-name=\")[^\"]*\"", RegexOptions.Singleline)]
    private static partial Regex LauncherOs();

    // Phones and tablets get no chat on www.roblox.com: no #chat-container and no ReactChat or SendrNotificationStream
    // bundles (stylesheet or script). Compared against Roblox's own signed-in pages fetched with iPhone, iPad and desktop agents.
    [GeneratedRegex("<link\\b(?=[^>]*\\bdata-bundlename=\"(?:ReactChat|SendrNotificationStream)\")[^>]*>|<script\\b(?=[^>]*\\bdata-bundlename=\"(?:ReactChat|SendrNotificationStream)\")[^>]*>\\s*</script>|<div\\s+id=\"chat-container\"\\s+class=\"chat chat-container\">\\s*</div>", RegexOptions.Singleline)]
    private static partial Regex DesktopOnly();

    public async Task InvokeAsync(HttpContext ctx)
    {
        var ua = ctx.Request.Headers.UserAgent.ToString();
        var app = IsMobileApp(ua);
        var (kind, os) = Detect(ua);
        if (kind == Kind.Computer || !HttpMethods.IsGet(ctx.Request.Method)) { await next(ctx); return; }

        var original = ctx.Response.Body;
        await using var buffer = new MemoryStream();
        ctx.Response.Body = buffer;
        try { await next(ctx); }
        finally { ctx.Response.Body = original; }

        buffer.Position = 0;
        if (ctx.Response.ContentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) != true
            || ctx.Response.Headers.ContentEncoding.Count > 0 || buffer.Length == 0)
        {
            await buffer.CopyToAsync(original);
            return;
        }

        var html = Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
        if (html.Contains("name=\"device-meta\"", StringComparison.Ordinal))
        {
            html = DeviceMetaTag().Replace(html, Meta(kind, os, app), 1);
            var touch = (app ? "no-header-nav " : "") + (kind == Kind.Phone ? "touch on-phone" : "touch") + (app ? " in-app" : "");
            html = MainClass().Replace(html, m => m.Groups[2].Value.Contains(" touch", StringComparison.Ordinal) ? m.Value : $"{m.Groups[1].Value}{m.Groups[2].Value.TrimEnd()} {touch} \"", 1);
            html = LauncherOs().Replace(html, m => m.Groups[1].Value + (os == "ios" ? "iOS" : "Android") + "\"", 1);
            html = DesktopOnly().Replace(html, "");
        }
        var bytes = Encoding.UTF8.GetBytes(html);
        ctx.Response.ContentLength = bytes.Length;
        ctx.Response.Headers.Append("Vary", "User-Agent");
        await original.WriteAsync(bytes);
    }
}
