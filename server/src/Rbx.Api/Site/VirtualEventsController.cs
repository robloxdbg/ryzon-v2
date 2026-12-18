using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

                                                                                                               
[ApiController]
public class VirtualEventsController(AppDb db) : ControllerBase
{
    const string B = "/_h/apis/virtual-events/v1";
    const string Key = "_events";

    public record EventBody(string? Title, string? Subtitle, string? Description, JsonNode? EventTime, long? UniverseId, long? PlaceId, JsonNode? EventCategories,
        JsonNode? Thumbnails, string? EventVisibility, string? FeaturingStatus, long? HostId, string? HostType);
    public record RsvpBody(string? RsvpStatus);

    static JsonArray Events(Group g) => GroupConfigurationController.StateArray(g, Key);

    async Task<Group?> GroupOfEvent(string eventId)
    {
        foreach (var g in await db.Groups.AsNoTracking().Where(g => g.ConfigurationJson.Contains(eventId)).ToListAsync())
            if (Events(g).OfType<JsonObject>().Any(e => e["id"]?.GetValue<string>() == eventId)) return g;
        return null;
    }

    JsonObject Dto(Group g, JsonObject e, long? me)
    {
        var d = (JsonObject)e.DeepClone();
        var rsvps = d["rsvps"] as JsonObject; d.Remove("rsvps");
        d["host"] = new JsonObject { ["hostName"] = g.Name, ["hasVerifiedBadge"] = g.HasVerifiedBadge, ["hostType"] = "group", ["hostId"] = g.Id };
        d["userRsvpStatus"] = me is { } u && rsvps?[u.ToString()]?.GetValue<string>() is { } s ? s : "none";
        d["displayTitle"] = d["title"]?.DeepClone(); d["displaySubtitle"] = d["subtitle"]?.DeepClone(); d["displayDescription"] = d["description"]?.DeepClone();
        return d;
    }

    static bool Visible(JsonObject e, bool manager) => manager || (e["eventVisibility"]?.GetValue<string>() ?? "public") == "public" && (e["eventStatus"]?.GetValue<string>() ?? "active") != "cancelled";

    async Task<bool> Manages(Group g) => HttpContext.CurrentUserOrNull() is { } u && g.OwnerId == u.Id;

    internal static List<string> UpcomingIds(Group g) => Events(g).OfType<JsonObject>()
        .Where(e => (e["eventVisibility"]?.GetValue<string>() ?? "public") == "public" && (e["eventStatus"]?.GetValue<string>() ?? "active") != "cancelled"
            && DateTime.TryParse(e["eventTime"]?["endUtc"]?.GetValue<string>(), null, System.Globalization.DateTimeStyles.AdjustToUniversal, out var end) && end > DateTime.UtcNow)
        .OrderBy(e => e["eventTime"]?["startUtc"]?.GetValue<string>()).Select(e => e["id"]!.GetValue<string>()).ToList();

