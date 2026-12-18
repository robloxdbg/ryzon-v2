using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site.AdminPanel;

// Users module: list (search/filter/sort/page) and the user detail page.
// Who sees what: the list and profile basics need account_integrity, moderators or economy. Money (Robux, donations, transactions)
// needs economy or account_integrity; moderation history moderators or account_integrity; personal data (email, IPs, devices,
// security events) account_integrity only. admins always pass. Never returned: PasswordHash, session tokens/CSRF, TOTP, raw Settings.
public partial class AdminPanelController
{
    public static readonly string[] UserRoles = ["account_integrity", "moderators", "economy"];
    static readonly string[] MoneyRoles = ["economy", "account_integrity"];
    static readonly string[] ModRoles = ["moderators", "account_integrity"];
    static readonly string[] PiiRoles = ["account_integrity"];

    public record UserRow(long Id, string Username, string DisplayName, long Robux, DateTime CreatedAt, DateTime? LastOnlineAt, bool IsAdmin,
        DateTime? LastJoinAt, DateTime? LastLoginAt, DateTime? LastMessageAt, long DonatedCents, int? ActiveModeration);

    // Per-user facts, each an index lookup: experience_plays(UserId,LastPlayedAt), sessions(UserId,CreatedAt), security_events(UserId,CreatedAt),
    // system_messages(SenderId,CreatedAt), chat_messages(SenderUserId,CreatedAt), donations(UserId), moderation_actions(UserId).
    const string Decor = """
        (SELECT max(p."LastPlayedAt") FROM experience_plays p WHERE p."UserId" = u."Id") AS "LastJoinAt",
        GREATEST((SELECT max(s."CreatedAt") FROM sessions s WHERE s."UserId" = u."Id"),
                 (SELECT max(e."CreatedAt") FROM security_events e WHERE e."UserId" = u."Id" AND e."Kind" = 'login')) AS "LastLoginAt",
        GREATEST((SELECT max(m."CreatedAt") FROM system_messages m WHERE m."SenderId" = u."Id"),
                 (SELECT max(c."CreatedAt") FROM chat_messages c WHERE c."SenderUserId" = u."Id")) AS "LastMessageAt",
        COALESCE((SELECT sum(d."AmountCents") FROM donations d WHERE d."UserId" = u."Id" AND d."Status" = 0 AND d."Currency" = 'USD'), 0)::bigint AS "DonatedCents",
        (SELECT max(ma."Kind") FROM moderation_actions ma WHERE ma."UserId" = u."Id" AND ma."Kind" > 0 AND (ma."EndsAt" IS NULL OR ma."EndsAt" > now()))::int AS "ActiveModeration"
        """;

    static readonly Dictionary<string, (string Col, bool OnUsers)> Sorts = new()
    {
        ["id"] = ("\"Id\"", true), ["username"] = ("lower(\"Username\")", true), ["created"] = ("\"CreatedAt\"", true), ["robux"] = ("\"Robux\"", true),
        ["lastActive"] = ("\"LastOnlineAt\"", true), ["lastJoin"] = ("\"LastJoinAt\"", false), ["lastLogin"] = ("\"LastLoginAt\"", false),
        ["lastMessage"] = ("\"LastMessageAt\"", false), ["donations"] = ("\"DonatedCents\"", false),
    };

