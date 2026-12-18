using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;







[ApiController]
public class GamesApiController(AppDb db) : ControllerBase
{
    static IEnumerable<long> Ids(string? csv, int max = 100) =>
        (csv ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => long.TryParse(x, out var v) ? v : 0).Where(v => v > 0).Distinct().Take(max);

    
    async Task<List<Experience>> Visible(System.Linq.Expressions.Expression<Func<Experience, bool>> which)
    {
        var games = await db.Experiences.AsNoTracking().Where(which).ToListAsync();
        var hidden = await PlacePermissions.HiddenAsync(HttpContext, db, games.Where(g => !g.IsPublic).Select(g => g.Id));
        return games.Where(g => !hidden.Contains(g.Id)).ToList();
    }

    async Task<Experience> Universe(long universeId) =>
        (await Visible(e => e.Id == universeId)).FirstOrDefault() ?? throw ApiException.NotFound("The universe's root place is invalid.");

    async Task<Dictionary<(CreatorType, long), (string Name, bool Verified)>> Creators(IEnumerable<Experience> games)
    {
        var users = games.Where(g => g.CreatorType == CreatorType.User).Select(g => g.CreatorTargetId).Distinct().ToList();
        var groups = games.Where(g => g.CreatorType == CreatorType.Group).Select(g => g.CreatorTargetId).Distinct().ToList();
        var r = new Dictionary<(CreatorType, long), (string, bool)>();
        foreach (var u in await db.Users.AsNoTracking().Where(u => users.Contains(u.Id)).Select(u => new { u.Id, u.Username, u.HasVerifiedBadge }).ToListAsync())
            r[(CreatorType.User, u.Id)] = (u.Username, u.HasVerifiedBadge);
        foreach (var g in await db.Groups.AsNoTracking().Where(g => groups.Contains(g.Id)).Select(g => new { g.Id, g.Name }).ToListAsync())
            r[(CreatorType.Group, g.Id)] = (g.Name, false);
        return r;
    }

    

    [HttpGet("/_h/games/v1/games")]
    public async Task<object> Games([FromQuery] string? universeIds)
    {
        var me = HttpContext.CurrentUserOrNull();
        var ids = Ids(universeIds, 50).ToList();
        var games = await Visible(e => ids.Contains(e.Id));
        var creators = await Creators(games);
        var favCounts = await db.ExperienceFavorites.Where(f => ids.Contains(f.ExperienceId)).GroupBy(f => f.ExperienceId)
            .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        var mine = me is null ? [] : await db.ExperienceFavorites.Where(f => f.UserId == me.Id && ids.Contains(f.ExperienceId)).Select(f => f.ExperienceId).ToListAsync();
        return new
        {
            data = games.Select(g =>
            {
                var c = creators.GetValueOrDefault((g.CreatorType, g.CreatorTargetId));
                return new
                {
                    id = g.Id, rootPlaceId = g.RootPlaceId, name = g.Name, description = g.Description, sourceName = g.Name, sourceDescription = g.Description,
                    creator = new { id = g.CreatorTargetId, name = c.Name ?? "", type = g.CreatorType == CreatorType.Group ? "Group" : "User", isRNVAccount = false, hasVerifiedBadge = c.Verified },
                    price = (long?)null, allowedGearGenres = new[] { "All" }, allowedGearCategories = Array.Empty<string>(), isGenreEnforced = false,
                    copyingAllowed = false, playing = Occupancy.For(HttpContext)(g.Id, g.RootPlaceId), visits = g.Visits, maxPlayers = g.MaxPlayers, created = g.CreatedAt, updated = g.UpdatedAt,
                    studioAccessToApisAllowed = false, createVipServersAllowed = HttpContext.RequestServices.GetRequiredService<CreatorStore>().Read(g.Id).PrivateServers, universeAvatarType = "MorphToR15", genre = g.Genre ?? "All", isAllGenre = g.Genre is null,
                    isFavoritedByUser = mine.Contains(g.Id), favoritedCount = favCounts.GetValueOrDefault(g.Id),
                };
            }),
        };
    }

    
    
