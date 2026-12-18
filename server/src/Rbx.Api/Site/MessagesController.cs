using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;






[ApiController]
public class MessagesController(AppDb db, Rbx.Api.Notifications.NotificationService notes, Rbx.Api.Realtime.RealtimePublisher realtime) : ControllerBase
{
    public const int MaxPerHour = 30, MaxSubject = 256, MaxBody = 10000;

    public const string WelcomeSubject = "Welcome to Ryzon!";
    public const string WelcomeBody = "Hello, and welcome!\n\nBefore you start exploring, take a minute to review your account's security and privacy settings under Settings.\n\nHave fun, and be kind to everyone you meet.";

    
    public static void Send(AppDb db, long userId, string subject, string body) =>
        db.SystemMessages.Add(new SystemMessage { UserId = userId, Subject = subject, Body = body });

    internal static string Html(string body) => WebUtility.HtmlEncode(body).Replace("\r\n", "\n").Replace("\n", "<br />");

    static object Person(User? u) => u is null ? new { hasVerifiedBadge = true, id = 1L, name = "Ryzon", displayName = "Ryzon" }
        : new { hasVerifiedBadge = u.HasVerifiedBadge, id = u.Id, name = u.Username, displayName = u.DisplayName };

    async Task<List<object>> Shapes(List<SystemMessage> rows)
    {
        var ids = rows.Select(r => r.UserId).Concat(rows.Where(r => r.SenderId != null).Select(r => r.SenderId!.Value)).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id);
        return rows.Select(m => (object)new
        {
            id = m.Id,
            sender = Person(m.SenderId is { } s ? users.GetValueOrDefault(s) : null),
            recipient = Person(users.GetValueOrDefault(m.UserId)),
            subject = m.Subject, body = Html(m.Body), created = m.CreatedAt, updated = m.UpdatedAt,
            // The official Ryzon account (id 1, see Person(null)) always reads as the system sender, with no Report Abuse.
            isRead = m.IsRead, isSystemMessage = m.SenderId is null or 1, isReportAbuseDisplayed = m.SenderId is not (null or 1),
        }).ToList();
    }

    [HttpGet("/_h/privatemessages/v1/messages")]
    public async Task<object> List([FromQuery] string? messageTab, [FromQuery] int pageSize = 20, [FromQuery] int? pageNumber = null, [FromQuery] string? pageToken = null, [FromQuery] bool useCursor = false)
    {
        var uid = HttpContext.RequireUser().Id;
        pageSize = Math.Clamp(pageSize, 1, 100);
        var tab = (messageTab ?? "inbox").ToLowerInvariant();
        var q = db.SystemMessages.AsNoTracking();
        q = tab switch
        {
            "inbox" => q.Where(m => m.UserId == uid && !m.IsArchived),
            "archive" => q.Where(m => m.UserId == uid && m.IsArchived),
            "sent" => q.Where(m => m.SenderId == uid),
            _ => q.Where(m => false), 
        };
        var total = await q.CountAsync();
        var pages = (total + pageSize - 1) / pageSize;
        
        int page = useCursor ? (pageToken is { Length: > 1 } t && t[0] == 'p' && int.TryParse(t[1..], out var n) ? Math.Max(1, n) : 1) : (pageNumber ?? 0) + 1;
        var collection = await Shapes(await q.OrderByDescending(m => m.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync());
        if (!useCursor) return new { collection, totalCollectionSize = total, totalPages = pages, pageNumber = page - 1 };
        return new
        {
            collection, totalCollectionSize = total, totalPages = pages, pageNumber = page,
            pageWindow = Enumerable.Range(1, Math.Max(pages, 1)).Select(p => new { pageNumber = p, pageToken = "p" + p }),
            firstPageToken = "p1", hasMore = page < pages, nextPageToken = page < pages ? "p" + (page + 1) : null, previousPageToken = page > 1 ? "p" + (page - 1) : null,
        };
    }

    [HttpGet("/_h/privatemessages/v1/messages/{id:long}")]
    public async Task<IActionResult> Get(long id)
    {
        var uid = HttpContext.RequireUser().Id;
        var m = await db.SystemMessages.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && (x.UserId == uid || x.SenderId == uid));
        if (m is null) return BadRequest(new { errors = new[] { new { code = 1, message = "The message is invalid." } } });
        return Ok((await Shapes([m]))[0]);
    }

    
    
    public static async Task<bool> CanMessage(AppDb db, long sender, long recipient)
    {
        if (sender == recipient) return false;
        var to = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == recipient);
        if (to is null || await BlocksController.Either(db, sender, recipient)) return false;
        return await Privacy.Allows(db, sender, recipient, Privacy.Setting(to, "privateMessagePrivacy"));
    }

    [HttpGet("/_h/privatemessages/v1/messages/{id:long}/can-message")]
    public async Task<object> CanMessageUser(long id) => new { canMessage = await CanMessage(db, HttpContext.RequireUser().Id, id) };

    [HttpGet("/_h/privatemessages/v1/messages/unread/count")]
    public async Task<object> Unread()
    {
        var uid = HttpContext.RequireUser().Id;
        return new { count = await db.SystemMessages.CountAsync(m => m.UserId == uid && !m.IsRead && !m.IsArchived) };
    }

    [HttpPost("/_h/privatemessages/v1/messages/mark-read")] public Task<object> MarkRead([FromBody] JsonElement b) => Batch(b, m => m.IsRead = true);
    [HttpPost("/_h/privatemessages/v1/messages/mark-unread")] public Task<object> MarkUnread([FromBody] JsonElement b) => Batch(b, m => m.IsRead = false);
    [HttpPost("/_h/privatemessages/v1/messages/archive")] public Task<object> Archive([FromBody] JsonElement b) => Batch(b, m => { m.IsArchived = true; m.IsRead = true; });
    [HttpPost("/_h/privatemessages/v1/messages/unarchive")] public Task<object> Unarchive([FromBody] JsonElement b) => Batch(b, m => m.IsArchived = false);

    
    async Task<object> Batch(JsonElement body, Action<SystemMessage> apply)
    {
        var uid = HttpContext.RequireUser().Id;
        var ids = body.ValueKind == JsonValueKind.Object && body.TryGetProperty("messageIds", out var a) && a.ValueKind == JsonValueKind.Array
            ? a.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Number ? x.GetInt64() : long.TryParse(x.GetString(), out var v) ? v : 0).Distinct().Take(100).ToList() : [];
        if (ids.Count == 0) throw ApiException.BadRequest(5, "No messages specified.");
        var rows = await db.SystemMessages.Where(m => m.UserId == uid && ids.Contains(m.Id)).ToListAsync();
        foreach (var m in rows) { apply(m); m.UpdatedAt = DateTime.UtcNow; }
        await db.SaveChangesAsync();
        var found = rows.Select(r => r.Id).ToHashSet();
        return new { failedMessages = ids.Where(i => !found.Contains(i)).Select(i => new { messageId = i, errorMessage = "The message is invalid." }) };
    }

    public record SendRequest(long? RecipientId, string? Subject, string? Body, long? ReplyMessageId = null, bool IncludePreviousMessage = false);

    
    
    [HttpPost("/_h/privatemessages/v1/messages/send")]
    public async Task<object> SendMessage(SendRequest req)
    {
        var me = HttpContext.RequireUser();
        object No(string why) => new { success = false, shortMessage = why, message = why };
        var subject = (req.Subject ?? "").Trim(); var body = (req.Body ?? "").Trim();
        
        var previous = req.ReplyMessageId is { } r ? await db.SystemMessages.AsNoTracking().FirstOrDefaultAsync(m => m.Id == r && m.UserId == me.Id && m.SenderId != null) : null;
        if (req.ReplyMessageId is > 0 && previous is null) return No("The message you are replying to is not available.");
        if (previous is not null && subject.Length == 0) subject = previous.Subject.StartsWith("RE: ") ? previous.Subject : "RE: " + previous.Subject;
        var recipient = previous?.SenderId ?? req.RecipientId ?? 0;
        if (subject.Length is 0 or > MaxSubject) return No($"The subject needs 1 to {MaxSubject} characters.");
        if (body.Length is 0 or > MaxBody) return No($"The message needs 1 to {MaxBody} characters.");
        if (!await CanMessage(db, me.Id, recipient)) return No("This user does not accept messages from you.");
        var hourAgo = DateTime.UtcNow.AddHours(-1);
        if (await db.SystemMessages.CountAsync(m => m.SenderId == me.Id && m.CreatedAt > hourAgo) >= MaxPerHour) return No("You are sending messages too quickly. Try again later.");
        if (req.IncludePreviousMessage && previous is not null)
        {
            var quoted = body + "\n\n-------------------\n" + previous.Body;
            body = quoted.Length <= MaxBody * 2 ? quoted : quoted[..(MaxBody * 2)];
        }
        var sent = new SystemMessage { UserId = recipient, SenderId = me.Id, Subject = subject, Body = body };
        db.SystemMessages.Add(sent);
        await db.SaveChangesAsync();
        notes.Add(recipient, NotificationCategory.PrivateMessageReceived, me.Id, amount: sent.Id, detail: body[..Math.Min(body.Length, 160)]);                                                     
        await db.SaveChangesAsync();
        await realtime.PublishAsync([recipient], "PrivateMessages", _ => new Dictionary<string, object?> { ["Type"] = "NewMessage" });
        return new { success = true, shortMessage = "Success", message = "Successfully sent message." };
    }

    [HttpGet("/_h/privatemessages/v1/announcements")]
    public object Announcements() => new { collection = Array.Empty<object>(), totalCollectionSize = 0 };
}
