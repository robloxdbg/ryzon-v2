using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Infrastructure;

                                                                                                                         
                                                                                                                 
public static class PlacePermissions
{
                                                                                                                   
    public static async Task<Experience?> ExperienceOf(AppDb db, CreatorStore store, long placeId)
    {
        var universe = store.Shared().SubPlaces.GetValueOrDefault(placeId);
        return await db.Experiences.AsNoTracking().FirstOrDefaultAsync(e => universe == 0 ? e.RootPlaceId == placeId : e.Id == universe);
    }

    // The Creator Hub's rule: in a group, the role needs the experience permission (managing members is not enough).
    public static Task<bool> CanManage(AppDb db, Experience game, long userId) =>
        new CreatorScope(db).CanManage(userId, game.CreatorType, game.CreatorTargetId, CreatorScope.Experiences);

    // Who may know a private experience exists (its name, passes, products, pictures): those who may join or manage it, staff,
    // a game server, and whoever the running servers list as a player. Everyone else gets the answer for an unknown id.
    public static async Task<bool> CanSee(HttpContext ctx, AppDb db, Experience e) =>
        e.IsPublic || !(await HiddenAsync(ctx, db, [e.Id])).Contains(e.Id);

    // The ids of private experiences (or, byPlace, of their root places) among these that this caller may not see.
    public static async Task<HashSet<long>> HiddenAsync(HttpContext ctx, AppDb db, IEnumerable<long> ids, bool byPlace = false)
    {
        var asked = ids.Distinct().ToList();
        var me = ctx.CurrentUserOrNull()?.Id;
        if (asked.Count == 0 || me is null && GameServerCaller.Is(ctx)) return [];
        var closed = await db.Experiences.AsNoTracking().Where(e => !e.IsPublic && asked.Contains(byPlace ? e.RootPlaceId : e.Id)).ToListAsync();
        if (closed.Count > 0 && me is { } user)
        {
            if (await db.Users.AnyAsync(u => u.Id == user && u.IsAdmin)) return [];
            var shared = ctx.RequestServices.GetRequiredService<CreatorStore>().Shared();
            var jobs = ctx.RequestServices.GetRequiredService<GameJobs>();
            foreach (var e in closed.ToList())
                if (shared.PrivateServers.Any(p => p.UniverseId == e.Id && p.Active && (p.OwnerId == user || p.Users.Contains(user)))
                    || InPlay(jobs, shared, e, user) || await CanManage(db, e, user)) closed.Remove(e);
        }
        return closed.Select(e => byPlace ? e.RootPlaceId : e.Id).ToHashSet();
    }

    // In one of the experience's servers now, or let into one a moment ago (the loading screen asks before the server lists the
    // player). Never from PresenceService: that holds whatever place the user's own client sent.
    public static bool InPlay(GameJobs jobs, SharedData shared, Experience e, long userId) =>
        shared.SubPlaces.Where(p => p.Value == e.Id).Select(p => p.Key).Append(e.RootPlaceId).SelectMany(jobs.All)
            .Any(j => j.Players.Contains(userId) || PendingJoins.Has(userId, j.Port));

    public static async Task<bool> CanManagePlace(AppDb db, CreatorStore store, long placeId, long userId) =>
        await ExperienceOf(db, store, placeId) is { } game && await CanManage(db, game, userId);
}
