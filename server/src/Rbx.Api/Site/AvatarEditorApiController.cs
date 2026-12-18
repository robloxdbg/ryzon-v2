using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;






[ApiController]
public class AvatarEditorApiController(AppDb db) : ControllerBase
{
    static readonly string DataDir = Path.Combine(AppContext.BaseDirectory, "Site");
    static readonly Lazy<string> Rules = new(() => System.IO.File.ReadAllText(Path.Combine(DataDir, "avatar-rules.json")));
    internal static string RulesJson => Rules.Value;
    internal static string? RefinementTypeName(int assetTypeId) => RefinementTypeNames.GetValueOrDefault(assetTypeId);

    
    static readonly Lazy<Dictionary<int, string>> Bricks = new(() =>
        JsonNode.Parse(System.IO.File.ReadAllText(Path.Combine(DataDir, "brickcolors.json")))!.AsObject()
            .ToDictionary(kv => int.Parse(kv.Key), kv => kv.Value!["hex"]!.GetValue<string>().ToUpperInvariant()));

    internal static string HexOf(int brickColorId) => Hex(brickColorId);
    internal static int BrickOf(JsonElement v) => Brick(v);
    static string Hex(int brickColorId) => Bricks.Value.GetValueOrDefault(brickColorId, "A3A2A5");

    
    static int Brick(JsonElement v)
    {
        if (v.ValueKind == JsonValueKind.Number) return v.GetInt32();
        var s = (v.GetString() ?? "").TrimStart('#').ToUpperInvariant();
        if (int.TryParse(s, out var id) && s.Length < 6 && Bricks.Value.ContainsKey(id)) return id;
        var hit = Bricks.Value.FirstOrDefault(kv => kv.Value == s);
        if (hit.Value is not null) return hit.Key;
        if (s.Length != 6) return 194;
        int R(string h, int i) => Convert.ToInt32(h.Substring(i, 2), 16);
        return Bricks.Value.MinBy(kv => Math.Pow(R(kv.Value, 0) - R(s, 0), 2) + Math.Pow(R(kv.Value, 2) - R(s, 2), 2) + Math.Pow(R(kv.Value, 4) - R(s, 4), 2)).Key;
    }

    
    static readonly Dictionary<string, int[]> Categories = new(StringComparer.OrdinalIgnoreCase)
    {
        ["accessory"] = [8, 19, 41, 42, 43, 44, 45, 46, 47, 57, 58],
        ["clothing"] = [2, 11, 12, 64, 65, 66, 67, 68, 69, 70, 71, 72],
        ["bodyPart"] = [17, 18, 27, 28, 29, 30, 31, 76, 77, 79],
        ["animation"] = [48, 50, 51, 52, 53, 54, 55, 56, 61, 78],
    };

    static readonly HashSet<int> Wearable = JsonNode.Parse(Rules.Value)!["wearableAssetTypes"]!.AsArray()
        .Select(t => t!["id"]!.GetValue<int>()).ToHashSet();

    [HttpGet("/_h/avatar/v1/avatar-rules")]
    public ContentResult AvatarRules() => Content(Rules.Value, "application/json");

    
    [HttpGet("/_h/avatar/v1/avatar/metadata")]
    public IActionResult Metadata() => Content("{\"enableDefaultClothingMessage\":true,\"isAvatarScaleEmbeddedInTab\":true,\"isBodyTypeScaleOutOfTab\":true,\"scaleHeightIncrement\":0.05,\"scaleWidthIncrement\":0.05,\"scaleHeadIncrement\":0.05,\"scaleProportionIncrement\":0.05,\"scaleBodyTypeIncrement\":0.05,\"supportProportionAndBodyType\":true,\"showDefaultClothingMessageOnPageLoad\":true,\"areThreeDeeThumbsEnabled\":true,\"isAvatarWearingApiCallsLockingOnFrontendEnabled\":true,\"isOutfitHandlingOnFrontendEnabled\":true,\"isJustinUiChangesEnabled\":true,\"isCategoryReorgEnabled\":true,\"LCEnabledInEditorAndCatalog\":true,\"isLCCompletelyEnabled\":true}", "application/json");                                                        

