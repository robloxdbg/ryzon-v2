using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Controllers;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;






[ApiController]
public class CatalogWebController(AppDb db, SiteShell shell) : ControllerBase
{
    
    
    IActionResult Archived(string name) =>
        PhysicalFile(Path.Combine(shell.Root, "catalog", "archived-api", name + ".json"), "application/json");

    
    [HttpPost("/_h/catalog/v1/topic/get-topics")] public object Topics() => new { topics = Array.Empty<object>(), error = (object?)null };


    [HttpGet("/_h/catalog/v1/catalog/metadata")]
    [HttpGet("/_h/catalog/catalog/metadata")]
    public IActionResult Metadata() => Archived("catalog-metadata");
    [HttpGet("/_h/catalog/v1/recommendations/metadata")] public IActionResult RecommendationsMetadata() => Archived("recommendations-metadata");
    [HttpGet("/_h/catalog/v1/asset-to-category")] public IActionResult AssetToCategory() => Archived("asset-to-category");
    [HttpGet("/_h/catalog/v1/asset-to-subcategory")] public IActionResult AssetToSubcategory() => Archived("asset-to-subcategory");
    [HttpGet("/_h/catalog/v1/categories")] public IActionResult Categories() => Archived("categories");
    [HttpGet("/_h/catalog/v1/subcategories")] public IActionResult Subcategories() => Archived("subcategories");

    static readonly int[] PageSizes = [10, 28, 30, 50, 60, 100, 120];

    