    [HttpGet("/_h/games/v1/games/multiget-playability-status")]
    [HttpGet("/_h/games/games/multiget-playability-status")]
    public async Task<object> Playability([FromQuery] string? universeIds)
    {
        var me = HttpContext.CurrentUserOrNull();
        var ids = Ids(universeIds).ToList();
        // Playable is who the join lets in, not everyone who may see the page.
        var found = await db.Experiences.Where(e => ids.Contains(e.Id) && (e.IsPublic || me != null && e.CreatorType == CreatorType.User && e.CreatorTargetId == me.Id)).Select(e => e.Id).ToListAsync();
        return ids.Select(id => found.Contains(id)
            ? new { playabilityStatus = "Playable", isPlayable = true, universeId = id }
            : new { playabilityStatus = "UniverseRootPlaceIsPrivate", isPlayable = false, universeId = id });
    }

    [HttpGet("/_h/games/v1/games/multiget-place-details")]
    public async Task<object> PlaceDetails([FromQuery] string? placeIds)
    {
        var ids = Ids(placeIds).ToList();
        var games = await Visible(e => ids.Contains(e.RootPlaceId));
        var creators = await Creators(games);
        return games.Select(g =>
        {
            var c = creators.GetValueOrDefault((g.CreatorType, g.CreatorTargetId));
            return new
            {
                placeId = g.RootPlaceId, name = g.Name, description = g.Description, sourceName = g.Name, sourceDescription = g.Description,
                url = $"/games/{g.RootPlaceId}/{GamePageController.Slug(g.Name)}", builder = c.Name ?? "", builderId = g.CreatorTargetId,
                hasVerifiedBadge = c.Verified, isPlayable = true, reasonProhibited = "None", universeId = g.Id, universeRootPlaceId = g.RootPlaceId,
                price = 0, imageToken = "",
            };
        });
    }

    [HttpGet("/_h/games/v2/games/{universeId:long}/media")]
    public async Task<object> Media(long universeId)
    {
        await Universe(universeId);
        return new
        {
            data = (await GameMediaStore.ForAsync(db, universeId)).Select(m => m.Kind == GameMediaKind.Image
                ? new { assetTypeId = 1, assetType = "Image", imageId = (long?)GameMediaStore.AssetId(m), videoHash = (string?)null, videoTitle = (string?)null, approved = true, altText = m.Title.Length > 0 ? m.Title : null }
                : new { assetTypeId = 33, assetType = "YouTubeVideo", imageId = (long?)null, videoHash = m.VideoId, videoTitle = (string?)(m.Title.Length > 0 ? m.Title : "YouTube video"), approved = true, altText = (string?)null }),
        };
    } 

