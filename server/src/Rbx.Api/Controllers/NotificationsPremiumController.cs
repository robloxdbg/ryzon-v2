using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Controllers;






[ApiController]
public class NotificationsController(AppDb db) : ControllerBase
{
    
    public static readonly NotificationCategory[] Renderable = Enum.GetValues<NotificationCategory>();

    [HttpGet("/v2/stream-notifications/metadata")]
    [HttpGet("/_h/notifications/v2/stream-notifications/metadata")]
    public object Metadata() => new
    {
        bannerDismissTimeSpan = 5000,
        signalRDisconnectionResponseInMilliseconds = 3000,
        canLaunchGameFromGameUpdate = true,
    };

    [HttpGet("/v2/stream-notifications/unread-count")]
    public async Task<object> UnreadCount()
    {
        var me = HttpContext.RequireUser();
        var unread = await db.Notifications.CountAsync(n => n.UserId == me.Id && n.ReadAt == null && Renderable.Contains(n.Category));
        return new { unreadNotifications = unread, statusMessage = (string?)null };
    }

                 
                                                                                                                          
                                                                                                                       
                                                                                                                       
                                                                                                                          
                  
    [HttpGet("/v2/stream-notifications/get-recent")]
    [HttpGet("/_h/notifications/v2/stream-notifications/get-recent")]
    public async Task<object> Recent([FromQuery] int startIndex = 0, [FromQuery] int maxRows = 10, [FromQuery] int? limit = null)
    {
        var me = HttpContext.RequireUser();
        var take = Math.Clamp(limit ?? maxRows, 1, 100);
        var rows = await db.Notifications.AsNoTracking()
            .Where(n => n.UserId == me.Id && Renderable.Contains(n.Category))
            .OrderByDescending(n => n.Id).Take(300)
            .Select(n => new
            {
                n.Id, n.Category, n.CreatedAt, n.ReadAt, n.InteractedAt, n.GroupId, n.Amount, n.Detail, n.CatalogItemId,
                Actor = n.ActorUserId == null ? null : db.Users.Where(u => u.Id == n.ActorUserId)
                    .Select(u => new { u.Id, u.Username, u.DisplayName }).FirstOrDefault(),
                Group = n.GroupId == null ? null : db.Groups.Where(g => g.Id == n.GroupId).Select(g => g.Name).FirstOrDefault(),
            }).ToListAsync();
                                                                                
        var pending = (await db.FriendRequests.AsNoTracking().Where(r => r.ToUserId == me.Id).Select(r => r.FromUserId).ToListAsync()).ToHashSet();
        rows = rows.Where(r => r.Category != NotificationCategory.FriendRequestReceived || (r.Actor is not null && pending.Contains(r.Actor.Id))).ToList();

        var cards = new List<(DateTime At, object Card)>();
                                                                                                             
        foreach (var g in rows.Where(r => r.Category == NotificationCategory.GroupJoinRequestAccepted).GroupBy(r => r.Category))
        {
            var latest = g.OrderByDescending(r => r.Id).ToList();
            var distinct = latest.GroupBy(r => r.GroupId ?? 0).Select(x => x.First()).ToList();
            var meta = distinct.Take(3).Select(r => new Dictionary<string, object?> { ["AccepterGroupId"] = r.GroupId, ["AccepterGroupName"] = r.Group ?? "" }).ToList();
            cards.Add((latest[0].CreatedAt, Native(latest[0].Id, g.Key, latest[0].CreatedAt, latest.All(r => r.InteractedAt != null), distinct.Count, meta)));
        }
        foreach (var r in rows.Where(r => r.Category is NotificationCategory.FriendRequestReceived or NotificationCategory.FriendRequestAccepted && r.Actor is not null))
            cards.Add((r.CreatedAt, Friend(r.Id, r.Category, r.Actor!.Id, r.Category == NotificationCategory.FriendRequestAccepted ? $"{r.Actor.DisplayName} @{r.Actor.Username}" : r.Actor.DisplayName, r.CreatedAt, r.InteractedAt != null)));
        foreach (var r in rows.Where(r => r.Category == NotificationCategory.PrivateMessageReceived))
            cards.Add((r.CreatedAt, Native(r.Id, r.Category, r.CreatedAt, r.InteractedAt != null, 1, [new Dictionary<string, object?>
            {
                ["AuthorUserId"] = r.Actor?.Id ?? 1, ["AuthorUserName"] = r.Actor?.Username ?? "Ryzon", ["AuthorDisplayName"] = r.Actor?.DisplayName ?? "Ryzon", ["MessageId"] = r.Amount ?? 0, ["BodyPreview"] = r.Detail,
            }])));
        foreach (var r in rows.Where(r => r.Category is NotificationCategory.GroupJoinRequestReceived or NotificationCategory.ItemSold
                     or NotificationCategory.PremiumStarted or NotificationCategory.PremiumStipend or NotificationCategory.PremiumExpired))
        {
            var name = r.Actor?.DisplayName ?? "Ryzon";
            var text = r.Category switch
            {
                NotificationCategory.GroupJoinRequestReceived => $"{name} requested to join {r.Group}.",
                NotificationCategory.ItemSold => $"Your item sold for {r.Amount:N0} Robux.",
                NotificationCategory.PremiumStarted => $"Your {(string.IsNullOrEmpty(r.Detail) ? "Plus" : r.Detail)} membership has started.",
                NotificationCategory.PremiumStipend => $"You received {r.Amount:N0} Robux from your {(string.IsNullOrEmpty(r.Detail) ? "Plus" : r.Detail)} membership.",
                _ => "Your Plus membership expired. Visit the Robux page to claim your next month.",
            };
            var target = r.GroupId != null ? $"/communities/{r.GroupId}" : r.CatalogItemId != null ? $"/catalog/{r.CatalogItemId}" : "/upgrades/robux";
            cards.Add((r.CreatedAt, SendrNotification(r.Id, SourceType(r.Category), text, target, r.CreatedAt, r.InteractedAt != null, r.Actor?.Id)));
        }
        // Asset Mods decisions (AssetModsController.Notify): Detail is the full text; approved ones link to the item.
        foreach (var r in rows.Where(r => r.Category == NotificationCategory.UgcReviewed))
            cards.Add((r.CreatedAt, SendrNotification(r.Id, "UgcReviewed", r.Detail, r.CatalogItemId != null ? $"/catalog/{r.CatalogItemId}" : "/creator-hub", r.CreatedAt, r.InteractedAt != null, null)));
        return cards.OrderByDescending(c => c.At).Skip(Math.Max(0, startIndex)).Take(take).Select(c => c.Card).ToList();
    }

