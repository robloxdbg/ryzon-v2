using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;





[ApiController]
public class GameServicesController(AppDb db, CreatorStore store) : ControllerBase
{
    static readonly string[] Lookups =
    [
        "/_h/apis/game-passes/v1/game-passes:batchGetOwnership", "/_h/apis/game-passes/v1/game-passes:batchGet",
        "/_h/apis/asset-permissions-api/v1/assets/check-permissions", "/_h/apis/event-subscription/v1/subscribe",
        "/_h/apis/user-blocking-api/v1/users/batch-check-reciprocal-block",
        "/_h/apis/player-hydration-service/v1/players/signed",
    ];

    
    public static bool IsLookup(PathString path) => Lookups.Any(l => path.Equals(l, StringComparison.OrdinalIgnoreCase));

    [HttpGet("/_h/apis/game-passes/v1/game-passes:batchGetOwnership"), HttpPost("/_h/apis/game-passes/v1/game-passes:batchGetOwnership")]
    public async Task<object> PassOwnership([FromQuery] long? userId = null, [FromQuery] string? gamePassIds = null)
    {
        // The engine (UserOwnsGamePassAsync) sends {"ownershipIdentifiers":[{"userId","gamePassId"}]}; the answer lists the
        // pairs that are owned.
        var asked = new List<(long User, long Pass)>();
        if (Request.HasJsonContentType())
        {
            using var doc = await JsonDocument.ParseAsync(Request.Body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("ownershipIdentifiers", out var list) && list.ValueKind == JsonValueKind.Array)
                foreach (var e in list.EnumerateArray().Take(100))
                    if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty("userId", out var u) && JsonIds.Id(u) is long uid
                        && e.TryGetProperty("gamePassId", out var g) && JsonIds.Id(g) is long gid)
                        asked.Add((uid, gid));
        }
        if (userId is long qu)
            foreach (var part in (gamePassIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(100))
                if (long.TryParse(part, out var gid)) asked.Add((qu, gid));
        var owned = new List<object>();
        foreach (var group in asked.GroupBy(a => a.User))
        {
            var have = await GameProducts.OwnedPassesAsync(db, group.Key, group.Select(a => a.Pass).Distinct().ToArray());
            owned.AddRange(group.Where(a => have.Contains(a.Pass)).Select(a => (object)new { userId = a.User, gamePassId = a.Pass }));
        }
        return new { ownershipIdentifiers = owned };
    }

