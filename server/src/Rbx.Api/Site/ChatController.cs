using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;







[ApiController]
public partial class ChatController(AppDb db, PlatformConfig config, Rbx.Api.Realtime.RealtimePublisher realtime) : ControllerBase
{
    const string Base = "/_h/apis/platform-chat-api/v1";
    public const int MaxMessageLength = 500, MaxGroupSize = 10, PageSize = 30;

    static object Error(string message) => new { errors = new[] { new { code = 0, message } } };

    
    [HttpGet(Base + "/metadata")]
    public object Metadata()
    {
        HttpContext.RequireUser();
        return new
        {
            isChatEnabledByPrivacySetting = "enabled", isGroupChatEnabledByPrivacySetting = "enabled", isChatEnabledByGlobalRules = "enabled",
            isChatEnabled = true, isChatUserMessagesEnabled = true, isChatVisible = true,
            isWebChatSettingsMigrationEnabled = true, isWebChatRegionalityEnabled = false,
            languageForPrivacySettingUnavailable = "", playTogetherGameCardsEnabled = false,
            maxConversationTitleLength = 150, numberOfMembersForPartyChrome = 6, partyChromeDisplayTimeStampInterval = 300000,
            signalRDisconnectionResponseInMilliseconds = 3000, typingInChatFromSenderThrottleMs = 5000, typingInChatForReceiverExpirationMs = 8000,
        };
    }

    
    [HttpGet("/_h/apis/platform-chat-api/v2/chat-settings")]
    public object ChatSettings() { HttpContext.RequireUser(); return new { chatEnabled = true }; }

    [HttpGet(Base + "/get-conversation-metadata")]
    public async Task<object> ConversationMetadata()
    {
        var me = HttpContext.RequireUser();
        return new { global_unread_message_count = await UnreadMessages(me.Id).CountAsync() };
    }

    IQueryable<ChatMessage> UnreadMessages(long me) =>
        from p in db.ConversationParticipants
        where p.UserId == me
        join m in db.ChatMessages on p.ConversationId equals m.ConversationId
        where m.SenderUserId != me && (p.LastReadAt == null || m.CreatedAt > p.LastReadAt)
        select m;

    
    [HttpGet(Base + "/get-user-conversations")]
    public async Task<object> UserConversations([FromQuery] string? cursor = null, [FromQuery] int pageSize = PageSize)
    {
        var me = HttpContext.RequireUser();
        pageSize = Math.Clamp(pageSize, 1, 100);
        var offset = int.TryParse(cursor, out var c) && c > 0 ? c : 0;
        if (offset == 0) await EnsureFriendConversations(me.Id);
        var ids = await db.ConversationParticipants.Where(p => p.UserId == me.Id)
            .Join(db.Conversations, p => p.ConversationId, x => x.Id, (p, x) => x)
            .OrderByDescending(x => x.UpdatedAt).ThenBy(x => x.Id).Skip(offset).Take(pageSize + 1).Select(x => x.Id).ToListAsync();
        var more = ids.Count > pageSize;
        return new { conversations = await Shape(me.Id, ids.Take(pageSize).ToList(), withMessages: false), next_cursor = more ? (offset + pageSize).ToString() : null };
    }

                                                                                                                                                            
    // Users whose friends all have a conversation already, so the chat's first page skips the check (two queries on every
    // page load). A new friendship clears the user from it (FriendsController).
    static readonly System.Collections.Concurrent.ConcurrentDictionary<long, DateTime> Ensured = new();
    public static void FriendsChanged(long userId) => Ensured.TryRemove(userId, out _);

    async Task EnsureFriendConversations(long me)
    {
        if (Ensured.TryGetValue(me, out var until) && until > DateTime.UtcNow) return;
        await EnsureFriendConversationsNow(me);
        if (Ensured.Count > 50_000) Ensured.Clear();
        Ensured[me] = DateTime.UtcNow.AddMinutes(10);
    }