    [HttpGet("/_h/games/v1/games/{universeId:long}/social-links/list")]
    public async Task<object> SocialLinks(long universeId, [FromServices] CreatorStore store)
    {
        await Universe(universeId);
        return new { data = store.Read(universeId).SocialLinks.Select((l, i) => new { id = i + 1, title = l.Title, url = l.Url, type = "RobloxGroup" }) };
    }

    
    [HttpGet("/_h/games/v1/games/recommendations/game/{universeId:long}")]
    public async Task<object> Recommendations(long universeId, [FromQuery] int? maxRows)
    {
        await Universe(universeId);
        var take = Math.Clamp((maxRows ?? 6) * 6, 1, 60);
        var games = await db.Experiences.AsNoTracking().Where(e => e.IsPublic && e.Id != universeId)
            .OrderByDescending(e => e.Visits).ThenBy(e => e.Id).Take(take).ToListAsync();
        var creators = await Creators(games);
        var ids = games.Select(g => g.Id).ToList();
        var votes = await db.ExperienceVotes.Where(v => ids.Contains(v.ExperienceId)).GroupBy(v => v.ExperienceId)
            .Select(g => new { g.Key, Up = g.Count(v => v.Up), Down = g.Count(v => !v.Up) }).ToDictionaryAsync(x => x.Key);
        var playing = Occupancy.For(HttpContext);
        return new
        {
            games = games.Select(g => new
            {
                creatorId = g.CreatorTargetId, creatorName = creators.GetValueOrDefault((g.CreatorType, g.CreatorTargetId)).Name ?? "",
                creatorType = g.CreatorType == CreatorType.Group ? "Group" : "User",
                totalUpVotes = votes.TryGetValue(g.Id, out var v) ? v.Up : 0, totalDownVotes = votes.TryGetValue(g.Id, out var w) ? w.Down : 0,
                universeId = g.Id, name = g.Name, placeId = g.RootPlaceId, playerCount = playing(g.Id, g.RootPlaceId), imageToken = "", isSponsored = false, nativeAdData = "",
                isShowSponsoredLabel = false, price = (long?)null, analyticsIdentifier = (string?)null, gameDescription = g.Description, genre = g.Genre ?? "All",
            }),
            nextPaginationKey = (string?)null,
        };
    }

    
    [HttpGet("/_h/games/v1/games/{placeId:long}/servers/{serverType}")]
    public Task<object> Servers(long placeId, string serverType, [FromServices] GameJobs jobs, [FromQuery] string? sortOrder, [FromQuery] bool excludeFullGames = false) =>
        ServerList(placeId, serverType, jobs, sortOrder, excludeFullGames);

                                                                                                                                    
    [HttpGet("/_h/games/v2/games/{placeId:long}/servers/{serverType}")]
    public Task<object> ServersV2(long placeId, string serverType, [FromServices] GameJobs jobs, [FromQuery] string? sortOrder, [FromQuery] bool excludeFullGames = false) =>
        ServerList(placeId, serverType, jobs, sortOrder, excludeFullGames);

    async Task<object> ServerList(long placeId, string serverType, GameJobs jobs, string? sortOrder, bool excludeFull)
    {
        var me = HttpContext.CurrentUserOrNull();
        var isPublic = serverType == "0" || serverType.Equals("Public", StringComparison.OrdinalIgnoreCase);
        var game = isPublic ? (await Visible(e => e.RootPlaceId == placeId)).FirstOrDefault() : null;
        var live = game is null ? [] : jobs.For(placeId).Where(j => !excludeFull || j.Players.Length < game.MaxPlayers).ToList();
        live = (string.Equals(sortOrder, "Asc", StringComparison.OrdinalIgnoreCase) ? live.OrderBy(j => j.Players.Length) : live.OrderByDescending(j => j.Players.Length)).ToList();
        var ids = live.SelectMany(j => j.Players).Distinct().ToList();
        // Players who don't let this viewer join them, or are invisible, are counted but not named, as on profiles and presence.
        var presence = HttpContext.RequestServices.GetRequiredService<PresenceService>();
        var names = new Dictionary<long, User>();
        foreach (var u in await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToListAsync())
            if ((u.Id == me?.Id || presence.InvisibleSince(u.Id) is null) && await Privacy.Allows(db, me?.Id, u.Id, Privacy.Setting(u, "whoCanJoinMeInExperiences"))) names[u.Id] = u;
        var data = live.Select(j => new
        {
            id = j.Id, maxPlayers = game!.MaxPlayers, playing = j.Players.Length,
            playerTokens = j.Players.Where(names.ContainsKey).Select(id => id.ToString()).ToArray(),
            players = j.Players.Where(names.ContainsKey).Select(id => new { playerToken = id.ToString(), id, name = names[id].Username, displayName = names[id].DisplayName }).ToArray(),
            fps = 60.0, ping = 0, name = (string?)null, vipServerId = (long?)null, accessCode = (string?)null, owner = (object?)null,
        }).ToArray<object>();
        return new { previousPageCursor = (string?)null, nextPageCursor = (string?)null, data };
    }

    [HttpGet("/_h/games/v1/games/votes")]
    public async Task<object> Votes([FromQuery] string? universeIds)
    {
        var ids = Ids(universeIds).ToList();
        var hidden = await PlacePermissions.HiddenAsync(HttpContext, db, ids);
        var counts = await db.ExperienceVotes.Where(v => !hidden.Contains(v.ExperienceId)).Where(v => ids.Contains(v.ExperienceId)).GroupBy(v => v.ExperienceId)
            .Select(g => new { g.Key, Up = g.Count(v => v.Up), Down = g.Count(v => !v.Up) }).ToDictionaryAsync(x => x.Key);
        return new { data = ids.Select(id => new { id, upVotes = counts.TryGetValue(id, out var c) ? c.Up : 0, downVotes = counts.TryGetValue(id, out var d) ? d.Down : 0 }) };
    }

    
    
