using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site.AdminPanel;

// Lookups module (Site/admin/modules/lookups.js): read-only cross-references staff ask for — Discord id <-> user, redeem codes and
// their redemptions, every copy of an item, a user's Robux ledger / inventory / trades, and shared (masked) IPs.
// Roles follow AdminPanelUsers.cs: money needs economy/account_integrity, IPs account_integrity; codes are economy (as in the Toolbox).
// Never returned: password hashes, tokens, TOTP, raw Settings, raw IPs (IpDisplay.Mask only).
public partial class AdminPanelController
{
    static readonly string[] LookupUserRoles = ["account_integrity", "moderators", "economy", "marketplace"];
    static readonly string[] CodeRoles = ["economy"];
    static readonly string[] ItemRoles = ["economy", "marketplace", "account_integrity", "moderators"];

    static (int Off, int Lim) Page(int offset, int limit) => (Math.Clamp(offset, 0, 1_000_000), Math.Clamp(limit, 1, 100));

    // A user by id ("42", "#42") or exact username.
    async Task<long> LkUser(string? q)
    {
        q = (q ?? "").Trim().TrimStart('#', '@');
        if (q.Length == 0) throw ApiException.BadRequest(1, "Enter a user id or username.");
        var id = long.TryParse(q, out var n) ? n : 0;
        var lower = q.ToLowerInvariant();
        return await db.Users.AsNoTracking().Where(u => u.Id == id || u.Username.ToLower() == lower).OrderBy(u => u.Id == id ? 0 : 1).Select(u => (long?)u.Id).FirstOrDefaultAsync()
            ?? throw ApiException.NotFound("No such user.");
    }

    // Item pictures, rewritten for the admin host (it routes every path to /__admin). A missing picture never fails the lookup.
    async Task<Dictionary<long, string?>> LkThumbs(IEnumerable<long> ids)
    {
        var list = ids.Distinct().Take(100).ToList();
        var render = HttpContext.RequestServices.GetRequiredService<AvatarRender>();
        var items = await db.CatalogItems.AsNoTracking().Where(i => list.Contains(i.Id)).ToListAsync();
        var host = Request.Host.Value ?? ""; if (host.StartsWith("admin.", StringComparison.OrdinalIgnoreCase)) host = host[6..];
        var outp = new Dictionary<long, string?>();
        foreach (var i in items)
        {
            string? url = null;
            try { url = await render.Item2dUrl(i, 150); } catch { }
            outp[i.Id] = url is not null && url.StartsWith('/') && !url.StartsWith("//") ? "//" + host + url : url;
        }
        return outp;
    }

    // ---- Discord ----
    record LkDiscord(long UserId, string Username, string DisplayName, bool IsAdmin, string? Settings, string? DiscordId, string? ProfileDiscordId,
        string? DiscordUsername, string? DiscordDisplayName, DateTime? ProfileUpdatedAt, bool? DiscordMember, bool? DiscordBooster, DateTime? DiscordVerifiedAt,
        DateTime? BoostingSince, int? BoostCount, DateTime? PaidThrough, long? DonorCents, DateTime? DonorUpdatedAt);

