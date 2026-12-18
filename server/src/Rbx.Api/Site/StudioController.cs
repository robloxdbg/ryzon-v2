using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// What Studio (0.742) calls besides sign-in (StudioLoginController): opening, saving and publishing places, the Start
// Page's experiences and templates, Game Settings (develop v1/v2), version history, and the services Studio expects to
// answer even where this site has no such feature (Team Create, packages, plugin permissions). The Toolbox is Roblox's
// own: its searches are passed to Roblox (read-only, no account) and inserted assets come through the asset fallback.
[ApiController]
public partial class StudioController(AppDb db, StudioPlaces places, CreatorStore store, CreatorScope scope, IHttpClientFactory http, IConfiguration config, ILogger<StudioController> log) : ControllerBase
{
    const int MaxExperiences = 50;

    CurrentUser Me => HttpContext.RequireUser();

    async Task<StudioPlaces.Place> EditablePlace(long placeId) =>
        await places.Editable(HttpContext, placeId) ?? throw ApiException.Forbidden(1, "You don't have permission to edit this place.");

    async Task<Experience> EditableUniverse(long universeId)
    {
        var e = await db.Experiences.FirstOrDefaultAsync(x => x.Id == universeId);
        return e is not null && await places.CanEdit(Me.Id, e) ? e : throw ApiException.Forbidden(1, "You don't have permission to manage this experience.");
    }

    async Task<string> CreatorName(Experience e) => e.CreatorType == CreatorType.User
        ? await db.Users.Where(u => u.Id == e.CreatorTargetId).Select(u => u.Username).FirstOrDefaultAsync() ?? ""
        : await db.Groups.Where(g => g.Id == e.CreatorTargetId).Select(g => g.Name).FirstOrDefaultAsync() ?? "";

    async Task<object> Universe(Experience e) => new
    {
        id = e.Id, name = e.Name, description = e.Description, isArchived = false, rootPlaceId = e.RootPlaceId, isActive = e.IsPublic,
        privacyType = e.IsPublic ? "Public" : "Private", creatorType = e.CreatorType.ToString(), creatorTargetId = e.CreatorTargetId,
        creatorName = await CreatorName(e), created = e.CreatedAt, updated = e.UpdatedAt,
    };

    object Configuration(Experience e) => new
    {
        allowPrivateServers = false, privateServerPrice = (long?)null, isMeshTextureApiAccessAllowed = false,
        id = e.Id, name = e.Name, description = e.Description, universeAvatarType = "MorphToR15", universeScaleType = "AllScales",
        universeAnimationType = "PlayerChoice", universeCollisionType = "OuterBox", universeBodyType = "Standard", universeJointPositioningType = "Standard",
        isArchived = false, isFriendsOnly = false, genre = e.Genre ?? "All", playableDevices = new[] { "Computer", "Phone", "Tablet", "Console" },
        isForSale = false, price = 0, isStudioAccessToApisAllowed = false, studioAccessToApisAllowed = false, privacyType = e.IsPublic ? "Public" : "Private",
        permissions = new { IsThirdPartyTeleportAllowed = false, IsThirdPartyAssetAllowed = false, IsThirdPartyPurchaseAllowed = false },
        optInRegions = Array.Empty<object>(), maxPlayers = e.MaxPlayers,
    };

    object PlaceJson(StudioPlaces.Place p) => new
    {
        maxPlayerCount = p.Game.MaxPlayers, socialSlotType = "Automatic", customSocialSlotsCount = 1, allowCopying = false,
        currentSavedVersion = places.Versions(p).Select(v => v.Number).DefaultIfEmpty(0).Max(), isAllGenresAllowed = true,
        allowedGearTypes = Array.Empty<string>(), maxPlayersAllowed = 700, id = p.Id, universeId = p.Game.Id, name = p.Name,
        description = p.IsRoot ? p.Game.Description : "", isRootPlace = p.IsRoot,
    };

    static string? Str(JsonElement body, string key) =>
        body.ValueKind == JsonValueKind.Object && body.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    static long? Num(JsonElement body, string key) =>
        body.ValueKind == JsonValueKind.Object && body.TryGetProperty(key, out var v) ? JsonIds.Id(v) : null;

    async Task<JsonElement> Body()
    {
        if (Request.ContentLength is 0 || !(Request.ContentType ?? "").Contains("json", StringComparison.OrdinalIgnoreCase)) return default;
        try { using var doc = await JsonDocument.ParseAsync(Request.Body); return doc.RootElement.Clone(); }
        catch (JsonException) { return default; }
    }

    // ---- open, save, publish ----