    [HttpGet("/_h/games/v1/games/{universeId:long}/votes/user")]
    public async Task<object> MyVote(long universeId)
    {
        var me = HttpContext.RequireUser();
        await Universe(universeId);
        var played = await db.ExperiencePlays.AnyAsync(p => p.UserId == me.Id && p.ExperienceId == universeId);
        var vote = await db.ExperienceVotes.Where(v => v.UserId == me.Id && v.ExperienceId == universeId).Select(v => (bool?)v.Up).FirstOrDefaultAsync();
        return new { canVote = played, userVote = vote, reasonForNotVoteable = played ? "" : "PlayGame" };
    }

    public record VoteRequest(bool? Vote);

    [HttpPatch("/_h/games/v1/games/{universeId:long}/user-votes")]
    public async Task<object> CastVote(long universeId, [FromBody] VoteRequest req)
    {
        var me = HttpContext.RequireUser();
        await Universe(universeId);
        if (!await db.ExperiencePlays.AnyAsync(p => p.UserId == me.Id && p.ExperienceId == universeId))
            throw ApiException.Forbidden(6, "The user needs to play the game before vote.");
        var row = await db.ExperienceVotes.FirstOrDefaultAsync(v => v.ExperienceId == universeId && v.UserId == me.Id);
        if (req.Vote is null) { if (row is not null) db.ExperienceVotes.Remove(row); }
        else if (row is null) db.ExperienceVotes.Add(new ExperienceVote { ExperienceId = universeId, UserId = me.Id, Up = req.Vote.Value });
        else row.Up = req.Vote.Value;
        await db.SaveChangesAsync();
        return new { };
    }

    

    [HttpGet("/_h/games/v1/games/{universeId:long}/favorites")]
    public async Task<object> IsFavorite(long universeId)
    {
        var me = HttpContext.RequireUser();
        await Universe(universeId);
        return new { isFavorited = await db.ExperienceFavorites.AnyAsync(f => f.UserId == me.Id && f.ExperienceId == universeId) };
    }

    public record FavoriteRequest(bool IsFavorited);