    static object Native(long id, NotificationCategory category, DateTime at, bool interacted, int count, List<Dictionary<string, object?>> meta) => new Dictionary<string, object?>
    {
        ["id"] = id.ToString(), ["notificationSourceType"] = SourceType(category), ["eventDate"] = at, ["isInteracted"] = interacted,
        ["eventCount"] = count, ["metadataCollection"] = meta, ["content"] = null,
    };

    [HttpGet("/v2/stream-notifications/get-latest-game-updates")]
    [HttpGet("/_h/notifications/v2/stream-notifications/get-latest-game-updates")]
    public object[] LatestGameUpdates() => [];

    [HttpPost("/v2/stream-notifications/mark-interacted")]
    [HttpPost("/_h/notifications/v2/stream-notifications/mark-interacted")]
    public async Task<object> MarkInteracted([FromBody] JsonElement body)
    {
        var me = HttpContext.RequireUser();
        if (body.TryGetProperty("eventId", out var id) && long.TryParse(id.ToString(), out var eventId))
        {
                                                                                                                       
            var n = await db.Notifications.FirstOrDefaultAsync(x => x.Id == eventId && x.UserId == me.Id);
            if (n is not null)
            {
                var now = DateTime.UtcNow;
                if (n.Category is NotificationCategory.FriendRequestAccepted or NotificationCategory.GroupJoinRequestAccepted)
                    await db.Notifications.Where(x => x.UserId == me.Id && x.Category == n.Category && x.InteractedAt == null).ExecuteUpdateAsync(s => s.SetProperty(x => x.InteractedAt, now).SetProperty(x => x.ReadAt, x => x.ReadAt ?? now));
                else { n.InteractedAt ??= now; n.ReadAt ??= now; await db.SaveChangesAsync(); }
            }
        }
        return new { statusMessage = "Success" };
    }

                                                                                                                     
    [HttpPost("/v2/notifications/update-notification-settings")]
    [HttpPost("/_h/notifications/v2/notifications/update-notification-settings")]
    public object UpdateSettings() { HttpContext.RequireUser(); return new { }; }

