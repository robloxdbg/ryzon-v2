using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Controllers;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

                                                                                                                                  
[ApiController]
public class GroupForumsController(AppDb db) : ControllerBase
{
    const string G = "/_h/groups/v1/groups/{id:long}/forums";
    const string Key = "_forums";

    public record CategoryBody(string? Name, bool? IsRestricted, string? ModerationType);
    public record OrderBody(string[]? CategoryIds);
    public record PostBody(string? Title, string? Content, string? Slate, JsonNode? SupportTicket, long[]? MediaAssetIds);
    public record CommentBody(string? Content, string? Slate, string? RepliesToPostCommentId, long[]? MediaAssetIds);
    public record FlagBody(bool? IsPinned, bool? IsLocked, bool? IsArchived, bool? IsRestricted, bool? IsRead, bool? IsSubscribed, string? Name);

    static JsonObject Root(Group g)
    {
        var state = JsonNode.Parse(g.ConfigurationJson)!.AsObject();
        return state[Key] as JsonObject ?? new JsonObject { ["categories"] = new JsonArray(), ["posts"] = new JsonArray() };
    }

    async Task<Group> Load(long id) => await db.Groups.AsNoTracking().FirstOrDefaultAsync(g => g.Id == id)
        ?? throw ApiException.BadRequest(1, "Group is invalid or does not exist.");

