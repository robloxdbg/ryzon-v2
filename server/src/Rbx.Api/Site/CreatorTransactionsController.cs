using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// The Creator Dashboard's Transactions page (/dashboard/transactions), Virtual tab: the workspace's item sales (the user's,
// or a group's they may see the money of, via ?groupId=) between two times, newest first, as Roblox's transaction records
// give them: buyer, item, amount and hold status. A sale is Pending while its payout is held (Economy/PendingRobux.cs) and
// Released once paid.
[ApiController]
public class CreatorTransactionsController(AppDb db, CreatorScope scope) : ControllerBase
{
    // Only owners (or rank 255) see a group's money, like Roblox's spend/view-payouts permissions.
    const string GroupFunds = "Group.SpendGroupFunds";

    [HttpGet("/creator-hub/api/transactions")]
    public async Task<object> List([FromQuery] long? startTimeMillis, [FromQuery] long? endTimeMillis, [FromQuery] string? cursor, [FromQuery] int limit = 100)
    {
        var (owner, id) = await scope.Current(HttpContext, GroupFunds);
        limit = Math.Clamp(limit, 1, 100);
        var start = startTimeMillis is { } s ? DateTimeOffset.FromUnixTimeMilliseconds(s).UtcDateTime : DateTime.UtcNow.AddDays(-30);
        var end = endTimeMillis is { } e ? DateTimeOffset.FromUnixTimeMilliseconds(e).UtcDateTime : DateTime.UtcNow;
        var q = db.SalePayouts.AsNoTracking().Where(p => (owner == CreatorType.Group ? p.GroupId == id : p.UserId == id) && p.CreatedAt >= start && p.CreatedAt <= end);
        // Newest first; the cursor is the last row's "ticks:id", so rows sharing a time are neither skipped nor repeated.
        if (cursor?.Split(':') is [var t, var i] && long.TryParse(t, out var ticks) && long.TryParse(i, out var lastId))
        {
            var at = new DateTime(ticks, DateTimeKind.Utc);
            q = q.Where(p => p.CreatedAt < at || (p.CreatedAt == at && p.Id < lastId));
        }
        var rows = await q.OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id).Take(limit + 1).Select(p => new
        {
            p.Id, p.CreatedAt, p.Amount, p.ReleasedAt, p.BuyerId,
            buyer = db.Users.Where(u => u.Id == p.BuyerId).Select(u => u.Username).FirstOrDefault(),
            item = db.CatalogItems.Where(i => i.Id == p.CatalogItemId).Select(i => new { i.Id, i.Name, i.ItemType }).FirstOrDefault(),
        }).ToListAsync();
        return new
        {
            nextCursor = rows.Count > limit ? $"{rows[limit - 1].CreatedAt.Ticks}:{rows[limit - 1].Id}" : null,
            transactions = rows.Take(limit).Select(p => new
            {
                id = p.Id, createdTime = p.CreatedAt, amount = p.Amount, holdStatus = p.ReleasedAt == null ? "Pending" : "Released",
                counterParty = new { type = "User", id = p.BuyerId, name = p.buyer ?? "" },
                item = p.item is null ? null : new { id = p.item.Id, name = p.item.Name, bundle = p.item.ItemType == ItemType.Bundle },
            }),
        };
    }
}
