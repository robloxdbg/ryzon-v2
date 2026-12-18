using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// Donor profile style (Settings › Browser preferences): display-name and profile-text colour ($10+ donors) and font ($20+),
// shown on profiles. Stored in users."Settings".profileStyle {nameColor, textColor, nameFont, textFont}; only values that
// pass Color()/Font() are ever stored or served, and the pages apply them as CSS custom properties, never as stylesheet
// text. A donor whose total drops below a tier keeps the stored choice, but it is not served until they qualify again.
public static partial class ProfileStyle
{
    public const string Key = "profileStyle";
    static readonly string[] Fields = ["nameColor", "textColor", "nameFont", "textFont"];

    public record Font(string Id, string Name, string Style, string Generic);

    // Site/brand/fonts/profile/<Id>.woff2, Latin subsets from Google Fonts; licenses in LICENSES.md there.
    public static readonly Font[] Fonts =
    [
        new("inter", "Inter", "Modern sans", "sans-serif"),
        new("poppins", "Poppins", "Geometric sans", "sans-serif"),
        new("montserrat", "Montserrat", "Modern sans", "sans-serif"),
        new("space-grotesk", "Space Grotesk", "Tech sans", "sans-serif"),
        new("unifraktur-maguntia", "UnifrakturMaguntia", "Blackletter", "serif"),
        new("archivo-black", "Archivo Black", "Bold sans", "sans-serif"),
        new("bebas-neue", "Bebas Neue", "Bold condensed", "sans-serif"),
        new("anton", "Anton", "Bold condensed", "sans-serif"),
        new("oswald", "Oswald", "Condensed sans", "sans-serif"),
        new("nunito", "Nunito", "Rounded sans", "sans-serif"),
        new("cherry-bomb-one", "Cherry Bomb One", "Bubbly", "sans-serif"),
        new("fredoka", "Fredoka", "Rounded bold", "sans-serif"),
        new("comfortaa", "Comfortaa", "Rounded geometric", "sans-serif"),
        new("baloo-2", "Baloo 2", "Rounded playful", "sans-serif"),
        new("playfair-display", "Playfair Display", "Elegant serif", "serif"),
        new("cormorant-garamond", "Cormorant Garamond", "Elegant serif", "serif"),
        new("lora", "Lora", "Book serif", "serif"),
        new("merriweather", "Merriweather", "Sturdy serif", "serif"),
        new("dm-serif-display", "DM Serif Display", "Display serif", "serif"),
        new("cinzel", "Cinzel", "Classical capitals", "serif"),
        new("abril-fatface", "Abril Fatface", "Fat serif", "serif"),
        new("roboto-slab", "Roboto Slab", "Slab serif", "serif"),
        new("rubik-mono-one", "Rubik Mono One", "Heavy geometric caps", "sans-serif"),
        new("orbitron", "Orbitron", "Futuristic", "sans-serif"),
        new("audiowide", "Audiowide", "Futuristic", "sans-serif"),
        new("shrikhand", "Shrikhand", "Retro bold italic", "sans-serif"),
        new("michroma", "Michroma", "Futuristic wide", "sans-serif"),
        new("syncopate", "Syncopate", "Futuristic wide caps", "sans-serif"),
        new("press-start-2p", "Press Start 2P", "8-bit pixel", "monospace"),
        new("silkscreen", "Silkscreen", "Pixel", "monospace"),
        new("vt323", "VT323", "Terminal pixel", "monospace"),
        new("bungee", "Bungee", "Gaming signage", "sans-serif"),
        new("russo-one", "Russo One", "Gaming bold", "sans-serif"),
        new("black-ops-one", "Black Ops One", "Military stencil", "sans-serif"),
        new("caveat", "Caveat", "Handwriting", "cursive"),
        new("pacifico", "Pacifico", "Brush script", "cursive"),
        new("dancing-script", "Dancing Script", "Script", "cursive"),
        new("permanent-marker", "Permanent Marker", "Marker", "cursive"),
        new("great-vibes", "Great Vibes", "Formal script", "cursive"),
        new("indie-flower", "Indie Flower", "Casual handwriting", "cursive"),
        new("satisfy", "Satisfy", "Retro script", "cursive"),
        new("jetbrains-mono", "JetBrains Mono", "Monospace", "monospace"),
        new("space-mono", "Space Mono", "Retro monospace", "monospace"),
        new("major-mono-display", "Major Mono Display", "Geometric mono display", "monospace"),
        new("lobster", "Lobster", "Decorative script", "cursive"),
        new("creepster", "Creepster", "Horror", "sans-serif"),
        new("monoton", "Monoton", "Neon outline", "sans-serif"),
        new("special-elite", "Special Elite", "Typewriter", "monospace"),
        new("bangers", "Bangers", "Comic", "sans-serif"),
        new("righteous", "Righteous", "Retro display", "sans-serif"),
    ];

