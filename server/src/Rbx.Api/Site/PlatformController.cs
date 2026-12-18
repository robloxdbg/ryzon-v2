using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;






[ApiController]
public class PlatformController(AppDb db, PlatformConfig config, ILogger<PlatformController> log, IConfiguration config_) : ControllerBase
{
    
    
    [HttpGet("/_h/economy/v1/user/currency")]
    [HttpGet("/_h/economy/v1/users/null/currency")]
    public Task<object> OwnCurrency() => Currency(HttpContext.RequireUser().Id);

    [HttpGet("/_h/economy/v1/users/{id:long}/currency")]
    [HttpGet("/_h/economy/users/{id:long}/currency")]
    public async Task<object> Currency(long id)
    {
        var me = HttpContext.RequireUser();
        if (id != me.Id) throw ApiException.Forbidden(0, "Authorization has been denied for this request.");
        return new { robux = await db.Users.Where(u => u.Id == me.Id).Select(u => u.Robux).FirstAsync() };
    }

    [HttpGet("/_h/friends/v1/user/friend-requests/count")]
    public async Task<object> FriendRequestCount()
    {
        var me = HttpContext.RequireUser();
        return new { count = await db.FriendRequests.CountAsync(r => r.ToUserId == me.Id) };
    }

    [HttpGet("/_h/friends/v1/users/{id:long}/friends/count")]
    public async Task<object> FriendCount(long id)
    {
        if (!await db.Users.AnyAsync(u => u.Id == id)) throw ApiException.NotFound("The target user is invalid or does not exist.");
        return new { count = await db.Friendships.CountAsync(f => f.UserA == id || f.UserB == id) };
    }

    
    [HttpGet("/_h/friends/v1/users/{id:long}/friends/find")]
    public Task<object> FindFriends(long id, [FromQuery] int limit = 50, [FromQuery] string? cursor = null) => FriendPage(id, limit, cursor, null);

    // The friends page's "Search Friends" box: the user's friends whose username or display name contains the query.
    [HttpGet("/_h/friends/v1/users/{id:long}/friends/search")]
    public Task<object> SearchFriends(long id, [FromQuery] string? query, [FromQuery] int limit = 20, [FromQuery] string? cursor = null) =>
        FriendPage(id, limit, cursor, string.IsNullOrWhiteSpace(query) ? null : query.Trim());

    async Task<object> FriendPage(long id, int limit, string? cursor, string? query)
    {
        if (!await db.Users.AnyAsync(u => u.Id == id)) throw ApiException.NotFound("The target user is invalid or does not exist.");
        limit = Math.Clamp(limit, 1, 200);
        var offset = int.TryParse(cursor, out var c) && c > 0 ? c : 0;
        var friends = db.Friendships.Where(f => f.UserA == id).Select(f => f.UserB)
            .Union(db.Friendships.Where(f => f.UserB == id).Select(f => f.UserA));
        if (query is not null)
        {
            var pattern = "%" + query.ToLowerInvariant().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            var all = friends;
            friends = db.Users.Where(u => all.Contains(u.Id) && (EF.Functions.Like(u.Username.ToLower(), pattern) || EF.Functions.Like(u.DisplayName.ToLower(), pattern))).Select(u => u.Id);
        }
        var ids = await friends.OrderBy(x => x).Skip(offset).Take(limit + 1).ToListAsync();
        var more = ids.Count > limit;
        return new Dictionary<string, object?>
        {
            ["PreviousCursor"] = offset > 0 ? Math.Max(0, offset - limit).ToString() : null,
            ["PageItems"] = ids.Take(limit).Select(x => new { id = x }).ToList(),
            ["NextCursor"] = more ? (offset + limit).ToString() : null,
            ["HasMore"] = more,
        };
    }

    [HttpGet("/_h/friends/v1/my/new-friend-requests/count")]
    public async Task<object> NewFriendRequestCount()
    {
        var me = HttpContext.RequireUser();
        return new { count = await db.FriendRequests.CountAsync(r => r.ToUserId == me.Id) };
    }

    

    
    [HttpGet("/_h/notifications/v2/stream-notifications/unread-count")]
    public async Task<object> UnreadNotifications()
    {
        var me = HttpContext.RequireUser();
        var renderable = Rbx.Api.Controllers.NotificationsController.Renderable;
        return new { unreadNotifications = await db.Notifications.CountAsync(n => n.UserId == me.Id && n.ReadAt == null && renderable.Contains(n.Category)), statusMessage = (string?)null };
    }

    
    [HttpPost("/_h/apis/user-profile-api/v1/user/profiles/get-profiles")]
    public async Task<object> GetProfiles()
    {
        using var doc = await JsonDocument.ParseAsync(Request.Body);
        
        var key = doc.RootElement.ValueKind == JsonValueKind.Object
            ? doc.RootElement.EnumerateObject().Select(p => p.Name).FirstOrDefault(n => n.Equals("userIds", StringComparison.OrdinalIgnoreCase)) : null;
        var ids = JsonIds.Ids(doc.RootElement, key ?? "userIds", 200);
        var users = await db.Users.AsNoTracking().Where(x => ids.Contains(x.Id))
            .Select(x => new { x.Id, x.Username, x.DisplayName, x.HasVerifiedBadge }).ToListAsync();
        var subscribed = await db.PremiumMemberships.AsNoTracking().Where(m => ids.Contains(m.UserId) && m.ExpiresAt > DateTime.UtcNow).Select(m => m.UserId).ToListAsync();
        
        var me = HttpContext.CurrentUserOrNull();
        var aliases = me is null ? new Dictionary<long, string>()
            : await db.UserAliases.AsNoTracking().Where(a => a.OwnerUserId == me.Id && ids.Contains(a.TargetUserId)).ToDictionaryAsync(a => a.TargetUserId, a => a.Tag);
        return new
        {
            profileDetails = users.Select(x => new
            {
                userId = x.Id,
                names = new { combinedName = aliases.GetValueOrDefault(x.Id) ?? x.DisplayName, username = x.Username, displayName = x.DisplayName, alias = aliases.GetValueOrDefault(x.Id) ?? "",
                    
                    contactName = "", platformName = "" },
                isVerified = x.HasVerifiedBadge, hasRobloxSubscription = subscribed.Contains(x.Id), isDeleted = false, platformProfileId = "",
            }),
        };
    }

    
    [HttpGet("/_h/locale/v1/locales")]
    public object Locales() => new
    {
        data = new[] { new {
            locale = new { id = 1, locale = "en_us", name = "English(US)", nativeName = "English", language = new { id = 41, name = "English", nativeName = "English", languageCode = "en" } },
            isEnabledForFullExperience = true, isEnabledForSignupAndLogin = true, isEnabledForInGameUgc = true } },
    };

