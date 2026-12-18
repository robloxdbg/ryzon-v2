using System.Collections.Concurrent;
using System.IO.Compression;
using System.Xml;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Infrastructure;

// The places of experiences as Studio and the Creator Dashboard see them: a place id (the root place or a sub-place)
// leads to its experience, its versions and their files. A version is saved (Studio's Save) or saved and published
// (Studio's Publish, the dashboard's upload); games start the published one (GameJoinController).
public sealed class StudioPlaces(AppDb db, CreatorStore store, CreatorScope scope, IHttpClientFactory http, IConfiguration config, Rbx.Api.Site.RobloxAssetFetch assetFetch, ILogger<StudioPlaces> log)
{
    public const long MaxPlaceBytes = 200 * 1024 * 1024;

    public sealed record Place(Experience Game, SubPlace? Part)
    {
        public long Id => Part?.PlaceId ?? Game.RootPlaceId;
        public string Name => Part?.Name ?? Game.Name;
        public bool IsRoot => Part is null;
    }

    public async Task<Place?> Find(long placeId)
    {
        if (placeId <= 0) return null;
        var game = await db.Experiences.FirstOrDefaultAsync(e => e.RootPlaceId == placeId);
        if (game is not null) return new Place(game, null);
        if (!store.Shared().SubPlaces.TryGetValue(placeId, out var universeId)) return null;
        game = await db.Experiences.FirstOrDefaultAsync(e => e.Id == universeId);
        var part = game is null ? null : store.Read(game.Id).Places.FirstOrDefault(p => p.PlaceId == placeId);
        return part is null ? null : new Place(game!, part);
    }

    public Task<bool> CanEdit(long userId, Experience game) => scope.CanManage(userId, game.CreatorType, game.CreatorTargetId, CreatorScope.Experiences);

    // The place, if the signed-in user may edit it.
    public async Task<Place?> Editable(HttpContext ctx, long placeId)
    {
        if (ctx.CurrentUserOrNull() is not { } me || await Find(placeId) is not { } place) return null;
        return await CanEdit(me.Id, place.Game) ? place : null;
    }

    public List<PlaceVersion> Versions(Place place)
    {
        var data = store.Read(place.Game.Id);
        return (place.IsRoot ? data.Versions : data.Places.FirstOrDefault(p => p.PlaceId == place.Id)?.Versions ?? []).OrderBy(v => v.Number).ToList();
    }

    public int Published(Place place)
    {
        var data = store.Read(place.Game.Id);
        return place.IsRoot ? data.Published : data.Places.FirstOrDefault(p => p.PlaceId == place.Id)?.Published ?? 0;
    }

    public string File(Place place, int number) => place.IsRoot ? store.PlaceFile(place.Game.Id, number) : store.PlaceFile(place.Game.Id, place.Id, number);

    // The file Studio opens: a given version, else the newest saved one, else a new baseplate. Studio 0.742 opens a place
    // as "?id=<place>&version=1" whatever its history holds (the 1 is its default, chosen before it asks the site
    // anything), so version 1 means "the newest" here; any other number is that exact version (version history).
    public async Task<byte[]> Content(Place place, int? version = null)
    {
        var versions = Versions(place);
        if (version == 1) version = null;
        var number = version is { } v && versions.Any(x => x.Number == v) ? v : versions.Select(x => x.Number).DefaultIfEmpty(0).Max();
        var path = number > 0 ? File(place, number) : null;
        return path is not null && System.IO.File.Exists(path) ? await System.IO.File.ReadAllBytesAsync(path) : await DefaultBaseplate();
    }

    // Studio sends the place as binary .rbxl, sometimes gzipped; places are kept as .rbxlx (the render service converts).
    public async Task<byte[]> AsXml(byte[] bytes)
    {
        if (bytes.Length > 2 && bytes[0] == 0x1f && bytes[1] == 0x8b)
        {
            using var unpacked = new MemoryStream();
            await using (var gz = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress))
            {
                var buffer = new byte[81920]; int read;
                while ((read = await gz.ReadAsync(buffer)) > 0) { unpacked.Write(buffer, 0, read); if (unpacked.Length > MaxPlaceBytes) throw ApiException.BadRequest(4, "The place is larger than 200 MB."); }
            }
            bytes = unpacked.ToArray();
        }
        if (bytes.Length < 8 || !bytes.AsSpan(0, 8).SequenceEqual("<roblox!"u8)) return bytes;
        var client = http.CreateClient("cdn"); client.Timeout = TimeSpan.FromMinutes(10); client.MaxResponseContentBufferSize = int.MaxValue;
        var url = (config["Render:Url"] ?? "http://127.0.0.1:5098").TrimEnd('/') + "/v1/convert-place";
        try
        {
            using var answer = await client.PostAsync(url, new ByteArrayContent(bytes));
            if (answer.IsSuccessStatusCode) return await answer.Content.ReadAsByteArrayAsync();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { }
        throw ApiException.BadRequest(5, "That .rbxl file could not be converted.");
    }

