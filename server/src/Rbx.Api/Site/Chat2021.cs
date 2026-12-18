using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// The 2021 theme's chat: the old chat service's addresses, over the same conversations and the same rules.
public partial class ChatController
{
    const string Old = "/_h/chat/v2";

    [HttpGet(Old + "/metadata")]
    public object OldMetadata()
    {
        HttpContext.RequireUser();
        return new
        {
            isChatEnabledByPrivacySetting = 1, chatEnabled = true,
            // the script stops loading a conversation without the list of message kinds it may show
            validMessageTypesWhiteList = new[] { "PlainText", "Link", "EventBased" }, isRespectingMessageTypeEnabled = false, isInvalidMessageTypeFallbackEnabled = false,
            senderTypesForUnknownMessageTypeError = new[] { "User" }, isPlayTogetherForGameCardsEnabled = false, relativeValueToRecordUiPerformance = 0.0,
            isUsingCacheToLoadFriendsInfoEnabled = false, cachedDataFromLocalStorageExpirationMS = 30000, shouldRespectConversationHasUnreadMessageToMarkAsRead = true, isChatEnabled = true, languageForPrivacySettingUnavailable = "",
            maxConversationTitleLength = 150, numberOfMembersForPartyChrome = 6, partyChromeDisplayTimeStampInterval = 300000,
            signalRDisconnectionResponseInMilliseconds = 3000, typingInChatFromSenderThrottleMs = 5000, typingInChatForReceiverExpirationMs = 8000,
        };
    }

    [HttpGet(Old + "/get-user-conversations")]
    public async Task<object> OldUserConversations([FromQuery] int pageNumber = 1, [FromQuery] int pageSize = PageSize)
    {
        var me = HttpContext.RequireUser();
        pageSize = Math.Clamp(pageSize, 1, 50);
        if (pageNumber <= 1) await EnsureFriendConversations(me.Id);
        var ids = await db.ConversationParticipants.Where(p => p.UserId == me.Id)
            .Join(db.Conversations, p => p.ConversationId, x => x.Id, (p, x) => x)
            .OrderByDescending(x => x.UpdatedAt).ThenBy(x => x.Id).Skip((Math.Max(pageNumber, 1) - 1) * pageSize).Take(pageSize).Select(x => x.Id).ToListAsync();
        return await OldShape(me.Id, ids);
    }

    [HttpGet(Old + "/get-conversations")]
    public async Task<object> OldConversations([FromQuery] Guid[] conversationIds)
    {
        var me = HttpContext.RequireUser();
        var mine = await db.ConversationParticipants.Where(p => p.UserId == me.Id && conversationIds.Contains(p.ConversationId)).Select(p => p.ConversationId).ToListAsync();
        return await OldShape(me.Id, mine);
    }

