using System.Collections.Concurrent;

namespace Rbx.Api.Infrastructure;


public enum PresenceType { Offline = 0, Online = 1, InGame = 2, InStudio = 3, Invisible = 4 }


public sealed record PresenceSnapshot(long UserId, PresenceType Type, long? PlaceId, long? RootPlaceId, long? UniverseId,
    string? GameId, string LastLocation, DateTime? LastOnline, bool Invisible);






public class PresenceService(TimeProvider clock)
{
    
    public static readonly TimeSpan OnlineWindow = TimeSpan.FromSeconds(95);

    sealed record Entry(PresenceType Type, long? PlaceId, long? RootPlaceId, long? UniverseId, string? GameId, string LastLocation, DateTime LastSeen, DateTime Since);

    readonly ConcurrentDictionary<long, Entry> _live = new();

    // Who chose to be invisible, and since when (the last-online time others see). Apart from the heartbeats, so that playing,
    // leaving a game or closing the site neither moves the time nor ends the choice. Kept in users.Settings across restarts.
    public const string InvisibleKey = "_invisibleSince";
    readonly ConcurrentDictionary<long, DateTime> _invisible = new();

    
    public event Action<long>? Changed;

    DateTime Now => clock.GetUtcNow().UtcDateTime;

    
    public void Pulse(long userId, string location = "Website")
    {
        var now = Now;
        var e = _live.AddOrUpdate(userId,
            _ => new Entry(PresenceType.Online, null, null, null, null, location, now, now),
            (_, old) => old with { Type = old.Type == PresenceType.InGame ? PresenceType.InGame : PresenceType.Online, LastLocation = old.Type == PresenceType.InGame ? old.LastLocation : location, LastSeen = now });
        if (e.Since == now) Announce(userId);
    }

    
    public void SetInGame(long userId, long? placeId, long? rootPlaceId, long? universeId, string? gameId, string location)
    {
        var now = Now;
        var before = TypeOf(userId);
        _live[userId] = new Entry(PresenceType.InGame, placeId, rootPlaceId ?? placeId, universeId, gameId, location, now, now);
        if (before != PresenceType.InGame) Announce(userId);
    }

    
    // since: when it was first chosen; asking again doesn't move it.
    public void SetInvisible(long userId, DateTime? since)
    {
        if (since is { } at ? _invisible.TryAdd(userId, at) : _invisible.TryRemove(userId, out _)) Changed?.Invoke(userId);
    }

    public DateTime? InvisibleSince(long userId) => _invisible.TryGetValue(userId, out var at) ? at : null;

    // An invisible user's comings and goings are not pushed to friends: the time of the push would give them away.
    void Announce(long userId) { if (!_invisible.ContainsKey(userId)) Changed?.Invoke(userId); }

    public void GoOffline(long userId)
    {
        if (_live.TryRemove(userId, out _)) Announce(userId);
    }

    PresenceType TypeOf(long userId) => _live.TryGetValue(userId, out var e) && e.LastSeen + OnlineWindow > Now ? e.Type : PresenceType.Offline;

    
    
    
    
    public PresenceSnapshot Snapshot(long userId, DateTime? lastOnlineAt)
    {
        var now = Now;
        if (InvisibleSince(userId) is { } since) return new PresenceSnapshot(userId, PresenceType.Offline, null, null, null, null, "", since, true);
        if (_live.TryGetValue(userId, out var e) && e.LastSeen + OnlineWindow > now)
        {
            return new PresenceSnapshot(userId, e.Type, e.PlaceId, e.RootPlaceId, e.UniverseId, e.GameId, e.LastLocation, e.LastSeen, false);
        }
        var online = lastOnlineAt is { } l && l + OnlineWindow > now;
        return new PresenceSnapshot(userId, online ? PresenceType.Online : PresenceType.Offline, null, null, null, null, online ? "Website" : "", lastOnlineAt, false);
    }
}
