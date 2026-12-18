using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site.AdminPanel;

// Read APIs behind the admin panel shell (Site/admin/admin.js): names for user chips, headshots, global search.
// Every endpoint goes through StaffGate; nothing here returns secrets (no password hashes, sessions, TOTP, raw Settings).
[ApiController]
public partial class AdminPanelController(AppDb db) : ControllerBase
{
    Task<User> Staff(params string[] roles) => StaffGate.RequireAsync(HttpContext, db, roles);

    static List<long> ParseIds(string? s, int max) => (s ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(x => long.TryParse(x, out var v) ? v : 0).Where(v => v > 0).Distinct().Take(max).ToList();

    // Public profile names only (what any visitor sees), for the shell's user chips.
    [HttpGet("/__admin/api/panel/names")]
    public async Task<object> Names([FromQuery] string? ids)
    {
        await Staff();
        var list = ParseIds(ids, 100);
        var rows = await db.Users.AsNoTracking().Where(u => list.Contains(u.Id)).Select(u => new { u.Id, u.Username, u.DisplayName }).ToListAsync();
        return new { data = rows.ToDictionary(u => u.Id.ToString(), u => new { username = u.Username, displayName = u.DisplayName }) };
    }

    [HttpGet("/__admin/api/panel/headshot/{id:long}")]
    public async Task<IActionResult> Headshot(long id, [FromServices] AvatarRender render)
    {
        await Staff();
        if (!await db.Users.AnyAsync(u => u.Id == id)) return NotFound();
        var url = await render.Avatar2dUrl(db, id, "AvatarHeadshot", 150);
        var f = url is null ? null : await render.File(url[(url.LastIndexOf('/') + 1)..]);
        if (f is null) return NotFound();
        Response.Headers.CacheControl = "private, max-age=300";
        return File(f.Value.Body, f.Value.Type);
    }

    public record DayCount(DateTime Day, long N);
    public record KindSum(int Kind, long N, long Volume);

    // Dashboard figures beyond GET /__admin/api/overview. Money figures only for economy/account_integrity.
    [HttpGet("/__admin/api/panel/overview")]
    public async Task<object> PanelOverview()
    {
        var me = await Staff();
        var money = StaffGate.Allowed(StaffGate.RolesOf(me), MoneyRoles);
        var now = DateTime.UtcNow; var day = now.AddDays(-1); var start = now.Date.AddDays(-13);
        var signups = await db.Database.SqlQuery<DayCount>($"""
            SELECT date_trunc('day', "CreatedAt" AT TIME ZONE 'UTC') AS "Day", count(*) AS "N" FROM users WHERE "CreatedAt" >= {start} GROUP BY 1 ORDER BY 1
            """).ToListAsync();
        return new
        {
            activeToday = await db.Users.CountAsync(u => u.LastOnlineAt >= day),
            playersToday = await db.ExperiencePlays.Where(p => p.LastPlayedAt >= day).Select(p => p.UserId).Distinct().CountAsync(),
            moderations24h = await db.ModerationActions.CountAsync(m => m.CreatedAt >= day),
            staffActions24h = await db.AdminAudit.CountAsync(a => a.CreatedAt >= day),
            signups = Enumerable.Range(0, 14).Select(i => start.AddDays(i)).Select(d => new { day = d, n = signups.FirstOrDefault(s => s.Day.Date == d)?.N ?? 0 }),
            robux24h = money ? (await db.Database.SqlQuery<KindSum>($"""
                SELECT "Kind", count(*) AS "N", COALESCE(sum(abs("Amount")), 0)::bigint AS "Volume" FROM transactions WHERE "CreatedAt" >= {day} AND "Amount" < 0 GROUP BY "Kind" ORDER BY 3 DESC
                """).ToListAsync()).Select(k => new { kind = ((TransactionKind)k.Kind).ToString(), count = k.N, volume = k.Volume }) : null,
            donations30d = money ? await Section(async () => await db.Database.SqlQuery<long>($"""
                SELECT COALESCE(sum("AmountCents"), 0)::bigint AS "Value" FROM donations WHERE "Status" = 0 AND "Currency" = 'USD' AND "CreatedAt" >= {now.AddDays(-30)}
                """).SingleAsync()) : null,
        };
    }
    // Top-bar search and item pictures: AdminSearch.cs.
}
