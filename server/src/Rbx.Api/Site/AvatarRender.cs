using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;






public class AvatarRender(IHttpClientFactory http, IConfiguration cfg, ILogger<AvatarRender> log, CreatorStore store)
{
    string Base => (cfg["Render:Url"] ?? "http://127.0.0.1:5098").TrimEnd('/');

    public static async Task<(UserAvatar Avatar, List<(CatalogItem Item, string? Meta)> Worn)> StateAsync(AppDb db, long userId)
    {
        var av = await db.UserAvatars.AsNoTracking().FirstOrDefaultAsync(a => a.UserId == userId) ?? new UserAvatar { UserId = userId };
        var worn = await db.UserWornItems.AsNoTracking().Where(w => w.UserId == userId).OrderBy(w => w.CatalogItemId).Select(w => new { w.Item, w.Meta }).ToListAsync();
        return (av, worn.Select(w => (w.Item, w.Meta)).ToList());
    }

                                                                                                                                                   
    public static Dictionary<long, string> Metas(IEnumerable<(CatalogItem Item, string? Meta)> worn) =>
        worn.Where(w => w.Meta is not null && w.Item.SourceAssetId is not null).GroupBy(w => w.Item.SourceAssetId!.Value).ToDictionary(g => g.Key, g => g.First().Meta!);

    
    static readonly long[] DefaultShirts = [855776103, 855760101, 855766176, 855777286, 855768342, 855779323, 855773575, 855778084];
    static readonly long[] DefaultPants = [855783877, 855780360, 855781078, 855782781, 855781508, 855785499, 855782253, 855784936];

    
    
    
    public static (long? Shirt, long? Pants) DefaultClothing(UserAvatar a, IEnumerable<CatalogItem> worn)
    {
        if (a.UserId <= 0) return (null, null);
        var types = worn.Select(i => i.AssetTypeId).ToHashSet();
        if (types.Any(t => t is >= 27 and <= 31 or >= 41 and <= 49 or >= 61 and <= 72)) return (null, null);
        var pick = (int)(a.UserId % DefaultShirts.Length);
        long? pants = !types.Contains(12) && a.LeftLegColorId == a.TorsoColorId && a.RightLegColorId == a.TorsoColorId ? DefaultPants[pick] : null;
        long? shirt = !types.Contains(11) && a.TorsoColorId == a.HeadColorId ? DefaultShirts[pick] : null;
        return (shirt, pants);
    }

    
    public static IEnumerable<(long Id, int Type)> Assets(UserAvatar a, IEnumerable<CatalogItem> worn)
    {
        var list = worn.ToList();
        var (shirt, pants) = DefaultClothing(a, list);
        
        foreach (var i in list) if (i.SourceAssetId is { } id && i.AssetTypeId != ProfileBackgrounds.AssetType) yield return (id, i.AssetTypeId);
        if (shirt is { } s) yield return (s, 11);
        if (pants is { } p) yield return (p, 12);
    }

    
    
    public static object Description(UserAvatar a, IEnumerable<CatalogItem> worn, string[]? bodyColor3s = null, IReadOnlyDictionary<long, string>? metas = null) => new
    {
        playerAvatarType = a.AvatarType,
        scales = new { height = a.Height, width = a.Width, head = a.Head, depth = a.Depth, proportion = a.Proportion, bodyType = a.BodyType },
        bodyColors = bodyColor3s is { Length: 6 }
            ? (object)new
            {
                headColor3 = bodyColor3s[0], torsoColor3 = bodyColor3s[1], rightArmColor3 = bodyColor3s[2],
                leftArmColor3 = bodyColor3s[3], rightLegColor3 = bodyColor3s[4], leftLegColor3 = bodyColor3s[5],
            }
            : new
            {
                headColorId = a.HeadColorId, torsoColorId = a.TorsoColorId, rightArmColorId = a.RightArmColorId,
                leftArmColorId = a.LeftArmColorId, rightLegColorId = a.RightLegColorId, leftLegColorId = a.LeftLegColorId,
            },
        assets = Assets(a, worn).Select(i => new { id = i.Id, assetType = new { id = i.Type }, meta = metas is not null && metas.TryGetValue(i.Id, out var m) ? System.Text.Json.Nodes.JsonNode.Parse(m) : null }),
    };