    static readonly Dictionary<string, Font> ById = Fonts.ToDictionary(f => f.Id, StringComparer.Ordinal);
    public static Font? FontOf(string? id) => id is not null && ById.TryGetValue(id, out var f) ? f : null;

    // \z, not $ ($ also matches before a trailing newline); [0-9], not \d (\d matches any Unicode digit, which int.Parse rejects).
    [GeneratedRegex(@"\A#([0-9A-Fa-f]{3}|[0-9A-Fa-f]{6})\z")] private static partial Regex Hex();
    [GeneratedRegex(@"\Argb\(\s*([0-9]{1,3})\s*,\s*([0-9]{1,3})\s*,\s*([0-9]{1,3})\s*\)\z", RegexOptions.IgnoreCase)] private static partial Regex Rgb();

    // "#RGB", "#RRGGBB" or "rgb(r, g, b)" (0–255) → "#RRGGBB"; anything else → null.
    public static string? Color(string? s)
    {
        s = s?.Trim();
        if (string.IsNullOrEmpty(s) || s.Length > 32) return null;
        if (Hex().Match(s) is { Success: true } h)
        {
            var v = h.Groups[1].Value.ToUpperInvariant();
            return "#" + (v.Length == 3 ? string.Concat(v.Select(c => $"{c}{c}")) : v);
        }
        if (Rgb().Match(s) is not { Success: true } m) return null;
        var parts = new int[3];
        for (var i = 0; i < 3; i++) if ((parts[i] = int.Parse(m.Groups[i + 1].Value)) > 255) return null;
        return $"#{parts[0]:X2}{parts[1]:X2}{parts[2]:X2}";
    }

    public record Style(string? NameColor, string? TextColor, string? NameFont, string? TextFont)
    {
        public bool Empty => NameColor is null && TextColor is null && NameFont is null && TextFont is null;
    }

    // What is stored, re-validated on the way out (the JSON column is shared and could hold anything).
    public static Style Stored(JsonObject? settings)
    {
        string? Str(string k) => settings?[Key] is JsonObject o && o[k] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        return new(Color(Str("nameColor")), Color(Str("textColor")), FontOf(Str("nameFont"))?.Id, FontOf(Str("textFont"))?.Id);
    }

    public static Style Stored(string? settingsJson)
    {
        try { return Stored(string.IsNullOrWhiteSpace(settingsJson) ? null : JsonNode.Parse(settingsJson) as JsonObject); }
        catch (JsonException) { return new(null, null, null, null); }
    }

    // What others see: only the parts the user's current donor tier unlocks.
    public static Style Effective(Style s, DonorPerks p) => new(p.Colors ? s.NameColor : null, p.Colors ? s.TextColor : null, p.Fonts ? s.NameFont : null, p.Fonts ? s.TextFont : null);

    public static object Json(Style s) => new { nameColor = s.NameColor, textColor = s.TextColor, nameFont = s.NameFont, textFont = s.TextFont };

    // Applies a POST body to the stored style. Each field present is set (validated) or cleared (null / ""); a field left
    // out stays. Setting a new value needs the tier; clearing, or re-sending the value already stored, never does.
    public static Style Apply(Style cur, JsonElement body, DonorPerks perks)
    {
        if (body.ValueKind != JsonValueKind.Object) throw ApiException.BadRequest(1, "Invalid request.");
        string? Field(string name, string? current, bool font)
        {
            if (!body.TryGetProperty(name, out var v)) return current;
            if (v.ValueKind == JsonValueKind.Null || (v.ValueKind == JsonValueKind.String && v.GetString()!.Trim() == "")) return null;
            if (v.ValueKind != JsonValueKind.String) throw ApiException.BadRequest(font ? 3 : 2, font ? "Unknown font." : "Enter a color as #RRGGBB, #RGB or rgb(r, g, b).");
            var next = font ? FontOf(v.GetString())?.Id : Color(v.GetString());
            if (next is null) throw ApiException.BadRequest(font ? 3 : 2, font ? "Unknown font." : "Enter a color as #RRGGBB, #RGB or rgb(r, g, b) with values 0–255.");
            if (next != current && !(font ? perks.Fonts : perks.Colors))
                throw ApiException.Forbidden(font ? 5 : 4, font ? "Profile fonts unlock with $20 in donations." : "Profile colors unlock with $10 in donations.");
            return next;
        }
        return new(Field("nameColor", cur.NameColor, false), Field("textColor", cur.TextColor, false), Field("nameFont", cur.NameFont, true), Field("textFont", cur.TextFont, true));
    }

