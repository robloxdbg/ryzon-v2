using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;





[ApiController]
[Route("/creator-hub/api/experiences/{id:long}")]
public class CreatorExperienceController(AppDb db, CreatorStore store, GameJobs jobs, IHttpClientFactory http, IConfiguration config, CreatorScope scope, RobloxImport importer, RobloxAssetFetch assetFetch, GameMediaStore media) : ControllerBase
{
    
    const long MaxPlaceBytes = 200 * 1024 * 1024;
    const int MaxEntries = 100;

    async Task<(CurrentUser Me, Experience Game)> Own(long id)
    {
        var me = HttpContext.RequireUser();
        return (me, await scope.Experience(HttpContext, id));
    }

    async Task<Dictionary<long, string>> Names(IEnumerable<long> ids)
    {
        var list = ids.Distinct().ToList();
        return await db.Users.AsNoTracking().Where(u => list.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Username);
    }

    static string Text(JsonElement body, string key, int max, bool required = false)
    {
        var value = body.ValueKind == JsonValueKind.Object && body.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : "";
        if (required && value.Length == 0) throw ApiException.BadRequest(1, $"{key} is required.");
        return value.Length <= max ? value : throw ApiException.BadRequest(2, $"{key} is limited to {max} characters.");
    }

    

    
    [HttpGet("places")]
    public async Task<object> Places(long id, [FromQuery] long? placeId = null)
    {
        var (_, game) = await Own(id);
        var data = store.Read(id);
        var part = placeId is { } wanted && wanted != game.RootPlaceId
            ? data.Places.FirstOrDefault(p => p.PlaceId == wanted) ?? throw ApiException.NotFound("No such place.") : null;
        var versions = part?.Versions ?? data.Versions;
        var names = await Names(versions.Select(v => v.UserId));
        return new
        {
            placeId = part?.PlaceId ?? game.RootPlaceId, rootPlaceId = game.RootPlaceId, published = part?.Published ?? data.Published,
            privateServers = data.PrivateServers,
            places = new[] { new { placeId = game.RootPlaceId, name = game.Name, root = true } }
                .Concat(data.Places.Select(p => new { placeId = p.PlaceId, name = p.Name, root = false })),
            versions = versions.OrderByDescending(v => v.Number).Select(v => new { number = v.Number, bytes = v.Bytes, created = v.Created, creator = names.GetValueOrDefault(v.UserId) }),
        };
    }

    
    [HttpPost("subplaces")]
    public async Task<object> AddPlace(long id, [FromBody] JsonElement body)
    {
        var (me, _) = await Own(id);
        var name = Text(body, "name", 50, required: true);
        if (store.Read(id).Places.Count >= 20) throw ApiException.Conflict(12, "The limit is 20 places.");
        var placeId = await db.Database.SqlQueryRaw<long>("SELECT nextval('place_ids') AS \"Value\"").SingleAsync();
        store.ChangeShared(d => d.SubPlaces[placeId] = id);
        store.Change(id, me.Id, $"Added place {name}", d => d.Places.Add(new SubPlace { PlaceId = placeId, Name = name }));
        return await Places(id, placeId);
    }

