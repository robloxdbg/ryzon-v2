using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Realtime;






public class UserHub(RealtimePublisher publisher) : Hub
{
    public static string Group(long userId) => "user:" + userId;

    // Open connections and the session each was opened with: PresenceBroadcaster closes those whose session has ended.
    internal static readonly ConcurrentDictionary<string, (HubCallerContext Context, long UserId, string TokenHash)> Open = new();

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        Open.TryRemove(Context.ConnectionId, out _);
        return base.OnDisconnectedAsync(exception);
    }

    public override async Task OnConnectedAsync()
    {
        var user = Context.GetHttpContext()?.CurrentUserOrNull();
        if (user is null) { Context.Abort(); return; }
        Open[Context.ConnectionId] = (Context, user.Id, user.TokenHash);
        await Groups.AddToGroupAsync(Context.ConnectionId, Group(user.Id));
        var status = JsonSerializer.Serialize(new
        {
            ConnectionId = Context.ConnectionId, MillisecondsBeforeHandlingReconnect = 0,
            SequenceNumber = publisher.CurrentSequence(user.Id), NamespaceSequenceNumbers = new { },
        });
        await Clients.Caller.SendAsync("subscriptionStatus", "Subscribed", status);
        await base.OnConnectedAsync();
    }
}


public class RealtimePublisher(IHubContext<UserHub> hub, ILogger<RealtimePublisher> log)
{
    readonly ConcurrentDictionary<long, long> _seq = new();
    readonly ConcurrentDictionary<(long, string), long> _nsSeq = new();

    public long CurrentSequence(long userId) => _seq.GetValueOrDefault(userId);

    
    
    
    
    public async Task PublishAsync(IEnumerable<long> userIds, string ns, Func<long, object> detail)
    {
        foreach (var uid in userIds.Distinct())
        {
            try
            {
                var seq = _seq.AddOrUpdate(uid, 1, (_, v) => v + 1);
                var nsSeq = _nsSeq.AddOrUpdate((uid, ns), 1, (_, v) => v + 1);
                var d = detail(uid);
                if (d is IDictionary<string, object?> dict) dict["SequenceNumber"] = nsSeq;
                await hub.Clients.Group(UserHub.Group(uid)).SendAsync("notification", ns, JsonSerializer.Serialize(d), seq);
            }
            catch (Exception e) { log.LogWarning(e, "realtime publish to {User} failed", uid); } 
        }
    }

    
    public Task ChannelEventAsync(IEnumerable<long> userIds, string type, Guid channelId, long actorId) =>
        PublishAsync(userIds, "CommunicationChannels", _ => new Dictionary<string, object?>
        {
            ["Type"] = type, ["ChannelId"] = channelId.ToString(), ["Actor"] = new { Id = actorId.ToString(), Type = "User" },
        });

    
    public Task FriendshipEventAsync(string type, long userId1, long userId2) =>
        PublishAsync([userId1, userId2], "FriendshipNotifications", _ => new Dictionary<string, object?>
        {
            ["Type"] = type, ["EventArgs"] = new { UserId1 = userId1, UserId2 = userId2 },
        });
}
