using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Rbx.Api.Catalog;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;
using Rbx.Api.Notifications;
using Rbx.Api.Premium;

namespace Rbx.Api.Controllers;

public record PurchaseDetail(long? ExpectedPrice = null, long? ExpectedSellerId = null, long? UserAssetId = null);

// The web client nests these under "purchaseDetail"; the cart sends them flat (and often omits the price).
public record PurchaseRequest(long? ExpectedPrice = null, long? ExpectedCreatorTargetId = null, long? ExpectedSellerId = null,
    long? UserAssetId = null, long? CollectibleItemInstanceId = null, PurchaseDetail? PurchaseDetail = null)
{
    public long? Price => ExpectedPrice ?? PurchaseDetail?.ExpectedPrice;
    public long? SellerId => ExpectedSellerId ?? PurchaseDetail?.ExpectedSellerId;
    public long? CopyId => UserAssetId ?? CollectibleItemInstanceId ?? PurchaseDetail?.UserAssetId;
} 
public record InventoryPrivacyRequest([Required] string InventoryPrivacy);


public class EconomyOptions
{
    
    public decimal CreatorShare { get; set; } = 0.7m;
}

[ApiController]
public class InventoryController(AppDb db, NotificationService notes, PremiumService premium, Microsoft.Extensions.Options.IOptions<EconomyOptions> econ) : ControllerBase
{
    
    
    
    
    [HttpPost("/v1/purchases/products/{itemId:long}")]
    [HttpPost("/_h/economy/v1/purchases/products/{itemId:long}")]
    public async Task<object> Purchase(long itemId, PurchaseRequest req)
    {
        var me = HttpContext.RequireUser();
        var receivedAt = DateTime.UtcNow;
        var item = await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == itemId);
        // The player's purchase prompt buys a game pass here too (its product id is the pass id).
        if (item is null && Site.GameProducts.Pass(HttpContext.RequestServices.GetRequiredService<CreatorStore>(), itemId) is not null)
            return await ActivatorUtilities.CreateInstance<Site.GamePurchasesController>(HttpContext.RequestServices).BuyPassAsync(HttpContext, itemId, req.Price);
        if (item is null) throw ApiException.NotFound("Item not found.");
        // Anti-sniping: a protected drop needs its key (X-Drop-Key), authorization and donator eligibility (Site/Drops/Drops.cs).
        if (await Site.DropGate.CheckPurchaseAsync(db, HttpContext, me.Id, itemId, null) is { } dropBlock)
        {
            Site.DropTelemetry.RecordPurchaseAttempt(HttpContext, HttpContext.Items["drop.id"] as long?, itemId, me.Id, Request.Path, receivedAt, "blocked", HttpContext.Items["drop.block"] as string);
            throw dropBlock;
        }
        // Two real Buy clicks: no ticket from the page, no purchase (Site/BuyGuard.cs). Covers resales and the cart too.
        if (await Site.BuyGuard.CheckAsync(HttpContext, me.Id, itemId, req.CopyId) is { } why)
        {
            Site.DropTelemetry.RecordPurchaseAttempt(HttpContext, HttpContext.Items["drop.id"] as long?, itemId, me.Id, Request.Path, receivedAt, "blocked", why);
            throw ApiException.Forbidden(20, "We couldn't confirm this purchase. Refresh the page, then click Buy and confirm again.");
        }
        await Privacy.EnsureCanSpend(db, me.Id);
        if (req.CopyId is { } resaleCopy) return await ResaleController.Purchase(db, me, itemId, resaleCopy,
            req.Price ?? throw ApiException.BadRequest(2, "The price of this item has changed."), req.SellerId);
        var now = DateTime.UtcNow;
        // An off-sale collectible's Buy button buys the cheapest resale. The item page sends the creator as the seller,
        // so the named seller's copy is preferred but any other reseller's copy at that price is bought. Owning copies
        // already doesn't matter here: like Roblox, the one-per-user limit only applies to the original sale.
        if (!CatalogController.OnSaleNow(item, now) && req.Price is { } listedPrice)
        {
            var named = req.SellerId ?? 0;
            var listing = await db.UserAssets.Where(a => a.CatalogItemId == itemId && a.UserId != me.Id && a.ResalePrice == listedPrice && a.Collectible)
                .OrderBy(a => a.UserId == named ? 0 : 1).ThenBy(a => a.Id).Select(a => new { a.Id, a.UserId }).FirstOrDefaultAsync();
            if (listing is not null) return await ResaleController.Purchase(db, me, itemId, listing.Id, listedPrice, listing.UserId);
        }
        if (!CatalogController.OnSaleNow(item, now)) throw ApiException.BadRequest(1, "This item is not currently for sale.");
        var price = item.PriceRobux!.Value;
        var member = await premium.IsActiveAsync(me.Id, now);
        var account = await db.EconomyAccounts.AsNoTracking().SingleOrDefaultAsync(a => a.UserId == me.Id);
        var percent = member && Site.EconomyController.Booster(account, now) ? 10 : 0;
        var payable = (long)Math.Floor(price * (100 - percent) / 100.0);
        if (req.Price is { } expectedPrice && expectedPrice != price && expectedPrice != payable) throw ApiException.BadRequest(2, "The price of this item has changed.");
        // The web client fills expectedSellerId from a stale/hydrated item cache, so a mismatch must not
        // block the sale: the item id is authoritative and the price is re-read from the database.
        if (item.PremiumOnly && !member) throw ApiException.Forbidden(4, "This item requires a Premium membership.");
        
        
        var collectible = item.Limited != LimitedKind.None || item.TotalQuantity is not null;
        var flags = await Site.ItemFlags.GetAsync(db, itemId);
        var multiBuy = flags.MultiBuy && collectible;   // only collectible copies may repeat (user_assets unique index)
        if (!multiBuy && await db.UserAssets.AnyAsync(a => a.UserId == me.Id && a.CatalogItemId == itemId)) throw ApiException.Conflict(5, "You already own this item.");
        
