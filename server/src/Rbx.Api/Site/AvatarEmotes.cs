using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// The emote wheel: eight slots of owned emotes (asset type 61), chosen in the avatar editor's Emotes tab with Roblox's
// avatar API (GET /v1/emotes, POST /v1/emotes/{assetId}/{position}, DELETE /v1/emotes/{position}), kept in the user's
// Settings as "avatarEmotes": [{position, itemId}] (no schema change). Game servers read them
// from users/{id}/avatar ("emotes") and put them on the character's HumanoidDescription, which the in-game wheel shows.
[ApiController]
public class AvatarEmotes(AppDb db) : ControllerBase
{
    public const int EmoteType = 61, Slots = 8;

    public record Slot(int Position, long ItemId);

    const string Key = "avatarEmotes";

    public static List<Slot> Parse(string? settings)
    {
        if (string.IsNullOrWhiteSpace(settings)) return [];
        try
        {
            if (System.Text.Json.Nodes.JsonNode.Parse(settings) is not System.Text.Json.Nodes.JsonObject o || o[Key] is not System.Text.Json.Nodes.JsonArray a) return [];
            return (a.Deserialize<List<Slot>>(JsonOptions) ?? [])
                .Where(s => s.Position is >= 1 and <= Slots && s.ItemId > 0).GroupBy(s => s.Position).Select(g => g.Last()).OrderBy(s => s.Position).ToList();
        }
        catch (JsonException) { return []; }
    }

    static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    // The equipped emotes in Roblox's shape ({assetId, assetName, position}), leaving out any no longer owned or taken down.
    public static async Task<object[]> ListAsync(AppDb db, long userId)
    {
        var slots = Parse(await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.Settings).FirstOrDefaultAsync());
        if (slots.Count == 0) return [];
        var ids = slots.Select(s => s.ItemId).Distinct().ToList();
        var names = await db.UserAssets.AsNoTracking()
            .Where(x => x.UserId == userId && ids.Contains(x.CatalogItemId) && x.Item.AssetTypeId == EmoteType && x.Item.TakenDownAt == null)
            .Select(x => new { x.CatalogItemId, x.Item.Name }).Distinct().ToDictionaryAsync(x => x.CatalogItemId, x => x.Name);
        return slots.Where(s => names.ContainsKey(s.ItemId)).Select(s => (object)new { assetId = s.ItemId, assetName = names[s.ItemId], position = s.Position }).ToArray();
    }

    [HttpGet("/_h/avatar/v1/emotes")]
    public async Task<object> Get()
    {
        var me = HttpContext.RequireUser();
        return await ListAsync(db, me.Id);
    }

    [HttpPost("/_h/avatar/v1/emotes/{assetId:long}/{position:int}")]
    public async Task<IActionResult> Equip(long assetId, int position)
    {
        var me = HttpContext.RequireUser();
        if (position is < 1 or > Slots) return BadRequest(new { errors = new[] { new { code = 2, message = "Invalid emote position." } } });
        var owned = await db.UserAssets.AnyAsync(x => x.UserId == me.Id && x.CatalogItemId == assetId && x.Item.AssetTypeId == EmoteType && x.Item.TakenDownAt == null);
        if (!owned) return BadRequest(new { errors = new[] { new { code = 1, message = "The user does not own this emote." } } });
        // Like Roblox: one emote per slot, and an emote moved to a new slot leaves its old one.
        await SaveAsync(db, me.Id, old => old.Where(s => s.Position != position && s.ItemId != assetId).Append(new Slot(position, assetId)).OrderBy(s => s.Position));
        return Ok(new { });
    }

    [HttpDelete("/_h/avatar/v1/emotes/{position:int}")]
    public async Task<IActionResult> Unequip(int position)
    {
        var me = HttpContext.RequireUser();
        if (position is < 1 or > Slots) return BadRequest(new { errors = new[] { new { code = 2, message = "Invalid emote position." } } });
        await SaveAsync(db, me.Id, old => old.Where(s => s.Position != position));
        return Ok(new { });
    }

    // The whole wheel at once, as the 2025 avatar editor saves it (PATCH avatar/v4/avatar, updateAvatarConfig.emoteRequestModels:
    // [{assetId, position}]; the installed app's engine sends the same with every avatar save): owned, live emotes only, one per
    // slot and each emote in one slot. Entries that aren't owned or are malformed are left out rather than failing the request,
    // since the same request carries the body, clothing and accessories.
    public static async Task ReplaceAsync(AppDb db, long userId, JsonElement models)
    {
        if (models.ValueKind != JsonValueKind.Array) return;
        var wanted = new List<Slot>();
        foreach (var m in models.EnumerateArray())
            if (m.ValueKind == JsonValueKind.Object && m.TryGetProperty("assetId", out var aid) && JsonIds.Id(aid) is long id
                && m.TryGetProperty("position", out var p) && JsonIds.Id(p) is long pos && pos is >= 1 and <= Slots)
                wanted.Add(new Slot((int)pos, id));
        wanted = wanted.GroupBy(s => s.Position).Select(g => g.Last()).GroupBy(s => s.ItemId).Select(g => g.Last()).OrderBy(s => s.Position).ToList();
        var ids = wanted.Select(s => s.ItemId).ToList();
        var owned = ids.Count == 0 ? [] : await db.UserAssets.AsNoTracking()
            .Where(x => x.UserId == userId && ids.Contains(x.CatalogItemId) && x.Item.AssetTypeId == EmoteType && x.Item.TakenDownAt == null)
            .Select(x => x.CatalogItemId).Distinct().ToListAsync();
        await SaveAsync(db, userId, _ => wanted.Where(s => owned.Contains(s.ItemId)));
    }

    static Task SaveAsync(AppDb db, long userId, Func<List<Slot>, IEnumerable<Slot>> edit) =>
        UserSettingsStore.UpdateAsync(db, userId, o => o[Key] = JsonSerializer.SerializeToNode(edit(Parse(o.ToJsonString())).ToList(), JsonOptions));
}