    async Task EnsureFriendConversationsNow(long me)
    {
        var friends = await db.Friendships.Where(f => f.UserA == me).Select(f => new { Id = f.UserB, f.CreatedAt })
            .Union(db.Friendships.Where(f => f.UserB == me).Select(f => new { Id = f.UserA, f.CreatedAt })).ToListAsync();
        if (friends.Count == 0) return;
        var keys = friends.ToDictionary(f => Key(me, f.Id), f => f);
        var have = await db.Conversations.Where(x => x.OneToOneKey != null && keys.Keys.Contains(x.OneToOneKey)).Select(x => x.OneToOneKey!).ToListAsync();
        var missing = keys.Where(k => !have.Contains(k.Key)).Take(200).ToList();
        if (missing.Count == 0) return;
        foreach (var (key, f) in missing)
        {
            var conv = new Conversation { Type = ConversationType.OneToOne, CreatedBy = me, OneToOneKey = key, CreatedAt = f.CreatedAt, UpdatedAt = f.CreatedAt };
            db.Conversations.Add(conv);
            db.ConversationParticipants.Add(new ConversationParticipant { ConversationId = conv.Id, UserId = me });
            db.ConversationParticipants.Add(new ConversationParticipant { ConversationId = conv.Id, UserId = f.Id });
        }
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { db.ChangeTracker.Clear(); }
    }

    [HttpPost(Base + "/get-conversations")]
    public async Task<object> GetConversations()
    {
        var me = HttpContext.RequireUser();
        using var doc = await JsonDocument.ParseAsync(Request.Body);
        var ids = Guids(doc.RootElement, "ids");
        var mine = await db.ConversationParticipants.Where(p => p.UserId == me.Id && ids.Contains(p.ConversationId)).Select(p => p.ConversationId).ToListAsync();
        return new { conversations = await Shape(me.Id, mine, withMessages: true) };
    }

    [HttpPost(Base + "/create-conversations")]
    public async Task<IActionResult> Create()
    {
        var me = HttpContext.RequireUser();
        using var doc = await JsonDocument.ParseAsync(Request.Body);
        if (!doc.RootElement.TryGetProperty("conversations", out var list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() != 1)
            return BadRequest(Error("Exactly one conversation must be requested."));
        var req = list[0];
        var type = req.TryGetProperty("type", out var t) ? t.GetString() : null;
        var others = Longs(req, "participant_user_ids").Where(x => x != me.Id).Distinct().ToList();
        if (others.Count == 0) return BadRequest(Error("No participants."));
        if (!await AllFriends(me.Id, others)) return StatusCode(403, Error("You can only chat with your friends."));

        Conversation conv;
        if (type == "one_to_one")
        {
            if (others.Count != 1) return BadRequest(Error("A one-to-one conversation has exactly one other participant."));
            var key = Key(me.Id, others[0]);
            var existing = await db.Conversations.FirstOrDefaultAsync(x => x.OneToOneKey == key);
            if (existing is not null) return Ok(new { conversations = await Shape(me.Id, [existing.Id], withMessages: false) });
            conv = new Conversation { Type = ConversationType.OneToOne, CreatedBy = me.Id, OneToOneKey = key };
        }
        else if (type == "group")
        {
            if (others.Count + 1 > MaxGroupSize) return BadRequest(Error($"A group can have at most {MaxGroupSize} members."));
            var name = req.TryGetProperty("name", out var n) ? n.GetString()?.Trim() : null;
            if (name is { Length: > 150 }) return BadRequest(Error("The conversation title is too long."));
            if (name is not null && IsModerated(name)) return Ok(new { conversations = Array.Empty<object>(), status = "moderated" });
            conv = new Conversation { Type = ConversationType.Group, CreatedBy = me.Id, Name = string.IsNullOrEmpty(name) ? null : name };
        }
        else return BadRequest(Error("Unknown conversation type."));

        db.Conversations.Add(conv);
        db.ConversationParticipants.AddRange(others.Append(me.Id).Select(u => new ConversationParticipant { ConversationId = conv.Id, UserId = u }));
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) when (conv.OneToOneKey is not null)
        {   
            db.ChangeTracker.Clear();
            conv = await db.Conversations.SingleAsync(x => x.OneToOneKey == conv.OneToOneKey);
        }
        await realtime.ChannelEventAsync(others, "ChannelCreated", conv.Id, me.Id);
        return Ok(new { conversations = await Shape(me.Id, [conv.Id], withMessages: false) });
    }