    [HttpDelete("subplaces/{placeId:long}")]
    public async Task<object> RemovePlace(long id, long placeId)
    {
        var (me, _) = await Own(id);
        store.Change(id, me.Id, $"Removed place {placeId}", d =>
        {
            if (d.Places.RemoveAll(p => p.PlaceId == placeId) == 0) throw ApiException.NotFound("No such place.");
        });
        store.ChangeShared(d => d.SubPlaces.Remove(placeId));
        foreach (var job in jobs.All(placeId)) jobs.Shutdown(placeId, job.Id);
        return await Places(id);
    }

    
    [HttpPost("places")]
    [RequestSizeLimit(MaxPlaceBytes + 65536), RequestFormLimits(MultipartBodyLengthLimit = MaxPlaceBytes + 65536)]
    public async Task<object> Publish(long id, IFormFile? file, [FromServices] StudioPlaces places, [FromQuery] long? placeId = null)
    {
        var (me, game) = await Own(id);
        var sub = placeId is { } wanted && wanted != game.RootPlaceId ? wanted : (long?)null;
        var part = sub is null ? null : store.Read(id).Places.FirstOrDefault(p => p.PlaceId == sub) ?? throw ApiException.NotFound("No such place.");
        if (file is null || file.Length is 0 or > MaxPlaceBytes) throw ApiException.BadRequest(4, "Choose a .rbxl or .rbxlx file of up to 200 MB.");
        var memory = new MemoryStream(); await file.CopyToAsync(memory);
        await places.Save(new StudioPlaces.Place(game, part), me.Id, memory.ToArray(), publish: true);
        return await Places(id, sub);
    }

    [HttpPost("places/{number:int}/publish")]
    public async Task<object> Restore(long id, int number, [FromQuery] long? placeId = null)
    {
        var (me, game) = await Own(id);
        store.Change(id, me.Id, $"Restored version {number}", d =>
        {
            var part = placeId is { } w && w != game.RootPlaceId ? d.Places.FirstOrDefault(p => p.PlaceId == w) ?? throw ApiException.NotFound("No such place.") : null;
            if ((part?.Versions ?? d.Versions).All(v => v.Number != number)) throw ApiException.NotFound("No such version.");
            if (part is null) d.Published = number; else part.Published = number;
        });
        return await Places(id, placeId);
    }

    [HttpGet("places/{number:int}/file")]
    public async Task<IActionResult> Download(long id, int number, [FromQuery] long? placeId = null)
    {
        var (_, game) = await Own(id);
        
        var path = placeId is { } w && w != game.RootPlaceId ? store.PlaceFile(id, w, number) : store.PlaceFile(id, number);
        return System.IO.File.Exists(path) ? PhysicalFile(path, "application/xml", $"place-{placeId ?? game.RootPlaceId}-v{number}.rbxlx") : NotFound();
    }

    
    [HttpPut("private-servers")]
    public async Task<object> SetPrivateServers(long id, [FromBody] JsonElement body)
    {
        var (me, _) = await Own(id);
        var on = body.ValueKind == JsonValueKind.Object && body.TryGetProperty("enabled", out var e) && e.ValueKind == JsonValueKind.True;
        store.Change(id, me.Id, on ? "Enabled private servers" : "Disabled private servers", d => d.PrivateServers = on);
        return await Places(id);
    }

    

    static List<Product> Kind(ExperienceData d, string kind) => kind == "game-passes" ? d.GamePasses : d.DeveloperProducts;

    [HttpGet("{kind:regex(^(game-passes|developer-products)$)}")]
    public async Task<object> Products(long id, string kind)
    {
        await Own(id);
        var list = Kind(store.Read(id), kind);
        // Sales: passes owned (game_pass_owners) or product receipts (product_receipts), per item.
        await GameProducts.EnsureAsync(db);
        var sales = (kind == "game-passes"
            ? await db.Database.SqlQuery<SaleCount>($"SELECT \"GamePassId\" AS \"Id\", count(*)::int AS \"Count\" FROM game_pass_owners WHERE \"UniverseId\" = {id} GROUP BY \"GamePassId\"").ToListAsync()
            : await db.Database.SqlQuery<SaleCount>($"SELECT \"ProductId\" AS \"Id\", count(*)::int AS \"Count\" FROM product_receipts WHERE \"UniverseId\" = {id} GROUP BY \"ProductId\"").ToListAsync())
            .ToDictionary(x => x.Id, x => x.Count);
        return new { items = list.Select(p => Shape(p, sales.GetValueOrDefault(p.Id))) };
    }

    public sealed class SaleCount { public long Id { get; set; } public int Count { get; set; } }

