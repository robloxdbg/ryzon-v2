using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// Profile decorations, chosen in the avatar editor (brand/frames.js) and drawn on profiles:
//  - avatar frames: Discord's avatar decorations (Site/collectibles/avatar-decorations.json, from tools/collectibles-snapshot.py).
//    The art is 224px over a 184px avatar, so it is centred at 224/184 of the avatar's size.
//  - nameplates: Discord's, 448x84, a still PNG and a WebM on Discord's CDN, with a colour palette.
//  - profile effects: Discord's, layers of 450x880 APNGs played over the profile card on Discord's timings.
// The catalogs are snapshots in Site/collectibles (tools/collectibles-snapshot.py). The art goes through
// /_h/ryzon/collectibles/{kind}/{id}/{slot}, fetched once and then served from Uploads:Dir/collectibles-art, so pages never
// load it from a third party. A user's choices are the profileFrame / nameplate / profileEffect keys of their Settings.
// Decorations are a Boost Plus perk: only Boost Plus members can put them on, and they only show while it is active (a lapsed
// member keeps their choices, hidden, until they renew).
public static partial class Collectibles
{
    public const string FrameKey = "profileFrame", NameplateKey = "nameplate", EffectKey = "profileEffect";

    public sealed record Frame(string Id, string Name, bool Animated);
    public sealed record Nameplate(string Id, string Name, string? Palette, string Path, bool OnDiscord);
    public sealed record Layer(bool Loop, int Duration, int Start, int LoopDelay, int ZIndex);
    public sealed record Effect(string Id, string Name, Layer[] Layers);
    sealed record Catalog<T>(List<T> Items, Dictionary<string, T> ById);

    [GeneratedRegex(@"^(?:a_)?[0-9a-f]{32}$")] public static partial Regex FrameId();
    [GeneratedRegex(@"^nameplates/[a-z0-9_]+/[a-z0-9_]+/$")] private static partial Regex NameplatePath();
    [GeneratedRegex(@"^[a-z0-9_]{1,80}$")] public static partial Regex NameplateId();
    [GeneratedRegex(@"^\d{17,20}$")] public static partial Regex EffectId();

    static JsonDocument Read(string file) => JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Site", "collectibles", file)));
    static Catalog<T> Index<T>(List<T> items, Func<T, string> id) => new(items, items.GroupBy(id).ToDictionary(g => g.Key, g => g.First()));

    static readonly Lazy<Catalog<Frame>> FrameData = new(() =>
    {
        using var doc = Read("avatar-decorations.json");
        var frames = doc.RootElement.EnumerateArray()
            .Select(f => new Frame(f.GetProperty("id").GetString() ?? "", (f.GetProperty("name").GetString() ?? "").Trim(), f.GetProperty("animated").GetBoolean()))
            .Where(f => FrameId().IsMatch(f.Id) && f.Name.Length > 0).DistinctBy(f => f.Id).ToList();
        return Index(frames, f => f.Id);
    });

