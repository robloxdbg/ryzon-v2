using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// Studio 0.742 calls its built-in plugins make that the site didn't answer (found by listing every API path in
// BuiltInPlugins / BuiltInStandalonePlugins of the pinned build and matching them against the site's routes).
// - Game Settings › Monetization: developer products are created and updated here and land in the same list the Creator
//   Dashboard edits (CreatorStore); the resale tax rate is the site's own.
// - Asset Manager, Packages, asset privacy and the agreements check: Ryzon has no creator inventory folders, package
//   permissions or agreements to accept yet, so these answer with Roblox's empty shapes instead of a 404 that the plugins
//   show as an error.
[ApiController]
public class StudioCompatController(AppDb db, CreatorStore store, CreatorScope scope) : ControllerBase
{
    const int MaxProducts = 100;

    async Task<Experience> Editable(long universeId)
    {
        var me = HttpContext.RequireUser();
        var game = await db.Experiences.AsNoTracking().FirstOrDefaultAsync(e => e.Id == universeId) ?? throw ApiException.NotFound("The universe does not exist.");
        if (!await scope.CanManage(me.Id, game.CreatorType, game.CreatorTargetId, CreatorScope.Experiences)) throw ApiException.Forbidden(0, "You don't have permission to manage this universe.");
        return game;
    }

    static string Clip(string? s, int max) { s = (s ?? "").Trim(); return s.Length <= max ? s : s[..max]; }

    [HttpGet("/_h/economy/v1/resale-tax-rate")]
    public object ResaleTaxRate() => new { taxRate = 0.3, minimumFee = 1 };

    // Game Settings › Monetization › Developer Products › Create: name, description and priceInRobux come in the query string.
    [HttpPost("/_h/apis/developer-products/v1/universes/{universeId:long}/developerproducts")]
    public async Task<object> CreateProduct(long universeId, [FromQuery] string? name, [FromQuery] string? description, [FromQuery] long? priceInRobux)
    {
        await Editable(universeId);
        var me = HttpContext.RequireUser();
        var n = Clip(name, 50);
        if (n.Length == 0) throw ApiException.BadRequest(1, "The name is required.");
        if (priceInRobux is < 0 or > 1_000_000_000) throw ApiException.BadRequest(2, "The price must be a whole number of Robux.");
        var product = new Product { Name = n, Description = Clip(description, 1000), Price = priceInRobux ?? 0, ForSale = priceInRobux is > 0 };
        store.Change(universeId, me.Id, $"Created {product.Name} in Studio", d =>
        {
            if (d.DeveloperProducts.Count >= MaxProducts) throw ApiException.Conflict(3, "The limit is 100 developer products.");
            product.Id = universeId * GameProducts.Span + GameProducts.ProductOffset + d.DeveloperProducts.Select(p => p.Id % GameProducts.ProductOffset).DefaultIfEmpty(0).Max() + 1;
            d.DeveloperProducts.Add(product);
        });
        return new Dictionary<string, object?> { ["id"] = product.Id, ["name"] = product.Name, ["Description"] = product.Description, ["shopId"] = universeId, ["iconImageAssetId"] = null };
    }

