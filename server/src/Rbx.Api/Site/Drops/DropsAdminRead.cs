using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site.DropsAdmin;

// Read APIs for the admin "Anti-Sniping" module (Site/admin/modules/anti-sniping.js). Every figure is computed from
// drops / drop_announcements (Site/Drops/Drops.cs) and the drop_* evidence tables (Site/Drops/DropTelemetry.cs); null = not recorded.
// Never returns KeyHash or drop_settings. Roles: marketplace or account_integrity (usernames, per-user evidence).
[ApiController]
public class DropsAdminReadController(AppDb db) : ControllerBase
{
    static readonly string[] Roles = ["marketplace", "account_integrity"];
    static readonly string[] StateNames = Enum.GetNames<DropState>();
    Task<User> Staff() => StaffGate.RequireAsync(HttpContext, db, Roles);

    static NpgsqlParameter P(string n, object? v, NpgsqlDbType t) => new(n, t) { Value = v ?? DBNull.Value };
    static DateTime? Utc(DateTime? d) => d is { } x ? DateTime.SpecifyKind(x.Kind == DateTimeKind.Local ? x.ToUniversalTime() : x, DateTimeKind.Utc) : null;
    static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    static double? Ms(DateTime? a, DateTime? b) => a is { } x && b is { } y ? (x - y).TotalMilliseconds : null;

    // First announcement per drop: the Discord message's own creation time when known, else when the server got it.
    const string Ann = """
        ann AS (SELECT DISTINCT ON ("DropId") "DropId", COALESCE("MessageCreatedAt", "ServerReceivedAt") AS "At" FROM drop_announcements ORDER BY "DropId", COALESCE("MessageCreatedAt", "ServerReceivedAt"))
        """;
    // First valid keyed-link open per (drop, user).
    const string Opened = """
        opened AS (SELECT "DropId", "UserId", min("At") AS "At" FROM drop_access_events WHERE "Kind" = 'open' AND "KeyValid" AND "UserId" IS NOT NULL GROUP BY 1, 2)
        """;

    public record Totals(long Drops, long ActiveDrops, long Purchases, long SuspiciousPurchases, long BlockedAttempts, long FlaggedUsers,
        long PreAnnouncementPurchases, long UnauthorizedRouteAccesses, double? AvgAnnounceToAccessMs, double? AvgAccessToPurchaseMs);
    public record Recent(DateTime At, long? DropId, string? ItemName, long UserId, string? Username, int Score, string Level, bool Critical, string Evidence);

