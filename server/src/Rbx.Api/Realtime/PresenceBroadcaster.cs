using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Realtime;






public class PresenceBroadcaster(IServiceScopeFactory scopes, PresenceService presence, RealtimePublisher publisher, ILogger<PresenceBroadcaster> log) : BackgroundService
{
    readonly Channel<long> _changed = Channel.CreateUnbounded<long>();

    // Before the site answers anyone: a restart must not make invisible users visible.
    public override async Task StartAsync(CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            foreach (var u in await db.Users.AsNoTracking().Where(u => u.Settings.Contains(PresenceService.InvisibleKey)).Select(u => new { u.Id, u.Settings }).ToListAsync(ct))
                if (System.Text.Json.Nodes.JsonNode.Parse(u.Settings)?[PresenceService.InvisibleKey]?.GetValue<DateTime>() is { } since)
                    presence.SetInvisible(u.Id, since.ToUniversalTime());
        }
        catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "could not restore who is invisible"); }
        await base.StartAsync(ct);
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        presence.Changed += id => _changed.Writer.TryWrite(id);
        return Task.WhenAll(CloseEndedAsync(stoppingToken), Task.Run(async () =>
        {
            await foreach (var id in _changed.Reader.ReadAllAsync(stoppingToken))
            {
                try { await PublishAsync(id, stoppingToken); }
                catch (Exception e) { log.LogWarning(e, "presence push for {User} failed", id); }
            }
        }, stoppingToken));
    }

    // A connection is checked only when it opens, so one whose session ended since (sign-out, new password) or whose account
    // was banned would keep receiving events for as long as the page stays open.
    async Task CloseEndedAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                var open = UserHub.Open.Values.ToList();
                if (open.Count == 0) continue;
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDb>();
                var now = DateTime.UtcNow;
                var tokens = open.Select(o => o.TokenHash).Distinct().ToList();
                var live = (await db.Sessions.Where(s => tokens.Contains(s.TokenHash) && s.ExpiresAt > now).Select(s => s.TokenHash).ToListAsync(ct)).ToHashSet();
                var banned = new HashSet<long>();
                foreach (var id in open.Select(o => o.UserId).Distinct())
                    if (await AccountModeration.Pending(db, id, now).AnyAsync(ct)) banned.Add(id);
                foreach (var o in open) if (!live.Contains(o.TokenHash) || banned.Contains(o.UserId)) o.Context.Abort();
            }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning(e, "closing ended realtime connections failed"); }
        }
    }

    async Task PublishAsync(long userId, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var owner = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
        var snapshot = presence.Snapshot(userId, owner?.LastOnlineAt);
        
        if (owner is not null && Privacy.Setting(owner, "whoCanJoinMeInExperiences") == "NoOne")
            snapshot = snapshot with { PlaceId = null, RootPlaceId = null, UniverseId = null, GameId = null, LastLocation = "" };
        var report = new
        {
            userId = snapshot.UserId, userPresenceType = (int)snapshot.Type, lastLocation = snapshot.LastLocation,
            placeId = snapshot.PlaceId, rootPlaceId = snapshot.RootPlaceId, gameId = snapshot.GameId, universeId = snapshot.UniverseId,
            lastOnline = snapshot.LastOnline?.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'"), invisibleModeExpiry = (string?)null,
        };
        var friends = await db.Friendships.Where(f => f.UserA == userId).Select(f => f.UserB)
            .Union(db.Friendships.Where(f => f.UserB == userId).Select(f => f.UserA)).ToListAsync(ct);
        friends.Add(userId); 
        
        await publisher.PublishAsync(friends, "PresenceBulkNotifications", _ => new object[]
        {
            new Dictionary<string, object?>
            {
                ["Type"] = "PresenceChanged",
                ["UserId"] = userId,
                ["SessionStarted"] = snapshot.LastOnline is { } l ? new DateTimeOffset(l, TimeSpan.Zero).ToUnixTimeMilliseconds() : 0,
                ["PresenceReport"] = report,
            },
        });
    }
}
