using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Catalog;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;
using Rbx.Api.Controllers;
using Rbx.Api.Site.EzImport;

namespace Rbx.Api.Site.AdminPanel;

using RobloxImport = Rbx.Api.Site.EzImport.RobloxImport; // Rbx.Api.Site has another one (game imports)

public record RobloxCatalogQuery(string? Keyword, string? Taxonomy, int Sort = 0, string? Sales = null, long? MinPrice = null, long? MaxPrice = null,
    string? CreatorName = null, string? CreatorType = null, bool OffSale = false, string? Cursor = null, string? MadeBy = null);

public record RobloxCard(string Kind, long Id, string Name, string Description, string Type, string? CreatorName, string? CreatorType, long? Price, bool Resale, string Limited, long? Stock, long Favorites, bool ByRoblox,
    string? Op, string? Unsupported);

// Admin › Catalog: Roblox's Marketplace, searched through RobloxImport (its shared throttle, retries and fixed hosts). The site's
// own /catalog lists Ryzon's items from the database, so there is no Roblox search there to reuse. Copying is done by the
// Toolbox ops (AdminController.Run); Op says which one an item needs.
public static class RobloxCatalog
{
    // Roblox's "All" category with everyone's items; leaving it out (or the old category=1) lists only what Roblox made.
    const string Everything = "tZsUsd2BqGViQrJ9Vs3Wah";
    // Roblox ends the unfiltered front page after 30 items. It goes on with the most favorited paid items (free ones are all Roblox's own).
    const string FrontMore = "front:";

    public static bool IsFront(RobloxCatalogQuery q) => q.Sort == 0 && !q.OffSale && q.MinPrice is null && q.MaxPrice is null && string.IsNullOrWhiteSpace(q.Sales)
        && string.IsNullOrWhiteSpace(q.Keyword) && string.IsNullOrWhiteSpace(q.CreatorName) && (string.IsNullOrWhiteSpace(q.Taxonomy) || q.Taxonomy == Everything);

    public static string? Next(RobloxCatalogQuery q, string? next) =>
        !IsFront(q) ? next : q.Cursor?.StartsWith(FrontMore) == true ? next is null ? null : FrontMore + next : next ?? FrontMore;

    public static string SearchUrl(RobloxCatalogQuery q)
    {
        if (IsFront(q) && q.Cursor?.StartsWith(FrontMore) == true) q = q with { Sort = 1, MinPrice = 1, Cursor = q.Cursor[FrontMore.Length..] };
        // Free items come first and are Roblox's own, so without them the others are found right away.
        if (q.MadeBy == "community" && q.MinPrice is null && string.IsNullOrWhiteSpace(q.Keyword)) q = q with { MinPrice = 1 };
        var narrowed = q.MadeBy == "community" || q.Sales is "limited" or "limitedu" or "collectible"; // filtered after the search: ask for bigger pages
        var url = $"https://catalog.roblox.com/v2/search/items/details?limit={(narrowed ? 120 : 30)}&sortType={Math.Clamp(q.Sort, 0, 5)}&sortAggregation=5";
        void Add(string name, string? value) { if (!string.IsNullOrWhiteSpace(value)) url += $"&{name}={Uri.EscapeDataString(value.Trim())}"; }
        Add("keyword", q.Keyword);
        Add("taxonomy", string.IsNullOrWhiteSpace(q.Taxonomy) ? Everything : q.Taxonomy);
        if (q.Sales is "limited" or "limitedu" or "collectible" or "limiteds") url += "&salesTypeFilter=2";
        Add("minPrice", q.MinPrice?.ToString()); Add("maxPrice", q.MaxPrice?.ToString());
        if (!string.IsNullOrWhiteSpace(q.CreatorName)) { Add("creatorName", q.CreatorName); url += "&creatorType=" + (q.CreatorType == "Group" ? "Group" : "User"); }
        if (q.OffSale) url += "&includeNotForSale=true";
        Add("cursor", q.Cursor);
        return url;
    }

    // The Toolbox op that copies an item, or why none does. Classic faces and emotes are plain assets to asset-copy.
    public static (string? Op, string? Unsupported) OpFor(string kind, int type) =>
        kind == "bundle" ? BundlesController.TypeNames.ContainsKey(type) ? ("bundle-copy", null) : (null, "This kind of bundle can't be copied.")
        : type == ProfileBackgrounds.AssetType ? ("background-copy", null)
        : RobloxImport.CopyableTypes.Contains(type) ? ("asset-copy", null) : (null, "This kind of item can't be copied.");