    async Task<CatalogItem> Item(long id) =>
        await db.CatalogItems.FirstOrDefaultAsync(i => i.Id == id) is { } item && !await DropGate.HiddenForAsync(db, HttpContext, id) ? item : throw ApiException.NotFound("Item not found.");

    
    [HttpGet("/_h/catalog/v1/favorites/users/{userId:long}/assets/{id:long}/favorite")]
    [HttpGet("/_h/catalog/v1/favorites/users/{userId:long}/bundles/{id:long}/favorite")]
    public async Task<IActionResult> GetFavorite(long userId, long id)
    {
        var me = HttpContext.RequireUser();
        var f = await db.ItemFavorites.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId && x.CatalogItemId == id);
        return f is null || userId != me.Id ? Content("null", "application/json") : Ok(new { assetId = id, userId, created = f.CreatedAt });
    }

    [HttpPost("/_h/catalog/v1/favorites/users/{userId:long}/assets/{id:long}/favorite")]
    [HttpPost("/_h/catalog/v1/favorites/users/{userId:long}/bundles/{id:long}/favorite")]
    public async Task<object> AddFavorite(long userId, long id)
    {
        var me = HttpContext.RequireUser();
        if (userId != me.Id) throw ApiException.Forbidden(0, "Authorization has been denied for this request.");
        await Item(id);
        if (await db.ItemFavorites.FindAsync(me.Id, id) is null)
        {
            db.ItemFavorites.Add(new ItemFavorite { UserId = me.Id, CatalogItemId = id });
            await db.SaveChangesAsync();
            await db.CatalogItems.Where(i => i.Id == id).ExecuteUpdateAsync(s => s.SetProperty(i => i.FavoriteCount, i => i.FavoriteCount + 1));
        }
        return new { };
    }

    [HttpDelete("/_h/catalog/v1/favorites/users/{userId:long}/assets/{id:long}/favorite")]
    [HttpDelete("/_h/catalog/v1/favorites/users/{userId:long}/bundles/{id:long}/favorite")]
    public async Task<object> RemoveFavorite(long userId, long id)
    {
        var me = HttpContext.RequireUser();
        if (userId != me.Id) throw ApiException.Forbidden(0, "Authorization has been denied for this request.");
        if (await db.ItemFavorites.Where(x => x.UserId == me.Id && x.CatalogItemId == id).ExecuteDeleteAsync() > 0)
            await db.CatalogItems.Where(i => i.Id == id && i.FavoriteCount > 0).ExecuteUpdateAsync(s => s.SetProperty(i => i.FavoriteCount, i => i.FavoriteCount - 1));
        return new { };
    }

    
    [HttpGet("/_h/catalog/v1/favorites/assets/{id:long}/count")]
    [HttpGet("/_h/catalog/v1/favorites/bundles/{id:long}/count")]
    public async Task<object> FavoriteCount(long id) => (await Item(id)).FavoriteCount;

    
    [HttpGet("/_h/inventory/v1/users/{userId:long}/items/{itemType}/{id:long}/is-owned")]
    public async Task<object> IsOwned(long userId, string itemType, long id)
    {
        // Game servers need the answer whatever the player's privacy choice (DesktopAppController.OwnedItem).
        if (!GameServerCaller.Is(HttpContext))
        {
            var owner = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId) ?? throw ApiException.NotFound("The user id is invalid.");
            if (!await Privacy.SeesInventory(db, HttpContext.CurrentUserOrNull()?.Id, owner)) throw ApiException.Forbidden(1, "You don't have permissions to view the specified user's inventory.");
        }
        return await db.UserAssets.AnyAsync(a => a.UserId == userId && a.CatalogItemId == id);
    }

    
    
    [HttpGet("/_h/develop/v1/assets/{id:long}/saved-versions")]
    public async Task<IActionResult> SavedVersions(long id, [FromServices] StudioPlaces places, [FromQuery] int limit = 10, [FromQuery] string? cursor = null) =>
        await places.Editable(HttpContext, id) is { } place ? Ok(places.VersionList(place, false, limit, cursor))
        : await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id) is not { } item ? NotFound() : Ok(new
        {
            previousPageCursor = (string?)null, nextPageCursor = (string?)null,
            data = new[] { new { Id = item.Id, assetId = item.Id, assetVersionNumber = 1, creatorType = item.CreatorType.ToString(), creatorTargetId = item.CreatorTargetId,
                creatingUniverseId = (long?)null, created = item.CreatedAt, isPublished = true } },
        });

    
    [HttpGet("/_h/catalog/v1/catalog/sponsored-items")]
    public object Sponsored() => new { data = Array.Empty<object>() };

    

    record Taxonomy2025(Dictionary<string, int> Categories, Dictionary<string, int> Subcategories, Dictionary<int, int> AssetToCategory, Dictionary<int, int> AssetToSubcategory);
    static Taxonomy2025? _tax;

    
    Taxonomy2025 Tax()
    {
        if (_tax is not null) return _tax;
        System.Text.Json.Nodes.JsonNode Load(string n) => System.Text.Json.Nodes.JsonNode.Parse(System.IO.File.ReadAllText(Path.Combine(shell.Root, "catalog", "archived-api", n + ".json")))!;
        var nav = Load("navigation-menu-items");
        var cats = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var subs = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in nav["categories"]!.AsArray())
        {
            cats[(string)c!["category"]!] = (int)c["categoryId"]!;
            foreach (var sc in c["subcategories"]?.AsArray() ?? []) subs[(string)sc!["subcategory"]!] = (int)sc["subcategoryId"]!;
        }
        Dictionary<int, int> Map(string n) => Load(n).AsObject().ToDictionary(kv => int.Parse(kv.Key), kv => (int)kv.Value!);
        return _tax = new Taxonomy2025(cats, subs, Map("asset-to-category"), Map("asset-to-subcategory"));
    }

    static int? Id(string? v, Dictionary<string, int> names) => string.IsNullOrWhiteSpace(v) ? null : int.TryParse(v, out var n) ? n : names.TryGetValue(v, out var x) ? x : -1;

    
    
    
    
    
    
    [HttpGet("/_h/catalog/v1/search/items")]
    public async Task<object> Search([FromQuery] string? keyword, [FromQuery] string? category, [FromQuery] string? subcategory,
        [FromQuery] int? salesTypeFilter, [FromQuery] string? creatorName, [FromQuery] string? creatorType, [FromQuery] long? creatorTargetId,
        [FromQuery] long? minPrice, [FromQuery] long? maxPrice, [FromQuery(Name = "sortType")] string? sortTypeRaw, [FromQuery] string? sortOrder,
        [FromQuery] int? limit, [FromQuery] string? cursor, [FromQuery] bool includeNotForSale = false)
    {
        
        int? sortType = int.TryParse(sortTypeRaw, out var st) ? st : sortTypeRaw?.ToLowerInvariant() switch
        { "relevance" => 0, "favorited" or "mostfavorited" => 1, "sales" or "bestselling" => 2, "updated" or "recentlyupdated" or "recentlycreated" => 3, "priceasc" or "pricelowtohigh" => 4, "pricedesc" or "pricehightolow" => 5, _ => null };
        var l = limit is { } x && PageSizes.Contains(x) ? x : 30;
        var offset = Cursor.Decode(cursor);
        var now = DateTime.UtcNow;
        
        var q = includeNotForSale ? Rbx.Api.Site.DropGate.Discoverable(db, db.CatalogItems.AsNoTracking()).Where(i => i.TakedownReason != Rbx.Api.Controllers.CatalogController.Hidden)
            : Rbx.Api.Site.DropGate.Discoverable(db, db.CatalogItems.AsNoTracking()).Where(i => i.TakedownReason != Rbx.Api.Controllers.CatalogController.Hidden && i.IsForSale && i.PriceRobux != null && (i.OffSaleAt == null || i.OffSaleAt > now));

        // The details lookup leaves out taken-down items, audio and uploaded image templates; listing them gave the shop empty, nameless cards.
        q = q.Where(i => i.TakenDownAt == null && i.AssetTypeId != 3 && !(i.Source == RowSource.User && i.AssetTypeId == 1));

        // The 2021 shop's front pages showed what Roblox made, not anything players upload (a search, a creator or a category page still lists it).
        if (HttpContext.Items.ContainsKey("rz2021") && string.IsNullOrWhiteSpace(keyword) && creatorTargetId is null && string.IsNullOrWhiteSpace(creatorName) && string.IsNullOrWhiteSpace(subcategory)
            && (string.IsNullOrWhiteSpace(category) || string.Equals(category, "All", StringComparison.OrdinalIgnoreCase) || category == "1"))
            q = q.Where(i => i.Source != RowSource.User);
        var tax = Tax();
        var cat = Id(category, tax.Categories);
        if (cat is { } c && c != tax.Categories.GetValueOrDefault("All", 1))
        {
            var types = tax.AssetToCategory.Where(kv => kv.Value == c).Select(kv => kv.Key).ToList();
            q = q.Where(i => types.Contains(i.AssetTypeId));
        }
        var sub = Id(subcategory, tax.Subcategories);
        if (sub is { } sc && !(cat is { } c2 && sc == c2)) 
        {
            var types = tax.AssetToSubcategory.Where(kv => kv.Value == sc).Select(kv => kv.Key).ToList();
            q = q.Where(i => types.Contains(i.AssetTypeId));
        }
        if (salesTypeFilter == 2) q = q.Where(i => i.Limited != LimitedKind.None || i.TotalQuantity != null); 

        var ct = string.Equals(creatorType, "Group", StringComparison.OrdinalIgnoreCase) || creatorType == "2" ? CreatorType.Group : CreatorType.User;
        if (creatorTargetId is { } cid) q = q.Where(i => i.CreatorType == ct && i.CreatorTargetId == cid);
        else if (!string.IsNullOrWhiteSpace(creatorName))
        {
            var n = creatorName.Trim();
            long? id = ct == CreatorType.Group
                ? await db.Groups.Where(g => g.Name == n).Select(g => (long?)g.Id).FirstOrDefaultAsync()
                : await db.Users.Where(u => u.Username == n).Select(u => (long?)u.Id).FirstOrDefaultAsync();
            if (id is null) return new { keyword, previousPageCursor = (string?)null, nextPageCursor = (string?)null, data = Array.Empty<object>() };
            q = q.Where(i => i.CreatorType == ct && i.CreatorTargetId == id);
        }
        if (minPrice is not null) q = q.Where(i => i.PriceRobux >= minPrice);
        if (maxPrice is not null) q = q.Where(i => i.PriceRobux <= maxPrice);
        keyword = keyword?.Trim();
        if (!string.IsNullOrEmpty(keyword))
        {
            var p = "%" + Like.Escape(keyword) + "%";
            q = q.Where(i => EF.Functions.ILike(i.Name, p, "\\") || EF.Functions.ILike(i.Description, p, "\\"));
        }
        q = sortType switch
        {
            1 => q.OrderByDescending(i => i.FavoriteCount).ThenByDescending(i => i.Id),
            2 => q.OrderByDescending(i => db.UserAssets.Count(a => a.CatalogItemId == i.Id)).ThenByDescending(i => i.Id),
            3 => q.OrderByDescending(i => i.CreatedAt).ThenByDescending(i => i.Id),
            4 => q.OrderBy(i => i.PriceRobux).ThenByDescending(i => i.Id),
            5 => q.OrderByDescending(i => i.PriceRobux).ThenByDescending(i => i.Id),
            _ => string.IsNullOrEmpty(keyword) ? q.OrderByDescending(i => i.UpdatedAt).ThenByDescending(i => i.Id)
                : q.OrderByDescending(i => i.Name == keyword).ThenByDescending(i => i.FavoriteCount).ThenByDescending(i => i.Id),
        };
        var rows = await q.Skip(offset).Take(l + 1).Select(i => new { id = i.Id, itemType = i.ItemType == ItemType.Bundle ? "Bundle" : "Asset" }).ToListAsync();
        return new
        {
            keyword,
            previousPageCursor = offset > 0 ? Cursor.Encode(Math.Max(0, offset - l)) : null,
            nextPageCursor = rows.Count > l ? Cursor.Encode(offset + l) : null,
            data = rows.Take(l),
        };
    }

    
    [HttpGet("/_h/catalog/v2/recommendations/assets")]
    public async Task<object> Recommendations([FromQuery] long assetId, [FromQuery] int? assetTypeId, [FromQuery] int? numItems)
    {
        var now = DateTime.UtcNow;
        var type = assetTypeId ?? await db.CatalogItems.Where(i => i.Id == assetId).Select(i => i.AssetTypeId).FirstOrDefaultAsync();
        var ids = await Rbx.Api.Site.DropGate.Discoverable(db, db.CatalogItems.AsNoTracking()).Where(i => i.Id != assetId && i.AssetTypeId == type && i.IsForSale && (i.OffSaleAt == null || i.OffSaleAt > now))
            .OrderByDescending(i => i.FavoriteCount).ThenByDescending(i => i.Id).Take(Math.Clamp(numItems ?? 7, 1, 50)).Select(i => i.Id).ToListAsync();
        return new { data = ids };
    }
}