    [HttpGet("/_h/locale/v1/locales/user-localization-locus-supported-locales")]
    public object UserLocales()
    {
        var en = new { id = 1, locale = "en_us", name = "English(US)", nativeName = "English", language = new { id = 41, name = "English", nativeName = "English", languageCode = "en" } };
        return new { signupAndLogin = en, generalExperience = en, ugc = en };
    }

    
    
    [HttpPost("/_h/thumbnails/v1/batch")]
    public async Task<object> ThumbnailBatch([FromServices] Rbx.Api.Site.AvatarRender render)
    {
        var budget = Rbx.Api.Site.AvatarRender.Start(TimeSpan.FromSeconds(4));
        string raw; using (var reader = new StreamReader(Request.Body)) raw = await reader.ReadToEndAsync();
        if (Interlocked.Increment(ref _thumbLogged) <= 40) Console.WriteLine("THUMBREQ " + (raw.Length > 700 ? raw[..700] : raw));
        using var doc = JsonDocument.Parse(raw);
        // Some clients send these as numbers (requestId: 0, size: 150); GetString() threw on them (500 for the whole batch).
        static string? Text(JsonElement e) => e.ValueKind switch { JsonValueKind.String => e.GetString(), JsonValueKind.Number => e.GetRawText(), _ => null };
        // the app may match answers to requests by "alias" instead of "requestId": answer with both
        var circulars = doc.RootElement.ValueKind == JsonValueKind.Array
            ? doc.RootElement.EnumerateArray().Select(x => x.TryGetProperty("isCircular", out var ci) && ci.ValueKind == JsonValueKind.True).ToList()
            : new List<bool>();
        var aliases = doc.RootElement.ValueKind == JsonValueKind.Array
            ? doc.RootElement.EnumerateArray().Select(x => x.TryGetProperty("alias", out var al) && al.ValueKind == JsonValueKind.String ? al.GetString() : null).ToList()
            : new List<string?>();
        var reqs = doc.RootElement.ValueKind == JsonValueKind.Array
            ? doc.RootElement.EnumerateArray().Select(x => (
                RequestId: x.TryGetProperty("requestId", out var r) ? Text(r) : null,
                Type: x.TryGetProperty("type", out var ty) ? Text(ty) : null,
                TargetId: x.TryGetProperty("targetId", out var t) ? JsonIds.Id(t) ?? 0L : x.TryGetProperty("token", out var tk) && long.TryParse(Text(tk), out var tkId) ? tkId : 0L,
                Size: x.TryGetProperty("size", out var sz) ? Text(sz) : null)).ToList()
            : [];
        
        
        var icons = await Rbx.Api.Site.GroupImageStore.CurrentAsync(db, GroupImageKind.Emblem, reqs.Where(r => r.Type == "GroupIcon").Select(r => r.TargetId));
        var avatarIds = reqs.Where(r => r.Type is "AvatarHeadShot" or "Avatar" or "AvatarBust").Select(r => r.TargetId).Distinct().ToList();
        var known = avatarIds.Count == 0 ? [] : await db.Users.Where(u => avatarIds.Contains(u.Id)).Select(u => u.Id).ToListAsync();
        var avatarUrls = new Dictionary<(long, string?, string?), string?>();
        var assetIds = reqs.Where(r => r.Type == "Asset").Select(r => r.TargetId).Distinct().ToList();
        var covers = await GroupImageStore.CoverThumbnailsAsync(db, assetIds);
        // Bundles are never "Asset" targets (the client asks for BundleThumbnail); skipping them stops a place whose id equals a
        // bundle id from showing the bundle as the game's picture.
        var hiddenDrops = await DropGate.HiddenForAsync(db, HttpContext);
        var itemRows = assetIds.Count == 0 ? [] : await db.CatalogItems.AsNoTracking().Where(i => assetIds.Contains(i.Id) && !hiddenDrops.Contains(i.Id) && i.ItemType != ItemType.Bundle).ToDictionaryAsync(i => i.Id);
        foreach (var id in await LandingAssetsController.HeldFromAsync(HttpContext, db, itemRows.Values)) itemRows.Remove(id);
        var itemUrls = new Dictionary<(long, string?), string?>();
        
        
        // Item pictures don't touch the database: the renderer is asked for all of them at once.
        var itemAsks = reqs.Where(r => r.Type == "Asset" && itemRows.ContainsKey(r.TargetId)).Select(r => (r.TargetId, r.Size)).Distinct().ToList();
        var itemPictures = await Task.WhenAll(itemAsks.Select(a => render.Item2dUrl(itemRows[a.TargetId], Rbx.Api.Site.AvatarRender.Size(a.Size))));
        for (var i = 0; i < itemAsks.Count; i++) itemUrls[itemAsks[i]] = itemPictures[i];
        foreach (var r in reqs.Where(r => r.Type == "Asset" && covers.ContainsKey(r.TargetId)))
            itemUrls[(r.TargetId, r.Size)] = covers[r.TargetId];
        var galleryImages = await Rbx.Api.Site.GameMediaStore.AssetThumbnailsAsync(db, assetIds);
        foreach (var r in reqs.Where(r => r.Type == "Asset" && galleryImages.ContainsKey(r.TargetId)))
            itemUrls[(r.TargetId, r.Size)] = galleryImages[r.TargetId];
        var galleries = await Rbx.Api.Site.GameMediaStore.ForAsync(db, reqs.Where(r => r.Type is not null && GameThumbTypes.Contains(r.Type)).Select(r => r.TargetId));
                                                                                                                              
        var placeIds = reqs.Where(r => r.Type == "Asset").Select(r => r.TargetId).Distinct().ToList();
        var games = placeIds.Count == 0 ? [] : await db.Experiences.AsNoTracking().Where(e => placeIds.Contains(e.RootPlaceId)).ToDictionaryAsync(e => e.RootPlaceId, e => e.Id);
        var gameGalleries = await Rbx.Api.Site.GameMediaStore.ForAsync(db, games.Values);
        var iconAsks = reqs.Where(r => r.Type is not null && GameIconTypes.Contains(r.Type)).Select(r => r.TargetId).ToList();
        var universeIcons = await Rbx.Api.Site.GameMediaStore.IconsAsync(db, iconAsks.Concat(games.Values));
        var placeIcons = await Rbx.Api.Site.GameMediaStore.PlaceIconsAsync(db, iconAsks);
        // A private experience's own pictures only for those who may see it; the rest get the default ones.
        var gameAsks = reqs.Where(r => r.Type is not null && (GameIconTypes.Contains(r.Type) || GameThumbTypes.Contains(r.Type))).Select(r => r.TargetId).ToList();
        foreach (var id in await PlacePermissions.HiddenAsync(HttpContext, db, gameAsks.Concat(games.Values))) { galleries.Remove(id); gameGalleries.Remove(id); universeIcons.Remove(id); }
        foreach (var id in await PlacePermissions.HiddenAsync(HttpContext, db, gameAsks, byPlace: true)) placeIcons.Remove(id);
        foreach (var r in reqs.Where(r => r.Type == "Asset" && IsWide(r.Size) && games.ContainsKey(r.TargetId)))
            itemUrls[(r.TargetId, r.Size)] = FirstThumbnail(gameGalleries.GetValueOrDefault(games[r.TargetId]));
        foreach (var r in reqs.Where(r => r.Type == "Asset" && !IsWide(r.Size) && games.ContainsKey(r.TargetId) && !itemUrls.ContainsKey((r.TargetId, r.Size))))
            itemUrls[(r.TargetId, r.Size)] = universeIcons.GetValueOrDefault(games[r.TargetId]) ?? DefaultGameIcon;
        var outfitIds = reqs.Where(r => r.Type == "Outfit").Select(r => r.TargetId).Distinct().ToList();
        var outfits = outfitIds.Count == 0 ? [] : await db.UserOutfits.AsNoTracking().Where(o => outfitIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id);
        var outfitUrls = new Dictionary<(long, string?), string?>();
        // A body bundle's head outfit shows its head, as the head's own catalog picture does.
        var headIds = outfits.Values.Where(o => o.SourceHeadBundleId != null).SelectMany(o => o.CatalogItemIds).Distinct().ToList();
        var heads = headIds.Count == 0 ? [] : await db.CatalogItems.AsNoTracking().Where(i => headIds.Contains(i.Id) && (i.AssetTypeId == 79 || i.AssetTypeId == 17)).ToListAsync();
        foreach (var r in reqs.Where(r => r.Type == "Outfit" && outfits.ContainsKey(r.TargetId)))
        {
            var o = outfits[r.TargetId];
            var head = o.SourceHeadBundleId != null ? heads.FirstOrDefault(h => o.CatalogItemIds.Contains(h.Id)) : null;
            outfitUrls[(r.TargetId, r.Size)] = head is not null ? await render.Item2dUrl(head, Rbx.Api.Site.AvatarRender.Size(r.Size))
                : await render.Outfit2dUrl(db, o, Rbx.Api.Site.AvatarRender.Size(r.Size), bundle: o.SourceBundleId != null);
        }
        
        
        var bundleIds = reqs.Where(r => r.Type == "BundleThumbnail").Select(r => r.TargetId).Distinct().ToList();
        var bundleContents = await Controllers.BundlesController.ContentsAsync(db, bundleIds);
        var knownBundles = bundleIds.Count == 0 ? [] : await db.CatalogItems.AsNoTracking().Where(i => bundleIds.Contains(i.Id) && !hiddenDrops.Contains(i.Id) && i.ItemType == ItemType.Bundle).ToDictionaryAsync(i => i.Id);
        foreach (var id in await LandingAssetsController.HeldFromAsync(HttpContext, db, knownBundles.Values)) knownBundles.Remove(id);
        var bundleUrls = new Dictionary<(long, string?), string?>();
        foreach (var r in reqs.Where(r => r.Type == "BundleThumbnail" && knownBundles.ContainsKey(r.TargetId)))
            bundleUrls[(r.TargetId, r.Size)] = await Controllers.BundlesController.ThumbnailAsync(db, render, knownBundles[r.TargetId], bundleContents[r.TargetId], Rbx.Api.Site.AvatarRender.Size(r.Size));
        // donator profile pictures replace headshots (the app gets the still PNG); everyone else is rendered as before
        var customHeads = await Rbx.Api.Site.ProfilePictures.ProfilePictures.HeadshotsAsync(db, reqs.Where(r => r.Type == "AvatarHeadShot" && known.Contains(r.TargetId)).Select(r => r.TargetId), IsApp);
        foreach (var r in reqs.Where(r => r.Type == "AvatarHeadShot" && customHeads.ContainsKey(r.TargetId))) avatarUrls[(r.TargetId, r.Type, r.Size)] = customHeads[r.TargetId];
        var avatarAsks = reqs.Where(r => r.Type is "AvatarHeadShot" or "Avatar" or "AvatarBust" && known.Contains(r.TargetId) && !(r.Type == "AvatarHeadShot" && customHeads.ContainsKey(r.TargetId))).ToList();
        var rendered = await render.Avatar2dUrls(db, avatarAsks.Select(r => (r.TargetId, r.Type == "Avatar" ? "Avatar" : "AvatarHeadshot", Rbx.Api.Site.AvatarRender.Size(r.Size))));
        foreach (var r in avatarAsks)
            avatarUrls[(r.TargetId, r.Type, r.Size)] = rendered.GetValueOrDefault((r.TargetId, r.Type == "Avatar" ? "Avatar" : "AvatarHeadshot", Rbx.Api.Site.AvatarRender.Size(r.Size)));
        var answers = new
        {
            data = reqs.Select(r =>
            {
                if (r.Type is not null && (GameIconTypes.Contains(r.Type) || GameThumbTypes.Contains(r.Type)))
                    return new { requestId = r.RequestId, errorCode = 0, errorMessage = "", targetId = r.TargetId, state = "Completed", imageUrl = (string?)(GameThumbTypes.Contains(r.Type) ? FirstThumbnail(galleries.GetValueOrDefault(r.TargetId)) : (r.Type == "PlaceIcon" ? placeIcons.GetValueOrDefault(r.TargetId) ?? universeIcons.GetValueOrDefault(r.TargetId) : universeIcons.GetValueOrDefault(r.TargetId) ?? placeIcons.GetValueOrDefault(r.TargetId)) ?? DefaultGameIcon), version = (string?)"TN3" };
                if (r.Type == "Asset" && itemUrls.TryGetValue((r.TargetId, r.Size), out var iu))
                    return new { requestId = r.RequestId, errorCode = 0, errorMessage = "", targetId = r.TargetId, state = iu is null ? "Pending" : "Completed", imageUrl = iu, version = (string?)(iu is null ? null : "TN3") };
                if (r.Type == "BundleThumbnail" && bundleUrls.TryGetValue((r.TargetId, r.Size), out var bu))
                    return new { requestId = r.RequestId, errorCode = 0, errorMessage = "", targetId = r.TargetId, state = bu is null ? "Pending" : "Completed", imageUrl = bu, version = (string?)(bu is null ? null : "TN3") };
                if (r.Type == "Outfit")
                {
                    var ou = outfitUrls.GetValueOrDefault((r.TargetId, r.Size));
                    return new { requestId = r.RequestId, errorCode = 0, errorMessage = "", targetId = r.TargetId, state = ou is not null ? "Completed" : budget.Deferred ? "Pending" : "Error", imageUrl = ou, version = (string?)"TN3" };
                }
                if (r.Type is "AvatarHeadShot" or "Avatar" or "AvatarBust")
                {
                    var au = avatarUrls.GetValueOrDefault((r.TargetId, r.Type, r.Size));
                    return new { requestId = r.RequestId, errorCode = 0, errorMessage = "", targetId = r.TargetId, state = au is not null ? "Completed" : budget.Deferred ? "Pending" : "Error", imageUrl = au, version = (string?)"TN3" };
                }
                if (r.Type is null && r.RequestId?.Contains("::TryOn:") == true)
                {
                    var tu = Rbx.Api.Site.TryOns.Find(HttpContext.CurrentUserOrNull()?.Id ?? 0, r.TargetId, Rbx.Api.Site.AvatarRender.Size(r.Size));
                    return new { requestId = r.RequestId, errorCode = 0, errorMessage = "", targetId = r.TargetId, state = tu is null ? "Pending" : "Completed", imageUrl = tu, version = (string?)(tu is null ? null : "TN3") };
                }
                var (url, pending) = r.Type == "GroupIcon" ? icons.GetValueOrDefault(r.TargetId) : (null, false);
                return new
                {
                    requestId = r.RequestId, errorCode = 0, errorMessage = "", targetId = r.TargetId,
                    state = url is not null ? "Completed" : pending ? "InReview" : "Pending", imageUrl = url, version = (string?)null,
                };
            }).Select(t => t with { imageUrl = ForClient(t.imageUrl) }).ToList(),
        };
        return new
        {
            data = answers.data.Select((t, i) =>
            {
                var node = System.Text.Json.JsonSerializer.SerializeToNode(t)!.AsObject();
                if (i < aliases.Count && aliases[i] is { } alias) node["alias"] = alias;
                // the 0.742 app reads the image URL's own parts (.../<w>/<h>/<Type>/<Format>/<filter>) like Roblox's CDN addresses and
                // treats any other shape as an empty URL: give every image an address of that shape
                if (i < reqs.Count && IsApp && node["imageUrl"]?.GetValue<string>() is { Length: > 0 } image && CdnStyle(image, reqs[i].Type, reqs[i].Size, circulars.ElementAtOrDefault(i), ImageHost(Request)) is { } styled)
                    node["imageUrl"] = styled;
                return (object)node;
            }).ToList(),
        };
    }