    static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    static long? Num(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : null;

    public static RobloxCard? Card(JsonElement d)
    {
        if (Num(d, "id") is not { } id) return null;
        var kind = Str(d, "itemType") == "Bundle" ? "bundle" : "asset";
        var type = (int)(Num(d, kind == "bundle" ? "bundleType" : "assetType") ?? 0);
        var marks = d.TryGetProperty("itemRestrictions", out var r) && r.ValueKind == JsonValueKind.Array ? r.EnumerateArray().Select(x => x.GetString()).ToList() : [];
        var limited = marks.Contains("LimitedUnique") ? "limitedu" : marks.Contains("Limited") ? "limited" : marks.Contains("Collectible") ? "collectible" : "none";
        var left = Num(d, "unitsAvailableForConsumption") ?? 0;
        // A limited with no copies left is only sold by players, so its price is the cheapest resale.
        var resale = limited != "none" && left == 0;
        var status = Str(d, "priceStatus");
        var price = status == "Free" ? 0 : resale ? Num(d, "lowestPrice") is > 0 and var low ? low : null : status is null ? Num(d, "price") : null;
        var (op, unsupported) = OpFor(kind, type);
        var typeName = kind == "bundle" ? "Bundle: " + BundlesController.TypeNames.GetValueOrDefault(type, type.ToString()) : Taxonomy.AssetTypes.GetValueOrDefault(type, "Asset type " + type);
        return new RobloxCard(kind, id, Str(d, "name") ?? "", Str(d, "description") ?? "", typeName, Str(d, "creatorName"), Str(d, "creatorType"), price, resale && price is not null,
            limited, Num(d, "totalQuantity") is > 0 and var total ? total : null, Num(d, "favoriteCount") ?? 0, Num(d, "creatorTargetId") == 1 && Str(d, "creatorType") == "User", op, unsupported);
    }

    public static bool Wanted(RobloxCard c, RobloxCatalogQuery q) => !(q.MadeBy == "community" && c.ByRoblox) && (q.Sales is not ("limited" or "limitedu" or "collectible") || c.Limited == q.Sales);

    const string BundleNote = "from Roblox bundle ";

    public static long? BundleOf(string details) =>
        details.StartsWith(BundleNote) && long.TryParse(details[BundleNote.Length..].Split(' ')[0], out var id) ? id : null;

    // Roblox bundle id -> the bundle here. Bundles don't keep their Roblox id, so this reads the audit entries of their copies.
    public static async Task<Dictionary<long, long>> CopiedBundlesAsync(AppDb db) =>
        (await db.AdminAudit.AsNoTracking().Where(a => a.Details.StartsWith(BundleNote) && db.CatalogItems.Any(i => i.Id == a.TargetId && i.ItemType == ItemType.Bundle))
            .OrderBy(a => a.Id).Select(a => new { a.TargetId, a.Details }).ToListAsync())
        .Select(a => (From: BundleOf(a.Details), a.TargetId)).Where(a => a.From is not null).DistinctBy(a => a.From).ToDictionary(a => a.From!.Value, a => a.TargetId);
}

[ApiController]
public class RobloxCatalogController(AppDb db, IHttpClientFactory http) : ControllerBase
{
    const string Role = "marketplace"; // as OpRoles["asset-copy"]

    // Roblox's answers for a few minutes, and the picture address of every item shown. Both are emptied when full.
    static readonly ConcurrentDictionary<string, (DateTime At, JsonElement Body)> Answers = new();
    static readonly ConcurrentDictionary<(string Kind, long Id), string> Pictures = new();