    // GET /__admin/api/panel/users?q=&status=any|clean|warned|banned|terminated&staff=any|staff|nonstaff&donor=any|donor&sort=<Sorts>&dir=asc|desc&offset=&limit=
    [HttpGet("/__admin/api/panel/users")]
    public async Task<object> Users([FromQuery] string? q, [FromQuery] string? status, [FromQuery] string? staff, [FromQuery] string? donor,
        [FromQuery] string? sort, [FromQuery] string? dir, [FromQuery] int offset = 0, [FromQuery] int limit = 50)
    {
        var me = await Staff(UserRoles);
        var money = StaffGate.Allowed(StaffGate.RolesOf(me), MoneyRoles);
        limit = Math.Clamp(limit, 1, 100); offset = Math.Clamp(offset, 0, 100_000);
        var (col, onUsers) = Sorts.GetValueOrDefault(sort ?? "", Sorts["id"]);
        if (!money && (sort is "robux" or "donations")) (col, onUsers) = Sorts["id"];
        var order = $"{col} {(dir == "asc" ? "ASC" : "DESC")} NULLS LAST, \"Id\" {(dir == "asc" ? "ASC" : "DESC")}";

        var where = new List<string> { "TRUE" }; var ps = new List<NpgsqlParameter>();
        q = (q ?? "").Trim();
        if (q.Length > 0)
        {
            var like = q.ToLowerInvariant().Replace("\\", "").Replace("%", "\\%").Replace("_", "\\_") + "%";
            ps.Add(new("like", like)); ps.Add(new("qid", long.TryParse(q.TrimStart('#'), out var qid) ? qid : 0));
            where.Add("(\"Id\" = @qid OR lower(\"Username\") LIKE @like OR lower(\"DisplayName\") LIKE @like)");
        }
        const string active = "ma.\"UserId\" = u.\"Id\" AND (ma.\"EndsAt\" IS NULL OR ma.\"EndsAt\" > now())";
        switch (status)
        {
            case "banned": where.Add($"EXISTS (SELECT 1 FROM moderation_actions ma WHERE {active} AND ma.\"Kind\" = 1) AND NOT EXISTS (SELECT 1 FROM moderation_actions ma WHERE {active} AND ma.\"Kind\" = 2)"); break;
            case "terminated": where.Add($"EXISTS (SELECT 1 FROM moderation_actions ma WHERE {active} AND ma.\"Kind\" = 2)"); break;
            case "active": where.Add($"EXISTS (SELECT 1 FROM moderation_actions ma WHERE {active} AND ma.\"Kind\" > 0)"); break;
            case "warned": where.Add("EXISTS (SELECT 1 FROM moderation_actions ma WHERE ma.\"UserId\" = u.\"Id\" AND ma.\"Kind\" = 0)"); break;
            case "clean": where.Add("NOT EXISTS (SELECT 1 FROM moderation_actions ma WHERE ma.\"UserId\" = u.\"Id\")"); break;
        }
        if (staff == "staff") where.Add("\"IsAdmin\""); else if (staff == "nonstaff") where.Add("NOT \"IsAdmin\"");
        if (donor == "donor" && money) where.Add("EXISTS (SELECT 1 FROM donations d WHERE d.\"UserId\" = u.\"Id\" AND d.\"Status\" = 0)");
        ps.Add(new("lim", limit + 1)); ps.Add(new("off", offset));
        var w = string.Join(" AND ", where);
        // Sorting by a users column pages users first (index on that column) and decorates only the page;
        // sorting by a derived fact has to decorate every matching user first.
        // shortcut: derived-fact sorts are O(matching users) index lookups; fine for tens of thousands, add summary columns if it grows past that.
        var sql = onUsers
            ? $"""SELECT u."Id", u."Username", u."DisplayName", u."Robux", u."CreatedAt", u."LastOnlineAt", u."IsAdmin", {Decor} FROM (SELECT u."Id", u."Username", u."DisplayName", u."Robux", u."CreatedAt", u."LastOnlineAt", u."IsAdmin" FROM users u WHERE {w} ORDER BY {order} LIMIT @lim OFFSET @off) u ORDER BY {order.Replace("lower(\"Username\")", "lower(u.\"Username\")")}"""
            : $"""SELECT * FROM (SELECT u."Id", u."Username", u."DisplayName", u."Robux", u."CreatedAt", u."LastOnlineAt", u."IsAdmin", {Decor} FROM users u WHERE {w}) x ORDER BY {order} LIMIT @lim OFFSET @off""";
        var rows = await db.Database.SqlQueryRaw<UserRow>(sql, ps.Cast<object>().ToArray()).ToListAsync();
        return new
        {
            data = rows.Take(limit).Select(r => new
            {
                id = r.Id, username = r.Username, displayName = r.DisplayName, created = r.CreatedAt, lastActive = r.LastOnlineAt, staff = r.IsAdmin,
                lastJoin = r.LastJoinAt, lastLogin = r.LastLoginAt, lastMessage = r.LastMessageAt,
                robux = money ? r.Robux : (long?)null, donatedCents = money ? r.DonatedCents : (long?)null,
                status = r.ActiveModeration switch { 2 => "terminated", 1 => "banned", _ => "ok" },
            }),
            offset, limit, hasMore = rows.Count > limit, money,
        };
    }

