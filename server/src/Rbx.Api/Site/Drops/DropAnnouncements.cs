using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// Discord side of anti-sniping (docs/expansion/ANTISNIPE.md). The bot (discord-bot/bot.py) reports every official drop
// link posted in the two drop channels; a verified report moves the drop AwaitingAnnouncement -> Announced ->
// PurchasingAuthorized. Anything else (bad signature, wrong channel, unknown/revoked key, bot offline) leaves it locked.
// Staff queue the post itself through /__admin/api/drops/{id}/announce; the bot polls /outbox (also its heartbeat).
// Bot calls are HMAC-SHA256 signed: hex(HMAC(secret, "{ts}\n{METHOD}\n{path+query}\n{body}")), ts = bot clock in Unix ms.
// The key/URL is never logged or echoed back.
[ApiController]
public class DropAnnouncements(AppDb db, IConfiguration cfg, ILogger<DropAnnouncements> log) : ControllerBase
{
    public const string Schema = """
        CREATE TABLE IF NOT EXISTS drop_announce_requests (
            "DropId" bigint PRIMARY KEY REFERENCES drops("Id") ON DELETE CASCADE,
            "RequestedBy" bigint NOT NULL,
            "RequestedAt" timestamptz NOT NULL DEFAULT now(),
            "ClaimedAt" timestamptz NULL,
            "Attempts" int NOT NULL DEFAULT 1);
        """;

    public const long GuildId = 1363553262682378422;
    public static readonly Dictionary<long, string> Channels = new() { [1582378666560594003] = "normal", [1582339283531071601] = "donator" };
    const long PingRoleId = 1578943419936538636;   // @Item Drop; must match DROP_PING_ROLE_ID in bot.py or Discord will not notify
    public static long ChannelFor(string type) => Channels.First(c => c.Value == type).Key;
    const int MaxSkewMs = 5 * 60_000;
    static readonly Regex Link = new(@"/catalog/(\d{1,18})/[^/\s]*/([A-Za-z0-9]{10})(?![A-Za-z0-9])", RegexOptions.CultureInvariant);

