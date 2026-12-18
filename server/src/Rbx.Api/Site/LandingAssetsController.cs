using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;








[ApiController]
public partial class LandingAssetsController(IConfiguration cfg, IHttpClientFactory http, ILogger<LandingAssetsController> log, AppDb db, Rbx.Api.Infrastructure.CreatorStore store, RobloxAssetFetch fetch) : ControllerBase
{
    string Root => Path.Combine(cfg["Pages:Root"] ?? Path.Combine(AppContext.BaseDirectory, "pages"), "landing-assets");

    static long? Id(HttpRequest r) =>
        long.TryParse(r.Query.FirstOrDefault(q => q.Key.Equals("id", StringComparison.OrdinalIgnoreCase)).Value.ToString(), out var v) && v > 0 ? v : null;

    [HttpGet("/_h/assetdelivery/v1/asset")]
    public async Task<IActionResult> V1()
    {
        if (Id(Request) is not { } id) return BadRequest(new { errors = new[] { new { code = 0, message = "Invalid asset id." } } });
        if (await PlaceFor(id) is { } placeFile) return placeFile;
        if (await Withheld(id)) return NotFound(new { errors = new[] { new { code = 404, message = "Request asset was not found" } } });
        var dir = Path.Combine(Root, id.ToString());
        var img = Directory.Exists(dir) ? Directory.GetFiles(dir, "image.*").FirstOrDefault() : null;
        if (WantsBytes(Request) || Rbx.Api.Infrastructure.GameServerCaller.Is(HttpContext))
            return await BytesOf(id, img) is { } inline ? Asset(inline) : NotFound();
        if (img is not null) return Redirect($"/landing-assets/{id}/{Path.GetFileName(img)}");
        if (System.IO.File.Exists(CreatorUploadController.FileOf(store, id)))
            return Redirect(Own($"uploaded-assets/{id}") + (HasPlayerForm(id, Form().GetValueOrDefault("assetResolutionMode")) ? "?form=mpha" : ""));
        if (await LocationOf(id) is not null) return Redirect(Own($"asset-content/{id}") + Options());
        if (fetch.Available) return Redirect(Own($"asset-cache/{id}") + Request.QueryString);
        log.LogWarning("asset not found: {Id}", id);
        return NotFound(new { errors = new[] { new { code = 404, message = "Request asset was not found" } } });
    }

    // Studio opening a place it can edit: the saved version (or ?version=n), not a catalog item with the same id.
    async Task<IActionResult?> PlaceFor(long id)
    {
        var places = HttpContext.RequestServices.GetRequiredService<Rbx.Api.Infrastructure.StudioPlaces>();
        if (await places.AssetRequest(HttpContext, id) is not { } place) return null;
        Rbx.Api.Infrastructure.StudioPlaces.MarkOpened(HttpContext.CurrentUserOrNull()!.Id, id);
        var bytes = await places.Content(place, int.TryParse(Request.Query["version"], out var v) && v > 0 ? v : null);
        Response.Headers.CacheControl = "no-store";
        return File(bytes, "application/octet-stream");
    }

    [HttpGet("/asset")]
    [HttpGet("/_h/assetdelivery/asset")]
    public Task<IActionResult> Legacy() => V1();

    static bool WantsBytes(HttpRequest request) =>
        string.Equals(request.Query["dontRedirect"].ToString(), "true", StringComparison.OrdinalIgnoreCase);

    async Task<byte[]?> BytesOf(long id, string? imageFile)
    {
        try
        {
            if (imageFile is not null) return await System.IO.File.ReadAllBytesAsync(imageFile);
            var uploaded = CreatorUploadController.FileOf(store, id);
            if (System.IO.File.Exists(uploaded))
                return await System.IO.File.ReadAllBytesAsync(HasPlayerForm(id, Form().GetValueOrDefault("assetResolutionMode")) ? PlayerForm(id) : uploaded);
            if (await LocationOf(id) is { } location && await Download(location) is { } remote) return remote;
            return await FetchWithSession(id);
        }
        catch (IOException) { return null; }
    }

    IActionResult Asset(byte[] bytes)
    {
        if (Response.Headers.CacheControl.Count == 0) Response.Headers.CacheControl = "public, max-age=31536000"; // Withheld marks held files no-store
        Response.Headers["Accept-Ranges"] = "bytes";
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentSecurityPolicy = "sandbox; default-src 'none'";
        return File(bytes, RobloxAssetFetch.MimeOf(bytes));
    }