    static readonly Lazy<Catalog<Nameplate>> NameplateData = new(() =>
    {
        using var doc = Read("nameplates.json");
        var list = doc.RootElement.EnumerateArray()
            .Select(n => new Nameplate(n.GetProperty("id").GetString() ?? "", n.GetProperty("name").GetString() ?? "",
                n.TryGetProperty("palette", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null, n.GetProperty("path").GetString() ?? "",
                !n.TryGetProperty("source", out var src) || src.GetString() != "elwey"))
            .Where(n => NameplateId().IsMatch(n.Id) && NameplatePath().IsMatch(n.Path) && n.Name.Length > 0).ToList();
        return Index(list, n => n.Id);
    });

    static readonly Lazy<Catalog<Effect>> EffectData = new(() =>
    {
        using var doc = Read("profile-effects.json");
        var list = doc.RootElement.EnumerateArray()
            .Select(e => new Effect(e.GetProperty("id").GetString() ?? "", e.GetProperty("name").GetString() ?? "",
                e.GetProperty("layers").EnumerateArray().Select(l => new Layer(l.GetProperty("loop").GetBoolean(), l.GetProperty("duration").GetInt32(),
                    l.GetProperty("start").GetInt32(), l.GetProperty("loopDelay").GetInt32(), l.GetProperty("zIndex").GetInt32())).ToArray()))
            .Where(e => EffectId().IsMatch(e.Id) && e.Name.Length > 0 && e.Layers.Length is > 0 and <= 10).ToList();
        return Index(list, e => e.Id);
    });

    public static IReadOnlyList<Frame> Frames => FrameData.Value.Items;
    public static IReadOnlyList<Nameplate> Nameplates => NameplateData.Value.Items;
    public static IReadOnlyList<Effect> Effects => EffectData.Value.Items;
    public static Frame? GetFrame(string id) => FrameData.Value.ById.GetValueOrDefault(id);
    public static Nameplate? GetNameplate(string id) => NameplateData.Value.ById.GetValueOrDefault(id);
    public static Effect? GetEffect(string id) => EffectData.Value.ById.GetValueOrDefault(id);

    public sealed record Equipped(Frame? Frame, Nameplate? Nameplate, Effect? Effect);

    public static Equipped Of(string? settings)
    {
        if (string.IsNullOrWhiteSpace(settings)) return new(null, null, null);
        JsonObject? o;
        try { o = JsonNode.Parse(settings) as JsonObject; } catch (JsonException) { return new(null, null, null); }
        if (o is null) return new(null, null, null);
        return new(
            o[FrameKey] is JsonValue f && f.TryGetValue(out string? fid) ? GetFrame(fid) : null,
            o[NameplateKey] is JsonValue n && n.TryGetValue(out string? nid) ? GetNameplate(nid) : null,
            o[EffectKey] is JsonValue e && e.TryGetValue(out string? eid) ? GetEffect(eid) : null);
    }

    const string Base = "/_h/ryzon/collectibles";

    // Boost Plus is the 2000-tier membership (EconomyController.BoostPlus).
    public static Task<List<long>> BoostPlus(AppDb db, IEnumerable<long> ids)
    {
        var list = ids.ToList(); var now = DateTime.UtcNow;
        return db.PremiumMemberships.Where(p => list.Contains(p.UserId) && p.Tier == 2000 && p.ExpiresAt > now).Select(p => p.UserId).ToListAsync();
    }

    public static object Json(Frame f) => new
    {
        id = f.Id, name = f.Name, animated = f.Animated, imageUrl = $"{Base}/frames/{f.Id}/{(f.Animated ? "animated" : "static")}", stillUrl = $"{Base}/frames/{f.Id}/static",
    };

    public static object Json(Nameplate n) => new
    {
        id = n.Id, name = n.Name, palette = n.Palette, imageUrl = $"{Base}/nameplates/{n.Id}/static", videoUrl = $"{Base}/nameplates/{n.Id}/video",
    };

    public static object Json(Effect e) => new
    {
        id = e.Id, name = e.Name, thumbUrl = $"{Base}/effects/{e.Id}/thumb",
        layers = e.Layers.Select((l, i) => new { src = $"{Base}/effects/{e.Id}/l{i}", loop = l.Loop, duration = l.Duration, start = l.Start, loopDelay = l.LoopDelay, zIndex = l.ZIndex }),
    };

    public static object Json(Equipped e) => new
    {
        frame = e.Frame is null ? null : Json(e.Frame),
        nameplate = e.Nameplate is null ? null : Json(e.Nameplate),
        effect = e.Effect is null ? null : Json(e.Effect),
    };

    // the APNG as is, or its first frame at 160px
    public static string FrameArt(Frame f, bool animated) => "https://cdn.discordapp.com/avatar-decoration-presets/" + f.Id + (animated ? ".png?passthrough=true" : ".png?size=480&passthrough=false");
    // Discord's CDN, or elwey.fr's copy for the few Discord no longer serves
    public static string NameplateArt(Nameplate n, bool video) =>
        (n.OnDiscord ? "https://cdn.discordapp.com/assets/collectibles/" : "https://elwey.fr/assets/collectibles/") + n.Path + (video ? "asset.webm" : "static.png");
    public static string EffectArt(Effect e, string slot) => "https://elwey.fr/assets/collectibles/profile_effects/" + e.Id + "_" + slot + ".png";
}

[ApiController]
public class CollectiblesController(AppDb db, IConfiguration cfg, IHttpClientFactory http) : ControllerBase
{
    static object Page<T>(IEnumerable<T> found, int cursor, int limit, Func<T, object> json)
    {
        var all = found as ICollection<T> ?? found.ToList();
        var page = all.Skip(cursor).Take(limit).ToList();
        return new { total = all.Count, data = page.Select(json), nextCursor = cursor + limit < all.Count ? (cursor + limit).ToString() : null };
    }

