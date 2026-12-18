using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;






[ApiController]
public class BadgesController(AppDb db, AvatarRender render) : ControllerBase
{
    async Task<Dictionary<long, (long Total, long Day)>> Stats(List<long> ids)
    {
        var since = DateTime.UtcNow.AddDays(-1);
        return await db.UserBadges.Where(b => ids.Contains(b.BadgeId)).GroupBy(b => b.BadgeId)
            .Select(g => new { g.Key, Total = g.LongCount(), Day = g.LongCount(x => x.AwardedAt >= since) }).ToDictionaryAsync(x => x.Key, x => (x.Total, x.Day));
    }

    async Task<List<object>> Shape(List<Badge> badges, bool withAwarder = false)
    {
        var ids = badges.Select(b => b.Id).ToList(); var stats = await Stats(ids);
        var uids = badges.Select(b => b.UniverseId).Distinct().ToList();
        var hidden = await PlacePermissions.HiddenAsync(HttpContext, db, uids);
        var games = await db.Experiences.AsNoTracking().Where(e => uids.Contains(e.Id) && !hidden.Contains(e.Id)).ToDictionaryAsync(e => e.Id);
        var players = await db.ExperiencePlays.Where(p => uids.Contains(p.ExperienceId)).GroupBy(p => p.ExperienceId).Select(g => new { g.Key, N = g.LongCount() }).ToDictionaryAsync(x => x.Key, x => x.N);
        return badges.Select(b =>
        {
            var st = stats.GetValueOrDefault(b.Id); var g = games.GetValueOrDefault(b.UniverseId); var played = players.GetValueOrDefault(b.UniverseId);
            return (object)new
            {
                id = b.Id, name = b.Name, description = b.Description, displayName = b.Name, displayDescription = b.Description, enabled = b.IsEnabled,
                iconImageId = b.IconImageAssetId ?? 0, displayIconImageId = b.IconImageAssetId ?? 0,
                awarder = withAwarder ? new { id = g?.RootPlaceId ?? 0, type = "Place" } : null,
                statistics = new { pastDayAwardedCount = st.Day, awardedCount = st.Total, winRatePercentage = played > 0 ? Math.Min(1.0, (double)st.Total / played) : 0.0 },
                awardingUniverse = g is null ? null : new { id = g.Id, name = g.Name, rootPlaceId = g.RootPlaceId },
                created = b.CreatedAt, updated = b.UpdatedAt,
            };
        }).ToList();
    }

    static object Page(IEnumerable<object> data, int offset, int limit, bool more) =>
        new { previousPageCursor = offset > 0 ? Math.Max(0, offset - limit).ToString() : null, nextPageCursor = more ? (offset + limit).ToString() : null, data };
    static (int Offset, int Limit) Paging(string? cursor, int limit) => (int.TryParse(cursor, out var o) && o >= 0 ? o : 0, limit is 10 or 25 or 50 or 100 ? limit : 10);

    [HttpGet("/_h/badges/v1/badges/{id:long}")]
    public async Task<IActionResult> Get(long id)
    {
        var b = await db.Badges.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        return b is null || (await PlacePermissions.HiddenAsync(HttpContext, db, [b.UniverseId])).Count > 0 ? NotFound(new { errors = new[] { new { code = 1, message = "Badge is invalid or does not exist." } } }) : Ok((await Shape([b]))[0]);
    }

    [HttpGet("/_h/badges/v1/universes/{universeId:long}/badges")]
    public async Task<object> ForUniverse(long universeId, [FromQuery] int limit = 10, [FromQuery] string? cursor = null, [FromQuery] string? sortOrder = "Asc")
    {
        var (o, l) = Paging(cursor, limit);
        if ((await PlacePermissions.HiddenAsync(HttpContext, db, [universeId])).Count > 0) return Page([], 0, l, false);
        var q = db.Badges.AsNoTracking().Where(b => b.UniverseId == universeId && b.IsEnabled);
        q = sortOrder == "Desc" ? q.OrderByDescending(b => b.Id) : q.OrderBy(b => b.Id);
        var rows = await q.Skip(o).Take(l + 1).ToListAsync();
        return Page(await Shape(rows.Take(l).ToList()), o, l, rows.Count > l);
    }

