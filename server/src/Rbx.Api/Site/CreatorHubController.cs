using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;






[ApiController]
public partial class CreatorHubController(AppDb db, IConfiguration config, CreatorStore store, CreatorScope scope) : ControllerBase
{
    const int MaxExperiences = 50;
    static readonly string[] Visibilities = ["public", "private"];


    string DomainFor()
    {
        var host = Request.Host.Host;
        var domains = (config["Site:Domains"] ?? config["Site:Domain"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var d in domains)
            if (host.Equals(d, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase)) return d;
        return config["Site:Domain"] ?? "";
    }

                                                                                                      
    internal static bool HasCreateHost(IConfiguration config, string domain) =>
        (config["Site:CreatorDomains"] ?? "ryzon.wtf").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Contains(domain, StringComparer.OrdinalIgnoreCase);

    string StudioUrl()
    {
        var d = DomainFor();
        return HasCreateHost(config, d) ? $"https://create.{d}/" : "/creator-hub";
    }

    string MainUrl()
    {
        var d = DomainFor();
        return string.IsNullOrEmpty(d) ? "/" : $"https://{d}/";
    }

                                                                                                                               
    const string AssetsHost = "https://assets.create.roblox.com";
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> Rewritten = new();

                                                                                                                                                         
    [GeneratedRegex(@"""https://([a-z0-9-]+)\.roblox\.com""")]
    private static partial Regex BareHost();

                                                                                                                                      
    [GeneratedRegex(@"""https://""\.concat\(([\w$]+),""\.""\)\.concat\(""roblox\.com""\)|""https://""\.concat\(([\w$]+),""\.roblox\.com""\)")]
    private static partial Regex RuntimeHost();

    [GeneratedRegex(@"""https://ecsv2\.""\.concat\(([\w$]+)\)")]
    private static partial Regex EventHost();

    static string Localize(string text)
    {
        text = text.Replace(AssetsHost, "/_h/create-assets");
        text = BareHost().Replace(text, "(location.origin+\"/_h/$1\")");
        text = RuntimeHost().Replace(text, m => $"(location.origin+\"/_h/\".concat({(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value)}))");
        text = text.Replace("\"https://ecsv2.\".concat(\"roblox.com\")", "(location.origin+\"/_h/ecsv2\")");
        text = EventHost().Replace(text, "(location.origin+\"/_h/ecsv2\"+(0&&$1||\"\"))");
        text = text.Replace("\"https://www.\".concat(\"roblox.com\"", "location.origin.replace(\"//create.\",\"//\").concat(\"\"");
        text = text.Replace("\"/barista-feature-flags/", "\"/_h/apis/barista-feature-flags/");
        return SiteRewrite.Text(text);
    }

    string CreateRoot => Path.Combine(config["Pages:Root"] ?? Path.Combine(AppContext.BaseDirectory, "pages"), "create");

    [HttpGet("/creator-hub")]
    [HttpGet("/creator-hub/{**path}", Order = 1)]
    public IActionResult Legacy(string? path = null)
    {
        if (path is not null && path.StartsWith("api/", StringComparison.OrdinalIgnoreCase)) return NotFound();
        // Only the nav's Create link, sent on to the create host (or /_h/create without one): the dashboard isn't served at /creator-hub.
        return Redirect(HasCreateHost(config, DomainFor()) ? StudioUrl() : "/_h/create");
    }

    // The Creator Dashboard is the Svelte app in /creator-dashboard, built into Site/create-app so it ships with every
    // deploy. Each dashboard route gets its index.html; the app routes on the client.
    static string AppDir => Path.Combine(AppContext.BaseDirectory, "Site", "create-app");

    [HttpGet("/_h/create")]
    [HttpGet("/_h/create/{**path}")]
    public IActionResult CreateHost(string? path = null)
    {
        var p = (path ?? "").Trim('/');
        if (p.Contains("..") || Path.HasExtension(p) && !p.EndsWith(".html")) return NotFound();
        Response.Headers.CacheControl = "no-cache";
        // The Creator Hub's Studio setup page, where Studio is downloaded (tools/studio-package/build_setup_page.py).
        if (p is "docs/studio/setup" or "docs/en-us/studio/setup")
            return PhysicalFile(Path.Combine(AppContext.BaseDirectory, "Site", "studio-download", "setup.html"), "text/html; charset=utf-8");
        return PhysicalFile(Path.Combine(AppDir, "index.html"), "text/html; charset=utf-8");
    }

    static readonly Dictionary<string, string> StudioDownloadFiles = new()
    {
        ["setup.css"] = "text/css; charset=utf-8", ["setup.js"] = "text/javascript; charset=utf-8", ["toolbar-update.png"] = "image/png",
    };

    [HttpGet("/_h/studio-download/{name}")]
    public IActionResult StudioDownload(string name)
    {
        if (!StudioDownloadFiles.TryGetValue(name, out var type)) return NotFound();
        Response.Headers.CacheControl = "no-cache";
        return PhysicalFile(Path.Combine(AppContext.BaseDirectory, "Site", "studio-download", name), type);
    }

    [HttpGet("/_h/create-app/{**path}")]
    public IActionResult CreateApp(string path)
    {
        if (!SafePath().IsMatch(path) || SafeFiles.Under(AppDir, path) is not { } file) return NotFound();
        if (!System.IO.File.Exists(file) || !Types.TryGetContentType(file, out var type)) return NotFound();
        // Built chunks have content hashes in their names; create.css is versioned by a query string.
        Response.Headers.CacheControl = path.StartsWith("assets/") || Request.QueryString.HasValue ? "public, max-age=31536000, immutable" : "no-cache";
        return PhysicalFile(file, type);
    }

    static readonly FileExtensionContentTypeProvider Types = new();

    [HttpGet("/_h/create-assets/{**path}")]
    public async Task<IActionResult> CreateAssets(string path, [FromServices] IHttpClientFactory http)
    {
        if (!SafePath().IsMatch(path) || SafeFiles.Under(Path.Combine(CreateRoot, "assets"), path) is not { } file) return NotFound();
        if (!System.IO.File.Exists(file))
        {
            try
            {
                var bytes = await http.CreateClient().GetByteArrayAsync($"{AssetsHost}/{path}");
                var cache = Path.Combine(CreateRoot, "assets");
                if (bytes.Length > 64 * 1024 * 1024 || !DiskBudget.TryReserve(cache, bytes.Length, DiskBudget.Cap(config, "CreateAssets", 1024))) return NotFound();
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                await System.IO.File.WriteAllBytesAsync(file, bytes);
            }
            catch { return NotFound(); }
        }
        if (!Types.TryGetContentType(file, out var type)) type = "application/octet-stream";
        Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        if (type is "text/javascript" or "application/javascript" or "text/css")
        {
            var text = Rewritten.GetOrAdd(path, _ => Localize(System.IO.File.ReadAllText(file)));
            return Content(text, type + "; charset=utf-8");
        }
        return PhysicalFile(file, type);
    }

                                                                                                                                     
    [HttpGet("/_h/create-brand/{name}")]
    public IActionResult CreateBrand(string name)
    {
        if (name is not ("create.js" or "system-mark-white.png")) return NotFound();
        Response.Headers.CacheControl = "no-store";
        var file = Path.Combine(AppContext.BaseDirectory, "Site", "brand", name);
        return PhysicalFile(file, name.EndsWith(".js") ? "text/javascript; charset=utf-8" : "image/png");
    }

    [HttpGet("/creator-studio")]
    [HttpGet("/creator-studio/{**path}")]
    public IActionResult CreatorStudio() => Redirect(StudioUrl());

    [GeneratedRegex(@"^[\w./~-]+$")]
    private static partial Regex SafePath();

    [HttpGet("/creator-hub/api/session")]
    public async Task<object> Session()
    {
        var me = HttpContext.CurrentUserOrNull();
        if (me is null) return new { user = (object?)null, groups = Array.Empty<object>() };
        var groups = await scope.Groups(me.Id);
        return new { user = new { id = me.Id, name = me.Username, displayName = me.DisplayName }, groups = groups.Select(g => new { id = g.Id, name = g.Name }) };
    }

    // The experiences of the workspace the dashboard is showing (?groupId= for a group).
    async Task<IQueryable<Experience>> Mine()
    {
        var (type, id) = await scope.Current(HttpContext, CreatorScope.Experiences);
        return db.Experiences.Where(e => e.CreatorType == type && e.CreatorTargetId == id);
    }

    async Task<object> Project(Experience e) => new
    {
        id = e.Id, placeId = e.RootPlaceId, name = e.Name, description = e.Description,
        visibility = e.IsPublic ? "public" : "private", maxPlayers = e.MaxPlayers, genre = e.Genre, visits = e.Visits,
        likes = await db.ExperienceVotes.CountAsync(v => v.ExperienceId == e.Id && v.Up),
        
        playable = store.Read(e.Id).Published > 0,
        promotionalText = store.Read(e.Id).PromotionalText, previewVideoAssetId = store.Read(e.Id).PreviewVideoAssetId,
        contentMaturity = store.Read(e.Id).ContentMaturity, tags = store.Read(e.Id).Tags,
        createdAt = e.CreatedAt, updatedAt = e.UpdatedAt,
    };

    [HttpGet("/creator-hub/api/projects")]
    public async Task<object> Projects()
    {
        var rows = await (await Mine()).AsNoTracking().OrderByDescending(e => e.UpdatedAt).ToListAsync();
        var projects = new List<object>();
        foreach (var e in rows) projects.Add(await Project(e));
        return new { projects, genres = Genres.All };
    }

    [HttpGet("/creator-hub/api/projects/{id:long}")]
    public async Task<object> One(long id) => await Project(await Own(id));

    Task<Experience> Own(long id) => scope.Experience(HttpContext, id);

    
    static void Apply(Experience e, JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object) throw ApiException.BadRequest(1, "Invalid request.");
        string? Text(string key) => !body.TryGetProperty(key, out var v) ? null
            : v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : throw ApiException.BadRequest(1, $"Invalid {key}.");
        if (Text("name") is { } name)
            e.Name = name.Length is >= 1 and <= 50 ? name : throw ApiException.BadRequest(2, "The name must be 1-50 characters.");
        if (Text("description") is { } description)
            e.Description = description.Length <= 1000 ? description : throw ApiException.BadRequest(3, "The description is limited to 1000 characters.");
        if (Text("visibility") is { } visibility)
            e.IsPublic = Visibilities.Contains(visibility) ? visibility == "public" : throw ApiException.BadRequest(4, "Visibility is public or private.");
        if (body.TryGetProperty("maxPlayers", out var m))
            e.MaxPlayers = m.ValueKind == JsonValueKind.Number && m.TryGetInt32(out var n) && n is >= 1 and <= 700
                ? n : throw ApiException.BadRequest(5, "Max players must be 1-700.");
        if (body.TryGetProperty("genre", out var g))
            e.Genre = g.ValueKind == JsonValueKind.Null || g.ValueKind == JsonValueKind.String && g.GetString() == "" ? null
                : g.ValueKind == JsonValueKind.String && Genres.All.Contains(g.GetString()!) ? g.GetString() : throw ApiException.BadRequest(6, "Unknown genre.");
    }

    [HttpPost("/creator-hub/api/projects")]
    public async Task<object> Create([FromBody] JsonElement body)
    {
        var (type, owner) = await scope.Current(HttpContext, CreatorScope.Experiences);
        if (await db.Experiences.CountAsync(x => x.CreatorType == type && x.CreatorTargetId == owner) >= MaxExperiences)
            throw ApiException.Conflict(7, $"You can have at most {MaxExperiences} experiences.");
        var e = new Experience { CreatorType = type, CreatorTargetId = owner, IsPublic = false, Source = RowSource.User };
        Apply(e, body);
        if (e.Name.Length == 0) throw ApiException.BadRequest(2, "The name must be 1-50 characters.");
        db.Experiences.Add(e);
        await db.SaveChangesAsync();
        return await Project(e);
    }

    [HttpPatch("/creator-hub/api/projects/{id:long}")]
    public async Task<object> Update(long id, [FromBody] JsonElement body)
    {
        var e = await Own(id);
        Apply(e, body);
        var card = CardFields(body);
        if (card is not null) store.Change(e.Id, HttpContext.RequireUser().Id, "Updated the game tile", card);
        e.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return await Project(e);
    }

    public static readonly string[] Maturities = ["Minimal", "Mild", "Moderate", "Restricted"];

    // The home page tile fields (ExperienceData): promotionalText, previewVideoAssetId, contentMaturity, tags.
    static Action<ExperienceData>? CardFields(JsonElement body)
    {
        var changes = new List<Action<ExperienceData>>();
        if (body.TryGetProperty("promotionalText", out var p))
        {
            var text = p.ValueKind == JsonValueKind.Null ? null : p.ValueKind == JsonValueKind.String ? p.GetString()!.Trim() : throw ApiException.BadRequest(8, "Invalid promotionalText.");
            if (text?.Length > 50) throw ApiException.BadRequest(8, "The promotional text is limited to 50 characters.");
            changes.Add(d => d.PromotionalText = string.IsNullOrEmpty(text) ? null : text);
        }
        if (body.TryGetProperty("previewVideoAssetId", out var v))
        {
            var id = v.ValueKind == JsonValueKind.Null ? 0 : v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) && n >= 0 ? n : throw ApiException.BadRequest(9, "Invalid previewVideoAssetId.");
            changes.Add(d => d.PreviewVideoAssetId = id);
        }
        if (body.TryGetProperty("contentMaturity", out var m))
        {
            var level = m.ValueKind == JsonValueKind.String ? Maturities.FirstOrDefault(x => x.Equals(m.GetString(), StringComparison.OrdinalIgnoreCase)) : null;
            if (level is null) throw ApiException.BadRequest(10, "contentMaturity is Minimal, Mild, Moderate or Restricted.");
            changes.Add(d => d.ContentMaturity = level);
        }
        if (body.TryGetProperty("tags", out var t))
        {
            if (t.ValueKind != JsonValueKind.Array) throw ApiException.BadRequest(11, "Invalid tags.");
            var tags = t.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString()!.Trim() : throw ApiException.BadRequest(11, "Invalid tags."))
                .Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (tags.Count > 5 || tags.Any(x => x.Length > 30)) throw ApiException.BadRequest(11, "Up to 5 tags of at most 30 characters.");
            changes.Add(d => d.Tags = tags);
        }
        return changes.Count == 0 ? null : d => changes.ForEach(c => c(d));
    }