    static int _thumbLogged;

    bool IsApp => IsAppRequest(Request);

    /// <summary>The 0.742 player and Studio (both send RobloxApp/&lt;version&gt;; Studio's engine calls also RobloxStudio/).</summary>
    internal static bool IsAppRequest(HttpRequest req)
    {
        var ua = req.Headers.UserAgent.ToString();
        return ua.Contains("Roblox/", StringComparison.OrdinalIgnoreCase) || ua.Contains("RobloxApp", StringComparison.OrdinalIgnoreCase) || ua.Contains("RobloxStudio", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>An absolute image address; for the app in the shape and on the host it accepts.</summary>
    string? Img(string? url, string? type, string? size, bool circular = false) => ClientImage(Request, url, type, size, circular);

    /// <summary>
    /// An image address as the caller can load it: absolute on www when asked through the thumbnails host, and for the app
    /// and Studio (which read the address's own parts like Roblox's CDN addresses) in that shape on t0.
    /// </summary>
    internal static string? ClientImage(HttpRequest req, string? url, string? type, string? size, bool circular = false)
    {
        if (url is null) return null;
        var absolute = ForClient(req, url) ?? url;
        return IsAppRequest(req) && absolute.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? CdnStyle(absolute, type, size, circular, ImageHost(req)) ?? absolute : absolute;
    }

    static readonly string[] ImagePrefixes = ["/thumbs/", "/profile-pictures/", "/group-images/", "/game-media/", "/uploaded-assets/", "/images/", "/cdn/", "/landing-assets/"];

    /// <summary>https://t0.host/thumbs/x&lt;encoded original path&gt;/&lt;w&gt;/&lt;h&gt;/&lt;Type&gt;/Png/&lt;filter&gt;; Program.cs maps it back to the original path.</summary>
    // Studio 0.742 drops rbxthumb:// results whose host is not one of its trusted image hosts (Roblox's CDN hosts and
    // img.youtube.com, RVA 0xc76b740); build_studio.py turns img.youtube.com into imgs.<domain>, so Studio gets that host.
    // The player keeps t0.<domain>.
    // The Windows player trusts imgs.<domain> too once RyzonLauncher rewrites its img.youtube.com entry (t0 never passed its
    // trust check, so nothing that worked changes); Mac players keep t0.
    internal static string ImageHost(HttpRequest req) =>
        req.Headers.UserAgent.ToString() is var ua && (ua.Contains("RobloxStudio", StringComparison.OrdinalIgnoreCase) || ua.Contains("WinInet", StringComparison.OrdinalIgnoreCase)) ? "imgs" : "t0";

    internal static string? CdnStyle(string url, string? type, string? size, bool circular, string host = "t0")
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !ImagePrefixes.Any(p => uri.AbsolutePath.StartsWith(p, StringComparison.Ordinal))) return null;
        var parts = (size ?? "150x150").Split('x');
        if (parts.Length != 2 || !int.TryParse(parts[0], out var w) || !int.TryParse(parts[1], out var h)) { w = 150; h = 150; }
        var kind = type switch { "AvatarHeadShot" => "AvatarHeadshot", null or "" => "Image", _ => new string(type.Where(char.IsAsciiLetterOrDigit).ToArray()) };
        var key = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(uri.PathAndQuery)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        // the app only fetches images from hosts that look like Roblox's image hosts (t0.<domain>), not from www.<domain>
        var domain = uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;
        return $"https://{host}.{domain}/thumbs/x{key}/{w}/{h}/{kind}/Png/{(circular ? "isCircular" : "noFilter")}";
    }

    
    
