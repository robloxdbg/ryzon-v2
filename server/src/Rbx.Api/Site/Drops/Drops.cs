using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// Anti-sniping core (docs/expansion/ANTISNIPE.md). A "drop" is one protected release of a catalog item. While an item has a
// live drop (any state but Cancelled) it can only be bought through DropGate: state PurchasingAuthorized + the release's
// private key (until VisibilityDelaySeconds after authorization; then the normal link works too) + donator eligibility for donator drops. Until announced (and for VisibilityDelaySeconds after authorization)
// the item is hidden from every discovery endpoint and looks nonexistent. Keys: 10 chars [A-Za-z0-9] from a CSPRNG, only
// their HMAC-SHA256 (secret Drops:KeySecret, else generated once into drop_settings) is stored; never logged.
public enum DropState { Draft, Prepared, Locked, AwaitingAnnouncement, Announced, PurchasingAuthorized, SoldOut, Cancelled }

public record DropRow(long Id, long CatalogItemId, string Type, int State, string? KeyHash, DateTime? KeyCreatedAt, DateTime? KeyRevokedAt,
    int VisibilityDelaySeconds, DateTime? LimitedAt, DateTime? AuthorizedAt, long CreatedBy, DateTime CreatedAt, DateTime UpdatedAt, bool Fairness)
{
    public DropState S => (DropState)State;
    public bool KeyLive => KeyHash is not null && KeyRevokedAt is null;
}

public static class Drops
{
    public const string Schema = """
        CREATE TABLE IF NOT EXISTS drop_settings ("Key" text PRIMARY KEY, "Value" text NOT NULL);
        CREATE TABLE IF NOT EXISTS drops (
            "Id" bigserial PRIMARY KEY,
            "CatalogItemId" bigint NOT NULL REFERENCES catalog_items("Id") ON DELETE CASCADE,
            "Type" text NOT NULL DEFAULT 'normal' CHECK ("Type" IN ('normal','donator')),
            "State" smallint NOT NULL DEFAULT 0,
            "KeyHash" text NULL,
            "KeyCreatedAt" timestamptz NULL,
            "KeyRevokedAt" timestamptz NULL,
            "VisibilityDelaySeconds" int NOT NULL DEFAULT 60,
            "LimitedAt" timestamptz NULL,
            "AuthorizedAt" timestamptz NULL,
            "CreatedBy" bigint NOT NULL,
            "CreatedAt" timestamptz NOT NULL DEFAULT now(),
            "UpdatedAt" timestamptz NOT NULL DEFAULT now(),
            "Fairness" boolean NOT NULL DEFAULT false);
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_drops_KeyHash" ON drops ("KeyHash") WHERE "KeyHash" IS NOT NULL;
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_drops_live_item" ON drops ("CatalogItemId") WHERE "State" <> 7;
        CREATE TABLE IF NOT EXISTS drop_announcements (
            "Id" bigserial PRIMARY KEY,
            "DropId" bigint NOT NULL REFERENCES drops("Id") ON DELETE CASCADE,
            "GuildId" bigint NOT NULL,
            "ChannelId" bigint NOT NULL,
            "MessageId" bigint NOT NULL UNIQUE,
            "MessageCreatedAt" timestamptz NULL,
            "BotReceivedAt" timestamptz NULL,
            "ServerReceivedAt" timestamptz NOT NULL DEFAULT now(),
            "AckAt" timestamptz NULL,
            "ClockOffsetMs" bigint NULL);
        CREATE INDEX IF NOT EXISTS "IX_drop_announcements_DropId" ON drop_announcements ("DropId");
        """;

    const string Cols = """ "Id","CatalogItemId","Type","State","KeyHash","KeyCreatedAt","KeyRevokedAt","VisibilityDelaySeconds","LimitedAt","AuthorizedAt","CreatedBy","CreatedAt","UpdatedAt","Fairness" """;

    // Allowed moves; anything not listed is refused. Cancelled is reachable from every non-terminal state.
    static readonly Dictionary<DropState, DropState[]> Next = new()
    {
        [DropState.Draft] = [DropState.Prepared],
        [DropState.Prepared] = [DropState.Locked],
        [DropState.Locked] = [DropState.AwaitingAnnouncement, DropState.Prepared],
        [DropState.AwaitingAnnouncement] = [DropState.Announced, DropState.Locked],   // back to Locked = announcement failed
        [DropState.Announced] = [DropState.PurchasingAuthorized],
        [DropState.PurchasingAuthorized] = [DropState.SoldOut],
    };
    public static bool CanMove(DropState from, DropState to) =>
        to == DropState.Cancelled ? from is not (DropState.SoldOut or DropState.Cancelled) : Next.TryGetValue(from, out var n) && n.Contains(to);