    [HttpPost("/_h/games/v1/games/{universeId:long}/favorites")]
    public async Task<object> SetFavorite(long universeId)
    {
        var me = HttpContext.RequireUser();
        await Universe(universeId);
        // The game page posts a form (isFavorited=true), the apps post JSON
        FavoriteRequest req;
        if (Request.HasFormContentType) req = new(string.Equals((await Request.ReadFormAsync())["isFavorited"].ToString(), "true", StringComparison.OrdinalIgnoreCase));
        else try { req = await Request.ReadFromJsonAsync<FavoriteRequest>(new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)) ?? throw ApiException.BadRequest(0, "Invalid request."); }
            catch (System.Text.Json.JsonException) { throw ApiException.BadRequest(0, "Invalid request."); }
        var row = await db.ExperienceFavorites.FindAsync(me.Id, universeId);
        if (req.IsFavorited && row is null) db.ExperienceFavorites.Add(new ExperienceFavorite { UserId = me.Id, ExperienceId = universeId });
        if (!req.IsFavorited && row is not null) db.ExperienceFavorites.Remove(row);
        await db.SaveChangesAsync();
        return new { };
    }

    [HttpGet("/_h/games/v1/games/{universeId:long}/favorites/count")]
    public async Task<object> FavoriteCount(long universeId)
    {
        await Universe(universeId);
        return new { favoritesCount = await db.ExperienceFavorites.CountAsync(f => f.ExperienceId == universeId) };
    }

    

    public const int MaxFollowedGames = 200; 

    [HttpGet("/_h/followings/v1/users/{userId:long}/universes/{universeId:long}/status")]
    [HttpGet("/_h/followings/users/{userId:long}/universes/{universeId:long}/status")]
    public async Task<IActionResult> FollowStatus(long userId, long universeId)
    {
        var me = HttpContext.RequireUser();
        if (userId != me.Id) throw ApiException.Forbidden(0, "Authorization has been denied for this request.");
        await Universe(universeId);
        var count = await db.ExperienceFollows.CountAsync(f => f.UserId == me.Id);
        var following = await db.ExperienceFollows.AnyAsync(f => f.UserId == me.Id && f.ExperienceId == universeId);
        return new JsonResult(new
        {
            UniverseId = universeId, UserId = me.Id, CanFollow = following || count < MaxFollowedGames, IsFollowing = following,
            FollowingCountByType = count, FollowingLimitByType = MaxFollowedGames,
        }, new JsonSerializerOptions { PropertyNamingPolicy = null }); 
    }

    [HttpPost("/_h/followings/v1/users/{userId:long}/universes/{universeId:long}")]
    public async Task<object> Follow(long userId, long universeId)
    {
        var me = HttpContext.RequireUser();
        if (userId != me.Id) throw ApiException.Forbidden(0, "Authorization has been denied for this request.");
        await Universe(universeId);
        if (await db.ExperienceFollows.FindAsync(me.Id, universeId) is null)
        {
            if (await db.ExperienceFollows.CountAsync(f => f.UserId == me.Id) >= MaxFollowedGames) throw ApiException.BadRequest(1, "Following limit reached.");
            db.ExperienceFollows.Add(new ExperienceFollow { UserId = me.Id, ExperienceId = universeId });
            await db.SaveChangesAsync();
        }
        return new { universeId, userId = me.Id };
    }

    [HttpDelete("/_h/followings/v1/users/{userId:long}/universes/{universeId:long}")]
    public async Task<object> Unfollow(long userId, long universeId)
    {
        var me = HttpContext.RequireUser();
        if (userId != me.Id) throw ApiException.Forbidden(0, "Authorization has been denied for this request.");
        await db.ExperienceFollows.Where(f => f.UserId == me.Id && f.ExperienceId == universeId).ExecuteDeleteAsync();
        return new { };
    }

    
    
    

    [HttpPost("/_h/apis/matchmaking-api/v1/client-status")]
    public object ResetClientStatus() { HttpContext.RequireUser(); return new { }; }

    [HttpGet("/_h/apis/matchmaking-api/v1/client-status")]
    public object ClientStatus() { HttpContext.RequireUser(); return new { status = "Unknown" }; }

    

    [HttpGet("/_h/apis/developer-products/v1/universes/{universeId:long}/store")]
    public async Task<object> DeveloperProductStore(long universeId, [FromServices] Rbx.Api.Infrastructure.CreatorStore store)
    {
        await Universe(universeId);
        return new
        {
            developerProducts = store.Read(universeId).DeveloperProducts.Where(p => p.ForSale).Select(p => new
            { productId = p.Id, developerProductId = p.Id, name = p.Name, displayName = p.Name, description = p.Description, displayDescription = p.Description, priceInRobux = p.Price, iconImageAssetId = (long?)null, isForSale = true }),
            nextPageToken = (string?)null,
        };
    }

    [HttpGet("/_h/apis/developer-products/v1/game-transactions")]
    public object PendingDeveloperProductTransactions() { HttpContext.RequireUser(); return Array.Empty<object>(); }

    


    

    [HttpGet("/_h/voice/v1/settings/universe/{universeId:long}")]
    public object Voice(long universeId) => new
    {
                                                                                                                 
        isUniverseEnabledForVoice = HttpContext.RequestServices.GetRequiredService<IConfiguration>().GetValue("Voice:NativeEnabled", false),
        isUniverseEnabledForAvatarVideo = false,
        isPlaceEnabledForVoice = HttpContext.RequestServices.GetRequiredService<IConfiguration>().GetValue("Voice:NativeEnabled", false),
        isPlaceEnabledForAvatarVideo = false,
    };

    
    [HttpPost("/_h/apis/experience-guidelines-api/experience-guidelines/get-age-recommendation")]
    public object AgeRecommendation() => new { ageRecommendationDetails = (object?)null };
}
