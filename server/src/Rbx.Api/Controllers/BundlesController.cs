using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;
using Rbx.Api.Site;

namespace Rbx.Api.Controllers;







[ApiController]
public class BundlesController(AppDb db, AvatarRender render) : ControllerBase
{
    public static readonly Dictionary<int, string> TypeNames = new() { [1] = "BodyParts", [2] = "AvatarAnimations", [3] = "Shoes", [4] = "DynamicHead", [5] = "DynamicHeadAvatar" };

    static List<long> Ids(HttpRequest r)
    {
        var raw = r.Query["bundleIds[]"].Concat(r.Query["bundleIds"]).SelectMany(v => (v ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return raw.Select(v => long.TryParse(v, out var x) ? x : 0).Where(x => x > 0).Distinct().Take(100).ToList();
    }

    
    public static async Task<Dictionary<long, List<CatalogItem>>> ContentsAsync(AppDb db, IEnumerable<long> bundleIds)
    {
        var ids = bundleIds.Distinct().ToList();
        if (ids.Count == 0) return [];
        var rows = (await db.BundleItems.AsNoTracking().Where(b => ids.Contains(b.BundleId)).Include(b => b.Item).ToListAsync()).ToLookup(r => r.BundleId);
        return ids.ToDictionary(i => i, i => rows[i].Select(r => r.Item).OrderBy(x => x.Id).ToList());
    }

    
    
    
    
    
    static async Task<long?> OutfitAsync(AppDb db, CatalogItem bundle, List<CatalogItem> parts) =>
        (await PurchasedBundleOutfits.EnsureAsync(db, bundle, parts))?.Id;

    public static async Task<string?> ThumbnailAsync(AppDb db, AvatarRender render, CatalogItem bundle, List<CatalogItem> parts, int size)
    {
        if (await OutfitAsync(db, bundle, parts) is { } id && await db.UserOutfits.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) is { } outfit)
            return await render.Outfit2dUrl(db, outfit, size, bundle: true);
        return await render.Avatar2dFromItems(new UserAvatar { AvatarType = "R15" }, parts, size, bundle: true);
    }

    async Task<object[]> Shape(List<long> ids)
    {
        var dropHidden = await Rbx.Api.Site.DropGate.HiddenForAsync(db, HttpContext);
        var bundles = await db.CatalogItems.AsNoTracking().Where(i => ids.Contains(i.Id) && i.ItemType == ItemType.Bundle && !dropHidden.Contains(i.Id)).ToListAsync();
        var held = await Rbx.Api.Site.LandingAssetsController.HeldFromAsync(HttpContext, db, bundles);
        bundles.RemoveAll(b => held.Contains(b.Id));
        var contents = await ContentsAsync(db, bundles.Select(b => b.Id));
        var names = await CatalogController.CreatorNames(db, bundles);
        var now = DateTime.UtcNow;
        var items = new Dictionary<long, List<object>>();
        foreach (var b in bundles)
        {
            var list = contents[b.Id].Select(i => (object)new { id = i.Id, name = i.Name, type = "Asset", assetType = i.AssetTypeId }).ToList();
            
            if (TypeNames.GetValueOrDefault(b.BundleType ?? 1, "BodyParts") != "AvatarAnimations" && await OutfitAsync(db, b, contents[b.Id]) is { } outfit)
                list.Add(new { id = outfit, name = b.Name, type = "UserOutfit" });
            items[b.Id] = list;
        }
        return ids.Select(id => bundles.FirstOrDefault(b => b.Id == id)).Where(b => b is not null).Select(b => (object)new
        {
            id = b!.Id, name = b.Name, description = b.Description, bundleType = TypeNames.GetValueOrDefault(b.BundleType ?? 1, "BodyParts"), isRecolorable = true,
            items = items[b.Id],
            creator = new { id = b.CreatorTargetId, name = names.GetValueOrDefault((b.CreatorType, b.CreatorTargetId), ""), type = b.CreatorType.ToString(), hasVerifiedBadge = false },
            product = new
            {
                id = b.Id, type = "productType", isPublicDomain = CatalogController.OnSaleNow(b, now) && b.PriceRobux == 0, isForSale = CatalogController.OnSaleNow(b, now),
                priceInRobux = CatalogController.OnSaleNow(b, now) ? b.PriceRobux : null, isFree = CatalogController.OnSaleNow(b, now) && b.PriceRobux == 0, noPriceText = (string?)null,
            },
            itemRestrictions = Array.Empty<string>(), collectibleItemDetail = (object?)null,
        }).ToArray();
    }

    [HttpGet("/_h/catalog/v1/bundles/details")]
    public Task<object[]> Details() => Shape(Ids(Request));

    [HttpGet("/_h/catalog/v1/bundles/{id:long}/details")]
    public async Task<IActionResult> One(long id) => (await Shape([id])) is { Length: 1 } a ? Ok(a[0]) : NotFound(new { errors = new[] { new { code = 1, message = "Bundle not found." } } });

    
    [HttpGet("/_h/catalog/v2/recommendations/bundles")]
    public async Task<object> Recommendations([FromQuery] long bundleId, [FromQuery] int? bundleTypeId, [FromQuery] int numItems = 7)
    {
        var q = Rbx.Api.Site.DropGate.Discoverable(db, db.CatalogItems.AsNoTracking()).Where(i => i.TakedownReason != CatalogController.Hidden && i.ItemType == ItemType.Bundle && i.Id != bundleId);
        if (bundleTypeId is { } t) q = q.Where(i => (i.BundleType ?? 1) == t);
        return new { data = await q.OrderByDescending(i => i.FavoriteCount).ThenByDescending(i => i.Id).Take(Math.Clamp(numItems, 1, 50)).Select(i => i.Id).ToListAsync() };
    }

    
    [HttpGet("/_h/thumbnails/v1/bundles/thumbnails")]
    public async Task<object> Thumbnails([FromQuery] string? size)
    {
        var ids = Ids(Request);
        var contents = await ContentsAsync(db, ids);
        var dropHidden = await Rbx.Api.Site.DropGate.HiddenForAsync(db, HttpContext);
        var bundles = await db.CatalogItems.AsNoTracking().Where(i => ids.Contains(i.Id) && i.ItemType == ItemType.Bundle && !dropHidden.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        foreach (var id in await Rbx.Api.Site.LandingAssetsController.HeldFromAsync(HttpContext, db, bundles.Values)) bundles.Remove(id);
        var data = new List<object>();
        foreach (var id in ids)
        {
            string? url = null;
            if (bundles.TryGetValue(id, out var b)) url = await ThumbnailAsync(db, render, b, contents[id], AvatarRender.Size(size));
            data.Add(new { targetId = id, state = url is null ? (bundles.ContainsKey(id) ? "Pending" : "Error") : "Completed", imageUrl = url, version = url is null ? null : "TN3" });
        }
        return new { data };
    }
}
