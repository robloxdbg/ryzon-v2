using Microsoft.AspNetCore.Mvc;
using System.Text.RegularExpressions;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;


[ApiController]
[AllowModeratedAccount]
public partial class BrandController(IConfiguration cfg) : ControllerBase
{
    static readonly Dictionary<string, string> Files = new(StringComparer.Ordinal)
    {
        ["desktop-captcha.css"] = "text/css; charset=utf-8",
        ["ReactChat.ryzon.js"] = "application/javascript; charset=utf-8",
        ["GroupDetails.ryzon.js"] = "application/javascript; charset=utf-8",
        ["wordmark.png"] = "image/png", ["classic-wordmark.png"] = "image/png", ["classic-wordmark-alt.png"] = "image/png", ["mark.png"] = "image/png", ["icon.png"] = "image/png", ["favicon.png"] = "image/png",
        ["system-mark-black.png"] = "image/png", ["system-mark-white.png"] = "image/png", ["login-bg.mp4"] = "video/mp4", ["login-bg.jpg"] = "image/jpeg", ["maintenance-bg.jpg"] = "image/jpeg",
        ["economy.js"] = "text/javascript; charset=utf-8", ["buyguard.js"] = "text/javascript; charset=utf-8", ["create.js"] = "text/javascript; charset=utf-8", ["daily.js"] = "text/javascript; charset=utf-8", ["economy.css"] = "text/css; charset=utf-8", ["discord.svg"] = "image/svg+xml", ["discord.js"] = "text/javascript; charset=utf-8", ["discord.css"] = "text/css; charset=utf-8",
        ["collectibles.js"] = "text/javascript; charset=utf-8", ["collectibles.css"] = "text/css; charset=utf-8",
        ["era.js"] = "text/javascript; charset=utf-8", ["era.css"] = "text/css; charset=utf-8",
        ["theme2021.js"] = "text/javascript; charset=utf-8", ["configure2021.js"] = "text/javascript; charset=utf-8", ["settings2021.js"] = "text/javascript; charset=utf-8", ["theme2021.css"] = "text/css; charset=utf-8", ["collectibles.css"] = "text/css; charset=utf-8",
        ["ryzon-icons.woff2"] = "font/woff2", ["ryzon-icons.ttf"] = "font/ttf", ["boost-plus.png"] = "image/png", ["app-icon.png"] = "image/png", ["ryzon-glyphs.woff2"] = "font/woff2", ["ryzon-glyphs.ttf"] = "font/ttf", ["brand.css"] = "text/css; charset=utf-8",
    };

    // Roblox's Builder Sans / Builder Extended faces, vendored from cdn.foundation.roblox.com (SiteRewrite points that
    // host here), plus the app's BuilderIcons ligature font (from the Roblox web client's LuaPackages) used by the auth
    // page. Only names of that shape are served, and only if the file was vendored.
    [GeneratedRegex(@"^Builder(?:Sans|Extended|Icons|Mono)-[A-Za-z]+\.woff2$")]
    private static partial Regex FontName();

    [HttpGet("/brand/fonts/{name}")]
    public IActionResult Font(string name)
    {
        if (!FontName().IsMatch(name)) return NotFound();
        var path = Path.Combine(AppContext.BaseDirectory, "Site", "brand", "fonts", name);
        if (!System.IO.File.Exists(path)) return NotFound();
        Response.Headers.CacheControl = "public, max-age=604800, immutable";
        return PhysicalFile(path, "font/woff2");
    }

    // Website year themes (WebsiteYear): Site/brand/era/2018.css … 2026.css, and their art under Site/brand/era/<year>/.
    [GeneratedRegex(@"^20(1[89]|2[0-6])(\.css|/[a-z0-9-]+\.(png|svg|woff2|jpg|gif))$")]
    private static partial Regex EraName();

    [HttpGet("/brand/era/{**name}")]
    public IActionResult Era(string name)
    {
        if (!EraName().IsMatch(name)) return NotFound();
        var path = Path.Combine(AppContext.BaseDirectory, "Site", "brand", "era", name);
        if (!System.IO.File.Exists(path)) return NotFound();
        var type = Path.GetExtension(name) switch { ".css" => "text/css; charset=utf-8", ".svg" => "image/svg+xml", ".woff2" => "font/woff2", ".jpg" => "image/jpeg", ".gif" => "image/gif", _ => "image/png" };
        if (type.StartsWith("text/css"))
        {
            // Art URLs inside get the build stamp, like brand.css's.
            var (body, etag) = Infrastructure.TextFileCache.Get(path, "era", css => EraArt().Replace(css, "$1?v=" + SiteRewrite.Stamp));
            return Infrastructure.TextFileCache.Send(this, body, etag, type, Request.Query["v"] == SiteRewrite.Stamp);
        }
        Response.Headers.CacheControl = Request.Query["v"] == SiteRewrite.Stamp ? "public, max-age=31536000, immutable" : "no-cache";
        return PhysicalFile(path, type);
    }