    public static async Task Validate(byte[] place)
    {
        try
        {
            using var check = new MemoryStream(place);
            using var xml = XmlReader.Create(check, new XmlReaderSettings { Async = true, DtdProcessing = DtdProcessing.Prohibit });
            await xml.MoveToContentAsync();
            if (xml.Name != "roblox") throw ApiException.BadRequest(5, "That is not a place file.");
            var services = new HashSet<string>();
            while (await xml.ReadAsync())
                if (xml is { NodeType: XmlNodeType.Element, Name: "Item", Depth: 1 } && xml.GetAttribute("class") is { } cls) services.Add(cls);
            if (!services.Contains("Workspace") || !services.Contains("ReplicatedStorage"))
                throw ApiException.BadRequest(5, "The place file needs its Workspace and ReplicatedStorage services.");
        }
        catch (XmlException) { throw ApiException.BadRequest(5, "That is not a readable place file."); }
    }

    // Writes a new version; publish also makes it the one games start. Returns the version number.
    public async Task<int> Save(Place place, long userId, byte[] upload, bool publish)
    {
        if (upload.Length is 0 or > (int)MaxPlaceBytes) throw ApiException.BadRequest(4, "The place must be up to 200 MB.");
        var xml = await AsXml(upload);
        await Validate(xml);
        int number = 0;
        // The number is taken inside the store's lock, so two saves at once get two versions.
        store.Change(place.Game.Id, userId, null, d =>
        {
            var list = place.IsRoot ? d.Versions : d.Places.First(p => p.PlaceId == place.Id).Versions;
            number = list.Select(v => v.Number).DefaultIfEmpty(0).Max() + 1;
            list.Add(new PlaceVersion { Number = number, Bytes = upload.Length, UserId = userId });
        });
        var path = File(place, number);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await System.IO.File.WriteAllBytesAsync(path, xml);
        if (publish) SetPublished(place, userId, number, $"Published version {number}" + (place.IsRoot ? "" : $" of {place.Name}"));
        else store.Change(place.Game.Id, userId, $"Saved version {number}" + (place.IsRoot ? "" : $" of {place.Name}"), _ => { });
        await db.Experiences.Where(e => e.Id == place.Game.Id).ExecuteUpdateAsync(s => s.SetProperty(e => e.UpdatedAt, DateTime.UtcNow));
        return number;
    }

    public void SetPublished(Place place, long userId, int number, string action) => store.Change(place.Game.Id, userId, action, d =>
    {
        var part = place.IsRoot ? null : d.Places.First(p => p.PlaceId == place.Id);
        if ((part?.Versions ?? d.Versions).All(v => v.Number != number)) throw ApiException.NotFound("No such version.");
        if (part is null) d.Published = number; else part.Published = number;
    });

    public static object VersionJson(Place p, PlaceVersion v, int published) => new
    {
        Id = p.Id * 10000 + v.Number, assetId = p.Id, assetVersionNumber = v.Number, creatorType = "User", creatorTargetId = v.UserId,
        creatingUniverseId = p.Game.Id, created = v.Created, isEqualToCurrentPublishedVersion = v.Number == published, isPublished = v.Number == published,
    };

    // develop/v1/assets/{place}/saved-versions (and published-versions): newest first, paged by offset.
    public object VersionList(Place p, bool publishedOnly, int limit, string? cursor)
    {
        var published = Published(p);
        var size = Math.Clamp(limit, 1, 100);
        var list = Versions(p).OrderByDescending(v => v.Number).Where(v => !publishedOnly || v.Number == published).ToList();
        var skip = int.TryParse(cursor, out var c) && c >= 0 ? c : 0;
        var page = list.Skip(skip).Take(size).ToList();
        return new
        {
            previousPageCursor = skip > 0 ? Math.Max(0, skip - size).ToString() : null,
            nextPageCursor = skip + page.Count < list.Count ? (skip + page.Count).ToString() : null,
            data = page.Select(v => VersionJson(p, v, published)),
        };
    }