    /// <summary>A pass or product as the dashboard shows it: its fields plus the icon's address and its sales.</summary>
    static object Shape(Product p, int sales = 0) => new
    {
        id = p.Id, name = p.Name, description = p.Description, price = p.Price, forSale = p.ForSale, created = p.Created,
        sourceId = p.SourceId, iconUrl = p.IconFile is null ? null : "/game-media/" + p.IconFile, sales,
    };

    static void ApplyProduct(Product p, JsonElement body)
    {
        p.Name = Text(body, "name", 50, required: true);
        p.Description = Text(body, "description", 1000);
        p.Price = body.TryGetProperty("price", out var price) && price.ValueKind == JsonValueKind.Number && price.TryGetInt64(out var n) && n is >= 0 and <= 1_000_000_000
            ? n : throw ApiException.BadRequest(6, "The price must be a whole number of Robux.");
        p.ForSale = body.TryGetProperty("forSale", out var sale) && sale.ValueKind == JsonValueKind.True;
    }

    [HttpPost("{kind:regex(^(game-passes|developer-products)$)}")]
    public async Task<object> CreateProduct(long id, string kind, [FromBody] JsonElement body)
    {
        var (me, _) = await Own(id);
        var product = new Product();
        ApplyProduct(product, body);
        store.Change(id, me.Id, $"Created {product.Name}", d =>
        {
            var list = Kind(d, kind);
            if (list.Count >= MaxEntries) throw ApiException.Conflict(7, "The limit is 100.");
            
            product.Id = id * 100_000 + (kind == "game-passes" ? 0 : 50_000) + list.Select(p => p.Id % 50_000).DefaultIfEmpty(0).Max() + 1;
            list.Add(product);
        });
        return Shape(product);
    }

    [HttpPatch("{kind:regex(^(game-passes|developer-products)$)}/{productId:long}")]
    public async Task<object> UpdateProduct(long id, string kind, long productId, [FromBody] JsonElement body)
    {
        var (me, _) = await Own(id);
        Product? product = null;
        store.Change(id, me.Id, $"Updated product {productId}", d =>
        {
            product = Kind(d, kind).FirstOrDefault(p => p.Id == productId) ?? throw ApiException.NotFound("Not found.");
            ApplyProduct(product, body);
        });
        return Shape(product!);
    }

    

    static string Clip(string text, int max) => text.Length <= max ? text : text[..max];