    // Page add-ons (PageAddons): Site/brand/addons/<page>/<file>.
    [HttpGet("/brand/addons/{page}/{file}")]
    public IActionResult Addon(string page, string file)
    {
        if (!PageAddons.PageName().IsMatch(page) || !PageAddons.FileName().IsMatch(file)) return NotFound();
        var path = SafeFiles.Under(PageAddons.Root, page + "/" + file);
        if (path is null || !System.IO.File.Exists(path)) return NotFound();
        var type = Path.GetExtension(file) switch { ".css" => "text/css; charset=utf-8", ".js" => "text/javascript; charset=utf-8", ".svg" => "image/svg+xml", ".woff2" => "font/woff2", ".webp" => "image/webp", _ => "image/png" };
        Response.Headers.CacheControl = Request.Query["v"] == SiteRewrite.Stamp ? "public, max-age=31536000, immutable" : "no-cache";
        Response.Headers.XContentTypeOptions = "nosniff";
        return PhysicalFile(path, type);
    }

    [GeneratedRegex(@"(url\([""']?/brand/era/[^""')?]+)")]
    private static partial Regex EraArt();

    [HttpGet("/brand/{name}")]
    public IActionResult Get(string name)
    {
        if (!Files.TryGetValue(name, out var type)) return NotFound();
        var path = Path.Combine(AppContext.BaseDirectory, "Site", "brand", name);
        if (!System.IO.File.Exists(path)) return NotFound();
                                                                                                                               
        if (name is "login-bg.mp4" or "login-bg.jpg")
        {
            Response.Headers.CacheControl = "public, max-age=604800";
            return PhysicalFile(path, type, enableRangeProcessing: true);
        }
        // A URL carrying the build stamp (SiteRewrite.Stamp, which changes whenever a /brand file does) is kept for good;
        // any other is revalidated on every use and answered with a 304 while the file is unchanged.
        var pinned = Request.Query["v"] == SiteRewrite.Stamp;
        if (name is "GroupDetails.ryzon.js" or "ReactChat.ryzon.js")
        {
            var (body, etag) = Infrastructure.TextFileCache.Get(path, "brand", SiteRewrite.Text);
            return Infrastructure.TextFileCache.Send(this, body, etag, type, pinned);
        }
        if (name == "brand.css")
        {
            var glyphs = GlyphCss();
            var (body, etag) = Infrastructure.TextFileCache.Get(path, "brand-glyphs-" + BoostIcon, css => SiteRewrite.BrandReference().Replace(css, "$1?v=" + SiteRewrite.Stamp) + "\n" + glyphs);
            return Infrastructure.TextFileCache.Send(this, body, etag, type, pinned);
        }
        Response.Headers.CacheControl = pinned ? "public, max-age=31536000, immutable" : "no-cache";
        var info = new FileInfo(path);
        return PhysicalFile(path, type, info.LastWriteTimeUtc,
            new Microsoft.Net.Http.Headers.EntityTagHeaderValue("\"" + info.LastWriteTimeUtc.Ticks.ToString("x") + "-" + info.Length.ToString("x") + "\""));
    }

                                                                                                                                                              
    [HttpGet("/brand/flags.json")]
    public object Flags() => new { boostIcon = BoostIcon };

    bool BoostIcon => cfg.GetValue("Features:BoostIcon", true);

                 
                                                                                                                                     
                                                                                                                  
                  
    string GlyphCss()
    {
        var css = "@font-face{font-family:'RyzonGlyphs';src:url('/brand/ryzon-glyphs.woff2') format('woff2'),url('/brand/ryzon-glyphs.ttf') format('truetype');font-display:block}\n";
                                                                                                                  
        css += ".icon-robux-16x16,.icon-robux-gray-16x16,.icon-robux-white-16x16,.icon-robux-gold-16x16,.icon-robux-28x28,.icon-robux{width:20px!important;height:20px!important;background-size:auto auto!important;background-position:0 -20px!important}.icon-robux-28x28{margin:4px!important}"
            + ".light-theme .icon-robux-16x16,.light-theme .icon-robux-gray-16x16,.light-theme .icon-robux-white-16x16,.light-theme .icon-robux-gold-16x16,.light-theme .icon-robux-28x28,.light-theme .icon-robux{background-image:url(/cdn/images/4521c2f80ff092cfe1d678e68b1deaca-economy_small_light.svg)!important}"
            + ".dark-theme .icon-robux-16x16,.dark-theme .icon-robux-gray-16x16,.dark-theme .icon-robux-white-16x16,.dark-theme .icon-robux-gold-16x16,.dark-theme .icon-robux-28x28,.dark-theme .icon-robux{background-image:url(/cdn/images/e3fed0d20e85a51518b2756e66343a5e-economy_small_dark.svg)!important}\n";
        if (BoostIcon)
            css += ".rz-boost{display:inline-block;font-family:'RyzonGlyphs'!important;font-style:normal;font-weight:400;line-height:1;width:1em;height:1em;vertical-align:-.15em}.rz-boost::before{content:'\\e000'}\n";
        return css;
    }
}