    static bool IsWide(string? size) => size?.Split('x') is [var w, var h] && int.TryParse(w, out var width) && int.TryParse(h, out var height) && width * 2 >= height * 3;

    string? ForClient(string? url) => ForClient(Request, url);

    // The web client's engine loads images only from absolute addresses on Roblox's image hosts (its trust list has
    // **.rbxcdn.com), and the play page routes those hosts through /proxy/, which serves tr.rbxcdn.com image paths from
    // here (WebClientProxy). Relative addresses never loaded in game: no thumbnails, shop or inventory pictures.
    static string? ForClient(HttpRequest req, string? url) =>
        url is ['/', ..] && req.HttpContext.Items.ContainsKey(WebClientProxy.ProxiedKey) && IsImagePath(url) ? "https://tr.rbxcdn.com" + url
        : url is ['/', ..] && req.Host.Host.StartsWith("thumbnails.", StringComparison.OrdinalIgnoreCase)
            ? $"https://www.{req.Host.Host["thumbnails.".Length..]}{url}" : url;

    internal static bool IsImagePath(string path) =>
        !path.Contains("..", StringComparison.Ordinal) && ImagePrefixes.Any(p => path.StartsWith(p, StringComparison.Ordinal));

    
    
    public const string DefaultGameIcon = "/thumbs/default/game-icon.png", DefaultGameThumbnail = "/thumbs/default/game-thumbnail.png";
    static readonly HashSet<string> GameIconTypes = ["GameIcon", "PlaceIcon", "AutoGeneratedGameIcon", "AutoGeneratedAsset"];
    static readonly HashSet<string> GameThumbTypes = ["GameThumbnail", "GameThumbnails"];

