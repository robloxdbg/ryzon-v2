using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;






[ApiController]
public class PrivateServersController(AppDb db, CreatorStore store, GameJobs jobs) : ControllerBase
{
    const int PerUserPerExperience = 5;

    [HttpGet("/_h/apis/private-servers-api-v2/v2/private-servers/system-settings")]
    public object SystemSettings() => new
    {
        enforcementStartDate = "2026-09-25T00:00:00Z",
        plusFreePrivateServerCap = 1,
        displayPlusFreePrivateServers = true,
    };

    async Task<Experience?> ByPlace(long placeId)
    {
        var owning = store.Shared().SubPlaces.GetValueOrDefault(placeId);
        return await db.Experiences.AsNoTracking().FirstOrDefaultAsync(e => owning == 0 ? e.RootPlaceId == placeId : e.Id == owning);
    }

    async Task<object> Person(long id)
    {
        var u = await db.Users.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Id, x.Username, x.DisplayName, x.HasVerifiedBadge }).FirstOrDefaultAsync();
        return new { id, name = u?.Username ?? "", displayName = u?.DisplayName ?? "", hasVerifiedBadge = u?.HasVerifiedBadge ?? false };
    }

    
    [HttpGet("/_h/apis/private-servers-api/Universe-Private-Server-Settings")]
    public async Task<object> UniverseSettings([FromQuery] long universeId)
    {
        var me = HttpContext.CurrentUserOrNull();
        var game = await db.Experiences.AsNoTracking().FirstOrDefaultAsync(e => e.Id == universeId && (e.IsPublic || me != null && e.CreatorType == CreatorType.User && e.CreatorTargetId == me.Id))
            ?? throw ApiException.NotFound("Experience not found.");
        return new
        {
            universeId, rootPlaceId = game.RootPlaceId,
            privateServerData = new
            {
                isAvailable = store.Read(universeId).PrivateServers, price = 0, privateServerProductId = universeId,
                privateServerLimit = PerUserPerExperience, discounts = Array.Empty<object>(),
            },
        };
    }

    [HttpGet("/_h/games/v1/games/{placeId:long}/private-servers")]
    public async Task<object> List(long placeId)
    {
        var me = HttpContext.RequireUser();
        var game = await ByPlace(placeId);
        var friends = await db.Friendships.AsNoTracking().Where(f => f.UserA == me.Id || f.UserB == me.Id).Select(f => f.UserA == me.Id ? f.UserB : f.UserA).ToListAsync();
        var rooms = store.Shared().PrivateServers.Where(p => game is not null && p.UniverseId == game.Id
            && (p.OwnerId == me.Id || p.Active && (p.Users.Contains(me.Id) || p.FriendsAllowed && friends.Contains(p.OwnerId)))).ToList();
        var data = new List<object>();
        foreach (var p in rooms)
        {
            var job = jobs.Private(p.Id);
            data.Add(new
            {
                id = job?.Id, vipServerId = p.Id, name = p.Name, accessCode = p.Active ? p.AccessCode : (Guid?)null, owner = await Person(p.OwnerId),
                maxPlayers = game!.MaxPlayers, playing = job?.Players.Length ?? 0, players = Array.Empty<object>(), playerTokens = Array.Empty<string>(), fps = 60.0, ping = 0,
            });
        }
        return new { previousPageCursor = (string?)null, nextPageCursor = (string?)null, gameJoinRestricted = false, data };
    }

    public record CreateRequest(string? Name, long? ExpectedPrice);

    [HttpPost("/_h/games/v1/games/vip-servers/{universeId:long}")]
    public async Task<object> Create(long universeId, [FromBody] CreateRequest req)
    {
        var me = HttpContext.RequireUser();
        var game = await db.Experiences.AsNoTracking().FirstOrDefaultAsync(e => e.Id == universeId && (e.IsPublic || e.CreatorType == CreatorType.User && e.CreatorTargetId == me.Id))
            ?? throw ApiException.NotFound("Experience not found.");
        if (!store.Read(universeId).PrivateServers) throw ApiException.Forbidden(2, "Private servers are not enabled for this experience.");
        var name = (req.Name ?? "").Trim();
        if (name.Length is < 1 or > 50) throw ApiException.BadRequest(3, "Give the server a name of up to 50 characters.");
        PrivateServer made = null!;
        store.ChangeShared(d =>
        {
            if (d.PrivateServers.Count(p => p.UniverseId == universeId && p.OwnerId == me.Id) >= PerUserPerExperience)
                throw ApiException.Conflict(4, "You have reached the limit of private servers for this experience.");
            d.PrivateServers.Add(made = new PrivateServer { Id = d.NextPrivateId++, UniverseId = universeId, PlaceId = game.RootPlaceId, OwnerId = me.Id, Name = name });
        });
        return new { vipServerId = made.Id, name = made.Name, accessCode = made.AccessCode, purchased = true, price = 0 };
    }

    PrivateServer Own(long id)
    {
        var me = HttpContext.RequireUser();
        return store.Shared().PrivateServers.FirstOrDefault(p => p.Id == id && p.OwnerId == me.Id) ?? throw ApiException.NotFound("Private server not found.");
    }

    async Task<object> Details(PrivateServer p)
    {
        var game = await db.Experiences.AsNoTracking().FirstOrDefaultAsync(e => e.Id == p.UniverseId);
        var users = new List<object>();
        foreach (var u in p.Users) users.Add(await Person(u));
        return new
        {
            id = p.Id, name = p.Name, active = p.Active, joinCode = p.LinkCode.Length > 0 ? p.LinkCode : null,
            link = p.LinkCode.Length > 0 ? $"{Request.Scheme}://{Request.Host}/games/{p.PlaceId}?privateServerLinkCode={p.LinkCode}" : null,
            game = new { id = p.UniverseId, name = game?.Name ?? "", rootPlace = new { id = p.PlaceId, name = game?.Name ?? "" } },
            owner = await Person(p.OwnerId),
            subscription = new { active = true, expired = false, price = 0, canRenew = false, hasInsufficientFunds = false, hasRecurringProfile = false, hasPriceChanged = false },
            permissions = new { clanAllowed = false, enemyClanId = (long?)null, friendsAllowed = p.FriendsAllowed, users },
            voiceSettings = new { enabled = false },
        };
    }

    [HttpGet("/_h/games/v1/vip-servers/{id:long}")]
    public Task<object> Get(long id) => Details(Own(id));

    [HttpPatch("/_h/games/v1/vip-servers/{id:long}")]
    public async Task<object> Update(long id, [FromBody] JsonElement body)
    {
        Own(id);
        PrivateServer changed = null!;
        store.ChangeShared(d =>
        {
            changed = d.PrivateServers.First(p => p.Id == id);
            if (body.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String && n.GetString()!.Trim() is { Length: > 0 and <= 50 } name) changed.Name = name;
            if (body.TryGetProperty("active", out var a) && a.ValueKind is JsonValueKind.True or JsonValueKind.False) changed.Active = a.GetBoolean();
            if (body.TryGetProperty("newJoinCode", out var c) && c.ValueKind == JsonValueKind.True)
                changed.LinkCode = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        });
        return await Details(changed);
    }

    [HttpPatch("/_h/games/v1/vip-servers/{id:long}/permissions")]
    public async Task<object> Permissions(long id, [FromBody] JsonElement body)
    {
        Own(id);
        var add = JsonIds.Ids(body, "usersToAdd", 50);
        var remove = JsonIds.Ids(body, "usersToRemove", 50);
        var real = await db.Users.Where(u => add.Contains(u.Id)).Select(u => u.Id).ToListAsync();
        PrivateServer changed = null!;
        store.ChangeShared(d =>
        {
            changed = d.PrivateServers.First(p => p.Id == id);
            if (body.TryGetProperty("friendsAllowed", out var f) && f.ValueKind is JsonValueKind.True or JsonValueKind.False) changed.FriendsAllowed = f.GetBoolean();
            changed.Users = changed.Users.Union(real).Except(remove).Take(100).ToList();
        });
        return await Details(changed);
    }

    [HttpDelete("/_h/games/v1/vip-servers/{id:long}")]
    public object Delete(long id)
    {
        var room = Own(id);
        if (jobs.Private(id) is { } job) jobs.Shutdown(room.PlaceId, job.Id);
        store.ChangeShared(d => d.PrivateServers.RemoveAll(p => p.Id == id));
        return new { };
    }

    [HttpGet("/_h/games/v1/vip-server/can-invite/{userId:long}")]
    public async Task<object> CanInvite(long userId)
    {
        var me = HttpContext.RequireUser();
        return new { canInvite = await db.Friendships.AnyAsync(f => (f.UserA == me.Id && f.UserB == userId) || (f.UserA == userId && f.UserB == me.Id)) };
    }

    
    [HttpGet("/_h/apis/private-servers-api-v2/v2/users/{userId:long}/private-servers")]
    public async Task<object> Inventory(long userId, [FromQuery] int pageSize = 25, [FromQuery] string? pageToken = null,
        [FromQuery] string? status = null)
    {
        var viewer = HttpContext.RequireUser();
        if (viewer.Id != userId) throw ApiException.Forbidden(11, "Private server inventory is only available to its owner.");
        var offset = int.TryParse(pageToken, out var value) && value >= 0 ? value : 0;
        var limit = Math.Clamp(pageSize, 1, 100);
        var rooms = store.Shared().PrivateServers.Where(p => p.OwnerId == userId
            && (status?.ToLowerInvariant() switch { "active" => p.Active, "expired" => !p.Active, _ => true }))
            .OrderByDescending(p => p.Id).Skip(offset).Take(limit + 1).ToList();
        var ids = rooms.Select(p => p.UniverseId).Distinct().ToList();
        var names = await db.Experiences.Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => e.Name);
        return new
        {
            privateServers = rooms.Take(limit).Select(p => new
            {
                privateServerId = p.Id, serverName = p.Name, rootPlaceId = p.PlaceId, p.UniverseId,
                universeName = names.GetValueOrDefault(p.UniverseId), ownerUserId = userId, ownerUsername = viewer.Username,
                status = p.Active ? "Active" : "Expired", joinEnabled = p.Active, hasPurchaseSchedule = false,
                expirationTime = (DateTime?)null, renewalPrice = new { priceInRobux = 0, discounts = Array.Empty<object>() },
            }),
            nextPageToken = rooms.Count > limit ? (offset + limit).ToString() : null,
        };
    }

    [HttpGet("/_h/games/v1/private-servers/my-private-servers")]
    public async Task<object> Mine()
    {
        var me = HttpContext.RequireUser();
        var data = new List<object>();
        foreach (var p in store.Shared().PrivateServers.Where(p => p.OwnerId == me.Id))
        {
            var game = await db.Experiences.AsNoTracking().FirstOrDefaultAsync(e => e.Id == p.UniverseId);
            data.Add(new { privateServerId = p.Id, name = p.Name, active = p.Active, universeId = p.UniverseId, placeId = p.PlaceId, universeName = game?.Name, ownerId = me.Id, accessCode = p.AccessCode, priceInRobux = 0 });
        }
        return new { previousPageCursor = (string?)null, nextPageCursor = (string?)null, data };
    }
}
