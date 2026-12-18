using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Controllers;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;






[ApiController]
public class Catalog2026Controller(AppDb db) : ControllerBase
{
    static readonly Lazy<JsonObject> Menu = new(() =>
        JsonNode.Parse(System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Site", "platform-config-2026.json")))!["/catalog/v1/search/navigation-menu-items"]!.AsObject());

    [HttpGet("/_h/catalog/v1/search/navigation-menu-items")]
    public IActionResult NavigationMenu() => Content(Menu.Value.ToJsonString(), "application/json");

    
    static HashSet<int>? TypesOf(string? taxonomy)
    {
        if (string.IsNullOrEmpty(taxonomy)) return null;
        foreach (var c in Menu.Value["categories"]!.AsArray())
        {
            if (c!["taxonomy"]?.GetValue<string>() == taxonomy) return c["category"]?.GetValue<string>() == "All" ? null : c["assetTypeIds"]!.AsArray().Select(x => x!.GetValue<int>()).ToHashSet();
            foreach (var s in c["subcategories"]!.AsArray())
                if (s!["taxonomy"]?.GetValue<string>() == taxonomy) return s["assetTypeIds"]!.AsArray().Select(x => x!.GetValue<int>()).ToHashSet();
        }
        return [];
    }

    static JsonObject Row(CatalogItem i, string creator, long? lowestResale)
    {
        var o = JsonSerializer.SerializeToNode(CatalogController.Details(i, creator, DateTime.UtcNow, null, lowestResale))!.AsObject();
        o["bundledItems"] = new JsonArray(); o["taxonomy"] = new JsonArray(); o["itemCreatedUtc"] = i.CreatedAt;
        foreach (var k in new[] { "isOwned", "owned", "isPurchasable", "expectedSellerId", "created", "updated", "purchaseCount", "creatingUniverseId" }) o.Remove(k);
        return o;
    }

    [HttpGet("/_h/catalog/v2/search/items/details")]
    public async Task<object> Search([FromQuery] string? keyword, [FromQuery] string? taxonomy, [FromQuery] int salesTypeFilter = 1, [FromQuery] int limit = 30,
        [FromQuery] string? cursor = null, [FromQuery(Name = "sortType")] string? sort = null, [FromQuery] long? minPrice = null, [FromQuery] long? maxPrice = null,
        [FromQuery] string? creatorName = null, [FromQuery] bool includeNotForSale = false)
    {
        
        var sortType = int.TryParse(sort, out var number) ? number : sort?.ToLowerInvariant() switch
        {
            "favorited" or "mostfavorited" => 1, "recentlyupdated" or "recentlycreated" or "updated" => 3,
            "priceasc" => 4, "pricedesc" => 5, _ => 0,
        };
        var types = TypesOf(taxonomy);
        var q = Rbx.Api.Site.DropGate.Discoverable(db, db.CatalogItems.AsNoTracking()).Where(i => i.TakedownReason != Rbx.Api.Controllers.CatalogController.Hidden && i.AssetTypeId != 3 && !(i.Source == RowSource.User && i.AssetTypeId == 1));
        if (!string.IsNullOrWhiteSpace(keyword)) q = q.Where(i => EF.Functions.ILike(i.Name, "%" + keyword.Trim() + "%"));
        if (types is not null) q = q.Where(i => types.Contains(i.AssetTypeId));
        if (salesTypeFilter == 2) q = q.Where(i => i.Limited != LimitedKind.None || i.TotalQuantity != null); 
        else if (!includeNotForSale) q = q.Where(i => i.IsForSale || i.Limited != LimitedKind.None);
        if (minPrice is { } mn) q = q.Where(i => i.PriceRobux >= mn);
        if (maxPrice is { } mx) q = q.Where(i => i.PriceRobux <= mx);
        q = sortType switch
        {
            1 => q.OrderByDescending(i => i.FavoriteCount).ThenByDescending(i => i.Id),
            3 => q.OrderByDescending(i => i.CreatedAt).ThenByDescending(i => i.Id),
            4 => q.OrderBy(i => i.PriceRobux).ThenBy(i => i.Id),
            5 => q.OrderByDescending(i => i.PriceRobux).ThenByDescending(i => i.Id),
            _ => q.OrderByDescending(i => i.FavoriteCount).ThenByDescending(i => i.Id),
        };
        limit = limit is 10 or 28 or 30 or 60 or 120 ? limit : Math.Clamp(limit, 1, 120);
        var skip = int.TryParse(cursor, out var c) && c > 0 ? c : 0;
        var page = await q.Skip(skip).Take(limit + 1).ToListAsync();
        var names = await CatalogController.CreatorNames(db, page);
        if (!string.IsNullOrWhiteSpace(creatorName)) page = page.Where(i => names.GetValueOrDefault((i.CreatorType, i.CreatorTargetId), "").Equals(creatorName, StringComparison.OrdinalIgnoreCase)).ToList();
        var ids = page.Select(i => i.Id).ToList();
        var lowest = await db.UserAssets.Where(a => ids.Contains(a.CatalogItemId) && a.ResalePrice != null).GroupBy(a => a.CatalogItemId)
            .Select(g => new { g.Key, Min = g.Min(a => a.ResalePrice) }).ToDictionaryAsync(x => x.Key, x => x.Min);
        return new
        {
            keyword, previousPageCursor = skip > 0 ? Math.Max(0, skip - limit).ToString() : null, nextPageCursor = page.Count > limit ? (skip + limit).ToString() : null,
            data = page.Take(limit).Select(i => Row(i, names.GetValueOrDefault((i.CreatorType, i.CreatorTargetId), ""), lowest.GetValueOrDefault(i.Id))),
        };
    }

    
    [HttpGet("/_h/apis/marketplace-widgets/v1/widgets/web")]
    [HttpGet("/_h/apis/marketplace-widgets/v1/widgets")] 
    public async Task<object> Widgets()
    {
        object Template() => new { type = "ItemGroup", seeAllButton = false, title = (string?)null, localizedTitle = "Recommended For You",
            itemFooters = new[] { new { contentType = "ItemName" }, new { contentType = "AgentName" }, new { contentType = "Price" } },
            categories = Array.Empty<object>(), previewRows = new { }, previewColumns = new { } };
        
        
        if (!Request.Path.Value!.EndsWith("/web", StringComparison.OrdinalIgnoreCase))
            return new { widgets = new Dictionary<string, object> { ["1"] = new { id = "OrganicContent:site", type = "OrganicContent", content = Array.Empty<object>(), template = Template() } } };
        var items = await Rbx.Api.Site.DropGate.Discoverable(db, db.CatalogItems.AsNoTracking()).Where(i => i.TakedownReason != Rbx.Api.Controllers.CatalogController.Hidden && (i.IsForSale || i.Limited != LimitedKind.None) && i.AssetTypeId != 3 && !(i.Source == RowSource.User && i.AssetTypeId == 1))
            .OrderByDescending(i => i.IsForSale).ThenByDescending(i => i.FavoriteCount).ThenByDescending(i => i.Id).Take(120).Select(i => i.Id).ToListAsync();
        return new
        {
            widgets = new Dictionary<string, object>
            {
                ["0"] = new
                {
                    id = "AvatarItemRfyWidget:site", type = "AvatarItemRfyWidget", content = items.Select(id => new { type = "Asset", id }),
                    template = Template(),
                },
            },
        };
    }

    
    [HttpPost("/_h/apis/marketplace-widgets/v1/widgets/hydrate")]
    public async Task<object> Hydrate([FromBody] System.Text.Json.JsonElement body)
    {
        var content = body.ValueKind == System.Text.Json.JsonValueKind.Object
            ? body.EnumerateObject().FirstOrDefault(p => p.Name.Equals("content", StringComparison.OrdinalIgnoreCase)).Value : default;
        var ids = content.ValueKind == System.Text.Json.JsonValueKind.Array
            ? content.EnumerateArray().Select(c => c.ValueKind == System.Text.Json.JsonValueKind.Object && c.TryGetProperty("id", out var id) ? JsonIds.Id(id) : null)
                .Where(i => i is not null).Select(i => i!.Value).Distinct().Take(120).ToList() : [];
        var dropHidden = await Rbx.Api.Site.DropGate.HiddenForAsync(db, HttpContext);
        var items = await db.CatalogItems.AsNoTracking().Where(i => ids.Contains(i.Id) && !dropHidden.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        foreach (var id in await LandingAssetsController.HeldFromAsync(HttpContext, db, items.Values)) items.Remove(id);
        var names = await CatalogController.CreatorNames(db, items.Values.ToList());
        var rows = ids.Where(items.ContainsKey).Select(id => Row(items[id], names.GetValueOrDefault((items[id].CreatorType, items[id].CreatorTargetId), ""), null)).ToList();
        foreach (var row in rows) row["type"] = row["itemType"]?.DeepClone();
        static string? Text(JsonNode? node) => node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;
        static long? Number(JsonNode? node) => node is JsonValue value && value.GetValueKind() == JsonValueKind.Number && long.TryParse(value.ToJsonString(), out var n) ? n : null;
        var hydratedContent = rows.Select(row =>
        {
            var restrictions = (row["itemRestrictions"] as JsonArray)?.Select(Text).ToList() ?? [];
            var limited = restrictions.Contains("Limited") || restrictions.Contains("LimitedUnique");
            var collectible = limited || restrictions.Contains("Collectible");
            var lowest = Number(row["lowestPrice"]);
            var creatorName = Text(row["creatorName"]) ?? "";
            return new
            {
                type = Text(row["itemType"]) ?? "Asset",
                assetType = Text(row["assetTypeName"]) ?? "Hat",
                order = (int?)null,
                name = Text(row["name"]) ?? "",
                price = collectible && lowest is > 0 ? lowest : Number(row["price"]),
                creatorName,
                isCollectible = collectible,
                isLimited = limited,
                creator = new { name = creatorName, hasVerifiedBadge = row["creatorHasVerifiedBadge"]?.GetValueKind() == JsonValueKind.True },
                id = Number(row["id"]) ?? 0,
            };
        }).ToList();
        return new { hydratedContent, content = rows, data = rows };
    }

    
    [HttpGet("/_h/apis/marketplace-sales/v1/offers")]
    public object Offers() => new { offers = Array.Empty<object>() };
}
