using System.Text.Json;
using System.Text.RegularExpressions;

namespace Rbx.Api.Site;

/// <summary>Reads a Roblox experience's public monetisation data (game passes, developer products, badges) so the Creator Hub can
/// copy it into a Ryzon experience. Only Roblox's public endpoints are used, no account.</summary>
public partial class RobloxImport(IHttpClientFactory http)
{
    public sealed record Pass(long Id, string Name, string Description, long? Price, bool ForSale, long? IconAssetId);
    public sealed record DevProduct(long Id, string Name, string Description, long? Price, bool ForSale, long? IconAssetId);
    public sealed record RobloxBadge(long Id, string Name, string Description, bool Enabled, long? IconAssetId);
    public sealed record Result(long UniverseId, string Name, List<Pass> Passes, List<DevProduct> Products, List<RobloxBadge> Badges);

    [GeneratedRegex(@"roblox\.com/(?:[a-z-]+/)?games/(\d+)", RegexOptions.IgnoreCase)] private static partial Regex GameLink();

    HttpClient Client()
    {
        var c = http.CreateClient("cdn");
        c.Timeout = TimeSpan.FromSeconds(25);
        return c;
    }

    async Task<JsonDocument?> Json(string url)
    {
        try
        {
            using var r = await Client().GetAsync(url);
            return r.IsSuccessStatusCode ? await JsonDocument.ParseAsync(await r.Content.ReadAsStreamAsync()) : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { return null; }
    }

    static long? Long(JsonElement e, params string[] names)
    {
        foreach (var n in names)
            if (e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var l)) return l;
        return null;
    }
    static string Str(JsonElement e, params string[] names)
    {
        foreach (var n in names) if (e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String) return v.GetString() ?? "";
        return "";
    }
    static bool Bool(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    /// <summary>A place id, a universe id or a roblox.com games link: Roblox place ids are tried first, then the number as a universe id.</summary>
    public async Task<(long Universe, string Name)?> Resolve(string? input)
    {
        var text = (input ?? "").Trim();
        if (GameLink().Match(text) is { Success: true } m) text = m.Groups[1].Value;
        if (!long.TryParse(text, out var id) || id <= 0) return null;
        long universe = 0;
        using (var d = await Json($"https://apis.roblox.com/universes/v1/places/{id}/universe"))
            if (d is not null && Long(d.RootElement, "universeId") is { } u) universe = u;
        if (universe == 0) universe = id;
        using var info = await Json($"https://games.roblox.com/v1/games?universeIds={universe}");
        var game = info?.RootElement.TryGetProperty("data", out var data) == true && data.GetArrayLength() > 0 ? data[0] : (JsonElement?)null;
        return game is null ? null : (universe, Str(game.Value, "name"));
    }

    /// <summary>The experience's root place on Roblox (0 when Roblox doesn't say).</summary>
    public async Task<long> RootPlace(long universe)
    {
        using var info = await Json($"https://games.roblox.com/v1/games?universeIds={universe}");
        return info?.RootElement.TryGetProperty("data", out var data) == true && data.GetArrayLength() > 0 && Long(data[0], "rootPlaceId") is { } p ? p : 0;
    }

    public async Task<Result> Fetch(long universe, string name)
    {
        var passes = new List<Pass>();
        string? token = null;
        for (var page = 0; page < 10; page++)
        {
            using var d = await Json($"https://apis.roblox.com/game-passes/v1/universes/{universe}/game-passes?passView=Full&pageSize=100" + (token is null ? "" : "&pageToken=" + Uri.EscapeDataString(token)));
            if (d is null || !d.RootElement.TryGetProperty("gamePasses", out var list)) break;
            foreach (var p in list.EnumerateArray())
                if (Long(p, "id") is { } id)
                    passes.Add(new Pass(id, Str(p, "displayName", "name"), Str(p, "displayDescription", "description"), Long(p, "price"), Bool(p, "isForSale"), Long(p, "displayIconImageAssetId", "iconAssetId")));
            token = d.RootElement.TryGetProperty("nextPageToken", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
            if (string.IsNullOrEmpty(token)) break;
        }

        var products = new List<DevProduct>();
        string? cursor = null;
        for (var page = 0; page < 10; page++)
        {
            using var d = await Json($"https://apis.roblox.com/developer-products/v2/universes/{universe}/developerproducts?limit=100" + (cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(cursor)));
            if (d is null || !d.RootElement.TryGetProperty("developerProducts", out var list)) break;
            foreach (var p in list.EnumerateArray())
                if (Long(p, "DeveloperProductId", "TargetId", "id") is { } id)
                    products.Add(new DevProduct(id, Str(p, "DisplayName", "displayName", "Name"), Str(p, "DisplayDescription", "displayDescription", "Description"), Long(p, "PriceInRobux"),
                        Bool(p, "IsForSale"), Long(p, "DisplayIconImageAssetId", "IconImageAssetId")));
            cursor = d.RootElement.TryGetProperty("nextPageCursor", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
            if (string.IsNullOrEmpty(cursor)) break;
        }

        var badges = new List<RobloxBadge>();
        cursor = null;
        for (var page = 0; page < 10; page++)
        {
            using var d = await Json($"https://badges.roblox.com/v1/universes/{universe}/badges?limit=100" + (cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(cursor)));
            if (d is null || !d.RootElement.TryGetProperty("data", out var list)) break;
            foreach (var b in list.EnumerateArray())
                if (Long(b, "id") is { } id)
                    badges.Add(new RobloxBadge(id, Str(b, "displayName", "name"), Str(b, "displayDescription", "description"), !b.TryGetProperty("enabled", out var en) || en.ValueKind != JsonValueKind.False,
                        Long(b, "displayIconImageId", "iconImageId")));
            cursor = d.RootElement.TryGetProperty("nextPageCursor", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
            if (string.IsNullOrEmpty(cursor)) break;
        }
        return new Result(universe, name, passes, products, badges);
    }

    /// <summary>Roblox's thumbnail addresses for a batch of ids: "game-passes" or "developer-products".</summary>
    public async Task<Dictionary<long, string>> IconUrls(string kind, IEnumerable<long> ids)
    {
        var result = new Dictionary<long, string>();
        foreach (var chunk in ids.Distinct().Chunk(100))
        {
            var list = string.Join(',', chunk);
            var url = kind == "game-passes"
                ? $"https://thumbnails.roblox.com/v1/game-passes?gamePassIds={list}&size=150x150&format=Png"
                : $"https://thumbnails.roblox.com/v1/developer-products/icons?developerProductIds={list}&size=150x150&format=Png";
            using var d = await Json(url);
            if (d is null || !d.RootElement.TryGetProperty("data", out var data)) continue;
            foreach (var t in data.EnumerateArray())
                if (Long(t, "targetId") is { } id && Str(t, "imageUrl") is { Length: > 0 } img && Str(t, "state") == "Completed") result[id] = img;
        }
        return result;
    }

    /// <summary>The game's icon (512x512) and up to ten gallery thumbnails (768x432) on Roblox, as image addresses.</summary>
    public async Task<(string? Icon, List<string> Thumbnails)> GameImages(long universe)
    {
        string? icon = null;
        using (var d = await Json($"https://thumbnails.roblox.com/v1/games/icons?universeIds={universe}&size=512x512&format=Png"))
            if (d is not null && d.RootElement.TryGetProperty("data", out var data) && data.GetArrayLength() > 0 && Str(data[0], "state") == "Completed")
                icon = Str(data[0], "imageUrl");
        var thumbs = new List<string>();
        using (var d = await Json($"https://thumbnails.roblox.com/v1/games/multiget/thumbnails?universeIds={universe}&countPerUniverse=10&size=768x432&format=Png"))
            if (d is not null && d.RootElement.TryGetProperty("data", out var data) && data.GetArrayLength() > 0 && data[0].TryGetProperty("thumbnails", out var list))
                foreach (var t in list.EnumerateArray())
                    if (Str(t, "state") == "Completed" && Str(t, "imageUrl") is { Length: > 0 } img) thumbs.Add(img);
        return (string.IsNullOrEmpty(icon) ? null : icon, thumbs.Take(10).ToList());
    }

    /// <summary>The bytes of an image on Roblox's image CDN (tr.rbxcdn.com only), at most 5 MB; null when it can't be had.</summary>
    public async Task<byte[]?> Image(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" || !uri.Host.EndsWith(".rbxcdn.com", StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            using var r = await Client().GetAsync(uri, HttpCompletionOption.ResponseHeadersRead);
            if (!r.IsSuccessStatusCode || r.Content.Headers.ContentLength > 5 * 1024 * 1024) return null;
            var bytes = await r.Content.ReadAsByteArrayAsync();
            return bytes.Length is > 0 and <= 5 * 1024 * 1024 ? bytes : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return null; }
    }
}