    [HttpGet("/_h/badges/v1/users/{userId:long}/badges")]
    public async Task<object> ForUser(long userId, [FromQuery] int limit = 10, [FromQuery] string? cursor = null, [FromQuery] string? sortOrder = "Desc")
    {
        var (o, l) = Paging(cursor, limit);
        var q = db.UserBadges.AsNoTracking().Where(u => u.UserId == userId);
        q = sortOrder == "Asc" ? q.OrderBy(u => u.AwardedAt) : q.OrderByDescending(u => u.AwardedAt);
        var ids = await q.Skip(o).Take(l + 1).Select(u => u.BadgeId).ToListAsync();
        var badges = await db.Badges.AsNoTracking().Where(b => ids.Contains(b.Id)).ToDictionaryAsync(b => b.Id);
        return Page(await Shape(ids.Take(l).Where(badges.ContainsKey).Select(i => badges[i]).ToList(), withAwarder: true), o, l, ids.Count > l);
    }

    // BadgeService:UserHasBadgeAsync (game servers, Studio's play server): the date, or no content when not awarded.
    [HttpGet("/_h/badges/v1/users/{userId:long}/badges/{badgeId:long}/awarded-date")]
    public async Task<IActionResult> AwardedDate(long userId, long badgeId)
    {
        var row = await db.UserBadges.AsNoTracking().Where(u => u.UserId == userId && u.BadgeId == badgeId).Select(u => new { u.BadgeId, u.AwardedAt }).FirstOrDefaultAsync();
        return row is null ? NoContent() : Ok(new { badgeId = row.BadgeId, awardedDate = row.AwardedAt });
    }

    [HttpGet("/_h/badges/v1/users/{userId:long}/badges/awarded-dates")]
    public async Task<object> AwardedDates(long userId, [FromQuery] string? badgeIds)
    {
        var ids = (badgeIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => long.TryParse(x, out var v) ? v : 0).Where(x => x > 0).Distinct().Take(100).ToList();
        var rows = await db.UserBadges.AsNoTracking().Where(u => u.UserId == userId && ids.Contains(u.BadgeId)).ToListAsync();
        return new { data = rows.Select(r => new { badgeId = r.BadgeId, awardedDate = r.AwardedAt }) };
    }

    
    [HttpDelete("/_h/badges/v1/user/badges/{badgeId:long}")]
    public async Task<object> Remove(long badgeId)
    {
        var me = HttpContext.RequireUser();
        if (await db.UserBadges.Where(u => u.UserId == me.Id && u.BadgeId == badgeId).ExecuteDeleteAsync() == 0) throw ApiException.NotFound("You don't have this badge.");
        return new { };
    }

    [HttpGet("/_h/thumbnails/v1/badges/icons")]
    public async Task<object> Icons([FromQuery] string? badgeIds)
    {
        var ids = (badgeIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => long.TryParse(x, out var v) ? v : 0).Where(x => x > 0).Distinct().Take(100).ToList();
        var icons = await db.Badges.AsNoTracking().Where(b => ids.Contains(b.Id)).ToDictionaryAsync(b => b.Id, b => b.IconImageAssetId);
        var data = new List<object>();
        foreach (var id in ids)
        {
            var url = icons.GetValueOrDefault(id) is { } a ? await render.ImageUrl(a) : null;
            data.Add(new { targetId = id, state = url is not null ? "Completed" : icons.ContainsKey(id) ? "Pending" : "Error", imageUrl = url, version = url is null ? null : "TN3" });
        }
        return new { data };
    }

    
    public static async Task<bool> AwardAsync(AppDb db, long userId, long badgeId)
    {
        var b = await db.Badges.FirstOrDefaultAsync(x => x.Id == badgeId) ?? throw new InvalidOperationException("Unknown badge.");
        if (!b.IsEnabled || await db.UserBadges.AnyAsync(u => u.UserId == userId && u.BadgeId == badgeId)) return false;
        db.UserBadges.Add(new UserBadge { UserId = userId, BadgeId = badgeId }); await db.SaveChangesAsync(); return true;
    }
}
