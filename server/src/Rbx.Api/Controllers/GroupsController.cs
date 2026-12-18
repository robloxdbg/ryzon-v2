using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;
using Rbx.Api.Notifications;

namespace Rbx.Api.Controllers;

public record CreateGroupRequest([Required, MaxLength(50)] string Name, [MaxLength(1000)] string? Description, bool PublicGroup = true);
public record WallPostRequest([Required, MaxLength(500)] string Body);


public class GroupOptions
{
    public long CreateCostRobux { get; set; } = 100;
    public int MaxMemberships { get; set; } = 100;
}

[ApiController]
public class GroupsController(AppDb db, Microsoft.Extensions.Options.IOptions<GroupOptions> opt, NotificationService notes) : ControllerBase
{
    async Task<Group> Load(long id) => await db.Groups.AsNoTracking().Include(g => g.Owner).FirstOrDefaultAsync(g => g.Id == id) ?? throw ApiException.NotFound("Group is invalid or does not exist.");
    Task<GroupMember?> Membership(long groupId, long userId) => db.GroupMembers.Include(m => m.Role).FirstOrDefaultAsync(m => m.GroupId == groupId && m.UserId == userId);

    object Dto(Group g, int members) => new
    {
        id = g.Id, name = g.Name, description = g.Description,
        owner = new { userId = g.OwnerId, username = g.Owner.Username, displayName = g.Owner.DisplayName },
        memberCount = members, publicEntryAllowed = g.JoinMode == JoinMode.Anyone, created = g.CreatedAt,
    };

    [HttpPost("/v1/groups/create")]
    public async Task<object> Create(CreateGroupRequest req)
    {
        var g = await CreateGroupAsync(db, opt.Value, HttpContext.RequireUser().Id, req.Name, req.Description, req.PublicGroup);
        return new { id = g.Id, name = g.Name };
    }

    
    
    
    
    
    public static async Task<Group> CreateGroupAsync(AppDb db, GroupOptions opt, long userId, string rawName, string? description, bool publicGroup,
        Func<Group, Task>? beforeCommit = null)
    {
        // Error codes are the ones Roblox's create page switches on (groupsConstants.errorCodes.internal); messages are shown by the 2021 form.
        var name = (rawName ?? "").Trim();
        if (name.Length > 50) throw ApiException.BadRequest(19, "Name is too long (at most 50 characters).");
        if (name.Length < 2) throw ApiException.BadRequest(13, "Name is invalid (at least 2 characters).");
        if ((description ?? "").Length > 1000) throw ApiException.BadRequest(18, "Description is too long.");
        if (await db.GroupMembers.CountAsync(m => m.UserId == userId) >= opt.MaxMemberships) throw ApiException.BadRequest(11, "You are in the maximum number of groups.");

        if (opt.CreateCostRobux > 0) await Privacy.EnsureCanSpend(db, userId);
        await using var t = await db.Database.BeginTransactionAsync();
        
        var cost = opt.CreateCostRobux;
        var debited = await db.Users.Where(u => u.Id == userId && u.Robux >= cost).ExecuteUpdateAsync(s => s.SetProperty(u => u.Robux, u => u.Robux - cost));
        if (debited == 0) throw ApiException.BadRequest(12, $"You need {cost:N0} Robux to create a community.");
        if (await db.Groups.AnyAsync(g => g.Name == name)) throw ApiException.BadRequest(20, "Name is already taken.");

        var g = new Group { Name = name, Description = (description ?? "").Trim(), OwnerId = userId, JoinMode = publicGroup ? JoinMode.Anyone : JoinMode.Manual };
        db.Groups.Add(g);
        await db.SaveChangesAsync();
        var member = new GroupRole { GroupId = g.Id, Name = "Member", Rank = 1 };
        var admin = new GroupRole { GroupId = g.Id, Name = "Admin", Rank = 254, CanDeleteWall = true, CanManageMembers = true, CanPostShout = true };
        var owner = new GroupRole { GroupId = g.Id, Name = "Owner", Rank = 255, CanDeleteWall = true, CanManageMembers = true, CanPostShout = true };
        db.GroupRoles.AddRange(new GroupRole { GroupId = g.Id, Name = "Guest", Rank = 0, CanPostWall = false }, member, admin, owner);
        await db.SaveChangesAsync();
        db.GroupMembers.Add(new GroupMember { GroupId = g.Id, UserId = userId, RoleId = owner.Id });
        if (cost > 0) db.Transactions.Add(new Transaction { UserId = userId, Kind = TransactionKind.Purchase, Description = $"Group creation: {g.Name}", CounterpartyGroupId = g.Id, Amount = -cost });
        if (beforeCommit is not null) await beforeCommit(g);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { throw ApiException.BadRequest(20, "Name is already taken."); }
        await t.CommitAsync();
        return g;
    }

