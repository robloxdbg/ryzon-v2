using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site.AdminPanel;

// Robux monitor: the transactions ledger (one row per account side; Amount < 0 = Robux left that account), totals for the same
// filters, and a few suspicious-pattern views. Roles economy or account_integrity.
public partial class AdminPanelController
{
    public record TxRow(long Id, long UserId, int Kind, string Description, long? CounterpartyUserId, long? CounterpartyGroupId, long Amount, DateTime CreatedAt, bool Pending);
    public record TxTotals(long Count, long Received, long Sent);

    (string Where, List<NpgsqlParameter> Ps) TxFilter(long? userId, long? otherId, string? kind, string? dir, long? min, long? max, DateTime? from, DateTime? to)
    {
        var w = new List<string> { "TRUE" }; var ps = new List<NpgsqlParameter>();
        if (userId is > 0) { w.Add("t.\"UserId\" = @uid"); ps.Add(new("uid", userId.Value)); }
        if (otherId is > 0) { w.Add("t.\"CounterpartyUserId\" = @oid"); ps.Add(new("oid", otherId.Value)); }
        if (!string.IsNullOrEmpty(kind) && kind != "any")
        {
            if (kind == "transfers") w.Add("t.\"CounterpartyUserId\" IS NOT NULL");
            else if (Enum.TryParse<TransactionKind>(kind, out var k) && Enum.IsDefined(k) && !char.IsDigit(kind[0])) { w.Add("t.\"Kind\" = @kind"); ps.Add(new("kind", (int)k)); }
            else throw ApiException.BadRequest(1, "Unknown transaction type.");
        }
        if (dir == "in") w.Add("t.\"Amount\" > 0"); else if (dir == "out") w.Add("t.\"Amount\" < 0");
        if (min is { } mn) { w.Add("abs(t.\"Amount\") >= @min"); ps.Add(new("min", mn)); }
        if (max is { } mx) { w.Add("abs(t.\"Amount\") <= @max"); ps.Add(new("max", mx)); }
        if (from is { } f) { w.Add("t.\"CreatedAt\" >= @from"); ps.Add(new("from", Utc(f))); }
        if (to is { } tt) { w.Add("t.\"CreatedAt\" < @to"); ps.Add(new("to", Utc(tt).AddDays(tt.TimeOfDay == TimeSpan.Zero ? 1 : 0))); } // a bare date means "through that day"
        return (string.Join(" AND ", w), ps);
    }

    // Date inputs arrive without a zone: read them as UTC.
    static DateTime Utc(DateTime d) => d.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(d, DateTimeKind.Utc) : d.ToUniversalTime();

    // GET /__admin/api/panel/robux/transactions?userId=&otherId=&kind=any|transfers|<TransactionKind>&dir=any|in|out&min=&max=&from=&to=&before=<id>&limit=50
    [HttpGet("/__admin/api/panel/robux/transactions")]
    public async Task<object> RobuxTransactions([FromQuery] long? userId, [FromQuery] long? otherId, [FromQuery] string? kind, [FromQuery] string? dir,
        [FromQuery] long? min, [FromQuery] long? max, [FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] long? before, [FromQuery] int limit = 50)
    {
        await Staff(MoneyRoles);
        limit = Math.Clamp(limit, 1, 200);
        var (w, ps) = TxFilter(userId, otherId, kind, dir, min, max, from, to);
        if (before is > 0) { w += " AND t.\"Id\" < @before"; ps.Add(new("before", before.Value)); }
        ps.Add(new("lim", limit + 1));
        // Keyset on the primary key, newest first; a sale is "pending" while its payout is held (sale_payouts.ReleasedAt IS NULL).
        var rows = await db.Database.SqlQueryRaw<TxRow>($"""
            SELECT t."Id", t."UserId", t."Kind", t."Description", t."CounterpartyUserId", t."CounterpartyGroupId", t."Amount", t."CreatedAt",
                   EXISTS (SELECT 1 FROM sale_payouts sp WHERE sp."TransactionId" = t."Id" AND sp."ReleasedAt" IS NULL) AS "Pending"
            FROM transactions t WHERE {w} ORDER BY t."Id" DESC LIMIT @lim
            """, ps.Cast<object>().ToArray()).ToListAsync();
        return new
        {
            data = rows.Take(limit).Select(t => new
            {
                id = t.Id, userId = t.UserId, kind = ((TransactionKind)t.Kind).ToString(), description = t.Description, amount = t.Amount, createdAt = t.CreatedAt,
                // Robux moves from sender to recipient; a group or the system (null) can be the other side.
                senderUserId = t.Amount < 0 ? t.UserId : t.CounterpartyUserId, recipientUserId = t.Amount < 0 ? t.CounterpartyUserId : t.UserId,
                groupId = t.CounterpartyGroupId, status = t.Pending ? "pending" : "completed",
            }),
            next = rows.Count > limit ? rows[limit - 1].Id : (long?)null,
        };
    }