    static bool? clothingTexture; static DateTime clothingTextureChecked;
    async Task<bool> SupportsClothingTextureAsync()
    {
        if (clothingTexture is { } known && DateTime.UtcNow - clothingTextureChecked < TimeSpan.FromMinutes(5)) return known;
        clothingTextureChecked = DateTime.UtcNow;
        try
        {
            var c = http.CreateClient("render"); c.Timeout = TimeSpan.FromSeconds(10);
            using var res = await c.GetAsync(Base + "/health");
            using var doc = JsonDocument.Parse(res.IsSuccessStatusCode ? await res.Content.ReadAsStringAsync() : "{}");
            clothingTexture = doc.RootElement.TryGetProperty("clothingTexture", out var flag) && flag.ValueKind == JsonValueKind.True;
        }
        catch (Exception e) { log.LogDebug("render health: {Msg}", e.Message); clothingTexture = false; }
        return clothingTexture.Value;
    }

    // A thumbnail request's time budget for renders. Roblox answers thumbnails at once ("Pending" while one is being made, and
    // the page asks again); waiting for the renderer instead held whole batches for up to a minute and they failed with 502 at
    // the proxy's 30 s. A render still running when the budget is spent goes on in the background (the renderer keeps its
    // results, so the next ask gets it) and the request is marked Deferred so the endpoint answers Pending instead of Error.
    public sealed class Budget { public DateTime Until; public bool Deferred; }
    public static readonly AsyncLocal<Budget?> Within = new();

    public static Budget Start(TimeSpan time)
    {
        var budget = new Budget { Until = DateTime.UtcNow + time };
        Within.Value = budget;
        return budget;
    }

    async Task<string?> Post(string path, object body)
    {
        var work = PostNow(path, body);
        if (Within.Value is not { } budget) return await work;
        var left = budget.Until - DateTime.UtcNow;
        if (left > TimeSpan.Zero) await Task.WhenAny(work, Task.Delay(left));
        if (work.IsCompleted) return await work;
        budget.Deferred = true;
        return null;
    }

    async Task<string?> PostNow(string path, object body)
    {
        try
        {
            var c = http.CreateClient("render"); c.Timeout = TimeSpan.FromSeconds(60);
            using var res = await c.PostAsJsonAsync(Base + path, body);
            if (!res.IsSuccessStatusCode) { log.LogWarning("render {Path}: {Status} {Body}", path, res.StatusCode, await res.Content.ReadAsStringAsync()); return null; }
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            return doc.RootElement.GetProperty("hash").GetString();
        }
        catch (Exception e) { log.LogWarning("render {Path} failed: {Msg}", path, e.Message); return null; }
    }

