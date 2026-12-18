using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;






[ApiController]
public class AvatarOutfitsController(AppDb db) : ControllerBase
{
    public const int MaxOutfits = 150; 

    static readonly string[] Parts = ["head", "torso", "rightArm", "leftArm", "rightLeg", "leftLeg"];

    static void Apply(UserOutfit o, JsonElement m, List<long> owned)
    {
        if (m.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String)
        {
            var name = (n.GetString() ?? "").Trim();
            if (name.Length is 0 or > 50) throw ApiException.BadRequest(2, "Invalid outfit name.");
            o.Name = name;
        }
        if (m.TryGetProperty("playerAvatarType", out var t) && t.GetString() is "R6" or "R15") o.AvatarType = t.GetString()!;
        if (m.TryGetProperty("bodyColors", out var c) && c.ValueKind == JsonValueKind.Object)
            o.BodyColorIds = Parts.Select((p, i) => c.TryGetProperty(p + "Color", out var v) ? AvatarEditorApiController.BrickOf(v) : o.BodyColorIds[i]).ToArray();
        if ((m.TryGetProperty("scale", out var s) || m.TryGetProperty("scales", out s)) && s.ValueKind == JsonValueKind.Object)
        {
            double G(string k, double cur) => s.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : cur;
            o.Height = G("height", o.Height); o.Width = G("width", o.Width); o.Head = G("head", o.Head); o.Depth = G("depth", o.Depth);
            o.Proportion = G("proportion", o.Proportion); o.BodyType = G("bodyType", o.BodyType);
        }
        if (m.TryGetProperty("assets", out var a) && a.ValueKind == JsonValueKind.Array)
            o.CatalogItemIds = a.EnumerateArray().Select(x => x.GetProperty("id").GetInt64()).Where(owned.Contains).Distinct().ToArray();
        o.UpdatedAt = DateTime.UtcNow;
    }

    Task<List<long>> Owned(long uid) => db.UserAssets.Where(x => x.UserId == uid).Select(x => x.CatalogItemId)
        .Union(db.UserWornItems.Where(x => x.UserId == uid).Select(x => x.CatalogItemId)).ToListAsync();

    static object Ref(UserOutfit o) => new { outfit = new { id = o.Id, name = o.Name, isEditable = true, outfitType = "Avatar" } };

    [HttpPost("/_h/avatar/v4/outfits/create")]
    public async Task<object> Create([FromBody] JsonElement body)
    {
        var me = HttpContext.RequireUser();
        if (!body.TryGetProperty("outfitDefinition", out var d) || !d.TryGetProperty("updateOutfitModel", out var m)) throw ApiException.BadRequest(1, "Invalid outfit.");
        if (await db.UserOutfits.CountAsync(x => x.UserId == me.Id && x.SourceBundleId == null && x.SourceHeadBundleId == null) >= MaxOutfits) throw ApiException.BadRequest(3, "You have reached the maximum number of characters.");
        var o = new UserOutfit { UserId = me.Id };
        Apply(o, m, await Owned(me.Id));
        if (o.Name.Length == 0) throw ApiException.BadRequest(2, "Invalid outfit name.");
        db.UserOutfits.Add(o); await db.SaveChangesAsync();
        return Ref(o);
    }

    [HttpPatch("/_h/avatar/v4/outfits/{id:long}")]
    public async Task<object> Update(long id, [FromBody] JsonElement body)
    {
        var me = HttpContext.RequireUser();
        var o = await db.UserOutfits.FirstOrDefaultAsync(x => x.Id == id && x.UserId == me.Id && x.SourceBundleId == null && x.SourceHeadBundleId == null) ?? throw ApiException.BadRequest(4, "Outfit not found.");
        if (body.TryGetProperty("outfitDefinition", out var d) && d.TryGetProperty("updateOutfitModel", out var m)) Apply(o, m, await Owned(me.Id));
        await db.SaveChangesAsync();
        return Ref(o);
    }

