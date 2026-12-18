using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site.Value;

// Ryzon Value (value.<domain>): the precomputed market data every Value page and API reads.
// ValueWorker recomputes it from the live economy tables every Value:RefreshSeconds (default 180), writes the summary
// tables below, and swaps ValueStore.Current; pages never aggregate per request.
public static class ValueStore
{
    public const string Schema = """
        CREATE TABLE IF NOT EXISTS value_items (
            "ItemId" bigint PRIMARY KEY, "Name" text NOT NULL, "AssetTypeId" int NOT NULL, "Limited" smallint NOT NULL,
            "Rap" bigint NOT NULL, "Value" bigint NULL, "ValueSource" smallint NOT NULL, "Demand" smallint NULL, "Trend" smallint NULL, "ChangePct" int NULL,
            "BestPrice" bigint NULL, "Listings" int NOT NULL, "Copies" int NOT NULL, "Owners" int NOT NULL, "HoardedCopies" int NOT NULL,
            "TotalQuantity" int NULL, "RemainingQuantity" int NULL, "OriginalPrice" bigint NULL,
            "Sales7d" int NOT NULL, "Sales30d" int NOT NULL, "SalesTotal" int NOT NULL, "LastSaleAt" timestamptz NULL, "Trades30d" int NOT NULL,
            "Favorites" bigint NOT NULL, "Projected" boolean NOT NULL, "Note" text NOT NULL, "CreatedAt" timestamptz NOT NULL, "UpdatedAt" timestamptz NOT NULL);
        CREATE INDEX IF NOT EXISTS ix_value_items_value ON value_items ("Value" DESC NULLS LAST);
        CREATE INDEX IF NOT EXISTS ix_value_items_rap ON value_items ("Rap" DESC);
        CREATE TABLE IF NOT EXISTS value_item_daily (
            "ItemId" bigint NOT NULL, "Day" date NOT NULL, "Rap" bigint NULL, "Value" bigint NULL, "BestPrice" bigint NULL, "Demand" smallint NULL, "Trend" smallint NULL,
            "Sales" int NOT NULL DEFAULT 0, "AvgPrice" bigint NULL, "MinPrice" bigint NULL, "MaxPrice" bigint NULL,
            PRIMARY KEY ("ItemId", "Day"));
        ALTER TABLE value_item_daily ADD COLUMN IF NOT EXISTS "Demand" smallint NULL, ADD COLUMN IF NOT EXISTS "Trend" smallint NULL;
        CREATE INDEX IF NOT EXISTS ix_value_item_daily_day ON value_item_daily ("Day");
        CREATE TABLE IF NOT EXISTS value_players (
            "UserId" bigint PRIMARY KEY, "Value" bigint NOT NULL, "Rap" bigint NOT NULL, "Copies" int NOT NULL, "UniqueItems" int NOT NULL,
            "Public" boolean NOT NULL, "Rank" int NULL, "UpdatedAt" timestamptz NOT NULL);
        CREATE INDEX IF NOT EXISTS ix_value_players_rank ON value_players ("Rank") WHERE "Rank" IS NOT NULL;
        CREATE TABLE IF NOT EXISTS value_player_daily (
            "UserId" bigint NOT NULL, "Day" date NOT NULL, "Value" bigint NOT NULL, "Rap" bigint NOT NULL, PRIMARY KEY ("UserId", "Day"));
        CREATE TABLE IF NOT EXISTS value_overrides (
            "ItemId" bigint PRIMARY KEY REFERENCES catalog_items ("Id") ON DELETE CASCADE,
            "Value" bigint NULL CHECK ("Value" IS NULL OR "Value" >= 0),
            "Demand" smallint NULL CHECK ("Demand" BETWEEN 0 AND 4),
            "Trend" smallint NULL CHECK ("Trend" BETWEEN 0 AND 3),
            "Projected" boolean NOT NULL DEFAULT false, "Note" text NOT NULL DEFAULT '',
            "UpdatedBy" bigint NULL, "UpdatedAt" timestamptz NOT NULL DEFAULT now());
        CREATE INDEX IF NOT EXISTS ix_user_assets_collectible_user ON user_assets ("UserId") WHERE "Collectible";
        CREATE INDEX IF NOT EXISTS ix_resale_sales_created ON resale_sales ("CreatedAt");
        """;

