using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Site;

// Profile "More" sales statistics, counted from the BUYER's ledger row, because it is the only record that exists for
// every completed sale with its gross price:
// - primary sales (catalog items, bundles, game passes, developer products) write one buyer `transactions` row
//   Kind 0 (Purchase), Amount = -price paid, CounterpartyUserId = the creator OR CounterpartyGroupId = the owning group;
// - Limited resales write one buyer row Kind 7 (ResalePurchase), CounterpartyUserId = the seller.
// The seller-side records can't be used alone: sale_payouts only exists since 2026-12-07 and has no gross price, group
// sales had no seller row before it, and a 1 R$ sale pays out floor(0.7) = 0 so it has no payout/Sale row at all.
// One buyer row = one sale, so nothing is double counted (a row has a user OR a group counterparty, never both).
// Excluded: free/creator-copy acquisitions (no row), Kind 0 rows without a counterparty (username change, UGC fee),
// the group-creation fee (Kind 0 to the new group, Description "Group creation: …"), dev fixtures (Source 1), and
// self-dealing (buyer = the seller the sale is attributed to). Refunds/cancellations don't exist in the economy yet;
// a charged-but-not-yet-granted developer product still counts (the buyer paid and the creator's payout was booked).
// Group sales are attributed to the group's CURRENT owner (there is no ownership history).
// Verified = gross price paid (after the Plus booster discount) > 10 R$.
public static class SalesStats
{
    public const string Schema = """
        CREATE INDEX IF NOT EXISTS "IX_transactions_sales_seller_user" ON transactions ("CounterpartyUserId") WHERE "Kind" IN (0, 7) AND "Amount" < 0;
        CREATE INDEX IF NOT EXISTS "IX_transactions_sales_seller_group" ON transactions ("CounterpartyGroupId") WHERE "Kind" = 0 AND "Amount" < 0;
        """;

    public record Stats
    {
        public long Sales { get; init; }
        public long GroupSales { get; init; }
        public long VerifiedSales { get; init; }
    }

    // shortcut: per-process 10 s cache (the query is one partial-index scan per seller), so a new sale shows within 10 s;
    // move to an incrementally updated summary table if profiles get hot.
    static readonly ConcurrentDictionary<long, (DateTime At, Stats Value)> Cache = new();
    static readonly TimeSpan Ttl = TimeSpan.FromSeconds(10);

    public static async Task<Stats> ForUserAsync(AppDb db, long userId)
    {
        if (Cache.TryGetValue(userId, out var c) && DateTime.UtcNow - c.At < Ttl) return c.Value;
        var v = (await db.Database.SqlQuery<Stats>($"""
            WITH s AS (
                SELECT -t."Amount" AS gross, false AS grp FROM transactions t
                WHERE t."CounterpartyUserId" = {userId} AND t."CounterpartyGroupId" IS NULL AND t."Kind" IN (0, 7) AND t."Amount" < 0
                  AND t."Source" <> 1 AND t."UserId" <> {userId}
                UNION ALL
                SELECT -t."Amount", true FROM transactions t JOIN groups g ON g."Id" = t."CounterpartyGroupId"
                WHERE g."OwnerId" = {userId} AND t."CounterpartyUserId" IS NULL AND t."Kind" = 0 AND t."Amount" < 0
                  AND t."Source" <> 1 AND t."UserId" <> {userId} AND t."Description" NOT LIKE 'Group creation:%')
            SELECT count(*) AS "Sales", count(*) FILTER (WHERE grp) AS "GroupSales", count(*) FILTER (WHERE gross > 10) AS "VerifiedSales" FROM s
            """).ToListAsync()).Single();
        if (Cache.Count > 50_000) Cache.Clear();
        Cache[userId] = (DateTime.UtcNow, v);
        return v;
    }
}
