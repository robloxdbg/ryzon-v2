using System.Buffers.Binary;
using System.Security;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;






[ApiController]
public class CreatorUploadController(AppDb db, CreatorStore store, IConfiguration config, CreatorScope scope) : ControllerBase
{
    const long MaxBytes = 20 * 1024 * 1024;
    const int MaxPerDay = 50;

    static readonly Dictionary<string, int> Kinds = new() { ["TShirt"] = 2, ["Shirt"] = 11, ["Pants"] = 12, ["Decal"] = 13, ["Audio"] = 3, ["Model"] = 10, ["Background"] = ProfileBackgrounds.AssetType,
        // Studio's importers (Asset Manager bulk import, 3D Importer, Animation Editor) upload these through assets/user-auth/v1/assets.
        ["Image"] = 1, ["Mesh"] = 4, ["Animation"] = 24, ["MeshPart"] = 40 };

    public static string FileOf(CreatorStore store, long id) => Path.Combine(store.Root, "assets", id.ToString());

    public static string RenderCache(IConfiguration config) => config["Render:CacheDir"] ?? Path.Combine(config["Pages:Root"] ?? AppContext.BaseDirectory, "..", "render", "cache");

    // Puts every upload back into the renderer's cache where the copy there differs (another process once wrote its own
    // uploads there under the same ids). Runs once at startup; it reads only files, so it is cheap.
    public static void RepairRenderCache(CreatorStore store, IConfiguration config, ILogger log)
    {
        var dir = Path.Combine(store.Root, "assets");
        if (!Directory.Exists(dir)) return;
        var local = Path.Combine(RenderCache(config), "local");
        var fixedCount = 0;
        foreach (var file in Directory.EnumerateFiles(dir))
        {
            var name = Path.GetFileName(file);
            if (!name.All(char.IsAsciiDigit)) continue;
            try
            {
                var target = Path.Combine(local, name + ".bin");
                var bytes = System.IO.File.ReadAllBytes(file);
                if (System.IO.File.Exists(target) && new FileInfo(target).Length == bytes.Length && System.IO.File.ReadAllBytes(target).AsSpan().SequenceEqual(bytes)) continue;
                Directory.CreateDirectory(local);
                System.IO.File.WriteAllBytes(target, bytes);
                fixedCount++;
            }
            catch (IOException e) { log.LogWarning("render cache repair {Name}: {Msg}", name, e.Message); }
        }
        if (fixedCount > 0) log.LogWarning("render cache: {Count} uploaded asset(s) were missing or different and were rewritten", fixedCount);
    }

    Task Save(long id, byte[] bytes) => SaveAsset(store, config, id, bytes);

