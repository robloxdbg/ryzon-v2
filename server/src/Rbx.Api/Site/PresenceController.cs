using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;










[ApiController]
public class PresenceController(AppDb db, PresenceService presence, CreatorStore store) : ControllerBase
{
    static object UserPresence(PresenceSnapshot p) => new
    {
        userId = p.UserId, userPresenceType = (int)p.Type, lastLocation = p.LastLocation,
        placeId = p.PlaceId, rootPlaceId = p.RootPlaceId, gameId = p.GameId, universeId = p.UniverseId,
        lastOnline = p.LastOnline?.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'"), invisibleModeExpiry = (string?)null,
    };

    
    [HttpPost("/_h/presence/v1/presence/users")]
    public async Task<object> Users()
    {
        using var doc = await JsonDocument.ParseAsync(Request.Body);
        var ids = JsonIds.Ids(doc.RootElement, "userIds", 200);
        var owners = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id);
        var viewer = HttpContext.CurrentUserOrNull()?.Id;
        var rows = new List<object>();
        foreach (var id in ids)
        {
            var owner = owners.GetValueOrDefault(id);
            var snapshot = presence.Snapshot(id, owner?.LastOnlineAt);
            rows.Add(UserPresence(owner is null ? snapshot : await Privacy.Seen(db, viewer, owner, snapshot)));
        }
        return new { userPresences = rows };
    }

    [HttpPost("/_h/presence/v1/presence/last-online")]
    public async Task<object> LastOnline()
    {
        using var doc = await JsonDocument.ParseAsync(Request.Body);
        var ids = JsonIds.Ids(doc.RootElement, "userIds", 200);
        var times = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.LastOnlineAt);
        return new
        {
            lastOnlineTimestamps = ids.Select(id => new
            {
                userId = id,
                lastOnline = presence.Snapshot(id, times.GetValueOrDefault(id)).LastOnline?.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'"),
            }),
        };
    }

    
    [HttpPost("/_h/apis/user-heartbeats-api/pulse")] [HttpPost("/_h/presence/user-heartbeats-api/pulse")]
    public async Task<object> Pulse()
    {
        var me = HttpContext.RequireUser();
        presence.Pulse(me.Id);
        await TouchAsync(me.Id);
        return new { success = true };
    }

    
    [HttpPost("/_h/presence/v1/presence/register-app-presence")]
    public async Task<object> RegisterAppPresence()
    {
        var me = HttpContext.RequireUser();
        var body = await JsonBody.ReadAsync(Request);
        var location = body?.TryGetProperty("location", out var l) == true && l.ValueKind == JsonValueKind.String ? l.GetString() : null;
        if (location?.Length > 100) location = location[..100];
        var placeId = body?.TryGetProperty("placeId", out var p) == true ? JsonIds.Id(p) : null;
        if (body?.TryGetProperty("disconnect", out var d) == true && d.ValueKind == JsonValueKind.True) presence.GoOffline(me.Id);
        // The client only names the place: whether it may be there, and what friends read, come from here. A private
        // experience shows as "in a game", without its name or ids.
        else if (placeId is { } pid && pid > 0 && await PlacePermissions.ExperienceOf(db, store, pid) is { } game && await PlacePermissions.CanSee(HttpContext, db, game))
        {
            var gameId = body!.Value.TryGetProperty("gameId", out var g) && g.ValueKind == JsonValueKind.String && Guid.TryParse(g.GetString(), out var job) ? job.ToString() : null;
            if (game.IsPublic) presence.SetInGame(me.Id, pid, game.RootPlaceId, game.Id, gameId, game.Name);
            else presence.SetInGame(me.Id, null, null, null, null, "");
        }
        else if (placeId is > 0) presence.Pulse(me.Id);
        else presence.Pulse(me.Id, string.IsNullOrEmpty(location) ? "Website" : location);
        await TouchAsync(me.Id);
        return new { success = true };
    }

    
    [HttpPost("/_h/presence/v1/presence/set-invisibility-status")]
    public async Task<object> SetInvisibility()
    {
        var me = HttpContext.RequireUser();
        var body = await JsonBody.ReadAsync(Request);
        var invisible = body?.TryGetProperty("isInvisible", out var i) == true && i.ValueKind == JsonValueKind.True;
        DateTime? since = invisible ? presence.InvisibleSince(me.Id) ?? DateTime.UtcNow : null;
        await UserSettingsStore.UpdateAsync(db, me.Id, s => { if (since is { } at) s[PresenceService.InvisibleKey] = at; else s.Remove(PresenceService.InvisibleKey); });
        presence.SetInvisible(me.Id, since);
        return new { success = true };
    }

    
    [HttpGet("/_h/friends/v1/users/{id:long}/friends/online")]
    public async Task<object> OnlineFriends(long id)
    {
        HttpContext.RequireUser();
        var ids = await db.Friendships.Where(f => f.UserA == id).Select(f => f.UserB)
            .Union(db.Friendships.Where(f => f.UserB == id).Select(f => f.UserA)).ToListAsync();
        var users = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.Username, u.DisplayName, u.HasVerifiedBadge, u.LastOnlineAt }).ToListAsync();
        var rows = users
            .Select(u => (User: u, Presence: presence.Snapshot(u.Id, u.LastOnlineAt)))
            .Where(x => x.Presence.Type != PresenceType.Offline)
            .Select(x => new
            {
                id = x.User.Id, name = x.User.Username, displayName = x.User.DisplayName, hasVerifiedBadge = x.User.HasVerifiedBadge,
                isOnline = true, presenceType = (int)x.Presence.Type,
            });
        return new { data = rows };
    }

    
    async Task TouchAsync(long userId)
    {
        var cutoff = DateTime.UtcNow.AddMinutes(-1);
        await db.Users.Where(u => u.Id == userId && (u.LastOnlineAt == null || u.LastOnlineAt < cutoff))
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.LastOnlineAt, DateTime.UtcNow));
    }
}

static class JsonBody
{
    public static async Task<JsonElement?> ReadAsync(HttpRequest request)
    {
        using var doc = await JsonDocument.ParseAsync(request.Body);
        return doc.RootElement.ValueKind == JsonValueKind.Object ? doc.RootElement.Clone() : null;
    }
}
