using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;





[ApiController]
public class BlocksController(AppDb db) : ControllerBase
{
    public const int MaxBlocked = 500;

    public static Task<bool> Either(AppDb db, long a, long b) =>
        db.UserBlocks.AnyAsync(x => x.BlockerId == a && x.BlockedId == b || x.BlockerId == b && x.BlockedId == a);

    [HttpPost("/_h/apis/user-blocking-api/v1/users/{id:long}/block-user")]
    public async Task<object> Block(long id)
    {
        var me = HttpContext.RequireUser();
        if (id == me.Id) throw ApiException.BadRequest(1, "You cannot block yourself.");
        if (!await db.Users.AnyAsync(u => u.Id == id)) throw ApiException.NotFound("The user id is invalid.");
        if (await db.UserBlocks.AnyAsync(x => x.BlockerId == me.Id && x.BlockedId == id)) return new { };
        if (await db.UserBlocks.CountAsync(x => x.BlockerId == me.Id) >= MaxBlocked) throw ApiException.BadRequest(2, "You have blocked too many users.");
        db.UserBlocks.Add(new UserBlock { BlockerId = me.Id, BlockedId = id });
        await db.SaveChangesAsync();
        await db.Friendships.Where(f => f.UserA == me.Id && f.UserB == id || f.UserA == id && f.UserB == me.Id).ExecuteDeleteAsync();
        await db.TrustedFriends.Where(t => t.UserId == me.Id && t.FriendId == id || t.UserId == id && t.FriendId == me.Id).ExecuteDeleteAsync();
        await db.FriendRequests.Where(f => f.FromUserId == me.Id && f.ToUserId == id || f.FromUserId == id && f.ToUserId == me.Id).ExecuteDeleteAsync();
        await db.Follows.Where(f => f.FollowerId == me.Id && f.FolloweeId == id || f.FollowerId == id && f.FolloweeId == me.Id).ExecuteDeleteAsync();
        return new { };
    }

    [HttpPost("/_h/apis/user-blocking-api/v1/users/{id:long}/unblock-user")]
    public async Task<object> Unblock(long id)
    {
        var me = HttpContext.RequireUser();
        await db.UserBlocks.Where(x => x.BlockerId == me.Id && x.BlockedId == id).ExecuteDeleteAsync();
        return new { };
    }

    [HttpGet("/_h/apis/user-blocking-api/v1/users/{id:long}/is-blocked")]
    public async Task<bool> IsBlocked(long id)
    {
        var me = HttpContext.RequireUser();
        return await db.UserBlocks.AnyAsync(x => x.BlockerId == me.Id && x.BlockedId == id);
    }

    [HttpGet("/_h/apis/user-blocking-api/v1/users/get-blocked-users")]
    public async Task<object> Blocked()
    {
        var me = HttpContext.RequireUser();
        var ids = await db.UserBlocks.Where(x => x.BlockerId == me.Id).OrderByDescending(x => x.CreatedAt).Select(x => x.BlockedId).ToListAsync();
        return new { data = new { blockedUserIds = ids, cursor = (string?)null } };
    }

    [HttpGet("/_h/accountsettings/v1/users/get-detailed-blocked-users")]
    public async Task<object> Detailed()
    {
        var me = HttpContext.RequireUser();
        var users = await db.UserBlocks.Where(x => x.BlockerId == me.Id).OrderByDescending(x => x.CreatedAt)
            .Join(db.Users, b => b.BlockedId, u => u.Id, (b, u) => new { userId = u.Id, name = u.Username, displayName = u.DisplayName }).ToListAsync();
        return new { blockedUsers = users, maxBlockedUsers = MaxBlocked, total = users.Count };
    }

    [HttpPost("/_h/apis/user-blocking-api/v1/users/batch-check-reciprocal-block")]
    public async Task<object> Reciprocal()
    {
        var me = HttpContext.RequireUser();
        using var doc = await JsonDocument.ParseAsync(Request.Body);
        var ids = JsonIds.Ids(doc.RootElement, "userIds", 200);
        var rows = await db.UserBlocks.Where(x => x.BlockerId == me.Id && ids.Contains(x.BlockedId) || x.BlockedId == me.Id && ids.Contains(x.BlockerId)).ToListAsync();
        return new
        {
            users = ids.Select(id => new
            {
                userId = id, isBlocked = rows.Any(r => r.BlockerId == me.Id && r.BlockedId == id), isBlockingViewer = rows.Any(r => r.BlockerId == id && r.BlockedId == me.Id),
            }),
        };
    }
}
