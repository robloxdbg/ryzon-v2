using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;
using Rbx.Api.Notifications;

namespace Rbx.Api.Controllers;

[ApiController]
public class FriendsController(AppDb db, NotificationService notes, Rbx.Api.Realtime.RealtimePublisher realtime) : ControllerBase
{
    public const int MaxFriends = 200;

    static (long A, long B) Pair(long x, long y) => x < y ? (x, y) : (y, x);

    async Task EnsureUser(long id)
    {
        if (!await db.Users.AnyAsync(u => u.Id == id)) throw ApiException.NotFound("The target user is invalid or does not exist.");
    }

    Task<bool> AreFriends(long x, long y) { var (a, b) = Pair(x, y); return db.Friendships.AnyAsync(f => f.UserA == a && f.UserB == b); }
    Task<int> FriendCount(long id) => db.Friendships.CountAsync(f => f.UserA == id || f.UserB == id);

    [HttpGet("/v1/users/{id:long}/friends")]
    [HttpGet("/_h/friends/v1/users/{id:long}/friends")]
    public async Task<object> List(long id)
    {
        await EnsureUser(id);
        var ids = db.Friendships.Where(f => f.UserA == id).Select(f => f.UserB).Union(db.Friendships.Where(f => f.UserB == id).Select(f => f.UserA));
        var data = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).OrderBy(u => u.Username)
            .Select(u => new { id = u.Id, name = u.Username, displayName = u.DisplayName }).ToListAsync();
        return new { data };
    }

    [HttpGet("/v1/users/{id:long}/friends/count")]
    public async Task<object> Count(long id) { await EnsureUser(id); return new { count = await FriendCount(id) }; }

    [HttpGet("/v1/my/friends/requests")]
    public async Task<object> Requests()
    {
        var me = HttpContext.RequireUser();
        var data = await (from r in db.FriendRequests where r.ToUserId == me.Id
                          join u in db.Users on r.FromUserId equals u.Id
                          orderby r.CreatedAt descending
                          select new { id = u.Id, name = u.Username, displayName = u.DisplayName, created = r.CreatedAt }).ToListAsync();
        return new { data };
    }

    
    [HttpPost("/v1/users/{id:long}/request-friendship")]
    [HttpPost("/_h/friends/v1/users/{id:long}/request-friendship")]
    public async Task<object> SendRequest(long id)
    {
        var me = HttpContext.RequireUser();
        if (id == me.Id) throw ApiException.BadRequest(7, "The user cannot be friends with itself.");
        await EnsureUser(id);
        if (await Rbx.Api.Site.BlocksController.Either(db, me.Id, id)) throw ApiException.BadRequest(29, "You cannot send a friend request to this user.");
        if (await AreFriends(me.Id, id)) throw ApiException.BadRequest(5, "The target user is already a friend.");
        if (await db.FriendRequests.AnyAsync(r => r.FromUserId == id && r.ToUserId == me.Id)) return await Accept(id);
        if (await db.FriendRequests.AnyAsync(r => r.FromUserId == me.Id && r.ToUserId == id)) return new { success = true };
        if (await FriendCount(me.Id) >= MaxFriends) throw ApiException.BadRequest(31, "User with max friends sent friend request.");
        db.FriendRequests.Add(new FriendRequest { FromUserId = me.Id, ToUserId = id });
        notes.Add(id, NotificationCategory.FriendRequestReceived, me.Id);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { return new { success = true }; } 
        await realtime.FriendshipEventAsync("FriendshipRequested", me.Id, id);
        return new { success = true };
    }

    [HttpPost("/v1/users/{id:long}/accept-friend-request")]
    [HttpPost("/_h/friends/v1/users/{id:long}/accept-friend-request")]
    public async Task<object> Accept(long id)
    {
        var me = HttpContext.RequireUser();
        await using var t = await db.Database.BeginTransactionAsync();
        var n = await db.FriendRequests.Where(r => r.FromUserId == id && r.ToUserId == me.Id).ExecuteDeleteAsync();
        if (n == 0) throw ApiException.BadRequest(10, "The friend request does not exist.");
        if (await FriendCount(me.Id) >= MaxFriends || await FriendCount(id) >= MaxFriends) throw ApiException.BadRequest(12, "The user has reached the maximum number of friends.");
        await db.FriendRequests.Where(r => r.FromUserId == me.Id && r.ToUserId == id).ExecuteDeleteAsync();
        var (a, b) = Pair(me.Id, id);
        db.Friendships.Add(new Friendship { UserA = a, UserB = b });
        notes.Add(id, NotificationCategory.FriendRequestAccepted, me.Id);
        await db.SaveChangesAsync();
        await t.CommitAsync();
        Rbx.Api.Site.ChatController.FriendsChanged(me.Id); Rbx.Api.Site.ChatController.FriendsChanged(id);
        await realtime.FriendshipEventAsync("FriendshipCreated", me.Id, id);
        return new { success = true };
    }

    [HttpPost("/v1/users/{id:long}/decline-friend-request")]
    [HttpPost("/_h/friends/v1/users/{id:long}/decline-friend-request")]
    public async Task<object> Decline(long id)
    {
        var me = HttpContext.RequireUser();
        var n = await db.FriendRequests.Where(r => r.FromUserId == id && r.ToUserId == me.Id).ExecuteDeleteAsync();
        if (n == 0) throw ApiException.BadRequest(10, "The friend request does not exist.");
        await realtime.FriendshipEventAsync("FriendshipDeclined", me.Id, id);
        return new { success = true };
    }

    
    [HttpPost("/_h/friends/v1/user/friend-requests/decline-all")]
    public async Task<object> DeclineAll()
    {
        var me = HttpContext.RequireUser();
        var from = await db.FriendRequests.Where(r => r.ToUserId == me.Id).Select(r => r.FromUserId).ToListAsync();
        await db.FriendRequests.Where(r => r.ToUserId == me.Id).ExecuteDeleteAsync();
        foreach (var id in from) await realtime.FriendshipEventAsync("FriendshipDeclined", me.Id, id);
        return new { };
    }

    [HttpPost("/v1/users/{id:long}/unfriend")]
    [HttpPost("/_h/friends/v1/users/{id:long}/unfriend")]
    public async Task<object> Unfriend(long id)
    {
        var me = HttpContext.RequireUser();
        var (a, b) = Pair(me.Id, id);
        // Trusted Friends (unfiltered chat) ends with the friendship, or befriending again would bring it back unasked.
        await db.TrustedFriends.Where(t => t.UserId == a && t.FriendId == b || t.UserId == b && t.FriendId == a).ExecuteDeleteAsync();
        if (await db.Friendships.Where(f => f.UserA == a && f.UserB == b).ExecuteDeleteAsync() > 0)
            await realtime.FriendshipEventAsync("FriendshipDestroyed", me.Id, id);
        return new { success = true };
    }

    [HttpPost("/v1/users/{id:long}/follow")]
    [HttpPost("/_h/friends/v1/users/{id:long}/follow")]
    public async Task<object> FollowUser(long id)
    {
        var me = HttpContext.RequireUser();
        if (id == me.Id) throw ApiException.BadRequest(8, "The user cannot follow itself.");
        await EnsureUser(id);
        if (await Rbx.Api.Site.BlocksController.Either(db, me.Id, id)) throw ApiException.BadRequest(29, "You cannot follow this user.");
        if (!await db.Follows.AnyAsync(f => f.FollowerId == me.Id && f.FolloweeId == id))
        {
            db.Follows.Add(new Follow { FollowerId = me.Id, FolloweeId = id });
            try { await db.SaveChangesAsync(); } catch (DbUpdateException) {  }
        }
        return new { success = true };
    }

    [HttpPost("/v1/users/{id:long}/unfollow")]
    [HttpPost("/_h/friends/v1/users/{id:long}/unfollow")]
    public async Task<object> Unfollow(long id)
    {
        var me = HttpContext.RequireUser();
        await db.Follows.Where(f => f.FollowerId == me.Id && f.FolloweeId == id).ExecuteDeleteAsync();
        return new { success = true };
    }
}