    // An uploaded asset's bytes, where asset delivery and the renderer read them (also used by the admin panel's uploads).
    public static async Task SaveAsset(CreatorStore store, IConfiguration config, long id, byte[] bytes)
    {
        var render = RenderCache(config);
        foreach (var path in new[] { FileOf(store, id), Path.Combine(render, "local", id + ".bin") })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await System.IO.File.WriteAllBytesAsync(path, bytes);
        }
    }

    static bool Has(byte[] b, int at, string text) => b.Length >= at + text.Length && Encoding.Latin1.GetString(b, at, text.Length) == text;

    // The size is read at byte 16, which is only the real one when IHDR is the first chunk.
    static bool IsPng(byte[] b) => b.Length >= 24 && b.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }) && Has(b, 12, "IHDR");

    // The size a PNG, JPEG, GIF or WebP says it has, without decoding it; null when the header isn't a real one.
    public static (int W, int H)? PictureSize(byte[] b)
    {
        static int U16(byte[] b, int i) => b[i] | b[i + 1] << 8;
        static int U24(byte[] b, int i) => U16(b, i) | b[i + 2] << 16;
        switch (ProfileBackgrounds.PictureKind(b))
        {
            case "png" or "jpg": return GroupImageStore.Inspect(b) is { } p ? (p.Width, p.Height) : null;
            case "gif": return (U16(b, 6), U16(b, 8));
            case "webp" when b.Length >= 30:
                if (Has(b, 12, "VP8X")) return (U24(b, 24) + 1, U24(b, 27) + 1);
                if (Has(b, 12, "VP8L")) return ((U16(b, 21) & 0x3fff) + 1, ((U24(b, 22) >> 6) & 0x3fff) + 1);
                if (Has(b, 12, "VP8 ")) return (U16(b, 26) & 0x3fff, U16(b, 28) & 0x3fff);
                return null;
            default: return null;
        }
    }

    static void Validate(string kind, byte[] b)
    {
        if (kind is "Shirt" or "Pants" or "TShirt" or "Decal")
        {
            if (!IsPng(b)) throw ApiException.BadRequest(2, "Upload a PNG image.");
            if (b.Length > 6 * 1024 * 1024) throw ApiException.BadRequest(8, "Images are limited to 6 MB.");
            int w = BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(16)), h = BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(20));
            if (w is < 1 or > 4096 || h is < 1 or > 4096) throw ApiException.BadRequest(3, "The image is limited to 4096 × 4096.");
            if (kind is "Shirt" or "Pants" && (w != 585 || h != 559)) throw ApiException.BadRequest(4, "Shirts and pants use the 585 × 559 template.");
        }
        else if (kind == "Background")
        {
            if (ProfileBackgrounds.PictureKind(b) is null) throw ApiException.BadRequest(2, "Upload a PNG, JPG, WebP or GIF image.");
            if (b.Length > 10 * 1024 * 1024) throw ApiException.BadRequest(8, "Backgrounds are limited to 10 MB.");
            var (w, h) = PictureSize(b) ?? throw ApiException.BadRequest(2, "Upload a PNG, JPG, WebP or GIF image.");
            if (w is < 1 or > 4096 || h is < 1 or > 4096) throw ApiException.BadRequest(3, "The image is limited to 4096 × 4096.");
        }
        else if (kind == "Image")
        {
            if (ProfileBackgrounds.PictureKind(b) is null) throw ApiException.BadRequest(2, "Upload a PNG, JPG, WebP or GIF image.");
            var (w, h) = PictureSize(b) ?? throw ApiException.BadRequest(2, "Upload a PNG, JPG, WebP or GIF image.");
            if (w is < 1 or > 4096 || h is < 1 or > 4096) throw ApiException.BadRequest(3, "The image is limited to 4096 × 4096.");
        }
        else if (kind is "Mesh" or "MeshPart")
        {
            // Roblox mesh data ("version N.NN"), the source file Studio's importer sends (FBX, OBJ, glTF) or a MeshPart model
            if (!(Has(b, 0, "version ") || Has(b, 0, "Kaydara FBX Binary") || Has(b, 0, "glTF") || Has(b, 0, "<roblox") || Has(b, 0, "# ") || Has(b, 0, "v ") || Has(b, 0, "o ") || Has(b, 0, "mtllib")))
                throw ApiException.BadRequest(6, "Upload a mesh (Roblox mesh, FBX, OBJ or glTF).");
        }
        else if (kind == "Audio")
        {
            if (!(Has(b, 0, "OggS") || Has(b, 0, "ID3") || Has(b, 0, "RIFF") || b.Length > 2 && b[0] == 0xff && (b[1] & 0xe0) == 0xe0))
                throw ApiException.BadRequest(5, "Upload an MP3, OGG or WAV file.");
        }
        else if (!Has(b, 0, "<roblox")) throw ApiException.BadRequest(6, "Upload a .rbxm or .rbxmx model.");
    }

    [HttpPost("/creator-hub/api/uploads")]
    [RequestSizeLimit(MaxBytes + 65536)]
    public async Task<object> Upload([FromForm] string? kind, [FromForm] string? name, [FromForm] string? description, IFormFile? file)
    {
        var me = HttpContext.RequireUser();
        var owner = await scope.Current(HttpContext, kind is "Shirt" or "Pants" or "TShirt" or "Background" ? CreatorScope.AvatarItems : CreatorScope.DevelopmentItems);
        if (file is null || file.Length is 0 or > MaxBytes) throw ApiException.BadRequest(8, "Choose a file of up to 20 MB.");
        var memory = new MemoryStream(); await file.CopyToAsync(memory);
        var (id, image) = await Create(me.Id, kind, name, description, memory.ToArray(), owner);
        return new { id, imageId = image };
    }

    public class RobloxLink { public string? Link { get; set; } public string? Name { get; set; } public string? Description { get; set; } public bool Preview { get; set; } }

    static readonly System.Text.RegularExpressions.Regex TemplateRef = new(@"(?:rbxassetid://|asset/?\?(?:[^<\s]*?&(?:amp;)?)?id=)([0-9]{1,18})(?![0-9])", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    // Copy a classic shirt, pants or t-shirt from a Roblox link: its type comes from Roblox, its template image goes through
    // the normal clothing upload (same checks, review hold and auto-approval). Preview = only say what the link is.
    // Accessories answer kind "Accessory"; the page sends those through the UGC link path (/_h/create-api/ugc/fetch).
    [HttpPost("/creator-hub/api/uploads/roblox")]
    public async Task<object> FromRoblox([FromBody] RobloxLink body, [FromServices] IHttpClientFactory http, [FromServices] RobloxAssetFetch fetch)
    {
        var me = HttpContext.RequireUser();
        if (EzImport.EzImports.Parse(body.Link) is not ("asset", var rid)) throw ApiException.BadRequest(1, "Paste a roblox.com catalog link or an item id.");
        System.Text.Json.JsonElement d;
        try { d = await EzImport.RobloxImport.AssetDetailsAsync(http, rid); }
        catch (Exception e) when (e is EzImport.ImportError or HttpRequestException or TaskCanceledException) { throw ApiException.BadRequest(4, "Roblox has no item with that id, or could not be reached."); }
        var info = EzImport.EzImports.DescribeAsset(rid, d);
        var kind = info.AssetTypeId switch { 2 => "TShirt", 11 => "Shirt", 12 => "Pants", { } t when UgcController.TypeIds.ContainsValue(t) => "Accessory", _ => null };
        if (kind is null) throw ApiException.BadRequest(6, $"{info.TypeName ?? "That item"} can't be copied here. Paste a shirt, pants, t-shirt or accessory.");
        if (body.Preview)
        {
            string? thumb = null;
            // no thumbnail is fine for a preview
            try { thumb = (await EzImport.RobloxImport.JsonAsync(http, $"https://thumbnails.roblox.com/v1/assets?assetIds={rid}&size=420x420&format=Png&isCircular=false")).GetProperty("data")[0].GetProperty("imageUrl").GetString(); }
            catch (Exception) { }
            return new { kind, typeName = info.TypeName, name = info.Name, description = info.Description, thumbnail = thumb };
        }
        if (kind == "Accessory") throw ApiException.BadRequest(12, "That is an accessory. Choose Accessory as the asset type to copy it.");
        var owner = await scope.Current(HttpContext, CreatorScope.AvatarItems);
        var asset = await fetch.Get(rid) ?? throw ApiException.BadRequest(13, "Roblox would not hand out that item. Try again in a moment.");
        var m = TemplateRef.Match(Encoding.Latin1.GetString(asset));
        var png = m.Success ? await fetch.Get(long.Parse(m.Groups[1].Value)) : null;
        if (png is null) throw ApiException.BadRequest(14, "Could not load that item's template image from Roblox.");
        var title = string.IsNullOrWhiteSpace(body.Name) ? info.Name ?? kind : body.Name.Trim();
        var text = body.Description ?? info.Description ?? "";
        var (id, image) = await Create(me.Id, kind, title.Length > 50 ? title[..50] : title, text.Length > 1000 ? text[..1000] : text, png, owner);
        return new { id, imageId = image, kind };
    }

    async Task<(long Id, long? ImageId)> Create(long userId, string? kind, string? name, string? description, byte[] bytes, (CreatorType Type, long Id)? creator = null)
    {
        var (creatorType, creatorId) = creator ?? (CreatorType.User, userId);
        if (kind is null || !Kinds.TryGetValue(kind, out var type)) throw ApiException.BadRequest(1, "Unknown asset type: " + kind);
        // backgrounds need the uploader's UGC approval, like accessories
        if (kind == "Background" && !CreatorHubApiController.IsUgcWhitelisted(await db.Users.AsNoTracking().FirstAsync(x => x.Id == userId)))
            throw ApiException.Forbidden(10, "You are not approved to upload backgrounds.");
        name = (name ?? "").Trim(); description = (description ?? "").Trim();
        if (name.Length is < 1 or > 50 || description.Length > 1000) throw ApiException.BadRequest(7, "Give a name of up to 50 characters.");
        // One upload at a time per creator, so uploads sent together cannot all pass the daily limit.
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext('creator-upload'), hashtext({$"{creatorType}:{creatorId}"}))");
        var since = DateTime.UtcNow.AddDays(-1);
        if (await db.CatalogItems.CountAsync(i => i.Source == RowSource.User && i.CreatorType == creatorType && i.CreatorTargetId == creatorId && i.CreatedAt > since) >= MaxPerDay)
            throw ApiException.Conflict(9, "You have reached today's upload limit.");
        Validate(kind, bytes);
        // $20+ donors and staff: every upload skips the review hold (every check above still ran).
        var auto = await EzImport.AutoApproval.EligibleAsync(db, userId);
        UgcSubmission Submission(int assetType, long? picture, long itemId) => new()
        {
            UserId = userId, Method = "Clothing", AssetTypeId = assetType, Name = name, Description = description, CatalogItemId = itemId,
            TemplateJson = System.Text.Json.JsonSerializer.Serialize(new { assetIds = new[] { picture }, kind }),
            Status = auto ? ReviewStatus.Approved : ReviewStatus.Pending, ReviewedAt = auto ? DateTime.UtcNow : null, Reason = auto ? EzImport.AutoApproval.Reason : "",
        };
        void HoldOrApprove(CatalogItem item)
        {
            if (!auto) { item.TakenDownAt = DateTime.UtcNow; item.TakedownReason = "Pending review"; }
            else db.UserAssets.Add(new UserAsset { UserId = userId, CatalogItemId = item.Id, Acquisition = AcquisitionKind.CreatorCopy });
        }

        CatalogItem Row(int assetType, string title) => new()
        {
            ItemType = ItemType.Asset, AssetTypeId = assetType, Name = title, Description = description, CreatorType = creatorType,
            CreatorTargetId = creatorId, IsForSale = true, PriceRobux = 0, Source = RowSource.User,
        };

        long? image = null;
        if (kind == "Image")
        {
            // A plain image is its own asset (the Decal path's picture without the Decal around it). Reviewed like clothing.
            var picture = Row(type, name);
            db.CatalogItems.Add(picture); await db.SaveChangesAsync();
            picture.SourceAssetId = picture.Id;
            HoldOrApprove(picture);
            db.UgcSubmissions.Add(Submission(type, picture.Id, picture.Id));
            await db.SaveChangesAsync();
            await Save(picture.Id, bytes);
            await tx.CommitAsync();
            return (picture.Id, picture.Id);
        }
        if (kind is "Shirt" or "Pants" or "TShirt" or "Decal")
        {
            var picture = Row(1, name);
            db.CatalogItems.Add(picture); await db.SaveChangesAsync();
            picture.SourceAssetId = picture.Id; await db.SaveChangesAsync();
            await Save(picture.Id, bytes);
            image = picture.Id;
        }
        var item = Row(type, name);
        db.CatalogItems.Add(item); await db.SaveChangesAsync();
        item.SourceAssetId = item.Id;
        if (kind == "Background")
        {
            // A background is its picture (stored under its image id, like ones copied from Roblox) and a folder model
            // pointing at it. It is reviewed like clothing before it can be worn or sold.
            image = ProfileBackgrounds.ImageAssetId(item.Id);
            await Save(image.Value, bytes);
            bytes = Encoding.UTF8.GetBytes(ProfileBackgrounds.Model(item.Id));
            HoldOrApprove(item);
            db.UgcSubmissions.Add(Submission(type, image, item.Id));
            await db.SaveChangesAsync();
            await Save(item.Id, bytes);
            await tx.CommitAsync();
            return (item.Id, image);
        }
        if (image is not null)
        {
                                                                                                                                     
            HoldOrApprove(item);
            db.UgcSubmissions.Add(Submission(type, image, item.Id));
        }
        else db.UserAssets.Add(new UserAsset { UserId = userId, CatalogItemId = item.Id, Acquisition = AcquisitionKind.CreatorCopy });
        await db.SaveChangesAsync();
        if (image is { } picked)
        {
            var (cls, property) = kind switch { "Shirt" => ("Shirt", "ShirtTemplate"), "Pants" => ("Pants", "PantsTemplate"), "TShirt" => ("ShirtGraphic", "Graphic"), _ => ("Decal", "Texture") };
            bytes = Encoding.UTF8.GetBytes($"<roblox version=\"4\"><Item class=\"{cls}\" referent=\"RBX0\"><Properties><string name=\"Name\">{SecurityElement.Escape(name)}</string>" +
                $"<Content name=\"{property}\"><url>rbxassetid://{picked}</url></Content></Properties></Item></roblox>");
        }
        await Save(item.Id, bytes);
        await tx.CommitAsync();
        return (item.Id, image);
    }

                                                                                                                        

    static string NativeKind(string? t) => (t ?? "").ToLowerInvariant() switch
    {
        "classicpantsasset" or "classicpants" or "pants" => "Pants", "classicshirts" or "shirt" => "Shirt", "classictshirts" or "tshirt" => "TShirt",
        "decal" => "Decal", "audio" => "Audio", "model" => "Model", "image" => "Image", "mesh" => "Mesh", "meshpart" => "MeshPart",
        "animation" => "Animation", _ => t ?? "",
    };

    [HttpPost("/_h/apis/assets/user-auth/v1/assets")]
    [RequestSizeLimit(MaxBytes + 65536)]
    public async Task<object> NativeCreate([FromForm] string request, IFormFile fileContent)
    {
        var me = HttpContext.RequireUser();
        System.Text.Json.JsonElement r;
        try { r = System.Text.Json.JsonDocument.Parse(request).RootElement; } catch { throw ApiException.BadRequest(1, "Invalid request."); }
        if (r.ValueKind != System.Text.Json.JsonValueKind.Object) throw ApiException.BadRequest(1, "Invalid request.");
        string? Str(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() : null;
        if (fileContent is null || fileContent.Length is 0 or > MaxBytes) throw ApiException.BadRequest(8, "Choose a file of up to 20 MB.");
        var memory = new MemoryStream(); await fileContent.CopyToAsync(memory);
        var (id, _) = await Create(me.Id, NativeKind(Str("assetType")), Str("displayName"), Str("description"), memory.ToArray());
        return new { path = "operations/c" + id, done = false };
    }

    // Studio 0.742 saves and publishes a place as an asset version: PATCH assets/user-auth/v1/assets/{placeId}, multipart
    // ("request" JSON + the place file, boundary "-------PublishServiceCreateAsset"). The answer is an Operation; this one
    // is finished at once (operations/p<place>v<version>).
    [HttpPatch("/_h/apis/assets/user-auth/v1/assets/{assetId:long}")]
    [RequestSizeLimit(StudioPlaces.MaxPlaceBytes + 65536)]
    [RequestFormLimits(MultipartBodyLengthLimit = StudioPlaces.MaxPlaceBytes + 65536)]
    public async Task<object> NativeUpdate(long assetId)
    {
        var me = HttpContext.RequireUser();
        var places = HttpContext.RequestServices.GetRequiredService<StudioPlaces>();
        var place = await places.Editable(HttpContext, assetId) ?? throw ApiException.Forbidden(1, "You don't have permission to edit this place.");
        if (!Request.HasFormContentType) throw ApiException.BadRequest(1, "Invalid request.");
        var form = await Request.ReadFormAsync();
        var requestJson = form["request"].ToString();
        if (string.IsNullOrEmpty(requestJson)) requestJson = form.Where(f => f.Value.ToString().TrimStart().StartsWith('{')).Select(f => f.Value.ToString()).FirstOrDefault() ?? "";
        var file = form.Files.GetFile("fileContent") ?? form.Files.FirstOrDefault();
        if (file is null || file.Length is 0) throw ApiException.BadRequest(8, "The place file is missing.");
        HttpContext.RequestServices.GetRequiredService<ILogger<CreatorUploadController>>()
            .LogInformation("studio asset update {Place} by {User}: {Request}", assetId, me.Id, (requestJson.Length > 600 ? requestJson[..600] : requestJson).ReplaceLineEndings(" "));
        var publish = false;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(string.IsNullOrWhiteSpace(requestJson) ? "{}" : requestJson);
            foreach (var p in doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object ? doc.RootElement.EnumerateObject() : default)
                if (p.Name.Contains("publish", StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == System.Text.Json.JsonValueKind.True) publish = true;
        }
        catch (System.Text.Json.JsonException) { }
        foreach (var q in Request.Query)
            if (q.Key.Contains("publish", StringComparison.OrdinalIgnoreCase) && q.Value.ToString().Equals("true", StringComparison.OrdinalIgnoreCase)) publish = true;
        using var memory = new MemoryStream();
        await file.CopyToAsync(memory);
        var number = await places.Save(place, me.Id, memory.ToArray(), publish);
        StudioPlaces.MarkOpened(me.Id, assetId);
        return new
        {
            path = $"operations/p{assetId}v{number}", operationId = $"p{assetId}v{number}", done = true,
            response = new { path = "assets/" + assetId, assetId = assetId.ToString(), assetType = "Place", displayName = place.Name, revisionId = number.ToString(), revisionCreateTime = DateTime.UtcNow },
        };
    }

    [HttpGet("/_h/apis/assets/user-auth/v1/operations/{operationId}")]
    public async Task<object> NativeOperation(string operationId)
    {
        var me = HttpContext.RequireUser();
        if (System.Text.RegularExpressions.Regex.Match(operationId, @"^p(\d+)v(\d+)$") is { Success: true } saved)
            return new
            {
                path = "operations/" + operationId, operationId, done = true,
                response = new { path = "assets/" + saved.Groups[1].Value, assetId = saved.Groups[1].Value, assetType = "Place", revisionId = saved.Groups[2].Value },
            };
        if (!operationId.StartsWith('c') || !long.TryParse(operationId.AsSpan(1), out var id)) throw ApiException.NotFound("Operation not found.");
        var item = await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id && i.CreatorType == CreatorType.User && i.CreatorTargetId == me.Id)
            ?? throw ApiException.NotFound("Operation not found.");
        return new
        {
            path = "operations/" + operationId, done = true,
            response = new { path = "assets/" + id, assetId = id.ToString(), displayName = item.Name, description = item.Description, revisionId = "1", revisionCreateTime = item.CreatedAt },
        };
    }

    [HttpGet("/_h/apis/assets/user-auth/v1/assets/{assetId:long}")]
    public async Task<object> NativeAsset(long assetId)
    {
        var me = HttpContext.RequireUser();
        // Studio opening a place asks this for the place's latest revision ("Error fetching latest place version" when it
        // fails). Place ids share a range with catalog ids, so a place the user can edit wins over a catalog item.
        var places = HttpContext.RequestServices.GetRequiredService<StudioPlaces>();
        if (await places.Editable(HttpContext, assetId) is { } place)
        {
            var latest = places.Versions(place).Select(v => v.Number).DefaultIfEmpty(1).Max();
            return new { path = "assets/" + assetId, assetId = assetId.ToString(), assetType = "Place", displayName = place.Name, description = "", revisionId = latest.ToString() };
        }
        // A Start Page template (Roblox's place): any revision; the batch fetch asks Roblox for its current file.
        if (await RobloxTemplates.UniverseAsync(HttpContext.RequestServices.GetRequiredService<IHttpClientFactory>(),
                HttpContext.RequestServices.GetRequiredService<ILogger<CreatorUploadController>>(), rootPlaceId: assetId) is { } template)
        {
            var name = template.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            return new { path = "assets/" + assetId, assetId = assetId.ToString(), assetType = "Place", displayName = name, description = "", revisionId = "1" };
        }
        var item = await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == assetId && i.CreatorType == CreatorType.User && i.CreatorTargetId == me.Id)
            ?? throw ApiException.NotFound("Asset not found.");
        return new { path = "assets/" + assetId, assetId = assetId.ToString(), displayName = item.Name, description = item.Description, revisionId = "1" };
    }

    async Task<CatalogItem> Managed(long id)
    {
        var me = HttpContext.RequireUser();
        var item = await db.CatalogItems.FirstOrDefaultAsync(i => i.Id == id && i.ItemType == ItemType.Asset);
        var permission = item is not null && item.AssetTypeId is 3 or 10 or 13 ? CreatorScope.DevelopmentItems : CreatorScope.AvatarItems;
        return item is not null && await scope.CanManage(me.Id, item.CreatorType, item.CreatorTargetId, permission) ? item : throw ApiException.NotFound("Item not found.");
    }

    // The item configuration page: what it is, its details and its sale settings.
    [HttpGet("/creator-hub/api/assets/{id:long}")]
    public async Task<object> Item(long id)
    {
        var item = await Managed(id);
        return new
        {
            id = item.Id, name = item.Name, description = item.Description, kind = AvatarController.TypeNames.GetValueOrDefault(item.AssetTypeId, item.ItemType.ToString()),
            forSale = item.IsForSale, price = item.PriceRobux, createdAt = item.CreatedAt, updatedAt = item.UpdatedAt,
            review = item.TakenDownAt is null ? null : item.TakedownReason,
            owners = await db.UserAssets.CountAsync(u => u.CatalogItemId == item.Id),
        };
    }

    [HttpPatch("/creator-hub/api/assets/{id:long}")]
    public async Task<object> Sale(long id, [FromBody] System.Text.Json.JsonElement body)
    {
        var item = await Managed(id);
        if (body.ValueKind != System.Text.Json.JsonValueKind.Object) throw ApiException.BadRequest(1, "Invalid request.");
        string? Text(string key) => body.TryGetProperty(key, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString()!.Trim() : null;
        if (Text("name") is { } name)
            item.Name = name.Length is >= 1 and <= 50 ? name : throw ApiException.BadRequest(7, "The name must be 1-50 characters.");
        if (Text("description") is { } description)
            item.Description = description.Length <= 1000 ? description : throw ApiException.BadRequest(11, "The description is limited to 1000 characters.");
        if (body.TryGetProperty("forSale", out var s))
        {
            var forSale = s.ValueKind == System.Text.Json.JsonValueKind.True;
            long price = body.TryGetProperty("price", out var p) && p.ValueKind == System.Text.Json.JsonValueKind.Number && p.TryGetInt64(out var n) ? n : 0;
            if (forSale && price is < 0 or > 1_000_000_000) throw ApiException.BadRequest(10, "Invalid price.");
            // Stocked items are released/re-priced only through the Restock API (Site/Stock); unchanged sale settings still let other edits save.
            if (item.TotalQuantity is not null && (forSale != item.IsForSale || forSale && price != item.PriceRobux))
                throw ApiException.BadRequest(12, "Items with stock are re-priced and restocked from the admin Stock page.");
            item.IsForSale = forSale; item.PriceRobux = forSale ? price : null;
        }
        item.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return new { ok = true };
    }
}