    [HttpGet("/_h/apis/access-management/v1/feature-access")]
    public object FeatureAccess([FromQuery] string? featureNames) => new
    {
        features = (featureNames ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(f => new { featureName = f, access = "Granted", recourse = (object?)null, recourses = (object?)null, v2Recourses = (object?)null, shouldPrompt = true }),
    };


                                                                                                                                
    internal static JsonArray ThumbnailCustomizationsOf(UserAvatar? a)
    {
        try { return a?.ThumbnailCustomizations is { } s && JsonNode.Parse(s) is JsonArray arr ? arr : []; } catch (JsonException) { return []; }
    }

    [HttpGet("/_h/avatar/v1/avatar/thumbnail-customizations")]
    public async Task<object> ThumbnailCustomizations()
    {
        var me = HttpContext.RequireUser();
        return new { avatarThumbnailCustomizations = ThumbnailCustomizationsOf(await db.UserAvatars.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == me.Id)) };
    }

    [HttpPost("/_h/avatar/v1/avatar/thumbnail-customization")]
    public async Task<IActionResult> SetThumbnailCustomization([FromBody] JsonElement body)
    {
        var me = HttpContext.RequireUser();
        var type = body.TryGetProperty("thumbnailType", out var t) && t.TryGetInt32(out var ti) ? ti : 0;
        if (type is not (1 or 2)) return BadRequest(new { errors = new[] { new { code = 1, message = "Invalid thumbnail type." } } });
        long? emote = body.TryGetProperty("emoteAssetId", out var e) ? JsonIds.Id(e) : null;
        if (emote is long eid && !await db.UserAssets.AnyAsync(x => x.UserId == me.Id && x.CatalogItemId == eid))
            return BadRequest(new { errors = new[] { new { code = 2, message = "You do not own this emote." } } });
        var cam = body.TryGetProperty("camera", out var c) && c.ValueKind == JsonValueKind.Object ? c : default;
        double Num(string k, double def, double lo, double hi) => cam.ValueKind == JsonValueKind.Object && cam.TryGetProperty(k, out var v) && v.TryGetDouble(out var d) && double.IsFinite(d) ? Math.Clamp(d, lo, hi) : def;
        var entry = new JsonObject
        {
            ["thumbnailType"] = type,
            ["emoteAssetId"] = emote,
            // the moment of the emote the picture shows (seconds), as picked in the editor; none = its thumbnail keyframe
            ["emoteTime"] = emote is not null && body.TryGetProperty("emoteTime", out var et) && et.TryGetDouble(out var etv) && double.IsFinite(etv) ? Math.Clamp(etv, 0, 600) : null,
            ["camera"] = new JsonObject { ["fieldOfViewDeg"] = Num("fieldOfViewDeg", 30, 15, 70), ["yRotDeg"] = Num("yRotDeg", 0, -180, 180), ["distanceScale"] = Num("distanceScale", 1, 0.5, 2) },
        };
        var a = await AvatarRow(me.Id);
        var list = ThumbnailCustomizationsOf(a);
        foreach (var old in list.Where(x => x?["thumbnailType"]?.GetValue<int>() == type).ToList()) list.Remove(old);
        list.Add(entry);
        a.ThumbnailCustomizations = list.ToJsonString(); a.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return new JsonResult(new { });
    }

    [HttpDelete("/_h/avatar/v1/avatar/thumbnail-customization/{thumbnailType:int}")]
    public async Task<object> RevertThumbnailCustomization(int thumbnailType)
    {
        var me = HttpContext.RequireUser();
        var a = await AvatarRow(me.Id);
        var list = ThumbnailCustomizationsOf(a);
        foreach (var old in list.Where(x => x?["thumbnailType"]?.GetValue<int>() == thumbnailType).ToList()) list.Remove(old);
        a.ThumbnailCustomizations = list.Count == 0 ? null : list.ToJsonString(); a.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return new { };
    }

    
    [HttpPost("/_h/avatar/v1/avatar/redraw-thumbnail")]
    public object Redraw() { HttpContext.RequireUser(); return new { }; }

    