        var selfPurchase = item.CreatorType == CreatorType.User && item.CreatorTargetId == me.Id;
        var charge = selfPurchase ? 0 : payable;

        await using var t = await db.Database.BeginTransactionAsync();
        try
        {
            // One purchase of this item at a time (until commit): the ownership check and the next serial number are then
            // read with no other buyer in between, so a double click can't buy two copies or hand out one serial twice.
            await Site.Stock.LockAsync(db, itemId);
            // Re-read under the lock: a sell-out, an admin offsale/reprice or a restock may have committed while we waited.
            item = await db.CatalogItems.AsNoTracking().FirstAsync(i => i.Id == itemId);
            // Re-check the drop under the lock too: a revoke/cancel (which take this lock) committed while we waited wins.
            if (await Site.DropGate.CheckPurchaseAsync(db, HttpContext, me.Id, itemId, null) is { } lateBlock) throw lateBlock;
            if (item.RemainingQuantity == 0) throw ApiException.BadRequest(7, "This item is sold out.");
            if (!CatalogController.OnSaleNow(item, now)) throw ApiException.BadRequest(1, "This item is not currently for sale.");
            if (item.PriceRobux != price) throw ApiException.BadRequest(2, "The price of this item has changed.");
            collectible = item.Limited != LimitedKind.None || item.TotalQuantity is not null;
            multiBuy = flags.MultiBuy && collectible && !selfPurchase;
            if (!multiBuy && await db.UserAssets.AnyAsync(a => a.UserId == me.Id && a.CatalogItemId == itemId)) throw ApiException.Conflict(5, "You already own this item.");
            if (charge > 0)
            {
                var debited = await db.Users.Where(u => u.Id == me.Id && u.Robux >= charge).ExecuteUpdateAsync(s => s.SetProperty(u => u.Robux, u => u.Robux - charge));
                if (debited == 0) throw ApiException.BadRequest(6, "You do not have enough Robux to purchase this item.");
            }
            int? serial = null;
            // A creator's own copy is free and untradeable (owner decision), so it takes no unit or serial from the stock.
            if (item.TotalQuantity is not null && !selfPurchase)
            {
                serial = await Site.Stock.TakeAsync(db, itemId) ?? throw ApiException.BadRequest(7, "This item is sold out.");
                if (flags.NoSerials) serial = null;   // unit still taken from stock, just no number on the copy
            }
            Transaction? buyerTx = null;
            if (charge > 0)
            {
                buyerTx = new Transaction { UserId = me.Id, Kind = TransactionKind.Purchase, Description = item.Name, Amount = -charge,
                    CounterpartyUserId = item.CreatorType == CreatorType.User ? item.CreatorTargetId : null,
                    CounterpartyGroupId = item.CreatorType == CreatorType.Group ? item.CreatorTargetId : null };
                db.Transactions.Add(buyerTx);
                await db.SaveChangesAsync();
            }
            var ua = new UserAsset { UserId = me.Id, CatalogItemId = itemId, Acquisition = selfPurchase ? AcquisitionKind.CreatorCopy : AcquisitionKind.Purchase, SerialNumber = serial, PurchaseTransactionId = buyerTx?.Id, PricePaid = charge,
                Collectible = collectible && !selfPurchase };
            db.UserAssets.Add(ua);
            if (item.ItemType == ItemType.Bundle)
            {   
                var parts = await db.BundleItems.Where(b => b.BundleId == itemId).Select(b => b.CatalogItemId).ToListAsync();
                var have = await db.UserAssets.Where(a => a.UserId == me.Id && parts.Contains(a.CatalogItemId)).Select(a => a.CatalogItemId).ToListAsync();
                // A stocked part takes a unit + serial like a direct buy; part locks in id order (after the bundle's) so two bundles can't deadlock.
                foreach (var p in parts.Except(have).Order())
                {
                    var part = await db.CatalogItems.AsNoTracking().Where(i => i.Id == p).Select(i => new { i.TotalQuantity, i.Limited }).FirstAsync();
                    int? partSerial = null;
                    if (part.TotalQuantity is not null)
                    {
                        await Site.Stock.LockAsync(db, p);
                        partSerial = await Site.Stock.TakeAsync(db, p) ?? throw ApiException.BadRequest(7, "Part of this bundle is sold out.");
                    }
                    db.UserAssets.Add(new UserAsset { UserId = me.Id, CatalogItemId = p, Acquisition = AcquisitionKind.Purchase, PurchaseTransactionId = buyerTx?.Id, PricePaid = 0,
                        SerialNumber = partSerial, Collectible = part.Limited != LimitedKind.None || part.TotalQuantity is not null });
                }
            }

            
            
            var payout = selfPurchase ? 0 : (long)Math.Floor(charge * econ.Value.CreatorShare);
            // The creator's share is Pending Robux for a few days, like Roblox, then PendingRobuxWorker pays it out.
            if (payout > 0 && item.CreatorType == CreatorType.User && await db.Users.AnyAsync(u => u.Id == item.CreatorTargetId))
            {
                var sale = new Transaction { UserId = item.CreatorTargetId, Kind = TransactionKind.Sale, Description = item.Name, Amount = payout, CounterpartyUserId = me.Id };
                db.Transactions.Add(sale);
                Rbx.Api.Economy.PendingRobux.Add(db, payout, me.Id, itemId, userId: item.CreatorTargetId, tx: sale);
            }
            else if (payout > 0 && item.CreatorType == CreatorType.Group && await db.Groups.AnyAsync(g => g.Id == item.CreatorTargetId))
                Rbx.Api.Economy.PendingRobux.Add(db, payout, me.Id, itemId, groupId: item.CreatorTargetId);
            var notify = selfPurchase ? 0 : item.CreatorType == CreatorType.User ? item.CreatorTargetId
                : await db.Groups.Where(g => g.Id == item.CreatorTargetId).Select(g => g.OwnerId).FirstOrDefaultAsync();
            if (notify != 0 && await db.Users.AnyAsync(u => u.Id == notify))
                notes.Add(notify, NotificationCategory.ItemSold, me.Id, catalogItemId: itemId, amount: payout);

            await db.SaveChangesAsync();
            // The copy that took the last unit ends the drop in the same transaction (admin view right away).
            if (HttpContext.Items["drop.id"] is long lastDrop && item.RemainingQuantity == 1) await Site.Drops.SettleSoldOutAsync(db, lastDrop);
            await t.CommitAsync();
            if (HttpContext.Items["drop.id"] is long dropId)
            {
                Site.DropTelemetry.RecordPurchaseAttempt(HttpContext, dropId, itemId, me.Id, Request.Path, receivedAt, "committed", null, DateTime.UtcNow, serial);
                Site.Drops.Invalidate();   // a settle above was invisible to map loads until the commit
            }
            return new { purchased = true, reason = "Success", productId = itemId, price = charge, userAssetId = ua.Id, serialNumber = serial };
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "IX_user_assets_UserId_CatalogItemId" })
        {
            
            throw ApiException.Conflict(5, "You already own this item.");
        }
    }

    
    [HttpPost("/_h/apis/marketplace-sales/v1/item/{collectibleItemId}/purchase-item")]
    [HttpPost("/_h/apis/marketplace-sales/v1/item/{collectibleItemId}/purchase-resale")]
    [HttpPost("/_h/marketplace-sales/v1/item/{collectibleItemId}/purchase-item")]
    [HttpPost("/_h/marketplace-sales/v1/item/{collectibleItemId}/purchase-resale")]
    public Task<object> PurchaseCollectible(string collectibleItemId, PurchaseRequest req)
    {
        var itemId = Catalog.Collectibles.ItemIdFor(collectibleItemId) ?? throw ApiException.NotFound("Item not found.");
        return Purchase(itemId, req);
    }

                                                                                                                               
    [HttpPost("/_h/apis/cloud/v2/avatar-marketplace-orders")]
    [HttpPost("/_h/cloud/v2/avatar-marketplace-orders")]
    public async Task<object> MarketplaceOrder([FromBody] System.Text.Json.JsonElement body)
    {
        HttpContext.RequireUser();
        var results = new List<object>();
        if (body.TryGetProperty("fulfillmentGroups", out var groups) && groups.ValueKind == System.Text.Json.JsonValueKind.Array)
            foreach (var g in groups.EnumerateArray())
            {
                var lines = new List<object>();
                if (g.TryGetProperty("lineItems", out var items))
                    foreach (var li in items.EnumerateArray())
                    {
                        string? S(string k) => li.TryGetProperty(k, out var v) ? (v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() : v.ToString()) : null;
                        var idText = S("virtualEconomyProductId") ?? S("collectibleProductId");
                        long? price = li.TryGetProperty("agreedPriceRobux", out var pv) && pv.TryGetInt64(out var pl) ? pl : null;
                        try
                        {
                            var itemId = long.TryParse(idText, out var parsed) ? parsed : Catalog.Collectibles.ItemIdFor(idText) ?? throw ApiException.NotFound("Item not found.");
                            long? copy = long.TryParse(S("limitedV1InstanceId"), out var c) ? c : null;
                            await Purchase(itemId, new PurchaseRequest(price, UserAssetId: copy));
                            lines.Add(new { status = "SUCCEEDED" });
                        }
                        catch (ApiException e)
                        {
                            db.ChangeTracker.Clear();
                            var reason = (e.Status, e.Code) switch { (409, _) => "ALREADY_OWNED", (400, 2) => "PRICE_MISMATCH", (400, 3) => "SELLER_MISMATCH", (400, 6) => "INSUFFICIENT_ROBUX", (403, 4) => "INSUFFICIENT_MEMBERSHIP", (400, 1) or (400, 7) or (404, _) => "NOT_FOR_SALE", _ => "INTERNAL" };
                            lines.Add(new { status = "FAILED", errorReason = reason });
                        }
                    }
                results.Add(new { lineItems = lines });
            }
        return new { fulfillmentGroups = results };
    }

    [HttpGet("/v2/users/{userId:long}/inventory")]
    [HttpGet("/_h/inventory/v2/users/{userId:long}/inventory")]
    public async Task<object> Inventory(long userId, [FromQuery] string? assetTypes, [FromQuery] int limit = 10, [FromQuery] string? cursor = null, [FromQuery] string sortOrder = "Desc")
    {
        await EnsureCanView(userId);
        if (limit is not (10 or 25 or 50 or 100)) throw ApiException.BadRequest(4, "Invalid limit. Allowed: 10, 25, 50, 100.");
        if (sortOrder is not ("Asc" or "Desc")) throw ApiException.BadRequest(5, "Invalid sort order.");
        var q = db.UserAssets.AsNoTracking().Where(a => a.UserId == userId);
        if (!string.IsNullOrWhiteSpace(assetTypes))
        {
            var ids = new List<int>();
            foreach (var p in assetTypes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                ids.Add(int.TryParse(p, out var v) && Taxonomy.IsKnownAssetType(v) ? v   // Roblox takes names too (assetTypes=EmoteAnimation)
                    : Taxonomy.AssetTypes.FirstOrDefault(t => string.Equals(t.Value, p, StringComparison.OrdinalIgnoreCase)) is { Value: not null } named ? named.Key
                    : throw ApiException.BadRequest(3, $"Invalid asset type: {p}."));
            q = q.Where(a => ids.Contains(a.Item.AssetTypeId));
        }
        q = sortOrder == "Asc" ? q.OrderBy(a => a.Id) : q.OrderByDescending(a => a.Id);
        var offset = Cursor.Decode(cursor);
        var rows = await q.Skip(offset).Take(limit + 1).Select(a => new
        {
            userAssetId = a.Id, assetId = a.CatalogItemId, assetName = a.Item.Name, assetType = a.Item.AssetTypeId,
            serialNumber = a.SerialNumber, created = a.AcquiredAt,
        }).ToListAsync();
        return new
        {
            previousPageCursor = offset > 0 ? Cursor.Encode(Math.Max(0, offset - limit)) : null,
            nextPageCursor = rows.Count > limit ? Cursor.Encode(offset + limit) : null,
            data = rows.Take(limit).Select(r => new { r.userAssetId, r.assetId, r.assetName, assetType = r.assetType, assetTypeName = Taxonomy.AssetTypes.GetValueOrDefault(r.assetType), r.serialNumber, r.created }),
        };
    }

    
    
    [HttpGet("/v1/users/{userId:long}/assets/collectibles")]
    [HttpGet("/_h/inventory/v1/users/{userId:long}/assets/collectibles")]
    public async Task<object> CollectibleCopies(long userId, [FromQuery] int? assetType = null, [FromQuery] int limit = 100, [FromQuery] string? cursor = null, [FromQuery] string sortOrder = "Desc")
    {
        await EnsureCanView(userId);
        if (limit is not (10 or 25 or 50 or 100)) throw ApiException.BadRequest(4, "Invalid limit. Allowed: 10, 25, 50, 100.");
        var q = db.UserAssets.AsNoTracking().Where(a => a.UserId == userId && a.Collectible);
        if (assetType is { } t) q = q.Where(a => a.Item.AssetTypeId == t);
        q = sortOrder == "Asc" ? q.OrderBy(a => a.Id) : q.OrderByDescending(a => a.Id);
        var offset = Cursor.Decode(cursor);
        var rows = await q.Skip(offset).Take(limit + 1).Select(a => new
        {
            userAssetId = a.Id, serialNumber = a.SerialNumber, assetId = a.CatalogItemId, name = a.Item.Name,
            recentAveragePrice = a.Item.RecentAveragePrice, originalPrice = a.Item.PriceRobux, assetStock = a.Item.TotalQuantity,
        }).ToListAsync();
        var hidden = await Site.DropGate.HiddenIdsAsync(db);   // an unannounced drop's price and stock stay secret
        return new
        {
            previousPageCursor = offset > 0 ? Cursor.Encode(Math.Max(0, offset - limit)) : null,
            nextPageCursor = rows.Count > limit ? Cursor.Encode(offset + limit) : null,
            data = rows.Take(limit).Select(r => new
            {
                r.userAssetId, r.serialNumber, r.assetId, r.name, r.recentAveragePrice, originalPrice = hidden.Contains(r.assetId) ? null : r.originalPrice, assetStock = hidden.Contains(r.assetId) ? null : r.assetStock,
                buildersClubMembershipType = 0, isOnHold = false,
            }),
        };
    }

    
    [HttpGet("/v1/users/{userId:long}/items/{itemType}/{itemId:long}/is-owned")]
    public async Task<bool> IsOwned(long userId, string itemType, long itemId)
    {
        if (!Enum.TryParse<ItemType>(itemType, true, out _)) throw ApiException.BadRequest(1, "Invalid item type.");
        await EnsureCanView(userId);
        return await db.UserAssets.AnyAsync(a => a.UserId == userId && a.CatalogItemId == itemId);
    }

    
    [HttpGet("/v1/users/{userId:long}/categories")]
    public async Task<object> Categories(long userId)
    {
        if (!await db.Users.AnyAsync(u => u.Id == userId)) throw ApiException.NotFound("The user id is invalid.");
        return new
        {
            categories = Taxonomy.CategoryNames.OrderBy(c => c.Value).Select(c => new
            {
                name = c.Value, displayName = c.Value, categoryType = c.Value,
                items = Taxonomy.AssetTypesInCategory(c.Key).OrderBy(a => a).Select(a => new { name = Taxonomy.AssetTypes[a], displayName = Taxonomy.AssetTypes[a], filter = (string?)null, id = a, type = "AssetType", categoryType = Taxonomy.AssetTypes[a] }),
            }),
        };
    }

    
    [HttpGet("/v2/assets/{itemId:long}/owners")]
    public async Task<object> Owners(long itemId, [FromQuery] int limit = 10, [FromQuery] string? cursor = null)
    {
        var me = HttpContext.RequireUser();
        var item = await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == itemId) ?? throw ApiException.NotFound("Item not found.");
        if (!await CatalogController.CanManage(db, me.Id, item)) throw ApiException.Forbidden(2, "You do not have permission to view the owners of this asset.");
        if (limit is not (10 or 25 or 50 or 100)) throw ApiException.BadRequest(4, "Invalid limit.");
        var offset = Cursor.Decode(cursor);
        var rows = await db.UserAssets.AsNoTracking().Where(a => a.CatalogItemId == itemId).OrderBy(a => a.Id).Skip(offset).Take(limit + 1)
            .Join(db.Users, a => a.UserId, u => u.Id, (a, u) => new { id = a.Id, serialNumber = a.SerialNumber, owner = new { id = u.Id, type = "User", name = u.Username }, created = a.AcquiredAt })
            .ToListAsync();
        return new
        {
            previousPageCursor = offset > 0 ? Cursor.Encode(Math.Max(0, offset - limit)) : null,
            nextPageCursor = rows.Count > limit ? Cursor.Encode(offset + limit) : null,
            data = rows.Take(limit),
        };
    }

    [HttpPost("/v1/inventory-privacy")]
    public async Task<object> SetPrivacy(InventoryPrivacyRequest req)
    {
        var me = HttpContext.RequireUser();
        var isPublic = req.InventoryPrivacy switch { "AllUsers" => true, "NoOne" => false, _ => throw ApiException.BadRequest(1, "Invalid inventory privacy.") };
        await using var t = await db.Database.BeginTransactionAsync();
        await UserSettingsStore.UpdateAsync(db, me.Id, s => s["whoCanSeeMyInventory"] = req.InventoryPrivacy);
        await db.Users.Where(u => u.Id == me.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.InventoryPublic, isPublic));
        await t.CommitAsync();
        return new { inventoryPrivacy = req.InventoryPrivacy };
    }

    async Task EnsureCanView(long userId)
    {
        var u = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId) ?? throw ApiException.NotFound("The user id is invalid.");
        if (!await Privacy.SeesInventory(db, HttpContext.CurrentUserOrNull()?.Id, u)) throw ApiException.Forbidden(1, "You don't have permissions to view the specified user's inventory.");
    }
}
