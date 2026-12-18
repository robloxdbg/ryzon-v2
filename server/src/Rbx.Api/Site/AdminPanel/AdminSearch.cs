using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site.AdminPanel;

// Top-bar search of the admin shell (Site/admin/admin.js) and the item picture helper behind api.thumb().
// Any staff may search; each group only appears for the departments whose page it opens, and money / email
// only for the roles that already see them on the Users page. No IPs are returned.
public partial class AdminPanelController
{
    public record DropHit(long Id, long CatalogItemId, short State, string Name);
    public record CodeHit(long Id, string Code, long Robux, long? CatalogItemId, int Uses, int MaxUses, DateTime? ExpiresAt);

    [HttpGet("/__admin/api/panel/search")]
    public async Task<object> Search([FromQuery] string? q)
    {
        var me = await Staff();
        var have = StaffGate.RolesOf(me);
        bool money = StaffGate.Allowed(have, MoneyRoles), pii = StaffGate.Allowed(have, PiiRoles);
        bool codesOk = StaffGate.Allowed(have, "economy"), dropsOk = StaffGate.Allowed(have, "marketplace", "account_integrity");
        q = (q ?? "").Trim();
        if (q.Length > 100) q = q[..100];
        if (q.Length == 0) return new { users = Array.Empty<object>(), items = Array.Empty<object>(), codes = Array.Empty<object>(), drops = Array.Empty<object>(), money, pii };
        var esc = q.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
        var like = esc + "%";
        long.TryParse(q.TrimStart('#'), out var id);

        // Discord: the linked id (economy_accounts / discord_profiles) or the Discord username. discord_profiles may not exist yet.
        var viaDiscord = new List<long>();
        if (q.Length >= 2)
        {
            try { viaDiscord.AddRange(await db.Database.SqlQuery<long>($"""SELECT "UserId" AS "Value" FROM economy_accounts WHERE "DiscordId" = {q} LIMIT 5""").ToListAsync()); }
            catch (PostgresException e) when (e.SqlState is "42P01" or "42703") { }
            try { viaDiscord.AddRange(await db.Database.SqlQuery<long>($"""SELECT "UserId" AS "Value" FROM discord_profiles WHERE "DiscordId" = {q} OR lower("Username") LIKE lower({like}) LIMIT 5""").ToListAsync()); }
            catch (PostgresException e) when (e.SqlState is "42P01" or "42703") { }
        }
        var byEmail = pii && q.Contains('@');
        var users = await db.Users.AsNoTracking()
            .Where(u => u.Id == id || viaDiscord.Contains(u.Id) || EF.Functions.ILike(u.Username, like, "\\") || EF.Functions.ILike(u.DisplayName, like, "\\") || (byEmail && u.Email != null && EF.Functions.ILike(u.Email, like, "\\")))
            .OrderBy(u => u.Id == id ? 0 : 1).ThenBy(u => u.Username.Length).ThenBy(u => u.Id).Take(8)
            .Select(u => new { u.Id, u.Username, u.DisplayName, u.Email, u.Robux }).ToListAsync();

        var items = await db.CatalogItems.AsNoTracking()
            .Where(i => i.Id == id || EF.Functions.ILike(i.Name, like, "\\"))
            .OrderBy(i => i.Id == id ? 0 : 1).ThenBy(i => i.Name.Length).ThenBy(i => i.Id).Take(6)
            .Select(i => new { id = i.Id, name = i.Name, price = i.PriceRobux, limited = i.Limited != LimitedKind.None }).ToListAsync();

        List<CodeHit> codes = [];
        if (codesOk)
            try { codes = await db.Database.SqlQuery<CodeHit>($"""SELECT "Id", "Code", "Robux", "CatalogItemId", "Uses", "MaxUses", "ExpiresAt" FROM redeem_codes WHERE "Code" ILIKE {like} ORDER BY length("Code"), "Id" DESC LIMIT 5""").ToListAsync(); }
            catch (PostgresException e) when (e.SqlState is "42P01" or "42703") { }

        List<DropHit> drops = [];
        if (dropsOk && id > 0)
            try { drops = await db.Database.SqlQuery<DropHit>($"""SELECT d."Id", d."CatalogItemId", d."State", i."Name" FROM drops d JOIN catalog_items i ON i."Id" = d."CatalogItemId" WHERE d."Id" = {id} OR d."CatalogItemId" = {id} ORDER BY d."Id" DESC LIMIT 5""").ToListAsync(); }
            catch (PostgresException e) when (e.SqlState is "42P01" or "42703") { }

        return new
        {
            users = users.Select(u => new
            {
                id = u.Id, username = u.Username, displayName = u.DisplayName,
                discord = viaDiscord.Contains(u.Id),
                email = pii ? u.Email : null,
                robux = money ? u.Robux : (long?)null,
            }),
            items,
            codes = codes.Select(c => new { id = c.Id, code = c.Code, robux = c.Robux, itemId = c.CatalogItemId, uses = c.Uses, maxUses = c.MaxUses, expiresAt = c.ExpiresAt }),
            drops = drops.Select(d => new { id = d.Id, itemId = d.CatalogItemId, name = d.Name, state = ((DropState)d.State).ToString() }),
            money, pii,
        };
    }

    // Item picture for api.thumb(): redirects to the rendered 150px picture on the main site's host (the admin host
    // rewrites every path to /__admin). 404 when the item has none, so the <img> falls back.
    [HttpGet("/__admin/api/panel/thumb/{id:long}")]
    public async Task<IActionResult> Thumb(long id, [FromServices] AvatarRender render)
    {
        await Staff();
        var item = await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id);
        if (item is null) return NotFound();
        var url = (await Stock.PicturesAsync(render, Request, [item]))[id];
        if (url is null) return NotFound();
        Response.Headers.CacheControl = "private, max-age=300";
        return Redirect(url.StartsWith("//") ? Request.Scheme + ":" + url : url);
    }
}