    [HttpPost("/v2/stream-notifications/clear-unread")]
    [HttpPost("/_h/notifications/v2/stream-notifications/clear-unread")]
    public async Task<object> ClearUnread()
    {
        var me = HttpContext.RequireUser();
        var n = await db.Notifications.Where(x => x.UserId == me.Id && x.ReadAt == null && Renderable.Contains(x.Category))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ReadAt, DateTime.UtcNow));                                                                    
        return new { statusMessage = "Success", marked = n };
    }

    [HttpPost("/v2/stream-notifications/{id:long}/read")]
    [HttpPost("/_h/notifications/v2/stream-notifications/{id:long}/read")]
    public async Task<object> MarkRead(long id)
    {
        var me = HttpContext.RequireUser();
        
        var n = await db.Notifications.FirstOrDefaultAsync(x => x.Id == id && x.UserId == me.Id) ?? throw ApiException.NotFound("Notification not found.");
        n.ReadAt ??= DateTime.UtcNow;
        await db.SaveChangesAsync();
        return new { id = n.Id, isRead = true };
    }

                                                                                                                                              
    static object Act(string type, string? path = null, string next = "", string fallback = "default") => new { actionType = type, path, nextState = next, fallbackState = fallback };
    static object Thumb(long userId) => new { visualItemType = "Thumbnail", id = userId.ToString(), idType = "userThumbnail" };
    static object Text(string text, params object[] actions) => new { visualItemType = "TextBody", label = new { text, styledElements = Array.Empty<object>() }, actions };
    static object Btn(string text, string style, params object[] actions) => new { visualItemType = "Button", label = new { text }, buttonStyle = style, actions };
    static object State(object[] thumb, object[] text, object[] buttons) => new { layoutKey = "Default", visualItems = new { thumbnail = thumb, textBody = text, button = buttons, metaAction = Array.Empty<object>() } };
    static object Content(string type, string current, Dictionary<string, object> states, long id) => new
    {
        notificationType = type, currentState = current, minVersion = "1.0", timeBeforeRefresh = "60", states, clientEventsPayload = new { }, bundleKey = $"ryzon-{id}",
    };

    static readonly Lazy<System.Text.Json.Nodes.JsonObject?> RealTemplates = new(() =>
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Site", "sendr-templates.json");
        return System.IO.File.Exists(path) ? System.Text.Json.Nodes.JsonNode.Parse(System.IO.File.ReadAllText(path)) as System.Text.Json.Nodes.JsonObject : null;
    });

                                                                                                                                
    static object? RealContent(string type, string name, long userId, long id)
    {
        if (RealTemplates.Value?[type] is not { } t) return null;
        var text = t.ToJsonString().Replace("{{name}}", System.Text.Encodings.Web.JavaScriptEncoder.Default.Encode(name)).Replace("{{userId}}", userId.ToString());
        return System.Text.Json.Nodes.JsonNode.Parse(text);
    }

                                                                                                                                           
    static object Friend(long id, NotificationCategory c, long userId, string name, DateTime at, bool interacted, string current = "default")
    {
        var profile = Act("deeplink", $"/users/{userId}/profile");
        var states = new Dictionary<string, object>();
        string type;
        if (c == NotificationCategory.FriendRequestReceived)
        {
            type = "FriendRequestReceived";
            states["default"] = State([Thumb(userId)], [Text($"{name} sent you a friend request.", Act("notificationAPI", "Read"), profile)],
                [Btn("Accept", "Primary", Act("notificationAPI", "Accept", "accepted", "default")), Btn("Ignore", "Secondary", Act("notificationAPI", "Ignore", "ignored", "default"))]);
            states["accepted"] = State([Thumb(userId)], [Text($"You are now friends with {name}.", profile)], [Btn("Chat", "Primary", Act("deeplink", $"/users/{userId}/profile"))]);
            states["ignored"] = State([Thumb(userId)], [Text($"You ignored {name}'s friend request.")], []);
        }
        else
        {
                                                                                                                  
            var content = RealContent("FriendRequestAccepted", name, userId, id);
            if (content is not null)
                return new
                {
                    id = id.ToString(), notificationSourceType = "Sendr", eventDate = at, timestamp = at, isInteracted = interacted, eventCount = 1,
                    metadataCollection = new[] { 1 }, content,
                };
            type = "FriendRequestAccepted";
            states["default"] = State([Thumb(userId)], [Text($"{name} accepted your friend request.", Act("notificationAPI", "Read"), profile)], []);
        }
        return new
        {
            id = id.ToString(), notificationSourceType = "Sendr", eventDate = at, timestamp = at, isInteracted = interacted, eventCount = 1,
            metadataCollection = (object?)null, content = Content(type, current, states, id),
        };
    }

                 
                                                                                                                                   
                                                                                                             
                  
    static object SendrNotification(long id, string type, string text, string path, DateTime created, bool read, long? actor)
    {
        var (title, body, button) = type switch
        {
            "PremiumStarted" => ("Welcome to Roblox Plus!", text, "View"),
            "PremiumStipend" => ("Plus Robux received", text, "View"),
            "PremiumExpired" => ("Your Plus membership ended", text, "Renew"),
            "ItemSold" => ("Item sold!", text, "View"),
            "GroupJoinRequestReceived" => ("New join request", text, "View"),
            "UgcReviewed" => ("Upload reviewed", text, "View"),
            _ => ("Notification", text, "View"),
        };
        var content = RealCard(type, title, body, button, path, actor);
        if (content is null)
        {
            var actions = new[] { Act("notificationAPI", "Read"), Act("deeplink", path) };
            var states = new Dictionary<string, object> { ["default"] = State(actor is null ? [] : [Thumb(actor.Value)], [Text(text, actions)], []) };
            content = Content(type, "default", states, id);
        }
        return new
        {
            id = id.ToString(), notificationSourceType = "Sendr", eventDate = created, timestamp = created, isInteracted = read, eventCount = 1,
            metadataCollection = new[] { 1 }, content,
        };
    }

    static object? RealCard(string type, string title, string body, string buttonLabel, string path, long? actor)
    {
        if (RealTemplates.Value?["MarketplaceInactiveUser"]?.DeepClone() is not System.Text.Json.Nodes.JsonObject c) return null;
        c["notificationType"] = type;
        var items = c["states"]!["default"]!["visualItems"]!;
        var tb = items["textBody"]![0]!;
        tb["title"]!["text"] = title; tb["title"]!["styledElements"]![0]!["length"] = title.Length;
        tb["label"]!["text"] = body;
        tb["eventName"] = type + "Body";
        var dismiss = type + "IgnoreAction";
        foreach (var a in tb["actions"]!.AsArray()) if (a!["actionType"]!.GetValue<string>() == "notificationAPI") a["path"] = dismiss;
        tb["actions"]!.AsArray().RemoveAt(1);
        tb["actions"]!.AsArray().Add(System.Text.Json.Nodes.JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(Act("deeplink", path))));
        var buttons = items["button"]!.AsArray();
        buttons[0]!["actions"]![0]!["path"] = dismiss; buttons[0]!["visualItemName"] = type + "IgnoreButton";
        buttons[1]!["label"]!["text"] = buttonLabel; buttons[1]!["visualItemName"] = type + "ViewButton";
        buttons[1]!["actions"]![0]!["path"] = dismiss;
        buttons[1]!["actions"]![1]!["path"] = path;
        items["thumbnail"] = actor is null ? new System.Text.Json.Nodes.JsonArray()
            : System.Text.Json.Nodes.JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(new[] { Thumb(actor.Value) }));
        return c;
    }

                 
                                                                                                                            
                                                                                                                    
                  
    [HttpPost("/v2/stream-notifications/action/{id:long}/{verb}")]
    [HttpPost("/_h/notifications/v2/stream-notifications/action/{id:long}/{verb}")]
    public async Task<object> Action(long id, string verb)
    {
        var me = HttpContext.RequireUser();
        var n = await db.Notifications.SingleOrDefaultAsync(x => x.Id == id && x.UserId == me.Id) ?? throw ApiException.NotFound("Notification not found.");
        n.ReadAt ??= DateTime.UtcNow; n.InteractedAt ??= DateTime.UtcNow;
        await db.SaveChangesAsync();
        if (n.Category != NotificationCategory.FriendRequestReceived || n.ActorUserId is not { } from || verb is not ("Accept" or "Ignore")) return new { };
        var friends = Microsoft.Extensions.DependencyInjection.ActivatorUtilities.CreateInstance<FriendsController>(HttpContext.RequestServices);
        friends.ControllerContext = ControllerContext;
        if (verb == "Accept") await friends.Accept(from); else await friends.Decline(from);
        var u = await db.Users.AsNoTracking().Where(x => x.Id == from).Select(x => x.DisplayName).SingleAsync();
        var card = (dynamic)Friend(n.Id, n.Category, from, u, n.CreatedAt, true, verb == "Accept" ? "accepted" : "ignored");
        return new { content = card.content };
    }

    private static string SourceType(NotificationCategory c) => c switch
    {
        NotificationCategory.FriendRequestReceived => "FriendRequestReceived",
        NotificationCategory.FriendRequestAccepted => "FriendRequestAccepted",
        NotificationCategory.GroupJoinRequestAccepted => "GroupJoinRequestAccepted",
        NotificationCategory.PrivateMessageReceived => "PrivateMessageReceived",
        NotificationCategory.GroupJoinRequestReceived => "GroupJoinRequestReceived",
        NotificationCategory.ItemSold => "ItemSold",
        NotificationCategory.PremiumStarted => "PremiumStarted",
        NotificationCategory.PremiumStipend => "PremiumStipend",
        NotificationCategory.PremiumExpired => "PremiumExpired",
        NotificationCategory.UgcReviewed => "UgcReviewed",
        _ => "Test",
    };
}


