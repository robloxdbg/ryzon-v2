using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// Anti-sniping evidence (agent C). Everything here is append-only from app code: access events, purchase attempts,
// client telemetry, detection findings, and staff decisions (drop_reviews, a new row per decision). Server timestamps
// are authoritative ("At", "ReceivedAt", "CommittedAt", "ServerReceivedAt"); values the browser reports sit in their
// own "Client*" columns and never overwrite a server time.
//
// Writes go through an in-memory Channel that DropTelemetryWorker drains in batches, so a purchase never waits on
// analytics. Security decisions (DropGate, MarketLimiter) stay synchronous and never depend on this queue.
//
// Read API for the admin module (agent D): DropTelemetry.FindingsAsync / AttemptsAsync below, or the SQL in them.
public static class DropTelemetry
{
    public const string Schema = """
        CREATE TABLE IF NOT EXISTS drop_access_events (
            "Id" bigserial PRIMARY KEY,
            "DropId" bigint NULL,
            "CatalogItemId" bigint NULL,
            "UserId" bigint NULL,
            "Username" text NULL,
            "IpHash" text NULL,
            "Kind" text NOT NULL,
            "Route" text NULL,
            "KeyValid" boolean NULL,
            "Detail" text NULL,
            "At" timestamp with time zone NOT NULL
        );
        CREATE INDEX IF NOT EXISTS "IX_drop_access_events_drop" ON drop_access_events ("DropId", "At");
        CREATE INDEX IF NOT EXISTS "IX_drop_access_events_user" ON drop_access_events ("UserId", "At");
        CREATE INDEX IF NOT EXISTS "IX_drop_access_events_at" ON drop_access_events ("At");
        CREATE TABLE IF NOT EXISTS drop_purchase_attempts (
            "Id" bigserial PRIMARY KEY,
            "DropId" bigint NULL,
            "CatalogItemId" bigint NOT NULL,
            "UserId" bigint NULL,
            "Username" text NULL,
            "IpHash" text NULL,
            "Route" text NOT NULL,
            "Outcome" text NOT NULL,
            "Reason" text NULL,
            "ReceivedAt" timestamp with time zone NOT NULL,
            "CommittedAt" timestamp with time zone NULL,
            "Serial" integer NULL,
            "LoggedAt" timestamp with time zone NOT NULL DEFAULT now()
        );
        CREATE INDEX IF NOT EXISTS "IX_drop_purchase_attempts_drop" ON drop_purchase_attempts ("DropId", "ReceivedAt");
        CREATE INDEX IF NOT EXISTS "IX_drop_purchase_attempts_user" ON drop_purchase_attempts ("UserId", "ReceivedAt");
        CREATE TABLE IF NOT EXISTS drop_client_telemetry (
            "Id" bigserial PRIMARY KEY,
            "DropId" bigint NULL,
            "CatalogItemId" bigint NOT NULL,
            "UserId" bigint NOT NULL,
            "Kind" text NOT NULL,
            "ServerReceivedAt" timestamp with time zone NOT NULL,
            "ClientPageLoadMs" integer NULL,
            "ClientInteraction" text NULL,
            "ClientInteractionMs" integer NULL,
            "ClientVisibility" text NULL,
            "ClientClickMs" integer NULL,
            "ClientNow" timestamp with time zone NULL
        );
        CREATE INDEX IF NOT EXISTS "IX_drop_client_telemetry_drop" ON drop_client_telemetry ("DropId", "UserId");
        CREATE TABLE IF NOT EXISTS drop_findings (
            "Id" bigserial PRIMARY KEY,
            "DropId" bigint NULL,
            "UserId" bigint NOT NULL,
            "Score" integer NOT NULL,
            "Classification" text NOT NULL CHECK ("Classification" IN ('normal', 'suspicious', 'highly_suspicious')),
            "Critical" boolean NOT NULL DEFAULT false,
            "Evidence" jsonb NOT NULL,
            "Fingerprint" text NOT NULL,
            "ComputedAt" timestamp with time zone NOT NULL DEFAULT now()
        );
        CREATE UNIQUE INDEX IF NOT EXISTS "UX_drop_findings_fp" ON drop_findings (COALESCE("DropId", 0), "UserId", "Fingerprint");
        CREATE INDEX IF NOT EXISTS "IX_drop_findings_recent" ON drop_findings ("ComputedAt" DESC);
        CREATE TABLE IF NOT EXISTS drop_reviews (
            "Id" bigserial PRIMARY KEY,
            "FindingId" bigint NULL REFERENCES drop_findings ("Id"),
            "DropId" bigint NULL,
            "UserId" bigint NOT NULL,
            "StaffId" bigint NOT NULL,
            "Decision" text NOT NULL CHECK ("Decision" IN ('confirmed_automation', 'suspicious_unconfirmed', 'legitimate', 'false_positive', 'under_investigation')),
            "Note" text NOT NULL DEFAULT '',
            "CreatedAt" timestamp with time zone NOT NULL DEFAULT now()
        );
        CREATE INDEX IF NOT EXISTS "IX_drop_reviews_user" ON drop_reviews ("UserId", "CreatedAt");
        """;

