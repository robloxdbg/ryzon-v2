using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;






[ApiController]
public class ProfilePlatformController(AppDb db) : ControllerBase
{
    [HttpPost("/_h/apis/profile-platform-api/v1/profiles/get")]
    public async Task<IActionResult> Get([FromBody] JsonElement body)
    {
        var viewer = HttpContext.CurrentUserOrNull();
        var type = body.TryGetProperty("profileType", out var t) ? t.GetString() : "User";
        
        long id = 0;
        var okId = body.TryGetProperty("profileId", out var p) && (p.ValueKind == JsonValueKind.Number ? p.TryGetInt64(out id) : long.TryParse(p.GetString(), out id));
        if (!okId || type is not ("User" or "Community")) return BadRequest(new { errors = new[] { new { code = 1, message = "Invalid profile." } } });
        if (type == "Community") return await Community(id, viewer);
        var u = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (u is null) return NotFound(new { errors = new[] { new { code = 2, message = "Profile not found." } } });
        var wanted = body.TryGetProperty("components", out var cs) && cs.ValueKind == JsonValueKind.Array
            ? cs.EnumerateArray().Select(c => c.GetProperty("component").GetString()!).ToHashSet() : [];

        var self = viewer?.Id == id;
        var friends = await db.Friendships.CountAsync(f => f.UserA == id || f.UserB == id);
        var followers = await db.Follows.CountAsync(f => f.FolloweeId == id);
        var followings = await db.Follows.CountAsync(f => f.FollowerId == id);
        var premium = await db.PremiumMemberships.AnyAsync(m => m.UserId == id && m.ExpiresAt > DateTime.UtcNow);
        string status = "None";
        if (viewer is not null && !self)
        {
            var v = viewer.Id;
            if (await db.Friendships.AnyAsync(f => (f.UserA == v && f.UserB == id) || (f.UserA == id && f.UserB == v))) status = "Friends";
            else if (await db.FriendRequests.AnyAsync(r => r.FromUserId == v && r.ToUserId == id)) status = "RequestSent";
            else if (await db.FriendRequests.AnyAsync(r => r.FromUserId == id && r.ToUserId == v)) status = "RequestReceived";
        }
        var following = viewer is not null && !self && await db.Follows.AnyAsync(f => f.FollowerId == viewer.Id && f.FolloweeId == id);
        var mutual = 0;
        if (viewer is not null && !self)
        {
            var mine = await FriendIds(viewer.Id); var theirs = await FriendIds(id);
            mutual = mine.Intersect(theirs).Count();
        }

        // The Roblox app treats isRobloxAdmin as Roblox staff: the profile header then leaves out the verified badge (staff get
        // Roblox's own mark, which this build does not draw) and the engine unlocks a staff-only network overlay. Site admins
        // are not that, so the app is told false; the website still gets the real value.
        var inApp = Request.Headers.UserAgent.ToString().Contains("RobloxApp/", StringComparison.OrdinalIgnoreCase);
        var components = new Dictionary<string, object?>();
        var order = new List<string>();
        void Add(string name, object value) { if (wanted.Count == 0 || wanted.Contains(name)) { components[name] = value; order.Add(name); } }

        var background = await db.UserWornItems.Where(w => w.UserId == id && db.CatalogItems.Any(i => i.Id == w.CatalogItemId && i.AssetTypeId == ProfileBackgrounds.AssetType && i.TakenDownAt == null))
            .Select(w => (long?)w.CatalogItemId).FirstOrDefaultAsync();
        Add("ProfileBackground", new { assetId = background });
        Add("UserProfileHeader", new
        {
            userId = u.Id, isPremium = premium, isVerified = u.HasVerifiedBadge, isRobloxPlus = premium, isRobloxAdmin = u.IsAdmin && !inApp,
            counts = new
            {
                friendsCount = friends, followersCount = followers, followingsCount = followings, mutualFriendsCount = mutual,
                isFriendsCountEnabled = true, isFollowersCountEnabled = true, isFollowingsCountEnabled = true, isMutualFriendsCountEnabled = mutual > 0,
            },
            names = new { primaryName = u.DisplayName, username = u.Username, displayName = u.DisplayName },
            school = (object?)null, contextualInformation = new { context = "None" },
            editName = self ? new { field = "DisplayName", value = u.DisplayName, isEdited = false } : null,
            viewerRelationship = new { friendshipStatus = status, trustedFriendStatus = "NotEligible" },
        });
        var nameHistory = await db.UsernameHistory.Where(h => h.UserId == id).OrderByDescending(h => h.ChangedAt).ThenByDescending(h => h.Id).Select(h => h.Username).ToListAsync();
        Add("About", new { name = u.DisplayName, description = u.About, socialLinks = (object?)null, nameHistory, joinDateTime = u.CreatedAt });
        Add("CurrentlyPlaying", new { isInExperience = false, universeId = (long?)null, ageRecommendation = (object?)null });
        
        var contextual = self ? new List<string> { "ViewInventory", "ViewFavorites" }
            : new List<string> { following ? "Unfollow" : "Follow", "ViewInventory", "ViewFavorites", "TradeItems", "Block", "Report" };
        var buttons = self ? new[] { "EditProfile", "EditAvatar", "QrCode" }
            : status switch { "Friends" => new[] { "Chat", "Unfriend" }, "RequestSent" => new[] { "PendingFriendRequest" }, "RequestReceived" => new[] { "AcceptFriendRequest", "IgnoreFriendRequest" }, _ => new[] { "AddFriend" } };
        Add("Actions", new { buttons = buttons.Select(b => new { type = b }), contextual = new[] { contextual } });
        var worn = await db.UserWornItems.AsNoTracking().Where(w => w.UserId == id).Select(w => w.CatalogItemId).ToListAsync();
        Add("CurrentlyWearing", new { assets = worn.Select(a => new { assetId = a, itemType = "Asset" }) });
        var favorites = await db.ExperienceFavorites.AsNoTracking().Where(f => f.UserId == id && db.Experiences.Any(e => e.Id == f.ExperienceId && e.IsPublic)).OrderByDescending(f => f.CreatedAt).Take(6).Select(f => f.ExperienceId).ToListAsync();
        if (favorites.Count > 0) Add("FavoriteExperiences", new { experiences = favorites.Select(x => new { universeId = x }) });
        Add("Friends", new { friends = Array.Empty<object>() }); 
        var collections = await ProfileShowcaseController.ItemsOf(db, id, HttpContext.CurrentUserOrNull()?.Id);
        if (collections.Count > 0) Add("Collections", new { assets = collections.Select(i => new { assetId = i.Id, itemType = i.ItemType.ToString() }) });
        var groups = await db.GroupMembers.AsNoTracking().Where(m => m.UserId == id).OrderBy(m => m.JoinedAt).Select(m => m.GroupId).ToListAsync();
        if (groups.Count > 0) Add("Communities", new { communityIds = groups });
        var games = await db.Experiences.AsNoTracking().Where(e => e.CreatorType == CreatorType.User && e.CreatorTargetId == id && (e.IsPublic || self)).Select(e => e.Id).ToListAsync();
        if (games.Count > 0) Add("Experiences", new { experiences = games.Select(x => new { universeId = x }), previousCursor = (string?)null, nextCursor = (string?)null });
        var store = await DropGate.Discoverable(db, db.CatalogItems.AsNoTracking()).Where(i => i.CreatorType == CreatorType.User && i.CreatorTargetId == id && i.IsForSale && i.TakenDownAt == null).OrderByDescending(i => i.Id).Take(6).Select(i => i.Id).ToListAsync();
        if (store.Count > 0) Add("Store", new { name = u.DisplayName, assets = store.Select(a => new { assetId = a, itemType = "Asset" }) });

        var ordering = new[] { "ProfileBackground", "UserProfileHeader", "About", "CurrentlyPlaying", "Actions", "CurrentlyWearing", "Store", "FavoriteExperiences", "Experiences", "Friends", "Collections", "Communities", "PlayerBadges" };
        return Ok(new { profileType = "User", profileId = id.ToString(), componentOrdering = ordering.Where(order.Contains), components });
    }

    
    async Task<IActionResult> Community(long id, CurrentUser? viewer)
    {
        var g = await db.Groups.AsNoTracking().Include(x => x.Owner).FirstOrDefaultAsync(x => x.Id == id);
        if (g is null) return NotFound(new { errors = new[] { new { code = 2, message = "Profile not found." } } });
        var members = await db.GroupMembers.CountAsync(m => m.GroupId == id);
        var member = viewer is null ? null : await db.GroupMembers.AsNoTracking().Include(m => m.Role).FirstOrDefaultAsync(m => m.GroupId == id && m.UserId == viewer.Id);
        var owner = viewer?.Id == g.OwnerId;
        var pending = !owner && member is null && viewer is not null
            && await db.GroupJoinRequests.AnyAsync(r => r.GroupId == id && r.UserId == viewer.Id);
        var buttons = owner || member is not null ? new[] { "ViewCommunity" }
            : new[] { pending ? "CancelJoinCommunityRequest" : "JoinCommunity" };
        var contextual = new List<string>();
        if (owner || member?.Role.CanManageMembers == true) contextual.Add("ConfigureCommunity");
        if (member is not null)
        {
            var primary = viewer is not null && await db.Users.AnyAsync(u => u.Id == viewer.Id && u.PrimaryGroupId == id);
            contextual.Add(primary ? "RemovePrimaryCommunity" : "MakePrimaryCommunity");
            if (!owner) contextual.Add("LeaveCommunity");
            if (owner) contextual.Add("ChangeCommunityOwner");
        }
        contextual.Add("CopyLink");
        contextual.Add("Report");
        var settings = GroupConfigurationController.SettingsOf(g);
        var about = new Dictionary<string, object?> { ["name"] = g.Name, ["description"] = g.Description,
            ["socialLinks"] = GroupConfigurationController.StateArray(g, "_socialLinks"),
            ["nameHistory"] = GroupConfigurationController.StateArray(g, "_nameHistory").Select(n => n?["name"]?.GetValue<string>()).ToArray() };
        // Like Roblox, funds are only shown to those who can spend them (here, the owner), never to visitors.
        if (owner) about["funds"] = g.Funds;
        var components = new Dictionary<string, object>
        {
            ["About"] = about,
            ["Actions"] = new { buttons = buttons.Select(b => new { type = b }), contextual },
            ["CommunityProfileHeader"] = new { name = g.Name, isVerified = g.HasVerifiedBadge, ownerUserId = g.OwnerId, ownerName = g.Owner.Username, ownerIsVerified = g.Owner.HasVerifiedBadge,
                counts = new { membersCount = members }, roleName = member?.Role.Name, hasSocialModules = true },
            ["CommunityTabs"] = new { tabs = new[] { "About", "Forums", "Events", "Store", "Affiliates" } },
            ["ExperienceServers"] = new { }, ["Events"] = new { events = VirtualEventsController.UpcomingIds(g).Select(i => new { id = i }).ToArray() }, ["ForumsDiscovery"] = new { }, ["Announcements"] = new { id = GroupConfigurationController.StateArray(g, "_announcements").OfType<System.Text.Json.Nodes.JsonObject>().Where(a => a["published"]?.GetValue<bool>() ?? true).Select(a => a["id"]?.GetValue<string>()).LastOrDefault() }, ["Members"] = new { }, ["CoverPhoto"] = new { coverPhotoId = await GroupImageStore.CoverAssetIdAsync(db, id) },
        };
        if (owner || settings["areGroupGamesVisible"]!.GetValue<bool>())
        {
            var games = await db.Experiences.Where(e => e.CreatorType == CreatorType.Group && e.CreatorTargetId == id && (e.IsPublic || owner))
                .OrderByDescending(e => e.Visits).Select(e => new { universeId = e.Id }).Take(50).ToListAsync();
            if (games.Count > 0) components["Experiences"] = new { experiences = games, previousCursor = (string?)null, nextCursor = (string?)null };
        }
        return Ok(new { profileType = "Community", profileId = id.ToString(),
            componentOrdering = new[] { "CoverPhoto", "CommunityProfileHeader", "CommunityTabs", "About", "Actions", "Announcements", "Events", "ExperienceServers", "Experiences", "ForumsDiscovery", "Members" },
            components, onlyEssentialComponents = (object?)null, gracefulDegradationEnabled = false });
    }

    async Task<List<long>> FriendIds(long id) =>
        await db.Friendships.Where(f => f.UserA == id).Select(f => f.UserB).Union(db.Friendships.Where(f => f.UserB == id).Select(f => f.UserA)).ToListAsync();
}