    [HttpGet("/v1/groups/{id:long}")]
    public async Task<object> Get(long id)
    {
        var g = await Load(id);
        return Dto(g, await db.GroupMembers.CountAsync(m => m.GroupId == id));
    }

    [HttpGet("/v1/groups/search")]
    public async Task<object> Search([FromQuery] string? keyword, [FromQuery] int limit = 10, [FromQuery] string? cursor = null)
    {
        keyword = (keyword ?? "").Trim();
        if (keyword.Length < 1) throw ApiException.BadRequest(5, "Keyword is required.");
        limit = limit is 10 or 25 or 50 or 100 ? limit : 10;
        var offset = Cursor.Decode(cursor);
        var pattern = "%" + Like.Escape(keyword) + "%";
        var rows = await db.Groups.AsNoTracking().Include(g => g.Owner)
            .Where(g => EF.Functions.ILike(g.Name, pattern, "\\"))
            .OrderByDescending(g => db.GroupMembers.Count(m => m.GroupId == g.Id)).ThenBy(g => g.Id)
            .Skip(offset).Take(limit + 1)
            .Select(g => new { g, members = db.GroupMembers.Count(m => m.GroupId == g.Id) }).ToListAsync();
        return new
        {
            keyword,
            previousPageCursor = offset > 0 ? Cursor.Encode(Math.Max(0, offset - limit)) : null,
            nextPageCursor = rows.Count > limit ? Cursor.Encode(offset + limit) : null,
            data = rows.Take(limit).Select(r => Dto(r.g, r.members)),
        };
    }

    [HttpGet("/v1/groups/{id:long}/roles")]
    public async Task<object> Roles(long id)
    {
        await Load(id);
        var roles = await db.GroupRoles.AsNoTracking().Where(r => r.GroupId == id).OrderBy(r => r.Rank).ToListAsync();
        var counts = await db.GroupMembers.Where(m => m.GroupId == id).GroupBy(m => m.RoleId).Select(x => new { x.Key, n = x.Count() }).ToDictionaryAsync(x => x.Key, x => x.n);
        return new { groupId = id, roles = roles.Select(r => new { id = r.Id, name = r.Name, rank = r.Rank, memberCount = counts.GetValueOrDefault(r.Id) }) };
    }

    [HttpGet("/v1/groups/{id:long}/users")]
    [HttpGet("/_h/groups/v1/groups/{id:long}/users")]
    public async Task<object> Members(long id, [FromQuery] long? roleId, [FromQuery] int limit = 10, [FromQuery] string? cursor = null)
    {
        var group = await Load(id);
        await Rbx.Api.Site.GroupConfigurationController.EnsureCanViewMembers(db, group, HttpContext.CurrentUserOrNull()?.Id);
        limit = limit is 10 or 25 or 50 or 100 ? limit : 10;
        var offset = Cursor.Decode(cursor);
        var q = db.GroupMembers.AsNoTracking().Where(m => m.GroupId == id);
        if (roleId is not null) q = q.Where(m => m.RoleId == roleId);
        var rows = await q.OrderBy(m => m.JoinedAt).ThenBy(m => m.UserId).Skip(offset).Take(limit + 1)
            .Select(m => new { user = new { userId = m.UserId, username = m.User.Username, displayName = m.User.DisplayName }, role = new { id = m.RoleId, name = m.Role.Name, rank = m.Role.Rank } })
            .ToListAsync();
        return new
        {
            previousPageCursor = offset > 0 ? Cursor.Encode(Math.Max(0, offset - limit)) : null,
            nextPageCursor = rows.Count > limit ? Cursor.Encode(offset + limit) : null,
            data = rows.Take(limit),
        };
    }

