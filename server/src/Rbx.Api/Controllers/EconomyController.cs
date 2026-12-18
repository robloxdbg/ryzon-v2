using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Controllers;


[ApiController]
public class EconomyController(AppDb db) : ControllerBase
{
    static readonly Dictionary<string, TransactionKind> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Purchase"] = TransactionKind.Purchase, ["Sale"] = TransactionKind.Sale, ["CurrencyPurchase"] = TransactionKind.CurrencyPurchase,
        ["PremiumStipend"] = TransactionKind.PremiumStipend, ["GroupPayout"] = TransactionKind.GroupPayout, ["Adjustment"] = TransactionKind.Adjustment,
    };

    [HttpGet("/v1/users/{id:long}/currency")]
    public async Task<object> Currency(long id)
    {
        var me = HttpContext.RequireUser();
        if (me.Id != id) throw ApiException.Forbidden(0, "You can only view your own balance.");
        return new { robux = await db.Users.Where(u => u.Id == id).Select(u => u.Robux).FirstAsync() };
    }

    [HttpGet("/v2/users/{id:long}/transactions")]
    public async Task<object> Transactions(long id, [FromQuery] string transactionType = "Purchase", [FromQuery] int limit = 10, [FromQuery] string? cursor = null)
    {
        var me = HttpContext.RequireUser();
        if (me.Id != id) throw ApiException.Forbidden(0, "You can only view your own transactions.");
        if (!Types.TryGetValue(transactionType, out var kind)) throw ApiException.BadRequest(3, "Invalid transaction type.");
        limit = limit is 10 or 25 or 50 or 100 ? limit : 10;
        var offset = Cursor.Decode(cursor);
        var rows = await db.Transactions.AsNoTracking().Where(t => t.UserId == id && t.Kind == kind).OrderByDescending(t => t.Id).Skip(offset).Take(limit + 1)
            .Select(t => new
            {
                id = t.Id, created = t.CreatedAt, transactionType = t.Kind.ToString(), description = t.Description,
                agent = t.CounterpartyUserId != null
                    ? new { id = t.CounterpartyUserId, type = "User", name = db.Users.Where(u => u.Id == t.CounterpartyUserId).Select(u => u.Username).FirstOrDefault() }
                    : t.CounterpartyGroupId != null
                        ? new { id = t.CounterpartyGroupId, type = "Group", name = db.Groups.Where(g => g.Id == t.CounterpartyGroupId).Select(g => g.Name).FirstOrDefault() }
                        : null,
                currency = new { amount = t.Amount, type = "Robux" },
            }).ToListAsync();
        return new
        {
            previousPageCursor = offset > 0 ? Cursor.Encode(Math.Max(0, offset - limit)) : null,
            nextPageCursor = rows.Count > limit ? Cursor.Encode(offset + limit) : null,
            data = rows.Take(limit),
        };
    }

    
    [HttpGet("/v2/users/{id:long}/transaction-totals")]
    public async Task<object> Totals(long id, [FromQuery] string timeFrame = "Month")
    {
        var me = HttpContext.RequireUser();
        if (me.Id != id) throw ApiException.Forbidden(0, "You can only view your own transactions.");
        var since = timeFrame switch
        {
            "Day" => DateTime.UtcNow.AddDays(-1), "Week" => DateTime.UtcNow.AddDays(-7), "Month" => DateTime.UtcNow.AddDays(-30), "Year" => DateTime.UtcNow.AddYears(-1),
            _ => throw ApiException.BadRequest(0, "Invalid time frame."),
        };
        var sums = await db.Transactions.Where(t => t.UserId == id && t.CreatedAt >= since).GroupBy(t => t.Kind)
            .Select(g => new { g.Key, sum = g.Sum(t => t.Amount) }).ToDictionaryAsync(x => x.Key, x => x.sum);
        long S(TransactionKind k) => sums.GetValueOrDefault(k);
        return new
        {
            salesTotal = S(TransactionKind.Sale), purchasesTotal = S(TransactionKind.Purchase), currencyPurchasesTotal = S(TransactionKind.CurrencyPurchase),
            premiumStipendsTotal = S(TransactionKind.PremiumStipend), groupPayoutsTotal = S(TransactionKind.GroupPayout), adjustmentsTotal = S(TransactionKind.Adjustment),
            incomingRobuxTotal = sums.Values.Where(v => v > 0).Sum(), outgoingRobuxTotal = sums.Values.Where(v => v < 0).Sum(),
        };
    }
}
