using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Catalog;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;





[ApiController]
public partial class ProfileApiController(AppDb db) : ControllerBase
{
    static readonly object PendingThumb = new { Final = false, Url = (string?)null, RetryUrl = (string?)null, UserId = 0, EndpointType = "Avatar" };

    [GeneratedRegex("[^A-Za-z0-9]+")] private static partial Regex NonSlug();

    
    static readonly JsonSerializerOptions Pascal = new() { PropertyNamingPolicy = null };
    static string Slug(string name) => NonSlug().Replace(name, "-").Trim('-');

    

    
    [HttpGet("/users/profile/robloxcollections-json")]
    public async Task<IActionResult> Collections([FromQuery] long userId)
    {
        var items = await ProfileShowcaseController.ItemsOf(db, userId, HttpContext.CurrentUserOrNull()?.Id);
        return new JsonResult(new
        {
            CollectionsItems = items.Select(i => new
            {
                Name = i.Name, AssetSeoUrl = $"/catalog/{i.Id}/{Slug(i.Name)}", Thumbnail = PendingThumb,
                AssetRestrictionIcon = i.Limited == LimitedKind.Limited ? new { CssTag = "limited" } : i.Limited == LimitedKind.LimitedUnique || i.TotalQuantity != null ? new { CssTag = "limited-unique" } : null,
                HasPremiumBenefit = false,
            }),
        }, Pascal);
    }

    
    [HttpGet("/users/profile/playerassets-json")]
    [HttpGet("/_h/apis/showcases-api/v1/users/profile/playerassets-json")] 
    public async Task<IActionResult> PlayerAssets([FromQuery] long userId, [FromQuery] int assetTypeId)
    {
        var items = await DropGate.Discoverable(db, db.CatalogItems.AsNoTracking())
            .Where(i => i.CreatorType == CreatorType.User && i.CreatorTargetId == userId && i.AssetTypeId == assetTypeId && i.TakenDownAt == null)
            .OrderByDescending(i => i.CreatedAt).Take(7).Select(i => new { i.Id, i.Name }).ToListAsync();
        var typeName = Taxonomy.AssetTypes.TryGetValue(assetTypeId, out var n) ? n : "Items";
        return new JsonResult(new
        {
            Title = typeName + "s",
            Assets = items.Take(6).Select(i => new { Name = i.Name, AssetSeoUrl = $"/catalog/{i.Id}/{Slug(i.Name)}", Thumbnail = PendingThumb }),
            AssetTypeInventoryUrl = $"/users/{userId}/inventory#!/{typeName.ToLowerInvariant()}s",
            IsSeeAllHeaderButtonVisible = items.Count > 6,
            IsProfileAssetAttributionEnabled = false,
        }, Pascal);
    }

    

    [HttpGet("/_h/games/v2/users/{id:long}/games")]
    public async Task<object> UserGames(long id, [FromQuery] int limit = 50)
    {
        limit = Math.Clamp(limit, 1, 100);
        var data = await db.Experiences.AsNoTracking()
            .Where(e => e.CreatorType == CreatorType.User && e.CreatorTargetId == id && e.IsPublic)
            .OrderByDescending(e => e.Visits).ThenBy(e => e.Id).Take(limit)
            .Select(e => new
            {
                id = e.Id, name = e.Name, description = e.Description,
                creator = new { id, type = "User" }, rootPlace = new { id = e.RootPlaceId, type = "Place" },
                created = e.CreatedAt, updated = e.UpdatedAt, placeVisits = e.Visits,
            }).ToListAsync();
        return new { previousPageCursor = (string?)null, nextPageCursor = (string?)null, data };
    }

    [HttpGet("/_h/groups/v1/groups/metadata")]
    public async Task<object> GroupsMetadata()
    {
        var me = HttpContext.CurrentUserOrNull();
        return new
        {
            groupLimit = 100,
            currentGroupCount = me is null ? 0 : await db.GroupMembers.CountAsync(m => m.UserId == me.Id),
            groupStatusMaxLength = 255, groupPostMaxLength = 500,
            isGroupWallNotificationsEnabled = false, groupWallNotificationsSubscribeIntervalInMilliseconds = 60000,
            areProfileGroupsHidden = false, isGroupDetailsPolicyEnabled = true, showPreviousGroupNames = true,
        };
    }

    
    [HttpPost("/_h/groups/v1/groups/policies")]
    public async Task<object> GroupPolicies()
    {
        using var doc = await JsonDocument.ParseAsync(Request.Body);
        var ids = JsonIds.Ids(doc.RootElement, "groupIds", 100);
        var existing = await db.Groups.Where(g => ids.Contains(g.Id)).Select(g => g.Id).ToListAsync();
        return new { groups = existing.Select(id => new { canViewGroup = true, groupId = id }) };
    }

    



}
