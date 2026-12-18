using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Site;

// A per-user colour for the verified badge (pink, set by staff in the Toolbox). The site tints the badge with
// brand/addons/_all/badge-colors.js, and games get it as the player's RyzonBadgeColor attribute.
public static class BadgeColors
{
    // Named colours only: the value ends up in CSS and in rich text in game, so it is never free text.
    public static readonly Dictionary<string, string> Palette = new(StringComparer.OrdinalIgnoreCase)
    {
        ["pink"] = "#FF5FA2",
    };

    static int _ensured;
    static volatile Dictionary<long, string>? _all;

    public static async Task EnsureAsync(AppDb db)
    {
        if (Volatile.Read(ref _ensured) == 1) return;
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS user_badge_colors ("UserId" bigint PRIMARY KEY REFERENCES users ("Id") ON DELETE CASCADE,
                "Color" text NOT NULL, "SetAt" timestamp with time zone NOT NULL DEFAULT now());
            """);
        Volatile.Write(ref _ensured, 1);
    }

    public record Row(long UserId, string Color);

    // Every coloured badge, as name -> hex. The list is tiny (staff hand these out), so it is read whole and cached.
    public static async Task<Dictionary<long, string>> AllAsync(AppDb db)
    {
        if (_all is { } cached) return cached;
        await EnsureAsync(db);
        var rows = await db.Database.SqlQuery<Row>($"""SELECT "UserId", "Color" FROM user_badge_colors""").ToListAsync();
        return _all = rows.Where(r => Palette.ContainsKey(r.Color)).ToDictionary(r => r.UserId, r => Palette[r.Color]);
    }

    public static async Task<Dictionary<long, string>> ForAsync(AppDb db, IEnumerable<long> ids)
    {
        var all = await AllAsync(db);
        return ids.Where(all.ContainsKey).Distinct().ToDictionary(id => id, id => all[id]);
    }

    public static async Task SetAsync(AppDb db, long userId, string? color)
    {
        await EnsureAsync(db);
        if (color is null) await db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM user_badge_colors WHERE "UserId" = {userId}""");
        else await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO user_badge_colors ("UserId", "Color") VALUES ({userId}, {color})
            ON CONFLICT ("UserId") DO UPDATE SET "Color" = EXCLUDED."Color", "SetAt" = now()
            """);
        _all = null;
    }
}

[ApiController]
public class BadgeColorsController(AppDb db) : ControllerBase
{
    // Public: which users have a coloured verified badge (the list is short and the badge itself is public).
    [HttpGet("/_h/ryzon/badge-colors")]
    public async Task<IActionResult> List()
    {
        Response.Headers.CacheControl = "public, max-age=60";
        var all = await BadgeColors.AllAsync(db);
        return Ok(new { users = all.Select(kv => new { userId = kv.Key, color = kv.Value }).ToArray() });
    }
}
