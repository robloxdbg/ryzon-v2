using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Catalog;
using Rbx.Api.Controllers;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// Admin stock tool (role marketplace): find sold-out / off-sale / limited items, restock, reprice (limiteds too) and
// change sale status. Every write runs under Stock.LockAsync in one transaction with its audit entry.
//
// POST /__admin/api/stock/items/{id} rules:
//   addQuantity  raises TotalQuantity and RemainingQuantity together; serials continue after the highest one.
//   totalQuantity sets the total; it can't go below the units already handed out (sold count or highest serial).
//   quantity     the "release" shortcut for quantity-0 imports: needs price, = addQuantity + forSale:true.
//   price        0..1,000,000,000, allowed on limiteds (admins only; creators still can't reprice limiteds).
//   forSale:true needs a price, stock left, no takedown and no passed sale timer; sold out always forces off sale.
//   offsaleAt    future UTC time for the sale timer; clearOffsale:true removes the timer.
[ApiController]
public class StockController(AppDb db, AvatarRender render) : ControllerBase
{
    const int PageSize = 50;
    const int MaxStock = 1_000_000;

    public record StockUpdate(long? Price, int? AddQuantity, int? TotalQuantity, int? Quantity, bool? ForSale, DateTime? OffsaleAt, bool? ClearOffsale);

    Task<User> Staff() => StaffGate.RequireAsync(HttpContext, db, "marketplace");

