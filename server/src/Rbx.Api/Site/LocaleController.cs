using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

public record LocaleDto(long id, string locale, string nativeName, string languageCode, string languageName, string languageNativeName)
{
                                                                                
    public object language => new { id, languageCode, languageName, nativeName = languageNativeName };
}

public static class SiteLocale
{
    public const string Cookie = "RobloxLocale";
    public const string Default = "en-us";

    public static readonly (string Code, string Native, string English)[] Supported =
    {
        ("en-us", "English", "English"),
        ("de-de", "Deutsch", "German"),
        ("es-es", "Español", "Spanish"),
        ("fr-fr", "Français", "French"),
        ("it-it", "Italiano", "Italian"),
        ("pt-br", "Português", "Portuguese"),
        ("ja-jp", "日本語", "Japanese"),
        ("ko-kr", "한국어", "Korean"),
        ("zh-cn", "简体中文", "Chinese (Simplified)"),
        ("zh-tw", "繁體中文", "Chinese (Traditional)"),
        ("ru-ru", "Русский", "Russian"),
        ("pl-pl", "Polski", "Polish"),
        ("tr-tr", "Türkçe", "Turkish"),
        ("vi-vn", "Tiếng Việt", "Vietnamese"),
        ("th-th", "ไทย", "Thai"),
        ("id-id", "Bahasa Indonesia", "Indonesian"),
        ("nl-nl", "Nederlands", "Dutch"),
        ("sv-se", "Svenska", "Swedish"),
    };

    public static LocaleDto Dto(int index)
    {
        var (code, native, english) = Supported[index];
        return new LocaleDto(index + 1, code, native, code.Split('-')[0], english, native);
    }

    public static int IndexOf(string? code) => Array.FindIndex(Supported, s => string.Equals(s.Code, code, StringComparison.OrdinalIgnoreCase));

    public static string Of(HttpContext ctx)
    {
        var code = ctx.Request.Cookies[Cookie];
        var index = IndexOf(code);
        return index < 0 ? Default : Supported[index].Code;
    }

                 
                                                                                      
                                                                                      
                                                                             
                  
    const string Marker = "<!--loc-->";

    public static string Apply(string html, string code, string pagesRoot)
    {
        if (html.Contains(Marker, StringComparison.Ordinal)) return html;
        var result = ApplyCore(html, code, pagesRoot);
        var body = result.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        return body < 0 ? result + Marker : result[..body] + Marker + result[body..];
    }


    static string ApplyCore(string html, string code, string pagesRoot)
    {

        if (code == Default) return html;
        html = html.Replace("<html lang=\"en\"", $"<html lang=\"{code}\"", StringComparison.OrdinalIgnoreCase);
        html = html.Replace("<html lang=\"en-us\"", $"<html lang=\"{code}\"", StringComparison.OrdinalIgnoreCase);
        var catalog = Catalog(pagesRoot, code);
        if (catalog is null) return html;
        var payload = JsonSerializer.Serialize(catalog);
        var literal = JsonSerializer.Serialize(payload);
        var script = "<script>window.Roblox=window.Roblox||{};" +
                     $"var L={literal};" +
                     "var d=JSON.parse(L);window.Roblox.LangDynamic=window.Roblox.LangDynamic||{};" +
                     "for(var ns in d){window.Roblox.LangDynamic[ns]=Object.assign(window.Roblox.LangDynamic[ns]||{},d[ns]);}" +
                     "</script>";
        var at = html.LastIndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        return at < 0 ? script + html : html[..at] + script + html[at..];
    }

    static Dictionary<string, Dictionary<string, string>>? Catalog(string pagesRoot, string code)
    {
        try
        {
            var file = Path.Combine(pagesRoot, "i18n", code + ".json");
            if (!File.Exists(file)) return null;
            return JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(File.ReadAllText(file));
        }
        catch { return null; }
    }
}

[ApiController]
public class LocaleController(AppDb db) : ControllerBase
{
                                                                                   
                                               
    [HttpGet("/v1/locales/get-supported-locales")]
    public object GetSupportedLocales()
    {
        var list = Enumerable.Range(0, SiteLocale.Supported.Length)
            .Select(i => new { locale = SiteLocale.Dto(i), isEnabledForFullExperience = true }).ToArray();
        return new { supportedLocales = list, data = list };
    }

    [HttpGet("/v1/locales/user-localization-locus-supported-locales")]
    public object GetUserLocale()
    {
        var code = SiteLocale.Of(HttpContext);
        var index = Math.Max(0, SiteLocale.IndexOf(code));
        return new
        {
            locale = SiteLocale.Dto(index),
            signupAndLogin = new { locale = code },
            ugc = new { locale = code },
        };
    }

    [HttpPost("/v1/locales/set-user-supported-locale")]
    public async Task<object> SetUserLocale([FromBody] JsonElement body)
    {
        var code = ReadLocale(body);
        if (SiteLocale.IndexOf(code) < 0) return new { success = false };
        code = SiteLocale.Supported[SiteLocale.IndexOf(code)].Code;

        Response.Cookies.Append(SiteLocale.Cookie, code!, new CookieOptions
        {
            Path = "/", MaxAge = TimeSpan.FromDays(365), SameSite = SameSiteMode.Lax, HttpOnly = false,
        });

        if (HttpContext.CurrentUserOrNull() is { } me) await SaveAsync(me.Id, code!);
        return new { success = true };
    }

    static string? ReadLocale(JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object) return null;
        foreach (var name in new[] { "supportedLocaleCode", "supportedLocale", "locale" })
            if (body.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String)
            {
                var raw = v.GetString();
                if (!string.IsNullOrWhiteSpace(raw)) return raw.Trim().ToLowerInvariant().Replace('_', '-');
            }
        return null;
    }


                                                                                                                            
    [HttpPost("/v2/session/refresh")]
    public IActionResult Refresh() => new OkObjectResult(new { });

    async Task SaveAsync(long userId, string code)
    {
        try
        {
            await db.Database.ExecuteSqlRawAsync(
                "create table if not exists user_locales (\"UserId\" bigint primary key, \"Locale\" text not null)");
            await db.Database.ExecuteSqlRawAsync(
                "insert into user_locales (\"UserId\", \"Locale\") values ({0}, {1}) on conflict (\"UserId\") do update set \"Locale\" = excluded.\"Locale\"",
                userId, code);
        }
        catch {                                                       }
    }
}