    async Task<JsonElement> Roblox(string url, TimeSpan keep)
    {
        if (Answers.TryGetValue(url, out var hit) && hit.At > DateTime.UtcNow - keep) return hit.Body;
        JsonElement body;
        try { body = await RobloxImport.JsonAsync(http, url); }
        catch (ImportError e) { throw ApiException.BadRequest(e.Transient ? 3 : 2, e.Transient ? "Roblox is busy or limiting requests. Try again in a minute." : "Roblox refused this search: " + e.Message); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { throw ApiException.BadRequest(3, "Could not reach Roblox. Try again in a moment."); }
        if (Answers.Count > 200) Answers.Clear();
        Answers[url] = (DateTime.UtcNow, body);
        return body;
    }

    [HttpGet("/__admin/api/roblox-catalog/categories")]
    public async Task<object> Categories()
    {
        await StaffGate.RequireAsync(HttpContext, db, Role);
        var menu = await Roblox("https://catalog.roblox.com/v1/search/navigation-menu-items", TimeSpan.FromHours(12));
        static object Entry(JsonElement e) => new { name = e.GetProperty("name").GetString(), taxonomy = e.GetProperty("taxonomy").GetString() };
        return new
        {
            data = menu.GetProperty("categories").EnumerateArray().Select(c => new
            {
                name = c.GetProperty("name").GetString(), taxonomy = c.GetProperty("taxonomy").GetString(),
                subcategories = c.GetProperty("subcategories").EnumerateArray().Select(Entry),
            }),
        };
    }

    [HttpGet("/__admin/api/roblox-catalog/search")]
    public async Task<object> Search([FromQuery] RobloxCatalogQuery q)
    {
        await StaffGate.RequireAsync(HttpContext, db, Role);
        if (q.Keyword is { Length: > 100 } || q.CreatorName is { Length: > 50 } || q.Taxonomy is { Length: > 40 } || q.Cursor is { Length: > 500 }) throw ApiException.BadRequest(1, "That search is too long.");
        if (q.MinPrice is < 0 || q.MaxPrice is < 0 || q.MinPrice > q.MaxPrice) throw ApiException.BadRequest(1, "Check the price range.");
        var found = await Roblox(RobloxCatalog.SearchUrl(q), TimeSpan.FromMinutes(5));
        var cards = found.GetProperty("data").EnumerateArray().Select(RobloxCatalog.Card).OfType<RobloxCard>().Where(c => RobloxCatalog.Wanted(c, q)).ToList();
        await FindPictures(cards);
        var ids = cards.Where(c => c.Kind == "asset").Select(c => (long?)c.Id).ToList();
        var assets = (await db.CatalogItems.AsNoTracking().Where(i => i.ItemType == ItemType.Asset && ids.Contains(i.SourceAssetId)).Select(i => new { i.Id, i.SourceAssetId }).ToListAsync())
            .GroupBy(i => i.SourceAssetId!.Value).ToDictionary(g => g.Key, g => g.Min(i => i.Id));
        var bundles = cards.Any(c => c.Kind == "bundle") ? await RobloxCatalog.CopiedBundlesAsync(db) : [];
        return new
        {
            next = RobloxCatalog.Next(q, found.TryGetProperty("nextPageCursor", out var n) ? n.GetString() : null),
            data = cards.Select(c => new { card = c, itemId = (c.Kind == "bundle" ? bundles : assets).TryGetValue(c.Id, out var have) ? have : (long?)null }),
        };
    }

    static string PictureUrl(string kind, IEnumerable<long> ids) => kind == "bundle"
        ? $"https://thumbnails.roblox.com/v1/bundles/thumbnails?bundleIds={string.Join(',', ids)}&size=420x420&format=Png"
        : $"https://thumbnails.roblox.com/v1/assets?assetIds={string.Join(',', ids)}&size=420x420&format=Png";

    async Task FindPictures(List<RobloxCard> cards)
    {
        if (Pictures.Count > 20_000) Pictures.Clear();
        foreach (var kind in cards.Where(c => !Pictures.ContainsKey((c.Kind, c.Id))).GroupBy(c => c.Kind))
            foreach (var part in kind.Select(c => c.Id).Distinct().Chunk(100))
                try
                {
                    foreach (var t in (await RobloxImport.JsonAsync(http, PictureUrl(kind.Key, part))).GetProperty("data").EnumerateArray())
                        if (t.GetProperty("state").GetString() == "Completed" && t.GetProperty("imageUrl").GetString() is { } url) Pictures[(kind.Key, t.GetProperty("targetId").GetInt64())] = url;
                }
                catch (Exception e) when (e is ImportError or HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException) { } // the cards show without a picture
    }

    // The picture itself, so the browser never asks Roblox for anything. Kept by the browser only: nothing is stored on disk here.
    [HttpGet("/__admin/api/roblox-catalog/picture/{kind:regex(^(asset|bundle)$)}/{id:long}")]
    public async Task<IActionResult> Picture(string kind, long id)
    {
        await StaffGate.RequireAsync(HttpContext, db, Role);
        var url = Pictures.TryGetValue((kind, id), out var known) ? known : await EzImports.ThumbnailAsync(http, kind, id);
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps || u.Host != "tr.rbxcdn.com") return NotFound();
        Pictures[(kind, id)] = url!;
        var c = http.CreateClient("roblox-public"); c.Timeout = TimeSpan.FromSeconds(20); c.MaxResponseContentBufferSize = 4 * 1024 * 1024;
        byte[] body;
        try { body = await c.GetByteArrayAsync(u, HttpContext.RequestAborted); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return NotFound(); }
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "private, max-age=86400";
        return File(body, RobloxAssetFetch.MimeOf(body));
    }
}