    [HttpGet("/__admin/api/stock/items")]
    public async Task<object> List([FromQuery] string? q, [FromQuery] string? filter, [FromQuery] int page = 1)
    {
        await Staff();
        var now = DateTime.UtcNow;
        var items = db.CatalogItems.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q))
        {
            q = q.Trim();
            items = long.TryParse(q, out var id) ? items.Where(i => i.Id == id || i.SourceAssetId == id)
                : items.Where(i => EF.Functions.ILike(i.Name, "%" + q.Replace("\\", "").Replace("%", "").Replace("_", "\\_") + "%", "\\"));
        }
        // Filters combine: comma-separated, every one must match.
        foreach (var f in (filter ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            items = f switch
            {
                "soldout" => items.Where(i => i.RemainingQuantity == 0),
                "offsale" => items.Where(i => !i.IsForSale || i.PriceRobux == null || i.OffSaleAt <= now || i.RemainingQuantity == 0 || i.TakenDownAt != null),
                "onsale" => items.Where(i => i.IsForSale && i.PriceRobux != null && (i.OffSaleAt == null || i.OffSaleAt > now) && i.RemainingQuantity != 0 && i.TakenDownAt == null),
                "limited" => items.Where(i => i.Limited != LimitedKind.None || i.TotalQuantity != null),
                "hasstock" => items.Where(i => i.RemainingQuantity > 0),
                "all" => items,
                _ => throw ApiException.BadRequest(1, "Unknown filter."),
            };
        page = Math.Clamp(page, 1, 100_000);
        var total = await items.CountAsync();
        var rows = await items.OrderByDescending(i => i.UpdatedAt).ThenByDescending(i => i.Id).Skip((page - 1) * PageSize).Take(PageSize).ToListAsync();
        var pics = await Stock.PicturesAsync(render, Request, rows);
        return new { page, pageSize = PageSize, total, data = rows.Select(i => Row(i, now, pics[i.Id])) };
    }

    [HttpGet("/__admin/api/stock/items/{id:long}")]
    public async Task<object> Get(long id)
    {
        await Staff();
        return await Detail(id);
    }

    [HttpPost("/__admin/api/stock/items/{id:long}")]
    public async Task<object> Update(long id, StockUpdate req)
    {
        var me = await Staff();
        var now = DateTime.UtcNow;
        if (req.AddQuantity is not null && req.TotalQuantity is not null) throw ApiException.BadRequest(2, "Send addQuantity or totalQuantity, not both.");
        if (req.Quantity is not null && (req.AddQuantity is not null || req.TotalQuantity is not null)) throw ApiException.BadRequest(2, "Release takes quantity alone (no addQuantity/totalQuantity).");
        if (req.Quantity is not null && req.Price is null) throw ApiException.BadRequest(3, "Releasing an item needs a price.");
        var add = req.Quantity ?? req.AddQuantity;
        if (add is < 1 or > MaxStock) throw ApiException.BadRequest(4, $"Quantity to add must be 1 to {MaxStock:N0}.");
        if (req.TotalQuantity is < 0 or > MaxStock) throw ApiException.BadRequest(4, $"Total quantity must be 0 to {MaxStock:N0}.");
        if (req.Price is < 0 or > 1_000_000_000) throw ApiException.BadRequest(5, "Price must be between 0 and 1,000,000,000.");
        if (req.OffsaleAt is { } at && at.ToUniversalTime() <= now) throw ApiException.BadRequest(6, "The sale timer must be in the future.");
        if (req.OffsaleAt is not null && req.ClearOffsale == true) throw ApiException.BadRequest(6, "Send offsaleAt or clearOffsale, not both.");
        var forSale = req.Quantity is not null ? true : req.ForSale;

        await using var t = await db.Database.BeginTransactionAsync();
        await Stock.LockAsync(db, id);
        var i = await db.CatalogItems.FirstOrDefaultAsync(x => x.Id == id) ?? throw ApiException.NotFound("Item not found.");
        var before = Describe(i);

        if (add is not null || req.TotalQuantity is not null)
        {
            if (i.TotalQuantity is null && i.Limited == LimitedKind.None)
                throw ApiException.BadRequest(7, "This item has no stock limit. Make it Limited first (Item Sale Settings), then restock here.");
            // Units already handed out: the sold count, or the highest serial if older grants skipped the stock count.
            var sold = i.TotalQuantity is { } tq ? tq - (i.RemainingQuantity ?? 0) : await db.UserAssets.CountAsync(a => a.CatalogItemId == id);
            var used = Math.Max(sold, await db.UserAssets.Where(a => a.CatalogItemId == id).MaxAsync(a => a.SerialNumber) ?? 0);
            var newTotal = req.TotalQuantity ?? (i.TotalQuantity ?? used) + add!.Value;
            if (newTotal < used) throw ApiException.BadRequest(8, $"Total can't be below the {used:N0} copies already handed out.");
            if (newTotal > MaxStock) throw ApiException.BadRequest(4, $"Total quantity can't exceed {MaxStock:N0}.");
            i.TotalQuantity = newTotal; i.RemainingQuantity = newTotal - used;
        }
        if (req.Price is { } price)
        {
            i.PriceRobux = price;
            if (i.RecentAveragePrice == 0 && (i.Limited != LimitedKind.None || i.TotalQuantity is not null)) i.RecentAveragePrice = price;
        }
        if (req.ClearOffsale == true) i.OffSaleAt = null;
        if (req.OffsaleAt is { } off) i.OffSaleAt = off.ToUniversalTime();
        if (forSale == true)
        {
            if (i.PriceRobux is null) throw ApiException.BadRequest(9, "Set a price before putting the item on sale.");
            if (i.RemainingQuantity == 0) throw ApiException.BadRequest(10, "The item is sold out. Add quantity to put it on sale.");
            if (i.TakenDownAt is not null) throw ApiException.BadRequest(11, "The item is taken down. Restore it first.");
            if (i.OffSaleAt <= now) throw ApiException.BadRequest(12, "The sale timer has passed. Clear it or set a new one.");
            i.IsForSale = true;
        }
        else if (forSale == false) i.IsForSale = false;
        Stock.Settle(i);
        i.UpdatedAt = now;
        var after = Describe(i);
        if (after == before) throw ApiException.BadRequest(13, "Nothing to change.");
        await StaffGate.AuditAsync(db, me.Id, req.Quantity is not null ? "stock-release" : "stock-update", "CatalogItem", id, $"{before} -> {after}");
        await t.CommitAsync();
        return await Detail(id);
    }

    static string Describe(CatalogItem i) =>
        $"price {(i.PriceRobux?.ToString() ?? "none")}, {(i.IsForSale ? "for sale" : "off sale")}, stock {(i.TotalQuantity is { } tq ? $"{i.RemainingQuantity}/{tq}" : "unlimited")}"
        + (i.OffSaleAt is { } o ? $", timer {o:yyyy-MM-dd HH:mm} UTC" : "");

    static object Row(CatalogItem i, DateTime now, string? thumbnail = null) => new
    {
        id = i.Id, name = i.Name, itemType = i.ItemType.ToString(),
        type = i.ItemType == ItemType.Bundle ? BundlesController.TypeNames.GetValueOrDefault(i.BundleType ?? 1, "Bundle") : Taxonomy.AssetTypes.GetValueOrDefault(i.AssetTypeId, ""),
        price = i.PriceRobux, isForSale = i.IsForSale, onSaleNow = CatalogController.OnSaleNow(i, now),
        limited = i.Limited.ToString(), totalQuantity = i.TotalQuantity, remainingQuantity = i.RemainingQuantity,
        sold = i.TotalQuantity is { } tq ? tq - (i.RemainingQuantity ?? 0) : (int?)null,
        offSaleAt = i.OffSaleAt, takenDown = i.TakenDownAt is not null, rap = i.RecentAveragePrice, updatedAt = i.UpdatedAt, thumbnail,
    };

    async Task<object> Detail(long id)
    {
        var i = await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) ?? throw ApiException.NotFound("Item not found.");
        var copies = await db.UserAssets.CountAsync(a => a.CatalogItemId == id);
        var maxSerial = await db.UserAssets.Where(a => a.CatalogItemId == id).MaxAsync(a => a.SerialNumber);
        var audit = await db.AdminAudit.AsNoTracking().Where(a => a.TargetType == "CatalogItem" && a.TargetId == id).OrderByDescending(a => a.Id).Take(50)
            .GroupJoin(db.Users, a => a.AdminUserId, u => u.Id, (a, us) => new { a, us })
            .SelectMany(x => x.us.DefaultIfEmpty(), (x, u) => new { x.a.Id, x.a.Action, Details = Rbx.Api.Infrastructure.IpDisplay.MaskText(x.a.Details), x.a.CreatedAt, adminId = x.a.AdminUserId, admin = u == null ? null : u.Username })
            .ToListAsync();
        var thumb = (await Stock.PicturesAsync(render, Request, [i]))[i.Id];
        return new { item = Row(i, DateTime.UtcNow, thumb), copies, maxSerial, thumbnail = thumb, audit = audit.OrderByDescending(a => a.Id) };
    }
}