    [HttpDelete("/creator-hub/api/projects/{id:long}")]
    public async Task<object> Delete(long id)
    {
        var e = await Own(id);
        db.Experiences.Remove(e);
        await db.SaveChangesAsync();
        return new { ok = true };
    }

    
    [HttpGet("/creator-hub/api/assets")]
    public async Task<object> Assets()
    {
        var (type, owner) = await scope.Current(HttpContext, CreatorScope.AvatarItems);
        var rows = await db.CatalogItems.AsNoTracking()
            .Where(i => i.CreatorType == type && i.CreatorTargetId == owner)
            .OrderByDescending(i => i.CreatedAt).Take(200).ToListAsync();
        return new
        {
            assets = rows.Select(i => new
            {
                id = i.Id, name = i.Name, kind = AvatarController.TypeNames.GetValueOrDefault(i.AssetTypeId, i.ItemType.ToString()),
                price = i.IsForSale ? i.PriceRobux : null, forSale = i.IsForSale, createdAt = i.CreatedAt,
                review = i.TakenDownAt == null ? null : i.TakedownReason,
            }),
        };
    }

    [HttpGet("/creator-hub/api/summary")]
    public async Task<object> Summary()
    {
        var mine = await Mine();
        var (type, owner) = await scope.Current(HttpContext, CreatorScope.Experiences);
        var ids = mine.Select(e => e.Id);
        var since = DateTime.UtcNow.AddDays(-7);
        return new
        {
            experiences = await mine.CountAsync(),
            visits = await mine.SumAsync(e => (long?)e.Visits) ?? 0,
            likes = await db.ExperienceVotes.CountAsync(v => v.Up && ids.Contains(v.ExperienceId)),
            players7d = await db.ExperiencePlays.Where(p => p.LastPlayedAt >= since && ids.Contains(p.ExperienceId)).Select(p => p.UserId).Distinct().CountAsync(),
            items = await db.CatalogItems.CountAsync(i => i.CreatorType == type && i.CreatorTargetId == owner),
        };
    }

    
    [HttpGet("/creator-hub/api/analytics/{id:long}")]
    public async Task<object> Analytics(long id, [FromQuery] int days = 14)
    {
        var e = await Own(id);
        days = Math.Clamp(days, 1, 60);
        var first = DateTime.UtcNow.Date.AddDays(1 - days);
        var plays = await db.ExperiencePlays.AsNoTracking().Where(p => p.ExperienceId == e.Id && p.LastPlayedAt >= first).Select(p => p.LastPlayedAt).ToListAsync();
        var votes = await db.ExperienceVotes.AsNoTracking().Where(v => v.ExperienceId == e.Id && v.Up && v.CreatedAt >= first).Select(v => v.CreatedAt).ToListAsync();
        var dates = Enumerable.Range(0, days).Select(i => first.AddDays(i)).ToList();
        return new
        {
            days,
            labels = dates.Select(d => d.ToString("MMM d", System.Globalization.CultureInfo.InvariantCulture)),
            players = dates.Select(d => plays.Count(p => p.Date == d)),
            likes = dates.Select(d => votes.Count(v => v.Date == d)),
        };
    }
}
