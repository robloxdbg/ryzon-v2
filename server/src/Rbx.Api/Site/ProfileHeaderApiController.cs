using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;





[ApiController]
public class ProfileHeaderApiController(AppDb db) : ControllerBase
{
    
    [HttpGet("/_h/friends/v1/metadata")]
    public async Task<object> FriendsMetadata([FromQuery] long targetUserId)
    {
        HttpContext.RequireUser();
        var u = await db.Users.AsNoTracking().Where(x => x.Id == targetUserId).Select(x => new { x.Username, x.DisplayName }).FirstOrDefaultAsync()
            ?? throw ApiException.BadRequest(1, "The target user is invalid or does not exist.");
        return new
        {
            isFriendsFilterBarEnabled = false, isFriendsPageSortExperimentEnabled = false, isFriendsUserDataStoreCacheEnabled = false,
            frontendFriendsUserDataStoreCacheTTLInMS = 0, isSortFriendsInApiExperimentEnabled = false,
            userName = u.Username, displayName = u.DisplayName,
        };
    }

    [HttpGet("/_h/friends/v1/users/{id:long}/followers/count")]
    public async Task<object> FollowersCount(long id) => new { count = await db.Follows.CountAsync(f => f.FolloweeId == id) };

    // The profile's RAP: the recent average price of every limited copy the user owns.
    [HttpGet("/_h/ryzon/users/{id:long}/rap")]
    public async Task<object> Rap(long id)
    {
        var owner = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id) ?? throw ApiException.NotFound("The user id is invalid.");
        if (!await Privacy.SeesInventory(db, HttpContext.CurrentUserOrNull()?.Id, owner)) throw ApiException.Forbidden(1, "You don't have permissions to view the specified user's inventory.");
        var copies = db.UserAssets.Where(a => a.UserId == id && a.Item.Limited != LimitedKind.None && a.Item.TakenDownAt == null);
        return new { rap = await copies.SumAsync(a => (long?)a.Item.RecentAveragePrice) ?? 0, items = await copies.CountAsync() };
    }

    [HttpGet("/_h/friends/v1/users/{id:long}/followings/count")]
    public async Task<object> FollowingsCount(long id) => new { count = await db.Follows.CountAsync(f => f.FollowerId == id) };

    
    [HttpGet("/_h/friends/v1/users/{id:long}/friends/statuses")]
    public async Task<object> FriendStatuses(long id, [FromServices] Rbx.Api.Infrastructure.EngineHost engine)
    {
        var meId = engine.Authorized(Request) ? id : HttpContext.RequireUser().Id;
        if (id != meId) throw ApiException.Forbidden(0, "Authorization has been denied for this request.");
        
        var ids = Request.Query["userIds"].Concat(Request.Query["userIds[]"]).SelectMany(v => (v ?? "").Split(','))
            .Select(x => long.TryParse(x, out var v) ? v : 0).Where(x => x > 0).Distinct().Take(100).ToList();
        var data = new List<object>();
        foreach (var other in ids)
        {
            var (a, b) = meId < other ? (meId, other) : (other, meId);
            var status = await db.Friendships.AnyAsync(f => f.UserA == a && f.UserB == b) ? "Friends"
                : await db.FriendRequests.AnyAsync(r => r.FromUserId == meId && r.ToUserId == other) ? "RequestSent"
                : await db.FriendRequests.AnyAsync(r => r.FromUserId == other && r.ToUserId == meId) ? "RequestReceived"
                : "NotFriends";
            data.Add(new { id = other, status });
        }
        return new { data };
    }

    
    [HttpPost("/_h/friends/v1/user/following-exists")]
    public async Task<object> FollowingExists()
    {
        var me = HttpContext.RequireUser();
        using var doc = await JsonDocument.ParseAsync(Request.Body);
        var ids = JsonIds.Ids(doc.RootElement, "targetUserIds", 100);
        var following = await db.Follows.Where(f => f.FollowerId == me.Id && ids.Contains(f.FolloweeId)).Select(f => f.FolloweeId).ToListAsync();
        var followedBy = await db.Follows.Where(f => f.FolloweeId == me.Id && ids.Contains(f.FollowerId)).Select(f => f.FollowerId).ToListAsync();
        return new { followings = ids.Select(i => new { isFollowing = following.Contains(i), isFollowed = followedBy.Contains(i), userId = i }) };
    }

    
    
    

    [HttpGet("/_h/apis/access-management/v1/upsell-feature-access")]
    public async Task<IActionResult> UpsellFeatureAccess([FromQuery] string? featureName, [FromServices] Data.AppDb db)
    {
        var me = HttpContext.RequireUser();
        
        
        if (featureName == "IsRobloxPlusSubscribed")
        {
            var plus = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AnyAsync(db.PremiumMemberships, m => m.UserId == me.Id && m.ExpiresAt > DateTime.UtcNow);
            return Ok(new { featureName, access = plus ? "Granted" : "Actionable", recourse = (object?)null,
                recourses = plus ? null : new[] { new { action = "Subscription" } }, v2Recourses = plus ? null : new[] { new[] { new { action = "Subscription" } } }, shouldPrompt = !plus });
        }
        return Ok(new { featureName, access = "Denied", recourse = (object?)null, recourses = (object?)null, v2Recourses = (object?)null, shouldPrompt = false });
    }
}