    /// <summary>Creator Hub "Import from Roblox": paste a Roblox game id (place id, universe id or games link) and its game passes,
    /// developer products and badges are copied into this experience, each with its icon (approved as it comes in), and optionally
    /// the game's icon and gallery thumbnails. Importing the same game again updates what was copied before instead of adding duplicates.</summary>
    [HttpPost("import-roblox")]
    public async Task<object> ImportRoblox(long id, [FromBody] JsonElement body)
    {
        var (me, _) = await Own(id);
        var found = await importer.Resolve(Text(body, "game", 200, required: true))
            ?? throw ApiException.NotFound("That Roblox game could not be found. Paste its game id or link.");
        bool Want(string key, bool fallback = true) =>
            body.TryGetProperty(key, out var v) ? v.ValueKind == JsonValueKind.True : fallback;
        var data = await importer.Fetch(found.Universe, found.Name);
        int skipped = 0, badgesNew = 0, badgesUpdated = 0, iconsCopied = 0;

        // Icons first (downloaded outside the store's lock): Roblox thumbnail -> a picture in the media folder.
        async Task<Dictionary<long, string>> Icons(string kind, IEnumerable<long> ids)
        {
            var urls = await importer.IconUrls(kind, ids);
            var files = new System.Collections.Concurrent.ConcurrentDictionary<long, string>();
            await Parallel.ForEachAsync(urls, new ParallelOptions { MaxDegreeOfParallelism = 6 }, async (pair, _) =>
            {
                if (await importer.Image(pair.Value) is not { } bytes) return;
                try { files[pair.Key] = (await media.SaveImageAsync(bytes, "The icon")).Name; }
                catch (ApiException) { }
            });
            return new Dictionary<long, string>(files);
        }
        // Only the first 100 of each list can be kept, so only their icons are downloaded.
        var passIcons = Want("passes") ? await Icons("game-passes", data.Passes.Take(MaxEntries).Select(p => p.Id)) : [];
        var productIcons = Want("products") ? await Icons("developer-products", data.Products.Take(MaxEntries).Select(p => p.Id)) : [];

        var unused = new List<string>(passIcons.Values.Concat(productIcons.Values));
        var replaced = new List<string>();
        (int Added, int Updated) Merge(List<Product> list, bool pass, IEnumerable<(long Id, string Name, string Description, long? Price, bool ForSale, long? Icon)> source, Dictionary<long, string> icons)
        {
            int added = 0, updated = 0;
            foreach (var (sourceId, name, description, price, forSale, icon) in source)
            {
                var product = list.FirstOrDefault(p => p.SourceId == sourceId);
                var isNew = product is null;
                if (isNew)
                {
                    if (list.Count >= MaxEntries) { skipped++; continue; }
                    product = new Product { SourceId = sourceId, Id = id * 100_000 + (pass ? 0 : 50_000) + list.Select(p => p.Id % 50_000).DefaultIfEmpty(0).Max() + 1 };
                    list.Add(product);
                }
                product!.Name = Clip(string.IsNullOrWhiteSpace(name) ? "Untitled" : name.Trim(), 50);
                product.Description = Clip(description ?? "", 1000);
                product.Price = Math.Clamp(price ?? 0, 0, 1_000_000_000);
                product.ForSale = forSale && price is not null;
                product.IconAssetId = icon; product.IconApproved = true;
                if (icons.TryGetValue(sourceId, out var file))
                {
                    if (product.IconFile is { } old) replaced.Add(old);
                    product.IconFile = file; unused.Remove(file);
                }
                if (isNew) added++; else updated++;
            }
            return (added, updated);
        }

        (int Added, int Updated) passes = default, products = default;
        store.Change(id, me.Id, $"Imported from Roblox game {found.Universe}", d =>
        {
            if (Want("passes")) passes = Merge(d.GamePasses, true, data.Passes.Select(p => (p.Id, p.Name, p.Description, p.Price, p.ForSale, p.IconAssetId)), passIcons);
            if (Want("products")) products = Merge(d.DeveloperProducts, false, data.Products.Select(p => (p.Id, p.Name, p.Description, p.Price, p.ForSale, p.IconAssetId)), productIcons);
        });
        iconsCopied = passIcons.Count + productIcons.Count - unused.Count;
        foreach (var f in unused.Concat(replaced)) media.DeleteFile(f);

        if (Want("badges"))
        {
            var mine = await db.Badges.Where(b => b.UniverseId == id).ToListAsync();
            foreach (var b in data.Badges)
            {
                var name = Clip(string.IsNullOrWhiteSpace(b.Name) ? "Untitled" : b.Name.Trim(), 50);
                var row = mine.FirstOrDefault(x => x.Name == name);
                if (row is null)
                {
                    if (mine.Count >= MaxEntries) { skipped++; continue; }
                    row = new Badge { UniverseId = id, Name = name }; db.Badges.Add(row); mine.Add(row); badgesNew++;
                }
                else badgesUpdated++;
                row.Description = Clip(b.Description ?? "", 1000); row.IsEnabled = b.Enabled; row.IconImageAssetId = b.IconAssetId; row.UpdatedAt = DateTime.UtcNow;
            }
            await db.SaveChangesAsync();
        }

        // The game's own icon and gallery. Thumbnails replace the gallery's pictures (videos stay), so a second import doesn't stack them.
        bool iconSet = false; int thumbnails = 0;
        if (Want("icon") || Want("thumbnails"))
        {
            var (iconUrl, thumbUrls) = await importer.GameImages(found.Universe);
            if (Want("icon") && iconUrl is not null && await importer.Image(iconUrl) is { } iconBytes)
            {
                try { await media.SetIconAsync(db, id, me.Id, iconBytes); iconSet = true; } catch (ApiException) { }
            }
            if (Want("thumbnails") && thumbUrls.Count > 0)
            {
                var pictures = new List<byte[]>();
                foreach (var url in thumbUrls) if (await importer.Image(url) is { } bytes) pictures.Add(bytes);
                if (pictures.Count > 0)
                {
                    var old = await db.GameMedia.Where(m => m.ExperienceId == id && m.Kind == GameMediaKind.Image).ToListAsync();
                    db.GameMedia.RemoveRange(old); await db.SaveChangesAsync();
                    foreach (var m in old) media.DeleteFile(m);
                    foreach (var bytes in pictures)
                    {
                        try { await media.StoreImageAsync(db, id, me.Id, bytes, null); thumbnails++; }
                        catch (ApiException) { break; } // the gallery is full (videos count too)
                    }
                }
            }
        }

        return new
        {
            robloxUniverseId = found.Universe, name = found.Name, skippedOverLimit = skipped, iconsCopied,
            passes = new { added = passes.Added, updated = passes.Updated, found = data.Passes.Count },
            products = new { added = products.Added, updated = products.Updated, found = data.Products.Count },
            badges = new { added = badgesNew, updated = badgesUpdated, found = data.Badges.Count },
            gameIcon = iconSet, thumbnails,
        };
    }