    record Pfp(long Id, string Kind, string Status, DateTime CreatedAt);
    record Owned(string Username, DateTime CreatedAt);
    record DonationRow(long Id, long AmountCents, string Currency, string Provider, short Status, string Note, long? RecordedBy, DateTime CreatedAt);
    record SessionRow(DateTime CreatedAt, DateTime ExpiresAt, DateTime? LastSeenAt, string? Ip, string? UserAgent, DateTime? TwoStepAt);
    record DeviceRow(long Id, string Label, string? Ip, DateTime CreatedAt, DateTime ExpiresAt, DateTime? LastUsedAt, DateTime? RevokedAt);

    // A section that reads another feature's table: if that table isn't there yet, the section says so instead of failing the page.
    async Task<object?> Section(Func<Task<object?>> read)
    {
        try { return await read(); }
        catch (PostgresException e) when (e.SqlState is "42P01" or "42703") { return new { unavailable = true }; } // undefined table / column
    }

    [HttpGet("/__admin/api/panel/users/{id:long}")]
    public async Task<object> UserDetail(long id)
    {
        var me = await Staff(UserRoles);
        var have = StaffGate.RolesOf(me);
        bool money = StaffGate.Allowed(have, MoneyRoles), mod = StaffGate.Allowed(have, ModRoles), pii = StaffGate.Allowed(have, PiiRoles);
        var u = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) ?? throw ApiException.NotFound("No such user.");
        var r = (await db.Database.SqlQueryRaw<UserRow>($"""SELECT u."Id", u."Username", u."DisplayName", u."Robux", u."CreatedAt", u."LastOnlineAt", u."IsAdmin", {Decor} FROM users u WHERE u."Id" = @id""", new NpgsqlParameter("id", id)).ToListAsync())[0];
        var now = DateTime.UtcNow;

        var stats = new
        {
            friends = await db.Friendships.CountAsync(f => f.UserA == id || f.UserB == id),
            followers = await db.Follows.CountAsync(f => f.FolloweeId == id),
            groups = await db.GroupMembers.CountAsync(g => g.UserId == id),
            items = await db.UserAssets.CountAsync(a => a.UserId == id),
            experiences = await db.Experiences.CountAsync(e => e.CreatorType == CreatorType.User && e.CreatorTargetId == id),
            gamesPlayed = await db.ExperiencePlays.CountAsync(p => p.UserId == id),
            secondsPlayed = await db.ExperiencePlays.Where(p => p.UserId == id).SumAsync(p => (long?)p.SecondsPlayed) ?? 0,
        };
        var moderation = mod ? await db.ModerationActions.AsNoTracking().Where(m => m.UserId == id).OrderByDescending(m => m.Id).Take(50)
            .Select(m => new { m.Id, kind = m.Kind.ToString(), m.Reason, m.Note, m.OffensiveItem, m.CreatedAt, m.EndsAt, active = m.Kind != ModerationKind.Warning && (m.EndsAt == null || m.EndsAt > now), m.Acknowledged }).ToListAsync() : null;
        var staffActions = mod || pii ? await db.AdminAudit.AsNoTracking().Where(a => a.TargetType == "User" && a.TargetId == id).OrderByDescending(a => a.Id).Take(30)
            .Select(a => new { a.Id, a.AdminUserId, a.Action, Details = IpDisplay.MaskText(a.Details), a.CreatedAt }).ToListAsync() : null;
        var transactions = money ? await db.Transactions.AsNoTracking().Where(t => t.UserId == id).OrderByDescending(t => t.Id).Take(25)
            .Select(t => new { t.Id, kind = t.Kind.ToString(), t.Description, t.Amount, t.CounterpartyUserId, t.CounterpartyGroupId, t.CreatedAt }).ToListAsync() : null;
        var premium = await db.PremiumMemberships.AsNoTracking().Where(p => p.UserId == id).Select(p => new { p.Tier, p.StartedAt, p.ExpiresAt, p.RenewalEnabled }).FirstOrDefaultAsync();

