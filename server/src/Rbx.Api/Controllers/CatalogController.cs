using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Catalog;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Controllers;

                                                                                                      
public record ItemRef([property: System.Text.Json.Serialization.JsonConverter(typeof(ItemTypeNameConverter))][Required] string ItemType, long Id);

public sealed class ItemTypeNameConverter : System.Text.Json.Serialization.JsonConverter<string>
{
    public override string? Read(ref System.Text.Json.Utf8JsonReader reader, Type typeToConvert, System.Text.Json.JsonSerializerOptions options) =>
        reader.TokenType == System.Text.Json.JsonTokenType.Number
            ? reader.GetInt32() switch { 1 => "Asset", 2 => "Bundle", var n => n.ToString() }
            : reader.GetString();

    public override void Write(System.Text.Json.Utf8JsonWriter writer, string value, System.Text.Json.JsonSerializerOptions options) => writer.WriteStringValue(value);
}
public record ItemDetailsRequest([Required] List<ItemRef> Items);
public record UpdateSaleRequest(bool IsForSale, long? PriceRobux);





[ApiController]
public class CatalogController(AppDb db) : ControllerBase
{
    public static readonly int[] PageSizes = [10, 28, 30, 60, 120];
    public const int MaxDetailsBatch = 120;

    
    public enum SortType { Relevance = 0, MostFavorited = 1, RecentlyUpdated = 3, PriceLowToHigh = 4, PriceHighToLow = 5, RecentlyCreated = 6 }

    // Uploaded clothing stores its texture as a sibling image row (AssetTypeId 1). Those rows back the
    // item's render but are not catalog entries, so every catalog surface filters them out.
    // Set as TakedownReason without TakenDownAt: the item is not listed anywhere in the catalog and cannot be bought.
    internal const string Hidden = "hidden";

    internal static bool IsTemplate(CatalogItem i) => i.Source == RowSource.User && i.AssetTypeId == 1;

    internal static IQueryable<CatalogItem> Visible(AppDb db) => db.CatalogItems.AsNoTracking().Where(i => i.TakenDownAt == null && i.TakedownReason != Hidden && i.AssetTypeId != 3 && !(i.Source == RowSource.User && i.AssetTypeId == 1));

    internal static bool OnSaleNow(CatalogItem i, DateTime now) =>
        i.TakenDownAt == null && i.TakedownReason != Hidden && i.AssetTypeId != 3 && !IsTemplate(i) && i.IsForSale && i.PriceRobux != null && (i.OffSaleAt == null || i.OffSaleAt > now) && (i.RemainingQuantity == null || i.RemainingQuantity > 0);