    [HttpPost(Base + "/update-conversations")]
    public async Task<IActionResult> Rename()
    {
        var me = HttpContext.RequireUser();
        using var doc = await JsonDocument.ParseAsync(Request.Body);
        var req = doc.RootElement.GetProperty("conversations")[0];
        var id = Guid.Parse(req.GetProperty("id").GetString()!);
        var name = req.TryGetProperty("name", out var n) ? n.GetString()?.Trim() ?? "" : "";
        var conv = await RequireConversation(me.Id, id);
        if (conv.Type != ConversationType.Group) return BadRequest(Error("Only group conversations can be renamed."));
        if (name.Length > 150) return BadRequest(Error("The conversation title is too long."));
        if (IsModerated(name)) return Ok(new { conversations = new[] { new { id, status = "moderated" } } });
        conv.Name = name.Length == 0 ? null : name; conv.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await realtime.ChannelEventAsync((await Members(id)).Where(u => u != me.Id), "ChannelUpdated", id, me.Id);
        return Ok(new { conversations = new[] { new { id, name = conv.Name, status = "success" } } });
    }

    [HttpPost(Base + "/add-users")]
    public async Task<IActionResult> AddUsers()
    {
        var me = HttpContext.RequireUser();
        using var doc = await JsonDocument.ParseAsync(Request.Body);
        var conv = await RequireConversation(me.Id, Guid.Parse(doc.RootElement.GetProperty("conversation_id").GetString()!));
        if (conv.Type != ConversationType.Group) return BadRequest(Error("Users can only be added to group conversations."));
        var current = await db.ConversationParticipants.Where(p => p.ConversationId == conv.Id).Select(p => p.UserId).ToListAsync();
        var add = Longs(doc.RootElement, "user_ids").Except(current).Distinct().ToList();
        if (!await AllFriends(me.Id, add)) return StatusCode(403, Error("You can only add your friends."));
        if (current.Count + add.Count > MaxGroupSize) return BadRequest(Error($"A group can have at most {MaxGroupSize} members."));
        db.ConversationParticipants.AddRange(add.Select(u => new ConversationParticipant { ConversationId = conv.Id, UserId = u }));
        conv.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await realtime.ChannelEventAsync(current.Where(u => u != me.Id), "ParticipantsAdded", conv.Id, me.Id);
        await realtime.ChannelEventAsync(add, "AddedToChannel", conv.Id, me.Id);
        return Ok(new { conversation_id = conv.Id, status = "success" });
    }

    
    [HttpPost(Base + "/remove-users")]
    public async Task<IActionResult> RemoveUsers()
    {
        var me = HttpContext.RequireUser();
        using var doc = await JsonDocument.ParseAsync(Request.Body);
        var conv = await RequireConversation(me.Id, Guid.Parse(doc.RootElement.GetProperty("conversation_id").GetString()!));
        if (conv.Type != ConversationType.Group) return BadRequest(Error("Users can only be removed from group conversations."));
        var remove = Longs(doc.RootElement, "user_ids");
        if (remove.Any(u => u != me.Id) && conv.CreatedBy != me.Id) return StatusCode(403, Error("Only the conversation creator can remove other members."));
        var removed = (await Members(conv.Id)).Where(remove.Contains).ToList();
        await db.ConversationParticipants.Where(p => p.ConversationId == conv.Id && remove.Contains(p.UserId)).ExecuteDeleteAsync();
        await realtime.ChannelEventAsync(removed, "RemovedFromChannel", conv.Id, me.Id);
        await realtime.ChannelEventAsync(await Members(conv.Id), "ParticipantsRemoved", conv.Id, me.Id);
        return Ok(new { conversation_id = conv.Id, status = "success" });
    }

