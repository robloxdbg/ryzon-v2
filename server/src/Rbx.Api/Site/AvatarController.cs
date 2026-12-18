using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Controllers;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;


[ApiController]
public partial class AvatarController(AppDb db, AvatarRender render, IHttpClientFactory httpFactory) : ControllerBase
{
    internal static readonly Dictionary<int, string> TypeNames = new()
    {
        [1] = "Image", [92] = "ProfileBackground", [2] = "TShirt", [3] = "Audio", [10] = "Model", [13] = "Decal", [8] = "Hat", [11] = "Shirt", [12] = "Pants", [17] = "Head", [18] = "Face", [19] = "Gear", [27] = "Torso", [28] = "RightArm",
        [29] = "LeftArm", [30] = "LeftLeg", [31] = "RightLeg", [41] = "HairAccessory", [42] = "FaceAccessory", [43] = "NeckAccessory",
        [44] = "ShoulderAccessory", [45] = "FrontAccessory", [46] = "BackAccessory", [47] = "WaistAccessory", [79] = "DynamicHead",
        [48] = "ClimbAnimation", [49] = "DeathAnimation", [50] = "FallAnimation", [51] = "IdleAnimation", [52] = "JumpAnimation", [53] = "RunAnimation",
        [54] = "SwimAnimation", [55] = "WalkAnimation", [56] = "PoseAnimation", [61] = "EmoteAnimation", [64] = "TShirtAccessory", [65] = "ShirtAccessory",
        [66] = "PantsAccessory", [67] = "JacketAccessory", [68] = "SweaterAccessory", [69] = "ShortsAccessory", [70] = "LeftShoeAccessory",
        [71] = "RightShoeAccessory", [72] = "DressSkirtAccessory", [76] = "EyebrowAccessory", [77] = "EyelashAccessory", [78] = "MoodAnimation",
    };

    // v4: the avatar as an avatarModel (hex body colors), as Roblox's Edit Profile page reads it
    [HttpGet("/_h/avatar/v4/avatar/users/{id:long}")]
    public async Task<IActionResult> AvatarV4(long id)
    {
        if (!await db.Users.AnyAsync(u => u.Id == id)) return NotFound();
        var (a, worn) = await AvatarRender.StateAsync(db, id);
        string H(int c) => AvatarEditorApiController.HexOf(c);
        var (shirt, pants) = AvatarRender.DefaultClothing(a, worn.Select(w => w.Item));
        var dressed = new[] { (Id: shirt, Type: 11), (Id: pants, Type: 12) }.Where(d => d.Id is not null).Select(d => (Id: d.Id!.Value, d.Type));
        return Ok(new
        {
            avatarModel = new
            {
                scales = new { height = a.Height, width = a.Width, head = a.Head, depth = a.Depth, proportion = a.Proportion, bodyType = a.BodyType },
                playerAvatarType = a.AvatarType,
                bodyColors = new { headColor = H(a.HeadColorId), torsoColor = H(a.TorsoColorId), rightArmColor = H(a.RightArmColorId), leftArmColor = H(a.LeftArmColorId), rightLegColor = H(a.RightLegColorId), leftLegColor = H(a.LeftLegColorId) },
                assets = worn.Select(w => new { id = w.Item.Id, name = w.Item.Name, assetType = new { id = w.Item.AssetTypeId, name = TypeNames.GetValueOrDefault(w.Item.AssetTypeId, "Unknown") }, currentVersionId = 0L })
                    .Concat(dressed.Select(d => new { id = d.Id, name = d.Type == 11 ? "Default Shirt" : "Default Pants", assetType = new { id = d.Type, name = d.Type == 11 ? "Shirt" : "Pants" }, currentVersionId = 0L })),
            },
            // The emote wheel (the engine's GetHumanoidDescriptionFromUserId and the app's avatar editor read it here).
            avatarConfigurations = new { emotes = await AvatarEmotes.ListAsync(db, id) },
        });
    }

    [HttpGet("/_h/avatar/v1/avatar-fetch")]
    public Task<object> AvatarFetch([FromQuery] long userId) => Avatar(userId);

