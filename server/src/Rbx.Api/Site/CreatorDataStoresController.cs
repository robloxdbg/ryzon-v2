using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// The Creator Dashboard's Data Stores Manager: browse, edit and delete what an experience's servers saved with
// DataStoreService (GetDataStore, GetOrderedDataStore, GetGlobalDataStore), in the files RyzonRCC writes.
[ApiController]
[Route("/creator-hub/api/experiences/{id:long}/data-stores")]
public class CreatorDataStoresController(AppDb db, CreatorStore store, DataStoreFiles files, CreatorScope scope) : ControllerBase
{
    const int MaxValueBytes = 4 * 1024 * 1024;
    static readonly ConcurrentDictionary<string, SemaphoreSlim> Locks = new();

    async Task<CurrentUser> Own(long id)
    {
        var me = HttpContext.RequireUser();
        await scope.Experience(HttpContext, id);
        return me;
    }

    // "data/<name>/<scope>", "ordered/<name>/<scope>" or "global//global"; names may hold slashes, scopes may not.
    static (string Type, string Name, string Scope)? Parse(string? storeId)
    {
        if (storeId is null || storeId.Length > 120) return null;
        var first = storeId.IndexOf('/'); var last = storeId.LastIndexOf('/');
        if (first < 0 || last <= first) return null;
        var (kind, name, scope) = (storeId[..first], storeId[(first + 1)..last], storeId[(last + 1)..]);
        if (kind == "global") return name == "" && scope == "global" ? ("Global", "", "global") : null;
        if (kind is not ("data" or "ordered") || name.Length is < 1 or > 50 || scope.Length is < 1 or > 50) return null;
        return (kind == "data" ? "Standard" : "Ordered", name, scope);
    }

    static string StoreId(string type, string name, string scope) => type switch
    {
        "Global" => "global//global",
        "Ordered" => $"ordered/{name}/{scope}",
        _ => $"data/{name}/{scope}",
    };

    static JsonObject Entries(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return new JsonObject();
        try { return JsonNode.Parse(text) as JsonObject ?? new JsonObject(); }
        catch (JsonException) { throw ApiException.Conflict(21, "This data store's file is damaged and can't be read."); }
    }

    static string Key(string? key) =>
        key is { Length: >= 1 and <= 50 } ? key : throw ApiException.BadRequest(22, "Keys are 1 to 50 characters.");

    [HttpGet]
    public async Task<object> Stores(long id)
    {
        await Own(id);
        var list = await files.List(id);
        return new
        {
            items = list.Select(f =>
            {
                var parsed = Parse(f.Name);
                return new
                {
                    id = f.Name, file = f.File, type = parsed?.Type ?? "Unknown", name = parsed?.Name ?? "", scope = parsed?.Scope ?? "",
                    bytes = f.Bytes, updated = f.Modified,
                };
            }).OrderBy(s => s.type == "Unknown").ThenBy(s => s.name, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.scope),
        };
    }

    // A store is addressed by its id, or by its file for stores saved before the RCC wrote names.
    (string File, string? StoreId) Address(string? storeId, string? file)
    {
        if (storeId is not null) return Parse(storeId) is null ? throw ApiException.BadRequest(23, "Unknown data store.") : (DataStoreFiles.FileOf(storeId), storeId);
        if (file is not null && System.Text.RegularExpressions.Regex.IsMatch(file, "^[0-9a-f]{32}\\.json$")) return (file, null);
        throw ApiException.BadRequest(23, "Unknown data store.");
    }

    [HttpGet("entries")]
    public async Task<object> List(long id, [FromQuery(Name = "store")] string? storeKey, [FromQuery] string? file, [FromQuery] string? prefix, [FromQuery] int limit = 200)
    {
        await Own(id);
        var (name, _) = Address(storeKey, file);
        var entries = Entries(await files.Read(id, name));
        var rows = entries.Where(e => prefix is null || e.Key.StartsWith(prefix, StringComparison.Ordinal))
            .OrderBy(e => e.Key, StringComparer.Ordinal).ToList();
        return new
        {
            total = rows.Count,
            items = rows.Take(Math.Clamp(limit, 1, 1000)).Select(e => new
            {
                key = e.Key,
                value = e.Value?["v"]?.DeepClone(),
                updated = e.Value?["t"] is JsonValue t && t.TryGetValue<double>(out var ts) ? DateTimeOffset.FromUnixTimeSeconds((long)ts).UtcDateTime : (DateTime?)null,
                created = e.Value?["c"] is JsonValue c && c.TryGetValue<double>(out var cs) ? DateTimeOffset.FromUnixTimeSeconds((long)cs).UtcDateTime : (DateTime?)null,
                userIds = e.Value?["u"]?.DeepClone(),
                metadata = e.Value?["m"]?.DeepClone(),
            }),
        };
    }