[ApiController]
public class PremiumController(AppDb db) : ControllerBase
{
    
    [HttpGet("/v1/users/{userId:long}/validate-membership")]
    [HttpGet("/_h/premiumfeatures/v1/users/{userId:long}/validate-membership")]
    public async Task<bool> Validate(long userId)
    {
        if (!await db.Users.AnyAsync(u => u.Id == userId)) throw ApiException.NotFound("The user id is invalid.");
        return await db.PremiumMemberships.AnyAsync(p => p.UserId == userId && p.ExpiresAt > DateTime.UtcNow);
    }

    
    [HttpGet("/v1/users/{userId:long}/subscriptions")]
    public async Task<object> Subscription(long userId)
    {
        var me = HttpContext.RequireUser();
        if (me.Id != userId) throw ApiException.Forbidden(0, "You can only view your own membership.");
        var m = await db.PremiumMemberships.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == userId);
        var now = DateTime.UtcNow;
        if (m is null || m.ExpiresAt <= now) return new { subscriptionProductModel = (object?)null };
        return new
        {
            subscriptionProductModel = new
            {
                premiumFeatureId = m.Tier, robuxStipendAmount = m.Tier, isLapsed = false, renewal = m.RenewalEnabled ? m.ExpiresAt : (DateTime?)null,
                expiration = m.ExpiresAt, created = m.StartedAt, currentPeriodStart = m.CurrentPeriodStart, renewalEnabled = m.RenewalEnabled,
            },
        };
    }

    
    [HttpPost("/v1/users/{userId:long}/subscriptions/cancel-renewal")]
    public async Task<object> CancelRenewal(long userId)
    {
        var me = HttpContext.RequireUser();
        if (me.Id != userId) throw ApiException.Forbidden(0, "You can only change your own membership.");
        var n = await db.PremiumMemberships.Where(p => p.UserId == userId && p.ExpiresAt > DateTime.UtcNow).ExecuteUpdateAsync(s => s.SetProperty(p => p.RenewalEnabled, false));
        if (n == 0) throw ApiException.BadRequest(1, "You do not have an active membership.");
        return new { renewalEnabled = false };
    }
}