    public static volatile ValueSnapshot? Current;
}

// One value_items row (also the in-memory shape). Property names are the column names (written via jsonb_to_recordset).
public sealed record ValueItem
{
    public long ItemId { get; init; }
    public string Name { get; init; } = "";
    public int AssetTypeId { get; init; }
    public short Limited { get; init; }               // 1 Limited, 2 Limited U
    public long Rap { get; init; }
    public long? Value { get; init; }
    public short ValueSource { get; init; }           // ValueModel.Source*
    public short? Demand { get; init; }               // 0 Terrible .. 4 Amazing
    public short? Trend { get; init; }                // 0 Lowering, 1 Unstable, 2 Stable, 3 Raising
    public int? ChangePct { get; init; }              // recent vs earlier median sale price
    public long? BestPrice { get; init; }
    public int Listings { get; init; }
    public int Copies { get; init; }
    public int Owners { get; init; }
    public int HoardedCopies { get; init; }
    public int? TotalQuantity { get; init; }
    public int? RemainingQuantity { get; init; }
    public long? OriginalPrice { get; init; }
    public int Sales7d { get; init; }
    public int Sales30d { get; init; }
    public int SalesTotal { get; init; }
    public DateTime? LastSaleAt { get; init; }
    public int Trades30d { get; init; }
    public long Favorites { get; init; }
    public bool Projected { get; init; }
    public string Note { get; init; } = "";
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
    public long Worth => Value ?? Rap;                // what a copy counts for in inventory and trade totals
}

public sealed record ValuePlayer(long UserId, string Name, string DisplayName, long Value, long Rap, int Copies, int UniqueItems, bool Public, int? Rank);
public sealed record ValueHolder(long UserId, int Copies);
public sealed record ValueSale(long ItemId, long Price, DateTime At);
public sealed record ValueMarket(int Items, long Copies, long ValueCap, long RapCap, int Sales24h, long Volume24h, int Sales7d, long Volume7d, int Trades24h, int Trades7d, int TradesTotal, int Listings, int Players);

public sealed class ValueSnapshot
{
    public required List<ValueItem> Items { get; init; }
    public required Dictionary<long, ValueItem> ById { get; init; }
    public required Dictionary<long, ValueHolder[]> Holders { get; init; }   // per item, most copies first
    public required Dictionary<long, ValuePlayer> Players { get; init; }
    public required List<ValuePlayer> Leaderboard { get; init; }              // public inventories, by value
    public required List<ValueSale> RecentSales { get; init; }
    public required ValueMarket Market { get; init; }
    public required DateTime BuiltAt { get; init; }
}

// The valuation model. Every number comes from recorded Ryzon sales, listings and copies; when the data is too thin the
// answer is null and the site shows "—". Staff overrides (value_overrides) replace the computed value/demand/trend.
public static class ValueModel
{
    public const short SourceNone = 0, SourceSales = 1, SourceRap = 2, SourceStaff = 3;
    public const int MinSales = 3, SaleWindow = 20, WindowDays = 90, HoardCopies = 3;
    public static readonly string[] DemandNames = ["Terrible", "Low", "Normal", "High", "Amazing"];
    public static readonly string[] TrendNames = ["Lowering", "Unstable", "Stable", "Raising"];

    public static long Median(IReadOnlyCollection<long> xs)
    {
        var s = xs.Order().ToArray();
        var n = s.Length;
        return n % 2 == 1 ? s[n / 2] : (s[n / 2 - 1] + s[n / 2] + 1) / 2;
    }

    // Value = median of the newest 20 sales from the last 90 days (a few manipulated sales can't move a median), when
    // there are at least 3; otherwise the item's RAP if it has ever sold; otherwise unknown. The caller passes at most one
    // sale per pair of accounts in either direction (the newest), so two accounts passing a copy back and forth count once.
    public static (long? Value, short Source) Value(IReadOnlyList<long> recentNewestFirst, long rap, int salesTotal) =>
        recentNewestFirst.Count >= MinSales ? (Median(recentNewestFirst.Take(SaleWindow).ToList()), SourceSales)
        : salesTotal > 0 && rap > 0 ? (rap, SourceRap)
        : (null, SourceNone);