    [HttpPost("/_h/avatar/v1/outfits/{id:long}/delete")]
    public async Task<object> Delete(long id)
    {
        var me = HttpContext.RequireUser();
        if (await db.UserOutfits.Where(x => x.Id == id && x.UserId == me.Id && x.SourceBundleId == null && x.SourceHeadBundleId == null).ExecuteDeleteAsync() == 0) throw ApiException.BadRequest(4, "Outfit not found.");
        return new { success = true };
    }

    [HttpGet("/_h/avatar/v4/outfits/{id:long}/details")]
    public async Task<object> Details(long id)
    {
        var me = HttpContext.RequireUser();
        var o = await db.UserOutfits.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && (x.SourceBundleId == null && x.SourceHeadBundleId == null ? x.UserId == me.Id : db.UserAssets.Any(a => a.UserId == me.Id && (a.CatalogItemId == x.SourceBundleId || a.CatalogItemId == x.SourceHeadBundleId)))) ?? throw ApiException.BadRequest(4, "Outfit not found.");
        var items = await db.CatalogItems.AsNoTracking().Where(i => o.CatalogItemIds.Contains(i.Id)).ToListAsync();
        // A head outfit (a dynamic head bundle's, or a body bundle's head) is a "DynamicHead" outfit: the editor then swaps
        // only the head and mood and keeps the body, its colours and scales, as on Roblox.
        var headOutfit = o.SourceHeadBundleId != null
            || o.SourceBundleId is { } bundleId && await db.CatalogItems.AnyAsync(i => i.Id == bundleId && i.BundleType == 4);
        return new
        {
            outfitModel = new
            {
                id = o.Id, universeId = 0, name = o.Name, outfitType = headOutfit ? "DynamicHead" : "Avatar", isEditable = o.SourceBundleId == null && o.SourceHeadBundleId == null, moderationStatus = (string?)null,
                scale = new { height = o.Height, width = o.Width, head = o.Head, depth = o.Depth, proportion = o.Proportion, bodyType = o.BodyType },
                playerAvatarType = o.AvatarType, bodyColors = Colors(o, "Color"),
                assets = items.Select(i => new { id = i.Id, name = i.Name, assetType = new { id = i.AssetTypeId, name = AvatarController.TypeNames.GetValueOrDefault(i.AssetTypeId, "Unknown") }, currentVersionId = 0 }),
            },
            outfitConfigurations = new { },
        };
    }

    internal static Dictionary<string, string> Colors(UserOutfit o, string suffix) =>
        Parts.Select((p, i) => (p, i)).ToDictionary(x => x.p + suffix, x => (o.BodyColor3s is { Length: 6 } ? o.BodyColor3s[x.i] : AvatarEditorApiController.HexOf(o.BodyColorIds[x.i])));

    
    internal static async Task<List<object>> InventoryRows(AppDb db, long userId)
    {
        var rows = await db.UserOutfits.AsNoTracking().Where(o => o.UserId == userId && o.SourceBundleId == null && o.SourceHeadBundleId == null).OrderByDescending(o => o.UpdatedAt).ToListAsync();
        var ids = rows.SelectMany(o => o.CatalogItemIds).Distinct().ToList();
        var types = await db.CatalogItems.AsNoTracking().Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.AssetTypeId);
        return rows.Select(o => (object)new
        {
            itemId = o.Id, itemCategory = new { itemType = 2, itemSubType = 3 }, itemName = o.Name, availabilityStatus = "Available", acquisitionTime = o.CreatedAt,
            outfitDetail = new
            {
                playerAvatarType = o.AvatarType, bodyColor3s = Colors(o, "Color3"),
                scales = new { height = o.Height, width = o.Width, head = o.Head, depth = o.Depth, proportion = o.Proportion, bodyType = o.BodyType },
                assets = o.CatalogItemIds.Where(types.ContainsKey).Select(i => new { id = i, assetType = new { id = types[i], name = AvatarController.TypeNames.GetValueOrDefault(types[i], "Unknown") } }),
            },
        }).ToList();
    }
}