    // ---- which asset requests are Studio opening a place ----

    // Place ids and catalog ids share a range, so an asset request is a place only for someone who can edit it, from
    // Studio, and (when the id is also a catalog item) only after Studio opened that place.
    static readonly ConcurrentDictionary<(long User, long Place), DateTime> Opened = new();

    public static void MarkOpened(long userId, long placeId)
    {
        if (Opened.Count > 20_000) Opened.Clear();
        Opened[(userId, placeId)] = DateTime.UtcNow.AddHours(12);
    }

    public async Task<Place?> AssetRequest(HttpContext ctx, long id)
    {
        if (ctx.CurrentUserOrNull() is not { } me) return null;
        var studio = ctx.Request.Headers.UserAgent.ToString().Contains("Studio", StringComparison.OrdinalIgnoreCase);
        var asksPlace = ctx.Request.Query["expectedAssetType"].ToString().Equals("Place", StringComparison.OrdinalIgnoreCase) || ctx.Request.Query["assetTypeId"] == "9";
        if (!studio && !asksPlace) return null;
        if (await Editable(ctx, id) is not { } place) return null;
        var opened = Opened.TryGetValue((me.Id, id), out var until) && until > DateTime.UtcNow;
        if (opened || asksPlace) return place;
        return await db.CatalogItems.AnyAsync(i => i.Id == id) ? null : place;
    }

    // Studio's real "New > Baseplate": Roblox's Baseplate template place (develop.roblox.com/v1/gametemplates, place 95206881),
    // which Studio downloads with the signed-in account. It is fetched once through RobloxAssetFetch (Assets:CookieFile),
    // converted to XML and kept under Uploads/templates; until that works, the built-in plate below stands in.
    public const long BaseplateTemplatePlaceId = 95206881;
    static readonly SemaphoreSlim TemplateGate = new(1);
    static DateTime _templateRetryAt;

    public string TemplateFile => Path.Combine(store.Root, "templates", "Baseplate.rbxlx");

    public async Task<byte[]> DefaultBaseplate()
    {
        if (System.IO.File.Exists(TemplateFile)) return await System.IO.File.ReadAllBytesAsync(TemplateFile);
        if (DateTime.UtcNow < _templateRetryAt) return Baseplate();
        await TemplateGate.WaitAsync();
        try
        {
            if (System.IO.File.Exists(TemplateFile)) return await System.IO.File.ReadAllBytesAsync(TemplateFile);
            var bytes = await assetFetch.Get(BaseplateTemplatePlaceId, place: BaseplateTemplatePlaceId);
            if (bytes is null) { _templateRetryAt = DateTime.UtcNow.AddMinutes(10); log.LogWarning("Baseplate template: Roblox did not hand out place {Id} (needs Assets:CookieFile); using the built-in plate", BaseplateTemplatePlaceId); return Baseplate(); }
            var xml = await AsXml(bytes);
            var text = System.Text.Encoding.UTF8.GetString(xml, 0, Math.Min(xml.Length, 1 << 20));
            if (!text.Contains("<roblox", StringComparison.Ordinal) || !text.Contains("class=\"Workspace\"", StringComparison.Ordinal))
            { _templateRetryAt = DateTime.UtcNow.AddMinutes(10); return Baseplate(); }
            Directory.CreateDirectory(Path.GetDirectoryName(TemplateFile)!);
            await System.IO.File.WriteAllBytesAsync(TemplateFile, xml);
            log.LogInformation("Baseplate template: saved Roblox's Baseplate ({Bytes} bytes)", xml.Length);
            return xml;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _templateRetryAt = DateTime.UtcNow.AddMinutes(10);
            log.LogWarning("Baseplate template failed: {Error}", e.Message);
            return Baseplate();
        }
        finally { TemplateGate.Release(); }
    }