    // GET /__admin/api/panel/lookups/discord?q=<discord id | discord username | ryzon id | ryzon username>
    [HttpGet("/__admin/api/panel/lookups/discord")]
    public async Task<object> LookupDiscord([FromQuery] string? q)
    {
        var me = await Staff(LookupUserRoles);
        var money = StaffGate.Allowed(StaffGate.RolesOf(me), MoneyRoles);
        q = (q ?? "").Trim().TrimStart('#', '@');
        if (q.Length == 0) throw ApiException.BadRequest(1, "Enter a Discord id, Discord username, user id or username.");
        var id = long.TryParse(q, out var n) ? n : 0; var lower = q.ToLowerInvariant();
        var rows = await db.Database.SqlQuery<LkDiscord>($"""
            SELECT u."Id" AS "UserId", u."Username", u."DisplayName", u."IsAdmin", u."Settings", ea."DiscordId", dp."DiscordId" AS "ProfileDiscordId",
                   dp."Username" AS "DiscordUsername", dp."DisplayName" AS "DiscordDisplayName", dp."UpdatedAt" AS "ProfileUpdatedAt",
                   ea."DiscordMember", ea."DiscordBooster", ea."DiscordVerifiedAt", b."BoostingSince", b."BoostCount", b."PaidThrough",
                   dc."Cents" AS "DonorCents", dc."UpdatedAt" AS "DonorUpdatedAt"
            FROM users u
            LEFT JOIN economy_accounts ea ON ea."UserId" = u."Id"
            LEFT JOIN discord_profiles dp ON dp."UserId" = u."Id"
            LEFT JOIN discord_boost_rewards b ON b."UserId" = u."Id"
            LEFT JOIN discord_donor_cents dc ON dc."UserId" = u."Id"
            WHERE ea."DiscordId" = {q} OR dp."DiscordId" = {q} OR lower(dp."Username") = {lower} OR u."Id" = {id} OR lower(u."Username") = {lower}
            ORDER BY u."Id" LIMIT 20
            """).ToListAsync();
        return new
        {
            data = rows.Select(r =>
            {
                JsonObject? s = null; try { s = JsonNode.Parse(string.IsNullOrWhiteSpace(r.Settings) ? "{}" : r.Settings) as JsonObject; } catch { }
                var u = new User { IsAdmin = r.IsAdmin, Settings = r.Settings ?? "" };
                return new
                {
                    userId = r.UserId, username = r.Username, displayName = r.DisplayName,
                    matchedBy = r.DiscordId == q || r.ProfileDiscordId == q ? "discord id" : r.DiscordUsername?.ToLowerInvariant() == lower ? "discord username" : "ryzon account",
                    discordId = r.DiscordId ?? r.ProfileDiscordId, discordUsername = r.DiscordUsername, discordDisplayName = r.DiscordDisplayName, profileUpdatedAt = r.ProfileUpdatedAt,
                    member = r.DiscordMember ?? false, booster = r.DiscordBooster ?? false, verifiedAt = r.DiscordVerifiedAt,
                    boost = r.PaidThrough is null ? null : new { since = r.BoostingSince, count = r.BoostCount, paidThrough = r.PaidThrough },
                    donorTier = r.DonorCents is { } c ? Donors.TierName(c) : null, donorCents = money ? r.DonorCents : null, donorUpdatedAt = r.DonorUpdatedAt,
                    staff = r.IsAdmin, roles = r.IsAdmin ? StaffGate.RolesOf(u) : [], adminViaDiscord = s?["adminViaDiscord"]?.GetValue<bool>() == true,
                };
            }),
            money,
        };
    }

    // ---- Redeem codes ----
    record LkCode(long Id, string Code, long Robux, long? CatalogItemId, string? ItemName, int MaxUses, int Uses, DateTime? ExpiresAt, string Note,
        long CreatedBy, DateTime CreatedAt, string? Requirement, DateTime? RedeemedAt);

    static object CodeOut(LkCode c, Dictionary<long, string?> thumbs) => new
    {
        id = c.Id, code = c.Code, robux = c.Robux, itemId = c.CatalogItemId, itemName = c.ItemName, thumbnail = c.CatalogItemId is { } i ? thumbs.GetValueOrDefault(i) : null,
        uses = c.Uses, maxUses = c.MaxUses, expiresAt = c.ExpiresAt, expired = c.ExpiresAt < DateTime.UtcNow, note = c.Note, createdBy = c.CreatedBy, createdAt = c.CreatedAt,
        requirement = RedeemController.Label(c.Requirement), redeemedAt = c.RedeemedAt,
    };