    internal static async Task<Dictionary<(CreatorType, long), string>> CreatorNames(AppDb db, IEnumerable<CatalogItem> items)
    {
        var userIds = items.Where(i => i.CreatorType == CreatorType.User).Select(i => i.CreatorTargetId).Distinct().ToList();
        var groupIds = items.Where(i => i.CreatorType == CreatorType.Group).Select(i => i.CreatorTargetId).Distinct().ToList();
        var d = new Dictionary<(CreatorType, long), string>();
        foreach (var u in await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).Select(u => new { u.Id, u.Username }).ToListAsync()) d[(CreatorType.User, u.Id)] = u.Username;
        foreach (var g in await db.Groups.AsNoTracking().Where(g => groupIds.Contains(g.Id)).Select(g => new { g.Id, g.Name }).ToListAsync()) d[(CreatorType.Group, g.Id)] = g.Name;
        return d;
    }

    /// <summary>Cheapest listed resale per item, for the ids given; items nobody is reselling are absent.</summary>
    internal static Task<Dictionary<long, long?>> LowestResales(AppDb db, ICollection<long> ids) =>
        db.UserAssets.Where(a => ids.Contains(a.CatalogItemId) && a.ResalePrice != null).GroupBy(a => a.CatalogItemId)
            .Select(g => new { g.Key, Min = g.Min(a => a.ResalePrice) }).ToDictionaryAsync(x => x.Key, x => x.Min);

    internal static Dictionary<string, object?> Details(CatalogItem i, string creatorName, DateTime now, bool? owned = null, long? lowestResale = null, IEnumerable<object>? bundledItems = null, bool creatorVerified = false, int discountPercent = 0)
    {
        var onSale = OnSaleNow(i, now); var collectible = Collectibles.IsCollectible(i);
        var d = new Dictionary<string, object?>
        {
            ["id"] = i.Id,
            ["itemType"] = i.ItemType.ToString(),
            ["assetType"] = i.AssetTypeId,
            ["assetTypeName"] = Taxonomy.AssetTypes.GetValueOrDefault(i.AssetTypeId, "Unknown"),
            ["name"] = i.Name,
            ["description"] = i.Description,
            ["creatorType"] = i.CreatorType.ToString(),
            ["creatorTargetId"] = i.CreatorTargetId,
            ["creatorName"] = creatorName,
            ["price"] = onSale ? i.PriceRobux : null,
            // Item cards print priceStatus in place of a price, so a limited with resellers sends none and the card shows
            // lowestPrice (the cheapest resale), as Roblox does.
            ["priceStatus"] = onSale ? (i.PriceRobux == 0 ? "Free" : null) : lowestResale is not null ? null : i.TotalQuantity != null ? "No Resellers" : "Off Sale",
            ["isForSale"] = onSale,
            ["premiumOnly"] = i.PremiumOnly,
            // As on Roblox: anything sold from a stock count is a Collectible (Roblox no longer sells Limited / Limited U new),
            // and only stockless legacy limiteds keep those labels
            ["itemRestrictions"] = i.TotalQuantity != null ? new[] { "Collectible" }
                : i.Limited switch { LimitedKind.Limited => new[] { "Limited" }, LimitedKind.LimitedUnique => new[] { "LimitedUnique" }, _ => Array.Empty<string>() },
            ["totalQuantity"] = i.TotalQuantity,
            ["unitsAvailableForConsumption"] = i.RemainingQuantity,
            ["offSaleDeadline"] = i.OffSaleAt,
            ["favoriteCount"] = i.FavoriteCount,
            ["created"] = i.CreatedAt,
            ["itemCreatedUtc"] = i.CreatedAt,
            ["updated"] = i.UpdatedAt,
            ["isOwned"] = owned,
            
            ["owned"] = owned ?? false,
            ["isPurchasable"] = onSale && (owned != true || Site.ItemFlags.IsMulti(i.Id)),
            ["productId"] = i.Id, 
            ["expectedSellerId"] = i.CreatorTargetId,
            ["creatorHasVerifiedBadge"] = creatorVerified,
            ["lowestPrice"] = onSale ? i.PriceRobux : lowestResale,
            ["lowestResalePrice"] = lowestResale ?? 0,
            ["purchaseCount"] = 0,
            ["hasResellers"] = lowestResale is not null,
            ["creatingUniverseId"] = (long?)null,
            ["itemStatus"] = Array.Empty<string>(),
            ["saleLocationType"] = "ShopAndAllExperiences",
            
            // one copy per user (user_assets is unique per user and item); with it, Roblox's item page swaps Buy for the
            // resellers once you own one, and shows the "Limit 1 per user" line
            ["quantityLimitPerUser"] = (collectible || i.TotalQuantity is not null) && !Site.ItemFlags.IsMulti(i.Id) ? 1 : null,
            ["bundleType"] = i.ItemType == ItemType.Bundle ? i.BundleType ?? 1 : (int?)null,
            ["bundledItems"] = bundledItems,
        };
        
        
        
                                                                                                                                                  
        // Roblox only sends isOffSale (as true) for items that can't be bought new; the item page uses it to hide the
        // "Quantity Left" line on sold-out limiteds.
        if (!onSale) d["isOffSale"] = true;
        var shop = collectible || onSale;
        if (shop) d["collectibleItemId"] = Collectibles.IdFor(i.Id);
        if (shop) d["collectibleItemDetails"] = new
        {
            collectibleItemId = Collectibles.IdFor(i.Id),
            collectibleProductId = i.Id,
            originalPrice = i.PriceRobux,
            price = i.PriceRobux,
            assetStock = i.TotalQuantity,
            totalQuantity = i.TotalQuantity,
            sales = i.TotalQuantity is { } total ? total - (i.RemainingQuantity ?? 0) : 0,
            saleLocationType = "ShopAndAllExperiences",
            resaleRestriction = i.Limited == LimitedKind.LimitedUnique ? "LimitedUnique" : collectible ? "Limited" : "None",
            maxResalePriceInRobux = 1_000_000_000,
            quantity = i.TotalQuantity,
            unitsAvailableForConsumption = i.RemainingQuantity,
            quantityLimitPerUser = (collectible || i.TotalQuantity is not null) && !Site.ItemFlags.IsMulti(i.Id) ? 1 : (int?)null,
            hasResellers = lowestResale is not null,
            lowestResalePrice = lowestResale ?? 0,
            isForSale = onSale,
            purchaseLocation = "Shop",
        };
        if (onSale && discountPercent > 0 && i.PriceRobux is { } original)
        {
            var price = original * (100 - discountPercent) / 100;
            d["price"] = price; d["lowestPrice"] = price;
                                                                                                                                                              
            d["discountInformation"] = new {
                originalPrice = original, totalDiscountAmount = original - price,
                discounts = new[] { new { discountCampaign = "BlackbirdSubscription", discountType = "ROBLOX_PLUS", localizedDiscountAttribution = "Boost Plus", robuxDiscountAmount = original - price, robuxDiscountPercentage = discountPercent } }
            };
        }
        return d;
    }

    [HttpGet("/v1/catalog/categories")]
    public object Categories() => Taxonomy.CategoryNames.OrderBy(c => c.Key).Select(c => new
    {
        category = c.Key, name = c.Value,
        assetTypes = Taxonomy.AssetTypesInCategory(c.Key).OrderBy(x => x).Select(a => new { id = a, name = Taxonomy.AssetTypes[a], subcategory = Taxonomy.AssetToSubcategory.GetValueOrDefault(a) }),
    });

    [HttpGet("/v1/asset-to-category")]
    public object AssetToCategory() => Taxonomy.AssetToCategory.ToDictionary(k => k.Key.ToString(), v => v.Value);

    [HttpGet("/v1/asset-to-subcategory")]
    public object AssetToSubcategory() => Taxonomy.AssetToSubcategory.ToDictionary(k => k.Key.ToString(), v => v.Value);

    
    [HttpGet("/v1/search/items")]
    public async Task<object> Search(
        [FromQuery] string? keyword, [FromQuery] int? category, [FromQuery] int? subcategory, [FromQuery] string? assetTypes,
        [FromQuery] string? creatorName, [FromQuery] string? creatorType, [FromQuery] long? minPrice, [FromQuery] long? maxPrice,
        [FromQuery] bool includeNotForSale = false, [FromQuery] SortType sortType = SortType.Relevance,
        [FromQuery] int limit = 30, [FromQuery] string? cursor = null)
    {
        if (!PageSizes.Contains(limit)) throw ApiException.BadRequest(4, $"Invalid limit. Allowed: {string.Join(", ", PageSizes)}.");
        if (!Enum.IsDefined(sortType)) throw ApiException.BadRequest(5, "Invalid sort type.");
        if (minPrice < 0 || maxPrice < 0 || (minPrice is not null && maxPrice is not null && minPrice > maxPrice)) throw ApiException.BadRequest(6, "Invalid price range.");
        keyword = keyword?.Trim();
        if (keyword is { Length: > 50 }) throw ApiException.BadRequest(7, "Keyword is too long.");

        var types = ParseAssetTypes(assetTypes);
        if (category is not null)
        {
            if (!Taxonomy.CategoryNames.ContainsKey(category.Value)) throw ApiException.BadRequest(2, "Invalid category.");
            var inCat = Taxonomy.AssetTypesInCategory(category.Value).ToHashSet();
            types = types is null ? inCat : types.Where(inCat.Contains).ToHashSet();
        }
        if (subcategory is not null)
        {
            var inSub = Taxonomy.AssetTypesInSubcategory(subcategory.Value).ToHashSet();
            if (inSub.Count == 0) throw ApiException.BadRequest(3, "Invalid subcategory.");
            types = types is null ? inSub : types.Where(inSub.Contains).ToHashSet();
        }

        var now = DateTime.UtcNow;
        var q = Site.DropGate.Discoverable(db, Visible(db));   // protected drops stay out of search during their delay
        if (types is not null) { var t = types.ToList(); q = q.Where(i => t.Contains(i.AssetTypeId)); }
        if (!string.IsNullOrEmpty(keyword))
        {
            var p = "%" + Like.Escape(keyword) + "%";
            q = q.Where(i => EF.Functions.ILike(i.Name, p, "\\") || EF.Functions.ILike(i.Description, p, "\\"));
        }
        if (!string.IsNullOrWhiteSpace(creatorName))
        {
            var ct = creatorType?.ToLowerInvariant() switch { null or "" or "user" => CreatorType.User, "group" => CreatorType.Group, _ => throw ApiException.BadRequest(8, "Invalid creator type.") };
            long? creatorId = ct == CreatorType.User
                ? await db.Users.Where(u => u.Username == creatorName).Select(u => (long?)u.Id).FirstOrDefaultAsync()
                : await db.Groups.Where(g => g.Name == creatorName).Select(g => (long?)g.Id).FirstOrDefaultAsync();
            if (creatorId is null) return Page([], 0, limit, false, keyword);
            q = q.Where(i => i.CreatorType == ct && i.CreatorTargetId == creatorId);
        }
        if (!includeNotForSale)
            q = q.Where(i => i.IsForSale && i.PriceRobux != null && (i.OffSaleAt == null || i.OffSaleAt > now) && (i.RemainingQuantity == null || i.RemainingQuantity > 0));
        if (minPrice is not null) q = q.Where(i => i.PriceRobux >= minPrice);
        if (maxPrice is not null) q = q.Where(i => i.PriceRobux <= maxPrice);

        q = sortType switch
        {
            SortType.MostFavorited => q.OrderByDescending(i => i.FavoriteCount).ThenByDescending(i => i.Id),
            SortType.RecentlyUpdated => q.OrderByDescending(i => i.UpdatedAt).ThenByDescending(i => i.Id),
            SortType.PriceLowToHigh => q.OrderBy(i => i.PriceRobux).ThenBy(i => i.Id),
            SortType.PriceHighToLow => q.OrderByDescending(i => i.PriceRobux).ThenByDescending(i => i.Id),
            SortType.RecentlyCreated => q.OrderByDescending(i => i.CreatedAt).ThenByDescending(i => i.Id),
            _ => string.IsNullOrEmpty(keyword)
                ? q.OrderByDescending(i => i.FavoriteCount).ThenByDescending(i => i.Id)
                : q.OrderByDescending(i => i.Name == keyword).ThenByDescending(i => i.FavoriteCount).ThenByDescending(i => i.Id),
        };
        var offset = Cursor.Decode(cursor);
        var rows = await q.Skip(offset).Take(limit + 1).Select(i => new { id = i.Id, itemType = i.ItemType }).ToListAsync();
        return Page(rows.Take(limit).Select(r => (object)new { r.id, itemType = r.itemType.ToString() }).ToList(), offset, limit, rows.Count > limit, keyword);
    }

    static object Page(List<object> data, int offset, int limit, bool more, string? keyword) => new
    {
        keyword,
        previousPageCursor = offset > 0 ? Cursor.Encode(Math.Max(0, offset - limit)) : null,
        nextPageCursor = more ? Cursor.Encode(offset + limit) : null,
        data,
    };

    static HashSet<int>? ParseAssetTypes(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var set = new HashSet<int>();
        foreach (var part in s.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(part, out var id) || !Taxonomy.IsKnownAssetType(id)) throw ApiException.BadRequest(1, $"Invalid asset type: {part}.");
            set.Add(id);
        }
        return set;
    }

    internal static async Task<HashSet<(CreatorType, long)>> VerifiedCreators(AppDb db, IEnumerable<CatalogItem> items)
    {
        var userIds = items.Where(i => i.CreatorType == CreatorType.User).Select(i => i.CreatorTargetId).Distinct().ToList();
        var groupIds = items.Where(i => i.CreatorType == CreatorType.Group).Select(i => i.CreatorTargetId).Distinct().ToList();
        var users = await db.Users.Where(u => userIds.Contains(u.Id) && u.HasVerifiedBadge).Select(u => u.Id).ToListAsync();
        var groups = await db.Groups.Where(g => groupIds.Contains(g.Id) && g.HasVerifiedBadge).Select(g => g.Id).ToListAsync();
        return users.Select(id => (CreatorType.User, id)).Concat(groups.Select(id => (CreatorType.Group, id))).ToHashSet();
    }

    async Task<int> ViewerDiscount()
    {
        var me = HttpContext.CurrentUserOrNull(); if (me == null) return 0;
        var now = DateTime.UtcNow;
        if (!await db.PremiumMemberships.AnyAsync(m => m.UserId == me.Id && m.Tier == 2000 && m.ExpiresAt > now)) return 0;
        return Site.EconomyController.Booster(await db.EconomyAccounts.AsNoTracking().SingleOrDefaultAsync(a => a.UserId == me.Id), now) ? 10 : 0;
    }

    [HttpGet("/v1/catalog/items/{id:long}/details")]
    [HttpGet("/_h/catalog/v1/catalog/items/{id:long}/details")]
    public async Task<object> ItemDetails(long id, [FromQuery] string itemType = "Asset")
    {
        if (!Enum.TryParse<ItemType>(itemType, true, out var t)) throw ApiException.BadRequest(1, "Invalid item type.");
        var i = await Visible(db).FirstOrDefaultAsync(x => x.Id == id && x.ItemType == t) ?? throw ApiException.NotFound("Item not found.");
        if (await Site.DropGate.HiddenForAsync(db, HttpContext, id)) throw ApiException.NotFound("Item not found.");
        var names = await CreatorNames(db, [i]);
        var me = HttpContext.CurrentUserOrNull();
        bool? owned = me is null ? null : await db.UserAssets.AnyAsync(a => a.UserId == me.Id && a.CatalogItemId == id);
        var lowest = await db.UserAssets.Where(a => a.CatalogItemId == id && a.ResalePrice != null).MinAsync(a => a.ResalePrice);
        IEnumerable<object>? bundled = null;
        if (i.ItemType == ItemType.Bundle)
        {
            var parts = (await BundlesController.ContentsAsync(db, [id]))[id]; var partIds = parts.Select(p => p.Id).ToList();
            var mine = me is null ? [] : await db.UserAssets.Where(a => a.UserId == me.Id && partIds.Contains(a.CatalogItemId)).Select(a => a.CatalogItemId).ToListAsync();
            bundled = parts.Select(p => (object)new { owned = mine.Contains(p.Id), id = p.Id, name = p.Name, type = "Asset", assetType = p.AssetTypeId });
        }
        return Details(i, names.GetValueOrDefault((i.CreatorType, i.CreatorTargetId), ""), DateTime.UtcNow, owned, lowest, bundled, (await VerifiedCreators(db, [i])).Contains((i.CreatorType, i.CreatorTargetId)), await ViewerDiscount());
    }

    
    [HttpPost("/v1/catalog/items/details")]
    [HttpPost("/_h/catalog/v1/catalog/items/details")]
    public async Task<object> BatchDetails(ItemDetailsRequest req)
    {
        if (req.Items.Count == 0) return new { data = Array.Empty<object>() }; 
        if (req.Items.Count > MaxDetailsBatch) throw ApiException.BadRequest(2, $"Too many items requested (max {MaxDetailsBatch}).");
        var refs = new List<(ItemType, long)>();
        foreach (var r in req.Items)
        {
            if (!Enum.TryParse<ItemType>(r.ItemType, true, out var t)) throw ApiException.BadRequest(3, $"Invalid item type: {r.ItemType}.");
            refs.Add((t, r.Id));
        }
        var ids = refs.Select(r => r.Item2).Distinct().ToList();
        var dropHidden = await Site.DropGate.HiddenForAsync(db, HttpContext);
        var items = (await Visible(db).Where(i => ids.Contains(i.Id)).ToListAsync()).Where(i => refs.Contains((i.ItemType, i.Id)) && !dropHidden.Contains(i.Id)).ToList();
        var names = await CreatorNames(db, items);
        var now = DateTime.UtcNow;
        var verified = await VerifiedCreators(db, items);
        var discount = await ViewerDiscount();
        var byId = items.ToDictionary(i => i.Id);
        var keys = byId.Keys.ToList();
        var lowest = await LowestResales(db, keys);
        return new { data = refs.Distinct().Where(r => byId.ContainsKey(r.Item2)).Select(r => Details(byId[r.Item2], names.GetValueOrDefault((byId[r.Item2].CreatorType, byId[r.Item2].CreatorTargetId), ""), now, null, lowest.GetValueOrDefault(r.Item2), creatorVerified: verified.Contains((byId[r.Item2].CreatorType, byId[r.Item2].CreatorTargetId)), discountPercent: discount)) };
    }

    
    [HttpPost("/v1/catalog/items/{id:long}/sale")]
    public async Task<object> UpdateSale(long id, UpdateSaleRequest req)
    {
        var me = HttpContext.RequireUser();
        var i = await db.CatalogItems.FirstOrDefaultAsync(x => x.Id == id) ?? throw ApiException.NotFound("Item not found.");
        if (!await CanManage(db, me.Id, i)) throw ApiException.Forbidden(2, "You do not have permission to manage this item.");
        if (i.TotalQuantity is not null) throw ApiException.BadRequest(3, "Limited items cannot be re-priced.");
        if (req.IsForSale && (req.PriceRobux is null or < 0 or > 1_000_000_000)) throw ApiException.BadRequest(4, "A valid price is required to put an item on sale.");
        i.IsForSale = req.IsForSale;
        i.PriceRobux = req.IsForSale ? req.PriceRobux : null;
        i.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return new { id = i.Id, isForSale = i.IsForSale, price = i.PriceRobux };
    }

    
    internal static async Task<bool> CanManage(AppDb db, long userId, CatalogItem i) =>
        i.CreatorType == CreatorType.User
            ? i.CreatorTargetId == userId
            : await db.GroupMembers.AnyAsync(m => m.GroupId == i.CreatorTargetId && m.UserId == userId && m.Role.CanManageMembers);
}