    public static async Task<DropRow?> GetAsync(AppDb db, long dropId) =>
        (await db.Database.SqlQueryRaw<DropRow>($"""SELECT {Cols} FROM drops WHERE "Id" = @p0""", new Npgsql.NpgsqlParameter("p0", dropId)).ToListAsync()).FirstOrDefault();

    // The item's live (non-cancelled) drop, straight from the database (security checks never use a cache).
    public static async Task<DropRow?> LiveForItemAsync(AppDb db, long itemId) =>
        (await db.Database.SqlQueryRaw<DropRow>($"""SELECT {Cols} FROM drops WHERE "CatalogItemId" = @p0 AND "State" <> 7""", new Npgsql.NpgsqlParameter("p0", itemId)).ToListAsync()).FirstOrDefault();

    // Drop whose live key is `key` (bot links carry it). Null when unknown/revoked.
    public static async Task<DropRow?> ByKeyAsync(AppDb db, string? key)
    {
        if (!WellFormed(key)) return null;
        var h = await HashAsync(db, key!);
        return (await db.Database.SqlQueryRaw<DropRow>($"""SELECT {Cols} FROM drops WHERE "KeyHash" = @p0 AND "KeyRevokedAt" IS NULL AND "State" <> 7""", new Npgsql.NpgsqlParameter("p0", h)).ToListAsync()).FirstOrDefault();
    }