    // GET /__admin/api/panel/lookups/codes?q=<code or note text>&user=<id|username: codes that user redeemed>&offset=&limit=
    [HttpGet("/__admin/api/panel/lookups/codes")]
    public async Task<object> LookupCodes([FromQuery] string? q, [FromQuery] string? user, [FromQuery] int offset = 0, [FromQuery] int limit = 50)
    {
        await Staff(CodeRoles);
        var (off, lim) = Page(offset, limit);
        long? uid = string.IsNullOrWhiteSpace(user) ? null : await LkUser(user);
        var text = (q ?? "").Trim();
        var norm = RedeemController.Normalize(text);
        var like = "%" + text.ToLowerInvariant().Replace("\\", "").Replace("%", "\\%").Replace("_", "\\_") + "%";
        var normLike = "%" + norm + "%";
        var rows = await db.Database.SqlQuery<LkCode>($"""
            SELECT c."Id", c."Code", c."Robux", c."CatalogItemId", i."Name" AS "ItemName", c."MaxUses", c."Uses", c."ExpiresAt", c."Note", c."CreatedBy", c."CreatedAt", c."Requirement",
                   cu."At" AS "RedeemedAt"
            FROM redeem_codes c LEFT JOIN catalog_items i ON i."Id" = c."CatalogItemId"
            LEFT JOIN redeem_code_uses cu ON cu."CodeId" = c."Id" AND cu."UserId" = {uid}
            WHERE ({text} = '' OR c."Code" LIKE {normLike} OR lower(c."Note") LIKE {like}) AND ({uid}::bigint IS NULL OR cu."UserId" IS NOT NULL)
            ORDER BY COALESCE(cu."At", c."CreatedAt") DESC, c."Id" DESC LIMIT {lim + 1} OFFSET {off}
            """).ToListAsync();
        var page = rows.Take(lim).ToList();
        var thumbs = await LkThumbs(page.Where(c => c.CatalogItemId != null).Select(c => c.CatalogItemId!.Value));
        return new { data = page.Select(c => CodeOut(c, thumbs)), offset = off, limit = lim, hasMore = rows.Count > lim, userId = uid };
    }

    record LkUse(long UserId, DateTime At, int? Serial);

    // GET /__admin/api/panel/lookups/codes/{id}?offset=&limit= : the code and every redemption (who, when, what was granted).
    [HttpGet("/__admin/api/panel/lookups/codes/{id:long}")]
    public async Task<object> LookupCode(long id, [FromQuery] int offset = 0, [FromQuery] int limit = 100)
    {
        await Staff(CodeRoles);
        var (off, lim) = Page(offset, limit);
        var c = (await db.Database.SqlQuery<LkCode>($"""
            SELECT c."Id", c."Code", c."Robux", c."CatalogItemId", i."Name" AS "ItemName", c."MaxUses", c."Uses", c."ExpiresAt", c."Note", c."CreatedBy", c."CreatedAt", c."Requirement",
                   NULL::timestamptz AS "RedeemedAt"
            FROM redeem_codes c LEFT JOIN catalog_items i ON i."Id" = c."CatalogItemId" WHERE c."Id" = {id}
            """).ToListAsync()).FirstOrDefault() ?? throw ApiException.NotFound("No such code.");
        // The granted copy is the Grant-acquired copy of the code's item made in the same transaction as the use row.
        var uses = await db.Database.SqlQuery<LkUse>($"""
            SELECT cu."UserId", cu."At",
                   (SELECT a."SerialNumber" FROM user_assets a WHERE a."CatalogItemId" = {c.CatalogItemId} AND a."UserId" = cu."UserId" AND a."Acquisition" = 3
                    ORDER BY abs(extract(epoch FROM a."AcquiredAt" - cu."At")) LIMIT 1) AS "Serial"
            FROM redeem_code_uses cu WHERE cu."CodeId" = {id} ORDER BY cu."At" DESC LIMIT {lim + 1} OFFSET {off}
            """).ToListAsync();
        var thumbs = await LkThumbs(c.CatalogItemId is { } ci ? [ci] : []);
        return new
        {
            code = CodeOut(c, thumbs),
            data = uses.Take(lim).Select(u => new { userId = u.UserId, at = u.At, robux = c.Robux, itemId = c.CatalogItemId, itemName = c.ItemName, serial = u.Serial }),
            offset = off, limit = lim, hasMore = uses.Count > lim,
        };
    }