    // Demand from 30-day sales velocity against the number of copies; a market where half the copies are listed is
    // one tier lower. Unknown until the item has sold once.
    public static short? Demand(int sales30, int copies, int listings, int salesTotal)
    {
        if (salesTotal == 0 || copies == 0) return null;
        var turnover = sales30 / (double)copies;
        short tier = sales30 == 0 ? (short)0
            : turnover >= 0.25 && sales30 >= 10 ? (short)4
            : turnover >= 0.10 || sales30 >= 10 ? (short)3
            : turnover >= 0.03 || sales30 >= 4 ? (short)2
            : (short)1;
        return tier > 0 && listings * 2 >= copies ? (short)(tier - 1) : tier;
    }

    // Trend: median price of the last 14 days against the 14-60 days before (2+ sales in each). Prices of the last 30
    // days scattered more than 35% around their median (median absolute deviation) make it Unstable.
    public static (short? Trend, int? ChangePct) Trend(IReadOnlyList<ValueSale> sales, DateTime now)
    {
        var recent = sales.Where(s => s.At >= now.AddDays(-14)).Select(s => s.Price).ToList();
        var prior = sales.Where(s => s.At < now.AddDays(-14) && s.At >= now.AddDays(-60)).Select(s => s.Price).ToList();
        if (recent.Count < 2 || prior.Count < 2) return (null, null);
        var r = Median(recent);
        var p = Median(prior);
        if (p <= 0) return (null, null);
        var change = (r - p) / (double)p;
        var month = sales.Where(s => s.At >= now.AddDays(-30)).Select(s => s.Price).ToList();
        var m = Median(month);
        var mad = month.Count >= 4 && m > 0 ? Median(month.Select(x => Math.Abs(x - m)).ToList()) / (double)m : 0;
        short trend = mad > 0.35 ? (short)1 : change > 0.10 ? (short)3 : change < -0.10 ? (short)0 : (short)2;
        return (trend, (int)Math.Round(change * 100));
    }

    // Runs once at worker start; a failure is logged (the model is plain arithmetic, so this is its test).
    public static void SelfCheck()
    {
        static void Ok(bool c, string what) { if (!c) throw new InvalidOperationException("ValueModel self-check failed: " + what); }
        Ok(Median([5, 1, 3]) == 3 && Median([1, 2, 3, 10]) == 3, "median");
        Ok(Value([100, 110, 90, 10_000], 50, 4) == (105, SourceSales), "value median resists an outlier");
        Ok(Value([100], 80, 1) == (80, SourceRap) && Value([], 0, 0) == (null, SourceNone), "value fallback");
        Ok(Demand(0, 10, 0, 0) is null && Demand(0, 10, 0, 5) == 0 && Demand(30, 100, 0, 30) == 4 && Demand(30, 100, 50, 30) == 3, "demand");
        var now = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        ValueSale S(long p, int daysAgo) => new(1, p, now.AddDays(-daysAgo));
        Ok(Trend([S(120, 1), S(120, 2), S(100, 20), S(100, 30)], now) == (3, 20), "trend raising");
        Ok(Trend([S(100, 1), S(101, 2), S(100, 20), S(100, 30)], now) == (2, 1), "trend stable");
        Ok(Trend([S(100, 1)], now) == (null, null), "trend needs data");
    }
}

public class ValueWorker(IServiceScopeFactory scopes, IConfiguration cfg, ILogger<ValueWorker> log) : BackgroundService
{
    static readonly SemaphoreSlim Wake = new(0, 1);

