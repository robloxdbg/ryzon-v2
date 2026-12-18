using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// Settings › Browser preferences › Website year: which year's Roblox website the pages are dressed as (2018–2026).
// The pages stay Roblox's 2026 captures; Site/brand/era/<year>.css restyles them. The server puts that stylesheet and
// data-era on <html> before the page is sent, so there is never a flash of another year. Stored in the account's
// settings (websiteYear) when signed in, and in the rz_era cookie, which signed-out pages and a fresh account fall back to.
[ApiController]
public class WebsiteYear(AppDb db) : ControllerBase
{
    public const int First = 2018, Last = 2026;
    const string Cookie = "rz_era";

    static int? Valid(int? y) => y is >= First and <= Last ? y : null;

    // The account's stored year wins; the cookie covers signed-out pages and accounts that never picked one.
    public static int Resolve(HttpContext http, string? settingsJson)
    {
        int? stored = null;
        if (!string.IsNullOrWhiteSpace(settingsJson) && JsonNode.Parse(settingsJson)?["websiteYear"] is JsonValue v && v.TryGetValue<int>(out var n)) stored = n;
        int? cookie = int.TryParse(http.Request.Cookies[Cookie], out var c) ? c : null;
        return Valid(stored) ?? Valid(cookie) ?? Last;
    }

    // <html data-era="…"> and the year's stylesheet as the first thing in <head>, so it applies before the first paint.
    public static string Apply(string html, int year)
    {
        var h = html.IndexOf("<html lang=", StringComparison.Ordinal);
        if (h >= 0) html = html[..h] + $"<html data-era=\"{year}\" lang=" + html[(h + 11)..];
        var link = $"<link id=\"rz-era\" rel=\"stylesheet\" href=\"/brand/era/{year}.css?v={SiteRewrite.Stamp}\">";
        var i = html.IndexOf("</head>", StringComparison.Ordinal);
        return i < 0 ? html : html[..i] + link + html[i..];
    }

    [HttpGet("/_h/ryzon/website-year")]
    public async Task<object> Get()
    {
        var me = HttpContext.CurrentUserOrNull();
        var settings = me is null ? null : await db.Users.AsNoTracking().Where(u => u.Id == me.Id).Select(u => u.Settings).SingleAsync();
        return new { year = Resolve(HttpContext, settings), first = First, last = Last };
    }

    [HttpPost("/_h/ryzon/website-year")]
    public async Task<object> Set([FromBody] JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("year", out var y) || y.ValueKind != JsonValueKind.Number || !y.TryGetInt32(out var year) || Valid(year) is null)
            throw ApiException.BadRequest(1, $"year must be {First}–{Last}.");
        if (HttpContext.CurrentUserOrNull() is { } me)
        {
            await UserSettingsStore.UpdateAsync(db, me.Id, s => s["websiteYear"] = year);
            Theme2021.Forget(me.Id);
        }
        Response.Cookies.Append(Cookie, year.ToString(), new CookieOptions { Path = "/", MaxAge = TimeSpan.FromDays(365), SameSite = SameSiteMode.Lax, Secure = Request.IsHttps });
        return new { year };
    }
}