    [HttpGet("/_h/avatar/v1/users/{id:long}/avatar")]
    public async Task<object> Avatar(long id)
    {
        var (a, worn) = await AvatarRender.StateAsync(db, id);
        var (shirt, pants) = AvatarRender.DefaultClothing(a, worn.Select(w => w.Item));
        var dressed = new[] { (Id: shirt, Type: 11), (Id: pants, Type: 12) }.Where(d => d.Id is not null).Select(d => (Id: d.Id!.Value, d.Type));
        return new
        {
            scales = new { height = a.Height, width = a.Width, head = a.Head, depth = a.Depth, proportion = a.Proportion, bodyType = a.BodyType },
            playerAvatarType = a.AvatarType,
            bodyColors = new
            {
                headColorId = a.HeadColorId, torsoColorId = a.TorsoColorId, rightArmColorId = a.RightArmColorId,
                leftArmColorId = a.LeftArmColorId, rightLegColorId = a.RightLegColorId, leftLegColorId = a.LeftLegColorId,
            },
                                                                                                                                 
            assets = worn.Select(w => new { id = w.Item.Id, name = w.Item.Name, assetType = new { id = w.Item.AssetTypeId, name = TypeNames.GetValueOrDefault(w.Item.AssetTypeId, "Unknown") }, currentVersionId = 0 })
                .Concat(dressed.Select(d => new { id = d.Id, name = d.Type == 11 ? "Default Shirt" : "Default Pants", assetType = new { id = d.Type, name = d.Type == 11 ? "Shirt" : "Pants" }, currentVersionId = 0 })),
            resolvedAvatarType = a.AvatarType,
            assetAndAssetTypeIds = worn.Select(w => new { assetId = w.Item.Id, assetTypeId = w.Item.AssetTypeId }).Concat(dressed.Select(d => new { assetId = d.Id, assetTypeId = d.Type })),
            equippedGearVersionIds = Array.Empty<long>(),
            backpackGearVersionIds = Array.Empty<long>(),
            animationAssetIds = new { },
            defaultShirtApplied = shirt is not null, defaultPantsApplied = pants is not null, emotes = await AvatarEmotes.ListAsync(db, id),
        };
    }

    [HttpGet("/_h/avatar/v1/users/{id:long}/currently-wearing")]
    public async Task<object> CurrentlyWearing(long id) =>
        new { assetIds = await db.UserWornItems.AsNoTracking().Where(w => w.UserId == id).OrderBy(w => w.CatalogItemId).Select(w => w.CatalogItemId).ToListAsync() };

    

    [HttpGet("/_h/thumbnails/v1/users/avatar-3d")]
    public async Task<object> Avatar3d([FromQuery] long userId)
    {
        var url = await db.Users.AnyAsync(u => u.Id == userId) ? await render.Avatar3dUrl(db, userId) : null;
        return new { targetId = userId, state = url is null ? "Error" : "Completed", imageUrl = url, version = "TN3" };
    }

    [HttpGet("/_h/thumbnails/v1/users/avatar")]
    [HttpGet("/_h/thumbnails/v1/users/avatar-bust")]
    [HttpGet("/_h/thumbnails/v1/users/avatar-headshot")]
    public async Task<object> Avatar2d([FromQuery] string? userIds, [FromQuery] string? size, [FromQuery] bool isCircular = false)
    {
        var type = Request.Path.Value!.EndsWith("avatar") ? "Avatar" : "AvatarHeadshot";
        var ids = Ids(userIds);
        // a few faces (top bar, side menu) are worth waiting for: a Pending answer leaves the picture blank until the next page load
        var budget = AvatarRender.Start(TimeSpan.FromSeconds(type == "AvatarHeadshot" && ids.Count <= 3 ? 12 : 4));
        var known = await db.Users.Where(u => ids.Contains(u.Id)).Select(u => u.Id).ToListAsync();
        var px = AvatarRender.Size(size);
        var kind = type == "Avatar" ? "Avatar" : Request.Path.Value!.EndsWith("bust") ? "AvatarBust" : "AvatarHeadShot";
        // donator profile pictures replace the headshot (not the bust/full avatar); the app gets the still PNG
        var custom = kind == "AvatarHeadShot" ? await ProfilePictures.ProfilePictures.HeadshotsAsync(db, known, PlatformController.IsAppRequest(Request)) : [];
        var rendered = await render.Avatar2dUrls(db, known.Where(id => !custom.ContainsKey(id)).Select(id => (id, type, px)));
        var data = ids.Select(id => (custom.GetValueOrDefault(id) ?? rendered.GetValueOrDefault((id, type, px))) is { } url
            ? (object)new { targetId = id, state = "Completed", imageUrl = PlatformController.ClientImage(Request, url, kind, size ?? "150x150", isCircular), version = "TN3" }
            : new { targetId = id, state = budget.Deferred && known.Contains(id) ? "Pending" : "Error", imageUrl = (string?)null, version = "TN3" }).ToList();
        return new { data };
    }

    
    