        return new
        {
            profile = new
            {
                id = u.Id, username = u.Username, displayName = u.DisplayName, created = u.CreatedAt, lastActive = u.LastOnlineAt, about = u.About, statusText = u.Status,
                verified = u.HasVerifiedBadge, under13 = u.IsUnder13, staff = u.IsAdmin, roles = u.IsAdmin ? StaffGate.RolesOf(u) : [],
                inventoryPublic = u.InventoryPublic, primaryGroupId = u.PrimaryGroupId, premium,
                email = pii ? u.Email : null, emailVerified = pii ? await Section(async () => await db.Database.SqlQuery<DateTime?>($"""SELECT "EmailVerifiedAt" AS "Value" FROM users WHERE "Id" = {id}""").SingleAsync()) : null,
                birthdate = pii ? u.Birthdate.ToString("yyyy-MM-dd") : null,
            },
            facts = new { lastJoin = r.LastJoinAt, lastLogin = r.LastLoginAt, lastMessage = r.LastMessageAt, status = r.ActiveModeration switch { 2 => "terminated", 1 => "banned", _ => "ok" } },
            stats,
            money = money ? new { robux = u.Robux, donatedCents = r.DonatedCents, perks = DonorPerks.For(r.DonatedCents) } : null,
            donations = money ? await Section(async () => await db.Database.SqlQuery<DonationRow>($"""
                SELECT "Id", "AmountCents", "Currency", "Provider", "Status", "Note", "RecordedBy", "CreatedAt" FROM donations WHERE "UserId" = {id} ORDER BY "Id" DESC LIMIT 50
                """).ToListAsync()) : null,
            transactions,
            moderation, staffActions,
            usernames = new
            {
                owned = await Section(async () => await db.Database.SqlQuery<Owned>($"""SELECT "Username"::text AS "Username", "ClaimedAt" AS "CreatedAt" FROM owned_usernames WHERE "UserId" = {id} ORDER BY "ClaimedAt" """).ToListAsync()),
                history = await db.UsernameHistory.AsNoTracking().Where(h => h.UserId == id).OrderByDescending(h => h.ChangedAt).Take(30).Select(h => new { h.Username, h.ChangedAt }).ToListAsync(),
            },
            pfp = await Section(async () => await db.Database.SqlQuery<Pfp>($"""SELECT "Id", "Kind", "Status", "CreatedAt" FROM profile_pictures WHERE "UserId" = {id} ORDER BY "CreatedAt" DESC LIMIT 12""").ToListAsync()),
            security = pii ? await Section(async () => new
            {
                totp = await Rbx.Api.Site.Security.SecurityStore.TotpEnabledAsync(db, id),
                sessions = (await db.Database.SqlQuery<SessionRow>($"""SELECT "CreatedAt", "ExpiresAt", "LastSeenAt", "Ip", "UserAgent", "TwoStepAt" FROM sessions WHERE "UserId" = {id} AND "ExpiresAt" > now() ORDER BY "CreatedAt" DESC LIMIT 20""").ToListAsync()).Select(s => s with { Ip = IpDisplay.Mask(s.Ip) }),
                devices = (await db.Database.SqlQuery<DeviceRow>($"""SELECT "Id", "Label", "Ip", "CreatedAt", "ExpiresAt", "LastUsedAt", "RevokedAt" FROM trusted_devices WHERE "UserId" = {id} ORDER BY "Id" DESC LIMIT 20""").ToListAsync()).Select(d => d with { Ip = IpDisplay.Mask(d.Ip) }),
                events = (await Rbx.Api.Site.Security.SecurityStore.EventsAsync(db, id, 50)).Select(e => new { e.Id, e.Kind, Ip = IpDisplay.Mask(e.Ip), device = Rbx.Api.Site.Security.SecurityStore.Label(e.UserAgent), Details = IpDisplay.MaskText(e.Details), e.CreatedAt }),
            }) : null,
            access = new { money, moderation = mod, personal = pii },
        };
    }
}