    [HttpGet("/_h/apis/studio-open-place/v1/openplace")]
    public async Task<IActionResult> OpenPlace([FromQuery] long placeId)
    {
        // A Start Page template: Roblox's place, opened like on Roblox (the user can't manage it, so check-permissions
        // says NoPermission and Studio opens it as a new, unpublished place; the file comes through the asset fallback).
        if (await places.Find(placeId) is null && await RobloxTemplates.UniverseAsync(http, log, rootPlaceId: placeId) is { } t)
        {
            string S(string k) => t.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
            long L(string k) => t.TryGetProperty(k, out var v) && v.TryGetInt64(out var n) ? n : 0;
            var creatorType = S("creatorType") is { Length: > 0 } ct ? ct : "User";
            return new JsonResult(new
            {
                universe = new
                {
                    Id = L("id"), RootPlaceId = placeId, Name = S("name"), IsArchived = false, CreatorType = creatorType,
                    CreatorTargetId = L("creatorTargetId"), PrivacyType = "Public", Created = S("created"), Updated = S("updated"),
                },
                teamCreateEnabled = false,
                place = new { Id = placeId, Name = S("name"), Creator = new { CreatorType = creatorType, CreatorTargetId = L("creatorTargetId") } },
            }, new JsonSerializerOptions());
        }
        var p = await EditablePlace(placeId);
        StudioPlaces.MarkOpened(Me.Id, placeId);
        return new JsonResult(new
        {
            universe = new
            {
                Id = p.Game.Id, RootPlaceId = p.Game.RootPlaceId, p.Game.Name, IsArchived = false, CreatorType = p.Game.CreatorType.ToString(),
                CreatorTargetId = p.Game.CreatorTargetId, PrivacyType = p.Game.IsPublic ? "Public" : "Private", Created = p.Game.CreatedAt.ToString("o"), Updated = p.Game.UpdatedAt.ToString("o"),
            },
            teamCreateEnabled = false,
            place = new { Id = p.Id, Name = p.Name, Creator = new { CreatorType = p.Game.CreatorType.ToString(), CreatorTargetId = p.Game.CreatorTargetId } },
        }, new JsonSerializerOptions());
    }

    // Studio's Save and Publish send the whole place here; the answer is the new version number. A save that says
    // ispublish=false keeps the published version as it was.
    [HttpPost("/_h/data/Data/Upload.ashx")]
    [HttpPost("/Data/Upload.ashx")]
    [HttpPost("/_h/data/ide/publish/UploadExistingAsset")]
    [HttpPost("/ide/publish/UploadExistingAsset")]
    [RequestSizeLimit(StudioPlaces.MaxPlaceBytes + 65536)]
    public async Task<IActionResult> Upload()
    {
        long? id = null;
        foreach (var name in new[] { "assetid", "assetId", "placeId" })
            if (long.TryParse(Request.Query[name], out var v)) { id = v; break; }
        if (id is not { } placeId) return BadRequest("Missing assetid.");
        var place = await EditablePlace(placeId);
        var flag = Request.Query.FirstOrDefault(q => q.Key.Equals("ispublish", StringComparison.OrdinalIgnoreCase) || q.Key.Equals("publish", StringComparison.OrdinalIgnoreCase)).Value.ToString();
        var publish = !flag.Equals("false", StringComparison.OrdinalIgnoreCase);
        using var memory = new MemoryStream();
        await Request.Body.CopyToAsync(memory);
        var number = await places.Save(place, Me.Id, memory.ToArray(), publish);
        StudioPlaces.MarkOpened(Me.Id, placeId);
        log.LogInformation("studio: {User} {Action} place {Place} version {Version}", Me.Id, publish ? "published" : "saved", placeId, number);
        return Content(number.ToString(), "text/plain");
    }

    [HttpGet("/_h/apis/universes/v1/places/{placeId:long}/publish-status")]
    public async Task<object> PublishStatus(long placeId)
    {
        var p = await EditablePlace(placeId);
        var published = places.Published(p);
        return new { isPublished = published > 0, publishedVersion = published, status = published > 0 ? "Published" : "Unpublished", isPublishing = false };
    }

    [HttpGet("/_h/apis/place-version-history-api/v1/{placeId:long}/history")]
    public async Task<object> History(long placeId, [FromQuery] bool? isPublished, [FromQuery] int pageSize = 25, [FromQuery] string? cursor = null)
    {
        var p = await EditablePlace(placeId);
        var published = places.Published(p);
        var list = places.Versions(p).OrderByDescending(v => v.Number).Where(v => isPublished != true || v.Number == published).ToList();
        var skip = int.TryParse(cursor, out var c) ? c : 0;
        var size = Math.Clamp(pageSize, 1, 100);
        var page = list.Skip(skip).Take(size).ToList();
        return new
        {
            placeVersions = page.Select(v => new
            {
                versionNumber = v.Number, versionId = v.Number, createdTime = v.Created, creatorType = "User", creatorTargetId = v.UserId,
                isPublished = v.Number == published, versionType = v.Number == published ? "Published" : "Saved", fileSize = v.Bytes,
            }),
            nextPageCursor = skip + page.Count < list.Count ? (skip + page.Count).ToString() : null,
        };
    }

    [HttpGet("/_h/develop/v1/assets/{id:long}/published-versions")]
    public async Task<IActionResult> PublishedVersions(long id, [FromQuery] int limit = 10, [FromQuery] string? cursor = null) =>
        await places.Editable(HttpContext, id) is { } p ? Ok(places.VersionList(p, true, limit, cursor)) : NotFound();