    public static void Write(JsonObject settings, Style s)
    {
        if (s.Empty) { settings.Remove(Key); return; }
        var o = new JsonObject();
        if (s.NameColor is not null) o["nameColor"] = s.NameColor;
        if (s.TextColor is not null) o["textColor"] = s.TextColor;
        if (s.NameFont is not null) o["nameFont"] = s.NameFont;
        if (s.TextFont is not null) o["textFont"] = s.TextFont;
        settings[Key] = o;
    }
}

[ApiController]
public class ProfileStyleController(AppDb db) : ControllerBase
{
    // userId → (when, what others see); dropped on save. Perks are cached 30 s by Donors too.
    static readonly ConcurrentDictionary<long, (DateTime At, ProfileStyle.Style Style)> Cache = new();
    static readonly TimeSpan Ttl = TimeSpan.FromSeconds(30);

    object Perks(DonorPerks p) => new { colors = p.Colors, fonts = p.Fonts, totalCents = p.TotalCents };

    // Your stored style (even parts your tier doesn't unlock right now), your perks, and the font list.
    [HttpGet("/_h/ryzon/profile-style")]
    public async Task<object> Me()
    {
        var me = HttpContext.RequireUser();
        var style = ProfileStyle.Stored(await UserSettingsStore.ReadAsync(db, me.Id));
        var perks = await Donors.PerksAsync(db, me.Id);
        return new { style = ProfileStyle.Json(style), perks = Perks(perks), fonts = ProfileStyle.Fonts.Select(f => new { id = f.Id, name = f.Name, style = f.Style, generic = f.Generic }) };
    }

    [HttpPost("/_h/ryzon/profile-style")]
    public async Task<object> Save([FromBody] JsonElement body)
    {
        var me = HttpContext.RequireUser();
        var perks = await Donors.PerksAsync(db, me.Id);
        ProfileStyle.Style? saved = null;
        await UserSettingsStore.UpdateAsync(db, me.Id, s => ProfileStyle.Write(s, saved = ProfileStyle.Apply(ProfileStyle.Stored(s), body, perks)));
        Cache.TryRemove(me.Id, out _);
        return new { style = ProfileStyle.Json(saved!), perks = Perks(perks) };
    }

    // What profiles draw: {data:[{userId, nameColor, textColor, nameFont, textFont}]}, only users with something to show.
    [HttpGet("/_h/ryzon/profile-style/users")]
    public async Task<object> Users(string? userIds)
    {
        var ids = (userIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => long.TryParse(s, out var v) ? v : 0).Where(v => v > 0).Distinct().Take(100).ToList();
        var now = DateTime.UtcNow;
        var missing = ids.Where(id => !(Cache.TryGetValue(id, out var c) && now - c.At < Ttl)).ToList();
        if (Cache.Count > 20000) Cache.Clear(); // shortcut: crude bound on memory; fine while lookups are per profile view
        if (missing.Count > 0)
        {
            var rows = await db.Users.AsNoTracking().Where(u => missing.Contains(u.Id)).Select(u => new { u.Id, u.Settings }).ToListAsync();
            foreach (var r in rows)
            {
                var stored = ProfileStyle.Stored(r.Settings);
                // Donor lookups only for the few users who picked something.
                Cache[r.Id] = (now, stored.Empty ? stored : ProfileStyle.Effective(stored, await Donors.PerksAsync(db, r.Id)));
            }
        }
        Response.Headers.CacheControl = "private, max-age=30";
        var data = new List<object>();
        foreach (var id in ids)
            if (Cache.TryGetValue(id, out var c) && !c.Style.Empty)
                data.Add(new { userId = id, nameColor = c.Style.NameColor, textColor = c.Style.TextColor, nameFont = c.Style.NameFont, textFont = c.Style.TextFont });
        return new { data };
    }

    // The font files, one per font id; profile pages load only the one or two in use, the picker loads each as it scrolls in.
    [HttpGet("/brand/fonts/profile/{name}")]
    public IActionResult FontFile(string name)
    {
        if (!name.EndsWith(".woff2", StringComparison.Ordinal) || ProfileStyle.FontOf(name[..^6]) is not { } f) return NotFound();
        var path = SafeFiles.Under(Path.Combine(AppContext.BaseDirectory, "Site", "brand", "fonts", "profile"), f.Id + ".woff2");
        if (path is null || !System.IO.File.Exists(path)) return NotFound();
        Response.Headers.CacheControl = Request.Query["v"] == SiteRewrite.Stamp ? "public, max-age=31536000, immutable" : "public, max-age=604800";
        return PhysicalFile(path, "font/woff2");
    }
}