    /// <summary>"Fetch game assets": pulls every asset a place refers to (meshes, textures, sounds, animations, clothing) into the
    /// site's cache now, the same prefetch a join triggers. With a Roblox game id or link it is that Roblox game's place: it is
    /// downloaded through RobloxAssetFetch (only when Roblox hands it to the configured account, i.e. not copylocked for it),
    /// kept under Uploads/roblox-places, and its assets are fetched speaking for that place. publish = true also makes the
    /// downloaded place this experience's new published version. Without a game id it is the experience's own published place.</summary>
    [HttpPost("fetch-assets")]
    public async Task<object> FetchAssets(long id, [FromBody] JsonElement body, [FromServices] StudioPlaces places)
    {
        var (me, game) = await Own(id);
        var input = body.ValueKind == JsonValueKind.Object && body.TryGetProperty("game", out var g) && g.ValueKind == JsonValueKind.String ? g.GetString()!.Trim() : "";
        if (input.Length == 0)
        {
            var data = store.Read(id);
            if (data.Published <= 0) throw ApiException.BadRequest(8, "Publish a place first, or paste a Roblox game id to fetch its assets.");
            var file = store.PlaceFile(id, data.Published);
            if (!System.IO.File.Exists(file)) throw ApiException.NotFound("The published place file is missing.");
            var (total, missing) = assetFetch.Scan(file);
            assetFetch.Warm(file, game.RootPlaceId);
            return new { source = "published", total, alreadyCached = total - missing, fetching = missing };
        }

        var found = await importer.Resolve(input) ?? throw ApiException.NotFound("That Roblox game could not be found. Paste its game id or link.");
        var placeId = await importer.RootPlace(found.Universe);
        if (placeId <= 0) throw ApiException.NotFound("Roblox didn't say which place that game starts in.");
        // From now on this experience's asset requests (prefetch and in-game) ask Roblox as that game.
        store.Change(id, me.Id, $"Linked to Roblox game {found.Universe} for assets", d => d.RobloxPlaceId = placeId);
        assetFetch.Alias(game.RootPlaceId, placeId);
        var wantPublish = body.TryGetProperty("publish", out var pub) && pub.ValueKind == JsonValueKind.True;

        // An open game: its place can be downloaded, so the whole asset list is known (and the place can be published here).
        if (await assetFetch.Get(placeId, place: placeId) is { } bytes)
        {
            byte[] xml;
            try { xml = await places.AsXml(bytes); await StudioPlaces.Validate(xml); }
            catch (ApiException) { throw ApiException.BadRequest(10, "The downloaded place could not be read. Try again in a minute."); }
            var dir = Path.Combine(store.Root, "roblox-places");
            Directory.CreateDirectory(dir);
            var saved = Path.Combine(dir, placeId + ".rbxlx");
            await System.IO.File.WriteAllBytesAsync(saved, xml);
            var (count, todo) = assetFetch.Scan(saved);
            assetFetch.Warm(saved, placeId);
            int? version = null;
            if (wantPublish)
            {
                var place = await places.Find(game.RootPlaceId) ?? throw ApiException.NotFound("Experience not found.");
                version = await places.Save(place, me.Id, xml, publish: true);
            }
            return new { source = "roblox", name = found.Name, robloxPlaceId = placeId, total = count, alreadyCached = count - todo, fetching = todo, publishedVersion = version, copylocked = false };
        }

        // A copylocked game: Roblox won't hand out the place, but it does hand out the game's assets to requests made as that
        // game. The asset list comes from the copy of the place published here.
        var mine = store.Read(id);
        var own = mine.Published > 0 ? store.PlaceFile(id, mine.Published) : null;
        if (own is null || !System.IO.File.Exists(own))
            throw ApiException.BadRequest(9, $"\"{found.Name}\" is copylocked, so its place can't be downloaded. Publish your copy of the place here first; its assets are then fetched as that Roblox game.");
        if (wantPublish) throw ApiException.BadRequest(11, $"\"{found.Name}\" is copylocked, so its place can't be published from Roblox. Its assets can still be fetched for your own copy: turn off publishing.");
        var (total2, todo2) = assetFetch.Scan(own);
        assetFetch.Warm(own, placeId);
        return new { source = "roblox", name = found.Name, robloxPlaceId = placeId, total = total2, alreadyCached = total2 - todo2, fetching = todo2, publishedVersion = (int?)null, copylocked = true };
    }


