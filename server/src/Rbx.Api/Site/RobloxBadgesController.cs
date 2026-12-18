using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;







[ApiController]
public class RobloxBadgesController(AppDb db) : ControllerBase
{
    static readonly Lazy<Dictionary<int, JsonObject>> Official = new(() =>
        JsonNode.Parse(System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Site", "roblox-badges.json")))!.AsArray()
            .Select(n => n!.AsObject()).ToDictionary(o => o["id"]!.GetValue<int>()));

    public const int Friendship = 2, Homestead = 6, Bricksmith = 7, Veteran = 12, WelcomeToTheClub = 18;

    
    public static async Task<List<int>> EarnedAsync(AppDb db, long userId, DateTime now)
    {
        var earned = new List<int>();
        var user = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => new { u.CreatedAt }).FirstOrDefaultAsync();
        if (user is null) return earned;
        if (await db.Friendships.CountAsync(f => f.UserA == userId || f.UserB == userId) >= 20) earned.Add(Friendship);
        var topVisits = await db.Experiences.Where(e => e.CreatorType == CreatorType.User && e.CreatorTargetId == userId).MaxAsync(e => (long?)e.Visits) ?? 0;
        if (topVisits >= 100) earned.Add(Homestead);
        if (topVisits >= 1000) earned.Add(Bricksmith);
        if (user.CreatedAt <= now.AddYears(-1)) earned.Add(Veteran);
        if (await db.PremiumMemberships.AnyAsync(p => p.UserId == userId)) earned.Add(WelcomeToTheClub);
        return earned;
    }

    [HttpGet("/_h/accountinformation/v1/users/{id:long}/roblox-badges")]
    [HttpGet("/v1/users/{id:long}/roblox-badges")]
    public async Task<object> RobloxBadges(long id) =>
        (await EarnedAsync(db, id, DateTime.UtcNow)).Where(Official.Value.ContainsKey).Select(b => Official.Value[b]).ToList();

    // Social networks (Facebook, X, YouTube, Twitch) were removed from Settings and profiles. The routes stay so old
    // clients don't error, but they never show or store links (old user_social_links rows are left unread).
    // (There is deliberately no GET without a user id: the Account info bundle hides its social block when that call fails.)
    [HttpGet("/_h/accountinformation/v1/users/{id:long}/promotion-channels")]
    [HttpGet("/v1/users/{id:long}/promotion-channels")]
    public object PromotionChannels() => new { facebook = (string?)null, twitter = (string?)null, youtube = (string?)null, twitch = (string?)null,
        guilded = (string?)null, promotionChannelsVisibilityPrivacy = "NoOne" };

    [HttpPost("/v1/promotion-channels")]
    [HttpPost("/_h/accountinformation/v1/promotion-channels")]
    public object SetPromotionChannels() { HttpContext.RequireUser(); return PromotionChannels(); }
}