    [HttpGet("/_h/thumbnails/v1/assets")]
    public async Task<object> Assets([FromQuery] string? assetIds, [FromQuery] string? size)
    {
        var budget = AvatarRender.Start(TimeSpan.FromSeconds(4));
        var ids = Ids(assetIds);
        var covers = await GroupImageStore.CoverThumbnailsAsync(db, ids);
        // Bundles are not assets; an id that only matches a game's root place gets the game icon.
        var hiddenDrops = await DropGate.HiddenForAsync(db, HttpContext);
        var items = await db.CatalogItems.AsNoTracking().Where(i => ids.Contains(i.Id) && !hiddenDrops.Contains(i.Id) && i.ItemType != ItemType.Bundle).ToDictionaryAsync(i => i.Id);
        foreach (var id in await LandingAssetsController.HeldFromAsync(HttpContext, db, items.Values)) items.Remove(id);
        var places = await db.Experiences.AsNoTracking().Where(e => ids.Contains(e.RootPlaceId)).Select(e => e.RootPlaceId).ToListAsync();
        var data = new List<object>();
        var missing = new List<long>();
        var studio = Request.Headers.UserAgent.ToString().Contains("Studio", StringComparison.OrdinalIgnoreCase);
        var px = AvatarRender.Size(size);
        var pictures = (await Task.WhenAll(items.Values.Where(i => !covers.ContainsKey(i.Id)).Select(async i => (i.Id, Url: await render.Item2dUrl(i, px))))).ToDictionary(x => x.Id, x => x.Url);
        var placeIcons = await GameMediaStore.PlaceIconsAsync(db, ids);
        foreach (var id in await PlacePermissions.HiddenAsync(HttpContext, db, placeIcons.Keys, byPlace: true)) placeIcons.Remove(id);
        foreach (var id in ids)
        {
            var it = items.GetValueOrDefault(id);
            var url = covers.GetValueOrDefault(id) ?? (it is null ? (places.Contains(id) ? placeIcons.GetValueOrDefault(id) ?? PlatformController.DefaultGameIcon : null) : pictures.GetValueOrDefault(id));
            if (url is null && it is null && !places.Contains(id) && studio) { missing.Add(id); continue; }
            data.Add(new { targetId = id, state = url is not null ? "Completed" : it?.SourceAssetId is null || it.AssetTypeId == ProfileBackgrounds.AssetType || budget.Deferred ? "Pending" : "Error", imageUrl = PlatformController.ClientImage(Request, url, "Asset", size ?? "150x150"), version = url is null ? null : "TN3" });
        }
        // Studio's Toolbox shows Roblox's own items: their pictures are Roblox's too.
        if (missing.Count > 0) data.AddRange(await RobloxAssetThumbs(missing, size));
        return new { data };
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<(long Id, string Size), (DateTime Until, object Entry)> RobloxThumbs = new();

    async Task<List<object>> RobloxAssetThumbs(List<long> ids, string? size)
    {
        var sz = size is { Length: <= 12 } && System.Text.RegularExpressions.Regex.IsMatch(size, "^[0-9]{2,4}x[0-9]{2,4}$") ? size : "150x150";
        var result = new List<object>();
        var ask = new List<long>();
        foreach (var id in ids)
            if (RobloxThumbs.TryGetValue((id, sz), out var e) && e.Until > DateTime.UtcNow) result.Add(e.Entry); else ask.Add(id);
        if (ask.Count == 0) return result;
        try
        {
            var c = httpFactory.CreateClient("cdn"); c.Timeout = TimeSpan.FromSeconds(10);
            using var doc = System.Text.Json.JsonDocument.Parse(await c.GetStringAsync($"https://thumbnails.roblox.com/v1/assets?assetIds={string.Join(',', ask)}&size={sz}&format=Png&isCircular=false"));
            if (RobloxThumbs.Count > 50_000) RobloxThumbs.Clear();
            foreach (var d in doc.RootElement.GetProperty("data").EnumerateArray())
            {
                var entry = new { targetId = d.GetProperty("targetId").GetInt64(), state = d.GetProperty("state").GetString(), imageUrl = d.TryGetProperty("imageUrl", out var u) ? u.GetString() : null, version = "TN3" };
                if (entry.state == "Completed") RobloxThumbs[(entry.targetId, sz)] = (DateTime.UtcNow.AddHours(1), entry);
                result.Add(entry);
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or KeyNotFoundException)
        {
            result.AddRange(ask.Select(id => (object)new { targetId = id, state = "Error", imageUrl = (string?)null, version = (string?)null }));
        }
        return result;
    }

    
    
    [HttpGet("/_h/thumbnails/v1/asset-thumbnail-animated")]
    public async Task<object> Animated([FromQuery] long assetId)
    {
        var it = await DropGate.HiddenForAsync(db, HttpContext, assetId) ? null : await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == assetId);
        string? url = null;
        if (it?.ItemType == ItemType.Bundle)
        {
            var parts = (await BundlesController.ContentsAsync(db, [assetId]))[assetId];
            var anim = parts.FirstOrDefault(p => p.AssetTypeId == 51) ?? parts.FirstOrDefault(p => p.AssetTypeId is >= 48 and <= 55);
            if (anim?.SourceAssetId is not null) url = await render.Animated3dUrl(new UserAvatar { AvatarType = "R15" }, parts, anim.SourceAssetId);
        }
        else if (it?.SourceAssetId is not null && it.AssetTypeId is >= 48 and <= 55)
            url = await render.Animated3dUrl(new UserAvatar { AvatarType = "R15" }, [], it.SourceAssetId);
        return new { targetId = assetId, state = url is null ? "Error" : "Completed", imageUrl = url, version = "TN3" };
    }

    
    [HttpGet("/_h/thumbnails/v1/users/outfit-3d")]
    public async Task<object> Outfit3d([FromQuery] long outfitId)
    {
        var o = await db.UserOutfits.AsNoTracking().FirstOrDefaultAsync(x => x.Id == outfitId);
        var url = o is null ? null : await render.Outfit3dUrl(db, o);
        return new { targetId = outfitId, state = url is null ? "Error" : "Completed", imageUrl = url, version = "TN3" };
    }

    [HttpGet("/_h/thumbnails/v1/assets-thumbnail-3d")]
    public async Task<object> Asset3d([FromQuery] long assetId)
    {
        var it = await DropGate.HiddenForAsync(db, HttpContext, assetId) ? null : await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == assetId);
        var url = it is null || (await LandingAssetsController.HeldFromAsync(HttpContext, db, [it])).Count > 0 ? null : await render.Item3dUrl(it);
        return new { targetId = assetId, state = url is null ? "Error" : "Completed", imageUrl = url, version = "TN3" };
    }

    
    [HttpGet("/thumbs/3d/{hash}")]
    public async Task<IActionResult> File(string hash)
    {
        if (!Hash().IsMatch(hash)) return NotFound();
        var f = await render.File(hash);
        if (f is null) return NotFound();
        Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        return File(f.Value.Body, f.Value.Type);
    }

    [GeneratedRegex("^[0-9a-f]{32}$")] private static partial Regex Hash();

    static List<long> Ids(string? s) => (s ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
        .Select(x => long.TryParse(x, out var v) ? v : 0).Where(x => x > 0).Distinct().Take(100).ToList();
}
