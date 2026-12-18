using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Controllers;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

                                                                                                                                     
[ApiController]
public class GroupAnnouncementsController(AppDb db) : ControllerBase
{
    const string G = "/_h/groups/v1/groups";
    const string Key = "_announcements";

    public record FormBody(string? Title, string? Description, string? FormType, JsonNode? FormSpecs, string? CfVertical);
    public record FormResponseBody(JsonNode? ResponseSpecs, string? CfVertical);
    public record AnnouncementBody(string? Title, string? Content, string? Slate, long? AssetId, long? FormId);

    async Task<Group> Load(long id) => await db.Groups.AsNoTracking().FirstOrDefaultAsync(g => g.Id == id)
        ?? throw ApiException.BadRequest(1, "Group is invalid or does not exist.");

    async Task<bool> CanPost(Group g, long userId)
    {
        if (g.OwnerId == userId) return true;
        var m = await db.GroupMembers.Include(x => x.Role).AsNoTracking().FirstOrDefaultAsync(x => x.GroupId == g.Id && x.UserId == userId);
        return m?.Role.CanPostShout ?? false;
    }

    const string FormsKey = "_forms";
    static JsonObject? FormOf(Group g, long id) => GroupConfigurationController.StateArray(g, FormsKey).OfType<JsonObject>().FirstOrDefault(f => f["formId"]?.GetValue<long>() == id);

    static JsonObject? ResultsOf(JsonObject form)
    {
        var responses = form["responses"] as JsonObject ?? new JsonObject();
        var fields = new JsonArray();
        foreach (var section in (form["formSpecs"]?["sections"] as JsonArray) ?? [])
            foreach (var f in (section?["fieldSpecs"] as JsonArray) ?? [])
            {
                var fid = f!["fieldId"]!.GetValue<string>();
                var counts = new Dictionary<string, int>();
                foreach (var r in responses.Select(kv => kv.Value as JsonObject))
                {
                    var v = r?["values"]?[fid];
                    foreach (var id in (v?["multiChoiceOptionIds"] as JsonArray)?.Select(x => x!.GetValue<string>()) ?? (v?["choiceOptionId"]?.GetValue<string>() is { } c ? [c] : []))
                        counts[id] = counts.GetValueOrDefault(id) + 1;
                }
                fields.Add(new JsonObject
                {
                    ["fieldId"] = fid, ["label"] = f["label"]?.DeepClone(), ["fieldType"] = f["type"]?.DeepClone(),
                    ["optionResults"] = new JsonArray(((f["options"] as JsonArray) ?? []).Select(o => (JsonNode)new JsonObject { ["optionId"] = o!["optionId"]!.GetValue<string>(), ["voteCount"] = counts.GetValueOrDefault(o["optionId"]!.GetValue<string>()) }).ToArray()),
                });
            }
        return new JsonObject { ["totalResponses"] = responses.Count, ["fieldResults"] = fields };
    }

    static JsonObject FormDto(Group g, JsonObject form, long? me)
    {
        var d = new JsonObject
        {
            ["formId"] = form["formId"]!.GetValue<long>(), ["vertical"] = form["vertical"]?.DeepClone() ?? "Announcements", ["groupId"] = g.Id.ToString(), ["title"] = form["title"]?.DeepClone(),
            ["description"] = form["description"]?.DeepClone(), ["createdBy"] = form["createdBy"]?.DeepClone(), ["createdTime"] = form["createdTime"]?.DeepClone(),
            ["formType"] = form["formType"]?.DeepClone() ?? "Poll", ["formSpecs"] = form["formSpecs"]?.DeepClone(),
        };
        var mine = me is { } u ? (form["responses"] as JsonObject)?[u.ToString()] as JsonObject : null;
        d["results"] = mine is null ? null : ResultsOf(form);
        d["userResponse"] = mine?.DeepClone();
        return d;
    }

    static JsonArray Items(Group g) => GroupConfigurationController.StateArray(g, Key);