    // Recompute soon (after a staff override changes).
    public static void Poke() { try { Wake.Release(); } catch (SemaphoreFullException) { } }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        try { ValueModel.SelfCheck(); } catch (Exception e) { log.LogError(e, "Ryzon Value model self-check failed"); }
        var every = TimeSpan.FromSeconds(Math.Clamp(cfg.GetValue("Value:RefreshSeconds", 180), 30, 3600));
        var backfilled = false;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDb>();
                var started = DateTime.UtcNow;
                ValueStore.Current = await ComputeAsync(db, backfilled ? DateTime.UtcNow.Date.AddDays(-2) : new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc), stop);
                backfilled = true;
                log.LogInformation("Ryzon Value: {Items} items, {Players} players in {Ms} ms", ValueStore.Current.Items.Count, ValueStore.Current.Players.Count, (int)(DateTime.UtcNow - started).TotalMilliseconds);
            }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Ryzon Value refresh failed"); }
            try { await Wake.WaitAsync(every, stop); } catch (OperationCanceledException) { }
        }
    }

    internal sealed class ItemRow { public long Id { get; set; } public string Name { get; set; } = ""; public int AssetTypeId { get; set; } public short Limited { get; set; } public long Rap { get; set; } public long? PriceRobux { get; set; } public int? TotalQuantity { get; set; } public int? RemainingQuantity { get; set; } public long FavoriteCount { get; set; } public DateTime CreatedAt { get; set; } }
    internal sealed class HoldingRow { public long ItemId { get; set; } public long UserId { get; set; } public int Copies { get; set; } public int Listed { get; set; } public long? MinPrice { get; set; } }
    internal sealed class SaleRow { public long ItemId { get; set; } public long Price { get; set; } public DateTime At { get; set; } public long SellerId { get; set; } public long BuyerId { get; set; } }
    internal sealed class CountRow { public long ItemId { get; set; } public int Count { get; set; } public DateTime? Last { get; set; } }
    internal sealed class OverrideRow { public long ItemId { get; set; } public long? Value { get; set; } public short? Demand { get; set; } public short? Trend { get; set; } public bool Projected { get; set; } public string Note { get; set; } = ""; }
    internal sealed class TradeTotals { public int Day { get; set; } public int Week { get; set; } public int Total { get; set; } }

    // shortcut: loads every limited, holding and 90-day sale into memory each run; fine for tens of thousands of rows,
    // move the per-item aggregates into SQL if resale_sales grows past a few million rows a quarter.
    static async Task<ValueSnapshot> ComputeAsync(AppDb db, DateTime historySince, CancellationToken stop)
    {
        var now = DateTime.UtcNow;
        var since90 = now.AddDays(-ValueModel.WindowDays);
        var items = await db.Database.SqlQueryRaw<ItemRow>("""
            SELECT "Id", "Name", "AssetTypeId", (CASE WHEN "Limited" > 0 THEN "Limited" ELSE 1 END)::smallint AS "Limited", "RecentAveragePrice" AS "Rap", "PriceRobux", "TotalQuantity", "RemainingQuantity", "FavoriteCount", "CreatedAt"
            FROM catalog_items WHERE ("Limited" > 0 OR "TotalQuantity" IS NOT NULL) AND "TakenDownAt" IS NULL
            """).ToListAsync(stop);
        var hidden = await DropGate.HiddenIdsAsync(db);   // unannounced drops look nonexistent here too
        items.RemoveAll(i => hidden.Contains(i.Id));
        var holdings = await db.Database.SqlQueryRaw<HoldingRow>("""
            SELECT "CatalogItemId" AS "ItemId", "UserId", count(*)::int AS "Copies", count("ResalePrice")::int AS "Listed", min("ResalePrice") AS "MinPrice"
            FROM user_assets WHERE "Collectible" AND "UserId" > 0 GROUP BY 1, 2
            """).ToListAsync(stop);
        var sales = await db.Database.SqlQuery<SaleRow>($"""
            SELECT "CatalogItemId" AS "ItemId", "Price", "CreatedAt" AS "At", "SellerId", "BuyerId" FROM resale_sales WHERE "CreatedAt" >= {since90} ORDER BY "CreatedAt" DESC
            """).ToListAsync(stop);
        var totals = (await db.Database.SqlQueryRaw<CountRow>("""
            SELECT "CatalogItemId" AS "ItemId", count(*)::int AS "Count", max("CreatedAt") AS "Last" FROM resale_sales GROUP BY 1
            """).ToListAsync(stop)).ToDictionary(r => r.ItemId);
        var since30 = now.AddDays(-30);
        var trades = (await db.Database.SqlQuery<CountRow>($"""
            SELECT ua."CatalogItemId" AS "ItemId", count(*)::int AS "Count", max(t."UpdatedAt") AS "Last"
            FROM trade_items ti JOIN trades t ON t."Id" = ti."TradeId" JOIN user_assets ua ON ua."Id" = ti."UserAssetId"
            WHERE t."Status" = 1 AND t."UpdatedAt" >= {since30} GROUP BY 1
            """).ToListAsync(stop)).ToDictionary(r => r.ItemId, r => r.Count);
        var day = now.AddDays(-1);
        var week = now.AddDays(-7);
        var tradeTotals = (await db.Database.SqlQuery<TradeTotals>($"""
            SELECT count(*) FILTER (WHERE "UpdatedAt" >= {day})::int AS "Day", count(*) FILTER (WHERE "UpdatedAt" >= {week})::int AS "Week", count(*)::int AS "Total"
            FROM trades WHERE "Status" = 1
            """).ToListAsync(stop)).First();
        var overrides = (await db.Database.SqlQueryRaw<OverrideRow>("""SELECT "ItemId", "Value", "Demand", "Trend", "Projected", "Note" FROM value_overrides""").ToListAsync(stop)).ToDictionary(o => o.ItemId);
        var recentSales = (await db.Database.SqlQueryRaw<SaleRow>("""
            SELECT s."CatalogItemId" AS "ItemId", s."Price", s."CreatedAt" AS "At", s."SellerId", s."BuyerId" FROM resale_sales s
            JOIN catalog_items i ON i."Id" = s."CatalogItemId" AND i."TakenDownAt" IS NULL AND (i."Limited" > 0 OR i."TotalQuantity" IS NOT NULL) ORDER BY s."Id" DESC LIMIT 40
            """).ToListAsync(stop)).Select(s => new ValueSale(s.ItemId, s.Price, s.At)).ToList();

        var salesBy = sales.GroupBy(s => s.ItemId).ToDictionary(g => g.Key, g => g.Select(s => new ValueSale(s.ItemId, s.Price, s.At)).ToList());
        // Value and trend see one sale per pair of accounts, either direction (the newest; sales are newest first): a copy passed back and forth between two accounts counts once.
        var pricedBy = sales.GroupBy(s => s.ItemId).ToDictionary(g => g.Key, g => g.DistinctBy(s => (Math.Min(s.SellerId, s.BuyerId), Math.Max(s.SellerId, s.BuyerId))).Select(s => new ValueSale(s.ItemId, s.Price, s.At)).ToList());
        var holdBy = holdings.GroupBy(h => h.ItemId).ToDictionary(g => g.Key, g => g.ToList());
        var list = new List<ValueItem>(items.Count);
        foreach (var i in items)
        {
            var h = holdBy.GetValueOrDefault(i.Id) ?? [];
            var s = salesBy.GetValueOrDefault(i.Id) ?? [];
            var total = totals.GetValueOrDefault(i.Id);
            var copies = h.Sum(x => x.Copies);
            var listings = h.Sum(x => x.Listed);
            var priced = pricedBy.GetValueOrDefault(i.Id) ?? [];
            var (value, source) = ValueModel.Value(priced.Select(x => x.Price).ToList(), i.Rap, total?.Count ?? 0);
            var sales30 = s.Count(x => x.At >= since30);
            var demand = ValueModel.Demand(sales30, copies, listings, total?.Count ?? 0);
            var (trend, change) = ValueModel.Trend(priced, now);
            var o = overrides.GetValueOrDefault(i.Id);
            list.Add(new ValueItem
            {
                ItemId = i.Id, Name = i.Name, AssetTypeId = i.AssetTypeId, Limited = i.Limited, Rap = i.Rap,
                Value = o?.Value ?? value, ValueSource = o?.Value is not null ? ValueModel.SourceStaff : source,
                Demand = o?.Demand ?? demand, Trend = o?.Trend ?? trend, ChangePct = change,
                BestPrice = h.Where(x => x.MinPrice is not null).Min(x => x.MinPrice), Listings = listings,
                Copies = copies, Owners = h.Count, HoardedCopies = h.Where(x => x.Copies >= ValueModel.HoardCopies).Sum(x => x.Copies),
                TotalQuantity = i.TotalQuantity, RemainingQuantity = i.RemainingQuantity, OriginalPrice = i.PriceRobux,
                Sales7d = s.Count(x => x.At >= week), Sales30d = sales30, SalesTotal = total?.Count ?? 0, LastSaleAt = total?.Last,
                Trades30d = trades.GetValueOrDefault(i.Id), Favorites = i.FavoriteCount,
                Projected = o?.Projected ?? false, Note = o?.Note ?? "", CreatedAt = i.CreatedAt, UpdatedAt = now,
            });
        }
        var byId = list.ToDictionary(x => x.ItemId);

        // Players: every holder of a limited still listed above. Inventories that aren't visible to everyone get no
        // rank and are never named on Value pages.
        var userIds = holdings.Select(h => h.UserId).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id))
            .Select(u => new User { Id = u.Id, Username = u.Username, DisplayName = u.DisplayName, InventoryPublic = u.InventoryPublic, Settings = u.Settings }).ToListAsync(stop);
        var players = new List<ValuePlayer>(users.Count);
        var holdByUser = holdings.Where(h => byId.ContainsKey(h.ItemId)).GroupBy(h => h.UserId).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var u in users)
        {
            if (!holdByUser.TryGetValue(u.Id, out var hs)) continue;
            var visible = u.InventoryPublic && Privacy.Setting(u, "whoCanSeeMyInventory") is null or "All" or "AllUsers" or "Everyone";
            players.Add(new ValuePlayer(u.Id, u.Username, u.DisplayName, hs.Sum(x => x.Copies * byId[x.ItemId].Worth), hs.Sum(x => x.Copies * byId[x.ItemId].Rap),
                hs.Sum(x => x.Copies), hs.Count, visible, null));
        }
        var board = players.Where(p => p.Public && p.Value > 0).OrderByDescending(p => p.Value).ThenByDescending(p => p.Rap).ThenBy(p => p.UserId)
            .Select((p, n) => p with { Rank = n + 1 }).ToList();
        var ranked = board.ToDictionary(p => p.UserId);
        var playerMap = players.ToDictionary(p => p.UserId, p => ranked.GetValueOrDefault(p.UserId) ?? p);
        var holders = holdBy.Where(kv => byId.ContainsKey(kv.Key))
            .ToDictionary(kv => kv.Key, kv => kv.Value.OrderByDescending(x => x.Copies).ThenBy(x => x.UserId).Select(x => new ValueHolder(x.UserId, x.Copies)).ToArray());

        var sales24 = sales.Where(s => s.At >= day).ToList();
        var sales7 = sales.Where(s => s.At >= week).ToList();
        var market = new ValueMarket(list.Count, list.Sum(x => (long)x.Copies), list.Sum(x => x.Copies * x.Worth), list.Sum(x => x.Copies * x.Rap),
            sales24.Count, sales24.Sum(s => s.Price), sales7.Count, sales7.Sum(s => s.Price),
            tradeTotals.Day, tradeTotals.Week, tradeTotals.Total, list.Sum(x => x.Listings), board.Count);

        await PersistAsync(db, list, playerMap.Values, historySince, now, stop);
        return new ValueSnapshot
        {
            Items = list, ById = byId, Holders = holders, Players = playerMap, Leaderboard = board,
            RecentSales = recentSales.Where(s => byId.ContainsKey(s.ItemId)).ToList(), Market = market, BuiltAt = now,
        };
    }

    static async Task PersistAsync(AppDb db, List<ValueItem> items, IEnumerable<ValuePlayer> players, DateTime historySince, DateTime now, CancellationToken stop)
    {
        var itemsJson = new NpgsqlParameter("items", NpgsqlTypes.NpgsqlDbType.Jsonb) { Value = JsonSerializer.Serialize(items) };
        var playersJson = new NpgsqlParameter("players", NpgsqlTypes.NpgsqlDbType.Jsonb) { Value = JsonSerializer.Serialize(players.Select(p => new { p.UserId, p.Value, p.Rap, p.Copies, p.UniqueItems, p.Public, p.Rank, UpdatedAt = now })) };
        await using var tx = await db.Database.BeginTransactionAsync(stop);
        await db.Database.ExecuteSqlRawAsync("""
            DELETE FROM value_items WHERE "ItemId" NOT IN (SELECT ("e"->>'ItemId')::bigint FROM jsonb_array_elements(@items) e);
            INSERT INTO value_items SELECT * FROM jsonb_populate_recordset(NULL::value_items, @items)
            ON CONFLICT ("ItemId") DO UPDATE SET "Name" = EXCLUDED."Name", "AssetTypeId" = EXCLUDED."AssetTypeId", "Limited" = EXCLUDED."Limited", "Rap" = EXCLUDED."Rap",
                "Value" = EXCLUDED."Value", "ValueSource" = EXCLUDED."ValueSource", "Demand" = EXCLUDED."Demand", "Trend" = EXCLUDED."Trend", "ChangePct" = EXCLUDED."ChangePct",
                "BestPrice" = EXCLUDED."BestPrice", "Listings" = EXCLUDED."Listings", "Copies" = EXCLUDED."Copies", "Owners" = EXCLUDED."Owners", "HoardedCopies" = EXCLUDED."HoardedCopies",
                "TotalQuantity" = EXCLUDED."TotalQuantity", "RemainingQuantity" = EXCLUDED."RemainingQuantity", "OriginalPrice" = EXCLUDED."OriginalPrice",
                "Sales7d" = EXCLUDED."Sales7d", "Sales30d" = EXCLUDED."Sales30d", "SalesTotal" = EXCLUDED."SalesTotal", "LastSaleAt" = EXCLUDED."LastSaleAt", "Trades30d" = EXCLUDED."Trades30d",
                "Favorites" = EXCLUDED."Favorites", "Projected" = EXCLUDED."Projected", "Note" = EXCLUDED."Note", "CreatedAt" = EXCLUDED."CreatedAt", "UpdatedAt" = EXCLUDED."UpdatedAt";
            INSERT INTO value_item_daily ("ItemId", "Day", "Rap", "Value", "BestPrice", "Demand", "Trend")
            SELECT "ItemId", (now() AT TIME ZONE 'UTC')::date, "Rap", "Value", "BestPrice", "Demand", "Trend" FROM jsonb_populate_recordset(NULL::value_items, @items)
            ON CONFLICT ("ItemId", "Day") DO UPDATE SET "Rap" = EXCLUDED."Rap", "Value" = EXCLUDED."Value", "BestPrice" = EXCLUDED."BestPrice", "Demand" = EXCLUDED."Demand", "Trend" = EXCLUDED."Trend";
            DELETE FROM value_players WHERE "UserId" NOT IN (SELECT ("e"->>'UserId')::bigint FROM jsonb_array_elements(@players) e);
            INSERT INTO value_players SELECT * FROM jsonb_populate_recordset(NULL::value_players, @players)
            ON CONFLICT ("UserId") DO UPDATE SET "Value" = EXCLUDED."Value", "Rap" = EXCLUDED."Rap", "Copies" = EXCLUDED."Copies", "UniqueItems" = EXCLUDED."UniqueItems",
                "Public" = EXCLUDED."Public", "Rank" = EXCLUDED."Rank", "UpdatedAt" = EXCLUDED."UpdatedAt";
            INSERT INTO value_player_daily ("UserId", "Day", "Value", "Rap")
            SELECT "UserId", (now() AT TIME ZONE 'UTC')::date, "Value", "Rap" FROM jsonb_populate_recordset(NULL::value_players, @players) WHERE "Public"
            ON CONFLICT ("UserId", "Day") DO UPDATE SET "Value" = EXCLUDED."Value", "Rap" = EXCLUDED."Rap";
            """, [itemsJson, playersJson], stop);
        // Daily sale aggregates straight from resale_sales: all history on the first run of a process, then the last 2 days.
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO value_item_daily ("ItemId", "Day", "Sales", "AvgPrice", "MinPrice", "MaxPrice")
            SELECT "CatalogItemId", ("CreatedAt" AT TIME ZONE 'UTC')::date, count(*), round(avg("Price"))::bigint, min("Price"), max("Price")
            FROM resale_sales WHERE "CreatedAt" >= {historySince} GROUP BY 1, 2
            ON CONFLICT ("ItemId", "Day") DO UPDATE SET "Sales" = EXCLUDED."Sales", "AvgPrice" = EXCLUDED."AvgPrice", "MinPrice" = EXCLUDED."MinPrice", "MaxPrice" = EXCLUDED."MaxPrice"
            """, stop);
        await tx.CommitAsync(stop);
    }
}