    async Task<UserAvatar> AvatarRow(long userId)
    {
        var a = await db.UserAvatars.FirstOrDefaultAsync(x => x.UserId == userId);
        if (a is null) { a = new UserAvatar { UserId = userId }; db.UserAvatars.Add(a); }
        return a;
    }

    [HttpGet("/_h/avatar/v4/avatar")]
    public async Task<object> GetV4()
    {
        var me = HttpContext.RequireUser();
        var (a, worn) = await AvatarRender.StateAsync(db, me.Id);
        return new
        {
            avatarModel = new
            {
                scales = new { height = a.Height, width = a.Width, head = a.Head, depth = a.Depth, proportion = a.Proportion, bodyType = a.BodyType },
                playerAvatarType = a.AvatarType,
                bodyColors = new
                {
                    headColor = Hex(a.HeadColorId), torsoColor = Hex(a.TorsoColorId), rightArmColor = Hex(a.RightArmColorId),
                    leftArmColor = Hex(a.LeftArmColorId), rightLegColor = Hex(a.RightLegColorId), leftLegColor = Hex(a.LeftLegColorId),
                },
                assets = worn.Where(w => w.Item.AssetTypeId != ProfileBackgrounds.AssetType).Select(w => new
                {
                    id = w.Item.Id, name = w.Item.Name,
                    assetType = new { id = w.Item.AssetTypeId, name = AvatarController.TypeNames.GetValueOrDefault(w.Item.AssetTypeId, "Unknown") },
                    currentVersionId = 0,
                    meta = w.Meta is null ? null : JsonNode.Parse(w.Meta),
                }),
            },
            avatarConfigurations = new { emotes = await AvatarEmotes.ListAsync(db, a.UserId), background = worn.Where(w => w.Item.AssetTypeId == ProfileBackgrounds.AssetType).Select(w => (long?)w.Item.Id).FirstOrDefault() is long bgId ? new { backgroundAsset = new { id = bgId } } : (object?)null, thumbnailCustomizations = ThumbnailCustomizationsOf(a), profileFrame = (object?)null },
        };
    }

    
    [HttpPatch("/_h/avatar/v4/avatar")]
    public async Task<object> PatchV4([FromBody] JsonElement body)
    {
        var me = HttpContext.RequireUser();
        if (!body.TryGetProperty("avatarDefinition", out var def)) return new { };
        var a = await AvatarRow(me.Id);
                                                                                                        
        var background = await db.UserWornItems.Where(w => w.UserId == me.Id && db.CatalogItems.Any(i => i.Id == w.CatalogItemId && i.AssetTypeId == ProfileBackgrounds.AssetType))
            .Select(w => (long?)w.CatalogItemId).FirstOrDefaultAsync();
        if (def.TryGetProperty("updateAvatarModel", out var m))
        {
            if (m.TryGetProperty("playerAvatarType", out var t) && t.GetString() is "R6" or "R15") a.AvatarType = t.GetString()!;
            if (m.TryGetProperty("bodyColors", out var c)) ApplyColors(a, c, "Color");
            if (m.TryGetProperty("scales", out var s)) ApplyScales(a, s);
            if (m.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                var ids = assets.EnumerateArray().Select(x => x.GetProperty("id").GetInt64()).Where(x => x != background).ToList();
                if (background is long keep) ids.Add(keep);
                await SetWearing(me.Id, ids);
            }
        }
                                                                                                             
        // The emote wheel: the editor sends the whole wheel after each equip or unequip.
        if (def.TryGetProperty("updateAvatarConfig", out var emoteCfg) && emoteCfg.ValueKind == JsonValueKind.Object
            && emoteCfg.TryGetProperty("emoteRequestModels", out var emoteModels))
            await AvatarEmotes.ReplaceAsync(db, me.Id, emoteModels);
        if (def.TryGetProperty("updateAvatarConfig", out var cfg) && cfg.ValueKind == JsonValueKind.Object && cfg.TryGetProperty("backgroundRequestModel", out var req))
        {
            long? want = req.ValueKind == JsonValueKind.Object && req.TryGetProperty("id", out var wid) ? JsonIds.Id(wid) : null;
            if (want is > 0)
            {
                var item = await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == want && i.AssetTypeId == ProfileBackgrounds.AssetType && i.TakenDownAt == null)
                    ?? throw ApiException.BadRequest(1, "That is not a profile background.");
                if (!await db.UserAssets.AnyAsync(x => x.UserId == me.Id && x.CatalogItemId == item.Id)) throw ApiException.BadRequest(2, "You do not own that background.");
            }
            await db.UserWornItems.Where(w => w.UserId == me.Id && db.CatalogItems.Any(i => i.Id == w.CatalogItemId && i.AssetTypeId == ProfileBackgrounds.AssetType)).ExecuteDeleteAsync();
            if (want is > 0) db.UserWornItems.Add(new UserWornItem { UserId = me.Id, CatalogItemId = want.Value });
        }
        a.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return new { success = true };
    }

    [HttpPost("/_h/avatar/v1/avatar/set-body-colors")]
    public async Task<object> SetBodyColors([FromBody] JsonElement body)
    {
        var me = HttpContext.RequireUser();
        var a = await AvatarRow(me.Id); ApplyColors(a, body, "ColorId"); await db.SaveChangesAsync();
        return new { success = true };
    }

    static void ApplyColors(UserAvatar a, JsonElement c, string suffix)
    {
        int? Get(string part) => c.TryGetProperty(part + suffix, out var v) ? Brick(v) : null;
        a.HeadColorId = Get("head") ?? a.HeadColorId; a.TorsoColorId = Get("torso") ?? a.TorsoColorId;
        a.RightArmColorId = Get("rightArm") ?? a.RightArmColorId; a.LeftArmColorId = Get("leftArm") ?? a.LeftArmColorId;
        a.RightLegColorId = Get("rightLeg") ?? a.RightLegColorId; a.LeftLegColorId = Get("leftLeg") ?? a.LeftLegColorId;
    }

    static void ApplyScales(UserAvatar a, JsonElement s)
    {
        var r = JsonNode.Parse(Rules.Value)!["scales"]!;
        double Clamp(string k, double v, double cur) => r[k] is { } b ? Math.Clamp(v, b["min"]!.GetValue<double>(), b["max"]!.GetValue<double>()) : cur;
        double? Get(string k) => s.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
        if (Get("height") is { } h) a.Height = Clamp("height", h, a.Height);
        if (Get("width") is { } w) a.Width = Clamp("width", w, a.Width);
        if (Get("head") is { } hd) a.Head = Clamp("head", hd, a.Head);
        if (Get("depth") is { } d) a.Depth = Math.Clamp(d, 0.5, 1.5);
        if (Get("proportion") is { } p) a.Proportion = Clamp("proportion", p, a.Proportion);
        if (Get("bodyType") is { } bt) a.BodyType = Clamp("bodyType", bt, a.BodyType);
    }

    
    
    static readonly Dictionary<int, string> RefinementTypeNames = new() { [8] = "Hat", [42] = "FaceAccessory", [43] = "NeckAccessory", [44] = "ShoulderAccessory", [45] = "FrontAccessory", [46] = "BackAccessory" };

                                                                                                                                                                                                   
    internal static string? ClampMeta(int assetTypeId, JsonElement meta)
    {
        if (meta.ValueKind != JsonValueKind.Object || !RefinementTypeNames.TryGetValue(assetTypeId, out var typeName)) return null;
        var rules = JsonNode.Parse(Rules.Value)!;
        var lo = rules["accessoryRefinementLowerBounds"]![typeName]!; var hi = rules["accessoryRefinementUpperBounds"]![typeName]!;
        var o = new JsonObject(); var adjusted = false;
        foreach (var (group, suffix, neutral) in new[] { ("position", "Position", 0.0), ("rotation", "Rotation", 0.0), ("scale", "Scale", 1.0) })
        {
            if (!meta.TryGetProperty(group, out var g) || g.ValueKind != JsonValueKind.Object) continue;
            var v = new JsonObject();
            foreach (var axis in new[] { "X", "Y", "Z" })
            {
                var raw = g.TryGetProperty(axis, out var n) && n.TryGetDouble(out var d) && double.IsFinite(d) ? d : neutral;
                var key = axis.ToLowerInvariant() + suffix;
                var x = Math.Round(Math.Clamp(raw, lo[group]![key]!.GetValue<double>(), hi[group]![key]!.GetValue<double>()), 4);
                if (x != neutral) adjusted = true;
                v[axis] = x;
            }
            o[group] = v;
        }
        if (!adjusted) return null;
        o["version"] = 1;
        return o.ToJsonString();
    }

    async Task SetWearing(long userId, List<long> ids, Dictionary<long, JsonElement>? metas = null)
    {
        // Only what the user owns: every save path ends here, and outfits and the editor's inventory trust worn items.
        var items = await db.CatalogItems.AsNoTracking().Where(i => ids.Contains(i.Id) && db.UserAssets.Any(a => a.UserId == userId && a.CatalogItemId == i.Id)).ToDictionaryAsync(i => i.Id);
        var previous = await db.UserWornItems.AsNoTracking().Where(w => w.UserId == userId && w.Meta != null).ToDictionaryAsync(w => w.CatalogItemId, w => w.Meta);
        var max = JsonNode.Parse(Rules.Value)!["wearableAssetTypes"]!.AsArray().ToDictionary(t => t!["id"]!.GetValue<int>(), t => t!["maxNumber"]!.GetValue<int>());
        // A classic face (18) and a dynamic head (79) can't both show: the one just put on replaces the other.
        if (items.Values.Any(i => i.AssetTypeId == 18) && items.Values.Any(i => i.AssetTypeId == 79))
        {
            var faces = items.Values.Where(i => i.AssetTypeId == 18).Select(i => i.Id).ToList();
            var faceWorn = await db.UserWornItems.AnyAsync(w => w.UserId == userId && faces.Contains(w.CatalogItemId));
            foreach (var i in items.Values.Where(i => i.AssetTypeId == (faceWorn ? 18 : 79)).ToList()) items.Remove(i.Id);
        }
        var keep = new List<long>(); var count = new Dictionary<int, int>();
        foreach (var id in Enumerable.Reverse(ids).Distinct())
        {
            if (!items.TryGetValue(id, out var it) || !max.TryGetValue(it.AssetTypeId, out var n)) continue;
            if (count.GetValueOrDefault(it.AssetTypeId) >= n) continue;
            count[it.AssetTypeId] = count.GetValueOrDefault(it.AssetTypeId) + 1; keep.Add(id);
        }
        await db.UserWornItems.Where(w => w.UserId == userId).ExecuteDeleteAsync();
        db.UserWornItems.AddRange(keep.Select(id => new UserWornItem
        {
            UserId = userId, CatalogItemId = id,
            Meta = metas is not null && metas.TryGetValue(id, out var m) ? ClampMeta(items[id].AssetTypeId, m) : previous.GetValueOrDefault(id),
        }));
    }

    [HttpPost("/_h/avatar/v1/avatar/assets/{id:long}/wear")]
    public async Task<object> Wear(long id)
    {
        var me = HttpContext.RequireUser();
        var current = await db.UserWornItems.Where(w => w.UserId == me.Id).Select(w => w.CatalogItemId).ToListAsync();
        await SetWearing(me.Id, [.. current, id]); await db.SaveChangesAsync();
        return new { success = true };
    }

    [HttpPost("/_h/avatar/v1/avatar/assets/{id:long}/remove")]
    public async Task<object> Remove(long id)
    {
        var me = HttpContext.RequireUser();
        await db.UserWornItems.Where(w => w.UserId == me.Id && w.CatalogItemId == id).ExecuteDeleteAsync();
        return new { success = true };
    }

    

    
    [HttpPost("/_h/avatar/v2/avatar/set-wearing-assets")]
    [HttpPost("/_h/avatar/v1/avatar/set-wearing-assets")]
    public async Task<object> SetWearingAssets([FromBody] JsonElement body)
    {
        var me = HttpContext.RequireUser();
        JsonElement a = default;
        var hasAssets = body.ValueKind == JsonValueKind.Object && body.TryGetProperty("assets", out a) && a.ValueKind == JsonValueKind.Array;
        var list = hasAssets
            ? a.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Object && x.TryGetProperty("id", out var i) ? JsonIds.Id(i) : null).OfType<long>().ToList()
            : JsonIds.Ids(body, "assetIds", 100);
        Dictionary<long, JsonElement>? metas = null;
        if (hasAssets)
            foreach (var x in a.EnumerateArray())
                if (x.ValueKind == JsonValueKind.Object && x.TryGetProperty("meta", out var meta) && x.TryGetProperty("id", out var i) && JsonIds.Id(i) is long id)
                    (metas ??= [])[id] = meta.Clone();
        await SetWearing(me.Id, list.Take(100).ToList(), metas); await db.SaveChangesAsync();
        var worn = await db.UserWornItems.Where(w => w.UserId == me.Id).Select(w => w.CatalogItemId).ToListAsync();
        var invalid = list.Except(worn).ToList();
        return new { success = true, invalidAssetIds = invalid, invalidAssets = invalid.Select(id => new { id }) };
    }

    
    [HttpPost("/_h/avatar/v2/avatar/set-body-colors")]
    public async Task<object> SetBodyColorsV2([FromBody] JsonElement body)
    {
        var me = HttpContext.RequireUser();
        if (body.ValueKind != JsonValueKind.Object) throw ApiException.BadRequest(1, "Invalid request.");
        var row = await AvatarRow(me.Id);
        ApplyColors(row, body, body.TryGetProperty("headColor3", out _) || body.TryGetProperty("torsoColor3", out _) ? "Color3" : "ColorId");
        await db.SaveChangesAsync();
        return new { success = true };
    }

    [HttpPost("/_h/avatar/v1/avatar/set-scales")]
    [HttpPost("/_h/avatar/v2/avatar/set-scales")]
    public async Task<object> SetScalesClient([FromBody] JsonElement body)
    {
        var me = HttpContext.RequireUser();
        if (body.ValueKind != JsonValueKind.Object) throw ApiException.BadRequest(1, "Invalid request.");
        ApplyScales(await AvatarRow(me.Id), body); await db.SaveChangesAsync();
        return new { success = true };
    }

    [HttpPost("/_h/avatar/v1/avatar/set-player-avatar-type")]
    [HttpPost("/_h/avatar/v2/avatar/set-player-avatar-type")]
    public async Task<object> SetAvatarType([FromBody] JsonElement body)
    {
        var me = HttpContext.RequireUser();
        var value = body.ValueKind == JsonValueKind.Object && body.TryGetProperty("playerAvatarType", out var t) ? t.ToString() : "";
        var type = value is "3" or "2" || value.Equals("R15", StringComparison.OrdinalIgnoreCase) ? "R15" : value is "1" || value.Equals("R6", StringComparison.OrdinalIgnoreCase) ? "R6"
            : throw ApiException.BadRequest(2, "Unknown avatar type.");
        (await AvatarRow(me.Id)).AvatarType = type; await db.SaveChangesAsync();
        return new { success = true };
    }

    

    
    
    [HttpGet("/_h/avatar/v1/avatar-inventory")]
    public async Task<object> Inventory([FromQuery] string? sortOption, [FromQuery] int pageLimit = 50, [FromQuery] string? pageToken = null, [FromQuery] string? category = null)
    {
        var me = HttpContext.RequireUser();
        var types = new HashSet<int>(); var wantsAssets = true; var anyFilter = false;
        for (var i = 0; i < 20; i++)
        {
            var it = Request.Query[$"itemCategories[{i}].ItemType"].ToString(); var st = Request.Query[$"itemCategories[{i}].ItemSubType"].ToString();
            if (it.Length == 0) break;
            anyFilter = true;
            // The phone app writes the type in lower case ("asset", "outfit").
            if ((it == "1" || it.Equals("Asset", StringComparison.OrdinalIgnoreCase)) && int.TryParse(st, out var t)) types.Add(t);
        }
        var wantsCreations = false; var wantsPurchased = false; var wantsHeads = false;
        for (var i = 0; i < 20; i++)
        {
            var it = Request.Query[$"itemCategories[{i}].ItemType"].ToString(); if (it.Length == 0) break;
            if (it == "2" || it.Equals("Outfit", StringComparison.OrdinalIgnoreCase)) {
                var subType = Request.Query[$"itemCategories[{i}].ItemSubType"].ToString();
                if (subType == "3") wantsCreations = true;
                if (subType == "1") wantsPurchased = true;
                if (subType == "2") wantsHeads = true;
            }
        }
        if (anyFilter && types.Count == 0) wantsAssets = false;
        if ((wantsCreations || wantsPurchased || wantsHeads) && !wantsAssets)
        {
            var created = new List<object>();
            if (wantsPurchased) created.AddRange(await PurchasedBundleOutfits.InventoryRowsAsync(db, me.Id));
            if (wantsHeads) created.AddRange(await PurchasedBundleOutfits.InventoryRowsAsync(db, me.Id, heads: true));
            if (wantsCreations) created.AddRange(await AvatarOutfitsController.InventoryRows(db, me.Id));
            var skipC = int.TryParse(pageToken, out var pc) ? Math.Max(0, pc) : 0; var takeC = Math.Clamp(pageLimit, 1, 100);
            return new { avatarInventoryItems = created.Skip(skipC).Take(takeC), nextPageToken = created.Count > skipC + takeC ? (skipC + takeC).ToString() : null };
        }
        if (category is not null && Categories.TryGetValue(category, out var cat)) types.UnionWith(cat);
        var blacklist = Request.Query["subTypeBlacklist"].SelectMany(s => (s ?? "").Split(',')).Select(s => int.TryParse(s, out var v) ? v : -1).ToHashSet();
        if (!wantsAssets) return new { avatarInventoryItems = Array.Empty<object>(), nextPageToken = (string?)null };

        var owned = await db.UserAssets.AsNoTracking().Where(x => x.UserId == me.Id).Select(x => new { x.Item, At = x.AcquiredAt }).ToListAsync();
        var worn = await db.UserWornItems.AsNoTracking().Where(x => x.UserId == me.Id).Select(x => x.Item).ToListAsync();
        var rows = owned.Select(o => (o.Item, o.At)).Concat(worn.Where(w => owned.All(o => o.Item.Id != w.Id)).Select(w => (w, DateTime.UnixEpoch)))
            .Where(r => Wearable.Contains(r.Item1.AssetTypeId) && (types.Count == 0 || types.Contains(r.Item1.AssetTypeId)) && !blacklist.Contains(r.Item1.AssetTypeId));
        
        var wornIds = worn.Select(w => w.Id).ToHashSet();
        var ordered = sortOption is "2" or "recentEquipped"
            ? rows.OrderByDescending(r => wornIds.Contains(r.Item1.Id)).ThenByDescending(r => r.Item2).ThenByDescending(r => r.Item1.Id)
            : rows.OrderByDescending(r => r.Item2).ThenByDescending(r => r.Item1.Id);
        var skip = int.TryParse(pageToken, out var p) ? p : 0; var take = Math.Clamp(pageLimit, 1, 100);
        var page = ordered.Skip(skip).Take(take + 1).ToList();
        return new
        {
            avatarInventoryItems = page.Take(take).Select(r => new
            {
                itemId = r.Item1.Id, itemCategory = new { itemType = 1, itemSubType = r.Item1.AssetTypeId }, itemName = r.Item1.Name,
                availabilityStatus = "Available", acquisitionTime = r.Item2 == DateTime.UnixEpoch ? (DateTime?)null : r.Item2,
            }),
            nextPageToken = page.Count > take ? (skip + take).ToString() : null,
        };
    }
}
