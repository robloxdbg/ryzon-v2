using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Controllers;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

[ApiController]
public class InventoryCategoriesController(AppDb db) : ControllerBase
{
    async Task CheckInventory(long id)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id)
            ?? throw ApiException.BadRequest(1, "The user is invalid.");
        if (!await Privacy.SeesInventory(db, HttpContext.CurrentUserOrNull()?.Id, user))
            throw ApiException.Forbidden(11, "You don't have permissions to view the specified user's inventory.");
    }

    static int Offset(string? cursor) => int.TryParse(cursor, out var value) && value >= 0 ? value : 0;

    static object Page<T>(IReadOnlyList<T> rows, int offset, int limit) => new
    {
        data = rows.Take(limit),
        previousPageCursor = offset > 0 ? Math.Max(0, offset - limit).ToString() : null,
        nextPageCursor = rows.Count > limit ? (offset + limit).ToString() : null,
    };

    [HttpGet("/_h/inventory/v1/users/{id:long}/places/inventory")]
    public async Task<object> Places(long id, [FromQuery] int itemsPerPage = 25, [FromQuery] string? cursor = null,
        [FromQuery] string? placesTab = null)
    {
        await CheckInventory(id);
        var viewerId = HttpContext.CurrentUserOrNull()?.Id;
        var q = db.Experiences.AsNoTracking().Where(e => e.IsPublic || (e.CreatorType == CreatorType.User && e.CreatorTargetId == viewerId));
        q = placesTab?.ToLowerInvariant() switch
        {
            "favorites" => q.Where(e => db.ExperienceFavorites.Any(f => f.UserId == id && f.ExperienceId == e.Id)),
            "purchased" => q.Where(e => db.UserAssets.Any(a => a.UserId == id && a.Item.AssetTypeId == 9
                && (a.Item.Id == e.RootPlaceId || a.Item.SourceAssetId == e.RootPlaceId))),
            "othergames" => q.Where(e => e.CreatorType != CreatorType.User || e.CreatorTargetId != id)
                .Where(e => db.ExperiencePlays.Any(p => p.UserId == id && p.ExperienceId == e.Id)),
            _ => q.Where(e => e.CreatorType == CreatorType.User && e.CreatorTargetId == id),
        };
        var offset = Offset(cursor);
        var limit = Math.Clamp(itemsPerPage, 1, 100);
        var rows = await q.OrderByDescending(e => e.Id).Skip(offset).Take(limit + 1).Select(e => new
        {
            placeId = e.RootPlaceId, universeId = e.Id, e.Name, priceInRobux = (long?)null,
            creator = new { id = e.CreatorTargetId, type = e.CreatorType.ToString(),
                name = e.CreatorType == CreatorType.User ? db.Users.Where(u => u.Id == e.CreatorTargetId).Select(u => u.Username).FirstOrDefault()
                    : db.Groups.Where(g => g.Id == e.CreatorTargetId).Select(g => g.Name).FirstOrDefault() },
        }).ToListAsync();
        return Page(rows, offset, limit);
    }

    [HttpGet("/_h/catalog/v1/users/{id:long}/bundles")]
    [HttpGet("/_h/catalog/v1/users/{id:long}/bundles/{bundleType:int}")]
    public async Task<object> Bundles(long id, int? bundleType, [FromQuery] int limit = 25, [FromQuery] string? cursor = null,
        [FromQuery] string? sortOrder = null)
    {
        await CheckInventory(id);
        limit = Math.Clamp(limit, 1, 100);
        var offset = Offset(cursor);
        var q = db.CatalogItems.AsNoTracking().Where(i => i.ItemType == ItemType.Bundle && i.TakenDownAt == null
            && db.UserAssets.Any(a => a.UserId == id && a.CatalogItemId == i.Id));
        if (bundleType is { } type) q = q.Where(i => (i.BundleType ?? 1) == type);
        q = sortOrder == "Asc" ? q.OrderBy(i => i.Id) : q.OrderByDescending(i => i.Id);
        var rows = await q.Skip(offset).Take(limit + 1).ToListAsync();
        var names = await CatalogController.CreatorNames(db, rows);
        var verified = await CatalogController.VerifiedCreators(db, rows);
        return Page(rows.Select(i => new
        {
            i.Id, i.Name, bundleType = BundlesController.TypeNames.GetValueOrDefault(i.BundleType ?? 1),
            creator = new { id = i.CreatorTargetId, type = i.CreatorType.ToString(), name = names.GetValueOrDefault((i.CreatorType, i.CreatorTargetId)),
                hasVerifiedBadge = verified.Contains((i.CreatorType, i.CreatorTargetId)) },
        }).ToList(), offset, limit);
    }

    [HttpGet("/_h/apis/game-passes/v1/users/{id:long}/game-passes")]
    public async Task<object> Passes(long id, [FromQuery] int count = 25, [FromQuery] long? exclusiveStartId = null)
    {
        await CheckInventory(id);
        var items = await db.CatalogItems.AsNoTracking().Where(i => i.AssetTypeId == 34 && i.TakenDownAt == null
            && (exclusiveStartId == null || i.Id < exclusiveStartId)
            && db.UserAssets.Any(a => a.UserId == id && a.CatalogItemId == i.Id))
            .OrderByDescending(i => i.Id).Take(Math.Clamp(count, 1, 100)).ToListAsync();
        var names = await CatalogController.CreatorNames(db, items);
        return new
        {
            gamePasses = items.Select(i => new
            {
                gamePassId = i.Id, i.Name, price = i.PriceRobux, i.IsForSale,
                creator = new { creatorId = i.CreatorTargetId, creatorType = i.CreatorType.ToString(),
                    name = names.GetValueOrDefault((i.CreatorType, i.CreatorTargetId)) },
            }),
        };
    }
}