    static (string? Version, string? ContentRepList, bool? DoNotFallback, string? ResolutionMode, string Accept) Representation(HttpRequest request)
    {
        string? Text(string name) =>
            request.Query.FirstOrDefault(q => q.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value.ToString() is { Length: > 0 and <= 600 } v ? v : null;
        var version = Text("version");
        if (version is not null && (version.Length > 10 || !version.All(char.IsAsciiDigit))) version = null;
        var reps = Text("contentRepresentationPriorityList")?.Replace(' ', '+');
        var accept = Text("accept") is { } asked && RobloxAssetFetch.IsMaterial(asked) && request.Headers.Accept.ToString() is "" or "*/*" ? asked : "*/*";
        var doNotFallback = Text("doNotFallbackToBaselineRepresentation") is { } flag ? flag.ToLowerInvariant() is "1" or "true" : (bool?)null;
        return (version, reps, doNotFallback, Text("assetResolutionMode"), accept);
    }

    static long PlaceOf(HttpRequest request) =>
        long.TryParse(request.Headers["Roblox-Place-Id"].ToString(), out var header) && header > 0 ? header
        : long.TryParse(request.Query["placeId"].ToString(), out var query) && query > 0 ? query : 0;

    async Task<byte[]?> FetchWithSession(long id)
    {
                                                                                                                        
        if (await db.CatalogItems.AsNoTracking().Where(i => i.Id == id && i.SourceAssetId != null)
                .Select(i => i.SourceAssetId).FirstOrDefaultAsync() is long source) id = source;
        var (version, reps, doNotFallback, mode, accept) = Representation(Request);
        return await fetch.Get(id, version, reps, doNotFallback, mode, accept, PlaceOf(Request), HttpContext.RequestAborted);
    }

    [HttpGet("/asset-cache/{id:long}")]
    [HttpGet("/_h/{service}/asset-cache/{id:long}")]
    public async Task<IActionResult> Cached(long id)
    {
        if (await FetchWithSession(id) is not { } bytes) return NotFound();
        if (Request.Query.Keys.Any(k => k.Equals("contentRepresentationPriorityList", StringComparison.OrdinalIgnoreCase)) && IsTexturePack(bytes))
            return StatusCode(404, TexturePackWithoutRepresentation);
        // The client asked for an image (batch assetType Image) but the asset is Roblox XML: a Decal (its Texture) or a
        // TexturePack (its colour map, else its only map). The image loader can't read XML ("Failed to resolve texture
        // format"), so answer with the image it points at, as Roblox's own representation would.
        var wanted = Request.Query["assetType"].ToString();
        if (wanted.Equals("Image", StringComparison.OrdinalIgnoreCase) && bytes.Length < 65536 && bytes.AsSpan().StartsWith("<roblox"u8)
            && ImageBehind(System.Text.Encoding.UTF8.GetString(bytes)) is long inner && inner != id
            && await fetch.Get(inner, null, null, null, null, "*/*", PlaceOf(Request), HttpContext.RequestAborted) is { } image
            && !image.AsSpan().StartsWith("<roblox"u8))
            bytes = image;
        Response.Headers.CacheControl = "public, max-age=3600";
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentSecurityPolicy = "sandbox; default-src 'none'";
        return File(bytes, RobloxAssetFetch.MimeOf(bytes));
    }

    static readonly object TexturePackWithoutRepresentation = new
    {
        errors = new[] { new { code = 404, message = "Could not find TexturePack with ACR PriorityList", customErrorCode = 13 } },
    };

    static bool IsTexturePack(byte[] bytes) =>
        bytes.AsSpan().StartsWith("<roblox"u8) && System.Text.Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, 200)).Contains("<texturepack_version>", StringComparison.Ordinal);

    static long? ImageBehind(string xml)
    {
        foreach (var pattern in new[]
        {
            @"<color>\s*(\d+)\s*</color>", @"<(?:normal|roughness|metalness|emissive)>\s*(\d+)\s*</",
            @"<Content name=""Texture"">\s*<url>[^<]*?(\d{3,})\s*</url>",
        })
            if (Regex.Match(xml, pattern, RegexOptions.IgnoreCase) is { Success: true } m && long.TryParse(m.Groups[1].Value, out var id) && id > 0) return id;
        return null;
    }

    string Own(string path) => $"/_h/assetdelivery/{path}";

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Url, DateTime Until)> Locations = new();

    
    
    static readonly string[] Forms = ["serverPlaceId", "scriptInsert", "clientInsert", "assetResolutionMode", "expectedAssetType",
        "contentRepresentationPriorityList", "doNotFallbackToBaselineRepresentation"];

    Dictionary<string, string> Form() => Forms.Select(name => (name, value: Request.Query.FirstOrDefault(q => q.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value.ToString()))
        .Where(x => x.value.Length is > 0 and <= 600 && x.value.All(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '/' or '=')).ToDictionary(x => x.name, x => x.value);

    string Options() => Form() is { Count: > 0 } form ? "?" + string.Join("&", form.Select(x => x.Key + "=" + Uri.EscapeDataString(x.Value))) : "";

    async Task<string?> LocationOf(long id)
    {
        var key = id + Options();
        if (Locations.TryGetValue(key, out var known) && known.Until > DateTime.UtcNow) return known.Url;
        var item = new Dictionary<string, object> { ["requestId"] = "v1", ["assetId"] = id };
        foreach (var (name, value) in Form())
        {
            if (name == "expectedAssetType") item["assetType"] = value;
            else if (name == "serverPlaceId") item[name] = long.TryParse(value, out var place) ? place : 0;
            else if (name == "doNotFallbackToBaselineRepresentation") item[name] = value is "1" or "true";
            else if (name is "scriptInsert" or "clientInsert") item[name] = value is "1" or "true" ? "true" : "false";
            else item[name] = value;
        }
        var found = await FromRoblox([JsonSerializer.SerializeToElement(item)]);
        if (!found.TryGetValue("v1", out var answer) || !answer.TryGetProperty("location", out var location)) return null;
        if (Locations.Count > 5000) Locations.Clear();
        Locations[key] = (location.GetString()!, DateTime.UtcNow.AddMinutes(10));
        return location.GetString();
    }

    
    [HttpGet("/_h/assetdelivery/v2/assetId/{id:long}")]
    public async Task<IActionResult> V2ById(long id)
    {
        var places = HttpContext.RequestServices.GetRequiredService<Rbx.Api.Infrastructure.StudioPlaces>();
        if (await places.AssetRequest(HttpContext, id) is not null)
        {
            var v = int.TryParse(Request.Query["version"], out var n) ? $"&version={n}" : "";
            return Ok(new { locations = new[] { new { assetFormat = "source", location = $"{Request.Scheme}://{Request.Host}{(Request.Host.Host.StartsWith("assetdelivery.") ? "" : "/_h/assetdelivery")}/v1/asset?id={id}&expectedAssetType=Place{v}" } }, requestId = Guid.NewGuid().ToString("N"), assetTypeId = 9 });
        }
        var path = System.IO.File.Exists(CreatorUploadController.FileOf(store, id)) ? $"uploaded-assets/{id}"
            : await LocationOf(id) is not null ? $"asset-content/{id}" : null;
        if (path is null) return NotFound(new { errors = new[] { new { code = 404, message = "Request asset was not found" } } });
        return Ok(new { locations = new[] { new { assetFormat = "source", location = Own(path) } }, requestId = Guid.NewGuid().ToString("N") });
    }

    [HttpGet("/asset-content/{id:long}")]
    [HttpGet("/_h/{service}/asset-content/{id:long}")]
    public async Task<IActionResult> AssetContent(long id)
    {
        if (await LocationOf(id) is not { } location || await Download(location) is not { } bytes) return NotFound();
        Response.Headers.CacheControl = "public, max-age=3600";
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentSecurityPolicy = "sandbox; default-src 'none'";
        return File(bytes, "application/octet-stream");
    }

    const int MaxAsset = 40 * 1024 * 1024;

    
    
    async Task<byte[]?> Download(string location)
    {
        if (!Uri.TryCreate(location, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps || !(url.Host.EndsWith(".rbxcdn.com") || url.Host.Equals("contentdelivery.roblox.com", StringComparison.OrdinalIgnoreCase))) return null;
        try
        {
            var client = http.CreateClient("cdn"); client.Timeout = TimeSpan.FromSeconds(30); client.MaxResponseContentBufferSize = MaxAsset;
            var bytes = await client.GetByteArrayAsync(url);
            if (bytes.Length < 2 || bytes[0] != 0x1f || bytes[1] != 0x8b) return bytes;
            using var unpacked = new MemoryStream();
            using (var gzip = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress))
            {
                var buffer = new byte[81920]; int read;
                while ((read = await gzip.ReadAsync(buffer)) > 0)
                {
                    unpacked.Write(buffer, 0, read);
                    if (unpacked.Length > MaxAsset) return null;
                }
            }
            return unpacked.ToArray();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidDataException) { log.LogWarning("asset content: {Error}", e.Message); return null; }
    }

    
    async Task<Dictionary<string, JsonElement>> FromRoblox(List<JsonElement> items)
    {
        var result = new Dictionary<string, JsonElement>();
        if (items.Count == 0 || !cfg.GetValue("Assets:RobloxFallback", false)) return result;
        items = await AsRobloxIds(items);
        try
        {
            var client = http.CreateClient("cdn"); client.Timeout = TimeSpan.FromSeconds(15);
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://assetdelivery.roblox.com/v1/assets/batch") { Content = JsonContent.Create(items) };
            request.Headers.UserAgent.ParseAdd("Roblox/WinInet");
            request.Headers.TryAddWithoutValidation("Roblox-Place-Id", "189707");
            request.Headers.TryAddWithoutValidation("Roblox-Browser-Asset-Request", "false");
            using var response = await client.SendAsync(request);
            if (!response.IsSuccessStatusCode) { log.LogWarning("asset batch: {Status}", (int)response.StatusCode); return result; }
            foreach (var answer in (await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray())
                if (answer.TryGetProperty("requestId", out var r)) result[r.ToString()] = answer.Clone();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { log.LogWarning("asset batch: {Error}", e.Message); }
        return result;
    }

    
    
    async Task<List<JsonElement>> AsRobloxIds(List<JsonElement> items)
    {
        long? IdOf(JsonElement item) => item.TryGetProperty("assetId", out var a) ? JsonIds.Id(a) : null;
        var ids = items.Select(IdOf).OfType<long>().Distinct().ToList();
        var sources = await db.CatalogItems.AsNoTracking().Where(i => ids.Contains(i.Id) && i.SourceAssetId != null)
            .ToDictionaryAsync(i => i.Id, i => i.SourceAssetId!.Value);
        
        
        foreach (var id in ids)
            if (!sources.ContainsKey(id) && cfg.GetValue<long?>($"Assets:Substitutes:{id}") is { } instead) sources[id] = instead;
        if (sources.Count == 0) return items;
        return items.Select(item =>
        {
            if (IdOf(item) is not long id || !sources.TryGetValue(id, out var source)) return item;
            var copy = JsonNode.Parse(item.GetRawText())!.AsObject();
            foreach (var key in copy.Select(p => p.Key).Where(k => k.Equals("assetId", StringComparison.OrdinalIgnoreCase)).ToList()) copy[key] = source;
            return JsonSerializer.SerializeToElement(copy);
        }).ToList();
    }

    
    
    [HttpPost("/_h/assetdelivery/v1/assets/batch")]
    public async Task<IActionResult> Batch([FromBody] JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Array || body.GetArrayLength() > 256)
            return BadRequest(new { errors = new[] { new { code = 0, message = "Invalid batch request." } } });
        // Studio opens a place through this batch ({"assetId":<place>,"version":1,"assetType":"Place"}). Place ids and
        // catalog ids share a range, so a place its editor asks for must never fall through to a catalog item (or Roblox's
        // asset) with the same id.
        var placeLocations = await StudioPlaceLocations(body);
        body = await TemplatesWithoutVersion(body);
        if (placeLocations.Count > 0)
            body = JsonSerializer.SerializeToElement(body.EnumerateArray().Where(item =>
                !(item.ValueKind == JsonValueKind.Object && item.TryGetProperty("requestId", out var pr) && placeLocations.ContainsKey(pr.ToString()))).ToList());
        var answered = await FromRoblox(body.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Object
            && item.TryGetProperty("requestId", out _) && item.TryGetProperty("assetId", out var a) && JsonIds.Id(a) is long n && n > 0
            && !Directory.Exists(Path.Combine(Root, n.ToString())) && !System.IO.File.Exists(CreatorUploadController.FileOf(store, n))).ToList());
                                                                                                                                       
                                                                                                                                    
        var upstream = answered.Where(x => x.Value.TryGetProperty("location", out _) || x.Value.TryGetProperty("locations", out _))
            .ToDictionary(x => x.Key, x => x.Value);
        var viaSession = new Dictionary<string, string>();
        if (fetch.Available)
        {
            var place = PlaceOf(Request);
            foreach (var item in body.EnumerateArray())
                if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("requestId", out var q) && !upstream.ContainsKey(q.ToString())
                    && item.TryGetProperty("assetId", out var a) && JsonIds.Id(a) is long n && n > 0)
                    {
                                                                                              
                    var query = new List<string>();
                    if (place > 0) query.Add($"placeId={place}");
                    foreach (var name in new[] { "version", "contentRepresentationPriorityList", "assetResolutionMode", "doNotFallbackToBaselineRepresentation", "accept", "assetType" })
                        if (item.TryGetProperty(name, out var v) && v.ValueKind is not JsonValueKind.Null && v.ToString() is { Length: > 0 and <= 600 } text)
                            query.Add(name + "=" + Uri.EscapeDataString(text));
                                                                                                                        
                    viaSession[q.ToString()] = $"https://{Request.Host}{Own($"asset-cache/{n}")}" + (query.Count > 0 ? "?" + string.Join("&", query) : "");
                }
        }
        var answers = body.EnumerateArray().Select(item =>
        {
            var isObject = item.ValueKind == JsonValueKind.Object;
            var requestId = isObject && item.TryGetProperty("requestId", out var r) ? r.ToString() : null;
            long? id = isObject && item.TryGetProperty("assetId", out var a) ? JsonIds.Id(a) : null;
            var dir = id is > 0 ? Path.Combine(Root, id.Value.ToString()) : null;
            var img = dir is not null && Directory.Exists(dir) ? Directory.GetFiles(dir, "image.*").FirstOrDefault() : null;
            if (img is null && id is > 0 && System.IO.File.Exists(CreatorUploadController.FileOf(store, id.Value)))
            {
                var mode = item.TryGetProperty("assetResolutionMode", out var m) ? m.ToString() : null;
                return new { requestId, location = $"https://{Request.Host}/uploaded-assets/{id}{(HasPlayerForm(id.Value, mode) ? "?form=mpha" : "")}", isArchived = false };
            }
            if (img is null && requestId is not null && upstream.TryGetValue(requestId, out var answer)) return (object)answer;
            var texturePackRepresentation = isObject && item.TryGetProperty("assetType", out var kind) && kind.ValueKind == JsonValueKind.String && kind.GetString() == "TexturePack"
                && item.TryGetProperty("contentRepresentationPriorityList", out var reps) && reps.ValueKind is not JsonValueKind.Null && reps.ToString().Length > 0;
            if (img is null && texturePackRepresentation && requestId is not null && !upstream.ContainsKey(requestId))
                return new { requestId, errors = new[] { new { code = 404, message = "Could not find TexturePack with ACR PriorityList", customErrorCode = 13 } } };
            if (img is null && requestId is not null && viaSession.TryGetValue(requestId, out var cachedLocation)) return new { requestId, location = cachedLocation, isArchived = false };
            return img is null
                ? (object)new { requestId, errors = new[] { new { code = 404, message = "Request asset was not found" } } }
                : new { requestId, location = $"https://{Request.Host}/landing-assets/{id}/{Path.GetFileName(img)}", isArchived = false };
        }).ToList();
        answers.AddRange(placeLocations.Values);
        return Ok(answers);
    }

    // ---- Studio opening a place through the batch ----

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (long PlaceId, int? Version, DateTime Until)> PlaceDownloads = new();

    // requestId -> answer for each "Place" item the signed-in user may edit. The location is a short-lived private link,
    // so Studio's follow-up download needs no session of its own.
    async Task<Dictionary<string, object>> StudioPlaceLocations(JsonElement body)
    {
        var found = new Dictionary<string, object>();
        if (HttpContext.CurrentUserOrNull() is not { } me) return found;
        var places = HttpContext.RequestServices.GetRequiredService<StudioPlaces>();
        foreach (var item in body.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("requestId", out var q) || !item.TryGetProperty("assetId", out var a)
                || JsonIds.Id(a) is not long id || id <= 0) continue;
            var type = item.TryGetProperty("assetType", out var t) ? t.ToString() : "";
            var typeId = item.TryGetProperty("assetTypeId", out var ti) ? ti.ToString() : "";
            if (!type.Equals("Place", StringComparison.OrdinalIgnoreCase) && typeId != "9") continue;
            if (await places.Editable(HttpContext, id) is null) continue;
            int? version = item.TryGetProperty("version", out var v) && int.TryParse(v.ToString(), out var n) && n > 0 ? n : null;
            var now = DateTime.UtcNow;
            foreach (var old in PlaceDownloads.Where(x => x.Value.Until < now).Select(x => x.Key).ToList()) PlaceDownloads.TryRemove(old, out _);
            if (PlaceDownloads.Count > 5000) continue;
            var token = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
            PlaceDownloads[token] = (id, version, now.AddMinutes(10));
            StudioPlaces.MarkOpened(me.Id, id);
            found[q.ToString()] = new { requestId = q.ToString(), location = $"https://{Request.Host}/studio-place/{token}", isArchived = false, assetTypeId = 9 };
        }
        return found;
    }

    // A Start Page template is opened as "version 1" (the revision this site reports for it); Roblox's current file is the
    // one to open, so the version is dropped for those places.
    async Task<JsonElement> TemplatesWithoutVersion(JsonElement body)
    {
        var changed = false;
        var items = new List<JsonElement>();
        foreach (var item in body.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("version", out _)
                && item.TryGetProperty("assetType", out var t) && t.ToString().Equals("Place", StringComparison.OrdinalIgnoreCase)
                && item.TryGetProperty("assetId", out var a) && JsonIds.Id(a) is long id
                && await RobloxTemplates.UniverseAsync(http, log, rootPlaceId: id) is not null)
            {
                var copy = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(item.GetRawText())!;
                copy.Remove("version");
                items.Add(JsonSerializer.SerializeToElement(copy));
                changed = true;
            }
            else items.Add(item);
        }
        return changed ? JsonSerializer.SerializeToElement(items) : body;
    }

    [HttpGet("/_h/{service}/studio-place/{token}")]
    [HttpGet("/studio-place/{token}")]
    public async Task<IActionResult> StudioPlaceDownload(string token)
    {
        if (!PlaceDownloads.TryGetValue(token, out var ticket) || ticket.Until < DateTime.UtcNow) return NotFound();
        var places = HttpContext.RequestServices.GetRequiredService<StudioPlaces>();
        if (await places.Find(ticket.PlaceId) is not { } place) return NotFound();
        Response.Headers.CacheControl = "no-store";
        return File(await places.Content(place, ticket.Version), "application/octet-stream");
    }

    [HttpGet("/_h/assetdelivery/v2/asset")]
    [HttpGet("/_h/assetdelivery.robloxlabs.com/v2/asset")]
    public IActionResult V2()
    {
        if (Id(Request) is not { } id) return BadRequest(new { errors = new[] { new { code = 0, message = "Invalid asset id." } } });
        var dir = Path.Combine(Root, id.ToString());
        string? file = System.IO.File.Exists(Path.Combine(dir, "master.m3u8")) ? "master.m3u8"
            : Directory.Exists(dir) ? Directory.GetFiles(dir, "image.*").Select(Path.GetFileName).FirstOrDefault() : null;
        if (file is null) return NotFound(new { errors = new[] { new { code = 404, message = "Request asset was not found" } } });
        var loc = $"{Request.Scheme}://{Request.Host}/landing-assets/{id}/{file}";
        return Ok(new { locations = new[] { new { assetFormat = "source", location = loc } }, requestId = Guid.NewGuid().ToString("N") });
    }

    
    
    // An upload awaiting review or taken down is only for its creator, staff and the game server machine. Clothing is marked on
    // the item, not on its picture (the file people would look at), so the picture is traced back through its submission.
    async Task<bool> Withheld(long id)
    {
        if (!System.IO.File.Exists(CreatorUploadController.FileOf(store, id)) || GameServerCaller.Is(HttpContext)) return false;
        var itemId = ProfileBackgrounds.IsImageAsset(id) ? id - ProfileBackgrounds.ImageAssetId(0) : id;
        // TemplateJson holds {"assetIds":[..]} (compact, no spaces): the id sits between [ , ] on each side, so match it
        // at every array position without matching 12 inside 123 (a plain Contains would also miss [12,34] multi-asset templates).
        var tok = id.ToString();
        var held = await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.TakenDownAt != null && (i.Id == itemId
            || db.UgcSubmissions.Any(s => s.CatalogItemId == i.Id && s.Method == "Clothing" &&
                (s.TemplateJson.Contains("[" + tok + "]") || s.TemplateJson.Contains("[" + tok + ",") || s.TemplateJson.Contains("," + tok + "]") || s.TemplateJson.Contains("," + tok + ",")))));
        if (held is null) return false;
        // Neither the file (staff opening it) nor the refusal may stay in a shared cache: the one leaks, the other outlives the approval.
        Response.Headers.CacheControl = "private, no-store";
        return (await HeldFromAsync(HttpContext, db, [held], owners: false)).Count > 0;
    }

    internal static async Task<HashSet<long>> HeldFromAsync(HttpContext ctx, AppDb db, ICollection<long> ids) =>
        await HeldFromAsync(ctx, db, await db.CatalogItems.AsNoTracking().Where(i => ids.Contains(i.Id) && i.TakenDownAt != null).ToListAsync());

    // Of these items, the ones awaiting review or taken down that this caller may not look at. Whoever owns a taken-down item
    // still sees it in their inventory, avatar and trades (owners), but not its file.
    internal static async Task<HashSet<long>> HeldFromAsync(HttpContext ctx, AppDb db, IEnumerable<CatalogItem> items, bool owners = true)
    {
        var held = items.Where(i => i.TakenDownAt is not null).ToList();
        var me = ctx.CurrentUserOrNull()?.Id;
        if (held.Count == 0 || me is null && GameServerCaller.Is(ctx)) return [];
        if (me is { } user)
        {
            if (await db.Users.AnyAsync(u => u.Id == user && u.IsAdmin)) return [];
            var heldIds = held.Select(i => i.Id).ToList();
            var owned = owners ? await db.UserAssets.Where(a => a.UserId == user && heldIds.Contains(a.CatalogItemId)).Select(a => a.CatalogItemId).ToListAsync() : [];
            held.RemoveAll(i => owned.Contains(i.Id));
            var scope = new CreatorScope(db);
            foreach (var i in held.ToList()) if (await scope.CanManage(user, i.CreatorType, i.CreatorTargetId, CreatorScope.AvatarItems)) held.Remove(i);
        }
        return held.Select(i => i.Id).ToHashSet();
    }

    string PlayerForm(long id) => CreatorUploadController.FileOf(store, id) + ".mpha";
    bool HasPlayerForm(long id, string? mode) => string.Equals(mode, "MPHA", StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(PlayerForm(id));

    
    [HttpGet("/uploaded-assets/{id:long}")]
    [HttpGet("/_h/{service}/uploaded-assets/{id:long}")]
    public async Task<IActionResult> Uploaded(long id, [FromQuery] string? form = null)
    {
        if (await Withheld(id)) return NotFound();
        var f = form == "mpha" && HasPlayerForm(id, "MPHA") ? PlayerForm(id) : CreatorUploadController.FileOf(store, id);
        if (!System.IO.File.Exists(f)) return NotFound();
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentSecurityPolicy = "sandbox; default-src 'none'";
        Response.Headers.AccessControlAllowOrigin = "*";
        if (ProfileBackgrounds.IsImageAsset(id) && ProfileBackgrounds.IsEngine(Request)) f = await ProfileBackgrounds.EngineFile(f);
        var type = ProfileBackgrounds.IsImageAsset(id) ? ProfileBackgrounds.ImageContentType(f) : "application/octet-stream";
        return PhysicalFile(f, type, enableRangeProcessing: true);
    }

    [HttpGet("/landing-assets/{id:long}/{**path}")]
    public IActionResult File(long id, string path)
    {
        if (!SafePath().IsMatch(path)) return NotFound();
        var f = Path.Combine(Root, id.ToString(), path);
        if (!System.IO.File.Exists(f)) return NotFound();
        var type = path.EndsWith(".m3u8") ? "application/vnd.apple.mpegurl" : path.EndsWith(".webm") ? "video/webm"
            : new FileExtensionContentTypeProvider().TryGetContentType(f, out var ct) ? ct : "application/octet-stream";
        Response.Headers.CacheControl = "public, max-age=86400";
        Response.Headers.AccessControlAllowOrigin = "*";
        return PhysicalFile(f, type, enableRangeProcessing: true);
    }

    
    [GeneratedRegex(@"^(?:\w+/)?\w[\w-]*\.(?:m3u8|webm|png|jpg|webp)$")]
    private static partial Regex SafePath();
}