    [HttpPost(Base + "/mark-conversations")]
    public async Task<object> MarkRead()
    {
        var me = HttpContext.RequireUser();
        using var doc = await JsonDocument.ParseAsync(Request.Body);
        var ids = Guids(doc.RootElement, "conversation_ids");
        var now = DateTime.UtcNow;
        await db.ConversationParticipants.Where(p => p.UserId == me.Id && ids.Contains(p.ConversationId))
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.LastReadAt, now));
        return new { };
    }

    
    [HttpGet(Base + "/get-conversation-messages")]
    public async Task<object> Messages([FromQuery(Name = "conversation_id")] Guid conversationId, [FromQuery] string? cursor = null, [FromQuery(Name = "page_size")] int pageSize = PageSize)
    {
        var me = HttpContext.RequireUser();
        await RequireConversation(me.Id, conversationId);
        var lastRead = await db.ConversationParticipants.Where(p => p.ConversationId == conversationId && p.UserId == me.Id).Select(p => p.LastReadAt).SingleAsync();
        pageSize = Math.Clamp(pageSize, 1, 100);
        var offset = int.TryParse(cursor, out var c) && c > 0 ? c : 0;
        var page = await db.ChatMessages.AsNoTracking().Where(m => m.ConversationId == conversationId)
            .OrderByDescending(m => m.CreatedAt).ThenByDescending(m => m.Id).Skip(offset).Take(pageSize + 1).ToListAsync();
        var more = page.Count > pageSize;
        var conv = await db.Conversations.AsNoTracking().SingleAsync(x => x.Id == conversationId);
        var unfiltered = await Unfiltered(conv, me.Id); var mode = unfiltered ? "trusted_comms" : "moderated";
        var notices = new List<object>();
        if (!more && conv.Type == ConversationType.OneToOne)
        {
            var other = await db.ConversationParticipants.Where(p => p.ConversationId == conversationId && p.UserId != me.Id).Select(p => p.UserId).FirstAsync();
            var name = await db.Users.Where(u => u.Id == other).Select(u => u.DisplayName).FirstAsync();
            notices.Add(SystemMsg(conversationId, $"If {name} is someone you know and trust, add them as a Trusted Friend to begin chatting.", conv.CreatedAt, mode, false));
            if (unfiltered) notices.Add(SystemMsg(conversationId, Unlocked, await db.TrustedFriends.Where(t => t.Accepted && ((t.UserId == me.Id && t.FriendId == other) || (t.UserId == other && t.FriendId == me.Id))).Select(t => t.CreatedAt).FirstAsync(), mode, true));
        }
        return new { messages = page.Take(pageSize).Select(m => Msg(m, me.Id, lastRead, mode: mode)).Concat(notices), next_cursor = more ? (offset + pageSize).ToString() : null };
    }

    [HttpPost(Base + "/send-messages")]
    public async Task<IActionResult> Send()
    {
        var me = HttpContext.RequireUser();
        using var doc = await JsonDocument.ParseAsync(Request.Body);
        var id = Guid.Parse(doc.RootElement.GetProperty("conversation_id").GetString()!);
        var conv = await RequireConversation(me.Id, id);
        var content = doc.RootElement.GetProperty("messages")[0].GetProperty("content").GetString()?.Trim() ?? "";
        if (content.Length == 0) return BadRequest(Error("Message is empty."));
        if (content.Length > MaxMessageLength) return BadRequest(Error("TextTooLong"));
        if (conv.Type == ConversationType.OneToOne)
        {   
            var other = await db.ConversationParticipants.Where(p => p.ConversationId == id && p.UserId != me.Id).Select(p => p.UserId).SingleAsync();
            if (!await AllFriends(me.Id, [other])) return StatusCode(403, Error("You can only chat with your friends."));
        }
        var unfilteredChat = await Unfiltered(conv, me.Id);
        if (!unfilteredChat && ChatFilter.Apply(content, config.ChatBlockedTerms) != content)
            return Ok(new { messages = new[] { new { status = "moderated", moderation_type = "moderated", content = "" } } });

        var m = new ChatMessage { ConversationId = id, SenderUserId = me.Id, Content = content };
        db.ChatMessages.Add(m);
        conv.UpdatedAt = m.CreatedAt;
        await db.ConversationParticipants.Where(p => p.ConversationId == id && p.UserId == me.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.LastReadAt, m.CreatedAt)); 
        await db.SaveChangesAsync();
        await realtime.ChannelEventAsync(await Members(id), "MessageCreated", id, me.Id);
        return Ok(new { messages = new[] { Msg(m, me.Id, m.CreatedAt, "success", unfilteredChat ? "trusted_comms" : "moderated") } });
    }

    [HttpPost(Base + "/update-typing-status")]
    public async Task<object> Typing()
    {
        var me = HttpContext.RequireUser();
        using var doc = await JsonDocument.ParseAsync(Request.Body);
        var id = Guid.Parse(doc.RootElement.GetProperty("conversation_id").GetString()!);
        await RequireConversation(me.Id, id);
        await realtime.ChannelEventAsync((await Members(id)).Where(u => u != me.Id), "ParticipantTyping", id, me.Id);
        return new { status = "success" };
    }

    [HttpPost(Base + "/get-conversations-participants-metadata")]
    public object ParticipantsMetadata() { HttpContext.RequireUser(); return new { conversation_participants_metadata = new { } }; }

    [HttpPost(Base + "/get-chat-moderation-statuses")]
    public object ModerationStatuses() { HttpContext.RequireUser(); return new { }; }

    [HttpPost("/_h/apis/platform-chat-api/v2/get-modal-sequence")]
    
    
    public object ModalSequence() { HttpContext.RequireUser(); return new { modal_layout = new { } }; }

    [HttpPost("/_h/apis/platform-chat-api/v1/record-modal-sequence-response")]
    public object ModalSeen() { HttpContext.RequireUser(); return new { }; }

    
    Task<List<long>> Members(Guid id) => db.ConversationParticipants.Where(p => p.ConversationId == id).Select(p => p.UserId).ToListAsync();

    bool IsModerated(string text) => ChatFilter.Apply(text, config.ChatBlockedTerms) != text;

    static string Key(long a, long b) => a < b ? $"{a}:{b}" : $"{b}:{a}";

    async Task<bool> AllFriends(long me, IReadOnlyCollection<long> others)
    {
        if (others.Count == 0) return true;
        var friends = await db.Friendships.Where(f => (f.UserA == me && others.Contains(f.UserB)) || (f.UserB == me && others.Contains(f.UserA))).CountAsync();
        return friends == others.Count;
    }

    async Task<Conversation> RequireConversation(long me, Guid id)
    {
        var conv = await db.Conversations.FirstOrDefaultAsync(x => x.Id == id && db.ConversationParticipants.Any(p => p.ConversationId == id && p.UserId == me));
        return conv ?? throw ApiException.NotFound("Conversation not found.");
    }

    
    static object Msg(ChatMessage m, long viewer, DateTime? lastRead, string? status = null, string mode = "moderated") => new
    {
        id = m.Id, content = m.Content, sender_user_id = m.SenderUserId, created_at = m.CreatedAt, type = "user",
        moderation_type = mode, replies_to = (object?)null, is_deleted = false, is_previewable = true, is_badgeable = true, visibility = "visible",
        read = m.SenderUserId == viewer || (lastRead is not null && m.CreatedAt <= lastRead), status,
    };

    const string Unlocked = "You unlocked chat without filters and Party voice! Community standards apply";

                                                                                                                                   
    static object SystemMsg(Guid conv, string text, DateTime at, string mode, bool visible) => new
    {
        id = Guid.NewGuid(), content = text, sender_user_id = (long?)null, created_at = at, type = "system",
        moderation_type = mode, replies_to = (object?)null, is_deleted = false, is_previewable = false, is_badgeable = false,
        visibility = visible ? "visible" : "invalid", read = true, status = (string?)null,
    };

                                                                                                                          
    async Task<bool> Unfiltered(Conversation conv, long me)
    {
        if (conv.Type != ConversationType.OneToOne) return false;
        var other = await db.ConversationParticipants.Where(p => p.ConversationId == conv.Id && p.UserId != me).Select(p => p.UserId).FirstOrDefaultAsync();
        return other != 0 && await Trust.Are(db, me, other);
    }

    async Task<List<object>> Shape(long me, IReadOnlyCollection<Guid> ids, bool withMessages)
    {
        if (ids.Count == 0) return [];
        var convs = await db.Conversations.AsNoTracking().Where(x => ids.Contains(x.Id)).ToListAsync();
        var parts = await db.ConversationParticipants.AsNoTracking().Where(p => ids.Contains(p.ConversationId)).ToListAsync();
        var userIds = parts.Select(p => p.UserId).Distinct().ToList();
        var oneToOne = convs.Where(x => x.Type == ConversationType.OneToOne).Select(x => x.Id).ToHashSet();
        var trustedConvs = new Dictionary<Guid, DateTime>();
        var otherOf = parts.Where(p => oneToOne.Contains(p.ConversationId) && p.UserId != me)
            .GroupBy(p => p.ConversationId).ToDictionary(g => g.Key, g => g.First().UserId);
        if (otherOf.Count > 0)
        {
            var others = otherOf.Values.Distinct().ToList();
            var trusts = await db.TrustedFriends.AsNoTracking()
                .Where(t => t.Accepted && ((t.UserId == me && others.Contains(t.FriendId)) || (t.FriendId == me && others.Contains(t.UserId))))
                .Select(t => new { Other = t.UserId == me ? t.FriendId : t.UserId, t.CreatedAt }).ToListAsync();
            var since = trusts.GroupBy(t => t.Other).ToDictionary(g => g.Key, g => g.Min(t => t.CreatedAt));
            foreach (var (conv, o) in otherOf)
                if (since.TryGetValue(o, out var at)) trustedConvs[conv] = at;
        }
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.Username, u.DisplayName, u.HasVerifiedBadge }).ToDictionaryAsync(u => u.Id);
        var lastRead = parts.Where(p => p.UserId == me).ToDictionary(p => p.ConversationId, p => p.LastReadAt);
        var unread = (await db.ChatMessages.Where(m => ids.Contains(m.ConversationId) && m.SenderUserId != me
                && !db.ConversationParticipants.Any(p => p.ConversationId == m.ConversationId && p.UserId == me && p.LastReadAt != null && m.CreatedAt <= p.LastReadAt))
            .GroupBy(m => m.ConversationId).Select(g => new { g.Key, Count = g.Count() }).ToListAsync())
            .ToDictionary(x => x.Key, x => x.Count);
        var latest = withMessages ? new Dictionary<Guid, List<ChatMessage>>() : null;
        // The newest messages of each conversation, read through the (ConversationId, CreatedAt) index in one query.
        var idArray = ids.ToArray();
        var newest = await db.ChatMessages.FromSqlInterpolated($@"SELECT m.* FROM unnest({idArray}) AS c(id)
                CROSS JOIN LATERAL (SELECT * FROM chat_messages WHERE ""ConversationId"" = c.id ORDER BY ""CreatedAt"" DESC LIMIT {(withMessages ? PageSize : 1)}) m")
            .AsNoTracking().ToListAsync();
        var byConv = newest.GroupBy(m => m.ConversationId).ToDictionary(g => g.Key, g => g.OrderByDescending(m => m.CreatedAt).ToList());
        var previews = byConv.ToDictionary(kv => kv.Key, kv => kv.Value[0]);
        if (latest is not null)
            foreach (var id in ids) latest[id] = byConv.GetValueOrDefault(id) ?? [];
        var order = ids.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i);

        return convs.OrderBy(x => order[x.Id]).Select(x =>
        {
            var members = parts.Where(p => p.ConversationId == x.Id).Select(p => p.UserId).ToList();
            var read = lastRead.GetValueOrDefault(x.Id);
            var preview = previews.GetValueOrDefault(x.Id);
            var name = x.Name ?? (x.Type == ConversationType.OneToOne
                ? members.Where(u => u != me).Select(u => users.TryGetValue(u, out var v) ? v.DisplayName : "").FirstOrDefault()
                : string.Join(", ", members.Where(u => u != me).Select(u => users.TryGetValue(u, out var v) ? v.DisplayName : "")));
            var mode = trustedConvs.ContainsKey(x.Id) ? "trusted_comms" : "moderated";
            var otherName = x.Type == ConversationType.OneToOne ? members.Where(u => u != me).Select(u => users.TryGetValue(u, out var v) ? v.DisplayName : "").FirstOrDefault() : null;
            var notices = new List<object>();
            if (x.Type == ConversationType.OneToOne && otherName is not null)
            {
                notices.Add(SystemMsg(x.Id, $"If {otherName} is someone you know and trust, add them as a Trusted Friend to begin chatting.", x.CreatedAt, mode, false));
                if (trustedConvs.TryGetValue(x.Id, out var at)) notices.Add(SystemMsg(x.Id, Unlocked, at, mode, true));
            }
            return (object)new
            {
                id = x.Id, type = x.Type == ConversationType.OneToOne ? "one_to_one" : "group", name, source = "channels", 
                created_by = x.CreatedBy, created_at = x.CreatedAt, updated_at = x.UpdatedAt,
                participant_user_ids = members,
                user_data = members.Where(users.ContainsKey).ToDictionary(u => u.ToString(), u => (object)new
                {
                    id = u, name = users[u].Username, display_name = users[u].DisplayName, combined_name = users[u].DisplayName,
                    has_verified_badge = users[u].HasVerifiedBadge,
                }),
                unread_message_count = unread.GetValueOrDefault(x.Id),
                preview_message = preview is null ? null : Msg(preview, me, read, mode: mode),
                messages = latest is null ? notices : latest[x.Id].Select(m => Msg(m, me, read, mode: mode)).Concat(notices).ToList(),
                user_pending_status = "not_pending", participant_pending_status = "not_pending", moderation_type = mode, osa_acknowledgement_status = "not_applicable",
            };
        }).ToList();
    }

    static List<Guid> Guids(JsonElement root, string prop) => root.TryGetProperty(prop, out var a) && a.ValueKind == JsonValueKind.Array
        ? a.EnumerateArray().Select(x => Guid.TryParse(x.GetString(), out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).Distinct().Take(100).ToList() : [];

    static List<long> Longs(JsonElement root, string prop) => JsonIds.Ids(root, prop, 100);
}