    public async Task<string?> Avatar3dUrl(AppDb db, long userId)
    {
        var (a, worn) = await StateAsync(db, userId);
        var h = await Post("/v1/avatar-3d", new { description = Description(a, worn.Select(w => w.Item), metas: Metas(worn)) });
        return h is null ? null : "/thumbs/3d/" + h;
    }

    
    // Many avatars at once (thumbnail batches, friends lists): the avatars and worn items in two queries, the emotes of
    // their thumbnail poses in one more, then the renderer asked for all of them in parallel (it memoizes renders).
    public async Task<Dictionary<(long UserId, string Type, int Size), string?>> Avatar2dUrls(AppDb db, IEnumerable<(long UserId, string Type, int Size)> wanted)
    {
        var asks = wanted.Distinct().ToList();
        var result = new Dictionary<(long, string, int), string?>();
        if (asks.Count == 0) return result;
        var ids = asks.Select(a => a.UserId).Distinct().ToList();
        var avatars = await db.UserAvatars.AsNoTracking().Where(a => ids.Contains(a.UserId)).ToDictionaryAsync(a => a.UserId);
        var worn = (await db.UserWornItems.AsNoTracking().Where(w => ids.Contains(w.UserId)).OrderBy(w => w.CatalogItemId).Select(w => new { w.UserId, w.Item, w.Meta }).ToListAsync())
            .GroupBy(w => w.UserId).ToDictionary(g => g.Key, g => g.Select(w => (w.Item, w.Meta)).ToList());
        var poses = asks.ToDictionary(a => a, a =>
        {
            var c = AvatarEditorApiController.ThumbnailCustomizationsOf(avatars.GetValueOrDefault(a.UserId))
                .FirstOrDefault(x => x?["thumbnailType"]?.GetValue<int>() == (a.Type == "AvatarHeadshot" ? 1 : 2));
            return c?.DeepClone();
        });
        var emoteIds = poses.Values.Select(c => c?["emoteAssetId"]?.GetValue<long>()).OfType<long>().Distinct().ToList();
        var emotes = emoteIds.Count == 0 ? new Dictionary<long, long?>()
            : await db.CatalogItems.AsNoTracking().Where(i => emoteIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.SourceAssetId);
        var hashes = await Task.WhenAll(asks.Select(a =>
        {
            var av = avatars.GetValueOrDefault(a.UserId) ?? new UserAvatar { UserId = a.UserId };
            var items = worn.GetValueOrDefault(a.UserId) ?? [];
            var customization = poses[a];
            if (customization?["emoteAssetId"]?.GetValue<long>() is long emoteItem) customization["emoteSourceAssetId"] = emotes.GetValueOrDefault(emoteItem);
            return Post("/v1/avatar-2d", new { description = Description(av, items.Select(w => w.Item), metas: Metas(items)), type = a.Type, size = a.Size, customization });
        }));
        for (var i = 0; i < asks.Count; i++) result[asks[i]] = hashes[i] is null ? null : "/thumbs/3d/" + hashes[i];
        return result;
    }

    public async Task<string?> Avatar2dUrl(AppDb db, long userId, string type, int size)
    {
        var (a, worn) = await StateAsync(db, userId);
        var customization = AvatarEditorApiController.ThumbnailCustomizationsOf(a)
            .FirstOrDefault(x => x?["thumbnailType"]?.GetValue<int>() == (type == "AvatarHeadshot" ? 1 : 2));
        if (customization?["emoteAssetId"]?.GetValue<long>() is long emoteItem)
            customization["emoteSourceAssetId"] = await db.CatalogItems.AsNoTracking().Where(i => i.Id == emoteItem).Select(i => i.SourceAssetId).FirstOrDefaultAsync();
        var h = await Post("/v1/avatar-2d", new { description = Description(a, worn.Select(w => w.Item), metas: Metas(worn)), type, size, customization });
        return h is null ? null : "/thumbs/3d/" + h;
    }

    
    