    // ... › Edit › Save: Roblox's v1 update takes a JSON body with PascalCase fields.
    [HttpPost("/_h/apis/developer-products/v1/universes/{universeId:long}/developerproducts/{productId:long}/update")]
    public async Task<object> UpdateProduct(long universeId, long productId, [FromBody] JsonElement body)
    {
        await Editable(universeId);
        var me = HttpContext.RequireUser();
        string? Str(params string[] keys) { foreach (var k in keys) if (body.ValueKind == JsonValueKind.Object && body.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String) return v.GetString(); return null; }
        long? Num(params string[] keys) { foreach (var k in keys) if (body.ValueKind == JsonValueKind.Object && body.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var x)) return x; return null; }
        store.Change(universeId, me.Id, $"Updated developer product {productId} in Studio", d =>
        {
            var p = d.DeveloperProducts.FirstOrDefault(x => x.Id == productId) ?? throw ApiException.NotFound("The developer product does not exist.");
            if (Str("Name", "name") is { } n && Clip(n, 50).Length > 0) p.Name = Clip(n, 50);
            if (Str("Description", "description") is { } desc) p.Description = Clip(desc, 1000);
            if (Num("PriceInRobux", "priceInRobux") is { } price)
            {
                if (price is < 0 or > 1_000_000_000) throw ApiException.BadRequest(2, "The price must be a whole number of Robux.");
                p.Price = price; p.ForSale = price > 0;
            }
            if (Num("IconImageAssetId", "iconImageAssetId") is { } icon) { p.IconAssetId = icon; p.IconApproved = true; }
        });
        return new { };
    }

    // ---- Empty answers in Roblox's shapes ------------------------------------------------------------------------------

    static object NoInventory() => new { creatorInventoryItems = Array.Empty<object>(), nextPageToken = "" };

    [HttpGet("/_h/apis/creator-inventory-api/v1/users/{id:long}/creator-inventory-items")]
    [HttpGet("/_h/apis/creator-inventory-api/v1/groups/{id:long}/creator-inventory-items")]
    [HttpGet("/_h/apis/creator-inventory-api/v1/universes/{id:long}/creator-inventory-items")]
    public object Inventory() { HttpContext.RequireUser(); return NoInventory(); }

    [HttpGet("/_h/apis/creator-inventory-api/v1/{kind:regex(^(users|groups|universes)$)}/{id:long}/creator-inventory-items/{folder}")]
    public object InventoryFolder() { HttpContext.RequireUser(); return NoInventory(); }

    [HttpPost("/_h/apis/creator-inventory-api/v1/{kind:regex(^(users|groups|universes)$)}/{id:long}/{op:regex(^creator-inventory-items:(move|batchGetParents)$)}")]
    public object InventoryAction() { HttpContext.RequireUser(); return new { creatorInventoryItems = Array.Empty<object>() }; }

    // Asset privacy (Asset Manager, audio and package sharing): nothing on Ryzon is private yet, so every change succeeds.
    [HttpGet("/_h/apis/asset-permissions-api/v1/assets/{assetId:long}/permissions")]
    public object Permissions(long assetId) => new { results = Array.Empty<object>(), nextPageCursor = (string?)null };

    [HttpPatch("/_h/apis/asset-permissions-api/v1/assets/{assetId:long}/permissions")]
    [HttpDelete("/_h/apis/asset-permissions-api/v1/assets/{assetId:long}/permissions")]
    [HttpPatch("/_h/apis/asset-permissions-api/v1/assets/permissions")]
    public object SetPermissions() { HttpContext.RequireUser(); return new { successAssetIds = Array.Empty<long>(), errors = Array.Empty<object>() }; }

    [HttpGet("/_h/apis/asset-permissions-api/v1/assets/{assetId:long}/dependencies")]
    public object Dependencies(long assetId) => new { dependencies = Array.Empty<object>() };

    [HttpPost("/_h/apis/asset-permissions-api/v1/assets/check-actions")]
    public object CheckActions() => new { results = Array.Empty<object>() };

    // Packages: none are shared, so there are no permissions or versions to report.
    [HttpGet("/_h/develop/v1/packages/highest-permissions")]
    public object PackagePermissions() => new { data = Array.Empty<object>() };

    [HttpPost("/_h/apis/packages-api/v1/packages/assets/versions/metadata/get")]
    public object PackageVersions() => new { versions = Array.Empty<object>() };

    [HttpGet("/_h/apis/packages-api/v1/rcc/canPublish")]
    public object RccCanPublish() => new { canPublish = true };

    [HttpGet("/_h/apis/content-aliases-api/v1/universes/get-aliases")]
    public object Aliases() => new { aliases = Array.Empty<object>(), nextPageCursor = (string?)null };
}