    /// <summary>A pass's or product's icon: a PNG or JPEG picture (approved on upload, like Roblox's own icons for these).</summary>
    [HttpPost("{kind:regex(^(game-passes|developer-products)$)}/{productId:long}/icon")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<object> SetProductIcon(long id, string kind, long productId, IFormFile? file)
    {
        var (me, _) = await Own(id);
        if (file is null) throw ApiException.BadRequest(41, "Choose a PNG or JPEG image.");
        if (file.Length > 5 * 1024 * 1024) throw ApiException.BadRequest(41, "The icon must be an image of at most 5 MB.");
        using var ms = new MemoryStream(); await file.CopyToAsync(ms);
        var (name, _) = await media.SaveImageAsync(ms.ToArray(), "The icon");
        Product? product = null; string? old = null;
        try
        {
            store.Change(id, me.Id, $"Changed the icon of {productId}", d =>
            {
                product = Kind(d, kind).FirstOrDefault(p => p.Id == productId) ?? throw ApiException.NotFound("Not found.");
                old = product.IconFile; product.IconFile = name; product.IconAssetId = null; product.IconApproved = true;
            });
        }
        catch { media.DeleteFile(name); throw; }
        media.DeleteFile(old);
        return Shape(product!);
    }

    [HttpDelete("{kind:regex(^(game-passes|developer-products)$)}/{productId:long}/icon")]
    public async Task<object> ClearProductIcon(long id, string kind, long productId)
    {
        var (me, _) = await Own(id);
        Product? product = null; string? old = null;
        store.Change(id, me.Id, $"Removed the icon of {productId}", d =>
        {
            product = Kind(d, kind).FirstOrDefault(p => p.Id == productId) ?? throw ApiException.NotFound("Not found.");
            old = product.IconFile; product.IconFile = null; product.IconAssetId = null; product.IconApproved = false;
        });
        media.DeleteFile(old);
        return Shape(product!);
    }

    [HttpGet("badges")]
    public async Task<object> Badges(long id)
    {
        await Own(id);
        var rows = await db.Badges.AsNoTracking().Where(b => b.UniverseId == id).OrderBy(b => b.Id).ToListAsync();
        var ids = rows.Select(b => b.Id).ToList();
        var awarded = await db.UserBadges.Where(u => ids.Contains(u.BadgeId)).GroupBy(u => u.BadgeId).ToDictionaryAsync(g => g.Key, g => g.Count());
        return new { items = rows.Select(b => new { id = b.Id, name = b.Name, description = b.Description, enabled = b.IsEnabled, awarded = awarded.GetValueOrDefault(b.Id) }) };
    }

    static void ApplyBadge(Badge b, JsonElement body)
    {
        b.Name = Text(body, "name", 50, required: true);
        b.Description = Text(body, "description", 1000);
        b.IsEnabled = !(body.TryGetProperty("enabled", out var e) && e.ValueKind == JsonValueKind.False);
        b.UpdatedAt = DateTime.UtcNow;
    }

    [HttpPost("badges")]
    public async Task<object> CreateBadge(long id, [FromBody] JsonElement body)
    {
        var (me, _) = await Own(id);
        if (await db.Badges.CountAsync(b => b.UniverseId == id) >= MaxEntries) throw ApiException.Conflict(7, "The limit is 100.");
        var badge = new Badge { UniverseId = id };
        ApplyBadge(badge, body);
        db.Badges.Add(badge); await db.SaveChangesAsync();
        store.Change(id, me.Id, $"Created badge {badge.Name}", _ => { });
        return await Badges(id);
    }

    [HttpPatch("badges/{badgeId:long}")]
    public async Task<object> UpdateBadge(long id, long badgeId, [FromBody] JsonElement body)
    {
        var (me, _) = await Own(id);
        var badge = await db.Badges.FirstOrDefaultAsync(b => b.Id == badgeId && b.UniverseId == id) ?? throw ApiException.NotFound("Badge not found.");
        ApplyBadge(badge, body); await db.SaveChangesAsync();
        store.Change(id, me.Id, $"Updated badge {badge.Name}", _ => { });
        return await Badges(id);
    }

    

    [HttpGet("servers")]
    public async Task<object> Servers(long id)
    {
        var (_, game) = await Own(id);
        var places = new[] { game.RootPlaceId }.Concat(store.Read(id).Places.Select(p => p.PlaceId));
        var live = places.SelectMany(jobs.All).ToList();
        var names = await Names(live.SelectMany(j => j.Players));
        return new
        {
            items = live.Select(j => new
            {
                jobId = j.Id, port = j.Port, ready = GameJobs.Listening(j.Port), started = j.Started,
                players = j.Players.Select(p => new { id = p, name = names.GetValueOrDefault(p) ?? p.ToString() }), maxPlayers = game.MaxPlayers,
            }),
        };
    }

    [HttpPost("servers/{jobId:guid}/shutdown")]
    public async Task<object> Shutdown(long id, Guid jobId)
    {
        var (me, game) = await Own(id);
        var places = new[] { game.RootPlaceId }.Concat(store.Read(id).Places.Select(p => p.PlaceId));
        if (!places.Any(p => jobs.Shutdown(p, jobId))) throw ApiException.Conflict(8, "That server cannot be shut down from here.");
        store.Change(id, me.Id, $"Shut down server {jobId}", _ => { });
        return await Servers(id);
    }

    

    [HttpGet("audience")]
    public async Task<object> Audience(long id)
    {
        await Own(id);
        var plays = db.ExperiencePlays.AsNoTracking().Where(p => p.ExperienceId == id);
        var players = await plays.CountAsync();
        var seconds = await plays.SumAsync(p => (long?)p.SecondsPlayed) ?? 0;
        var recent = await plays.OrderByDescending(p => p.LastPlayedAt).Take(50).ToListAsync();
        var names = await Names(recent.Select(p => p.UserId));
        return new
        {
            players, averageSeconds = players == 0 ? 0 : seconds / players,
            favorites = await db.ExperienceFavorites.CountAsync(f => f.ExperienceId == id),
            followers = await db.ExperienceFollows.CountAsync(f => f.ExperienceId == id),
            upVotes = await db.ExperienceVotes.CountAsync(v => v.ExperienceId == id && v.Up),
            downVotes = await db.ExperienceVotes.CountAsync(v => v.ExperienceId == id && !v.Up),
            recent = recent.Select(p => new { id = p.UserId, name = names.GetValueOrDefault(p.UserId), lastPlayed = p.LastPlayedAt, seconds = p.SecondsPlayed }),
        };
    }

    [HttpGet("activity")]
    public async Task<object> History(long id)
    {
        await Own(id);
        var rows = store.Read(id).Activity;
        var names = await Names(rows.Select(a => a.UserId));
        return new { items = rows.Select(a => new { at = a.At, user = names.GetValueOrDefault(a.UserId), action = a.Action }) };
    }

    

    [HttpGet("bans")]
    public async Task<object> Bans(long id)
    {
        await Own(id);
        var rows = store.Read(id).Bans;
        var names = await Names(rows.Select(b => b.UserId));
        return new { items = rows.Select(b => new { userId = b.UserId, name = names.GetValueOrDefault(b.UserId), reason = b.Reason, created = b.Created, expires = b.Expires }) };
    }

    
    [HttpPost("bans")]
    public async Task<object> Ban(long id, [FromBody] JsonElement body)
    {
        var (me, _) = await Own(id);
        var name = Text(body, "username", 20, required: true).ToLower();
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Username.ToLower() == name) ?? throw ApiException.NotFound("No user has that name.");
        if (user.Id == me.Id) throw ApiException.BadRequest(9, "You cannot ban yourself.");
        var days = body.TryGetProperty("days", out var d) && d.ValueKind == JsonValueKind.Number && d.TryGetInt32(out var n) && n is >= 0 and <= 3650 ? n : 0;
        var reason = Text(body, "reason", 400);
        store.Change(id, me.Id, $"Banned {user.Username}", data =>
        {
            data.Bans.RemoveAll(b => b.UserId == user.Id);
            data.Bans.Add(new Ban { UserId = user.Id, Reason = reason, Expires = days == 0 ? null : DateTime.UtcNow.AddDays(days) });
        });
        return await Bans(id);
    }

    [HttpDelete("bans/{userId:long}")]
    public async Task<object> Unban(long id, long userId)
    {
        var (me, _) = await Own(id);
        store.Change(id, me.Id, $"Unbanned user {userId}", d => d.Bans.RemoveAll(b => b.UserId == userId));
        return await Bans(id);
    }

    

    [HttpGet("social-links")]
    public async Task<object> Links(long id)
    {
        await Own(id);
        return new { items = store.Read(id).SocialLinks };
    }

    [HttpPut("social-links")]
    public async Task<object> SaveLinks(long id, [FromBody] JsonElement body)
    {
        var (me, _) = await Own(id);
        if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array || items.GetArrayLength() > 5)
            throw ApiException.BadRequest(10, "Up to five links.");
        var links = items.EnumerateArray().Select(item =>
        {
            var url = Text(item, "url", 200, required: true);
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) throw ApiException.BadRequest(11, "Links must start with https://.");
            return new SocialEntry { Title = Text(item, "title", 50, required: true), Url = uri.AbsoluteUri };
        }).ToList();
        store.Change(id, me.Id, "Updated social links", d => d.SocialLinks = links);
        return await Links(id);
    }
}