    // GET /__admin/api/drops-admin/dashboard?from&to&itemId&item&userId&username&type=normal|donator&level=normal|suspicious|highly_suspicious&status=committed|blocked
    [HttpGet("/__admin/api/drops-admin/dashboard")]
    public async Task<object> Dashboard([FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] long? itemId, [FromQuery] string? item,
        [FromQuery] long? userId, [FromQuery] string? username, [FromQuery] string? type, [FromQuery] string? level, [FromQuery] string? status)
    {
        await Staff();
        type = type is "normal" or "donator" ? type : null;
        level = level is "normal" or "suspicious" or "highly_suspicious" ? level : null;
        status = status is "committed" or "blocked" ? status : null;
        NpgsqlParameter[] Ps() =>
        [
            P("from", Utc(from), NpgsqlDbType.TimestampTz), P("to", Utc(to), NpgsqlDbType.TimestampTz), P("itemId", itemId, NpgsqlDbType.Bigint),
            P("item", Blank(item) is { } i ? "%" + i.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%" : null, NpgsqlDbType.Text),
            P("userId", userId, NpgsqlDbType.Bigint), P("username", Blank(username)?.ToLowerInvariant(), NpgsqlDbType.Text),
            P("type", type, NpgsqlDbType.Text), P("level", level, NpgsqlDbType.Text), P("status", status, NpgsqlDbType.Text),
        ];
        // Drops matching the item/type/date filters; attempts/findings additionally matching the user filters.
        const string Base = """
            fd AS (SELECT d."Id", d."State" FROM drops d JOIN catalog_items c ON c."Id" = d."CatalogItemId"
                   WHERE (@itemId IS NULL OR d."CatalogItemId" = @itemId) AND (@item IS NULL OR c."Name" ILIKE @item) AND (@type IS NULL OR d."Type" = @type)
                     AND (@from IS NULL OR d."CreatedAt" >= @from OR d."AuthorizedAt" >= @from) AND (@to IS NULL OR d."CreatedAt" <= @to)),
            lf AS (SELECT DISTINCT ON ("DropId", "UserId") "DropId", "UserId", "Classification", "Critical" FROM drop_findings ORDER BY "DropId", "UserId", "Id" DESC),
            a AS (SELECT p.*, lf."Classification" AS "Cls" FROM drop_purchase_attempts p JOIN fd ON fd."Id" = p."DropId"
                  LEFT JOIN lf ON lf."DropId" = p."DropId" AND lf."UserId" = p."UserId"
                  WHERE (@userId IS NULL OR p."UserId" = @userId) AND (@username IS NULL OR lower(p."Username") = @username)
                    AND (@from IS NULL OR p."ReceivedAt" >= @from) AND (@to IS NULL OR p."ReceivedAt" <= @to)
                    AND (@level IS NULL OR COALESCE(lf."Classification", 'normal') = @level)
                    AND (@status IS NULL OR (@status = 'committed' AND p."Outcome" = 'committed') OR (@status = 'blocked' AND p."Outcome" = 'blocked')))
            """;
        var unavailable = new List<string>();
        Totals? totals = null; List<Recent> recent = [];
        try
        {
            totals = (await db.Database.SqlQueryRaw<Totals>($"""
                WITH {Ann}, {Opened}, {Base}
                SELECT (SELECT count(*) FROM fd) AS "Drops",
                       (SELECT count(*) FROM fd WHERE "State" BETWEEN 1 AND 5) AS "ActiveDrops",
                       (SELECT count(*) FROM a WHERE "Outcome" = 'committed') AS "Purchases",
                       (SELECT count(*) FROM a WHERE "Outcome" = 'committed' AND "Cls" IN ('suspicious', 'highly_suspicious')) AS "SuspiciousPurchases",
                       (SELECT count(*) FROM a WHERE "Outcome" = 'blocked') AS "BlockedAttempts",
                       (SELECT count(DISTINCT f."UserId") FROM drop_findings f JOIN fd ON fd."Id" = f."DropId" WHERE f."Classification" <> 'normal'
                          AND (@userId IS NULL OR f."UserId" = @userId) AND (@level IS NULL OR f."Classification" = @level)
                          AND (@username IS NULL OR f."UserId" IN (SELECT "Id" FROM users WHERE lower("Username") = @username))) AS "FlaggedUsers",
                       (SELECT count(*) FROM a LEFT JOIN ann ON ann."DropId" = a."DropId" WHERE a."Outcome" = 'committed' AND (ann."At" IS NULL OR a."ReceivedAt" < ann."At")) AS "PreAnnouncementPurchases",
                       (SELECT count(*) FROM drop_access_events e JOIN fd ON fd."Id" = e."DropId" WHERE e."Kind" <> 'open'
                          AND (@userId IS NULL OR e."UserId" = @userId) AND (@username IS NULL OR lower(e."Username") = @username)
                          AND (@from IS NULL OR e."At" >= @from) AND (@to IS NULL OR e."At" <= @to)) AS "UnauthorizedRouteAccesses",
                       (SELECT avg(extract(epoch FROM o."At" - ann."At") * 1000)::float8 FROM opened o JOIN fd ON fd."Id" = o."DropId" JOIN ann ON ann."DropId" = o."DropId"
                          WHERE (@userId IS NULL OR o."UserId" = @userId)) AS "AvgAnnounceToAccessMs",
                       (SELECT avg(extract(epoch FROM a."CommittedAt" - o."At") * 1000)::float8 FROM a JOIN opened o ON o."DropId" = a."DropId" AND o."UserId" = a."UserId"
                          WHERE a."Outcome" = 'committed' AND a."CommittedAt" IS NOT NULL) AS "AvgAccessToPurchaseMs"
                """, Ps()).ToListAsync()).Single();
            recent = await db.Database.SqlQueryRaw<Recent>($"""
                WITH {Base}
                SELECT f."ComputedAt" AS "At", f."DropId", c."Name" AS "ItemName", f."UserId", u."Username", f."Score", f."Classification" AS "Level", f."Critical", f."Evidence"::text AS "Evidence"
                FROM drop_findings f JOIN fd ON fd."Id" = f."DropId" JOIN drops d ON d."Id" = f."DropId" JOIN catalog_items c ON c."Id" = d."CatalogItemId" LEFT JOIN users u ON u."Id" = f."UserId"
                WHERE (f."Classification" <> 'normal' OR f."Critical") AND (@userId IS NULL OR f."UserId" = @userId) AND (@username IS NULL OR lower(u."Username") = @username)
                  AND (@level IS NULL OR f."Classification" = @level) AND (@from IS NULL OR f."ComputedAt" >= @from) AND (@to IS NULL OR f."ComputedAt" <= @to)
                ORDER BY f."ComputedAt" DESC LIMIT 50
                """, Ps()).ToListAsync();
        }
        catch (PostgresException e) when (e.SqlState is "42P01" or "42703") { unavailable.Add(e.MessageText); }
        return new
        {
            totals,
            recent = recent.Select(r => new { at = r.At, r.DropId, r.ItemName, r.UserId, r.Username, score = r.Score, level = r.Level, r.Critical, summary = Summary(r.Evidence) }),
            unavailable,
        };
    }

    // Evidence is a jsonb array (strings or objects with a "text"/"reason" field); flatten to readable lines.
    static List<string> Lines(string? json)
    {
        if (string.IsNullOrEmpty(json)) return [];
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Array) return [doc.RootElement.ToString()];
            return doc.RootElement.EnumerateArray().Select(x => x.ValueKind == System.Text.Json.JsonValueKind.String ? x.GetString()!
                : x.TryGetProperty("text", out var t) ? t.ToString() : x.TryGetProperty("reason", out var r) ? r.ToString() : x.ToString()).ToList();
        }
        catch (System.Text.Json.JsonException) { return [json]; }
    }
    static string Summary(string? json) => string.Join("; ", Lines(json).Take(3));

    public record DropListRow(long Id, long CatalogItemId, string? ItemName, string Type, int State, int? Quantity, int? Remaining, long? Price,
        DateTime CreatedAt, DateTime? AnnouncedAt, long Sold, long Suspicious);

    // GET /__admin/api/drops-admin/drops?limit=100&before=<id>  newest first
    [HttpGet("/__admin/api/drops-admin/drops")]
    public async Task<object> List([FromQuery] int limit = 100, [FromQuery] long? before = null)
    {
        await Staff();
        limit = Math.Clamp(limit, 1, 200);
        var rows = await db.Database.SqlQueryRaw<DropListRow>($"""
            WITH {Ann}
            SELECT d."Id", d."CatalogItemId", c."Name" AS "ItemName", d."Type", d."State", c."TotalQuantity" AS "Quantity", c."RemainingQuantity" AS "Remaining", c."PriceRobux" AS "Price",
                   d."CreatedAt", ann."At" AS "AnnouncedAt",
                   (SELECT count(*) FROM drop_purchase_attempts p WHERE p."DropId" = d."Id" AND p."Outcome" = 'committed') AS "Sold",
                   (SELECT count(DISTINCT f."UserId") FROM drop_findings f WHERE f."DropId" = d."Id" AND f."Classification" <> 'normal') AS "Suspicious"
            FROM drops d JOIN catalog_items c ON c."Id" = d."CatalogItemId" LEFT JOIN ann ON ann."DropId" = d."Id"
            WHERE @before IS NULL OR d."Id" < @before
            ORDER BY d."Id" DESC LIMIT @lim
            """, P("before", before, NpgsqlDbType.Bigint), P("lim", limit, NpgsqlDbType.Integer)).ToListAsync();
        return new
        {
            data = rows.Select(r => new { r.Id, r.CatalogItemId, r.ItemName, r.Type, state = StateNames.ElementAtOrDefault(r.State), r.Quantity, r.Remaining, r.Price, r.CreatedAt, r.AnnouncedAt, r.Sold, r.Suspicious }),
            next = rows.Count == limit ? rows[^1].Id : (long?)null,
        };
    }

    public record DropDetail(long Id, long CatalogItemId, string Type, int State, bool HasKey, DateTime? KeyCreatedAt, DateTime? KeyRevokedAt, int VisibilityDelaySeconds,
        DateTime? LimitedAt, DateTime? AuthorizedAt, long CreatedBy, DateTime CreatedAt, DateTime UpdatedAt, bool Fairness,
        string? ItemName, long? Price, int? Quantity, int? Remaining, bool IsForSale, int Limited);
    public record AnnRow(long GuildId, long ChannelId, long MessageId, DateTime? MessageCreatedAt, DateTime? BotReceivedAt, DateTime ServerReceivedAt, DateTime? AckAt, long? ClockOffsetMs);
    public record EvRow(DateTime At, string Kind, long? UserId, string? Username, string? Detail, bool Bad);
    public record AttemptRow(long Id, long? UserId, string? Username, string Route, string Outcome, string? Reason, DateTime ReceivedAt, DateTime? CommittedAt, int? Serial,
        DateTime? OpenedAt, DateTime? PageLoadedAt, int? ClientClickMs, DateTime? ClickReceivedAt, string? Interaction, int? Score, string? Level, bool? Critical);

    // GET /__admin/api/drops-admin/drops/{id}: drop + item + announcements + ms timeline + purchase attempts (with per-user page/click data).
    [HttpGet("/__admin/api/drops-admin/drops/{id:long}")]
    public async Task<object> Detail(long id)
    {
        await Staff();
        var d = (await db.Database.SqlQueryRaw<DropDetail>("""
            SELECT d."Id", d."CatalogItemId", d."Type", d."State", d."KeyHash" IS NOT NULL AS "HasKey", d."KeyCreatedAt", d."KeyRevokedAt", d."VisibilityDelaySeconds",
                   d."LimitedAt", d."AuthorizedAt", d."CreatedBy", d."CreatedAt", d."UpdatedAt", d."Fairness",
                   c."Name" AS "ItemName", c."PriceRobux" AS "Price", c."TotalQuantity" AS "Quantity", c."RemainingQuantity" AS "Remaining", c."IsForSale", c."Limited"::int AS "Limited"
            FROM drops d JOIN catalog_items c ON c."Id" = d."CatalogItemId" WHERE d."Id" = @id
            """, P("id", id, NpgsqlDbType.Bigint)).ToListAsync()).FirstOrDefault() ?? throw ApiException.NotFound("No such drop.");
        var ann = await db.Database.SqlQueryRaw<AnnRow>("""
            SELECT "GuildId", "ChannelId", "MessageId", "MessageCreatedAt", "BotReceivedAt", "ServerReceivedAt", "AckAt", "ClockOffsetMs" FROM drop_announcements WHERE "DropId" = @id ORDER BY "Id"
            """, P("id", id, NpgsqlDbType.Bigint)).ToListAsync();
        var unavailable = new List<string>();
        List<EvRow> ev = []; List<AttemptRow> att = [];
        try
        {
            // Timeline: access events + purchase attempts + client telemetry, capped so a botted drop can't blow up the page.
            ev = await db.Database.SqlQueryRaw<EvRow>("""
                (SELECT "At", "Kind", "UserId", "Username", concat_ws(' · ', "Route", CASE WHEN "KeyValid" IS NULL THEN NULL WHEN "KeyValid" THEN 'valid key' ELSE 'invalid key' END, "Detail") AS "Detail", "Kind" <> 'open' AS "Bad"
                 FROM drop_access_events WHERE "DropId" = @id ORDER BY "At" LIMIT 1000)
                UNION ALL
                (SELECT "ReceivedAt", concat('purchase-', "Outcome"), "UserId", "Username", concat_ws(' · ', "Route", "Reason", CASE WHEN "Serial" IS NOT NULL THEN concat('serial #', "Serial") END), "Outcome" = 'blocked'
                 FROM drop_purchase_attempts WHERE "DropId" = @id ORDER BY "ReceivedAt" LIMIT 1000)
                UNION ALL
                (SELECT t."ServerReceivedAt", concat('client-', t."Kind"), t."UserId", u."Username",
                        concat_ws(' · ', CASE WHEN t."ClientInteraction" IS NULL THEN 'no human input reported' ELSE concat('input: ', t."ClientInteraction") END,
                                  CASE WHEN t."ClientPageLoadMs" IS NOT NULL THEN concat('page load ', t."ClientPageLoadMs", ' ms') END, t."ClientVisibility",
                                  CASE WHEN t."ClientClickMs" IS NOT NULL THEN concat('click at +', t."ClientClickMs", ' ms') END), t."ClientInteraction" IS NULL
                 FROM drop_client_telemetry t LEFT JOIN users u ON u."Id" = t."UserId" WHERE t."DropId" = @id ORDER BY t."ServerReceivedAt" LIMIT 1000)
                """, P("id", id, NpgsqlDbType.Bigint)).ToListAsync();
            att = await db.Database.SqlQueryRaw<AttemptRow>($"""
                WITH {Opened}
                SELECT p."Id", p."UserId", p."Username", p."Route", p."Outcome", p."Reason", p."ReceivedAt", p."CommittedAt", p."Serial", o."At" AS "OpenedAt",
                       (SELECT min(t."ServerReceivedAt") FROM drop_client_telemetry t WHERE t."DropId" = p."DropId" AND t."UserId" = p."UserId" AND t."Kind" = 'load') AS "PageLoadedAt",
                       (SELECT t."ClientClickMs" FROM drop_client_telemetry t WHERE t."DropId" = p."DropId" AND t."UserId" = p."UserId" AND t."Kind" = 'click' ORDER BY t."Id" LIMIT 1) AS "ClientClickMs",
                       (SELECT min(t."ServerReceivedAt") FROM drop_client_telemetry t WHERE t."DropId" = p."DropId" AND t."UserId" = p."UserId" AND t."Kind" = 'click') AS "ClickReceivedAt",
                       (SELECT t."ClientInteraction" FROM drop_client_telemetry t WHERE t."DropId" = p."DropId" AND t."UserId" = p."UserId" AND t."ClientInteraction" IS NOT NULL ORDER BY t."Id" LIMIT 1) AS "Interaction",
                       f."Score", f."Classification" AS "Level", f."Critical"
                FROM drop_purchase_attempts p
                LEFT JOIN opened o ON o."DropId" = p."DropId" AND o."UserId" = p."UserId"
                LEFT JOIN LATERAL (SELECT "Score", "Classification", "Critical" FROM drop_findings WHERE "DropId" = p."DropId" AND "UserId" = p."UserId" ORDER BY "Id" DESC LIMIT 1) f ON true
                WHERE p."DropId" = @id
                ORDER BY p."Serial" NULLS LAST, p."ReceivedAt" LIMIT 2000
                """, P("id", id, NpgsqlDbType.Bigint)).ToListAsync();
        }
        catch (PostgresException e) when (e.SqlState is "42P01" or "42703") { unavailable.Add(e.MessageText); }
        DateTime? announced = ann.Count > 0 ? ann[0].MessageCreatedAt ?? ann[0].ServerReceivedAt : null;
        var events = ev.Select(e => new { at = e.At, kind = e.Kind, userId = e.UserId, detail = (e.Username is null ? "" : "@" + e.Username + " · ") + e.Detail, bad = e.Bad }).ToList();
        // Drop lifecycle points from the drops / drop_announcements rows themselves.
        void Add(DateTime? at, string kind, string detail, bool bad = false) { if (at is { } t) events.Add(new { at = t, kind, userId = (long?)null, detail, bad }); }
        Add(d.CreatedAt, "drop-created", "Drop row created");
        Add(d.KeyCreatedAt, "key-generated", "Current key generated");
        Add(d.KeyRevokedAt, "key-revoked", "Key revoked", true);
        Add(d.LimitedAt, "became-limited", "Item became limited");
        foreach (var a in ann)
        {
            Add(a.MessageCreatedAt, "announced", $"Discord message {a.MessageId} created (snowflake time)");
            Add(a.BotReceivedAt, "bot-received", "Bot saw the message");
            Add(a.ServerReceivedAt, "server-received", "Backend received the bot report");
            Add(a.AckAt, "server-ack", "Backend acknowledged");
        }
        Add(d.AuthorizedAt, "purchasing-authorized", "Purchases unlocked");
        if (d.AuthorizedAt is { } au) Add(au.AddSeconds(d.VisibilityDelaySeconds), "discoverable", $"Discovery delay ({d.VisibilityDelaySeconds} s) ends");
        return new
        {
            drop = new { d.Id, d.CatalogItemId, d.Type, state = StateNames.ElementAtOrDefault(d.State), d.HasKey, d.KeyCreatedAt, d.KeyRevokedAt, d.VisibilityDelaySeconds, d.LimitedAt, d.AuthorizedAt, d.CreatedBy, d.CreatedAt, d.UpdatedAt, d.Fairness },
            item = new { name = d.ItemName, price = d.Price, quantity = d.Quantity, remaining = d.Remaining, d.IsForSale, d.Limited },
            sold = att.Count(a => a.Outcome == "committed"),
            // Ids as strings: Discord snowflakes exceed JS's safe integer range.
            announcements = ann.Select(a => new { guildId = a.GuildId.ToString(), channelId = a.ChannelId.ToString(), messageId = a.MessageId.ToString(), a.MessageCreatedAt, a.BotReceivedAt, a.ServerReceivedAt, a.AckAt, a.ClockOffsetMs }),
            events = events.OrderBy(e => e.at),
            purchases = att.Select(a =>
            {
                DateTime? click = a.PageLoadedAt is { } pl && a.ClientClickMs is { } c ? pl.AddMilliseconds(c) : a.ClickReceivedAt; // client-relative click mapped onto the server load time
                return new
                {
                    a.Id, a.Serial, a.UserId, usernameAtTime = a.Username, status = a.Outcome, reason = a.Reason, a.Route,
                    announcedAt = announced, linkOpenedAt = a.OpenedAt, pageLoadedAt = a.PageLoadedAt, clickAt = click, requestAt = a.ReceivedAt, a.CommittedAt,
                    msFromAnnouncement = Ms(a.ReceivedAt, announced), msFromOpen = Ms(a.ReceivedAt, a.OpenedAt),
                    interaction = a.Interaction, risk = a.Score, level = a.Level, critical = a.Critical == true || (a.Outcome == "committed" && (announced is null || a.ReceivedAt < announced)),
                };
            }),
            unavailable,
        };
    }

    public record SuspectRow(long UserId, string? Username, int MaxScore, string Level, bool Critical, long Drops, long Findings, DateTime LastAt, string? Decision);

    // GET /__admin/api/drops-admin/users?limit=100: users with a non-normal or critical finding, highest risk first.
    [HttpGet("/__admin/api/drops-admin/users")]
    public async Task<object> Users([FromQuery] int limit = 100)
    {
        await Staff();
        limit = Math.Clamp(limit, 1, 500);
        var rows = await db.Database.SqlQueryRaw<SuspectRow>("""
            SELECT f."UserId", u."Username", max(f."Score") AS "MaxScore",
                   (array_agg(f."Classification" ORDER BY f."Score" DESC))[1] AS "Level", bool_or(f."Critical") AS "Critical",
                   count(DISTINCT f."DropId") AS "Drops", count(*) AS "Findings", max(f."ComputedAt") AS "LastAt",
                   (SELECT r."Decision" FROM drop_reviews r WHERE r."UserId" = f."UserId" ORDER BY r."Id" DESC LIMIT 1) AS "Decision"
            FROM drop_findings f LEFT JOIN users u ON u."Id" = f."UserId"
            WHERE f."Classification" <> 'normal' OR f."Critical"
            GROUP BY f."UserId", u."Username"
            ORDER BY bool_or(f."Critical") DESC, max(f."Score") DESC, max(f."ComputedAt") DESC LIMIT @lim
            """, P("lim", limit, NpgsqlDbType.Integer)).ToListAsync();
        return new { data = rows };
    }

    public record FindingRow(long Id, long? DropId, int Score, string Level, bool Critical, string Evidence, DateTime At);
    public record CrossRow(long DropId, string? ItemName, long Attempts, long Blocked, long Bought, double? MsFromAnnouncement, double? MsFromOpen);
    public record ReviewRow(long Id, long? DropId, long ReviewerId, string Decision, string Note, DateTime At);

    // GET /__admin/api/drops-admin/users/{id}: every finding with its evidence, per-drop comparison, staff decision history.
    [HttpGet("/__admin/api/drops-admin/users/{id:long}")]
    public async Task<object> UserDetail(long id)
    {
        await Staff();
        var pid = () => P("id", id, NpgsqlDbType.Bigint);
        var findings = await db.Database.SqlQueryRaw<FindingRow>("""
            SELECT "Id", "DropId", "Score", "Classification" AS "Level", "Critical", "Evidence"::text AS "Evidence", "ComputedAt" AS "At" FROM drop_findings WHERE "UserId" = @id ORDER BY "ComputedAt" DESC LIMIT 500
            """, pid()).ToListAsync();
        var cross = await db.Database.SqlQueryRaw<CrossRow>($"""
            WITH {Ann}, {Opened}
            SELECT p."DropId", c."Name" AS "ItemName", count(*) AS "Attempts", count(*) FILTER (WHERE p."Outcome" = 'blocked') AS "Blocked",
                   count(*) FILTER (WHERE p."Outcome" = 'committed') AS "Bought",
                   min(extract(epoch FROM p."ReceivedAt" - ann."At") * 1000)::float8 AS "MsFromAnnouncement",
                   min(extract(epoch FROM p."ReceivedAt" - o."At") * 1000)::float8 AS "MsFromOpen"
            FROM drop_purchase_attempts p JOIN drops d ON d."Id" = p."DropId" JOIN catalog_items c ON c."Id" = d."CatalogItemId"
            LEFT JOIN ann ON ann."DropId" = p."DropId" LEFT JOIN opened o ON o."DropId" = p."DropId" AND o."UserId" = p."UserId"
            WHERE p."UserId" = @id GROUP BY p."DropId", c."Name" ORDER BY p."DropId" DESC LIMIT 200
            """, pid()).ToListAsync();
        var reviews = await db.Database.SqlQueryRaw<ReviewRow>("""
            SELECT "Id", "DropId", "StaffId" AS "ReviewerId", "Decision", "Note", "CreatedAt" AS "At" FROM drop_reviews WHERE "UserId" = @id ORDER BY "Id" DESC LIMIT 200
            """, pid()).ToListAsync();
        return new
        {
            findings = findings.Select(f => new { f.Id, f.DropId, score = f.Score, level = f.Level, f.Critical, evidence = Lines(f.Evidence), at = f.At }),
            drops = cross, reviews,
        };
    }

    public record ReviewReq(string Decision, string? Note, long? DropId, long? FindingId);
    static readonly string[] Decisions = ["confirmed_automation", "suspicious_unconfirmed", "legitimate", "false_positive", "under_investigation"];

    // POST /__admin/api/drops-admin/users/{id}/review {decision, note, dropId?, findingId?}: appends a drop_reviews row (history kept) and audits it.
    // Records a decision only; never bans or changes the account.
    [HttpPost("/__admin/api/drops-admin/users/{id:long}/review")]
    public async Task<object> Review(long id, [FromBody] ReviewReq req)
    {
        var me = await Staff();
        if (!Decisions.Contains(req.Decision)) throw ApiException.BadRequest(1, "Unknown decision.");
        var note = (req.Note ?? "").Trim();
        if (note.Length > 1000) throw ApiException.BadRequest(2, "Note is too long (1000 characters max).");
        if (!await db.Users.AnyAsync(u => u.Id == id)) throw ApiException.NotFound("No such user.");
        await DropTelemetry.AddReviewAsync(db, me.Id, id, req.DropId, req.FindingId, req.Decision, note);
        await StaffGate.AuditAsync(db, me.Id, "drop-review", "User", id, $"{req.Decision}{(req.DropId is { } d ? " drop " + d : "")}{(note.Length > 0 ? ": " + note : "")}");
        return new { ok = true };
    }
}