    [HttpGet("/_h/apis/game-passes/v1/game-passes:batchGet"), HttpPost("/_h/apis/game-passes/v1/game-passes:batchGet")]
    public async Task<object> Passes([FromQuery] string? gamePassIds = null)
    {
        var ids = new List<long>();
        foreach (var part in (gamePassIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) if (long.TryParse(part, out var v)) ids.Add(v);
        if (Request.HasJsonContentType())
        {
            using var doc = await JsonDocument.ParseAsync(Request.Body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("gamePassIds", out var list) && list.ValueKind == JsonValueKind.Array)
                foreach (var e in list.EnumerateArray()) if (JsonIds.Id(e) is long v) ids.Add(v);
        }
        ids = ids.Distinct().Take(100).ToList();
        var hidden = await PlacePermissions.HiddenAsync(HttpContext, db, ids.Select(GameProducts.UniverseOf));
        var passes = ids.Where(id => !hidden.Contains(GameProducts.UniverseOf(id))).Select(id => GameProducts.Pass(store, id)).OfType<Product>().Select(p => new
        {
            id = p.Id, gamePassId = p.Id, name = p.Name, displayName = p.Name, description = p.Description, displayDescription = p.Description,
            price = p.ForSale ? p.Price : (long?)null, priceInRobux = p.ForSale ? p.Price : (long?)null, isForSale = p.ForSale,
            universeId = GameProducts.UniverseOf(p.Id), productId = p.Id, iconAssetId = 0,
        });
        return new { gamePasses = passes, nextPageToken = (string?)null };
    }

    [HttpGet("/_h/apis/developer-products/v1/developer-products/batch")]
    [HttpGet("/_h/apis/developer-products/v2/universes/{universeId:long}/developerproducts")]
    public async Task<object> Products(long? universeId = null, [FromQuery] string? productIds = null)
    {
        var ids = (productIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => long.TryParse(x, out var v) ? v : 0).Where(v => v > 0).Distinct().Take(200).ToList();
        var hidden = await PlacePermissions.HiddenAsync(HttpContext, db, universeId is { } asked ? [asked] : ids.Select(GameProducts.UniverseOf));
        IEnumerable<Product> list = universeId is long u
            ? hidden.Contains(u) ? [] : store.Read(u).DeveloperProducts
            : ids.Where(v => !hidden.Contains(GameProducts.UniverseOf(v))).Select(v => GameProducts.DevProduct(store, v)).OfType<Product>();
        return new
        {
            // A dictionary keeps both spellings: the camelCase policy makes them collide in an object.
            developerProducts = list.Take(200).Select(p => new Dictionary<string, object?>
            {
                ["ProductId"] = p.Id, ["DeveloperProductId"] = p.Id, ["Name"] = p.Name, ["Description"] = p.Description, ["IconImageAssetId"] = p.IconApproved ? p.IconAssetId : null,
                ["displayName"] = p.Name, ["displayDescription"] = p.Description, ["displayIcon"] = p.IconApproved ? p.IconAssetId : null, ["DisplayIconImageAssetId"] = p.IconApproved ? p.IconAssetId : null, ["PriceInRobux"] = p.ForSale ? p.Price : null,
                ["productId"] = p.Id, ["developerProductId"] = p.Id, ["name"] = p.Name, ["description"] = p.Description, ["priceInRobux"] = p.ForSale ? p.Price : null,
                ["isForSale"] = p.ForSale, ["universeId"] = GameProducts.UniverseOf(p.Id),
            }),
            FinalPage = true,
        };
    }


    [HttpGet("/_h/apis/developer-products/v1/universes/{universeId:long}/price-levels")]
    public object PriceLevels() => new { priceLevels = Array.Empty<object>() };

    [HttpPost("/_h/apis/asset-permissions-api/v1/assets/check-permissions")]
    public async Task<object> Permissions([FromBody] JsonElement body)
    {
                                                                                                                             
                                                                                
        var me = HttpContext.CurrentUserOrNull();
        var results = new List<object>();
        if (body.ValueKind == JsonValueKind.Object && body.TryGetProperty("requests", out var r) && r.ValueKind == JsonValueKind.Array)
            foreach (var req in r.EnumerateArray().Take(100))
            {
                long assetId = 0;
                if (req.ValueKind == JsonValueKind.Object && req.TryGetProperty("assetId", out var a))
                    assetId = a.ValueKind == JsonValueKind.Number && a.TryGetInt64(out var n) ? n : long.TryParse(a.ToString(), out var s) ? s : 0;
                var allowed = me is not null && assetId > 0 && await PlacePermissions.CanManagePlace(db, store, assetId, me.Id);
                results.Add(new { value = new { status = allowed ? "HasPermission" : "NoPermission" } });
            }
        return new { results };
    }

                                                                                                                            
                                                                          
    [HttpPost("/_h/apis/matchmaking-api/v1/game-instances/shutdown"), HttpPost("/_h/apis/matchmaking/v1/game-instances/shutdown")]
    public async Task<IActionResult> ShutdownServer([FromServices] GameJobs jobs)
    {
        var me = HttpContext.RequireUser();
        string? placeText = null, gameText = null, privateText = null;
        if (Request.HasFormContentType)
        {
            var form = await Request.ReadFormAsync();
            placeText = form["placeId"]; gameText = form["gameId"]; privateText = form["privateServerId"];
        }
        else
        {
            using var doc = await JsonDocument.ParseAsync(Request.Body);
            string? Field(string k) => doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty(k, out var v) ? v.ToString() : null;
            placeText = Field("placeId"); gameText = Field("gameId"); privateText = Field("privateServerId");
        }
        if (!long.TryParse(placeText, out var placeId) || !Guid.TryParse(gameText, out var jobId))
            return BadRequest(new { errors = new[] { new { code = 1, message = "Invalid request." } } });

        var job = jobs.All(placeId).FirstOrDefault(j => j.Id == jobId);
        if (job is null) return NotFound(new { errors = new[] { new { code = 2, message = "Server not found." } } });
        var allowed = await PlacePermissions.CanManagePlace(db, store, placeId, me.Id)
            || (job.PrivateId is { } room && long.TryParse(privateText, out var asked) && asked == room
                && store.Shared().PrivateServers.Any(p => p.Id == room && p.OwnerId == me.Id));
        if (!allowed) return StatusCode(403, new { errors = new[] { new { code = 3, message = "You do not have permission to shut down this server." } } });
        jobs.Shutdown(placeId, jobId);
        return Ok(new { });
    }

    
    [HttpGet("/_h/friends/v1/user/{userId:long}/multiget-are-trusted-friends")]
    public async Task<object> TrustedFriends(long userId, [FromQuery] string? userids = null)
    {
        // Who someone trusts is theirs to see; game servers need it for chat.
        if (HttpContext.CurrentUserOrNull()?.Id != userId && !GameServerCaller.Is(HttpContext)) return new { trustedFriendsId = Array.Empty<long>() };
        var ids = (userids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => long.TryParse(x, out var v) ? v : 0).Where(x => x > 0).Take(200).ToList();
        var mine = await Rbx.Api.Site.Trust.Mutual(db, userId, ids);
        return new { trustedFriendsId = mine };
    }

    
    [HttpDelete("/_h/friends/v1/my/new-friend-requests")]
    public object SeenRequests() => new { };

    
    [HttpGet("/_h/games/v1/private-servers/enabled-in-universe/{universeId:long}")]
    public async Task<object> PrivateServers(long universeId, [FromServices] Rbx.Api.Infrastructure.CreatorStore store) =>
        new { privateServersEnabled = !(await PlacePermissions.HiddenAsync(HttpContext, db, [universeId])).Contains(universeId) && store.Read(universeId).PrivateServers };

    [HttpGet("/_h/apis/community-links/v1/universes/{universeId:long}/community")]
    public object Community(long universeId) => new { };

    [HttpGet("/_h/apis/game-passes/v1/universes/{universeId:long}/game-passes")]
    public async Task<object> UniversePasses(long universeId)
    {
        var passes = (await PlacePermissions.HiddenAsync(HttpContext, db, [universeId])).Contains(universeId) ? [] : store.Read(universeId).GamePasses;
        var owned = HttpContext.CurrentUserOrNull() is { } viewer ? await GameProducts.OwnedPassesAsync(db, viewer.Id, passes.Select(p => p.Id).ToArray()) : [];
        return new
        {
        gamePasses = passes.Where(p => p.ForSale).Select(p => new
        { id = p.Id, name = p.Name, displayName = p.Name, displayDescription = p.Description, price = p.Price, isForSale = true, isOwned = owned.Contains(p.Id), productId = p.Id, displayIconImageAssetId = p.IconApproved ? p.IconAssetId : null }),
        nextPageToken = (string?)null,
        };
    }

    [HttpGet("/_h/apis/v1/subscriptions/active-subscription-products")]
    public object Subscriptions() => new { subscriptionProducts = Array.Empty<object>() };

    [HttpGet("/_h/games/v1/games/{universeId:long}/votes")]
    public async Task<object> Votes(long universeId)
    {
        var hidden = (await PlacePermissions.HiddenAsync(HttpContext, db, [universeId])).Contains(universeId);
        return new
        {
            id = universeId,
            upVotes = hidden ? 0 : await db.ExperienceVotes.CountAsync(v => v.ExperienceId == universeId && v.Up),
            downVotes = hidden ? 0 : await db.ExperienceVotes.CountAsync(v => v.ExperienceId == universeId && !v.Up),
        };
    }

    [HttpPost("/_h/apis/event-subscription/v1/subscribe")]
    public object Subscribe() => new { };

    
    [HttpGet("/_h/gameinternationalization/v1/user-localization-settings/player-choice/{universeId:long}")]
    public object LanguageChoice() => new { };

    // Every game here is authored in English.
    [HttpGet("/_h/gameinternationalization/v1/source-language/games/{universeId:long}")]
    public object SourceLanguage(long universeId) => new { name = "English", nativeName = "English", languageCode = "en", locale = "en_us" };

    
    [HttpGet("/_h/voice/v1/settings/verify/show-age-verification-overlay/{universeId:long}")]
    [HttpGet("/_h/voice/settings/verify/show-age-verification-overlay/{universeId:long}")]
    public async Task<object> VoiceOverlay(long universeId, [FromServices] IConfiguration config)
    {
                                                                                                                    
        var native = config.GetValue("Voice:NativeEnabled", false);
        var me = HttpContext.CurrentUserOrNull();
        var user = me is null ? null : await db.Users.AsNoTracking().Where(u => u.Id == me.Id).Select(u => new { u.IsUnder13, u.Settings }).FirstOrDefaultAsync();
        bool offer = native && user is not null && !VoicePermissions.OptedIn(user.Settings); // any age: voice has no age gate
        bool optedIn = user is not null && VoicePermissions.OptedIn(user.Settings);
        // CoreVoiceManager reads universePlaceVoiceEnabledSettings.isPlaceEnabledForVoice and voiceSettings.* from this reply
        // (0.742 VoiceChatServiceManager types VoiceChatPlaceSettings / VoiceChatUserSettings); without them Studio errors
        // "attempt to index nil with 'isPlaceEnabledForVoice'" and treats the user as not eligible.
        return new
        {
            showAgeVerificationOverlay = false, showVoiceInExperienceNudge = offer, showVoiceOptInOverlay = offer,
            universePlaceSupportsVoice = native, elegibleToSeeVoiceUpsell = offer,
            showVoiceInExperienceUpsell = false, showAvatarVideoOptInOverlay = false,
            universePlaceVoiceEnabledSettings = new
            {
                isUniverseEnabledForVoice = native, isPlaceEnabledForVoice = native,
                isUniverseEnabledForAvatarVideo = false, isPlaceEnabledForAvatarVideo = false,
                reasons = Array.Empty<string>(),
            },
            voiceSettings = new
            {
                isVoiceEnabled = native && optedIn, isUserOptIn = optedIn, isUserEligible = native && user is not null,
                isBanned = false, banReason = 0, bannedUntil = (object?)null, canVerifyAgeForVoice = false, canVerifyPhoneForVoice = false,
                isVerifiedForVoice = native && user is not null, denialReason = native && user is not null ? 0 : 4, isOptInDisabled = !native,
                hasEverOpted = optedIn, isAvatarVideoEnabled = false, isAvatarVideoEligible = false, isAvatarVideoOptIn = false,
                isAvatarVideoOptInDisabled = true, isPremiumVoiceEnabled = false, seamlessVoiceStatus = 0,
            },
        };
    }

    [HttpGet("/_h/apis/player-hydration-service/v1/players/signed")]
    [HttpPost("/_h/apis/player-hydration-service/v1/players/signed")]
    public async Task<object> PlayerHydrationSigned([FromQuery] string? userIds = null)
    {
        var ids = (userIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => long.TryParse(x, out var v) ? v : 0).Where(x => x > 0).Distinct().Take(100).ToList();
        var users = ids.Count == 0
            ? []
            : await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id))
                .Select(u => new { u.Id, u.Username, u.DisplayName, u.HasVerifiedBadge }).ToListAsync();
        return new
        {
            players = users.Select(u => new
            {
                userId = u.Id,
                username = u.Username,
                displayName = u.DisplayName,
                hasVerifiedBadge = u.HasVerifiedBadge,
            }),
        };
    }
}