    [HttpGet("/_h/develop/v1/assets/{id:long}/latest-saved-version")]
    public async Task<IActionResult> LatestSaved(long id)
    {
        if (await places.Editable(HttpContext, id) is not { } p) return NotFound();
        var latest = places.Versions(p).OrderByDescending(v => v.Number).FirstOrDefault();
        return latest is null ? NotFound() : Ok(StudioPlaces.VersionJson(p, latest, places.Published(p)));
    }

    // Restoring a version saves it again as the newest version and publishes it.
    [HttpPost("/_h/develop/v1/assets/{id:long}/revert-version")]
    public async Task<object> Revert(long id, [FromQuery] int assetVersionNumber)
    {
        var p = await EditablePlace(id);
        var path = places.File(p, assetVersionNumber);
        if (!places.Versions(p).Any(v => v.Number == assetVersionNumber) || !System.IO.File.Exists(path)) throw ApiException.NotFound("No such version.");
        var number = await places.Save(p, Me.Id, await System.IO.File.ReadAllBytesAsync(path), publish: true);
        return new { assetVersionNumber = number };
    }

    [HttpGet("/_h/assetdelivery/v2/assetId/{id:long}/version/{version:int}")]
    public async Task<IActionResult> AssetVersion(long id, int version)
    {
        if (await places.AssetRequest(HttpContext, id) is null) return NotFound(new { errors = new[] { new { code = 404, message = "Request asset was not found" } } });
        return Ok(new { locations = new[] { new { assetFormat = "source", location = $"https://{Request.Host}/_h/assetdelivery/v1/asset?id={id}&version={version}&expectedAssetType=Place" } }, requestId = Guid.NewGuid().ToString("N") });
    }

    // ---- creating experiences and places ----

    async Task<(CreatorType Type, long Id)> Creator(JsonElement body)
    {
        var group = Num(body, "groupId") ?? (long.TryParse(Request.Query["groupId"], out var q) ? q : null);
        if (group is not { } g || g <= 0) return (CreatorType.User, Me.Id);
        return await scope.Allowed(Me.Id, g, CreatorScope.Experiences) ? (CreatorType.Group, g) : throw ApiException.Forbidden(20, "You don't have permission to create experiences for that group.");
    }

    [HttpPost("/_h/apis/universes/v1/universes/create")]
    public async Task<object> CreateUniverse()
    {
        var body = await Body();
        var (type, owner) = await Creator(body);
        if (await db.Experiences.CountAsync(x => x.CreatorType == type && x.CreatorTargetId == owner) >= MaxExperiences)
            throw ApiException.Conflict(7, $"You can have at most {MaxExperiences} experiences.");
        var name = (Str(body, "name") ?? "").Trim();
        var e = new Experience
        {
            CreatorType = type, CreatorTargetId = owner, IsPublic = false, Source = RowSource.User,
            Name = name.Length is >= 1 and <= 50 ? name : "Untitled Experience",
        };
        db.Experiences.Add(e);
        await db.SaveChangesAsync();
        StudioPlaces.MarkOpened(Me.Id, e.RootPlaceId);
        return new { universeId = e.Id, rootPlaceId = e.RootPlaceId };
    }

    async Task<object> AddPlace(long universeId, JsonElement body)
    {
        var e = await EditableUniverse(universeId);
        if (store.Read(e.Id).Places.Count >= 20) throw ApiException.Conflict(12, "The limit is 20 places.");
        var placeId = await db.Database.SqlQueryRaw<long>("SELECT nextval('place_ids') AS \"Value\"").SingleAsync();
        var name = (Str(body, "name") ?? "").Trim();
        name = name.Length is >= 1 and <= 50 ? name : "Place";
        store.ChangeShared(d => d.SubPlaces[placeId] = e.Id);
        store.Change(e.Id, Me.Id, $"Added place {name}", d => d.Places.Add(new SubPlace { PlaceId = placeId, Name = name }));
        StudioPlaces.MarkOpened(Me.Id, placeId);
        return new { placeId };
    }

    [HttpPost("/_h/apis/universes/v1/user/universes/{universeId:long}/places")]
    public async Task<object> CreatePlace(long universeId) => await AddPlace(universeId, await Body());

    // universes/v1/places/{templatePlaceId}/create, with the universe in the body or query.
    [HttpPost("/_h/apis/universes/v1/places/{templatePlaceId:long}/create")]
    public async Task<object> CreatePlaceFromTemplate(long templatePlaceId)
    {
        var body = await Body();
        var universe = Num(body, "universeId") ?? (long.TryParse(Request.Query["universeId"], out var q) ? q : null);
        if (universe is null) throw ApiException.BadRequest(1, "universeId is required.");
        return await AddPlace(universe.Value, body);
    }

    // ---- develop: universes ----

    [HttpGet("/_h/develop/v1/universes/{universeId:long}")]
    public async Task<object> GetUniverse(long universeId) => await Universe(await EditableUniverse(universeId));

    [HttpGet("/_h/develop/v1/universes/multiget")]
    public async Task<object> MultigetUniverses([FromQuery] long[] ids)
    {
        var list = ids.Distinct().Take(100).ToList();
        var rows = await db.Experiences.AsNoTracking().Where(e => list.Contains(e.Id)).ToListAsync();
        var data = new List<object>();
        foreach (var e in rows) if (await places.CanEdit(Me.Id, e)) data.Add(await Universe(e));
        return new { data };
    }

