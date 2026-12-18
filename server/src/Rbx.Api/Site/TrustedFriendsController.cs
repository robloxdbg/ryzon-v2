using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;
namespace Rbx.Api.Site;

public static class Trust
{
                                                                                                                              
    public static async Task<List<long>> Mutual(AppDb db, long user, IReadOnlyCollection<long> ids) =>
        ids.Count == 0 ? [] : await db.TrustedFriends.AsNoTracking()
            .Where(t => t.Accepted && ((t.UserId == user && ids.Contains(t.FriendId)) || (t.FriendId == user && ids.Contains(t.UserId))))
            .Select(t => t.UserId == user ? t.FriendId : t.UserId).Distinct().ToListAsync();

    public static async Task<bool> Are(AppDb db, long a, long b) => (await Mutual(db, a, [b])).Count > 0;
}

                                                                                                                         
[ApiController]
public class TrustedFriendsController(AppDb db, Rbx.Api.Realtime.RealtimePublisher realtime) : ControllerBase
{
    const string Base = "/_h/friends/v1/my/trusted-friends";

    async Task<bool> AreFriends(long a, long b) { var (x, y) = a < b ? (a, b) : (b, a); return await db.Friendships.AnyAsync(f => f.UserA == x && f.UserB == y); }

    [HttpGet(Base + "/{id:long}/status")]
    public async Task<object> Status(long id)
    {
        var me = HttpContext.RequireUser();
        var rows = await db.TrustedFriends.AsNoTracking().Where(t => (t.UserId == me.Id && t.FriendId == id) || (t.UserId == id && t.FriendId == me.Id)).ToListAsync();
        if (rows.Any(r => r.Accepted)) return new { status = "TrustedFriends" };
        if (rows.Any(r => r.UserId == me.Id)) return new { status = "RequestSent" };
        if (rows.Any(r => r.UserId == id)) return new { status = "RequestReceived" };
        return new { status = await AreFriends(me.Id, id) ? "Friends" : "NotFriends" };
    }

    [HttpPost(Base + "/{id:long}/request")]
    public async Task<IActionResult> Request(long id)
    {
        var me = HttpContext.RequireUser();
        if (id == me.Id || !await AreFriends(me.Id, id)) return BadRequest(new { errors = new[] { new { code = 1, message = "You can only add friends as Trusted Friends." } } });
        var incoming = await db.TrustedFriends.FirstOrDefaultAsync(t => t.UserId == id && t.FriendId == me.Id);
        if (incoming is not null) { incoming.Accepted = true; await db.SaveChangesAsync(); await Unlocked(me.Id, id); return Ok(new { status = "TrustedFriends" }); }
        if (!await db.TrustedFriends.AnyAsync(t => t.UserId == me.Id && t.FriendId == id)) { db.TrustedFriends.Add(new TrustedFriend { UserId = me.Id, FriendId = id }); await db.SaveChangesAsync(); }
        return Ok(new { status = "RequestSent" });
    }

    [HttpPost(Base + "/{id:long}/accept")]
    public async Task<IActionResult> Accept(long id) => await Request(id);

    [HttpPost(Base + "/{id:long}/decline")]
    [HttpDelete(Base + "/{id:long}")]
    public async Task<IActionResult> Remove(long id)
    {
        var me = HttpContext.RequireUser();
        var had = await db.TrustedFriends.AnyAsync(t => t.Accepted && ((t.UserId == me.Id && t.FriendId == id) || (t.UserId == id && t.FriendId == me.Id)));
        await db.TrustedFriends.Where(t => (t.UserId == me.Id && t.FriendId == id) || (t.UserId == id && t.FriendId == me.Id)).ExecuteDeleteAsync();
        if (had) await Changed(me.Id, id);
        return Ok(new { });
    }

    [HttpGet(Base + "/requests")]
    public async Task<object> Requests()
    {
        var me = HttpContext.RequireUser();
        var from = await db.TrustedFriends.AsNoTracking().Where(t => t.FriendId == me.Id && !t.Accepted).OrderByDescending(t => t.CreatedAt).Take(100).ToListAsync();
        var users = await db.Users.AsNoTracking().Where(u => from.Select(f => f.UserId).Contains(u.Id)).ToDictionaryAsync(u => u.Id);
        return new { previousPageCursor = (string?)null, nextPageCursor = (string?)null,
            data = from.Where(f => users.ContainsKey(f.UserId)).Select(f => new { id = f.UserId, name = users[f.UserId].Username, displayName = users[f.UserId].DisplayName, created = f.CreatedAt }) };
    }

                                                                                                     
    async Task Unlocked(long a, long b) => await Changed(a, b);
    async Task Changed(long a, long b)
    {
        var key = a < b ? $"{a}:{b}" : $"{b}:{a}";
        var cid = await db.Conversations.Where(c => c.OneToOneKey == key).Select(c => (Guid?)c.Id).FirstOrDefaultAsync();
        if (cid is null) return;
        await realtime.ChannelEventAsync([a, b], "ConversationBackfilled", cid.Value, a);
    }
}
