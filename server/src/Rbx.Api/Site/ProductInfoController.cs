using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Site;



[ApiController]
public class ProductInfoController(AppDb db, IHttpClientFactory http, ILogger<ProductInfoController> log, Rbx.Api.Infrastructure.CreatorStore store) : ControllerBase
{
    [HttpGet("/marketplace/productinfo")]
    public async Task<IActionResult> LegacyDetails([FromQuery] long assetId) => Rbx.Api.Infrastructure.EngineJson.Keep(await Details(assetId));

    [HttpGet("/_h/economy/v2/assets/{id:long}/details")]
    public async Task<IActionResult> Details(long id)
    {
        var place = await db.Experiences.AsNoTracking().FirstOrDefaultAsync(e => e.RootPlaceId == id);
        if (await Rbx.Api.Infrastructure.PlacePermissions.ExperienceOf(db, store, id) is { } owning && !await Rbx.Api.Infrastructure.PlacePermissions.CanSee(HttpContext, db, owning))
            return NotFound(new { errors = new[] { new { code = 20, message = "The asset id is invalid." } } });
        // A game's other places (teleport destinations): the game's info under that place's name, for the loading screen.
        if (place is null && store.Shared().SubPlaces.TryGetValue(id, out var universeId)
            && await db.Experiences.AsNoTracking().FirstOrDefaultAsync(e => e.Id == universeId) is { } game)
        {
            var name = store.Read(universeId).Places.FirstOrDefault(p => p.PlaceId == id)?.Name is { Length: > 0 } n ? n : game.Name;
            return Ok(Info(id, name, game.Description, 9, game.CreatorTargetId, game.CreatorType.ToString(),
                await CreatorName(game.CreatorType, game.CreatorTargetId), game.CreatedAt, false, null));
        }
        if (place is not null)
            return Ok(Info(id, place.Name, place.Description, 9, place.CreatorTargetId, place.CreatorType.ToString(),
                await CreatorName(place.CreatorType, place.CreatorTargetId), place.CreatedAt, false, null));
        // A hidden item is refused here: below, its id would be looked up at Roblox.
        if (await Rbx.Api.Site.DropGate.HiddenForAsync(db, HttpContext, id))
            return NotFound(new { errors = new[] { new { code = 20, message = "The asset id is invalid." } } });
        var item = await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id);
        // A Start Page template's place (Roblox's): Roblox's own product info, as Studio shows it when opening the template.
        if (item is null && await RobloxTemplates.UniverseAsync(http, log, rootPlaceId: id) is not null
            && await RobloxTemplates.RobloxJsonAsync(http, log, $"https://economy.roblox.com/v2/assets/{id}/details") is { } template)
            return Content(template, "application/json");
        // Any other id is Roblox's item (games use Roblox's own assets and GetProductInfo on them): Roblox's public info.
        if (item is null && id < 1_000_000_000_000_000 && await RobloxTemplates.RobloxJsonAsync(http, log, $"https://economy.roblox.com/v2/assets/{id}/details") is { } roblox)
            return Content(roblox, "application/json");
        if (item is null) return NotFound(new { errors = new[] { new { code = 20, message = "The asset id is invalid." } } });
        return Ok(Info(id, item.Name, item.Description, item.AssetTypeId, item.CreatorTargetId, item.CreatorType.ToString(),
            await CreatorName(item.CreatorType, item.CreatorTargetId), item.CreatedAt, item.IsForSale, item.PriceRobux));
    }

    // The creator's name and verified badge (the web client's loading screen shows the badge from Creator.HasVerifiedBadge).
    async Task<(string Name, bool Verified)> CreatorName(CreatorType type, long id)
    {
        if (type == CreatorType.User)
            return await db.Users.Where(u => u.Id == id).Select(u => new { u.Username, u.HasVerifiedBadge }).FirstOrDefaultAsync() is { } u
                ? (u.Username, u.HasVerifiedBadge) : ("", false);
        return await db.Groups.Where(g => g.Id == id).Select(g => new { g.Name, g.HasVerifiedBadge }).FirstOrDefaultAsync() is { } g
            ? (g.Name, g.HasVerifiedBadge) : ("", false);
    }

    
    static Dictionary<string, object?> Info(long id, string name, string? description, int assetType, long creatorId, string creatorType,
        (string Name, bool Verified) creator, DateTime created, bool forSale, long? price) => new()
    {
        ["TargetId"] = id, ["ProductType"] = "User Product", ["AssetId"] = id, ["ProductId"] = id, ["Name"] = name,
        ["Description"] = description ?? "", ["AssetTypeId"] = assetType,
        ["Creator"] = new Dictionary<string, object> { ["Id"] = creatorId, ["Name"] = creator.Name, ["CreatorType"] = creatorType, ["CreatorTargetId"] = creatorId, ["HasVerifiedBadge"] = creator.Verified },
        ["IconImageAssetId"] = 0, ["Created"] = created, ["Updated"] = created, ["PriceInRobux"] = forSale ? price : null,
        ["Sales"] = 0, ["IsNew"] = false, ["IsForSale"] = forSale, ["IsPublicDomain"] = false, ["IsLimited"] = false,
        ["IsLimitedUnique"] = false, ["Remaining"] = null, ["MinimumMembershipLevel"] = 0,
    };
}