    async Task<T> Locked<T>(long id, string file, Func<Task<T>> work)
    {
        var gate = Locks.GetOrAdd($"{id}/{file}", _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync();
        try { return await work(); } finally { gate.Release(); }
    }

    public record EntryBody(JsonElement? Value, string? Type, string? Name, string? Scope);

    // Sets one entry. A store that doesn't exist yet is created from type, name and scope.
    [HttpPut("entries")]
    public async Task<object> Set(long id, [FromQuery(Name = "store")] string? storeKey, [FromQuery] string? file, [FromQuery] string? key, [FromBody] EntryBody body)
    {
        var me = await Own(id);
        key = Key(key);
        if (storeKey is null && file is null && body.Type is "Standard" or "Ordered" or "Global")
            storeKey = StoreId(body.Type, (body.Name ?? "").Trim(), (body.Scope ?? "global").Trim() is { Length: > 0 } s ? s : "global");
        var (name, storeId) = Address(storeKey, file);
        if (body.Value is not { } value || value.ValueKind == JsonValueKind.Undefined) throw ApiException.BadRequest(24, "Give the entry a value.");
        var raw = value.GetRawText();
        if (raw.Length > MaxValueBytes) throw ApiException.BadRequest(25, "Values are limited to 4 MB.");
        if (Parse(storeId)?.Type == "Ordered" && value.ValueKind != JsonValueKind.Number)
            throw ApiException.BadRequest(26, "Ordered data stores hold numbers.");
        await Locked(id, name, async () =>
        {
            var entries = Entries(await files.Read(id, name));
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var old = entries[key] as JsonObject;
            var entry = new JsonObject { ["v"] = JsonNode.Parse(raw), ["t"] = now, ["c"] = old?["c"]?.DeepClone() ?? now };
            if (old?["u"] is { } u) entry["u"] = u.DeepClone();
            if (old?["m"] is { } m) entry["m"] = m.DeepClone();
            entries[key] = entry;
            await files.Write(id, name, storeId ?? (await files.List(id)).FirstOrDefault(f => f.File == name)?.Name ?? "", entries.ToJsonString());
            return true;
        });
        store.Change(id, me.Id, $"Set data store entry \"{key}\"{(Parse(storeId) is { } p && p.Name.Length > 0 ? $" in {p.Name}" : "")}", _ => { });
        return new { ok = true, store = storeId };
    }

    [HttpDelete("entries")]
    public async Task<object> Remove(long id, [FromQuery(Name = "store")] string? storeKey, [FromQuery] string? file, [FromQuery] string? key)
    {
        var me = await Own(id);
        key = Key(key);
        var (name, storeId) = Address(storeKey, file);
        await Locked(id, name, async () =>
        {
            var entries = Entries(await files.Read(id, name));
            if (!entries.Remove(key)) throw ApiException.NotFound("No entry has that key.");
            await files.Write(id, name, storeId ?? (await files.List(id)).FirstOrDefault(f => f.File == name)?.Name ?? "", entries.ToJsonString());
            return true;
        });
        store.Change(id, me.Id, $"Deleted data store entry \"{key}\"", _ => { });
        return new { ok = true };
    }

    [HttpDelete]
    public async Task<object> Drop(long id, [FromQuery(Name = "store")] string? storeKey, [FromQuery] string? file)
    {
        var me = await Own(id);
        var (name, storeId) = Address(storeKey, file);
        await Locked(id, name, async () => { await files.Delete(id, name); return true; });
        store.Change(id, me.Id, $"Deleted data store {(Parse(storeId) is { } p ? (p.Type == "Global" ? "(global)" : $"{p.Name} ({p.Scope})") : name)}", _ => { });
        return new { ok = true };
    }
}