    static async Task<(UserAvatar Avatar, List<CatalogItem> Items, string[]? Colors)> OutfitStateAsync(AppDb db, UserOutfit o)
    {
        var a = new UserAvatar { AvatarType = o.AvatarType, HeadColorId = o.BodyColorIds[0], TorsoColorId = o.BodyColorIds[1], RightArmColorId = o.BodyColorIds[2],
            LeftArmColorId = o.BodyColorIds[3], RightLegColorId = o.BodyColorIds[4], LeftLegColorId = o.BodyColorIds[5],
            Height = o.Height, Width = o.Width, Head = o.Head, Depth = o.Depth,
            Proportion = o.Proportion, BodyType = o.BodyType };
        var items = await db.CatalogItems.AsNoTracking().Where(i => o.CatalogItemIds.Contains(i.Id)).OrderBy(i => i.Id).ToListAsync();
        return (a, items, o.BodyColor3s);
    }

    
    public async Task<string?> Outfit2dUrl(AppDb db, UserOutfit o, int size, bool bundle = false)
    {
        var (a, items, colors) = await OutfitStateAsync(db, o);
        var h = await Post("/v1/avatar-2d", new { description = Description(a, items, colors), type = "Avatar", size, bundle });
        return h is null ? null : "/thumbs/3d/" + h;
    }

    
    public async Task<string?> Outfit3dUrl(AppDb db, UserOutfit o)
    {
        var (a, items, colors) = await OutfitStateAsync(db, o);
        var h = await Post("/v1/avatar-3d", new { description = Description(a, items, colors) });
        return h is null ? null : "/thumbs/3d/" + h;
    }

    
    public async Task<string?> ImageUrl(long imageAssetId)
    {
        var h = await Post("/v1/image", new { assetId = imageAssetId.ToString() });
        return h is null ? null : "/thumbs/3d/" + h;
    }

    
    public async Task<string?> Avatar2dFromItems(UserAvatar a, IEnumerable<CatalogItem> items, int size, bool bundle = false)
    {
        var list = items.Where(i => i.SourceAssetId is not null).ToList(); if (list.Count == 0) return null;
        var h = await Post("/v1/avatar-2d", new { description = Description(a, list), type = "Avatar", size, bundle });
        return h is null ? null : "/thumbs/3d/" + h;
    }

    
    public async Task<string?> Animated3dUrl(UserAvatar a, IEnumerable<CatalogItem> items, long? animation)
    {
        var list = items.Where(i => i.SourceAssetId is not null).ToList();
        var h = await Post("/v1/animated-3d", new { description = Description(a, list), animation });
        return h is null ? null : "/thumbs/3d/" + h;
    }

    
    public Task<string?> Avatar3dFromDescription(object description) => Post("/v1/avatar-3d", new { description });

    
    public Task<string?> Avatar2dFromDescription(object description, int size) => Post("/v1/avatar-2d", new { description, type = "Avatar", size });

    
    public async Task<string?> Item2dUrl(CatalogItem item, int size)
    {
        if (item.AssetTypeId == ProfileBackgrounds.AssetType)
        {
            var imageId = ProfileBackgrounds.ImageAssetId(item.Id);
            var file = CreatorUploadController.FileOf(store, imageId);
            if (System.IO.File.Exists(file) && new FileInfo(file).Length > 0) return $"/uploaded-assets/{imageId}";
            return null;                                                                                                         
        }
        if (item.Source == RowSource.User)
        {
            if (item.AssetTypeId == 3)
            {
                var audio = await Post("/v1/asset-2d", new { assetId = item.Id.ToString(), assetTypeId = 3, size });
                return audio is null ? null : "/thumbs/3d/" + audio;
            }
            var file = CreatorUploadController.FileOf(store, item.Id);
            long? textureId = null;
            if (System.IO.File.Exists(file) && new FileInfo(file).Length >= 4)
            {
                var head = new byte[4];
                using (var fs = System.IO.File.OpenRead(file)) fs.ReadExactly(head, 0, 4);
                if (head is [0x89, 0x50, 0x4E, 0x47] or [0xFF, 0xD8, 0xFF, _]) textureId = item.Id;
                // The first id inside a hat or accessory model is its mesh or texture, not a picture of it: those are rendered below.
                else if (item.AssetTypeId is not (8 or >= 41 and <= 47 or >= 64 and <= 72))
                {
                    var m = System.Text.RegularExpressions.Regex.Match(System.IO.File.ReadAllText(file), @"rbxassetid://(\d+)");
                    if (long.TryParse(m.Groups[1].Value, out var named)) textureId = named;
                }
            }
            if (textureId is not { } tex)
            {
                // a copy of a Roblox item has no upload of its own: its picture is the original's
                if (item.SourceAssetId is null) return null;
                var viaSource = await Post("/v1/asset-2d", new { assetId = item.SourceAssetId.ToString(), assetTypeId = item.AssetTypeId, size });
                return viaSource is null ? null : "/thumbs/3d/" + viaSource;
            }
            if (item.AssetTypeId is 2 or 11 or 12 && await SupportsClothingTextureAsync())
            {
                var texture = CreatorUploadController.FileOf(store, tex);
                if (System.IO.File.Exists(texture))
                {
                    var rendered = await Post("/v1/asset-2d", new { assetId = item.Id.ToString(), assetTypeId = item.AssetTypeId, size,
                        textureBase64 = Convert.ToBase64String(await System.IO.File.ReadAllBytesAsync(texture)) });
                    if (rendered is not null) return "/thumbs/3d/" + rendered;
                }
            }
            return $"/uploaded-assets/{tex}";
        }
        if (item.SourceAssetId is null) return null;
        var h = await Post("/v1/asset-2d", new { assetId = item.SourceAssetId.ToString(), assetTypeId = item.AssetTypeId, size });
        return h is null ? null : "/thumbs/3d/" + h;
    }

