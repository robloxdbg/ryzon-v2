using Rbx.Api.Data;
using Rbx.Api.Realtime;

namespace Rbx.Api.Notifications;






public class NotificationService
{
    readonly AppDb _db;
    readonly HashSet<long> _pending = [];

    public NotificationService(AppDb db, RealtimePublisher realtime)
    {
        _db = db;
        
        
        db.SavedChanges += (_, _) =>
        {
            if (_pending.Count == 0) return;
            var users = _pending.ToList(); _pending.Clear();
            _ = realtime.PublishAsync(users, "NotificationStream", _ => new Dictionary<string, object?> { ["Type"] = "NewNotification" });
        };
        db.SaveChangesFailed += (_, _) => _pending.Clear();
    }

    public void Add(long userId, NotificationCategory category, long? actorUserId = null, long? groupId = null, long? catalogItemId = null, long? amount = null, string detail = "")
    {
        if (actorUserId == userId && category is NotificationCategory.FriendRequestReceived or NotificationCategory.ItemSold) return;
        // Settings › Notifications: skip the kinds the user switched off.
        var settings = _db.Users.Local.FirstOrDefault(u => u.Id == userId)?.Settings ?? _db.Users.Where(u => u.Id == userId).Select(u => u.Settings).FirstOrDefault();
        if (settings is not null && !Rbx.Api.Site.NotificationPreferencesController.Wants(settings, category)) return;
        _db.Notifications.Add(new Notification { UserId = userId, Category = category, ActorUserId = actorUserId, GroupId = groupId, CatalogItemId = catalogItemId, Amount = amount, Detail = detail });
        _pending.Add(userId);
    }
}
