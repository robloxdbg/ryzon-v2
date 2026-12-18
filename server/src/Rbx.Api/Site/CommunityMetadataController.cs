using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

public partial class GroupConfigurationController
{
    internal static JsonArray StateArray(Group group, string key) =>
        (JsonNode.Parse(group.ConfigurationJson)?[key] as JsonArray)?.DeepClone().AsArray() ?? [];

    async Task<object> EditState(long id, string action, Func<Group, JsonObject, object> edit, bool ownerOnly = false)
    {
        HttpContext.RequireUser();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM groups WHERE \"Id\" = {id} FOR UPDATE");
        var group = await Manage(id, ownerOnly);
        var state = JsonNode.Parse(group.ConfigurationJson)!.AsObject();
        var result = edit(group, state);
        var audit = state["_audit"] as JsonArray ?? [];
        if (!state.ContainsKey("_audit")) state["_audit"] = audit;
        audit.Add(new JsonObject { ["actorUserId"] = HttpContext.RequireUser().Id, ["actionType"] = action,
            ["created"] = DateTime.UtcNow, ["description"] = new JsonObject { ["TargetName"] = group.Name } });
        group.ConfigurationJson = state.ToJsonString();
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { throw ApiException.Conflict(1, "The update conflicts with another change."); }
        await transaction.CommitAsync();
        return result;
    }

    public record SocialRequest(string? Type, string? Title, string? Url);

    static void ValidateSocial(SocialRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Length > 100 || string.IsNullOrWhiteSpace(request.Type)
            || request.Type.Length > 30 || request.Url?.Length > 2048 || !Uri.TryCreate(request.Url, UriKind.Absolute, out var url)
            || url.Scheme != "https" || !string.IsNullOrEmpty(url.UserInfo))
            throw ApiException.BadRequest(1, "Invalid social link.");
    }

    [HttpPost("{id:long}/social-links")]
    public Task<object> CreateSocial(long id, SocialRequest request)
    {
        ValidateSocial(request);
        return EditState(id, "Create Social Link", (_, state) =>
        {
            var links = state["_socialLinks"] as JsonArray ?? [];
            if (!state.ContainsKey("_socialLinks")) state["_socialLinks"] = links;
            if (links.Count >= 3) throw ApiException.BadRequest(1, "A community can have up to three social links.");
            var next = (state["_nextSocialId"]?.GetValue<long>() ?? 0) + 1;
            state["_nextSocialId"] = next;
            var link = new JsonObject { ["id"] = next, ["type"] = request.Type, ["title"] = request.Title, ["url"] = request.Url };
            links.Add(link);
            return link.DeepClone();
        });
    }

    [HttpPatch("{id:long}/social-links/{linkId:long}")]
    public Task<object> UpdateSocial(long id, long linkId, SocialRequest request)
    {
        ValidateSocial(request);
        return EditState(id, "Update Social Link", (_, state) =>
        {
            var link = (state["_socialLinks"] as JsonArray)?.FirstOrDefault(x => x?["id"]?.GetValue<long>() == linkId)
                ?? throw ApiException.NotFound("Social link not found.");
            link["type"] = request.Type; link["title"] = request.Title; link["url"] = request.Url;
            return link.DeepClone();
        });
    }

    [HttpDelete("{id:long}/social-links/{linkId:long}")]
    public Task<object> DeleteSocial(long id, long linkId) => EditState(id, "Delete Social Link", (_, state) =>
    {
        var links = state["_socialLinks"] as JsonArray ?? [];
        var link = links.FirstOrDefault(x => x?["id"]?.GetValue<long>() == linkId) ?? throw ApiException.NotFound("Social link not found.");
        links.Remove(link);
        return new { };
    });

    [HttpGet("{id:long}/audit-log")]
    public async Task<object> Audit(long id, [FromQuery] int limit = 10, [FromQuery] string? cursor = null,
        [FromQuery] string? actionType = null, [FromQuery] long? userId = null)
    {
        var group = await Manage(id, ownerOnly: true);
        limit = Math.Clamp(limit, 1, 100);
        var offset = Rbx.Api.Controllers.Cursor.Decode(cursor);
        var entries = StateArray(group, "_audit").Reverse().Where(x => x is not null)
            .Where(x => actionType is null || x!["actionType"]?.GetValue<string>() == actionType)
            .Where(x => userId is null || x!["actorUserId"]?.GetValue<long>() == userId).Skip(offset).Take(limit + 1).ToList();
        var ids = entries.Select(x => x!["actorUserId"]!.GetValue<long>()).Distinct().ToList();
        var users = await db.Users.Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id);
        var roles = await db.GroupMembers.Include(m => m.Role).Where(m => m.GroupId == id && ids.Contains(m.UserId)).ToDictionaryAsync(m => m.UserId);
        return new
        {
            previousPageCursor = offset > 0 ? Rbx.Api.Controllers.Cursor.Encode(Math.Max(0, offset - limit)) : null,
            nextPageCursor = entries.Count > limit ? Rbx.Api.Controllers.Cursor.Encode(offset + limit) : null,
            data = entries.Take(limit).Select(e =>
            {
                var actor = e!["actorUserId"]!.GetValue<long>();
                var user = users.GetValueOrDefault(actor);
                var role = roles.GetValueOrDefault(actor)?.Role;
                return new { actor = new { user = new { userId = actor, username = user?.Username, displayName = user?.DisplayName, hasVerifiedBadge = user?.HasVerifiedBadge ?? false },
                    role = new { id = role?.Id ?? 0, name = role?.Name ?? "Guest", rank = role?.Rank ?? 0 } },
                    actionType = e["actionType"]?.GetValue<string>(), description = e["description"]?.DeepClone(), created = e["created"]?.GetValue<DateTime>() };
            }),
        };
    }
}