    // ---- Item owners ----
    record LkCopy(long Id, long UserId, int? SerialNumber, int Acquisition, long PricePaid, DateTime AcquiredAt, bool Collectible, long? ResalePrice, long? LastTradeId, long? FormerUserId, long? TermedBy, DateTime? TermedAt);

    // GET /__admin/api/panel/lookups/item/{id}?offset=&limit= : every copy of a catalog item.
    [HttpGet("/__admin/api/panel/lookups/item/{id:long}")]
    public async Task<object> LookupItem(long id, [FromQuery] int offset = 0, [FromQuery] int limit = 100)
    {
        await Staff(ItemRoles);
        var (off, lim) = Page(offset, limit);
        var item = await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id) ?? throw ApiException.NotFound("No such item.");
        var copies = await db.Database.SqlQuery<LkCopy>($"""
            SELECT a."Id", a."UserId", a."SerialNumber", a."Acquisition", a."PricePaid", a."AcquiredAt", a."Collectible", a."ResalePrice",
                   (SELECT max(t."Id") FROM trade_items ti JOIN trades t ON t."Id" = ti."TradeId" AND t."Status" = 1 WHERE ti."UserAssetId" = a."Id") AS "LastTradeId",
                   x."FormerUserId", x."TermedBy", x."TermedAt"
            FROM user_assets a LEFT JOIN termed_copies x ON x."UserAssetId" = a."Id" AND a."UserId" = {TermedCopies.HolderId}
            WHERE a."CatalogItemId" = {id} ORDER BY a."SerialNumber" NULLS LAST, a."Id" LIMIT {lim + 1} OFFSET {off}
            """).ToListAsync();
        var total = await db.UserAssets.CountAsync(a => a.CatalogItemId == id);
        var termed = await db.UserAssets.CountAsync(a => a.CatalogItemId == id && a.UserId == TermedCopies.HolderId);
        var owners = await db.UserAssets.Where(a => a.CatalogItemId == id && a.UserId != TermedCopies.HolderId).Select(a => a.UserId).Distinct().CountAsync();
        var onSale = await db.UserAssets.CountAsync(a => a.CatalogItemId == id && a.ResalePrice != null);
        var thumbs = await LkThumbs([id]);
        return new
        {
            item = new { id = item.Id, name = item.Name, limited = item.Limited.ToString(), totalQuantity = item.TotalQuantity, remaining = item.RemainingQuantity, thumbnail = thumbs.GetValueOrDefault(id) },
            totals = new { copies = total, owners, onSale, termed },
            data = copies.Take(lim).Select(a => new
            {
                id = a.Id, userId = a.UserId, serial = a.SerialNumber, acquisition = ((AcquisitionKind)a.Acquisition).ToString(), lastTradeId = a.LastTradeId,
                pricePaid = a.PricePaid, acquiredAt = a.AcquiredAt, collectible = a.Collectible, resalePrice = a.ResalePrice,
                termed = a.UserId == TermedCopies.HolderId, formerUserId = a.FormerUserId, termedBy = a.TermedBy, termedAt = a.TermedAt,
            }),
            offset = off, limit = lim, hasMore = copies.Count > lim,
        };
    }

    // ---- A user's Robux ledger ----
    record LkTotals(long Count, long In, long Out);

    // GET /__admin/api/panel/lookups/transactions?user=&offset=&limit=
    [HttpGet("/__admin/api/panel/lookups/transactions")]
    public async Task<object> LookupTransactions([FromQuery] string? user, [FromQuery] int offset = 0, [FromQuery] int limit = 50)
    {
        await Staff(MoneyRoles);
        var (off, lim) = Page(offset, limit);
        var uid = await LkUser(user);
        var rows = await db.Transactions.AsNoTracking().Where(t => t.UserId == uid).OrderByDescending(t => t.Id).Skip(off).Take(lim + 1)
            .Select(t => new { id = t.Id, kind = t.Kind.ToString(), description = t.Description, amount = t.Amount, counterpartyUserId = t.CounterpartyUserId, counterpartyGroupId = t.CounterpartyGroupId, createdAt = t.CreatedAt })
            .ToListAsync();
        var tot = await db.Database.SqlQuery<LkTotals>($"""
            SELECT count(*) AS "Count", COALESCE(sum("Amount") FILTER (WHERE "Amount" > 0), 0)::bigint AS "In", COALESCE(-sum("Amount") FILTER (WHERE "Amount" < 0), 0)::bigint AS "Out"
            FROM transactions WHERE "UserId" = {uid}
            """).SingleAsync();
        var robux = await db.Users.Where(u => u.Id == uid).Select(u => u.Robux).SingleAsync();
        return new { userId = uid, robux, totals = new { count = tot.Count, received = tot.In, sent = tot.Out, net = tot.In - tot.Out }, data = rows.Take(lim), offset = off, limit = lim, hasMore = rows.Count > lim };
    }

    // ---- A user's inventory ----
    // GET /__admin/api/panel/lookups/inventory?user=&offset=&limit=
    [HttpGet("/__admin/api/panel/lookups/inventory")]
    public async Task<object> LookupInventory([FromQuery] string? user, [FromQuery] int offset = 0, [FromQuery] int limit = 60)
    {
        var me = await Staff(ItemRoles);
        var money = StaffGate.Allowed(StaffGate.RolesOf(me), [.. MoneyRoles, "marketplace"]);
        var (off, lim) = Page(offset, limit);
        var uid = await LkUser(user);
        var rows = await db.UserAssets.AsNoTracking().Where(a => a.UserId == uid).OrderByDescending(a => a.Id).Skip(off).Take(lim + 1)
            .Select(a => new { a.Id, a.CatalogItemId, name = a.Item.Name, a.SerialNumber, a.Acquisition, a.PricePaid, a.AcquiredAt, a.Collectible, a.ResalePrice }).ToListAsync();
        var page = rows.Take(lim).ToList();
        var thumbs = await LkThumbs(page.Select(a => a.CatalogItemId));
        return new
        {
            userId = uid, total = await db.UserAssets.CountAsync(a => a.UserId == uid),
            data = page.Select(a => new
            {
                id = a.Id, itemId = a.CatalogItemId, a.name, thumbnail = thumbs.GetValueOrDefault(a.CatalogItemId), serial = a.SerialNumber, acquisition = a.Acquisition.ToString(),
                pricePaid = money ? a.PricePaid : (long?)null, acquiredAt = a.AcquiredAt, collectible = a.Collectible, resalePrice = a.ResalePrice,
            }),
            offset = off, limit = lim, hasMore = rows.Count > lim,
        };
    }

    // ---- Trades ----
    record LkTradeItem(long TradeId, bool IsSenderSide, long CatalogItemId, string Name, int? SerialNumber);

    // GET /__admin/api/panel/lookups/trades?user=&other=&offset=&limit= : a user's trades, or only those between two users.
    [HttpGet("/__admin/api/panel/lookups/trades")]
    public async Task<object> LookupTrades([FromQuery] string? user, [FromQuery] string? other, [FromQuery] int offset = 0, [FromQuery] int limit = 50)
    {
        await Staff(ItemRoles);
        var (off, lim) = Page(offset, limit);
        var uid = await LkUser(user);
        long? oid = string.IsNullOrWhiteSpace(other) ? null : await LkUser(other);
        var q = db.Trades.AsNoTracking().Where(t => t.SenderId == uid || t.RecipientId == uid);
        if (oid is { } o) q = q.Where(t => t.SenderId == o || t.RecipientId == o);
        var rows = await q.OrderByDescending(t => t.Id).Skip(off).Take(lim + 1).ToListAsync();
        var ids = rows.Select(t => t.Id).ToArray();
        var items = await db.Database.SqlQuery<LkTradeItem>($"""
            SELECT ti."TradeId", ti."IsSenderSide", a."CatalogItemId", i."Name", a."SerialNumber"
            FROM trade_items ti JOIN user_assets a ON a."Id" = ti."UserAssetId" JOIN catalog_items i ON i."Id" = a."CatalogItemId" WHERE ti."TradeId" = ANY({ids})
            """).ToListAsync();
        object Side(long tradeId, bool sender) => items.Where(x => x.TradeId == tradeId && x.IsSenderSide == sender).Select(x => new { itemId = x.CatalogItemId, name = x.Name, serial = x.SerialNumber });
        return new
        {
            userId = uid, otherId = oid,
            data = rows.Take(lim).Select(t => new
            {
                id = t.Id, senderId = t.SenderId, recipientId = t.RecipientId, status = t.Status.ToString(), senderRobux = t.SenderRobux, recipientRobux = t.RecipientRobux,
                senderItems = Side(t.Id, true), recipientItems = Side(t.Id, false), createdAt = t.CreatedAt, updatedAt = t.UpdatedAt,
            }),
            offset = off, limit = lim, hasMore = rows.Count > lim,
        };
    }

    // ---- Masked IPs and accounts sharing them (account_integrity) ----
    record LkIp(string Ip, long Uses, DateTime First, DateTime Last);
    record LkAlt(long UserId, string Ip, DateTime Last);

    // GET /__admin/api/panel/lookups/ips?user= : IPs this user signed in from (masked) and other accounts seen on the same IPs.
    [HttpGet("/__admin/api/panel/lookups/ips")]
    public async Task<object> LookupIps([FromQuery] string? user)
    {
        await Staff(PiiRoles);
        var uid = await LkUser(user);
        // shortcut: sessions has no Ip index, so the shared-IP join scans sessions; fine at today's size, add an index on sessions("Ip") if it grows.
        const string seen = """
            SELECT "UserId", "Ip", "CreatedAt" FROM sessions WHERE "Ip" IS NOT NULL AND "Ip" <> ''
            UNION ALL SELECT "UserId", "Ip", "CreatedAt" FROM security_events WHERE "Kind" = 'login' AND "Ip" IS NOT NULL AND "Ip" <> ''
            """;
        var ips = await db.Database.SqlQueryRaw<LkIp>($"""
            SELECT "Ip", count(*) AS "Uses", min("CreatedAt") AS "First", max("CreatedAt") AS "Last" FROM ({seen}) s WHERE "UserId" = @uid GROUP BY "Ip" ORDER BY 4 DESC LIMIT 100
            """, new Npgsql.NpgsqlParameter("uid", uid)).ToListAsync();
        var mine = ips.Select(i => i.Ip).ToArray();
        var alts = await db.Database.SqlQueryRaw<LkAlt>($"""
            SELECT "UserId", "Ip", max("CreatedAt") AS "Last" FROM ({seen}) s WHERE "Ip" = ANY(@ips) AND "UserId" <> @uid GROUP BY "UserId", "Ip" ORDER BY 3 DESC LIMIT 200
            """, new Npgsql.NpgsqlParameter("ips", mine), new Npgsql.NpgsqlParameter("uid", uid)).ToListAsync();
        return new
        {
            userId = uid,
            ips = ips.Select(i => new { ip = IpDisplay.Mask(i.Ip), uses = i.Uses, first = i.First, last = i.Last }),
            shared = alts.GroupBy(a => a.UserId).Select(g => new { userId = g.Key, ips = g.Select(a => IpDisplay.Mask(a.Ip)).ToList(), last = g.Max(a => a.Last) }).OrderByDescending(x => x.ips.Count).ThenByDescending(x => x.last),
        };
    }
}