    [HttpGet("/thumbs/default/{name}")]
    public IActionResult DefaultImage(string name, [FromServices] Rbx.Api.Site.SiteShell shell)
    {
        if (name is not ("game-icon.png" or "game-thumbnail.png")) return NotFound();
        Response.Headers.CacheControl = "public, max-age=86400";
        return PhysicalFile(Path.Combine(shell.Root, "defaults", name), "image/png");
    }

    [HttpGet("/_h/thumbnails/v1/games/icons")]
    [HttpGet("/_h/thumbnails/v1/places/gameicons")]
    public async Task<object> GameIcons([FromQuery] string? universeIds, [FromQuery] string? placeIds, [FromQuery] string? size)
    {
        var ids = ((universeIds ?? placeIds) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => long.TryParse(x, out var v) ? v : 0).Where(x => x > 0).Distinct().Take(100).ToList();
        var icons = universeIds is not null ? await Rbx.Api.Site.GameMediaStore.IconsAsync(db, ids) : await Rbx.Api.Site.GameMediaStore.PlaceIconsAsync(db, ids);
        foreach (var id in await PlacePermissions.HiddenAsync(HttpContext, db, icons.Keys, byPlace: universeIds is null)) icons.Remove(id);
        return new { data = ids.Select(id => new { targetId = id, state = "Completed", imageUrl = Img(icons.GetValueOrDefault(id) ?? DefaultGameIcon, "GameIcon", size ?? "150x150"), version = "TN3" }) };
    }

                                                                                                                             
    static string FirstThumbnail(List<GameMedia>? gallery) => gallery is { Count: > 0 } ? Rbx.Api.Site.GameMediaStore.ImageUrl(gallery[0])! : DefaultGameThumbnail;

    IEnumerable<object> ThumbnailList(List<GameMedia>? gallery) => gallery is { Count: > 0 }
        ? gallery.Select(m => (object)new { targetId = m.Kind == GameMediaKind.Image ? Rbx.Api.Site.GameMediaStore.AssetId(m) : 0L, state = "Completed", imageUrl = Img(Rbx.Api.Site.GameMediaStore.ImageUrl(m), "GameThumbnail", "768x432"), version = "TN3" })
        : [new { targetId = 0L, state = "Completed", imageUrl = Img(DefaultGameThumbnail, "GameThumbnail", "768x432"), version = "TN3" }];

    /// <summary>Game pass and developer product icons (the purchase prompt, the game page's Store tab): the picture set on the
    /// Creator Dashboard or copied from Roblox, else the default icon.</summary>
    [HttpGet("/_h/thumbnails/v1/game-passes")]
    [HttpGet("/_h/thumbnails/v1/developer-products/icons")]
    public object ProductIcons([FromQuery] string? gamePassIds, [FromQuery] string? developerProductIds, [FromQuery] string? size, [FromServices] Rbx.Api.Infrastructure.CreatorStore store)
    {
        var pass = gamePassIds is not null;
        var ids = ((gamePassIds ?? developerProductIds) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => long.TryParse(x, out var v) ? v : 0).Where(x => x > 0).Distinct().Take(100).ToList();
        string? Icon(long id) => (pass ? Rbx.Api.Site.GameProducts.Pass(store, id) : Rbx.Api.Site.GameProducts.DevProduct(store, id)) is { IconFile: { } f } ? "/game-media/" + f : null;
        return new { data = ids.Select(id => new { targetId = id, state = "Completed", imageUrl = Img(Icon(id) ?? DefaultGameIcon, pass ? "GamePass" : "DeveloperProduct", size ?? "150x150"), version = "TN3" }) };
    }

    [HttpGet("/_h/thumbnails/v1/games/multiget/thumbnails")]
    public async Task<object> GameThumbnails([FromQuery] string? universeIds)
    {
        var ids = (universeIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => long.TryParse(x, out var v) ? v : 0).Where(x => x > 0).Distinct().Take(100).ToList();
        var galleries = await Rbx.Api.Site.GameMediaStore.ForAsync(db, ids);
        foreach (var id in await PlacePermissions.HiddenAsync(HttpContext, db, galleries.Keys)) galleries.Remove(id);
        return new { data = ids.Select(id => new { universeId = id, error = (object?)null, thumbnails = ThumbnailList(galleries.GetValueOrDefault(id)) }) };
    }

    [HttpGet("/_h/thumbnails/v1/games/{universeId:long}/thumbnails")]
    public async Task<object> GameThumbnailList(long universeId)
    {
        var hidden = await PlacePermissions.HiddenAsync(HttpContext, db, [universeId]);
        var list = ThumbnailList(hidden.Count > 0 ? null : await Rbx.Api.Site.GameMediaStore.ForAsync(db, universeId));
        return new { data = list };
    }