    public async Task<string?> Item3dUrl(CatalogItem item)
    {
        if (item.SourceAssetId is null || item.AssetTypeId is 2 or 18) return null; 
        var h = await Post("/v1/asset-3d", new { assetId = item.SourceAssetId.ToString(), assetTypeId = item.AssetTypeId });
        return h is null ? null : "/thumbs/3d/" + h;
    }

                                                                                                                                                                   
    public async Task<byte[]?> BackgroundImage(long sourceAssetId)
    {
        try
        {
            var client = http.CreateClient("render"); client.Timeout = TimeSpan.FromSeconds(60);
            client.MaxResponseContentBufferSize = 12 * 1024 * 1024;
            using var response = await client.PostAsJsonAsync(Base + "/v1/background-image", new { assetId = sourceAssetId });
            return response.IsSuccessStatusCode ? await response.Content.ReadAsByteArrayAsync() : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            log.LogWarning("Original background image unavailable: {Type}", e.GetType().Name);
            return null;
        }
    }

    public async Task<System.Text.Json.Nodes.JsonNode?> Studio(object description, long? emoteSourceAssetId, bool preview = false)
    {
        try
        {
            var c = http.CreateClient("render"); c.Timeout = TimeSpan.FromSeconds(90);
            using var res = await c.PostAsJsonAsync(Base + "/v1/avatar-studio", new { description, emote = emoteSourceAssetId, preview });
            if (!res.IsSuccessStatusCode) { log.LogWarning("render studio: {Status}", res.StatusCode); return null; }
            return System.Text.Json.Nodes.JsonNode.Parse(await res.Content.ReadAsStringAsync());
        }
        catch (Exception e) { log.LogWarning("render studio failed: {Msg}", e.Message); return null; }
    }

    // A scene model built by the renderer (render/src/scene.js): the hash of its manifest under /thumbs/3d.
    public async Task<string?> Scene(string name)
    {
        try
        {
            var c = http.CreateClient("render"); c.Timeout = TimeSpan.FromSeconds(120);
            using var res = await c.GetAsync(Base + "/v1/scene/" + Uri.EscapeDataString(name));
            if (!res.IsSuccessStatusCode) { log.LogWarning("render scene {Name}: {Status}", name, res.StatusCode); return null; }
            return System.Text.Json.Nodes.JsonNode.Parse(await res.Content.ReadAsStringAsync())?["hash"]?.GetValue<string>();
        }
        catch (Exception e) { log.LogWarning("render scene failed: {Msg}", e.Message); return null; }
    }

    public async Task<(byte[] Body, string Type)?> NativeResource(string resource, string query)
    {
        if (resource is not ("" or "shader" or "sky" or "brdf")) return null;
        try
        {
            using var res = await http.CreateClient("render").GetAsync(Base + "/native" + (resource.Length == 0 ? "" : "/" + resource) + query);
            if (!res.IsSuccessStatusCode) return null;
            return (await res.Content.ReadAsByteArrayAsync(), res.Content.Headers.ContentType?.ToString() ?? "application/octet-stream");
        }
        catch { return null; }
    }

    public async Task<(byte[] Body, string Type)?> File(string hash)
    {
        try
        {
            using var res = await http.CreateClient("render").GetAsync(Base + "/files/" + hash);
            if (!res.IsSuccessStatusCode) return null;
            return (await res.Content.ReadAsByteArrayAsync(), res.Content.Headers.ContentType?.ToString() ?? "application/octet-stream");
        }
        catch { return null; }
    }

    
    public static int Size(string? s) => int.TryParse((s ?? "").Split('x')[0], out var v) ? Math.Clamp(v, 48, 720) : 150;
}