    async Task<object> UniverseList(CreatorType type, long owner, int limit, string? cursor)
    {
        var skip = int.TryParse(cursor, out var c) ? c : 0;
        var size = Math.Clamp(limit, 1, 100);
        var rows = await db.Experiences.AsNoTracking().Where(e => e.CreatorType == type && e.CreatorTargetId == owner)
            .OrderByDescending(e => e.UpdatedAt).Skip(skip).Take(size + 1).ToListAsync();
        var data = new List<object>();
        foreach (var e in rows.Take(size)) data.Add(await Universe(e));
        return new { previousPageCursor = skip > 0 ? Math.Max(0, skip - size).ToString() : null, nextPageCursor = rows.Count > size ? (skip + size).ToString() : null, data };
    }

    [HttpGet("/_h/develop/v1/user/universes")]
    public Task<object> MyUniverses([FromQuery] int limit = 50, [FromQuery] string? cursor = null) => UniverseList(CreatorType.User, Me.Id, limit, cursor);

    [HttpGet("/_h/develop/v1/groups/{groupId:long}/universes")]
    public async Task<object> GroupUniverses(long groupId, [FromQuery] int limit = 50, [FromQuery] string? cursor = null) =>
        await scope.Allowed(Me.Id, groupId, CreatorScope.Experiences) ? await UniverseList(CreatorType.Group, groupId, limit, cursor) : new { data = Array.Empty<object>() };

    [HttpGet("/_h/develop/v1/user/groups/canmanage")]
    public async Task<object> CanManageGroups()
    {
        var groups = new List<object>();
        foreach (var (id, name) in await scope.Groups(Me.Id))
            if (await scope.Allowed(Me.Id, id, CreatorScope.Experiences)) groups.Add(new { id, name });
        return new { data = groups };
    }