    static string[] Words(string? keyword) => (keyword ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(8).ToArray();
    static bool Has(string text, string word) => text.Contains(word, StringComparison.OrdinalIgnoreCase);

    // How many of each there are, for the picker's tabs.
    [HttpGet("/_h/ryzon/collectibles")]
    public object Counts() => new { frames = Collectibles.Frames.Count, nameplates = Collectibles.Nameplates.Count, effects = Collectibles.Effects.Count };

    // Avatar frames (Discord avatar decorations).
    [HttpGet("/_h/ryzon/collectibles/frames")]
    public object Frames(string? keyword = null, bool animated = false, int cursor = 0, int limit = 60)
    {
        var words = Words(keyword);
        return Page(Collectibles.Frames.Where(f => (!animated || f.Animated) && words.All(w => Has(f.Name, w))).ToList(),
            Math.Max(0, cursor), Math.Clamp(limit, 1, 120), f => Collectibles.Json(f));
    }

    [HttpGet("/_h/ryzon/collectibles/nameplates")]
    public object Nameplates(string? keyword = null, string? palette = null, int cursor = 0, int limit = 60)
    {
        var words = Words(keyword);
        return Page(Collectibles.Nameplates.Where(n => (string.IsNullOrEmpty(palette) || n.Palette == palette) && words.All(w => Has(n.Name, w))).ToList(),
            Math.Max(0, cursor), Math.Clamp(limit, 1, 120), n => Collectibles.Json(n));
    }

    [HttpGet("/_h/ryzon/collectibles/effects")]
    public object Effects(string? keyword = null, int cursor = 0, int limit = 60)
    {
        var words = Words(keyword);
        return Page(Collectibles.Effects.Where(e => words.All(w => Has(e.Name, w))).ToList(), Math.Max(0, cursor), Math.Clamp(limit, 1, 120), e => Collectibles.Json(e));
    }

    // What users wear, for drawing it on profiles (only Boost Plus members with something on are listed).
    [HttpGet("/_h/ryzon/collectibles/users")]
    public async Task<object> Users(string? userIds)
    {
        var ids = (userIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => long.TryParse(s, out var v) ? v : 0).Where(v => v > 0).Distinct().Take(100).ToList();
        var members = await Collectibles.BoostPlus(db, ids);
        var rows = await db.Users.AsNoTracking().Where(u => members.Contains(u.Id)).Select(u => new { u.Id, u.Settings }).ToListAsync();
        return new
        {
            data = rows.Select(r => (r.Id, On: Collectibles.Of(r.Settings))).Where(r => r.On.Frame is not null || r.On.Nameplate is not null || r.On.Effect is not null)
                .Select(r => new { userId = r.Id, collectibles = Collectibles.Json(r.On) }),
        };
    }

    // Whether you can use decorations (Boost Plus) and what you have on; the avatar editor's button shows only for members.
    [HttpGet("/_h/ryzon/collectibles/me")]
    public async Task<object> Me()
    {
        var me = HttpContext.RequireUser();
        var eligible = (await Collectibles.BoostPlus(db, [me.Id])).Count > 0;
        var settings = await db.Users.AsNoTracking().Where(u => u.Id == me.Id).Select(u => u.Settings).SingleAsync();
        return new { eligible, collectibles = Collectibles.Json(eligible ? Collectibles.Of(settings) : new Collectibles.Equipped(null, null, null)) };
    }

    // Puts on or takes off any of the three: {frame, nameplate, effect}, each an id or null; a key left out stays as it is.
    [HttpPost("/_h/ryzon/collectibles/equip")]
    public async Task<object> Equip([FromBody] JsonElement body)
    {
        var me = HttpContext.RequireUser();
        if (body.ValueKind != JsonValueKind.Object) throw ApiException.BadRequest(1, "Invalid request.");
        if ((await Collectibles.BoostPlus(db, [me.Id])).Count == 0) throw ApiException.Forbidden(5, "Profile decorations are a Boost Plus perk.");
        string saved = "{}";
        await UserSettingsStore.UpdateAsync(db, me.Id, stored => { Apply(stored); saved = stored.ToJsonString(); });
        return Collectibles.Json(Collectibles.Of(saved));

        void Apply(JsonObject stored)
        {
        if (body.TryGetProperty("frame", out var f))
        {
            if (f.ValueKind == JsonValueKind.Null) stored.Remove(Collectibles.FrameKey);
            else if (f.ValueKind == JsonValueKind.String && Collectibles.GetFrame(f.GetString()!) is { } frame) stored[Collectibles.FrameKey] = frame.Id;
            else throw ApiException.BadRequest(2, "That avatar frame doesn't exist.");
        }
        if (body.TryGetProperty("nameplate", out var n))
        {
            if (n.ValueKind == JsonValueKind.Null) stored.Remove(Collectibles.NameplateKey);
            else if (n.ValueKind == JsonValueKind.String && Collectibles.GetNameplate(n.GetString()!) is { } plate) stored[Collectibles.NameplateKey] = plate.Id;
            else throw ApiException.BadRequest(3, "That nameplate doesn't exist.");
        }
        if (body.TryGetProperty("effect", out var e))
        {
            if (e.ValueKind == JsonValueKind.Null) stored.Remove(Collectibles.EffectKey);
            else if (e.ValueKind == JsonValueKind.String && Collectibles.GetEffect(e.GetString()!) is { } effect) stored[Collectibles.EffectKey] = effect.Id;
            else throw ApiException.BadRequest(4, "That profile effect doesn't exist.");
        }
        }
    }

    [HttpGet("/_h/ryzon/collectibles/frames/{id}/{slot:regex(^(animated|static)$)}")]
    public Task<IActionResult> FrameArt(string id, string slot, CancellationToken ct)
    {
        if (!Collectibles.FrameId().IsMatch(id) || Collectibles.GetFrame(id) is not { } f) return Task.FromResult<IActionResult>(NotFound());
        var animated = slot == "animated" && f.Animated;
        return Art($"frames/{f.Id}{(animated ? "" : "_480")}.png", Collectibles.FrameArt(f, animated), "image/png", ct);
    }

    [HttpGet("/_h/ryzon/collectibles/nameplates/{id}/{slot:regex(^(static|video)$)}")]
    public Task<IActionResult> NameplateArt(string id, string slot, CancellationToken ct)
    {
        if (!Collectibles.NameplateId().IsMatch(id) || Collectibles.GetNameplate(id) is not { } n) return Task.FromResult<IActionResult>(NotFound());
        var video = slot == "video";
        return Art($"nameplates/{n.Id}/{(video ? "asset.webm" : "static.png")}", Collectibles.NameplateArt(n, video), video ? "video/webm" : "image/png", ct);
    }

    [HttpGet("/_h/ryzon/collectibles/effects/{id}/{slot:regex(^(thumb|l\\d)$)}")]
    public Task<IActionResult> EffectArt(string id, string slot, CancellationToken ct)
    {
        if (!Collectibles.EffectId().IsMatch(id) || Collectibles.GetEffect(id) is not { } e) return Task.FromResult<IActionResult>(NotFound());
        if (slot == "thumb")
        {
            // pre-rendered small (tools/collectibles-snapshot.py); the full-size preview is only fetched if one is missing
            var small = Path.Combine(AppContext.BaseDirectory, "Site", "collectibles", "effect-thumbs", e.Id + ".webp");
            if (System.IO.File.Exists(small))
            {
                Response.Headers.CacheControl = "public, max-age=31536000, immutable";
                return Task.FromResult<IActionResult>(PhysicalFile(small, "image/webp"));
            }
        }
        else if (int.Parse(slot[1..]) >= e.Layers.Length) return Task.FromResult<IActionResult>(NotFound());
        return Art($"effects/{e.Id}/{slot}.png", Collectibles.EffectArt(e, slot), "image/png", ct);
    }

    static readonly ConcurrentDictionary<string, SemaphoreSlim> Fetching = new();

    // Serves a cached copy of the art, fetching it the first time (one fetch per file even when many ask at once).
    async Task<IActionResult> Art(string relative, string upstream, string type, CancellationToken ct)
    {
        var root = Path.GetFullPath(Path.Combine(cfg["Uploads:Dir"] ?? Path.Combine(AppContext.BaseDirectory, "uploads"), "collectibles-art"));
        var path = Path.GetFullPath(Path.Combine(root, relative));
        if (!path.StartsWith(root + Path.DirectorySeparatorChar)) return NotFound();
        if (!System.IO.File.Exists(path))
        {
            var gate = Fetching.GetOrAdd(path, _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync(ct);
            try
            {
                if (!System.IO.File.Exists(path))
                {
                    using var res = await http.CreateClient("cdn").GetAsync(upstream, HttpCompletionOption.ResponseHeadersRead, ct);
                    if (!res.IsSuccessStatusCode) return StatusCode(res.StatusCode == System.Net.HttpStatusCode.NotFound ? 404 : 502);
                    var bytes = await res.Content.ReadAsByteArrayAsync(ct);
                    if (bytes.Length is 0 or > 32 << 20) return StatusCode(502);
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    await System.IO.File.WriteAllBytesAsync(tmp, bytes, ct);
                    System.IO.File.Move(tmp, path, true);
                }
            }
            finally { gate.Release(); Fetching.TryRemove(path, out _); }
        }
        Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        return PhysicalFile(path, type, enableRangeProcessing: true);
    }
}