    async Task<List<object>> OldShape(long me, List<Guid> ids)
    {
        var convs = await db.Conversations.AsNoTracking().Where(x => ids.Contains(x.Id)).ToListAsync();
        var parts = await db.ConversationParticipants.AsNoTracking().Where(p => ids.Contains(p.ConversationId)).ToListAsync();
        var userIds = parts.Select(p => p.UserId).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).Select(u => new { u.Id, u.Username, u.DisplayName }).ToDictionaryAsync(u => u.Id);
        var rows = new List<object>();
        foreach (var x in ids.Select(id => convs.FirstOrDefault(c => c.Id == id)).Where(c => c is not null).Select(c => c!))
        {
            var mine = parts.First(p => p.ConversationId == x.Id && p.UserId == me);
            var others = parts.Where(p => p.ConversationId == x.Id && p.UserId != me && users.ContainsKey(p.UserId)).Select(p => users[p.UserId]).ToList();
            var unread = await db.ChatMessages.AnyAsync(m => m.ConversationId == x.Id && m.SenderUserId != me && (mine.LastReadAt == null || m.CreatedAt > mine.LastReadAt));
            var title = x.Name ?? string.Join(", ", others.Select(u => u.DisplayName));
            rows.Add(new
            {
                id = x.Id, title, hasUnreadMessages = unread, lastUpdated = x.UpdatedAt, initiator = new { type = "User", targetId = x.CreatedBy },
                conversationType = x.Type == ConversationType.OneToOne ? "OneToOneConversation" : "MultiUserConversation",
                conversationTitle = new { titleForViewer = title, isDefaultTitle = x.Name is null },
                participants = parts.Where(p => p.ConversationId == x.Id && users.ContainsKey(p.UserId))
                    .Select(p => new { type = "User", targetId = p.UserId, name = users[p.UserId].Username, displayName = users[p.UserId].DisplayName }),
            });
        }
        return rows;
    }

    async Task<List<object>> OldPage(long me, Guid conversation, int take, Guid? before)
    {
        var lastRead = await db.ConversationParticipants.Where(p => p.ConversationId == conversation && p.UserId == me).Select(p => p.LastReadAt).SingleAsync();
        var q = db.ChatMessages.AsNoTracking().Where(m => m.ConversationId == conversation);
        if (before is { } b && await db.ChatMessages.Where(m => m.Id == b && m.ConversationId == conversation).Select(m => (DateTime?)m.CreatedAt).FirstOrDefaultAsync() is { } at)
            q = q.Where(m => m.CreatedAt < at);
        var page = await q.OrderByDescending(m => m.CreatedAt).Take(take).ToListAsync();
        return page.Select(m => OldMessage(m, m.SenderUserId == me || (lastRead != null && m.CreatedAt <= lastRead))).ToList();
    }

    static object OldMessage(ChatMessage m, bool read) => new
    {
        id = m.Id, content = m.Content, senderType = "User", senderTargetId = m.SenderUserId, sent = m.CreatedAt, read, messageType = "PlainText", decorators = Array.Empty<string>(),
    };

    [HttpGet(Old + "/multi-get-latest-messages")]
    public async Task<object> OldLatest([FromQuery] Guid[] conversationIds, [FromQuery] int pageSize = 1)
    {
        var me = HttpContext.RequireUser();
        var mine = await db.ConversationParticipants.Where(p => p.UserId == me.Id && conversationIds.Contains(p.ConversationId)).Select(p => p.ConversationId).Take(50).ToListAsync();
        var rows = new List<object>();
        foreach (var id in mine) rows.Add(new { conversationId = id, chatMessages = await OldPage(me.Id, id, Math.Clamp(pageSize, 1, 30), null) });
        return rows;
    }

    [HttpGet(Old + "/get-messages")]
    public async Task<object> OldMessages([FromQuery] Guid conversationId, [FromQuery] int pageSize = PageSize, [FromQuery] Guid? exclusiveStartMessageId = null)
    {
        var me = HttpContext.RequireUser();
        await RequireConversation(me.Id, conversationId);
        return await OldPage(me.Id, conversationId, Math.Clamp(pageSize, 1, 100), exclusiveStartMessageId);
    }

    public record OldSend(Guid ConversationId, string? Message);

    [HttpPost(Old + "/send-message")]
    public async Task<object> OldSendMessage(OldSend req)
    {
        var me = HttpContext.RequireUser();
        var conv = await RequireConversation(me.Id, req.ConversationId);
        var content = (req.Message ?? "").Trim();
        if (content.Length == 0 || content.Length > MaxMessageLength) return new { resultType = "TextTooLong", statusMessage = "The message is empty or too long." };
        if (conv.Type == ConversationType.OneToOne)
        {
            var other = await db.ConversationParticipants.Where(p => p.ConversationId == conv.Id && p.UserId != me.Id).Select(p => p.UserId).SingleAsync();
            if (!await AllFriends(me.Id, [other])) return new { resultType = "Error", statusMessage = "You can only chat with your friends." };
        }
        if (!await Unfiltered(conv, me.Id) && IsModerated(content)) return new { resultType = "Moderated", statusMessage = "Your message was moderated." };
        var m = new ChatMessage { ConversationId = conv.Id, SenderUserId = me.Id, Content = content };
        db.ChatMessages.Add(m);
        conv.UpdatedAt = m.CreatedAt;
        await db.ConversationParticipants.Where(p => p.ConversationId == conv.Id && p.UserId == me.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.LastReadAt, m.CreatedAt));
        await db.SaveChangesAsync();
        await realtime.ChannelEventAsync(await Members(conv.Id), "MessageCreated", conv.Id, me.Id);
        return new { resultType = "Success", messageId = m.Id, sent = m.CreatedAt, content };
    }

    public record OldRead(Guid ConversationId);

    [HttpPost(Old + "/mark-as-read")]
    public async Task<object> OldMarkRead(OldRead req)
    {
        var me = HttpContext.RequireUser();
        var now = DateTime.UtcNow;
        await db.ConversationParticipants.Where(p => p.UserId == me.Id && p.ConversationId == req.ConversationId).ExecuteUpdateAsync(s => s.SetProperty(p => p.LastReadAt, now));
        return new { resultType = "Success" };
    }

    [HttpPost(Old + "/mark-as-seen")]
    [HttpPost(Old + "/update-user-typing-status")]
    public object OldSeen() { HttpContext.RequireUser(); return new { resultType = "Success", statusMessage = "Success" }; }

    [HttpGet(Old + "/get-unread-conversation-count")]
    public async Task<object> OldUnread()
    {
        var me = HttpContext.RequireUser();
        var count = await db.ConversationParticipants.Where(p => p.UserId == me.Id
            && db.ChatMessages.Any(m => m.ConversationId == p.ConversationId && m.SenderUserId != me.Id && (p.LastReadAt == null || m.CreatedAt > p.LastReadAt))).CountAsync();
        return new { count };
    }
}