    // A new place: Studio's Baseplate (a 2048×16×2048 grey plate and a spawn), for a place with no version yet.
    public static byte[] Baseplate() => System.Text.Encoding.UTF8.GetBytes("""
<roblox xmlns:xmime="http://www.w3.org/2005/05/xmlmime" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xsi:noNamespaceSchemaLocation="http://www.roblox.com/roblox.xsd" version="4">
<Item class="Workspace" referent="RBX0"><Properties><string name="Name">Workspace</string><bool name="FilteringEnabled">true</bool></Properties>
<Item class="Camera" referent="RBX1"><Properties><string name="Name">Camera</string><CoordinateFrame name="CFrame"><X>0</X><Y>20</Y><Z>20</Z><R00>1</R00><R01>0</R01><R02>0</R02><R10>0</R10><R11>0.7071</R11><R12>0.7071</R12><R20>0</R20><R21>-0.7071</R21><R22>0.7071</R22></CoordinateFrame></Properties></Item>
<Item class="Part" referent="RBX2"><Properties><string name="Name">Baseplate</string><bool name="Anchored">true</bool><bool name="Locked">true</bool><int name="BrickColor">194</int><Color3uint8 name="Color3uint8">4284769380</Color3uint8><token name="Material">256</token><CoordinateFrame name="CFrame"><X>0</X><Y>-8</Y><Z>0</Z><R00>1</R00><R01>0</R01><R02>0</R02><R10>0</R10><R11>1</R11><R12>0</R12><R20>0</R20><R21>0</R21><R22>1</R22></CoordinateFrame><Vector3 name="size"><X>2048</X><Y>16</Y><Z>2048</Z></Vector3></Properties></Item>
<Item class="SpawnLocation" referent="RBX3"><Properties><string name="Name">SpawnLocation</string><bool name="Anchored">true</bool><int name="BrickColor">194</int><Color3uint8 name="Color3uint8">4288914085</Color3uint8><CoordinateFrame name="CFrame"><X>0</X><Y>0.5</Y><Z>0</Z><R00>1</R00><R01>0</R01><R02>0</R02><R10>0</R10><R11>1</R11><R12>0</R12><R20>0</R20><R21>0</R21><R22>1</R22></CoordinateFrame><Vector3 name="size"><X>12</X><Y>1</Y><Z>12</Z></Vector3></Properties>
<Item class="Decal" referent="RBX4"><Properties><string name="Name">Decal</string><Content name="Texture"><url>rbxasset://textures/SpawnLocation.png</url></Content><token name="Face">1</token></Properties></Item></Item>
</Item>
<Item class="Lighting" referent="RBX5"><Properties><string name="Name">Lighting</string></Properties></Item>
<Item class="ReplicatedFirst" referent="RBX6"><Properties><string name="Name">ReplicatedFirst</string></Properties></Item>
<Item class="ReplicatedStorage" referent="RBX7"><Properties><string name="Name">ReplicatedStorage</string></Properties></Item>
<Item class="ServerScriptService" referent="RBX8"><Properties><string name="Name">ServerScriptService</string></Properties></Item>
<Item class="ServerStorage" referent="RBX9"><Properties><string name="Name">ServerStorage</string></Properties></Item>
<Item class="StarterGui" referent="RBX10"><Properties><string name="Name">StarterGui</string></Properties></Item>
<Item class="StarterPack" referent="RBX11"><Properties><string name="Name">StarterPack</string></Properties></Item>
<Item class="StarterPlayer" referent="RBX12"><Properties><string name="Name">StarterPlayer</string></Properties>
<Item class="StarterPlayerScripts" referent="RBX13"><Properties><string name="Name">StarterPlayerScripts</string></Properties></Item>
<Item class="StarterCharacterScripts" referent="RBX14"><Properties><string name="Name">StarterCharacterScripts</string></Properties></Item></Item>
<Item class="Teams" referent="RBX15"><Properties><string name="Name">Teams</string></Properties></Item>
<Item class="SoundService" referent="RBX16"><Properties><string name="Name">SoundService</string></Properties></Item>
<Item class="Chat" referent="RBX17"><Properties><string name="Name">Chat</string></Properties></Item>
<Item class="TextChatService" referent="RBX18"><Properties><string name="Name">TextChatService</string></Properties></Item>
</roblox>
""");
}

// The dashboard's "Baseplate" start for a new experience: the same place Studio's New > Baseplate gives (see DefaultBaseplate).
[Microsoft.AspNetCore.Mvc.ApiController]
public sealed class BaseplateTemplateController(StudioPlaces places) : Microsoft.AspNetCore.Mvc.ControllerBase
{
    [Microsoft.AspNetCore.Mvc.HttpGet("/creator-hub/api/templates/baseplate")]
    public async Task<Microsoft.AspNetCore.Mvc.IActionResult> Get()
    {
        HttpContext.RequireUser();
        return File(await places.DefaultBaseplate(), "application/xml", "Baseplate.rbxlx");
    }
}