    // Conditional state change (UPDATE ... WHERE State = from): true when it happened. Stamps AuthorizedAt on authorization.
    public static async Task<bool> MoveAsync(AppDb db, long dropId, DropState from, DropState to)
    {
        if (!CanMove(from, to)) return false;
        var n = await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE drops SET "State" = {(int)to}, "UpdatedAt" = now(),
              "AuthorizedAt" = CASE WHEN {(int)to} = 5 THEN now() ELSE "AuthorizedAt" END
            WHERE "Id" = {dropId} AND "State" = {(int)from}
            """);
        Invalidate();
        return n == 1;
    }


    // PurchasingAuthorized -> SoldOut once the item has no stock left. True when it moved.
    public static async Task<bool> SettleSoldOutAsync(AppDb db, long dropId)
    {
        var n = await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE drops d SET "State" = 6, "UpdatedAt" = now() FROM catalog_items i
            WHERE d."Id" = {dropId} AND d."State" = 5 AND i."Id" = d."CatalogItemId" AND i."RemainingQuantity" = 0
            """);
        if (n == 1) Invalidate();
        return n == 1;
    }
    // ---- keys ----
    const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
    public static string NewKey() => RandomNumberGenerator.GetString(Alphabet, 10);
    public static bool WellFormed(string? k) => k is { Length: 10 } && k.All(char.IsAsciiLetterOrDigit);

    static byte[]? secret;
    static readonly SemaphoreSlim SecretLock = new(1, 1);
    static async Task<byte[]> SecretAsync(AppDb db)
    {
        if (secret is not null) return secret;
        await SecretLock.WaitAsync();
        try
        {
            if (secret is not null) return secret;
            var cfg = Environment.GetEnvironmentVariable("Drops__KeySecret");
            if (string.IsNullOrWhiteSpace(cfg))
            {
                var fresh = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
                await db.Database.ExecuteSqlInterpolatedAsync($"""INSERT INTO drop_settings ("Key","Value") VALUES ('KeySecret', {fresh}) ON CONFLICT DO NOTHING""");
                cfg = await db.Database.SqlQuery<string>($"""SELECT "Value" FROM drop_settings WHERE "Key" = 'KeySecret'""").SingleAsync();
            }
            return secret = Encoding.UTF8.GetBytes(cfg);
        }
        finally { SecretLock.Release(); }
    }
    public static async Task<string> HashAsync(AppDb db, string key) => Convert.ToHexString(HMACSHA256.HashData(await SecretAsync(db), Encoding.UTF8.GetBytes(key)));

    public static async Task<bool> KeyMatchesAsync(AppDb db, DropRow d, string? key)
    {
        if (!d.KeyLive || !WellFormed(key)) return false;
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(await HashAsync(db, key!)), Encoding.ASCII.GetBytes(d.KeyHash!));
    }

    // Full official URL for a key (only ever returned once, to the admin who generated it).
    // The admin host (admin.<site>) serves this API, so the link points at the main site's host.
    public static string Url(HttpContext http, long itemId, string name, string key)
    {
        var host = http.Request.Host.Value ?? "";
        if (host.StartsWith("admin.", StringComparison.OrdinalIgnoreCase)) host = host[6..];
        // Behind Caddy the app sees http; public links are always https except on local hosts.
        var scheme = host.Contains("localhost", StringComparison.OrdinalIgnoreCase) || host.StartsWith("127.") ? http.Request.Scheme : "https";
        return $"{scheme}://{host}/catalog/{itemId}/{Slug(name)}/{key}";
    }
    public static string Slug(string name)
    {
        var s = new string(name.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
        while (s.Contains("--")) s = s.Replace("--", "-");
        return s.Length == 0 ? "item" : s;
    }

    // ---- discovery map: item id -> time it may appear in discovery (MaxValue = not yet). Rebuilt from the DB on every
    // drop write (in-process) and at least every 5 s, so state changes by other code paths are picked up quickly.
    internal static volatile Dictionary<long, DateTime>? hidden;
    static DateTime loadedAt;
    public static void Invalidate() => invalidatedAt = DateTime.UtcNow;

    public record HideRow(long CatalogItemId, int State, DateTime? AuthorizedAt, int VisibilityDelaySeconds);
    static FormattableString HideSql => $"""SELECT "CatalogItemId","State","AuthorizedAt","VisibilityDelaySeconds" FROM drops WHERE "State" NOT IN (6, 7)""";
    // A load that started before the last Invalidate() never counts as fresh.
    static bool Fresh => hidden is not null && loadedAt > invalidatedAt && DateTime.UtcNow - loadedAt < TimeSpan.FromSeconds(5);
    static DateTime invalidatedAt;
    public static async Task LoadAsync(AppDb db)
    {
        if (Fresh) return;
        var started = DateTime.UtcNow;
        Set(await db.Database.SqlQuery<HideRow>(HideSql).ToListAsync(), started);
    }
    public static void Load(AppDb db)
    {
        if (Fresh) return;
        var started = DateTime.UtcNow;
        Set(db.Database.SqlQuery<HideRow>(HideSql).ToList(), started);
    }
    static void Set(List<HideRow> rows, DateTime started) { hidden = rows.ToDictionary(r => r.CatalogItemId, RevealAt); loadedAt = started; }
    internal static DateTime RevealAt(HideRow r) =>
        r.State == (int)DropState.PurchasingAuthorized && r.AuthorizedAt is { } at ? at.ToUniversalTime().AddSeconds(r.VisibilityDelaySeconds) : DateTime.MaxValue;
}

public static class DropGate
{
    // What every blocked buyer sees: hidden items look nonexistent, visible ones simply not for sale.
    static ApiException Missing() => ApiException.NotFound("Item not found.");
    static ApiException Unavailable() => ApiException.BadRequest(1, "This item is not currently for sale.");
    public const string KeyHeader = "X-Drop-Key";

    // Wrong-key tally (8 per account, 50 per IP so a shared IP/CGNAT is not locked out, 10-minute window). A valid key always
    // passes; failures past the limit are reported as key_throttled (telemetry), and C's MarketLimiter 429s guessers.
    static readonly ConcurrentDictionary<string, (DateTime Start, int Bad)> Bad = new();
    static bool Throttled(string k, int max) => Bad.TryGetValue(k, out var v) && DateTime.UtcNow - v.Start < TimeSpan.FromMinutes(10) && v.Bad >= max;
    static void Fail(string k) => Bad.AddOrUpdate(k, _ => (DateTime.UtcNow, 1), (_, v) => DateTime.UtcNow - v.Start >= TimeSpan.FromMinutes(10) ? (DateTime.UtcNow, 1) : (v.Start, v.Bad + 1));