    async Task<T> Mutate<T>(long id, bool owner, Func<Group, JsonObject, long, T> edit)
    {
        var me = HttpContext.RequireUser();
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM groups WHERE \"Id\" = {id} FOR UPDATE");
        var g = await db.Groups.FirstOrDefaultAsync(x => x.Id == id) ?? throw ApiException.BadRequest(1, "Group is invalid or does not exist.");
        var member = await db.GroupMembers.AnyAsync(m => m.GroupId == id && m.UserId == me.Id);
        if (!member) throw ApiException.Forbidden(2, "You are not a member of this community.");
        if (owner && g.OwnerId != me.Id) throw ApiException.Forbidden(18, "You don't have permission to manage forums.");
        var state = JsonNode.Parse(g.ConfigurationJson)!.AsObject();
        var forums = state[Key] as JsonObject ?? new JsonObject();
        forums["categories"] ??= new JsonArray(); forums["posts"] ??= new JsonArray();
        state[Key] = forums;
        var result = edit(g, forums, me.Id);
        g.ConfigurationJson = state.ToJsonString();
        await db.SaveChangesAsync(); await tx.CommitAsync();
        return result;
    }

    static JsonObject? Cat(JsonObject f, string id) => ((JsonArray)f["categories"]!).OfType<JsonObject>().FirstOrDefault(c => c["id"]!.GetValue<string>() == id);
    static JsonObject? Post(JsonObject f, string cat, string id) => ((JsonArray)f["posts"]!).OfType<JsonObject>().FirstOrDefault(p => p["id"]!.GetValue<string>() == id && p["categoryId"]!.GetValue<string>() == cat);
    static JsonObject? Comment(JsonObject p, string id) => ((JsonArray)p["comments"]!).OfType<JsonObject>().FirstOrDefault(c => c["id"]!.GetValue<string>() == id);

    static string Short(string id) => id.Replace("-", "")[..10];

    static JsonObject CatDto(long gid, JsonObject c) => new()
    {
        ["id"] = c["id"]!.GetValue<string>(), ["shortId"] = Short(c["id"]!.GetValue<string>()), ["groupId"] = gid, ["name"] = c["name"]!.GetValue<string>(), ["isRestricted"] = c["isRestricted"]?.GetValue<bool>() ?? false,
        ["isArchived"] = c["isArchived"]?.GetValue<bool>() ?? false, ["moderationType"] = c["moderationType"]?.GetValue<string>() ?? "Standard",
        ["createdAt"] = c["createdAt"]!.GetValue<DateTime>(), ["createdBy"] = c["createdBy"]!.GetValue<long>(),
    };

    static string Plain(string? content, string? slate)
    {
        if (!string.IsNullOrEmpty(content)) return content!;
        try
        {
            var parts = new List<string>();
            void Walk(JsonNode? n) { if (n is JsonObject o) { if (o["text"] is JsonValue t) parts.Add(t.GetValue<string>()); if (o["children"] is JsonArray c) foreach (var x in c) Walk(x); } }
            Walk(JsonNode.Parse(slate ?? "")); return string.Join("", parts);
        }
        catch { return ""; }
    }

    // A community's posts all live in one column: one oversized entry slows every page of it down.
    internal static void CheckSize(params object?[] parts)
    {
        if (parts.Sum(p => p?.ToString()?.Length ?? 0) > 50_000) throw ApiException.BadRequest(3, "Content is too long.");
    }

    static JsonObject ContentOf(string? content, string? slate)
    {
        var o = new JsonObject { ["plainText"] = Plain(content, slate) };
        if (!string.IsNullOrEmpty(slate)) o["slate"] = slate;
        return o;
    }

    async Task<JsonObject> Creator(long gid, long uid)
    {
        var u = await db.Users.AsNoTracking().Where(x => x.Id == uid).Select(x => new { x.DisplayName, x.HasVerifiedBadge }).FirstOrDefaultAsync();
        var role = await db.GroupMembers.AsNoTracking().Where(m => m.GroupId == gid && m.UserId == uid).Select(m => m.Role.Name).FirstOrDefaultAsync();
        return new JsonObject { ["displayName"] = u?.DisplayName ?? "", ["hasVerifiedBadge"] = u?.HasVerifiedBadge ?? false, ["groupRoleName"] = role };
    }

    static JsonArray Reactions(JsonObject? react, long? me)
    {
        var list = new JsonArray();
        if (react is null) return list;
        foreach (var kv in react)
        {
            var users = (kv.Value as JsonArray)?.Select(x => x!.GetValue<long>()).ToList() ?? [];
            if (users.Count == 0 || !GroupsWebController.IsStockEmote(kv.Key)) continue;
            list.Add(new JsonObject { ["emoteId"] = kv.Key, ["reactionCount"] = users.Count, ["hasUserAppliedReaction"] = me is { } u && users.Contains(u), ["areReactionCountsVisible"] = true });
        }
        return list;
    }

    async Task<JsonObject> CommentDto(long gid, JsonObject post, JsonObject c, long? me) => new()
    {
        ["id"] = c["id"]!.GetValue<string>(), ["groupId"] = gid, ["categoryId"] = post["categoryId"]!.GetValue<string>(), ["postId"] = post["id"]!.GetValue<string>(),
        ["threadId"] = post["id"]!.GetValue<string>(), ["createdBy"] = c["createdBy"]!.GetValue<long>(), ["createdAt"] = c["createdAt"]!.GetValue<DateTime>(), ["updatedAt"] = (c["updatedAt"] ?? c["createdAt"])!.GetValue<DateTime>(),
        ["creatorInfo"] = await Creator(gid, c["createdBy"]!.GetValue<long>()), ["content"] = c["content"]!.DeepClone(), ["reactions"] = Reactions(c["reactions"] as JsonObject, me),
        ["repliesToPostCommentId"] = c["repliesToPostCommentId"]?.GetValue<string>(), ["isUnread"] = false, ["mediaAttachments"] = new JsonArray(),
        ["replyCount"] = ((JsonArray)post["comments"]!).OfType<JsonObject>().Count(x => x["repliesToPostCommentId"]?.GetValue<string>() == c["id"]!.GetValue<string>()),
    };

    async Task<JsonObject> PostDto(long gid, JsonObject p, long? me, bool count)
    {
        var comments = ((JsonArray)p["comments"]!).OfType<JsonObject>().ToList();
        var first = comments.FirstOrDefault(c => c["repliesToPostCommentId"] is null) ?? comments.FirstOrDefault();
        var d = new JsonObject
        {
            ["id"] = p["id"]!.GetValue<string>(), ["shortId"] = Short(p["id"]!.GetValue<string>()), ["groupId"] = gid, ["categoryId"] = p["categoryId"]!.GetValue<string>(), ["name"] = p["name"]!.GetValue<string>(),
            ["createdBy"] = p["createdBy"]!.GetValue<long>(), ["createdAt"] = p["createdAt"]!.GetValue<DateTime>(), ["updatedAt"] = p["updatedAt"]?.GetValue<DateTime>() ?? p["createdAt"]!.GetValue<DateTime>(),
            ["isPinned"] = p["isPinned"]?.GetValue<bool>() ?? false, ["isLocked"] = p["isLocked"]?.GetValue<bool>() ?? false, ["isUnread"] = false,
        };
        if (p["supportTicket"] is { } st) d["supportTicket"] = st.DeepClone();
        if (first is not null) d["firstComment"] = await CommentDto(gid, p, first, me);
        if (count) d["commentCount"] = Math.Max(0, comments.Count - 1);
        return d;
    }

                      
    [HttpGet(G)]
    public async Task<object> Categories(long id, [FromQuery] bool? archived)
    {
        var g = await Load(id);
        var cats = ((JsonArray)(Root(g)["categories"] ?? new JsonArray())).OfType<JsonObject>().Where(c => (c["isArchived"]?.GetValue<bool>() ?? false) == (archived ?? false)).Select(c => (JsonNode)CatDto(id, c)).ToList();
        return new { previousPageCursor = (string?)null, nextPageCursor = (string?)null, data = cats };
    }

    [HttpPost(G)]
    public async Task<object> CreateCategory(long id, [FromBody] CategoryBody b)
    {
        var name = (b.Name ?? "").Trim();
        if (name.Length is < 1 or > 50) throw ApiException.BadRequest(2, "Category name must be between 1 and 50 characters.");
        if (b.ModerationType?.Length > 50) throw ApiException.BadRequest(4, "Invalid moderation type.");
        return await Mutate(id, true, (g, f, me) =>
        {
            var arr = (JsonArray)f["categories"]!;
            if (arr.Count >= 20) throw ApiException.BadRequest(3, "Too many categories.");
            var c = new JsonObject { ["id"] = Guid.NewGuid().ToString(), ["name"] = name, ["isRestricted"] = b.IsRestricted ?? false, ["isArchived"] = false,
                ["moderationType"] = b.ModerationType ?? "Standard", ["createdAt"] = DateTime.UtcNow, ["createdBy"] = me };
            arr.Add(c); return (object)CatDto(id, c);
        });
    }

    [HttpGet(G + "/{catId}")]
    public async Task<object> GetCategory(long id, string catId)
    {
        var g = await Load(id);
        return CatDto(id, Cat(Root(g), catId) ?? throw ApiException.NotFound("Category not found."));
    }

    [HttpPatch(G + "/{catId}")]
    public async Task<object> RenameCategory(long id, string catId, [FromBody] FlagBody b)
    {
        var name = (b.Name ?? "").Trim();
        if (name.Length is < 1 or > 50) throw ApiException.BadRequest(2, "Category name must be between 1 and 50 characters.");
        return await Mutate(id, true, (g, f, me) => { Cat(f, catId)!["name"] = name; return (object)new { }; });
    }

    [HttpDelete(G + "/{catId}")]
    public async Task<object> DeleteCategory(long id, string catId) => await Mutate(id, true, (g, f, me) =>
    {
        var c = Cat(f, catId) ?? throw ApiException.NotFound("Category not found.");
        ((JsonArray)f["categories"]!).Remove(c);
        var posts = (JsonArray)f["posts"]!;
        foreach (var p in posts.OfType<JsonObject>().Where(p => p["categoryId"]!.GetValue<string>() == catId).ToList()) posts.Remove(p);
        return (object)new { };
    });

    [HttpPatch(G + "/{catId}/archive")]
    public async Task<object> Archive(long id, string catId, [FromBody] FlagBody b) => await Mutate(id, true, (g, f, me) => { (Cat(f, catId) ?? throw ApiException.NotFound("Category not found."))["isArchived"] = b.IsArchived ?? true; return (object)new { }; });

    [HttpPatch(G + "/{catId}/restrict")]
    public async Task<object> Restrict(long id, string catId, [FromBody] FlagBody b) => await Mutate(id, true, (g, f, me) => { (Cat(f, catId) ?? throw ApiException.NotFound("Category not found."))["isRestricted"] = b.IsRestricted ?? true; return (object)new { }; });

    [HttpPost(G + "/categories/order")]
    public async Task<object> Order(long id, [FromBody] OrderBody b) => await Mutate(id, true, (g, f, me) =>
    {
        var arr = (JsonArray)f["categories"]!;
        var sorted = arr.OfType<JsonObject>().OrderBy(c => Array.IndexOf(b.CategoryIds ?? [], c["id"]!.GetValue<string>()) is var i && i < 0 ? int.MaxValue : i).Select(c => (JsonNode)c.DeepClone()).ToList();
        arr.Clear(); foreach (var c in sorted) arr.Add(c);
        return (object)new { };
    });

                 
    [HttpGet(G + "/{catId}/posts")]
    public async Task<object> Posts(long id, string catId, [FromQuery] bool? includeCommentCount, [FromQuery] string? postIds, [FromQuery] int? limit, [FromQuery] string? cursor)
    {
        var g = await Load(id); var me = HttpContext.CurrentUserOrNull()?.Id;
        var all = ((JsonArray)(Root(g)["posts"] ?? new JsonArray())).OfType<JsonObject>().Where(p => p["categoryId"]!.GetValue<string>() == catId).ToList();
        all.Reverse();
        if (!string.IsNullOrEmpty(postIds)) { var ids = postIds.Split(',').ToHashSet(); all = all.Where(p => ids.Contains(p["id"]!.GetValue<string>()) || ids.Contains(Short(p["id"]!.GetValue<string>()))).ToList(); }
        var l = Math.Clamp(limit ?? 20, 1, 100); var offset = Cursor.Decode(cursor);
        var data = new List<JsonObject>();
        foreach (var p in all.Skip(offset).Take(l)) data.Add(await PostDto(id, p, me, includeCommentCount ?? false));
        return new { previousPageCursor = offset > 0 ? Cursor.Encode(Math.Max(0, offset - l)) : null, nextPageCursor = offset + l < all.Count ? Cursor.Encode(offset + l) : null, data };
    }

    [HttpGet(G + "/{catId}/posts/pinned")]
    public async Task<object> Pinned(long id, string catId, [FromQuery] bool? includeCommentCount)
    {
        var g = await Load(id); var me = HttpContext.CurrentUserOrNull()?.Id;
        var data = new List<JsonObject>();
        foreach (var p in ((JsonArray)(Root(g)["posts"] ?? new JsonArray())).OfType<JsonObject>().Where(p => p["categoryId"]!.GetValue<string>() == catId && (p["isPinned"]?.GetValue<bool>() ?? false)))
            data.Add(await PostDto(id, p, me, includeCommentCount ?? false));
        return new { previousPageCursor = (string?)null, nextPageCursor = (string?)null, data };
    }

    [HttpPost(G + "/{catId}/posts")]
    public async Task<object> CreatePost(long id, string catId, [FromBody] PostBody b)
    {
        var title = (b.Title ?? "").Trim();
        if (title.Length is < 1 or > 120) throw ApiException.BadRequest(2, "Title must be between 1 and 120 characters.");
        if (string.IsNullOrWhiteSpace(Plain(b.Content, b.Slate))) throw ApiException.BadRequest(3, "Content is required.");
        CheckSize(b.Content, b.Slate, b.SupportTicket);
        var p = await Mutate(id, false, (g, f, me) =>
        {
            var c = Cat(f, catId) ?? throw ApiException.NotFound("Category not found.");
            if (c["isArchived"]?.GetValue<bool>() == true) throw ApiException.BadRequest(4, "This category is archived.");
            if (c["isRestricted"]?.GetValue<bool>() == true && g.OwnerId != me) throw ApiException.Forbidden(5, "You don't have permission to post in this category.");
            var now = DateTime.UtcNow;
            var post = new JsonObject { ["id"] = Guid.NewGuid().ToString(), ["categoryId"] = catId, ["name"] = title, ["createdBy"] = me, ["createdAt"] = now, ["isPinned"] = false, ["isLocked"] = false,
                ["comments"] = new JsonArray { new JsonObject { ["id"] = Guid.NewGuid().ToString(), ["createdBy"] = me, ["createdAt"] = now, ["content"] = ContentOf(b.Content, b.Slate), ["reactions"] = new JsonObject() } } };
            if (b.SupportTicket is not null) post["supportTicket"] = b.SupportTicket.DeepClone();
            ((JsonArray)f["posts"]!).Add(post); return (JsonObject)post.DeepClone();
        });
        return await PostDto(id, p, HttpContext.CurrentUserOrNull()?.Id, true);
    }

    async Task<object> PostFlag(long id, string catId, string postId, Action<JsonObject, long, Group> edit) => await Mutate(id, false, (g, f, me) =>
    {
        var p = Post(f, catId, postId) ?? throw ApiException.NotFound("Post not found.");
        edit(p, me, g); return (object)new { };
    });

    [HttpPatch(G + "/{catId}/posts/{postId}/pin")]
    public async Task<object> Pin(long id, string catId, string postId, [FromBody] FlagBody b) => await PostFlag(id, catId, postId, (p, me, g) => { if (g.OwnerId != me) throw ApiException.Forbidden(5, "You don't have permission."); p["isPinned"] = b.IsPinned ?? true; });

    [HttpPatch(G + "/{catId}/posts/{postId}/lock")]
    public async Task<object> Lock(long id, string catId, string postId, [FromBody] FlagBody b) => await PostFlag(id, catId, postId, (p, me, g) => { if (g.OwnerId != me) throw ApiException.Forbidden(5, "You don't have permission."); p["isLocked"] = b.IsLocked ?? true; });

    [HttpDelete(G + "/{catId}/posts/{postId}")]
    public async Task<object> DeletePost(long id, string catId, string postId) => await Mutate(id, false, (g, f, me) =>
    {
        var p = Post(f, catId, postId) ?? throw ApiException.NotFound("Post not found.");
        if (g.OwnerId != me && p["createdBy"]!.GetValue<long>() != me) throw ApiException.Forbidden(5, "You don't have permission.");
        ((JsonArray)f["posts"]!).Remove(p); return (object)new { };
    });

    [HttpDelete(G + "/{catId}/posts")]
    public async Task<object> DeleteAllPostsForUser(long id, string catId, [FromQuery] long? userId) => await Mutate(id, true, (g, f, me) =>
    {
        var posts = (JsonArray)f["posts"]!;
        foreach (var p in posts.OfType<JsonObject>().Where(p => p["categoryId"]!.GetValue<string>() == catId && p["createdBy"]!.GetValue<long>() == userId).ToList()) posts.Remove(p);
        return (object)new { };
    });

                    
    [HttpGet(G + "/{catId}/posts/{postId}/comments")]
    public async Task<object> Comments(long id, string catId, string postId, [FromQuery] string? repliesToPostCommentId, [FromQuery] int? limit, [FromQuery] string? cursor, [FromQuery] string? sortOrder)
    {
        var g = await Load(id); var me = HttpContext.CurrentUserOrNull()?.Id;
        var post = Post(Root(g), catId, postId) ?? throw ApiException.NotFound("Post not found.");
        var all = ((JsonArray)post["comments"]!).OfType<JsonObject>().ToList();
        var first = all.FirstOrDefault(c => c["repliesToPostCommentId"] is null);
        all = all.Where(c => c != first && c["repliesToPostCommentId"]?.GetValue<string>() == (string.IsNullOrEmpty(repliesToPostCommentId) ? null : repliesToPostCommentId)).ToList();
        if (sortOrder == "Desc") all.Reverse();
        var l = Math.Clamp(limit ?? 20, 1, 100); var offset = Cursor.Decode(cursor);
        var data = new List<JsonObject>();
        foreach (var c in all.Skip(offset).Take(l)) data.Add(await CommentDto(id, post, c, me));
        return new { previousPageCursor = offset > 0 ? Cursor.Encode(Math.Max(0, offset - l)) : null, nextPageCursor = offset + l < all.Count ? Cursor.Encode(offset + l) : null, data };
    }

    [HttpPost(G + "/{catId}/posts/{postId}/comments")]
    public async Task<object> CreateComment(long id, string catId, string postId, [FromBody] CommentBody b)
    {
        if (string.IsNullOrWhiteSpace(Plain(b.Content, b.Slate))) throw ApiException.BadRequest(3, "Content is required.");
        CheckSize(b.Content, b.Slate, b.RepliesToPostCommentId);
        var (post, c) = await Mutate(id, false, (g, f, me) =>
        {
            var p = Post(f, catId, postId) ?? throw ApiException.NotFound("Post not found.");
            if (p["isLocked"]?.GetValue<bool>() == true && g.OwnerId != me) throw ApiException.Forbidden(6, "This post is locked.");
            var node = new JsonObject { ["id"] = Guid.NewGuid().ToString(), ["createdBy"] = me, ["createdAt"] = DateTime.UtcNow, ["content"] = ContentOf(b.Content, b.Slate), ["reactions"] = new JsonObject() };
            if (!string.IsNullOrEmpty(b.RepliesToPostCommentId)) node["repliesToPostCommentId"] = b.RepliesToPostCommentId;
            ((JsonArray)p["comments"]!).Add(node);
            p["updatedAt"] = DateTime.UtcNow;
            return ((JsonObject)p.DeepClone(), (JsonObject)node.DeepClone());
        });
        return await CommentDto(id, post, c, HttpContext.CurrentUserOrNull()?.Id);
    }

    [HttpPatch(G + "/{catId}/posts/{postId}/comments/{commentId}")]
    public async Task<object> EditComment(long id, string catId, string postId, string commentId, [FromBody] CommentBody b) => await Mutate(id, false, (g, f, me) =>
    {
        var p = Post(f, catId, postId) ?? throw ApiException.NotFound("Post not found.");
        var c = Comment(p, commentId) ?? throw ApiException.NotFound("Comment not found.");
        if (c["createdBy"]!.GetValue<long>() != me) throw ApiException.Forbidden(5, "You don't have permission.");
        CheckSize(b.Content, b.Slate);
        c["content"] = ContentOf(b.Content, b.Slate); c["updatedAt"] = DateTime.UtcNow; return (object)new { };
    });

    [HttpDelete(G + "/{catId}/posts/{postId}/comments/{commentId}")]
    public async Task<object> DeleteComment(long id, string catId, string postId, string commentId) => await Mutate(id, false, (g, f, me) =>
    {
        var p = Post(f, catId, postId) ?? throw ApiException.NotFound("Post not found.");
        var c = Comment(p, commentId) ?? throw ApiException.NotFound("Comment not found.");
        if (g.OwnerId != me && c["createdBy"]!.GetValue<long>() != me) throw ApiException.Forbidden(5, "You don't have permission.");
        var arr = (JsonArray)p["comments"]!;
        foreach (var r in arr.OfType<JsonObject>().Where(x => x["repliesToPostCommentId"]?.GetValue<string>() == commentId).ToList()) arr.Remove(r);
        arr.Remove(c); return (object)new { };
    });

    [HttpPost(G + "/{catId}/posts/{postId}/comments/{commentId}/hide")]
    [HttpPost(G + "/{catId}/posts/{postId}/comments/{commentId}/unhide")]
    [HttpPatch(G + "/{catId}/posts/{postId}/comments/{commentId}/read")]
    [HttpPatch(G + "/{catId}/posts/{postId}/notifications")]
    [HttpPatch(G + "/{catId}/posts/{postId}/comments/{commentId}/notifications")]
    public object Noop() => new { };

    [HttpGet(G + "/{catId}/posts/{postId}/notifications")]
    [HttpGet(G + "/{catId}/posts/{postId}/comments/{commentId}/notifications")]
    public object NotificationPreference() => new { isSubscribed = false };

    async Task React(long id, string? catId, string commentId, string emoteId, bool add, string postId)
    {
        if (add && !GroupsWebController.IsStockEmote(emoteId)) throw ApiException.BadRequest(4, "Invalid emote.");
        await Mutate(id, false, (g, f, me) =>
        {
            var post = ((JsonArray)f["posts"]!).OfType<JsonObject>().FirstOrDefault(p => p["id"]!.GetValue<string>() == postId && (catId is null || p["categoryId"]!.GetValue<string>() == catId))
                ?? throw ApiException.NotFound("Post not found.");
            var c = Comment(post, commentId) ?? throw ApiException.NotFound("Comment not found.");
            var react = c["reactions"] as JsonObject ?? new JsonObject(); c["reactions"] = react;
            var users = react[emoteId] as JsonArray ?? []; react[emoteId] = users;
            var present = users.Any(x => x!.GetValue<long>() == me);
            if (add && !present) users.Add(me);
            if (!add && present) foreach (var x in users.ToList()) if (x!.GetValue<long>() == me) users.Remove(x);
            return 0;
        });
    }

                                                                                                    
    [HttpPost(G + "/channels/{channelId}/comments/{commentId}/reactions/{emoteId}")]
    public async Task<object> AddReaction(long id, string channelId, string commentId, string emoteId, [FromQuery] string? categoryId, [FromQuery] string? postId) { await React(id, categoryId, commentId, emoteId, true, postId ?? channelId); return new { }; }

    [HttpDelete(G + "/channels/{channelId}/comments/{commentId}/reactions/{emoteId}")]
    public async Task<object> RemoveReaction(long id, string channelId, string commentId, string emoteId, [FromQuery] string? categoryId, [FromQuery] string? postId) { await React(id, categoryId, commentId, emoteId, false, postId ?? channelId); return new { }; }

                                             
    [HttpPost("/_h/groups/v1/groups/{id:long}/realtime/token")]
    public object RealtimeToken(long id) => new { token = $"communities!{id}.{Guid.NewGuid():N}" };

    [HttpGet(G + "/updates")]
    public object Updates(long id) => new { data = Array.Empty<object>() };

    [HttpPost(G + "/search")]
    public object Search(long id) => new { previousPageCursor = (string?)null, nextPageCursor = (string?)null, data = Array.Empty<object>() };

    [HttpGet("/_h/groups/v1/groups/{id:long}/channels/{catId}/roles")]
    public async Task<object> CategoryRoles(long id, string catId)
    {
        var roles = await db.GroupRoles.AsNoTracking().Where(r => r.GroupId == id).OrderBy(r => r.Rank).Select(r => new { id = r.Id, name = r.Name, rank = r.Rank }).ToListAsync();
        return new { data = roles };
    }

    [HttpGet("/_h/groups/v1/groups/{id:long}/channels/{catId}/roles/permissions")]
    public async Task<object> CategoryRolePermissions(long id, string catId) => new { data = Array.Empty<object>() };

    async Task<object> ResolvedFor(long id, string? catId)
    {
        var me = HttpContext.CurrentUserOrNull();
        var g = await Load(id); var owner = me?.Id == g.OwnerId;
        var member = me is not null && await db.GroupMembers.AnyAsync(m => m.GroupId == id && m.UserId == me.Id);
        var restricted = catId is not null && Cat(Root(g), catId)?["isRestricted"]?.GetValue<bool>() == true;
        return new { permissions = new { canManageCategory = owner, canCreatePosts = member && (!restricted || owner), canRemovePosts = owner, canLockPosts = owner, canPinPosts = owner, canCreateComments = member, canRemoveComments = owner, canCreateBugReports = false } };
    }

    [HttpGet("/_h/groups/v2/groups/{id:long}/categories/{catId}/permissions/resolved")]
    public Task<object> ResolvedCategoryPermissions(long id, string catId) => ResolvedFor(id, catId);

    internal async Task<List<object>> ResolvedCategoryEntries(long id)
    {
        var g = await Load(id);
        var data = new List<object>();
        foreach (var c in ((JsonArray)(Root(g)["categories"] ?? new JsonArray())).OfType<JsonObject>())
            data.Add(new { entityId = c["id"]!.GetValue<string>(), permissions = ((dynamic)await ResolvedFor(id, c["id"]!.GetValue<string>())).permissions });
        return data;
    }
}
