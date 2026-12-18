using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Infrastructure;





public static class Privacy
{
    public static async Task<bool> Allows(AppDb db, long? viewer, long owner, string? choice)
    {
        if (viewer == owner) return true;
        if (choice is null or "All" or "AllUsers" or "Everyone") return true;
        if (viewer is not { } who || choice == "NoOne") return false;
        if (await db.Friendships.AnyAsync(f => f.UserA == who && f.UserB == owner || f.UserA == owner && f.UserB == who)) return true;
        if (choice is "Friends") return false;
        var followed = await db.Follows.AnyAsync(f => f.FollowerId == owner && f.FolloweeId == who);
        return choice switch
        {
            "Following" or "FriendsAndFollowing" => followed,
            "Followers" or "FriendsFollowingAndFollowers" => followed || await db.Follows.AnyAsync(f => f.FollowerId == who && f.FolloweeId == owner),
            _ => false,
        };
    }

    
    public static string? Setting(User user, string key) => Rbx.Api.Site.UserSettings2026Controller.Effective(user)[key]?.GetValue<string>();

    
    
    public static async Task<PresenceSnapshot> Seen(AppDb db, long? viewer, User owner, PresenceSnapshot p) =>
        p.PlaceId is null && p.GameId is null || await Allows(db, viewer, owner.Id, Setting(owner, "whoCanJoinMeInExperiences")) ? p
            : p with { PlaceId = null, RootPlaceId = null, UniverseId = null, GameId = null, LastLocation = "" };

    
    public static async Task EnsureCanSpend(AppDb db, long userId)
    {
        var u = await db.Users.AsNoTracking().FirstAsync(x => x.Id == userId);
        if (Setting(u, "enablePurchases") == "Disabled") throw ApiException.Forbidden(20, "Purchases are turned off in this account's settings.");
    }

    
    public static async Task<bool> SeesInventory(AppDb db, long? viewer, User owner) =>
        viewer == owner.Id || owner.InventoryPublic && await Allows(db, viewer, owner.Id, Setting(owner, "whoCanSeeMyInventory"));

    
    public static async Task<bool> TradesWith(AppDb db, long sender, long recipient)
    {
        var to = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == recipient);
        return to is not null && sender != recipient && !await Rbx.Api.Site.BlocksController.Either(db, sender, recipient)
            && await Allows(db, sender, recipient, Setting(to, "whoCanTradeWithMe"));
    }
}