    [HttpGet("/_h/develop/v1/user/{userId:long}/canmanage/{assetId:long}")]
    public async Task<object> CanManageAsset(long userId, long assetId)
    {
        if (userId != Me.Id) return new { Success = true, CanManage = false };
        if (await places.Find(assetId) is { } p) return new { Success = true, CanManage = await places.CanEdit(Me.Id, p.Game) };
        var item = await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == assetId);
        var can = item is not null && await scope.CanManage(Me.Id, item.CreatorType, item.CreatorTargetId, CreatorScope.DevelopmentItems);
        return new { Success = true, CanManage = can };
    }

    [HttpGet("/_h/develop/v2/universes/canUserPublish")]
    public async Task<object> CanUserPublish([FromQuery] string? universeIds)
    {
        var ids = (universeIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => long.TryParse(x, out var v) ? v : 0).Where(x => x > 0).Distinct().Take(100).ToList();
        var rows = await db.Experiences.AsNoTracking().Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id);
        var data = new List<object>();
        foreach (var id in ids)
        {
            var can = rows.TryGetValue(id, out var e) && await places.CanEdit(Me.Id, e);
            data.Add(new Dictionary<string, object> { ["universeId"] = id, ["canPublish"] = can, ["UniverseId"] = id, ["CanPublish"] = can });
        }
        return new { data };
    }

    [HttpGet("/_h/develop/v2/universes/{universeId:long}/configuration")]
    public async Task<object> ConfigurationV2(long universeId) => Configuration(await EditableUniverse(universeId));

    [HttpPatch("/_h/develop/v1/universes/{universeId:long}/configuration")]
    [HttpPatch("/_h/develop/v2/universes/{universeId:long}/configuration")]
    public async Task<object> Configure(long universeId)
    {
        var e = await EditableUniverse(universeId);
        var body = await Body();
        if (Str(body, "name") is { } name)
            e.Name = name.Trim().Length is >= 1 and <= 50 ? name.Trim() : throw ApiException.BadRequest(2, "The name must be 1-50 characters.");
        if (Str(body, "description") is { } description)
            e.Description = description.Length <= 1000 ? description : throw ApiException.BadRequest(3, "The description is limited to 1000 characters.");
        if (Str(body, "genre") is { } genre) e.Genre = Genres.All.Contains(genre) ? genre : genre == "All" ? null : e.Genre;
        if (Num(body, "maxPlayers") is { } max && max is >= 1 and <= 700) e.MaxPlayers = (int)max;
        if (Str(body, "privacyType") is { } privacy) e.IsPublic = privacy.Equals("Public", StringComparison.OrdinalIgnoreCase);
        e.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return Configuration(e);
    }

    [HttpPost("/_h/develop/v1/universes/{universeId:long}/activate")]
    public async Task<object> Activate(long universeId) => await SetActive(universeId, true);

    [HttpPost("/_h/develop/v1/universes/{universeId:long}/deactivate")]
    public async Task<object> Deactivate(long universeId) => await SetActive(universeId, false);

    async Task<object> SetActive(long universeId, bool on)
    {
        var e = await EditableUniverse(universeId);
        e.IsPublic = on; e.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return new { };
    }

    [HttpGet("/_h/develop/v1/universes/{universeId:long}/activation-eligibility")]
    public async Task<object> ActivationEligibility(long universeId)
    {
        await EditableUniverse(universeId);
        return new { isEligible = true, canActivate = true, reasons = Array.Empty<string>() };
    }

    [HttpGet("/_h/develop/v1/universes/{universeId:long}/places")]
    [HttpGet("/_h/develop/v2/universes/{universeId:long}/places")]
    [HttpGet("/_h/apis/universes/v1/user/universes/{universeId:long}/places")]
    public async Task<object> UniversePlaces(long universeId, [FromQuery] bool isUniverseCreation = false)
    {
        // A Start Page template (Roblox's universe): its places as Roblox lists them.
        if (!await db.Experiences.AnyAsync(x => x.Id == universeId)
            && await RobloxTemplates.UniverseAsync(http, log, universeId: universeId) is not null
            && await RobloxTemplates.RobloxJsonAsync(http, log, $"https://develop.roblox.com/v2/universes/{universeId}/places?limit=50&sortOrder=Asc") is { } templatePlaces)
            return Content(templatePlaces, "application/json");
        var e = await EditableUniverse(universeId);
        var data = new List<object> { new { id = e.RootPlaceId, universeId = e.Id, name = e.Name, description = e.Description } };
        data.AddRange(store.Read(e.Id).Places.Select(p => (object)new { id = p.PlaceId, universeId = e.Id, name = p.Name, description = "" }));
        return new { previousPageCursor = (string?)null, nextPageCursor = (string?)null, data };
    }

    [HttpGet("/_h/develop/v1/universes/{universeId:long}/permissions")]
    public async Task<object> UniversePermissions(long universeId)
    {
        var e = await db.Experiences.AsNoTracking().FirstOrDefaultAsync(x => x.Id == universeId);
        var can = e is not null && await places.CanEdit(Me.Id, e);
        return new { canManage = can, canCloudEdit = false };
    }

    // ---- develop: places ----

    [HttpGet("/_h/develop/v1/places/{placeId:long}")]
    [HttpGet("/_h/develop/v2/places/{placeId:long}")]
    public async Task<object> GetPlace(long placeId) => PlaceJson(await EditablePlace(placeId));

    [HttpPatch("/_h/develop/v1/places/{placeId:long}")]
    [HttpPatch("/_h/develop/v2/places/{placeId:long}")]
    [HttpPost("/_h/develop/v1/places/{placeId:long}")]
    public async Task<object> UpdatePlace(long placeId)
    {
        var p = await EditablePlace(placeId);
        var body = await Body();
        var name = Str(body, "name")?.Trim();
        if (name is not null && name.Length is < 1 or > 50) throw ApiException.BadRequest(2, "The name must be 1-50 characters.");
        if (p.IsRoot)
        {
            var e = await db.Experiences.FirstAsync(x => x.Id == p.Game.Id);
            if (name is not null) e.Name = name;
            if (Str(body, "description") is { } d && d.Length <= 1000) e.Description = d;
            if (Num(body, "maxPlayerCount") is { } max && max is >= 1 and <= 700) e.MaxPlayers = (int)max;
            e.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }
        else if (name is not null) store.Change(p.Game.Id, Me.Id, $"Renamed place {p.Id}", d => d.Places.First(x => x.PlaceId == p.Id).Name = name);
        return PlaceJson((await places.Find(placeId))!);
    }

    [HttpGet("/_h/develop/v1/places/{placeId:long}/teamcreate/active_session/members")]
    public object ActiveSessionMembers(long placeId) => new { previousPageCursor = (string?)null, nextPageCursor = (string?)null, data = Array.Empty<object>() };

    // ---- templates (Roblox's own, read anonymously) ----

    [HttpGet("/_h/develop/v1/gametemplates")]
    public async Task<IActionResult> GameTemplates() =>
        await RobloxTemplates.ListAsync(http, log) is { } body ? Content(body, "application/json") : Ok(new { data = Array.Empty<object>() });

    // ---- content aliases (Asset Manager): this site keeps none ----
    // Studio's Asset Manager lists a universe's aliases when a place opens; a 404 there makes it say "Failed to load game
    // assets, some Studio features have been disabled".

    [HttpGet("/_h/apis/content-aliases-api/v1/universes/{universeId:long}/aliases")]
    public async Task<object> Aliases(long universeId)
    {
        await EditableUniverse(universeId);
        return new { previousPageCursor = (string?)null, nextPageCursor = (string?)null, data = Array.Empty<object>(), aliases = Array.Empty<object>() };
    }

    [HttpPost("/_h/apis/content-aliases-api/v1/universes/create-alias")]
    [HttpPost("/_h/apis/content-aliases-api/v1/universes/update-alias")]
    [HttpPost("/_h/apis/content-aliases-api/v1/universes/delete-alias")]
    public object ChangeAlias() { HttpContext.RequireUser(); return new { }; }

    // ---- studio-user-data-api: beta features and installed-plugin metadata (none kept; Studio falls back to local) ----
    // 0.742 reads betaFeatures/cursor, BetaFeaturesEnrolled and pluginMetadata; a 404 logs "Failed to load ... from cloud".

    [HttpGet("/_h/apis/studio-user-data-api/beta-feature")]
    [HttpPost("/_h/apis/studio-user-data-api/beta-feature")]
    [HttpPut("/_h/apis/studio-user-data-api/beta-feature")]
    [HttpPatch("/_h/apis/studio-user-data-api/beta-feature")]
    [HttpPost("/_h/apis/studio-user-data-api/beta-feature/initialize")]
    public object BetaFeatures() { HttpContext.RequireUser(); return new { betaFeatures = Array.Empty<object>(), cursor = (string?)null }; }

    [HttpGet("/_h/apis/studio-user-data-api/beta-feature-metadata")]
    public object BetaFeatureMetadata() { HttpContext.RequireUser(); return new { BetaFeaturesEnrolled = Array.Empty<object>(), betaFeatures = Array.Empty<object>(), cursor = (string?)null }; }

    [HttpGet("/_h/apis/studio-user-data-api/plugin-metadata")]
    [HttpPost("/_h/apis/studio-user-data-api/plugin-metadata/batch")]
    public object PluginMetadata() { HttpContext.RequireUser(); return new { pluginMetadata = Array.Empty<object>(), cursor = (string?)null }; }

    [HttpPost("/_h/apis/studio-user-data-api/plugin-metadata")]
    [HttpPut("/_h/apis/studio-user-data-api/plugin-metadata/{pluginAssetId:long}")]
    [HttpPatch("/_h/apis/studio-user-data-api/plugin-metadata/{pluginAssetId:long}")]
    [HttpDelete("/_h/apis/studio-user-data-api/plugin-metadata/{pluginAssetId:long}")]
    public object ChangePluginMetadata() { HttpContext.RequireUser(); return new { }; }

    // ---- Team Create, collaboration: not on this site ----

    [HttpGet("/_h/develop/v1/universes/{universeId:long}/teamcreate")]
    public object TeamCreate(long universeId) => new { isEnabled = false };

    [HttpPatch("/_h/develop/v1/universes/{universeId:long}/teamcreate")]
    public object SetTeamCreate(long universeId) => throw ApiException.BadRequest(1, "Team Create isn't available on this site.");

    [HttpGet("/_h/develop/v1/universes/multiget/teamcreate")]
    public object MultigetTeamCreate([FromQuery] long[] ids) => new { data = ids.Distinct().Take(100).Select(id => new { id, isEnabled = false }) };

    [HttpGet("/_h/develop/v1/universes/{universeId:long}/teamcreate/memberships")]
    public object TeamCreateMembers(long universeId) => new { previousPageCursor = (string?)null, nextPageCursor = (string?)null, data = Array.Empty<object>() };

    [HttpPost("/_h/develop/v1/universes/{universeId:long}/teamcreate/memberships")]
    [HttpDelete("/_h/develop/v1/universes/{universeId:long}/teamcreate/memberships")]
    public object ChangeTeamCreateMembers(long universeId) => throw ApiException.BadRequest(1, "Team Create isn't available on this site.");

    [HttpPost("/_h/develop/v1/team-create-preemptive")]
    [HttpPost("/_h/apis/teamcreate/v1/MultiGetUniversesActiveSessionMembers")]
    public object TeamCreateSessions() => new { data = Array.Empty<object>(), activeSessionMembers = new { } };

    [HttpPost("/_h/apis/team-create-service/v1/GetCanCollaborate")]
    [HttpPost("/_h/apis/team-create-service/v1/MultiGetCanCollaborate")]
    [HttpPost("/_h/apis/team-create-service/v1/MultiUniverseGetCanCollaborate")]
    public object CanCollaborate() => new { canCollaborate = false, data = Array.Empty<object>(), results = Array.Empty<object>() };

    // ---- Studio's per-user settings and plugin lists ----

    [GeneratedRegex("^[A-Za-z0-9_.-]{1,100}$")] private static partial Regex SettingKey();
    const int MaxSetting = 512 * 1024;

    static readonly object SettingWrites = new();
    string? SettingFile(string key) => SettingKey().IsMatch(key) && key.Trim('.').Length > 0
        ? SafeFiles.Under(Path.Combine(store.Root, "studio-userdata", Me.Id.ToString()), key + ".json") : null;

    [HttpGet("/_h/apis/studio-user-settings/v1/user/studiodata/{key}")]
    public async Task<IActionResult> GetStudioData(string key)
    {
        var f = SettingFile(key);
        if (f is null) return BadRequest();
        return System.IO.File.Exists(f) ? Content(await System.IO.File.ReadAllTextAsync(f), "application/json") : NotFound();
    }

    [HttpPost("/_h/apis/studio-user-settings/v1/user/studiodata/{key}")]
    [HttpPut("/_h/apis/studio-user-settings/v1/user/studiodata/{key}")]
    [HttpPatch("/_h/apis/studio-user-settings/v1/user/studiodata/{key}")]
    [RequestSizeLimit(MaxSetting + 1024)]
    public async Task<IActionResult> SetStudioData(string key)
    {
        var f = SettingFile(key);
        if (f is null) return BadRequest();
        using var reader = new StreamReader(Request.Body);
        var text = await reader.ReadToEndAsync();
        if (text.Length > MaxSetting) return StatusCode(413);
        Directory.CreateDirectory(Path.GetDirectoryName(f)!);
        if (Directory.GetFiles(Path.GetDirectoryName(f)!).Length >= 200 && !System.IO.File.Exists(f)) return StatusCode(429);
        // Two saves of one key at once must not open the same file (as DataStoreFiles.Write).
        var temporary = f + "." + Guid.NewGuid().ToString("N") + ".tmp";
        await System.IO.File.WriteAllTextAsync(temporary, text);
        lock (SettingWrites) System.IO.File.Move(temporary, f, overwrite: true); // Windows refuses two renames onto one file at once
        return Ok(new { });
    }

    [HttpGet("/_h/apis/studio-user-settings/plugin-permissions/v2/plugins")]
    [HttpGet("/_h/apis/studio-plugin-api/v1/plugins")]
    [HttpGet("/_h/apis/packages-api/v1/universes/{universeId:long}/packages")]
    [HttpGet("/_h/apis/packages-api/v1/places/{placeId:long}/packages")]
    public object EmptyList() => new { data = Array.Empty<object>(), nextPageCursor = (string?)null, previousPageCursor = (string?)null };

    [HttpGet("/_h/apis/packages-api/v1/canPublish")]
    public object CanPublishPackages() => new { canPublish = false };

    [HttpGet("/_h/publish/v1/asset-quotas")]
    [HttpGet("/_h/apis/publish/v1/asset-quotas")]
    public object AssetQuotas() => new { quotas = new[] { new { duration = "Month", usage = 0, capacity = 100, expirationTime = (DateTime?)null } } };

    [HttpGet("/_h/apis/studio-test-templates-service/v1/test-templates")]
    public object TestTemplates() => new { templates = Array.Empty<object>(), data = Array.Empty<object>() };

    // ---- the Toolbox: Roblox's own marketplace ----

    static readonly ConcurrentDictionary<string, (DateTime Until, int Status, string Type, byte[] Body)> ToolboxCache = new();

    // Searches, home sections and item details are Roblox's (anonymous GETs, cached a few minutes). The signed-in
    // user's inventory, creations, recents and saves are this site's, where there are none yet.
    [HttpGet("/_h/apis/toolbox-service/{version:regex(^v[[12]]$)}/{**path}")]
    public async Task<IActionResult> Toolbox(string version, string path)
    {
        // The user's own assets: inventory (what they own) and creations (what they uploaded), by asset type.
        if (MineRoute().Match(path) is { Success: true } mine && TypeId(mine.Groups["type"].Value) is { } wanted)
            return Ok(await MyAssets(mine.Groups["kind"].Value.ToLowerInvariant(), mine.Groups["who"].Value.ToLowerInvariant(), long.Parse(mine.Groups["id"].Value), wanted));
        if (path.StartsWith("inventory/", StringComparison.OrdinalIgnoreCase) || path.StartsWith("creations/", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("recent/", StringComparison.OrdinalIgnoreCase) || path.StartsWith("saves", StringComparison.OrdinalIgnoreCase))
            return Ok(new { totalResults = 0, filteredKeyword = "", data = Array.Empty<object>(), nextPageCursor = (string?)null, previousPageCursor = (string?)null });
        // Item details for assets made on Ryzon are this site's (their ids mean other things on Roblox); the rest are Roblox's.
        if (path.Equals("items/details", StringComparison.OrdinalIgnoreCase) && await LocalDetails() is { } local) return local;
        if (!ToolboxPath().IsMatch(path) || path.Contains("..")) return NotFound();
        var url = $"https://apis.roblox.com/toolbox-service/{version}/{path}{Request.QueryString}";
        if (url.Length > 4000) return BadRequest();
        if (ToolboxCache.TryGetValue(url, out var hit) && hit.Until > DateTime.UtcNow)
        {
            Response.StatusCode = hit.Status;
            return new FileContentResult(hit.Body, hit.Type);
        }
        try
        {
            var c = http.CreateClient("cdn"); c.Timeout = TimeSpan.FromSeconds(20);
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.UserAgent.ParseAdd("RobloxStudio/WinInet");
            using var res = await c.SendAsync(req);
            var body = await res.Content.ReadAsByteArrayAsync();
            var type = res.Content.Headers.ContentType?.ToString() ?? "application/json";
            if (body.Length > 4 << 20) return StatusCode(502);
            if (ToolboxCache.Count > 2000) ToolboxCache.Clear();
            ToolboxCache[url] = (DateTime.UtcNow.AddMinutes(5), (int)res.StatusCode, type, body);
            Response.StatusCode = (int)res.StatusCode;
            return new FileContentResult(body, type);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            log.LogWarning("toolbox {Path}: {Msg}", path, e.Message);
            return StatusCode(502, new { errors = new[] { new { code = 0, message = "The Toolbox is unavailable right now." } } });
        }
    }

    [GeneratedRegex(@"^(?<kind>inventory|creations)/(?<who>user|group)/(?<id>\d{1,19})/(?<type>[A-Za-z0-9]{1,30})$", RegexOptions.IgnoreCase)]
    private static partial Regex MineRoute();

    static readonly Dictionary<string, int> ToolboxTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["image"] = 1, ["tshirt"] = 2, ["audio"] = 3, ["mesh"] = 4, ["hat"] = 8, ["place"] = 9, ["model"] = 10, ["shirt"] = 11, ["pants"] = 12,
        ["decal"] = 13, ["animation"] = 24, ["plugin"] = 38, ["meshpart"] = 40, ["video"] = 62, ["fontfamily"] = 73,
    };
    static int? TypeId(string t) => int.TryParse(t, out var n) && n > 0 ? n : ToolboxTypes.TryGetValue(t, out var id) ? id : null;

    async Task<object> MyAssets(string kind, string who, long ownerId, int assetType)
    {
        var me = HttpContext.CurrentUserOrNull();
        IQueryable<CatalogItem> items;
        if (who == "user")
        {
            if (me is null || me.Id != ownerId) return EmptyToolbox();
            items = kind == "creations"
                ? db.CatalogItems.Where(i => i.CreatorType == CreatorType.User && i.CreatorTargetId == ownerId && i.Source == RowSource.User)
                : db.UserAssets.Where(u => u.UserId == ownerId).Select(u => u.Item);
        }
        else
        {
            if (me is null || !await scope.CanManage(me.Id, CreatorType.Group, ownerId, CreatorScope.DevelopmentItems)) return EmptyToolbox();
            items = db.CatalogItems.Where(i => i.CreatorType == CreatorType.Group && i.CreatorTargetId == ownerId && i.Source == RowSource.User);
        }
        var ids = await items.Where(i => i.AssetTypeId == assetType && i.TakenDownAt == null).Select(i => i.Id).Distinct().OrderByDescending(i => i).Take(500).ToListAsync();
        return new { totalResults = ids.Count, filteredKeyword = "", data = ids.Select(id => new { id, itemType = "Asset" }), nextPageCursor = (string?)null, previousPageCursor = (string?)null };
    }

    static object EmptyToolbox() => new { totalResults = 0, filteredKeyword = "", data = Array.Empty<object>(), nextPageCursor = (string?)null, previousPageCursor = (string?)null };

    // Roblox's items/details shape, for the requested ids that are assets uploaded on Ryzon. Null when none are.
    async Task<IActionResult?> LocalDetails()
    {
        var ids = Request.Query["assetIds"].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => long.TryParse(x, out var v) ? v : 0).Where(v => v > 0).Distinct().Take(100).ToList();
        if (ids.Count == 0) return null;
        var rows = await db.CatalogItems.AsNoTracking().Where(i => ids.Contains(i.Id) && i.Source == RowSource.User).ToListAsync();
        if (rows.Count == 0) return null;
        var userIds = rows.Where(r => r.CreatorType == CreatorType.User).Select(r => r.CreatorTargetId).Distinct().ToList();
        var groupIds = rows.Where(r => r.CreatorType == CreatorType.Group).Select(r => r.CreatorTargetId).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => (u.Username, u.HasVerifiedBadge));
        var groups = await db.Groups.AsNoTracking().Where(g => groupIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.Name);
        object Detail(CatalogItem i) => new
        {
            asset = new
            {
                id = i.Id, name = i.Name, typeId = i.AssetTypeId, assetSubTypes = Array.Empty<string>(), assetGenres = new[] { "All" }, isEndorsed = false,
                description = i.Description, duration = 0, hasScripts = false, createdUtc = i.CreatedAt, updatedUtc = i.UpdatedAt, isAssetHashApproved = true,
                visibilityStatus = 0, socialLinks = Array.Empty<object>(), previewAssets = new { imagePreviewAssets = Array.Empty<long>(), videoPreviewAssets = Array.Empty<long>() },
                categoryPath = "", capabilities = new { shouldSandbox = i.AssetTypeId == 10 }, objectTypes = Array.Empty<string>(),
            },
            creator = i.CreatorType == CreatorType.User
                ? new { id = i.CreatorTargetId, name = users.GetValueOrDefault(i.CreatorTargetId).Username ?? "", type = 1, isVerifiedCreator = users.GetValueOrDefault(i.CreatorTargetId).HasVerifiedBadge }
                : new { id = i.CreatorTargetId, name = groups.GetValueOrDefault(i.CreatorTargetId) ?? "", type = 2, isVerifiedCreator = false },
            voting = new { showVotes = false, upVotes = 0, downVotes = 0, canVote = false, hasVoted = false, voteCount = 0, upVotePercent = 0 },
        };
        return Ok(new { data = ids.Select(id => rows.FirstOrDefault(r => r.Id == id)).OfType<CatalogItem>().Select(Detail) });
    }

    [GeneratedRegex(@"^[A-Za-z0-9/_\-.:]{1,200}$")] private static partial Regex ToolboxPath();

    [HttpPost("/_h/apis/toolbox-service/v1/insert/asset/{assetId:long}")]
    [HttpPost("/_h/apis/toolbox-service/v2/insert/asset/{assetId:long}")]
    public object RecordInsert(long assetId) => new { };
}
