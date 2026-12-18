using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Controllers;







[ApiController]
public class ResaleController(AppDb db) : ControllerBase
{
    public const decimal SellerShare = 0.7m;

    static bool IsLimited(CatalogItem i) => i.Limited != LimitedKind.None || i.TotalQuantity is not null;

    public static long NextRap(long rap, long price) => rap == 0 ? price : rap + (long)Math.Round((price - rap) / 10.0, MidpointRounding.AwayFromZero);

    [HttpGet("/_h/economy/v1/assets/{id:long}/resale-data")]
    public async Task<IActionResult> ResaleData(long id)
    {
        var it = await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id);
        if (it is null || !IsLimited(it) || await Site.DropGate.HiddenForAsync(db, HttpContext, id)) return NotFound(new { errors = new[] { new { code = 2, message = "The asset is not a limited item." } } });
        var since = DateTime.UtcNow.Date.AddDays(-180);
        var sales = await db.ResaleSales.AsNoTracking().Where(s => s.CatalogItemId == id).OrderBy(s => s.CreatedAt).Select(s => new { s.Price, s.CreatedAt }).ToListAsync();
        
        var rap = 0L; var price = new List<object>(); var volume = new List<object>();
        foreach (var day in sales.GroupBy(s => s.CreatedAt.Date))
        {
            foreach (var s in day) rap = NextRap(rap, s.Price);
            if (day.Key < since) continue;
            price.Add(new { value = rap, date = day.Key }); volume.Add(new { value = day.Count(), date = day.Key });
        }
        price.Reverse(); volume.Reverse();
        return Ok(new
        {
            assetStock = it.TotalQuantity, sales = sales.Count, numberRemaining = it.RemainingQuantity, recentAveragePrice = it.RecentAveragePrice,
            originalPrice = it.PriceRobux, priceDataPoints = price, volumeDataPoints = volume,
        });
    }

    [HttpGet("/_h/economy/v1/assets/{id:long}/resellers")]
    public async Task<object> Resellers(long id, [FromQuery] int limit = 10, [FromQuery] string? cursor = null)
    {
        limit = Math.Clamp(limit, 1, 100); var skip = int.TryParse(cursor, out var c) && c > 0 ? c : 0;
        var rows = await db.UserAssets.AsNoTracking().Where(a => a.CatalogItemId == id && a.Collectible && a.ResalePrice != null)
            .OrderBy(a => a.ResalePrice).ThenBy(a => a.Id).Skip(skip).Take(limit + 1)
            .Join(db.Users, a => a.UserId, u => u.Id, (a, u) => new { a.Id, a.ResalePrice, a.SerialNumber, u.Username, UserId = u.Id, u.HasVerifiedBadge }).ToListAsync();
        return new
        {
            previousPageCursor = skip > 0 ? Math.Max(0, skip - limit).ToString() : null,
            nextPageCursor = rows.Count > limit ? (skip + limit).ToString() : null,
            data = rows.Take(limit).Select(r => new
            {
                userAssetId = r.Id, seller = new { hasVerifiedBadge = r.HasVerifiedBadge, id = r.UserId, type = "User", name = r.Username },
                price = r.ResalePrice, serialNumber = r.SerialNumber,
            }),
        };
    }

    
    [HttpGet("/_h/economy/v1/assets/{id:long}/users/{userId:long}/resale-copies")]
    public async Task<object> MyCopies(long id, long userId, [FromQuery] int limit = 100, [FromQuery] string? cursor = null)
    {
        var me = HttpContext.RequireUser();
        if (me.Id != userId) throw ApiException.Forbidden(0, "You are not authorized to view this user's copies.");
        var rows = await db.UserAssets.AsNoTracking().Where(a => a.CatalogItemId == id && a.UserId == userId && a.Collectible)
            .OrderBy(a => a.SerialNumber).ThenBy(a => a.Id).Select(a => new { userAssetId = a.Id, price = a.ResalePrice, serialNumber = a.SerialNumber }).ToListAsync();
        return new { previousPageCursor = (string?)null, nextPageCursor = (string?)null, data = rows };
    }

    
    [HttpPatch("/_h/economy/v1/assets/{id:long}/resellable-copies/{userAssetId:long}")]
    public async Task<object> SetPrice(long id, long userAssetId, [FromBody] JsonElement body)
    {
        var me = HttpContext.RequireUser();
        long? price = body.ValueKind == JsonValueKind.Object && body.TryGetProperty("price", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetInt64() : null;
        await ListAsync(db, me.Id, id, userAssetId, ListingPrice(price));
        return new { };
    }

    // The owner is checked by the UPDATE itself: a copy sold, traded or termed a moment ago must not get its old owner's price.
    public static async Task ListAsync(AppDb db, long userId, long itemId, long userAssetId, long? price)
    {
        if (await db.UserAssets.Where(a => a.Id == userAssetId && a.CatalogItemId == itemId && a.UserId == userId && a.Collectible)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.ResalePrice, price)) == 0) throw ApiException.BadRequest(1, "You do not own this copy.");
    }

    // Two transactions touched the same rows and Postgres stopped this one; nothing was changed.
    public static bool Raced(Exception e) => (e as Npgsql.PostgresException ?? e.InnerException as Npgsql.PostgresException
        ?? e.InnerException?.InnerException as Npgsql.PostgresException)?.SqlState is Npgsql.PostgresErrorCodes.SerializationFailure or Npgsql.PostgresErrorCodes.DeadlockDetected;

    public const long MinResalePrice = 1;
    public const long MaxResalePrice = 1_000_000_000;

    // null or non-positive takes the copy off sale.
    public static long? ListingPrice(long? price)
    {
        if (price is null or <= 0) return null;
        if (price > MaxResalePrice) throw ApiException.BadRequest(2, "Invalid price.");
        return price;
    }

    
    
    public static async Task<object> Purchase(AppDb db, CurrentUser me, long itemId, long userAssetId, long expectedPrice, long? expectedSellerId)
    {
        await Privacy.EnsureCanSpend(db, me.Id);
        try { return await Buy(db, me, itemId, userAssetId, expectedPrice, expectedSellerId); }
        
        catch (Exception e) when (Raced(e))
        { throw ApiException.Conflict(1, "This item is not currently for sale."); }
    }

    static async Task<object> Buy(AppDb db, CurrentUser me, long itemId, long userAssetId, long expectedPrice, long? expectedSellerId)
    {
        await using var t = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var a = await db.UserAssets.Include(x => x.Item).FirstOrDefaultAsync(x => x.Id == userAssetId && x.CatalogItemId == itemId && x.Collectible);
        if (a is null || a.ResalePrice is null) throw ApiException.BadRequest(1, "This item is not currently for sale.");
        if (a.ResalePrice != expectedPrice) throw ApiException.BadRequest(2, "The price of this item has changed.");
        if (expectedSellerId is { } s && s != a.UserId) throw ApiException.BadRequest(3, "The seller of this item has changed.");
        if (a.UserId == me.Id) throw ApiException.BadRequest(8, "You cannot buy your own item.");
        var price = a.ResalePrice.Value; var seller = a.UserId;
        var debited = await db.Users.Where(u => u.Id == me.Id && u.Robux >= price).ExecuteUpdateAsync(x => x.SetProperty(u => u.Robux, u => u.Robux - price));
        if (debited == 0) throw ApiException.BadRequest(6, "You do not have enough Robux to purchase this item.");
        var payout = (long)Math.Floor(price * SellerShare);
        db.Transactions.Add(new Transaction { UserId = me.Id, Kind = TransactionKind.ResalePurchase, Description = a.Item.Name, Amount = -price, CounterpartyUserId = seller });
        var sale = new Transaction { UserId = seller, Kind = TransactionKind.ResaleSale, Description = a.Item.Name, Amount = payout, CounterpartyUserId = me.Id };
        db.Transactions.Add(sale);
        // The seller's share is Pending Robux for a few days, like Roblox (PendingRobuxWorker pays it out).
        Rbx.Api.Economy.PendingRobux.Add(db, payout, me.Id, itemId, userId: seller, tx: sale);
        db.ResaleSales.Add(new ResaleSale { CatalogItemId = itemId, UserAssetId = a.Id, SellerId = seller, BuyerId = me.Id, Price = price });
        a.Item.RecentAveragePrice = NextRap(a.Item.RecentAveragePrice, price);
        a.UserId = me.Id; a.ResalePrice = null; a.AcquiredAt = DateTime.UtcNow; a.Acquisition = AcquisitionKind.Purchase; a.PricePaid = price;
        await db.SaveChangesAsync();
        if (!await db.UserAssets.AnyAsync(x => x.UserId == seller && x.CatalogItemId == itemId))
            await db.UserWornItems.Where(w => w.UserId == seller && w.CatalogItemId == itemId).ExecuteDeleteAsync();
        await t.CommitAsync();
        return new { purchased = true, reason = "Success", productId = itemId, price, userAssetId = a.Id, serialNumber = a.SerialNumber };
    }
}
