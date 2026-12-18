using System.Collections.Concurrent;
using System.Text.Json;

namespace Rbx.Api.Site;

// Studio's Start Page templates are Roblox's own (develop.roblox.com/v1/gametemplates, read anonymously). Studio then
// asks this site about those Roblox universes and places: their place lists (develop v2/universes/{id}/places), the place
// it opens (studio-open-place) and its product info (economy v2/assets/{id}/details). Only ids that are in Roblox's
// template list are answered from Roblox; everything else stays this site's own.
public static class RobloxTemplates
{
    static readonly TimeSpan Life = TimeSpan.FromHours(6);
    static (DateTime At, string Body)? list;
    static readonly ConcurrentDictionary<string, (DateTime At, string Body)> answers = new();
    static readonly SemaphoreSlim gate = new(1, 1);

    // The gametemplates JSON (cached; the last good copy when Roblox can't be reached).
    public static async Task<string?> ListAsync(IHttpClientFactory http, ILogger log)
    {
        if (list is { } fresh && DateTime.UtcNow - fresh.At < Life) return fresh.Body;
        await gate.WaitAsync();
        try
        {
            if (list is { } again && DateTime.UtcNow - again.At < Life) return again.Body;
            var c = http.CreateClient("cdn"); c.Timeout = TimeSpan.FromSeconds(15);
            var body = await c.GetStringAsync("https://develop.roblox.com/v1/gametemplates");
            using (JsonDocument.Parse(body)) { }
            list = (DateTime.UtcNow, body);
            return body;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            log.LogWarning("game templates: {Msg}", e.Message);
            return list?.Body;
        }
        finally { gate.Release(); }
    }

    // The template universe (the "universe" object of its gametemplates entry) by universe id or root place id.
    public static async Task<JsonElement?> UniverseAsync(IHttpClientFactory http, ILogger log, long? universeId = null, long? rootPlaceId = null)
    {
        if (await ListAsync(http, log) is not { } body) return null;
        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) return null;
        foreach (var entry in data.EnumerateArray())
        {
            if (!entry.TryGetProperty("universe", out var u) || u.ValueKind != JsonValueKind.Object) continue;
            var id = u.TryGetProperty("id", out var i) && i.TryGetInt64(out var iv) ? iv : 0;
            var root = u.TryGetProperty("rootPlaceId", out var r) && r.TryGetInt64(out var rv) ? rv : 0;
            if ((universeId is { } want && want == id) || (rootPlaceId is { } place && place == root)) return u.Clone();
        }
        return null;
    }

    // A Roblox JSON answer for a template id (cached). Null when Roblox doesn't answer 200 with JSON.
    public static async Task<string?> RobloxJsonAsync(IHttpClientFactory http, ILogger log, string url)
    {
        if (answers.TryGetValue(url, out var hit) && DateTime.UtcNow - hit.At < Life) return hit.Body;
        try
        {
            var c = http.CreateClient("cdn"); c.Timeout = TimeSpan.FromSeconds(15);
            using var res = await c.GetAsync(url);
            if (!res.IsSuccessStatusCode) return hit.Body;
            var body = await res.Content.ReadAsStringAsync();
            using (JsonDocument.Parse(body)) { }
            if (answers.Count > 500) answers.Clear();
            answers[url] = (DateTime.UtcNow, body);
            return body;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            log.LogWarning("template lookup {Url}: {Msg}", url, e.Message);
            return hit.Body;
        }
    }
}