    [HttpGet("/v1/users/{userId:long}/groups/roles")]
    [HttpGet("/_h/groups/v1/users/{userId:long}/groups/roles")]
    public async Task<object> UserGroups(long userId)
    {
        var data = await db.GroupMembers.AsNoTracking().Where(m => m.UserId == userId)
            .Join(db.Groups, m => m.GroupId, g => g.Id, (m, g) => new { g, m.Role })
            .OrderBy(x => x.g.Name)
            .Select(x => new
            {
                group = new { id = x.g.Id, name = x.g.Name, description = x.g.Description, owner = new { userId = x.g.OwnerId }, memberCount = db.GroupMembers.Count(mm => mm.GroupId == x.g.Id), hasVerifiedBadge = x.g.HasVerifiedBadge, hasSocialModules = true },
                role = new { id = x.Role.Id, name = x.Role.Name, rank = x.Role.Rank },
                isPrimaryGroup = false,
            })
            .ToListAsync();
        return new { data };
    }

    [HttpGet("/v1/groups/{id:long}/membership")]
    public async Task<object> MyMembership(long id)
    {
        await Load(id);
        var me = HttpContext.CurrentUserOrNull();
        var m = me is null ? null : await Membership(id, me.Id);
        var pending = me is not null && m is null && await db.GroupJoinRequests.AnyAsync(r => r.GroupId == id && r.UserId == me.Id);
        return new
        {
            groupId = id, isPendingJoin = pending,
            userRole = m is null ? null : new { role = new { id = m.RoleId, name = m.Role.Name, rank = m.Role.Rank } },
            permissions = new { canPostToWall = m?.Role.CanPostWall ?? false, canDeleteFromWall = m?.Role.CanDeleteWall ?? false, canManageMembers = m?.Role.CanManageMembers ?? false },
        };
    }

    
    [HttpPost("/v1/groups/{id:long}/users")]
    public async Task<object> Join(long id)
    {
        var me = HttpContext.RequireUser();
        var g = await Load(id);
        await Rbx.Api.Site.GroupConfigurationController.EnsureCanJoin(db, g, me.Id);
        if (await Membership(id, me.Id) is not null) throw ApiException.Conflict(7, "You are already a member of this group.");
        if (await db.GroupMembers.CountAsync(m => m.UserId == me.Id) >= opt.Value.MaxMemberships) throw ApiException.Forbidden(6, "You are in the maximum number of groups.");
        if (g.JoinMode == JoinMode.Manual)
        {
            if (!await db.GroupJoinRequests.AnyAsync(r => r.GroupId == id && r.UserId == me.Id))
            {
                db.GroupJoinRequests.Add(new GroupJoinRequest { GroupId = id, UserId = me.Id });
                notes.Add(g.OwnerId, NotificationCategory.GroupJoinRequestReceived, me.Id, groupId: id);
                try { await db.SaveChangesAsync(); } catch (DbUpdateException) {  }
            }
            return new { pending = true };
        }
        var memberRole = await db.GroupRoles.Where(r => r.GroupId == id && r.Rank > 0).OrderBy(r => r.Rank).FirstAsync();
        db.GroupMembers.Add(new GroupMember { GroupId = id, UserId = me.Id, RoleId = memberRole.Id });
        try { await db.SaveChangesAsync(); } catch (DbUpdateException) { throw ApiException.Conflict(7, "You are already a member of this group."); }
        return new { pending = false };
    }

    
    [HttpDelete("/v1/groups/{id:long}/users/{userId:long}")]
    public async Task<object> Remove(long id, long userId)
    {
        var me = HttpContext.RequireUser();
        var g = await Load(id);
        var target = await Membership(id, userId) ?? throw ApiException.BadRequest(3, "The user is not a member of the group.");
        if (userId == me.Id)
        {
            if (g.OwnerId == me.Id) throw ApiException.Forbidden(17, "The group owner cannot leave the group.");
        }
        else
        {
            var mine = await Membership(id, me.Id);
            if (mine is null || !mine.Role.CanManageMembers || mine.Role.Rank <= target.Role.Rank) throw ApiException.Forbidden(4, "You do not have permission to manage this member.");
        }
        db.GroupMembers.Remove(target);
        await db.SaveChangesAsync();
        return new { };
    }

    [HttpGet("/v1/groups/{id:long}/join-requests")]
    [HttpGet("/_h/groups/v1/groups/{id:long}/join-requests")]
    public async Task<object> JoinRequests(long id)
    {
        await RequireManager(id);
        var data = await db.GroupJoinRequests.AsNoTracking().Where(r => r.GroupId == id).OrderBy(r => r.CreatedAt)
            .Join(db.Users, r => r.UserId, u => u.Id, (r, u) => new { requester = new { userId = u.Id, username = u.Username, displayName = u.DisplayName }, created = r.CreatedAt })
            .ToListAsync();
        return new { previousPageCursor = (string?)null, nextPageCursor = (string?)null, data };
    }