    // Called by EVERY purchase path before charging. key may be null (then the X-Drop-Key header is used).
    // Returns null if allowed, else an ApiException to throw. Last reason kept in http.Items["drop.block"] for telemetry.
    public static async Task<ApiException?> CheckPurchaseAsync(AppDb db, HttpContext http, long userId, long catalogItemId, string? key)
    {
        http.Items.Remove("drop.id"); http.Items.Remove("drop.block");   // the cart calls Purchase once per line on one request
        var d = await Drops.LiveForItemAsync(db, catalogItemId);
        // Sold out under a drop: the drop is over (resale is free to work). Settled by the purchase that took the last unit;
        // this catches anything else. Never inside a purchase transaction (a rollback would undo it).
        if (d is { S: DropState.PurchasingAuthorized } && db.Database.CurrentTransaction is null && await Drops.SettleSoldOutAsync(db, d.Id)) return null;
        if (d is null || d.S == DropState.SoldOut) return null;
        var hiddenNow = await HiddenFromDiscoveryAsync(db, catalogItemId);
        ApiException Block(string why) { http.Items["drop.block"] = why; http.Items["drop.id"] = d.Id; return hiddenNow ? Missing() : Unavailable(); }
        if (d.S != DropState.PurchasingAuthorized) return Block("not_authorized:" + d.S);
        key ??= http.Request.Headers[KeyHeader].FirstOrDefault();
        var ip = "ip:" + MarketLimiter.BillingIp(http);
        var acct = "u:" + userId;
        var throttled = Throttled(acct, 8) || Throttled(ip, 50);
        // Once the delay is over the item is public: the normal link buys it without a key (unless staff revoked the key).
        var open = d.KeyLive && DateTime.UtcNow >= Drops.RevealAt(new(d.CatalogItemId, d.State, d.AuthorizedAt, d.VisibilityDelaySeconds));
        if (!open && !await Drops.KeyMatchesAsync(db, d, key))
        {
            if (!string.IsNullOrEmpty(key)) { Fail(acct); Fail(ip); }
            return Block(string.IsNullOrEmpty(key) ? "no_key" : throttled ? "key_throttled" : d.KeyLive ? "bad_key" : "key_revoked");
        }
        if (d.Type == "donator" && (await Donors.PerksAsync(db, userId)).TotalCents < DonatorMinCents()) return Block("not_donator");
        http.Items["drop.id"] = d.Id;
        return null;
    }
    static long DonatorMinCents() => long.TryParse(Environment.GetEnvironmentVariable("Drops__DonatorMinCents"), out var c) && c > 0 ? c : 1;

    // True during the visibility delay or before announcement (no key involved). Cached map, refreshed every few seconds.
    public static async Task<bool> HiddenFromDiscoveryAsync(AppDb db, long catalogItemId)
    {
        await Drops.LoadAsync(db);
        return Drops.hidden!.TryGetValue(catalogItemId, out var at) && DateTime.UtcNow < at;
    }

    // Filter for catalog queries (interface for teammates). Before the map is loaded it knows nothing: prefer the db overload.
    public static IQueryable<CatalogItem> Discoverable(IQueryable<CatalogItem> q, DateTime nowUtc)
    {
        var ids = HiddenIds(nowUtc);
        return ids.Count == 0 ? q : q.Where(i => !ids.Contains(i.Id));
    }
    public static List<long> HiddenIds(DateTime nowUtc) => Drops.hidden is { } h ? h.Where(p => nowUtc < p.Value).Select(p => p.Key).ToList() : [];
    public static async Task<List<long>> HiddenIdsAsync(AppDb db) { await Drops.LoadAsync(db); return HiddenIds(DateTime.UtcNow); }

    // Same filter, loading/refreshing the map first (sync: Visible(db)-style helpers aren't async). Use in list/search queries.
    public static IQueryable<CatalogItem> Discoverable(AppDb db, IQueryable<CatalogItem> q) { Drops.Load(db); return Discoverable(q, DateTime.UtcNow); }

    // Hidden ids for THIS request: the item whose live key is in X-Drop-Key (the keyed item page) is visible to it.
    // Use in single-item / batch detail endpoints the item page calls.
    public static async Task<List<long>> HiddenForAsync(AppDb db, HttpContext http)
    {
        var ids = await HiddenIdsAsync(db);
        if (ids.Count == 0) return ids;
        if (await Drops.ByKeyAsync(db, http.Request.Headers[KeyHeader].FirstOrDefault()) is { } d) ids.Remove(d.CatalogItemId);
        return ids;
    }
    // One item by its id: also hidden while it awaits review or is taken down, except from its creator, its owners and staff.
    public static async Task<bool> HiddenForAsync(AppDb db, HttpContext http, long itemId) =>
        (await HiddenForAsync(db, http)).Contains(itemId) || (await LandingAssetsController.HeldFromAsync(http, db, [itemId])).Count > 0;
}
