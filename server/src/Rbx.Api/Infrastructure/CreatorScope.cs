using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Infrastructure;

// Who the Creator Dashboard is acting for: the signed-in user, or one of their groups (the hub's workspace switcher sends
// ?groupId=). A group counts when the user owns it or their role is the owner rank (255) or grants the permission asked for.
public sealed class CreatorScope(AppDb db)
{
    public const string Experiences = "Group.UniverseEditor";
    public const string AvatarItems = "Group.AvatarItemCreator";
    public const string DevelopmentItems = "Group.DevelopmentItemManager";
    static readonly string[] Any = [Experiences, AvatarItems, DevelopmentItems];

    public async Task<bool> Allowed(long userId, long groupId, string permission)
    {
        if (await db.Groups.AnyAsync(g => g.Id == groupId && g.OwnerId == userId)) return true;
        var role = await db.GroupMembers.AsNoTracking().Where(m => m.GroupId == groupId && m.UserId == userId).Select(m => m.Role).FirstOrDefaultAsync();
        if (role is null) return false;
        if (role.Rank == 255) return true;
        try { return JsonSerializer.Deserialize<Dictionary<string, bool>>(role.PermissionsJson)?.GetValueOrDefault(permission) == true; }
        catch (JsonException) { return false; }
    }

    // The creator named by ?groupId= (checked against the permission), or the user themselves.
    public async Task<(CreatorType Type, long Id)> Current(HttpContext ctx, string permission)
    {
        var me = ctx.RequireUser();
        if (!long.TryParse(ctx.Request.Query["groupId"], out var groupId) || groupId <= 0) return (CreatorType.User, me.Id);
        return await Allowed(me.Id, groupId, permission) ? (CreatorType.Group, groupId)
            : throw ApiException.Forbidden(20, "You don't have permission to do this for that group.");
    }

    // Whether the user may manage something created by (type, id).
    public async Task<bool> CanManage(long userId, CreatorType type, long id, string permission) =>
        type == CreatorType.User ? id == userId : await Allowed(userId, id, permission);

    public async Task<Experience> Experience(HttpContext ctx, long id)
    {
        var me = ctx.RequireUser();
        var e = await db.Experiences.FirstOrDefaultAsync(x => x.Id == id);
        return e is not null && await CanManage(me.Id, e.CreatorType, e.CreatorTargetId, Experiences) ? e : throw ApiException.NotFound("Experience not found.");
    }

    // The groups the workspace switcher lists: those where the user can make or manage anything.
    public async Task<List<(long Id, string Name)>> Groups(long userId)
    {
        var rows = await (from m in db.GroupMembers.AsNoTracking()
                          join g in db.Groups on m.GroupId equals g.Id
                          where m.UserId == userId
                          select new { m.GroupId, g.Name, g.OwnerId, m.Role.Rank, m.Role.PermissionsJson }).ToListAsync();
        var owned = await db.Groups.AsNoTracking().Where(g => g.OwnerId == userId).Select(g => new { g.Id, g.Name }).ToListAsync();
        var list = owned.Select(g => (g.Id, g.Name)).ToList();
        foreach (var r in rows)
        {
            if (list.Any(g => g.Id == r.GroupId)) continue;
            Dictionary<string, bool>? granted = null;
            try { granted = JsonSerializer.Deserialize<Dictionary<string, bool>>(r.PermissionsJson); } catch (JsonException) { }
            if (r.OwnerId == userId || r.Rank == 255 || Any.Any(p => granted?.GetValueOrDefault(p) == true)) list.Add((r.GroupId, r.Name));
        }
        return list.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