    [HttpPost("/v1/groups/{id:long}/join-requests/users/{userId:long}")]
    [HttpPost("/_h/groups/v1/groups/{id:long}/join-requests/users/{userId:long}")]
    public async Task<object> AcceptJoin(long id, long userId)
    {
        await RequireManager(id);
        await using var t = await db.Database.BeginTransactionAsync();
        var n = await db.GroupJoinRequests.Where(r => r.GroupId == id && r.UserId == userId).ExecuteDeleteAsync();
        if (n == 0) throw ApiException.BadRequest(5, "The join request is invalid.");
        var memberRole = await db.GroupRoles.Where(r => r.GroupId == id && r.Rank > 0).OrderBy(r => r.Rank).FirstAsync();
        db.GroupMembers.Add(new GroupMember { GroupId = id, UserId = userId, RoleId = memberRole.Id });
        notes.Add(userId, NotificationCategory.GroupJoinRequestAccepted, HttpContext.RequireUser().Id, groupId: id);
        await db.SaveChangesAsync();
        await t.CommitAsync();
        return new { };
    }

    [HttpDelete("/v1/groups/{id:long}/join-requests/users/{userId:long}")]
    [HttpDelete("/_h/groups/v1/groups/{id:long}/join-requests/users/{userId:long}")]
    public async Task<object> DeclineJoin(long id, long userId)
    {
        await RequireManager(id);
        await db.GroupJoinRequests.Where(r => r.GroupId == id && r.UserId == userId).ExecuteDeleteAsync();
        return new { };
    }

    [HttpGet("/v2/groups/{id:long}/wall/posts")]
    public async Task<object> Wall(long id, [FromQuery] int limit = 10, [FromQuery] string? cursor = null)
    {
        await Load(id);
        limit = limit is 10 or 25 or 50 or 100 ? limit : 10;
        var offset = Cursor.Decode(cursor);
        var rows = await db.GroupWallPosts.AsNoTracking().Where(p => p.GroupId == id).OrderByDescending(p => p.Id).Skip(offset).Take(limit + 1)
            .Select(p => new { id = p.Id, poster = new { user = new { userId = p.AuthorId, username = p.Author.Username, displayName = p.Author.DisplayName } }, body = p.Body, created = p.CreatedAt })
            .ToListAsync();
        return new
        {
            previousPageCursor = offset > 0 ? Cursor.Encode(Math.Max(0, offset - limit)) : null,
            nextPageCursor = rows.Count > limit ? Cursor.Encode(offset + limit) : null,
            data = rows.Take(limit),
        };
    }

    [HttpPost("/v2/groups/{id:long}/wall/posts")]
    public async Task<object> Post(long id, WallPostRequest req)
    {
        var me = HttpContext.RequireUser();
        await Load(id);
        var body = req.Body.Trim();
        if (body.Length == 0) throw ApiException.BadRequest(5, "Your post was empty.");
        var m = await Membership(id, me.Id);
        if (m is null || !m.Role.CanPostWall) throw ApiException.Forbidden(2, "You do not have permission to access this group wall.");
        var p = new GroupWallPost { GroupId = id, AuthorId = me.Id, Body = body };
        db.GroupWallPosts.Add(p);
        await db.SaveChangesAsync();
        return new { id = p.Id, body = p.Body, created = p.CreatedAt };
    }

    [HttpDelete("/v1/groups/{id:long}/wall/posts/{postId:long}")]
    public async Task<object> DeletePost(long id, long postId)
    {
        var me = HttpContext.RequireUser();
        var p = await db.GroupWallPosts.FirstOrDefaultAsync(x => x.Id == postId && x.GroupId == id) ?? throw ApiException.NotFound("The post is invalid.");
        var m = await Membership(id, me.Id);
        if (p.AuthorId != me.Id && (m is null || !m.Role.CanDeleteWall)) throw ApiException.Forbidden(2, "You do not have permission to delete this post.");
        db.GroupWallPosts.Remove(p);
        await db.SaveChangesAsync();
        return new { };
    }

    async Task RequireManager(long id)
    {
        var me = HttpContext.RequireUser();
        await Load(id);
        var m = await Membership(id, me.Id);
        if (m is null || !m.Role.CanManageMembers) throw ApiException.Forbidden(4, "You do not have permission to manage this group.");
    }
}