    async Task<T> Mutate<T>(long id, Func<Group, JsonArray, T> edit)
    {
        var me = HttpContext.RequireUser();
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM groups WHERE \"Id\" = {id} FOR UPDATE");
        var g = await db.Groups.FirstOrDefaultAsync(x => x.Id == id) ?? throw ApiException.BadRequest(1, "Group is invalid or does not exist.");
        if (!await CanPost(g, me.Id)) throw ApiException.Forbidden(18, "You don't have permission to manage announcements.");
        var state = JsonNode.Parse(g.ConfigurationJson)!.AsObject();
        var arr = state[Key] as JsonArray ?? [];
        state[Key] = arr;
        var result = edit(g, arr);
        g.ConfigurationJson = state.ToJsonString();
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return result;
    }

    static JsonObject? Find(JsonArray a, string id) => a.OfType<JsonObject>().FirstOrDefault(x => x["id"]?.GetValue<string>() == id);

    static void Validate(AnnouncementBody b)
    {
        var title = (b.Title ?? "").Trim();
        if (title.Length is < 3 or > 120) throw ApiException.BadRequest(2, "Title must be between 3 and 120 characters.");
        var text = b.Content ?? "";
        if (string.IsNullOrEmpty(text) && string.IsNullOrEmpty(b.Slate)) throw ApiException.BadRequest(3, "Content is required.");
        if (text.Length > 1000) throw ApiException.BadRequest(3, "Content is too long.");
        GroupForumsController.CheckSize(b.Slate);
    }

    static string PlainFromSlate(string? slate)
    {
        if (string.IsNullOrEmpty(slate)) return "";
        try
        {
            var parts = new List<string>();
            void Walk(JsonNode? n)
            {
                if (n is JsonObject o)
                {
                    if (o["text"] is JsonValue t) parts.Add(t.GetValue<string>());
                    if (o["children"] is JsonArray c) foreach (var x in c) Walk(x);
                }
            }
            Walk(JsonNode.Parse(slate));
            return string.Join("", parts);
        }
        catch { return ""; }
    }

    JsonObject Fill(JsonObject o, AnnouncementBody b)
    {
        var plain = string.IsNullOrEmpty(b.Content) ? PlainFromSlate(b.Slate) : b.Content!;
        o["name"] = (b.Title ?? "").Trim();
        var message = o["message"] as JsonObject ?? new JsonObject { ["id"] = Guid.NewGuid().ToString(), ["reactions"] = new JsonObject() };
        var content = new JsonObject { ["plainText"] = plain };
        if (!string.IsNullOrEmpty(b.Slate)) content["slate"] = b.Slate;
        message["content"] = content;
        if (b.AssetId is > 0) message["media"] = new JsonObject { ["assetId"] = b.AssetId };
        else message.Remove("media");
        if (b.FormId is > 0) message["form"] = new JsonObject { ["formId"] = b.FormId };
        else message.Remove("form");
        o["message"] = message;
        return o;
    }

    async Task<JsonObject> Dto(Group g, JsonObject o, long? me, bool draft)
    {
        var d = (JsonObject)o.DeepClone();
        var message = (JsonObject)d["message"]!;
        var react = o["message"]?["reactions"] as JsonObject ?? new JsonObject();
        var list = new JsonArray();
        foreach (var kv in react)
        {
            var users = (kv.Value as JsonArray)?.Select(x => x!.GetValue<long>()).ToList() ?? [];
            if (users.Count == 0 || !GroupsWebController.IsStockEmote(kv.Key)) continue;
            list.Add(new JsonObject { ["emoteId"] = kv.Key, ["reactionCount"] = users.Count, ["hasUserAppliedReaction"] = me is { } u && users.Contains(u), ["areReactionCountsVisible"] = true });
        }
        message["reactions"] = list;
        if (o["message"]?["form"]?["formId"]?.GetValue<long>() is long formId && FormOf(g, formId) is JsonObject form)
            message["form"] = FormDto(g, form, me);
        d["draftMetadata"] = new JsonObject { ["state"] = "Approved" };
        d["groupId"] = g.Id;
        d.Remove("published");
        if (!draft)
        {
            long creator = o["createdBy"]?.GetValue<long>() ?? 0;
            var u = await db.Users.AsNoTracking().Where(x => x.Id == creator).Select(x => new { x.DisplayName, x.HasVerifiedBadge }).FirstOrDefaultAsync();
            var role = await db.GroupMembers.AsNoTracking().Where(m => m.GroupId == g.Id && m.UserId == creator).Select(m => m.Role.Name).FirstOrDefaultAsync();
            d["creatorInfo"] = new JsonObject { ["displayName"] = u?.DisplayName ?? "", ["hasVerifiedBadge"] = u?.HasVerifiedBadge ?? false, ["groupRoleName"] = role };
        }
        return d;
    }

    [HttpGet(G + "/{id:long}/announcements")]
    public async Task<object> List(long id, [FromQuery] string[]? announcementIds, [FromQuery] int? limit, [FromQuery] string? cursor)
    {
        var g = await Load(id);
        var me = HttpContext.CurrentUserOrNull()?.Id;
        var all = Items(g).OfType<JsonObject>().Where(x => x["published"]?.GetValue<bool>() ?? true).Reverse().ToList();
        if (announcementIds is { Length: > 0 }) all = all.Where(x => announcementIds.Contains(x["id"]!.GetValue<string>())).ToList();
        var l = Math.Clamp(limit ?? 10, 1, 100); var offset = Cursor.Decode(cursor);
        var page = all.Skip(offset).Take(l).ToList();
        var data = new List<JsonObject>();
        foreach (var p in page) data.Add(await Dto(g, p, me, false));
        return new
        {
            previousPageCursor = offset > 0 ? Cursor.Encode(Math.Max(0, offset - l)) : null,
            nextPageCursor = offset + l < all.Count ? Cursor.Encode(offset + l) : null,
            data,
        };
    }

    [HttpGet(G + "/{id:long}/announcements/latest")]
    public async Task<IActionResult> Latest(long id)
    {
        var g = await Load(id);
        var o = Items(g).OfType<JsonObject>().Where(x => x["published"]?.GetValue<bool>() ?? true).LastOrDefault();
        if (o is null) return NoContent();
        return Ok(await Dto(g, o, HttpContext.CurrentUserOrNull()?.Id, false));
    }

    [HttpGet(G + "/announcements/drafts")]
    public async Task<object> Drafts([FromQuery] long? groupId)
    {
        var me = HttpContext.RequireUser();
        var groups = db.Groups.AsNoTracking().Where(g => groupId == null || g.Id == groupId);
        var data = new List<JsonObject>();
        foreach (var g in await groups.ToListAsync())
            foreach (var o in Items(g).OfType<JsonObject>().Where(x => !(x["published"]?.GetValue<bool>() ?? true) && x["createdBy"]?.GetValue<long>() == me.Id))
                data.Add(await Dto(g, o, me.Id, true));
        return new { previousPageCursor = (string?)null, nextPageCursor = (string?)null, data };
    }

    [HttpPost(G + "/{id:long}/announcements/drafts")]
    public async Task<object> CreateDraft(long id, [FromBody] AnnouncementBody body)
    {
        Validate(body);
        var me = HttpContext.RequireUser();
        var o = await Mutate(id, (g, arr) =>
        {
            var node = Fill(new JsonObject { ["id"] = Guid.NewGuid().ToString(), ["createdAt"] = DateTime.UtcNow, ["createdBy"] = me.Id, ["published"] = false }, body);
            arr.Add(node);
            return (JsonObject)node.DeepClone();
        });
        return await Dto(await Load(id), o, me.Id, true);
    }

    [HttpPost(G + "/{id:long}/announcements/drafts/{announcementId}/publish")]
    public async Task<object> Publish(long id, string announcementId, [FromQuery] bool? sendNotifications)
    {
        var me = HttpContext.RequireUser();
        var o = await Mutate(id, (g, arr) =>
        {
            var n = Find(arr, announcementId) ?? throw ApiException.NotFound("Announcement not found.");
            n["published"] = true; n["createdAt"] = DateTime.UtcNow;
            return (JsonObject)n.DeepClone();
        });
        return await Dto(await Load(id), o, me.Id, false);
    }

    [HttpPatch(G + "/{id:long}/announcements/{announcementId}")]
    public async Task<object> Edit(long id, string announcementId, [FromBody] AnnouncementBody body)
    {
        Validate(body);
        await Mutate(id, (g, arr) => { Fill(Find(arr, announcementId) ?? throw ApiException.NotFound("Announcement not found."), body); return 0; });
        return new { };
    }

    [HttpDelete(G + "/{id:long}/announcements/{announcementId}")]
    public async Task<object> Delete(long id, string announcementId)
    {
        await Mutate(id, (g, arr) =>
        {
            var n = Find(arr, announcementId) ?? throw ApiException.NotFound("Announcement not found.");
            arr.Remove(n); return 0;
        });
        return new { };
    }

    async Task React(long id, string announcementId, string emoteId, bool add)
    {
        var me = HttpContext.RequireUser();
        if (add && !GroupsWebController.IsStockEmote(emoteId)) throw ApiException.BadRequest(4, "Invalid emote.");
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM groups WHERE \"Id\" = {id} FOR UPDATE");
        var g = await db.Groups.FirstOrDefaultAsync(x => x.Id == id) ?? throw ApiException.BadRequest(1, "Group is invalid or does not exist.");
        if (!await db.GroupMembers.AnyAsync(m => m.GroupId == id && m.UserId == me.Id)) throw ApiException.Forbidden(2, "You are not a member of this group.");
        var state = JsonNode.Parse(g.ConfigurationJson)!.AsObject();
        var n = Find(state[Key] as JsonArray ?? [], announcementId) ?? throw ApiException.NotFound("Announcement not found.");
        var message = (JsonObject)n["message"]!;
        var react = message["reactions"] as JsonObject ?? new JsonObject();
        message["reactions"] = react;
        var users = react[emoteId] as JsonArray ?? [];
        react[emoteId] = users;
        var present = users.Any(x => x!.GetValue<long>() == me.Id);
        if (add && !present) users.Add(me.Id);
        if (!add && present) foreach (var x in users.ToList()) if (x!.GetValue<long>() == me.Id) users.Remove(x);
        g.ConfigurationJson = state.ToJsonString();
        await db.SaveChangesAsync(); await tx.CommitAsync();
    }

    [HttpPost(G + "/{id:long}/announcements/{announcementId}/messages/{messageId}/reactions/{emoteId}")]
    public async Task<object> AddReaction(long id, string announcementId, string messageId, string emoteId) { await React(id, announcementId, emoteId, true); return new { }; }

    [HttpDelete(G + "/{id:long}/announcements/{announcementId}/messages/{messageId}/reactions/{emoteId}")]
    public async Task<object> RemoveReaction(long id, string announcementId, string messageId, string emoteId) { await React(id, announcementId, emoteId, false); return new { }; }

    [HttpPost(G + "/{id:long}/forms")]
    public async Task<object> CreateForm(long id, [FromBody] FormBody b)
    {
        if (b.FormSpecs is null) throw ApiException.BadRequest(2, "Form specs are required.");
        GroupForumsController.CheckSize(b.Title, b.Description, b.FormType, b.FormSpecs);
        var me = HttpContext.RequireUser();
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM groups WHERE \"Id\" = {id} FOR UPDATE");
        var g = await db.Groups.FirstOrDefaultAsync(x => x.Id == id) ?? throw ApiException.BadRequest(1, "Group is invalid or does not exist.");
        if (!await CanPost(g, me.Id)) throw ApiException.Forbidden(18, "You don't have permission to create polls.");
        var state = JsonNode.Parse(g.ConfigurationJson)!.AsObject();
        var arr = state[FormsKey] as JsonArray ?? []; state[FormsKey] = arr;
        var form = new JsonObject { ["formId"] = Random.Shared.NextInt64(1_000_000_000_000_000, 9_000_000_000_000_000), ["vertical"] = "Announcements", ["title"] = b.Title ?? "", ["description"] = b.Description ?? "",
            ["createdBy"] = me.Id, ["createdTime"] = DateTime.UtcNow, ["formType"] = b.FormType ?? "Poll", ["formSpecs"] = b.FormSpecs.DeepClone(), ["responses"] = new JsonObject() };
        arr.Add(form);
        g.ConfigurationJson = state.ToJsonString();
        await db.SaveChangesAsync(); await tx.CommitAsync();
        return FormDto(g, form, me.Id);
    }

    [HttpGet(G + "/{id:long}/forms/{formId:long}/results")]
    public async Task<object> FormResults(long id, long formId)
    {
        var g = await Load(id);
        var form = FormOf(g, formId) ?? throw ApiException.NotFound("Form not found.");
        var me = HttpContext.CurrentUserOrNull()?.Id;
        var dto = FormDto(g, form, me);
                                                                                                
        var results = dto["results"] ?? (me is { } u && await CanPost(g, u) ? ResultsOf(form) : null);
        return new { form = dto, results = results?.DeepClone(), userResponse = dto["userResponse"]?.DeepClone() };
    }

    [HttpPost(G + "/{id:long}/forms/{formId:long}/responses")]
    public async Task<object> SubmitResponse(long id, long formId, [FromBody] FormResponseBody b)
    {
        var me = HttpContext.RequireUser();
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM groups WHERE \"Id\" = {id} FOR UPDATE");
        var g = await db.Groups.FirstOrDefaultAsync(x => x.Id == id) ?? throw ApiException.BadRequest(1, "Group is invalid or does not exist.");
        if (!await db.GroupMembers.AnyAsync(m => m.GroupId == id && m.UserId == me.Id)) throw ApiException.Forbidden(2, "You are not a member of this community.");
        var state = JsonNode.Parse(g.ConfigurationJson)!.AsObject();
        var form = (state[FormsKey] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(f => f["formId"]?.GetValue<long>() == formId) ?? throw ApiException.NotFound("Form not found.");
        var responses = form["responses"] as JsonObject ?? new JsonObject(); form["responses"] = responses;
        if (responses.ContainsKey(me.Id.ToString())) throw ApiException.Conflict(3, "You have already responded to this poll.");
        var values = (b.ResponseSpecs?["values"] as JsonObject)?.DeepClone() ?? throw ApiException.BadRequest(4, "A response is required.");
        GroupForumsController.CheckSize(values);
        responses[me.Id.ToString()] = new JsonObject { ["formId"] = formId, ["userId"] = me.Id, ["createdTime"] = DateTime.UtcNow, ["values"] = values };
        g.ConfigurationJson = state.ToJsonString();
        await db.SaveChangesAsync(); await tx.CommitAsync();
        return new { };
    }
}