    [HttpGet(B + "/virtual-events/groups/{id:long}")]
    public async Task<object> ForGroup(long id)
    {
        var g = await db.Groups.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) ?? throw ApiException.BadRequest(1, "Group is invalid or does not exist.");
        var manager = await Manages(g); var me = HttpContext.CurrentUserOrNull()?.Id;
        var data = Events(g).OfType<JsonObject>().Where(e => Visible(e, manager)).OrderBy(e => e["eventTime"]?["startUtc"]?.GetValue<string>()).Select(e => (JsonNode)Dto(g, e, me)).ToList();
        return new { nextPageCursor = "", previousPageCursor = "", data };
    }

    [HttpGet(B + "/universes/{universeId:long}/virtual-events")]
    public async Task<object> ForUniverse(long universeId)
    {
        var exp = await db.Experiences.AsNoTracking().FirstOrDefaultAsync(x => x.Id == universeId);
        var data = new List<JsonNode>();
        if (exp is { CreatorType: CreatorType.Group } && await db.Groups.AsNoTracking().FirstOrDefaultAsync(x => x.Id == exp.CreatorTargetId) is { } g)
        {
            var manager = await Manages(g); var me = HttpContext.CurrentUserOrNull()?.Id;
            data = Events(g).OfType<JsonObject>().Where(e => e["universeId"]?.GetValue<long>() == universeId && Visible(e, manager)).Select(e => (JsonNode)Dto(g, e, me)).ToList();
        }
        return new { data, previousPageCursor = (string?)null, nextPageCursor = (string?)null };
    }

    [HttpGet(B + "/virtual-events/{eventId}")]
    [HttpGet(B + "/virtual-events/public/{eventId}")]
    public async Task<object> Get(string eventId)
    {
        var g = await GroupOfEvent(eventId) ?? throw ApiException.NotFound("Virtual event not found.");
        var e = Events(g).OfType<JsonObject>().First(x => x["id"]!.GetValue<string>() == eventId);
        if (!Visible(e, await Manages(g))) throw ApiException.NotFound("Virtual event not found.");
        return Dto(g, e, HttpContext.CurrentUserOrNull()?.Id);
    }

    async Task<T> Mutate<T>(Group probe, Func<Group, JsonArray, long, T> edit)
    {
        var me = HttpContext.RequireUser();
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM groups WHERE \"Id\" = {probe.Id} FOR UPDATE");
        var g = await db.Groups.FirstAsync(x => x.Id == probe.Id);
        var state = JsonNode.Parse(g.ConfigurationJson)!.AsObject();
        var arr = state[Key] as JsonArray ?? []; state[Key] = arr;
        var r = edit(g, arr, me.Id);
        g.ConfigurationJson = state.ToJsonString();
        await db.SaveChangesAsync(); await tx.CommitAsync();
        return r;
    }

    static void Apply(JsonObject e, EventBody b)
    {
        GroupForumsController.CheckSize(b.Subtitle, b.Description, b.EventTime?.ToJsonString(), b.EventCategories?.ToJsonString(), b.Thumbnails?.ToJsonString(), b.EventVisibility, b.FeaturingStatus);
        if (b.Title is not null) e["title"] = b.Title.Trim() is { Length: >= 1 and <= 170 } t1 ? t1 : throw ApiException.BadRequest(4, "Title must be between 1 and 170 characters.");
        if (b.Subtitle is not null) e["subtitle"] = b.Subtitle.Trim();
        if (b.Description is not null) e["description"] = b.Description;
        if (b.EventTime is JsonObject t) e["eventTime"] = new JsonObject { ["startUtc"] = t["startUtc"]?.DeepClone(), ["endUtc"] = t["endUtc"]?.DeepClone() };
        if (b.UniverseId is { } u) e["universeId"] = u;
        if (b.PlaceId is { } p) e["placeId"] = p;
        if (b.EventCategories is JsonArray c) e["eventCategories"] = c.DeepClone();
        if (b.Thumbnails is JsonArray th) e["thumbnails"] = th.DeepClone();
        if (b.EventVisibility is not null) e["eventVisibility"] = b.EventVisibility;
        if (b.FeaturingStatus is not null) e["featuringStatus"] = b.FeaturingStatus;
        e["updatedUtc"] = DateTime.UtcNow;
    }

    [HttpPost(B + "/virtual-events")]
    public async Task<object> Create([FromBody] EventBody b)
    {
        var me = HttpContext.RequireUser();
        if (b.HostId is not { } hostId || (b.HostType ?? "group") != "group") throw ApiException.BadRequest(2, "A community host is required.");
        var g = await db.Groups.AsNoTracking().FirstOrDefaultAsync(x => x.Id == hostId) ?? throw ApiException.BadRequest(1, "Group is invalid or does not exist.");
        if (g.OwnerId != me.Id) throw ApiException.Forbidden(3, "You don't have permission to create events for this community.");
        var title = (b.Title ?? "").Trim();
        if (title.Length is < 1 or > 170) throw ApiException.BadRequest(4, "Title must be between 1 and 170 characters.");
        if (b.EventTime is not JsonObject) throw ApiException.BadRequest(5, "Event time is required.");
        var node = new JsonObject { ["id"] = Random.Shared.NextInt64(1, long.MaxValue).ToString(), ["eventStatus"] = "active", ["eventVisibility"] = "public", ["createdUtc"] = DateTime.UtcNow,
            ["allThumbnailsCreated"] = false, ["featuringStatus"] = "enabled", ["eventCategories"] = new JsonArray(), ["thumbnails"] = new JsonArray(), ["rsvps"] = new JsonObject() };
        Apply(node, b);
        node["title"] = title; node["subtitle"] ??= ""; node["description"] ??= "";
        await Mutate(g, (gg, arr, _) => { arr.Add(node); return 0; });
        return Dto(g, node, me.Id);
    }

    [HttpPatch(B + "/virtual-events/{eventId}")]
    public async Task<object> Update(string eventId, [FromBody] EventBody b)
    {
        var g = await GroupOfEvent(eventId) ?? throw ApiException.NotFound("Virtual event not found.");
        if (!await Manages(g)) throw ApiException.Forbidden(3, "You don't have permission to edit this event.");
        var res = await Mutate(g, (gg, arr, me) => { var e = arr.OfType<JsonObject>().First(x => x["id"]!.GetValue<string>() == eventId); Apply(e, b); return (JsonObject)e.DeepClone(); });
        return Dto(g, res, HttpContext.CurrentUserOrNull()?.Id);
    }

    [HttpPost(B + "/virtual-events/{eventId}/cancel")]
    public async Task<object> Cancel(string eventId)
    {
        var g = await GroupOfEvent(eventId) ?? throw ApiException.NotFound("Virtual event not found.");
        if (!await Manages(g)) throw ApiException.Forbidden(3, "You don't have permission to edit this event.");
        await Mutate(g, (gg, arr, me) => { arr.OfType<JsonObject>().First(x => x["id"]!.GetValue<string>() == eventId)["eventStatus"] = "cancelled"; return 0; });
        return new { };
    }

    [HttpDelete(B + "/virtual-events/{eventId}")]
    public async Task<object> Delete(string eventId)
    {
        var g = await GroupOfEvent(eventId) ?? throw ApiException.NotFound("Virtual event not found.");
        if (!await Manages(g)) throw ApiException.Forbidden(3, "You don't have permission to delete this event.");
        await Mutate(g, (gg, arr, me) => { arr.Remove(arr.OfType<JsonObject>().First(x => x["id"]!.GetValue<string>() == eventId)); return 0; });
        return new { };
    }

    [HttpPost(B + "/virtual-events/{eventId}/rsvps")]
    public async Task<object> Rsvp(string eventId, [FromBody] RsvpBody b)
    {
        var status = b.RsvpStatus is "going" or "maybe" or "notGoing" or "none" ? b.RsvpStatus : throw ApiException.BadRequest(6, "Invalid RSVP status.");
        var g = await GroupOfEvent(eventId) ?? throw ApiException.NotFound("Virtual event not found.");
        await Mutate(g, (gg, arr, me) =>
        {
            var e = arr.OfType<JsonObject>().First(x => x["id"]!.GetValue<string>() == eventId);
            var rsvps = e["rsvps"] as JsonObject ?? new JsonObject(); e["rsvps"] = rsvps;
            rsvps[me.ToString()] = status; return 0;
        });
        return new { };
    }

    [HttpGet(B + "/virtual-events/{eventId}/rsvps/counters")]
    public async Task<object> Counters(string eventId)
    {
        var g = await GroupOfEvent(eventId) ?? throw ApiException.NotFound("Virtual event not found.");
        var rs = (Events(g).OfType<JsonObject>().First(x => x["id"]!.GetValue<string>() == eventId)["rsvps"] as JsonObject)?.Select(kv => kv.Value?.GetValue<string>()).ToList() ?? [];
        return new { none = 0, going = rs.Count(x => x == "going"), maybe = rs.Count(x => x == "maybe"), notGoing = rs.Count(x => x == "notGoing") };
    }
}