    // Messages the bot still has to post (dropId -> text). Memory only so the plaintext key never rests in the database;
    // after an API restart staff click Announce again (drop_announce_requests keeps that idempotent).
    static readonly ConcurrentDictionary<long, string> Outbox = new();
    static DateTime? lastPollAt; static long? lastPollOffsetMs;
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static long SnowflakeMs(ulong id) => (long)(id >> 22) + 1420070400000;
    public static string Signature(string secret, string ts, string method, string path, string body) =>
        Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{ts}\n{method}\n{path}\n{body}"))).ToLowerInvariant();
    public static bool SignatureValid(string secret, string ts, string method, string path, string body, string? given) =>
        given is { Length: 64 } && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Signature(secret, ts, method, path, body)), Encoding.ASCII.GetBytes(given.ToLowerInvariant()));

    // Verifies the signature and freshness; returns the raw body and bot clock minus server clock (ms, includes latency).
    async Task<(string Body, long OffsetMs)> AuthenticateBot(long serverMs)
    {
        var secret = cfg["Drops:BotSecret"] is { Length: > 0 } s ? s : cfg["Discord:BotApiSecret"];
        using var reader = new StreamReader(Request.Body, Encoding.UTF8);
        var body = await reader.ReadToEndAsync();
        var ts = Request.Headers["X-Ryzon-Timestamp"].ToString();
        if (string.IsNullOrEmpty(secret) || secret.Length < 32 || !long.TryParse(ts, out var botMs) || Math.Abs(botMs - serverMs) > MaxSkewMs
            || !SignatureValid(secret, ts, Request.Method, Request.Path + Request.QueryString, body, Request.Headers["X-Ryzon-Signature"]))
            throw ApiException.Forbidden(0, "Not authorized.");
        return (body, botMs - serverMs);
    }

    // IsBot = the message was posted by this bot itself (not any bot); RoleIds = the author's guild roles.
    public record BotReport(string MessageId, string ChannelId, string GuildId, string Content, long MessageCreatedAtMs, long BotReceivedAtMs,
        string? AuthorId = null, bool IsBot = false, string[]? RoleIds = null);

    // Who may announce: the bot itself, or a member holding one of Drops:StaffRoleIds (comma-separated). Unset = bot only.
    public static bool AuthorAllowed(BotReport r, string? staffRoleIds) =>
        r.IsBot || (staffRoleIds ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Intersect(r.RoleIds ?? []).Any();
    public record AnnouncementRow(long Id, long DropId, long ChannelId, long MessageId, DateTime? MessageCreatedAt, DateTime? BotReceivedAt,
        DateTime ServerReceivedAt, DateTime? AckAt, long? ClockOffsetMs);

    [HttpPost("/v1/discord/bot/drops/announced")]
    public async Task<object> Announced()
    {
        var received = DateTime.UtcNow;
        var receivedMs = new DateTimeOffset(received).ToUnixTimeMilliseconds();
        var (raw, offset) = await AuthenticateBot(receivedMs);
        BotReport? r;
        try { r = JsonSerializer.Deserialize<BotReport>(raw, Json); } catch (JsonException) { r = null; }
        if (r is null || !ulong.TryParse(r.MessageId, out var messageId) || !long.TryParse(r.ChannelId, out var channelId) || !long.TryParse(r.GuildId, out var guildId) || r.Content is null)
            throw ApiException.BadRequest(1, "Invalid report.");
        if (guildId != GuildId || !Channels.TryGetValue(channelId, out var type)) throw ApiException.BadRequest(2, "Not a drop channel.");
        var createdMs = SnowflakeMs(messageId);
        if (r.MessageCreatedAtMs != createdMs) throw ApiException.BadRequest(3, "Message time does not match its id.");
        if (!AuthorAllowed(r, cfg["Drops:StaffRoleIds"]))
        {
            log.LogWarning("drops: refused message {MessageId} in {ChannelId} from non-staff author {AuthorId}", messageId, channelId, r.AuthorId);
            throw ApiException.Forbidden(6, "Only the bot or staff may announce a drop.");
        }

        // Associate by the key in the link only (never by time). Revoked/unknown keys and other items' ids never match.
        DropRow? d = null;
        foreach (Match m in Link.Matches(r.Content))
            if (await Drops.ByKeyAsync(db, m.Groups[2].Value) is { } hit && hit.CatalogItemId == long.Parse(m.Groups[1].Value)) { d = hit; break; }
        if (d is null) throw ApiException.NotFound("No live drop matches this link.");
        if (d.Type != type) throw ApiException.Conflict(4, $"This is a {d.Type} drop; it was posted in the {type} channel.");

        // Duplicate delivery of the same message (bot retry, on_message + post confirmation, history catch-up): no-op.
        var known = await db.Database.SqlQuery<long>($"""SELECT "DropId" AS "Value" FROM drop_announcements WHERE "MessageId" = {(long)messageId}""").ToListAsync();
        if (known.Count > 0) return new { dropId = known[0], state = (await Drops.GetAsync(db, known[0]))?.S.ToString(), duplicate = true };
        if (d.S is not (DropState.AwaitingAnnouncement or DropState.Announced or DropState.PurchasingAuthorized))
            throw ApiException.Conflict(5, $"Drop is {d.S}; staff must arm it (AwaitingAnnouncement) before it can be announced.");

        var inserted = await db.Database.SqlQuery<long>($"""
            INSERT INTO drop_announcements ("DropId","GuildId","ChannelId","MessageId","MessageCreatedAt","BotReceivedAt","ServerReceivedAt","ClockOffsetMs")
            VALUES ({d.Id}, {guildId}, {channelId}, {(long)messageId}, {DateTimeOffset.FromUnixTimeMilliseconds(createdMs).UtcDateTime},
                    {DateTimeOffset.FromUnixTimeMilliseconds(r.BotReceivedAtMs).UtcDateTime}, {received}, {offset})
            ON CONFLICT ("MessageId") DO NOTHING RETURNING "Id" AS "Value"
            """).ToListAsync();
        if (inserted.Count == 0) return new { dropId = d.Id, state = (await Drops.GetAsync(db, d.Id))?.S.ToString(), duplicate = true };

        // Conditional moves: a concurrent report for another message of the same drop simply finds it already moved.
        if (d.S == DropState.AwaitingAnnouncement) await Drops.MoveAsync(db, d.Id, DropState.AwaitingAnnouncement, DropState.Announced);
        await Drops.MoveAsync(db, d.Id, DropState.Announced, DropState.PurchasingAuthorized);
        var state = (await Drops.GetAsync(db, d.Id))!.S;
        if (state == DropState.PurchasingAuthorized)
            await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE drop_announcements SET "AckAt" = now() WHERE "Id" = {inserted[0]}""");
        return new { dropId = d.Id, state = state.ToString(), duplicate = false, clockOffsetMs = offset };
    }

    [HttpGet("/v1/discord/bot/drops/outbox")]
    public async Task<object> PollOutbox()
    {
        var now = DateTime.UtcNow;
        var (_, offset) = await AuthenticateBot(new DateTimeOffset(now).ToUnixTimeMilliseconds());
        lastPollAt = now; lastPollOffsetMs = offset;
        var rows = new List<object>();
        foreach (var id in Outbox.Keys)
        {
            if (!Outbox.TryRemove(id, out var content)) continue;
            var d = await Drops.GetAsync(db, id);
            if (d is not { S: DropState.AwaitingAnnouncement }) continue;   // cancelled/re-locked meanwhile: don't post
            await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE drop_announce_requests SET "ClaimedAt" = now() WHERE "DropId" = {id}""");
            rows.Add(new { dropId = id, channelId = ChannelFor(d.Type).ToString(), content });
        }
        return rows;
    }

    // ---- staff ----
    public record AnnounceRequest(string? Url, string? Key);

    // Idempotent: one announcement per drop. A repeat click while queued/being posted/announced returns the current status;
    // only a request the bot claimed over a minute ago without a confirmed post (or lost to an API restart) is re-queued.
    [HttpPost("/__admin/api/drops/{id:long}/announce")]
    public async Task<object> Announce(long id, AnnounceRequest req)
    {
        var me = await StaffGate.RequireAsync(HttpContext, db, "marketplace");
        var d = await Drops.GetAsync(db, id) ?? throw ApiException.NotFound("Drop not found.");
        var key = req.Key ?? (req.Url is { } u && Link.Match(u) is { Success: true } m && long.Parse(m.Groups[1].Value) == d.CatalogItemId ? m.Groups[2].Value : null);
        if (!await Drops.KeyMatchesAsync(db, d, key)) throw ApiException.BadRequest(1, "That is not this drop's current link.");
        if (await AnnouncedAsync(id)) return new { status = "announced" };
        if (d.S != DropState.AwaitingAnnouncement) throw ApiException.Conflict(2, $"Drop is {d.S}; move it to AwaitingAnnouncement first.");

        var name = await db.CatalogItems.Where(i => i.Id == d.CatalogItemId).Select(i => i.Name).SingleAsync();
        var url = $"https://www.{cfg["Discord:SiteDomain"] ?? "ryzon.wtf"}/catalog/{d.CatalogItemId}/{Drops.Slug(name)}/{key}";
        var content = $"<@&{PingRoleId}> **New {(d.Type == "donator" ? "donator " : "")}limited: {name}**\n{url}";

        var fresh = await db.Database.ExecuteSqlInterpolatedAsync($"""INSERT INTO drop_announce_requests ("DropId","RequestedBy") VALUES ({id}, {me.Id}) ON CONFLICT DO NOTHING""");
        if (fresh == 0)
        {
            if (Outbox.ContainsKey(id)) return new { status = "queued" };
            var retried = await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE drop_announce_requests SET "ClaimedAt" = NULL, "RequestedBy" = {me.Id}, "RequestedAt" = now(), "Attempts" = "Attempts" + 1
                WHERE "DropId" = {id} AND ("ClaimedAt" IS NULL OR "ClaimedAt" < now() - interval '60 seconds')
                """);
            if (retried == 0) return new { status = "sending" };
        }
        if (!Outbox.TryAdd(id, content)) return new { status = "queued" };
        await StaffGate.AuditAsync(db, me.Id, fresh == 0 ? "drop-announce-retry" : "drop-announce", "Drop", id, $"{d.Type} channel {ChannelFor(d.Type)}");
        return new { status = "queued", botOnline = BotOnline };
    }

    Task<bool> AnnouncedAsync(long dropId) => db.Database.SqlQuery<long>($"""SELECT "Id" AS "Value" FROM drop_announcements WHERE "DropId" = {dropId}""").AnyAsync();
    static bool BotOnline => lastPollAt is { } t && DateTime.UtcNow - t < TimeSpan.FromSeconds(15);

    // Bot liveness and clock offset (bot clock minus server clock, ms, one-way latency included).
    [HttpGet("/__admin/api/drops/bot-health")]
    public async Task<object> BotHealth()
    {
        await StaffGate.RequireAsync(HttpContext, db, "marketplace");
        var recent = await db.Database.SqlQuery<AnnouncementRow>($"""
            SELECT "Id","DropId","ChannelId","MessageId","MessageCreatedAt","BotReceivedAt","ServerReceivedAt","AckAt","ClockOffsetMs"
            FROM drop_announcements ORDER BY "Id" DESC LIMIT 20
            """).ToListAsync();
        var offsets = recent.Where(a => a.ClockOffsetMs is not null).Select(a => a.ClockOffsetMs!.Value).ToList();
        return new
        {
            botOnline = BotOnline, lastPollAt, lastPollOffsetMs,
            announcementOffsetAvgMs = offsets.Count > 0 ? offsets.Average() : (double?)null,
            announcementOffsetMaxAbsMs = offsets.Count > 0 ? offsets.Max(Math.Abs) : (long?)null,
            queued = Outbox.Keys.ToList(),
            recent,
        };
    }
}