    // Same filters, summed. Needs a user, counterparty or start date so it never sums the whole ledger by accident.
    [HttpGet("/__admin/api/panel/robux/totals")]
    public async Task<object> RobuxTotals([FromQuery] long? userId, [FromQuery] long? otherId, [FromQuery] string? kind, [FromQuery] string? dir,
        [FromQuery] long? min, [FromQuery] long? max, [FromQuery] DateTime? from, [FromQuery] DateTime? to)
    {
        await Staff(MoneyRoles);
        if (userId is not > 0 && otherId is not > 0 && from is null) throw ApiException.BadRequest(2, "Pick a user, other party or start date to total.");
        var (w, ps) = TxFilter(userId, otherId, kind, dir, min, max, from, to);
        var r = await db.Database.SqlQueryRaw<TxTotals>($"""
            SELECT count(*) AS "Count", COALESCE(sum(t."Amount") FILTER (WHERE t."Amount" > 0), 0)::bigint AS "Received", COALESCE(-sum(t."Amount") FILTER (WHERE t."Amount" < 0), 0)::bigint AS "Sent"
            FROM transactions t WHERE {w}
            """, ps.Cast<object>().ToArray()).SingleAsync();
        return new { count = r.Count, received = r.Received, sent = r.Sent, net = r.Received - r.Sent };
    }

    public record Funnel(long UserId, long Senders, long Count, long Total, DateTime Last);
    public record Big(long Id, long UserId, long? CounterpartyUserId, int Kind, long Amount, DateTime CreatedAt);
    public record PerUser(long UserId, long Count, long Total);

    // GET /__admin/api/panel/robux/patterns?days=7&large=1000
    [HttpGet("/__admin/api/panel/robux/patterns")]
    public async Task<object> RobuxPatterns([FromQuery] int days = 7, [FromQuery] long large = 1000)
    {
        await Staff(MoneyRoles);
        var since = DateTime.UtcNow.AddDays(-Math.Clamp(days, 1, 90));
        large = Math.Max(1, large);
        // Bounded by the CreatedAt index: only the window is read.
        var funnels = await db.Database.SqlQuery<Funnel>($"""
            SELECT "UserId", count(DISTINCT "CounterpartyUserId") AS "Senders", count(*) AS "Count", sum("Amount")::bigint AS "Total", max("CreatedAt") AS "Last"
            FROM transactions WHERE "CreatedAt" >= {since} AND "Amount" > 0 AND "CounterpartyUserId" IS NOT NULL AND "Kind" IN (6, 10)
            GROUP BY "UserId" HAVING count(DISTINCT "CounterpartyUserId") >= 3 ORDER BY count(DISTINCT "CounterpartyUserId") DESC, sum("Amount") DESC LIMIT 25
            """).ToListAsync();
        var bigs = await db.Database.SqlQuery<Big>($"""
            SELECT "Id", "UserId", "CounterpartyUserId", "Kind", "Amount", "CreatedAt" FROM transactions
            WHERE "CreatedAt" >= {since} AND "Amount" <= {-large} AND "CounterpartyUserId" IS NOT NULL ORDER BY "Amount" ASC, "Id" DESC LIMIT 50
            """).ToListAsync();
        var spreaders = await db.Database.SqlQuery<Funnel>($"""
            SELECT "UserId", count(DISTINCT "CounterpartyUserId") AS "Senders", count(*) AS "Count", (-sum("Amount"))::bigint AS "Total", max("CreatedAt") AS "Last"
            FROM transactions WHERE "CreatedAt" >= {since} AND "Amount" < 0 AND "CounterpartyUserId" IS NOT NULL AND "Kind" IN (6, 9)
            GROUP BY "UserId" HAVING count(DISTINCT "CounterpartyUserId") >= 3 ORDER BY count(DISTINCT "CounterpartyUserId") DESC, sum("Amount") ASC LIMIT 25
            """).ToListAsync();
        var adjustments = await db.Database.SqlQuery<PerUser>($"""
            SELECT "UserId", count(*) AS "Count", sum("Amount")::bigint AS "Total" FROM transactions
            WHERE "CreatedAt" >= {since} AND "Kind" = 5 GROUP BY "UserId" ORDER BY abs(sum("Amount")) DESC LIMIT 25
            """).ToListAsync();
        return new
        {
            since,
            funnels = funnels.Select(f => new { userId = f.UserId, senders = f.Senders, count = f.Count, total = f.Total, last = f.Last }),
            spreaders = spreaders.Select(f => new { userId = f.UserId, recipients = f.Senders, count = f.Count, total = f.Total, last = f.Last }),
            large = bigs.Select(b => new { id = b.Id, senderUserId = b.UserId, recipientUserId = b.CounterpartyUserId, kind = ((TransactionKind)b.Kind).ToString(), amount = -b.Amount, createdAt = b.CreatedAt }),
            adjustments = adjustments.Select(a => new { userId = a.UserId, count = a.Count, total = a.Total }),
        };
    }
}