    internal abstract record Ev;
    internal sealed record Access(long? DropId, long? ItemId, long? UserId, string? IpHash, string Kind, string? Route, bool? KeyValid, string? Detail, DateTime At) : Ev;
    internal sealed record Attempt(long? DropId, long ItemId, long? UserId, string? IpHash, string Route, string Outcome, string? Reason, DateTime ReceivedAt, DateTime? CommittedAt, int? Serial) : Ev;
    internal sealed record Client(long? DropId, long ItemId, long UserId, string Kind, DateTime ServerAt, int? LoadMs, string? Interaction, int? InteractionMs, string? Visibility, int? ClickMs, DateTime? ClientNow) : Ev;

    // Bounded: if the database stalls, the newest analytics are dropped rather than memory growing or buyers waiting.
    internal static readonly Channel<Ev> Queue = Channel.CreateBounded<Ev>(new BoundedChannelOptions(50_000) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });
    internal static long Dropped;
    static void Put(Ev e) { if (!Queue.Writer.TryWrite(e)) Interlocked.Increment(ref Dropped); }

    // Keyed URLs are /catalog/{id}/{slug}/{KEY}: never store the key. Routes are reduced to their shape.
    static readonly Regex KeyedRoute = new(@"^(/catalog/\d+/[^/]+/)[^/?]+", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    public static string Redact(string? route) => route is null ? "" : KeyedRoute.Replace(route.Split('?')[0], "$1{key}");

    static string? salt;
    // Correlating accounts only needs "same address", so the IP is stored as a keyed hash, never raw.
    public static string? IpHash(HttpContext? http)
    {
        if (http is null) return null;
        salt ??= http.RequestServices.GetService<IConfiguration>()?["Drops:TelemetrySalt"] ?? http.RequestServices.GetService<IConfiguration>()?["Drops:KeySecret"] ?? "ryzon-drops";
        return Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(salt), Encoding.UTF8.GetBytes(MarketLimiter.ClientIp(http))))[..16];
    }

    // ---- Hooks for agent A (DropGate / purchase paths / keyed item page). All are non-blocking. ----

    // First open of a keyed link, and every key check. keyValid=false also counts toward the key-guess limit.
    public static void RecordAccess(HttpContext? http, long? dropId, long catalogItemId, long? userId, string route, bool keyValid)
    {
        Put(new Access(dropId, catalogItemId, userId, IpHash(http), keyValid ? "open" : "bad_key", Redact(route), keyValid, null, DateTime.UtcNow));
        if (!keyValid && http is not null) MarketLimiter.KeyFailure(http);
    }

    // outcome: "authorized" | "blocked" | "committed" | "failed". receivedAt = server time the request arrived.
    public static void RecordPurchaseAttempt(HttpContext? http, long? dropId, long catalogItemId, long? userId, string route, DateTime receivedAt,
        string outcome, string? reason = null, DateTime? committedAt = null, int? serial = null) =>
        Put(new Attempt(dropId, catalogItemId, userId, IpHash(http), Redact(route), outcome, reason, receivedAt, committedAt, serial));

    internal static void RecordProbe(HttpContext http, long? itemId, long? userId, string kind, string? detail) =>
        Put(new Access(MarketLimiter.DropFor(itemId ?? 0), itemId, userId, IpHash(http), kind, Redact(http.Request.Path.Value), null, detail, DateTime.UtcNow));

    internal static void RecordClient(Client c) => Put(c);

    // Batch insert: one transaction per batch. Username is captured at write time (username-at-time-of-event).
    // shortcut: one INSERT per row inside the transaction; switch to COPY if a drop ever queues >5k events/s.
    internal static async Task WriteAsync(AppDb db, List<Ev> batch, CancellationToken stop)
    {
        await using var tx = await db.Database.BeginTransactionAsync(stop);
        foreach (var e in batch)
        {
            switch (e)
            {
                case Access a:
                    await db.Database.ExecuteSqlInterpolatedAsync($"""
                        INSERT INTO drop_access_events ("DropId", "CatalogItemId", "UserId", "Username", "IpHash", "Kind", "Route", "KeyValid", "Detail", "At")
                        VALUES ({a.DropId}, {a.ItemId}, {a.UserId}, (SELECT "Username" FROM users WHERE "Id" = {a.UserId}), {a.IpHash}, {a.Kind}, {a.Route}, {a.KeyValid}, {a.Detail}, {a.At})
                        """, stop);
                    break;
                case Attempt p:
                    await db.Database.ExecuteSqlInterpolatedAsync($"""
                        INSERT INTO drop_purchase_attempts ("DropId", "CatalogItemId", "UserId", "Username", "IpHash", "Route", "Outcome", "Reason", "ReceivedAt", "CommittedAt", "Serial")
                        VALUES ({p.DropId}, {p.ItemId}, {p.UserId}, (SELECT "Username" FROM users WHERE "Id" = {p.UserId}), {p.IpHash}, {p.Route}, {p.Outcome}, {p.Reason}, {p.ReceivedAt}, {p.CommittedAt}, {p.Serial})
                        """, stop);
                    break;
                case Client c:
                    await db.Database.ExecuteSqlInterpolatedAsync($"""
                        INSERT INTO drop_client_telemetry ("DropId", "CatalogItemId", "UserId", "Kind", "ServerReceivedAt", "ClientPageLoadMs", "ClientInteraction", "ClientInteractionMs", "ClientVisibility", "ClientClickMs", "ClientNow")
                        VALUES ({c.DropId}, {c.ItemId}, {c.UserId}, {c.Kind}, {c.ServerAt}, {c.LoadMs}, {c.Interaction}, {c.InteractionMs}, {c.Visibility}, {c.ClickMs}, {c.ClientNow})
                        """, stop);
                    break;
            }
        }
        await tx.CommitAsync(stop);
    }

    // ---- Read API for agent D ----
    public class FindingRow
    {
        public long Id { get; set; } public long? DropId { get; set; } public long UserId { get; set; } public string? Username { get; set; }
        public int Score { get; set; } public string Classification { get; set; } = ""; public bool Critical { get; set; }
        public string Evidence { get; set; } = "[]"; public DateTime ComputedAt { get; set; } public string? Decision { get; set; }
    }

    // Latest finding per (drop, user) with the latest staff decision. dropId null = all drops.
    public static Task<List<FindingRow>> FindingsAsync(AppDb db, long? dropId, int limit = 200) =>
        db.Database.SqlQuery<FindingRow>($"""
            SELECT f."Id", f."DropId", f."UserId", u."Username", f."Score", f."Classification", f."Critical", f."Evidence"::text AS "Evidence", f."ComputedAt",
                   (SELECT r."Decision" FROM drop_reviews r WHERE r."UserId" = f."UserId" AND r."DropId" IS NOT DISTINCT FROM f."DropId" ORDER BY r."Id" DESC LIMIT 1) AS "Decision"
            FROM (SELECT DISTINCT ON (COALESCE("DropId", 0), "UserId") * FROM drop_findings
                  WHERE {dropId}::bigint IS NULL OR "DropId" = {dropId} ORDER BY COALESCE("DropId", 0), "UserId", "Id" DESC) f
            LEFT JOIN users u ON u."Id" = f."UserId"
            ORDER BY f."Critical" DESC, f."Score" DESC, f."ComputedAt" DESC LIMIT {limit}
            """).ToListAsync();

    // Staff decision: a new row every time (history kept). Caller checks StaffGate and audits.
    public static Task AddReviewAsync(AppDb db, long staffId, long userId, long? dropId, long? findingId, string decision, string note) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO drop_reviews ("FindingId", "DropId", "UserId", "StaffId", "Decision", "Note") VALUES ({findingId}, {dropId}, {userId}, {staffId}, {decision}, {note ?? ""})
            """);
}

// POST /_h/ryzon/drops/telemetry from Site/brand/addons/item/drop-telemetry.js. Signed-in only, tiny validated payload,
// limited to 20 posts/min per user, and only accepted for items that are drops (so it can't be used as a general log).
[ApiController]
public class DropTelemetryController(AppDb db) : ControllerBase
{
    public record Body(long ItemId, string? Kind, int? PageLoadMs, string? Interaction, int? InteractionMs, string? Visibility, int? ClickMs, long? ClientNow);
    static readonly ConcurrentDictionary<long, (DateTime Start, int N)> perUser = new();
    static readonly string[] Interactions = ["pointer", "keyboard", "touch"];
    static readonly string[] Kinds = ["load", "click"];

    [HttpPost("/_h/ryzon/drops/telemetry")]
    public async Task<IActionResult> Post([FromBody] Body b)
    {
        var me = HttpContext.RequireUser();
        var now = DateTime.UtcNow;
        var w = perUser.AddOrUpdate(me.Id, _ => (now, 1), (_, v) => now - v.Start > TimeSpan.FromMinutes(1) ? (now, 1) : (v.Start, v.N + 1));
        if (w.N > 20) return StatusCode(429);
        if (perUser.Count > 100_000) perUser.Clear();
        static int? Ms(int? v) => v is >= 0 and <= 3_600_000 ? v : null;
        var kind = Kinds.Contains(b.Kind) ? b.Kind! : null;
        if (kind is null || b.ItemId <= 0) return BadRequest();
        var drop = MarketLimiter.DropFor(b.ItemId) ?? await MarketLimiter.DropForDbAsync(db, b.ItemId);
        if (drop is null) return NoContent();
        DateTime? clientNow = b.ClientNow is > 0 and < 32_503_680_000_000 ? DateTimeOffset.FromUnixTimeMilliseconds(b.ClientNow.Value).UtcDateTime : null;
        DropTelemetry.RecordClient(new(drop, b.ItemId, me.Id, kind, now, Ms(b.PageLoadMs),
            Interactions.Contains(b.Interaction) ? b.Interaction : null, Ms(b.InteractionMs),
            b.Visibility is "visible" or "hidden" ? b.Visibility : null, Ms(b.ClickMs), clientNow));
        return NoContent();
    }
}

// Marketplace rate limits + probe recording (requirement 10). One bucket per signed-in session and one per IP, shared by
// every catalog/item/availability/resale/purchase/keyed-link endpoint, so switching endpoints does not reset the count.
// Progressive: over the rate => 429 with Retry-After (slow down); 3 such strikes within 2 minutes => 60 s block.
// Defaults (Market:Requests 150 per user per 10 s, Market:IpRequests 400) are far above a person paging through the
// catalog or refreshing an item page; a script polling availability or walking ids hits them in seconds.
// Runs as the first middleware (IStartupFilter), registered from RateLimits.Add.
public sealed class MarketLimiter(RequestDelegate next, IConfiguration cfg)
{
    static readonly Regex Market = new(@"(^|/)(catalog|bundles|marketplace|marketplace-items|marketplace-sales|economy/v\d/(assets|purchases)|purchases/products|avatar-marketplace-orders|buy/ticket|resale|v1/catalog|v2/search|search/items)(/|$)|/collectibles|/resellers|/resale-data", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    static readonly Regex ItemId = new(@"/(?:catalog|bundles|products|assets|item|items)/(\d{1,19})(?:/|$)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    static readonly Regex Keyed = new(@"^/catalog/\d+/[^/]+/[A-Za-z0-9]{10}/?$", RegexOptions.Compiled);

    sealed class Bucket { public DateTime Start; public int N; public int Strikes; public DateTime StrikeStart; public DateTime BlockedUntil;
        public long LastId; public int Seq; public long PollId; public int PollN; public DateTime PollStart; public int BadKeys; public DateTime BadKeyStart; }
    static readonly ConcurrentDictionary<string, Bucket> buckets = new();
    static readonly TimeSpan Window = TimeSpan.FromSeconds(10), StrikeWindow = TimeSpan.FromMinutes(2), Block = TimeSpan.FromSeconds(60);
    readonly int perUser = Math.Max(10, cfg.GetValue("Market:Requests", 150));
    readonly int perIp = Math.Max(10, cfg.GetValue("Market:IpRequests", 400));
    readonly bool enabled = cfg.GetValue("Market:Enabled", true);

    // Proxy headers are trusted only from the local reverse proxy (Caddy on loopback); of X-Forwarded-For only the LAST
    // entry (the one Caddy appended) counts, so a client can't pick its own bucket or frame another address.
    public static string ClientIp(HttpContext ctx)
    {
        var peer = ctx.Connection.RemoteIpAddress;
        if (peer is null || !System.Net.IPAddress.IsLoopback(peer)) return peer?.ToString() ?? "unknown";
        if (ctx.Request.Headers["CF-Connecting-IP"].FirstOrDefault() is { Length: > 0 } cf) return cf.Trim();
        var xff = string.Join(',', ctx.Request.Headers["X-Forwarded-For"].ToArray()).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return xff.Length > 0 ? xff[^1] : peer.ToString();
    }

    // What an address is billed as: one IPv6 connection owns a whole /64. Logs keep the full address (ClientIp).
    public static string BillingIp(HttpContext ctx)
    {
        var client = ClientIp(ctx);
        if (!System.Net.IPAddress.TryParse(client, out var ip)) return client;
        if (ip.IsIPv4MappedToIPv6) return ip.MapToIPv4().ToString();
        return ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? "v6:" + Convert.ToHexString(ip.GetAddressBytes(), 0, 8) : client;
    }

    // The bucket key for a signed-in browser is a hash of its session cookie (the user id isn't known this early).
    static string? SessionKey(HttpContext ctx)
    {
        var t = ctx.Request.Cookies[SessionService.CookieName] ?? ctx.Request.Cookies[SessionService.ClientCookieName];
        return string.IsNullOrEmpty(t) ? null : "s:" + SessionService.Hash(t)[..24];
    }

    // ---- drop items cache (refreshed by DropTelemetryWorker) ----
    internal static volatile Dictionary<long, (long DropId, bool Protected)> Drops = new();
    public static long? DropFor(long itemId) => Drops.TryGetValue(itemId, out var d) ? d.DropId : null;
    internal static async Task<long?> DropForDbAsync(AppDb db, long itemId)
    {
        try { return (await db.Database.SqlQuery<long>($"""SELECT "Id" AS "Value" FROM drops WHERE "CatalogItemId" = {itemId} ORDER BY "Id" DESC LIMIT 1""").ToListAsync()).Cast<long?>().FirstOrDefault(); }
        catch (Exception) { return null; } // drops table not created yet
    }

    // Wrong/guessed keys: 10 per 10 minutes per session and per IP, then the keyed route answers 429 for that client.
    internal static void KeyFailure(HttpContext ctx)
    {
        var now = DateTime.UtcNow;
        foreach (var k in Keys(ctx))
        {
            var b = buckets.GetOrAdd(k, _ => new Bucket());
            lock (b) { if (now - b.BadKeyStart > TimeSpan.FromMinutes(10)) { b.BadKeyStart = now; b.BadKeys = 0; } b.BadKeys++; }
        }
    }
    public static bool KeyGuessingBlocked(HttpContext ctx) =>
        Keys(ctx).Any(k => buckets.TryGetValue(k, out var b) && b.BadKeys >= 10 && DateTime.UtcNow - b.BadKeyStart < TimeSpan.FromMinutes(10));

    static IEnumerable<string> Keys(HttpContext ctx) { if (SessionKey(ctx) is { } s) yield return s; yield return "ip:" + BillingIp(ctx); }

    public async Task InvokeAsync(HttpContext ctx)
    {
        var path = ctx.Request.Path.Value ?? "";
        if (!enabled || !Market.IsMatch(path) || path.Contains("/drops/telemetry") || ctx.Connection.RemoteIpAddress is { } ip0 && System.Net.IPAddress.IsLoopback(ip0)
            && !ctx.Request.Headers.ContainsKey("CF-Connecting-IP") && !ctx.Request.Headers.ContainsKey("X-Forwarded-For")
            || GameServerCaller.Is(ctx) || path.StartsWith("/__admin", StringComparison.OrdinalIgnoreCase)
            || path.Contains('.') && !path.Contains("/catalog/")) // static files (.js/.css/.png) are not marketplace reads
        { await next(ctx); return; }

        var now = DateTime.UtcNow;
        long? itemId = ItemId.Match(path) is { Success: true } m && long.TryParse(m.Groups[1].Value, out var id) ? id : null;
        var keyed = Keyed.IsMatch(path);
        string? verdict = null; int retry = 0; var firstReject = false;
        foreach (var k in Keys(ctx))
        {
            var b = buckets.GetOrAdd(k, _ => new Bucket());
            var limit = k.StartsWith("ip:") ? perIp : perUser;
            lock (b)
            {
                if (b.BlockedUntil > now) { verdict ??= "blocked"; retry = Math.Max(retry, (int)Math.Ceiling((b.BlockedUntil - now).TotalSeconds)); continue; }
                if (now - b.Start > Window) { b.Start = now; b.N = 0; }
                if (++b.N > limit)
                {
                    if (now - b.StrikeStart > StrikeWindow) { b.StrikeStart = now; b.Strikes = 0; }
                    // One strike per window, not per rejected request.
                    firstReject |= b.N == limit + 1;
                    if (b.N == limit + 1 && ++b.Strikes >= 3) { b.BlockedUntil = now + Block; verdict = "blocked"; retry = (int)Block.TotalSeconds; }
                    else { verdict ??= "slowdown"; retry = Math.Max(retry, (int)Math.Ceiling((b.Start + Window - now).TotalSeconds)); }
                }
            }
        }
        if (verdict is null && keyed && KeyGuessingBlocked(ctx)) { verdict = "key_guessing"; retry = 600; }
        var userId = SessionKey(ctx) is not null && ctx.Request.Cookies[SessionService.CookieName] is { } tok
            && SessionCache.Session(SessionService.Hash(tok)) is { User: { } cu } ? cu.Id : (long?)null;
        if (verdict is not null)
        {
            // Record the first rejection of each window only (the evidence, not a log flood).
            if (firstReject)
                DropTelemetry.RecordProbe(ctx, itemId, userId, "rate_limited", verdict);
            ctx.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            ctx.Response.Headers.RetryAfter = Math.Max(1, retry).ToString();
            return;
        }

        if (itemId is { } item && HttpMethods.IsGet(ctx.Request.Method))
        {
            var b = buckets.GetOrAdd(SessionKey(ctx) ?? "ip:" + BillingIp(ctx), _ => new Bucket());
            string? probe = null, detail = null;
            lock (b)
            {
                // Sequential id walking: 5+ consecutive requests whose ids step by exactly +-1.
                if (item != b.LastId) b.Seq = Math.Abs(item - b.LastId) == 1 ? b.Seq + 1 : 0; // same id again (page + its API calls) keeps the run
                b.LastId = item;
                if (b.Seq is 5 or 20 or 100) { probe = "sequential_ids"; detail = $"{b.Seq} consecutive ids ending at {item}"; }
                // Availability polling: the same item 40+ times in a minute.
                if (b.PollId != item || now - b.PollStart > TimeSpan.FromMinutes(1)) { b.PollId = item; b.PollN = 0; b.PollStart = now; }
                if (++b.PollN is 40 or 120) { probe = "polling"; detail = $"{b.PollN} requests for item {item} within a minute"; }
            }
            if (probe is not null) DropTelemetry.RecordProbe(ctx, item, userId, probe, detail);
            // A protected (unannounced / in-delay) drop id requested without the keyed link.
            if (!keyed && Drops.TryGetValue(item, out var d) && d.Protected) DropTelemetry.RecordProbe(ctx, item, userId, "protected_id", null);
        }
        if (buckets.Count > 200_000) buckets.Clear(); // shortcut: crude memory cap; a sweep by age if this ever trips
        await next(ctx);
    }

    public static void Add(IServiceCollection services)
    {
        services.AddTransient<IStartupFilter, Filter>();
        services.AddHostedService<DropTelemetryWorker>();
    }
    sealed class Filter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> nextApp) => app => { app.UseMiddleware<MarketLimiter>(); nextApp(app); };
    }
}

// Drains the telemetry queue in batches, refreshes the drop item cache every 15 s and runs detection every 60 s.
public class DropTelemetryWorker(IServiceScopeFactory scopes, ILogger<DropTelemetryWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        var nextRefresh = DateTime.MinValue; var nextDetect = DateTime.UtcNow.AddSeconds(20);
        var batch = new List<DropTelemetry.Ev>();
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(stop);
                wait.CancelAfter(TimeSpan.FromSeconds(1));
                try { await DropTelemetry.Queue.Reader.WaitToReadAsync(wait.Token); } catch (OperationCanceledException) when (!stop.IsCancellationRequested) { }
                while (batch.Count < 500 && DropTelemetry.Queue.Reader.TryRead(out var e)) batch.Add(e);
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDb>();
                if (batch.Count > 0) { await DropTelemetry.WriteAsync(db, batch, stop); batch.Clear(); }
                if (DateTime.UtcNow >= nextRefresh) { nextRefresh = DateTime.UtcNow.AddSeconds(15); await RefreshDropsAsync(db, stop); }
                if (DateTime.UtcNow >= nextDetect) { nextDetect = DateTime.UtcNow.AddSeconds(60); await DropDetection.RunAsync(db, stop); }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogWarning(e, "drop telemetry: {Count} event(s) dropped", batch.Count);
                batch.Clear(); // a poison row must not wedge the queue
                await Task.Delay(TimeSpan.FromSeconds(5), stop);
            }
        }
    }

    sealed class DropRow { public long Id { get; set; } public long CatalogItemId { get; set; } public bool Protected { get; set; } }
    static async Task RefreshDropsAsync(AppDb db, CancellationToken stop)
    {
        try
        {
            var rows = await db.Database.SqlQuery<DropRow>($"""
                SELECT DISTINCT ON (d."CatalogItemId") d."Id", d."CatalogItemId",
                       (d."AuthorizedAt" IS NULL OR d."AuthorizedAt" + make_interval(secs => COALESCE(d."VisibilityDelaySeconds", 60)) > now()) AS "Protected"
                FROM drops d ORDER BY d."CatalogItemId", d."Id" DESC
                """).ToListAsync(stop);
            MarketLimiter.Drops = rows.ToDictionary(r => r.CatalogItemId, r => (r.Id, r.Protected));
        }
        catch (Npgsql.PostgresException) { } // drops table not created yet (agent A's schema)
    }
}

// Risk scoring (never bans; staff decide in drop_reviews). Per drop and user, from the server-side evidence above:
//   pre_announcement (CRITICAL)  a purchase committed before the Discord message existed, or with no announcement
//   fast_after_announce          purchase request < 1.5 s (40) / < 5 s (15) after the announcement message time
//   no_page_open                 purchase without ever opening the keyed link (direct API)              (25)
//   fast_after_open              purchase < 700 ms after first opening the keyed page                  (25)
//   no_interaction               committed purchase, but the page reported no pointer/keyboard/touch    (30)
//   no_telemetry                 committed purchase, and the page never reported at all                 (15)
//   key_guessing                 wrong keys for this item (1: 10, 3+: 30)
//   probes                       sequential ids (25), availability polling (20), protected id hits (20),
//                                rate-limited (15) in the 2 h before the drop through 30 min after
//   multi_route                  purchase attempts through 2+ different endpoints                       (15)
//   shared_ip                    other accounts on this drop from the same IP (20, names listed)
// Score >= 60 or critical: highly_suspicious; >= 25: suspicious; else normal. A new row is written only when the
// evidence changes (fingerprint), so the table is an append-only history.
public static class DropDetection
{
    public record Item(string Code, int Points, string Text);
    class DropInfo { public long Id { get; set; } public long CatalogItemId { get; set; } public DateTime? AnnouncedAt { get; set; } }
    class AttemptRow { public long UserId { get; set; } public string Route { get; set; } = ""; public string Outcome { get; set; } = ""; public DateTime ReceivedAt { get; set; } public DateTime? CommittedAt { get; set; } public string? IpHash { get; set; } public string? Username { get; set; } }
    class AccessRow { public long UserId { get; set; } public string Kind { get; set; } = ""; public DateTime At { get; set; } public long? CatalogItemId { get; set; } public string? IpHash { get; set; } }
    class TeleRow { public long UserId { get; set; } public string? ClientInteraction { get; set; } }

    public static async Task RunAsync(AppDb db, CancellationToken stop)
    {
        List<DropInfo> drops;
        try
        {
            drops = await db.Database.SqlQuery<DropInfo>($"""
                SELECT d."Id", d."CatalogItemId", (SELECT min(COALESCE(a."MessageCreatedAt", a."AckAt")) FROM drop_announcements a WHERE a."DropId" = d."Id") AS "AnnouncedAt"
                FROM drops d
                WHERE EXISTS (SELECT 1 FROM drop_purchase_attempts p WHERE p."DropId" = d."Id" AND p."LoggedAt" > now() - interval '7 days')
                   OR EXISTS (SELECT 1 FROM drop_access_events e WHERE e."DropId" = d."Id" AND e."At" > now() - interval '7 days')
                """).ToListAsync(stop);
        }
        catch (Npgsql.PostgresException) { return; } // drops not created yet
        foreach (var d in drops) await ScoreDropAsync(db, d, stop);
        await ScoreProbersAsync(db, stop);
    }

    static async Task ScoreDropAsync(AppDb db, DropInfo d, CancellationToken stop)
    {
        var attempts = await db.Database.SqlQuery<AttemptRow>($"""
            SELECT "UserId", "Route", "Outcome", "ReceivedAt", "CommittedAt", "IpHash", "Username" FROM drop_purchase_attempts WHERE "DropId" = {d.Id} AND "UserId" IS NOT NULL
            """).ToListAsync(stop);
        var anchor = d.AnnouncedAt ?? attempts.Select(a => (DateTime?)a.ReceivedAt).Min() ?? DateTime.UtcNow;
        var from = anchor.AddHours(-2); var to = anchor.AddMinutes(30);
        var access = await db.Database.SqlQuery<AccessRow>($"""
            SELECT "UserId", "Kind", "At", "CatalogItemId", "IpHash" FROM drop_access_events
            WHERE "UserId" IS NOT NULL AND ("DropId" = {d.Id} OR "CatalogItemId" = {d.CatalogItemId} OR "At" BETWEEN {from} AND {to})
            """).ToListAsync(stop);
        var tele = await db.Database.SqlQuery<TeleRow>($"""SELECT "UserId", "ClientInteraction" FROM drop_client_telemetry WHERE "DropId" = {d.Id}""").ToListAsync(stop);

        var onDrop = access.Where(a => a.CatalogItemId == d.CatalogItemId).ToList();
        var users = attempts.Select(a => a.UserId).Concat(onDrop.Select(a => a.UserId)).Distinct();
        var ipsByUser = attempts.Where(a => a.IpHash != null).Select(a => (a.UserId, a.IpHash!)).Concat(onDrop.Where(a => a.IpHash != null).Select(a => (a.UserId, a.IpHash!))).Distinct().ToList();
        foreach (var u in users)
        {
            var ev = new List<Item>(); var critical = false;
            var mine = attempts.Where(a => a.UserId == u).ToList();
            var committed = mine.Where(a => a.Outcome == "committed").OrderBy(a => a.ReceivedAt).FirstOrDefault();
            var firstTry = mine.Where(a => a.Outcome is "committed" or "authorized").OrderBy(a => a.ReceivedAt).FirstOrDefault();
            var opened = onDrop.Where(a => a.UserId == u && a.Kind == "open").Select(a => (DateTime?)a.At).Min();
            if (committed is not null && (d.AnnouncedAt is null || (committed.CommittedAt ?? committed.ReceivedAt) < d.AnnouncedAt))
            { critical = true; ev.Add(new("pre_announcement", 100, d.AnnouncedAt is null ? "Purchase committed with no announcement on record." : $"Purchase committed {Ms(d.AnnouncedAt.Value - (committed.CommittedAt ?? committed.ReceivedAt))} ms BEFORE the announcement.")); }
            if (firstTry is not null && d.AnnouncedAt is { } ann && firstTry.ReceivedAt >= ann)
            {
                var dt = Ms(firstTry.ReceivedAt - ann);
                if (dt < 1500) ev.Add(new("fast_after_announce", 40, $"Purchase request {dt} ms after the announcement."));
                else if (dt < 5000) ev.Add(new("fast_after_announce", 15, $"Purchase request {dt} ms after the announcement."));
            }
            if (firstTry is not null && opened is null) ev.Add(new("no_page_open", 25, "Bought without opening the keyed item page (direct API call)."));
            if (firstTry is not null && opened is { } o && firstTry.ReceivedAt >= o && Ms(firstTry.ReceivedAt - o) < 700)
                ev.Add(new("fast_after_open", 25, $"Purchase {Ms(firstTry.ReceivedAt - o)} ms after first opening the page."));
            if (committed is not null)
            {
                var t = tele.Where(x => x.UserId == u).ToList();
                if (t.Count == 0) ev.Add(new("no_telemetry", 15, "The item page never reported page-load telemetry."));
                else if (t.All(x => x.ClientInteraction is null)) ev.Add(new("no_interaction", 30, "No pointer, keyboard or touch interaction before buying."));
            }
            var bad = onDrop.Count(a => a.UserId == u && a.Kind == "bad_key");
            if (bad > 0) ev.Add(new("key_guessing", bad >= 3 ? 30 : 10, $"{bad} wrong key attempt(s) for this item."));
            var near = access.Where(a => a.UserId == u && a.At >= from && a.At <= to).ToList();
            void Probe(string kind, int pts, string text) { var n = near.Count(a => a.Kind == kind); if (n > 0) ev.Add(new(kind, pts, $"{n}× {text}")); }
            Probe("sequential_ids", 25, "sequential item-id walk");
            Probe("polling", 20, "availability polling burst");
            Probe("protected_id", 20, "request for a protected (unannounced) item id without the key");
            Probe("rate_limited", 15, "rate limited (request bursts)");
            var routes = mine.Select(a => a.Route).Distinct().Count();
            if (routes >= 2) ev.Add(new("multi_route", 15, $"Purchase attempted through {routes} different endpoints."));
            var myIps = ipsByUser.Where(x => x.UserId == u).Select(x => x.Item2).ToHashSet();
            var others = ipsByUser.Where(x => x.UserId != u && myIps.Contains(x.Item2)).Select(x => x.UserId).Distinct().ToList();
            if (others.Count > 0) ev.Add(new("shared_ip", 20, $"Same IP as account(s) {string.Join(", ", others.Take(10))} on this drop."));
            await SaveAsync(db, d.Id, u, ev, critical, stop);
        }
    }

    // Users who probed (id walking, polling, protected ids, limits) in the last 24 h, independent of any one drop.
    static async Task ScoreProbersAsync(AppDb db, CancellationToken stop)
    {
        var rows = await db.Database.SqlQuery<AccessRow>($"""
            SELECT "UserId", "Kind", max("At") AS "At", count(*)::bigint AS "CatalogItemId", NULL::text AS "IpHash" FROM drop_access_events
            WHERE "UserId" IS NOT NULL AND "At" > now() - interval '24 hours' AND "Kind" IN ('sequential_ids', 'polling', 'protected_id', 'rate_limited', 'bad_key')
            GROUP BY "UserId", "Kind"
            """).ToListAsync(stop);
        var pts = new Dictionary<string, int> { ["sequential_ids"] = 25, ["polling"] = 20, ["protected_id"] = 20, ["rate_limited"] = 15, ["bad_key"] = 10 };
        foreach (var g in rows.GroupBy(r => r.UserId))
            await SaveAsync(db, null, g.Key, g.Select(r => new Item(r.Kind, r.CatalogItemId >= 3 ? pts[r.Kind] * 2 : pts[r.Kind], $"{r.CatalogItemId}× {r.Kind.Replace('_', ' ')} in the last 24 h")).ToList(), false, stop);
    }

    static int Ms(TimeSpan t) => (int)Math.Round(t.TotalMilliseconds);

    public static string Classify(int score, bool critical) => critical || score >= 60 ? "highly_suspicious" : score >= 25 ? "suspicious" : "normal";

    static async Task SaveAsync(AppDb db, long? dropId, long userId, List<Item> ev, bool critical, CancellationToken stop)
    {
        var score = ev.Sum(e => e.Points);
        var json = JsonSerializer.Serialize(ev.Select(e => new { code = e.Code, points = e.Points, text = e.Text }));
        var fp = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)))[..16];
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO drop_findings ("DropId", "UserId", "Score", "Classification", "Critical", "Evidence", "Fingerprint")
            VALUES ({dropId}, {userId}, {score}, {Classify(score, critical)}, {critical}, {json}::jsonb, {fp})
            ON CONFLICT (COALESCE("DropId", 0), "UserId", "Fingerprint") DO NOTHING
            """, stop);
    }
}