    [HttpGet("/_h/thumbnails/v1/groups/icons")]
    public async Task<object> GroupIcons([FromQuery] string? groupIds)
    {
        var ids = (groupIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => long.TryParse(x, out var v) ? v : 0).Where(x => x > 0).Distinct().Take(100).ToList();
        var icons = await Rbx.Api.Site.GroupImageStore.CurrentAsync(db, GroupImageKind.Emblem, ids);
        return new
        {
            data = ids.Select(id => new
            {
                targetId = id, state = icons[id].Url is not null ? "Completed" : icons[id].Pending ? "InReview" : "Pending",
                imageUrl = Img(icons[id].Url, "GroupIcon", "150x150"), version = (string?)null,
            }),
        };
    }

    
    [HttpGet("/_h/apis/captcha/v1/metadata")]
    public IActionResult CaptchaMetadata() => Content(@"{""funCaptchaPublicKeys"":{""ACTION_TYPE_ASSET_COMMENT"":""63E4117F-E727-42B4-6DAA-C8448E9B137F"",""ACTION_TYPE_CLOTHING_ASSET_UPLOAD"":""63E4117F-E727-42B4-6DAA-C8448E9B137F"",""ACTION_TYPE_FOLLOW_USER"":""63E4117F-E727-42B4-6DAA-C8448E9B137F"",""ACTION_TYPE_GENERIC_CHALLENGE"":""CC30DB96-0C88-4DEB-86E5-6601927ACBB4"",""ACTION_TYPE_GROUP_JOIN"":""63E4117F-E727-42B4-6DAA-C8448E9B137F"",""ACTION_TYPE_GROUP_WALL_POST"":""63E4117F-E727-42B4-6DAA-C8448E9B137F"",""ACTION_TYPE_MARKETPLACE"":""63E4117F-E727-42B4-6DAA-C8448E9B137F"",""ACTION_TYPE_PASSIVE"":""EA7F44A3-D0DF-460D-A66F-1775B978E5E1"",""ACTION_TYPE_SUPPORT_REQUEST"":""63E4117F-E727-42B4-6DAA-C8448E9B137F"",""ACTION_TYPE_WEB_GAMECARD_REDEMPTION"":""1B154715-ACB4-2706-19ED-0DC7E3F7D855"",""ACTION_TYPE_WEB_LOGIN"":""476068BF-9607-4799-B53D-966BE98E2B81"",""ACTION_TYPE_WEB_RESET_PASSWORD"":""476068BF-9607-4799-B53D-966BE98E2B81"",""ACTION_TYPE_WEB_SIGNUP"":""A2A14B1D-1AF3-C791-9BBC-EE33CC7A0A6F""},""captchaVersion"":"""",""disableCaptchaVersionExperiment"":false}", "application/json");

    [HttpGet("/_h/metrics/v1/thumbnails/metadata")]
    public object ThumbnailMetadata() => new { };

    
    public const long RecommendedTopicId = 100000000, ContinueTopicId = 100000003, SponsoredTopicId = 400000000; 

    static object Sort(string topic, long topicId, IEnumerable<long> ids) => new
    {
        topic, topicId, treatmentType = "Carousel",
        recommendationList = ids.Select(id => new { contentType = "Game", contentId = id, contentStringId = id.ToString(), contentMetadata = new { } }),
        nextPageTokenForTopic = (string?)null, numberOfRows = 1, topicLayoutData = new { },
    };

                 
                                                                                                                                      
                                                                                                                                   
                  
    [HttpGet("/_h/apis/discovery-api/omni-recommendation-metadata")]
    [HttpPost("/_h/apis/discovery-api/omni-recommendation-metadata")]
    [RequestSizeLimit(1024 * 1024)]
    public async Task<object> OmniRecommendationMetadata()
    {
        Response.Headers.CacheControl = "no-store";
        var ids = await DiscoveryMetadataIds.ReadAsync(Request);
        var list = ids.ToList();
        var games = await db.Experiences.AsNoTracking().Where(e => e.IsPublic && list.Contains(e.Id))
            .Select(e => new { e.Id, e.RootPlaceId, e.Name, e.Description,
                Up = db.ExperienceVotes.Count(v => v.ExperienceId == e.Id && v.Up), Down = db.ExperienceVotes.Count(v => v.ExperienceId == e.Id && !v.Up) }).ToListAsync();
        var playingIn = Occupancy.For(HttpContext);
        var meta = games.ToDictionary(g => g.Id.ToString(), g => (object)new
        {
            universeId = g.Id, rootPlaceId = g.RootPlaceId, name = g.Name, description = g.Description,
            totalUpVotes = g.Up, totalDownVotes = g.Down, playerCount = playingIn(g.Id, g.RootPlaceId),
            under9 = false, under13 = false, minimumAge = 0, ageRecommendationDisplayName = "",
            friendVisits = Array.Empty<object>(), friendVisitedString = "", isShowSponsoredLabel = false, isSponsored = false, nativeAdData = "",
            layoutDataBySort = new { },
        });
        return new Dictionary<string, object>
        {
            ["contentMetadata"] = new Dictionary<string, object> { ["Game"] = meta, ["CatalogAsset"] = new Dictionary<string, object>(), ["CatalogBundle"] = new Dictionary<string, object>(),
                ["RecommendedFriend"] = new Dictionary<string, object>(), ["GameCoPlay"] = new Dictionary<string, object>() },
        };
    }


                                                                                                                             
    [HttpPost("/_h/apis/discovery-api/v2/home-page")]
    public async Task<IActionResult> HomePage()
    {
        Response.Headers.CacheControl = "no-store";
        var me = HttpContext.CurrentUserOrNull();
        var playingIn = Occupancy.For(HttpContext);
        var ranked = await HomeRecommender.RankAsync(db, me?.Id, playingIn, 120, HttpContext.RequestAborted);
        var continueIds = me is null ? [] : await db.ExperiencePlays.AsNoTracking()
            .Where(p => p.UserId == me.Id && db.Experiences.Any(e => e.Id == p.ExperienceId && e.IsPublic))
            .OrderByDescending(p => p.LastPlayedAt).Select(p => p.ExperienceId).Take(40).ToListAsync();
        var favoriteIds = me is null ? [] : await db.ExperienceFavorites.AsNoTracking()
            .Where(f => f.UserId == me.Id && db.Experiences.Any(e => e.Id == f.ExperienceId && e.IsPublic))
            .OrderByDescending(f => f.CreatedAt).Select(f => f.ExperienceId).Take(40).ToListAsync();
        var curated = config.Curated;
        var sponsored = config.SponsoredExperienceIds;

        // Sponsored games go in among the recommendations as Roblox places its ads: the fifth tile, then every twelfth.
        var tiles = ranked.Where(r => !sponsored.Contains(r.Id)).Select(r => new HomeFeed.Tile(r.Id)).ToList();
        var ids = tiles.Select(t => t.Id).Concat(continueIds).Concat(favoriteIds).Concat(curated.Games.Select(g => g.Id)).Concat(sponsored).Distinct().ToList();
        var games = await Tiles(ids, me, playingIn);
        var ads = sponsored.Where(games.ContainsKey).ToList();
        for (int i = 0, at = 4; i < ads.Count && at <= tiles.Count; i++, at += 12)
            tiles.Insert(at, new HomeFeed.Tile(ads[i], true, await CreatorName(games[ads[i]])));

        var friends = me is null ? 0 : await db.Friendships.CountAsync(f => f.UserA == me.Id || f.UserB == me.Id);
        var curation = new HomeFeed.Curation(curated.Title, curated.Description, curated.Games.Select(g => (g.Id, g.Badge)).ToList());
        var phone = Request.Headers.UserAgent.ToString().Contains("ROBLOX iOS App", StringComparison.OrdinalIgnoreCase);
        return File(HomeFeed.Build(games, tiles, continueIds, favoriteIds, curation, friends, userInfo: phone), "application/x-protobuf");
    }

    // The universe data of the games on the page, with what the experience's creator set for its tile.
    async Task<Dictionary<long, HomeFeed.Game>> Tiles(List<long> ids, CurrentUser? me, Func<long, long, int> playingIn)
    {
        var store = HttpContext.RequestServices.GetRequiredService<CreatorStore>();
        var rows = await db.Experiences.AsNoTracking().Where(e => e.IsPublic && ids.Contains(e.Id)).Select(e => new
        {
            e.Id, e.RootPlaceId, e.Name, e.Description, e.CreatorType, e.CreatorTargetId, e.Genre, e.MaxPlayers, e.CreatedAt, e.UpdatedAt, e.Visits,
            Up = db.ExperienceVotes.Count(v => v.ExperienceId == e.Id && v.Up), Down = db.ExperienceVotes.Count(v => v.ExperienceId == e.Id && !v.Up),
            Favorites = db.ExperienceFavorites.Count(f => f.ExperienceId == e.Id),
        }).ToListAsync();
        // Restricted experiences are 17+: their tiles show Roblox's lock to younger and signed-out visitors.
        var birthdate = me is null ? (DateOnly?)null : await db.Users.AsNoTracking().Where(u => u.Id == me.Id).Select(u => (DateOnly?)u.Birthdate).FirstOrDefaultAsync();
        var adult = birthdate is { } b && b.AddYears(17) <= DateOnly.FromDateTime(DateTime.UtcNow);
        return rows.ToDictionary(e => e.Id, e =>
        {
            var d = store.Read(e.Id);
            var maturity = CreatorHubController.Maturities.Contains(d.ContentMaturity) ? d.ContentMaturity : "Minimal";
            return new HomeFeed.Game(e.Id, e.RootPlaceId, e.Name, e.Description, e.CreatorType == CreatorType.Group ? "Group" : "User", e.CreatorTargetId,
                playingIn(e.Id, e.RootPlaceId), e.Up, e.Down, e.Genre, e.MaxPlayers, e.CreatedAt, e.UpdatedAt, e.Favorites, e.Visits,
                maturity, d.PromotionalText, d.PreviewVideoAssetId, d.Tags, maturity == "Restricted" && !adult);
        });
    }

    async Task<string?> CreatorName(HomeFeed.Game g) => g.CreatorType == "Group"
        ? await db.Groups.AsNoTracking().Where(x => x.Id == g.CreatorId).Select(x => x.Name).FirstOrDefaultAsync()
        : await db.Users.AsNoTracking().Where(x => x.Id == g.CreatorId).Select(x => x.Username).FirstOrDefaultAsync();

    [HttpPost("/_h/apis/discovery-api/omni-recommendation")]
    public async Task<object> OmniRecommendation()
    {
        Response.Headers.CacheControl = "no-store";
        var me = HttpContext.CurrentUserOrNull();
        var popular = (await HomeRecommender.RankAsync(db, me?.Id, Occupancy.For(HttpContext), 60, HttpContext.RequestAborted)).Select(p => p.Id).ToList();
        var games = await db.Experiences.AsNoTracking().Where(e => popular.Contains(e.Id))
            .Select(e => new
            {
                e.Id, e.RootPlaceId, e.Name, e.Description, e.MaxPlayers,
                Up = db.ExperienceVotes.Count(v => v.ExperienceId == e.Id && v.Up),
                Down = db.ExperienceVotes.Count(v => v.ExperienceId == e.Id && !v.Up),
            }).ToListAsync();

        
        var continueIds = me is null ? [] : await db.ExperiencePlays.AsNoTracking()
            .Where(p => p.UserId == me.Id && db.Experiences.Any(e => e.Id == p.ExperienceId && e.IsPublic))
            .OrderByDescending(p => p.LastPlayedAt).Select(p => p.ExperienceId).Take(30).ToListAsync();
        var sponsoredIds = config.SponsoredExperienceIds.Count == 0 ? [] : await db.Experiences.AsNoTracking()
            .Where(e => e.IsPublic && config.SponsoredExperienceIds.Contains(e.Id)).Select(e => e.Id).ToListAsync();
        sponsoredIds = config.SponsoredExperienceIds.Where(sponsoredIds.Contains).ToList(); 
        var extra = continueIds.Concat(sponsoredIds).Except(games.Select(g => g.Id)).ToList();
        games = games.OrderBy(g => popular.IndexOf(g.Id)).ToList();
        if (extra.Count > 0)
            games.AddRange(await db.Experiences.AsNoTracking().Where(e => extra.Contains(e.Id)).Select(e => new
            {
                e.Id, e.RootPlaceId, e.Name, e.Description, e.MaxPlayers,
                Up = db.ExperienceVotes.Count(v => v.ExperienceId == e.Id && v.Up),
                Down = db.ExperienceVotes.Count(v => v.ExperienceId == e.Id && !v.Up),
            }).ToListAsync());

        
        var sorts = new List<object>();
        if (continueIds.Count > 0)
            sorts.Add(Sort("Continue", ContinueTopicId, continueIds));
        if (sponsoredIds.Count > 0)
            sorts.Add(Sort("Sponsored", SponsoredTopicId, sponsoredIds));
        var recommended = games.Where(g => !sponsoredIds.Contains(g.Id) && (!continueIds.Contains(g.Id) || games.Count == continueIds.Count)).Select(g => g.Id).ToList();
        if (recommended.Count > 0) sorts.Add(Sort("Recommended For You", RecommendedTopicId, recommended));

        var playingIn = Occupancy.For(HttpContext);
        var meta = games.ToDictionary(g => g.Id.ToString(), g => (object)new
        {
            universeId = g.Id, rootPlaceId = g.RootPlaceId, name = g.Name, description = g.Description,
            totalUpVotes = g.Up, totalDownVotes = g.Down,
            playerCount = playingIn(g.Id, g.RootPlaceId),
            under9 = false, under13 = false, minimumAge = 0, ageRecommendationDisplayName = "",
            friendVisits = Array.Empty<object>(), friendVisitedString = "", isShowSponsoredLabel = false, isSponsored = sponsoredIds.Contains(g.Id), nativeAdData = "",
            layoutDataBySort = new { },
        });

        return new Dictionary<string, object?>
        {
            
            ["pageType"] = "Home", ["requestId"] = Guid.NewGuid().ToString(), ["sortsRefreshInterval"] = 300,
            ["isSessionExpired"] = false, ["isPartialFeed"] = false, ["globalLayoutData"] = new Dictionary<string, object>(),
            ["sorts"] = sorts,
            
            ["contentMetadata"] = new Dictionary<string, object> { ["Game"] = meta, ["CatalogAsset"] = new Dictionary<string, object>(), ["CatalogBundle"] = new Dictionary<string, object>(),
                ["RecommendedFriend"] = new Dictionary<string, object>(), ["GameCoPlay"] = new Dictionary<string, object>() },
            ["nextPageToken"] = "",
        };
    }

    
    [HttpGet("/_h/apis/universal-app-configuration/v1/behaviors/{name}/content")]
    // The 0.742 desktop app reads its app policy here (Roblox serves the same body as guac-v2's app-policy bundle);
    // a 404 leaves the LuaApp without a policy, so fall back to the recorded guac bundle of the same name.
    public IActionResult Behavior(string name)
    {
        if (config.Behaviors.TryGetValue(name, out var b)) return Content(b.ToJsonString(), "application/json");
        if (Platform2026Controller.Config.Value["/guac-v2/v1/bundles/" + name] is System.Text.Json.Nodes.JsonObject g) return Content(g.ToJsonString(), "application/json");
        // Regional sign-in compliance (Vietnam/China rules): none apply here.
        if (name == "intl-auth-compliance") return Content("{}", "application/json");
        return NotFound(new { errors = new[] { new { code = 0, message = "Behavior is not configured." } } });
    }

    [HttpGet("/_h/apis/rotating-client-service/v1/prelude/latest")]
    [HttpGet("/_h/apis/rotating-client-service/v1/metadata")]
    public object EmptyObject() => new { };

    
    
    [HttpGet("/_h/apis/user-agreements/v1/agreements-resolution/{client}")]
    public object Agreements(string client) => Array.Empty<object>();

    
    [HttpGet("/_h/apis/account-security-service/v1/prompt-assignments")]
    public object PromptAssignments() => Array.Empty<object>();

    
    // IXP. The web bundles POST .../values; the 0.742 engine's IxpController (desktop app and player) POSTs
    // .../valueswithinputs at startup for its user, browser-tracker and other layers. Without an answer every
    // layer stays in the error state ("No 'layers' field"). Each layer is Roblox's shape: its parameters plus the
    // experiment fields the engine's exposure logger reads, null when no experiment applies.
    [HttpPost("/_h/apis/product-experimentation-platform/v1/projects/{p:int}/values")]
    [HttpPost("/_h/apis/product-experimentation-platform/v1/projects/{p:int}/valueswithinputs")]
    public async Task<object> ExperimentValues(int p)
    {
        var layers = new Dictionary<string, object?>();
        JsonDocument? doc = null;
        try { doc = await JsonDocument.ParseAsync(Request.Body); } catch (JsonException) { }
        using (doc)
        {
            foreach (var name in RequestedLayers(doc?.RootElement))
                if (layers.Count < 200 && name.Length is > 0 and <= 200) layers[name] = LayerValues(name);
        }
        return new { layers };
    }

    static IEnumerable<string> RequestedLayers(JsonElement? root)
    {
        if (root is not { ValueKind: JsonValueKind.Object } r) yield break;
        foreach (var key in new[] { "layers", "layerNames" })
        {
            if (!r.TryGetProperty(key, out var l)) continue;
            if (l.ValueKind == JsonValueKind.Object)
                foreach (var layer in l.EnumerateObject()) yield return layer.Name;
            else if (l.ValueKind == JsonValueKind.Array)
                foreach (var item in l.EnumerateArray())
                    if (item.ValueKind == JsonValueKind.String) yield return item.GetString()!;
                    else if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String) yield return n.GetString()!;
        }
    }

    Dictionary<string, object?> LayerValues(string name) => new()
    {
        ["experimentName"] = null,
        ["isAudienceSpecified"] = false,
        ["isAudienceMember"] = null,
        ["segment"] = null,
        ["experimentVariant"] = null,
        ["parameters"] = config.Layer(name),
        ["primaryUnit"] = null,
        ["primaryUnitValue"] = null,
        ["holdoutGroupExperimentName"] = null,
    };

    [HttpGet("/_h/apis/product-experimentation-platform/v1/projects/{p:int}/layers/{layer}/values")]
    public IActionResult ExperimentLayer(int p, string layer) => Content(config.Layer(layer).ToJsonString(), "application/json");

    
    [HttpGet("/_h/ecsv2/www/e.png")]
    [HttpGet("/_h/ecsv2.robloxlabs.com/www/e.png")]
    [HttpGet("/_h/lms/recipe")]
    [HttpGet("/_h/ns1p/p.js")]
    [HttpGet("/_h/www/js/hsts.js")]
    [HttpPost("/_h/metrics/v1/performance/send-measurement")]
    [HttpPost("/_h/thumbnails/v1/measurements")]
    [HttpPost("/_h/assetgame/game/report-event")]
    [HttpPost("/_h/sentry/{**rest}")]
    [HttpPost("/_h/sentry-relay/{**rest}")]
    [HttpPost("/_h/ephemeralcounters/{**rest}")]
    [HttpPost("/_h/apis/realtime-replay-api/{**rest}")]
    [HttpPost("/_h/ecsv2/studio/pbe")]
    [HttpPost("/_h/ecsv2/rcc/pbe")]
    public async Task<IActionResult> Sink()
    {
        // The browser engine's counters and crash reports are the only view of why a web client disconnects, so for a
        // signed-in player they go to the log (printable text only, 4 KB each, 300 a minute in all).
        if (Request.Method == "POST" && HttpContext.CurrentUserOrNull() is { } me
            && (Request.Path.StartsWithSegments("/_h/ephemeralcounters") || Request.Path.StartsWithSegments("/_h/sentry") || Request.Path.StartsWithSegments("/_h/sentry-relay"))
            && WebClientDiagnostics.Take())
        {
            var buffer = new byte[4096]; var read = 0;
            while (read < buffer.Length && await Request.Body.ReadAsync(buffer.AsMemory(read)) is > 0 and var n) read += n;
            var text = new string(System.Text.Encoding.UTF8.GetString(buffer, 0, read).Select(c => c is >= ' ' and <= '~' ? c : ' ').ToArray());
            log.LogInformation("web client diag user={User} {Path} ref={Ref}: {Body}", me.Id, Request.Path.Value, Request.Headers.Referer.ToString(), text);
        }
        return NoContent();
    }

    static class WebClientDiagnostics
    {
        static long minute; static int count;
        public static bool Take()
        {
            var now = DateTime.UtcNow.Ticks / TimeSpan.TicksPerMinute;
            lock (typeof(WebClientDiagnostics)) { if (now != minute) { minute = now; count = 0; } return ++count <= 300; }
        }
    }

    
    [Route("/_h/{**rest}")]
    public IActionResult Unimplemented(string rest)
    {
        log.LogWarning("unimplemented platform call: {M} /_h/{P}", Request.Method, rest.Length > 200 ? rest[..200] + "…" : rest);
        return NotFound(new { errors = new[] { new { code = 0, message = "Not implemented." } } });
    }
}
