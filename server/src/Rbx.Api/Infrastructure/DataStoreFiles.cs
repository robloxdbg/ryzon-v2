using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Rbx.Api.Infrastructure;

// The data store files RyzonRCC keeps for each experience (see ScriptRuntime.Api.cs, dataread/datawrite): one JSON file
// per store, named by a hash of the store's id ("data/<name>/<scope>", "ordered/<name>/<scope>" or "global//global"),
// holding { key: { v, u, m, t, c } }, with the id itself in a .name file beside it. The RCC re-reads a file on every
// call, so edits made here are seen by running servers. With an arbiter the files live on the game server machine and
// are reached through its /datastores endpoints; otherwise they are under Uploads:Dir/datastores/<universe>.
public class DataStoreFiles(CreatorStore store, IConfiguration config, ILogger<DataStoreFiles> log, EngineDataStores engineStores)
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    static readonly UTF8Encoding Utf8 = new(false);

    public record StoreFile(string File, string? Name, long Bytes, DateTime Modified);

    string Dir(long universe) => Path.Combine(store.Root, "datastores", universe.ToString());
    bool Remote => config["Rcc:Arbiter"] is { Length: > 0 };

    // Same hash as the RCC's DataFile: two 64-bit FNV-style accumulators over the id's UTF-8 bytes.
    public static string FileOf(string storeId)
    {
        ulong a = 14695981039346656037UL, b = 1099511628211UL;
        foreach (var c in Encoding.UTF8.GetBytes(storeId))
        {
            a = unchecked((a ^ c) * 1099511628211UL);
            b = unchecked((b + c) * 14029467366897019727UL);
        }
        return $"{a:x16}{b:x16}.json";
    }

    async Task<HttpResponseMessage> Arbiter(HttpMethod method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(method, config["Rcc:Arbiter"]!.TrimEnd('/') + "/datastores/" + path);
        request.Headers.Add("X-Arbiter-Token", (await File.ReadAllTextAsync(config["Rcc:ArbiterTokenFile"] ?? "")).Trim());
        if (body is not null) request.Content = JsonContent.Create(body);
        try { return await Http.SendAsync(request); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            log.LogWarning("the RCC arbiter did not answer a data store request: {Error}", e.Message);
            throw ApiException.Conflict(20, "The game server machine isn't reachable right now. Try again in a moment.");
        }
    }

    async Task<List<StoreFile>> ListFiles(long universe)
    {
        if (Remote)
        {
            using var r = await Arbiter(HttpMethod.Get, universe.ToString());
            if (!r.IsSuccessStatusCode) throw ApiException.Conflict(20, "The game server machine couldn't list the data stores.");
            return await r.Content.ReadFromJsonAsync<List<StoreFile>>(new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? [];
        }
        var dir = Dir(universe);
        if (!Directory.Exists(dir)) return [];
        return Directory.GetFiles(dir, "*.json").Select(path =>
        {
            var info = new FileInfo(path);
            var label = Path.ChangeExtension(path, ".name");
            return new StoreFile(info.Name, File.Exists(label) ? File.ReadAllText(label) : null, info.Length, info.LastWriteTimeUtc);
        }).ToList();
    }

    async Task<string?> ReadFile(long universe, string file)
    {
        if (Remote)
        {
            using var r = await Arbiter(HttpMethod.Get, $"{universe}/{file}");
            if (r.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
            if (!r.IsSuccessStatusCode) throw ApiException.Conflict(20, "The game server machine couldn't read the data store.");
            return await r.Content.ReadAsStringAsync();
        }
        var path = Path.Combine(Dir(universe), file);
        return File.Exists(path) ? await File.ReadAllTextAsync(path) : null;
    }

    async Task WriteFile(long universe, string file, string storeId, string content)
    {
        if (Remote)
        {
            using var r = await Arbiter(HttpMethod.Put, $"{universe}/{file}", new { name = storeId, content });
            if (!r.IsSuccessStatusCode) throw ApiException.Conflict(20, "The game server machine couldn't save the data store.");
            return;
        }
        var dir = Dir(universe);
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, file);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        await File.WriteAllTextAsync(temporary, content, Utf8);
        File.Move(temporary, path, overwrite: true);
        if (storeId.Length > 0) await File.WriteAllTextAsync(Path.ChangeExtension(path, ".name"), storeId, Utf8);
    }

    async Task DeleteFile(long universe, string file)
    {
        if (Remote)
        {
            using var r = await Arbiter(HttpMethod.Delete, $"{universe}/{file}");
            if (!r.IsSuccessStatusCode) throw ApiException.Conflict(20, "The game server machine couldn't delete the data store.");
            return;
        }
        var path = Path.Combine(Dir(universe), file);
        File.Delete(path);
        File.Delete(Path.ChangeExtension(path, ".name"));
    }

    public async Task<List<StoreFile>> List(long universe)
    {
        if (!await engineStores.Imported(universe)) return await ListFiles(universe);
        var global = await engineStores.HadGlobalStore(universe);
        return (await engineStores.Stores(universe))
            .Select(s => StoreIdOf(s.Kind, s.Name, s.Scope, global) is var id ? new StoreFile(FileOf(id), id, s.Bytes, s.Modified) : null!)
            .ToList();
    }

    public async Task<string?> Read(long universe, string file)
    {
        if (!await engineStores.Imported(universe)) return await ReadFile(universe, file);
        if (await EngineStore(universe, file) is not { } found) return null;
        return Compose(await engineStores.Entries(universe, found.Kind, found.Name, found.Scope));
    }

    public async Task Write(long universe, string file, string storeId, string content)
    {
        if (!await engineStores.Imported(universe)) { await WriteFile(universe, file, storeId, content); return; }
        var parsed = (storeId.Length > 0 ? ParseStoreId(storeId) : null) ?? await EngineStore(universe, file)
            ?? throw ApiException.BadRequest(23, "Unknown data store.");
        await engineStores.Replace(universe, parsed.Kind, parsed.Name, parsed.Scope, Decompose(content));
    }

    public async Task Delete(long universe, string file)
    {
        if (!await engineStores.Imported(universe)) { await DeleteFile(universe, file); return; }
        if (await EngineStore(universe, file) is { } found) await engineStores.DeleteStore(universe, found.Kind, found.Name, found.Scope);
    }

    public sealed record StoreKey(int Kind, string Name, string Scope);

    public static StoreKey? ParseStoreId(string storeId)
    {
        if (storeId == "global//global") return new StoreKey(EngineDataStores.Standard, "global", "global");
        var first = storeId.IndexOf('/');
        var last = storeId.LastIndexOf('/');
        if (first <= 0 || last <= first) return null;
        var kind = storeId[..first] switch { "data" => EngineDataStores.Standard, "ordered" => EngineDataStores.Ordered, _ => -1 };
        return kind < 0 ? null : new StoreKey(kind, storeId[(first + 1)..last], storeId[(last + 1)..]);
    }

    public static string StoreIdOf(int kind, string name, string scope, bool globalStore) =>
        globalStore && kind == EngineDataStores.Standard && name == "global" && scope == "global" ? "global//global"
            : (kind == EngineDataStores.Ordered ? "ordered/" : "data/") + name + "/" + scope;

    async Task<StoreKey?> EngineStore(long universe, string file)
    {
        var global = await engineStores.HadGlobalStore(universe);
        return (await engineStores.Stores(universe)).Where(s => FileOf(StoreIdOf(s.Kind, s.Name, s.Scope, global)) == file)
            .Select(s => new StoreKey(s.Kind, s.Name, s.Scope)).FirstOrDefault();
    }

    static long Unix(DateTime time) => new DateTimeOffset(DateTime.SpecifyKind(time, DateTimeKind.Utc)).ToUnixTimeSeconds();

    static string Compose(IEnumerable<EngineDataStores.Entry> entries)
    {
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            foreach (var e in entries)
            {
                json.WriteStartObject(e.Key);
                json.WritePropertyName("v");
                try { json.WriteRawValue(e.Value); }
                catch (JsonException) { json.WriteStringValue(e.Value); }
                if (e.UserIds is { Length: > 0 }) { json.WritePropertyName("u"); json.WriteRawValue(e.UserIds); }
                if (e.Metadata is { Length: > 0 }) { json.WritePropertyName("m"); json.WriteRawValue(e.Metadata); }
                json.WriteNumber("t", Unix(e.Updated));
                json.WriteNumber("c", Unix(e.Created));
                json.WriteEndObject();
            }
            json.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    static List<EngineDataStores.Entry> Decompose(string content)
    {
        using var doc = JsonDocument.Parse(content);
        var entries = new List<EngineDataStores.Entry>();
        if (doc.RootElement.ValueKind != JsonValueKind.Object) return entries;
        foreach (var key in doc.RootElement.EnumerateObject())
        {
            if (key.Value.ValueKind != JsonValueKind.Object || !key.Value.TryGetProperty("v", out var v)) continue;
            string? Raw(string name, JsonValueKind kind) => key.Value.TryGetProperty(name, out var x) && x.ValueKind == kind ? x.GetRawText() : null;
            DateTime Time(string name) => key.Value.TryGetProperty(name, out var x) && x.TryGetInt64(out var s)
                ? DateTimeOffset.FromUnixTimeSeconds(s).UtcDateTime : DateTime.UtcNow;
            entries.Add(new EngineDataStores.Entry(key.Name, v.GetRawText(), Raw("u", JsonValueKind.Array), Raw("m", JsonValueKind.Object), Time("c"), Time("t")));
        }
        return entries;
    }

    static readonly SemaphoreSlim ImportGate = new(1, 1);

    public async Task ImportToEngine(long universe)
    {
        if (await engineStores.Imported(universe)) return;
        await ImportGate.WaitAsync();
        try { await ImportOnce(universe); }
        finally { ImportGate.Release(); }
    }

    async Task ImportOnce(long universe)
    {
        if (await engineStores.Imported(universe, fresh: true)) return;
        var stores = new List<(int, string, string, IReadOnlyList<EngineDataStores.Entry>)>();
        var global = false;
        foreach (var file in await ListFiles(universe))
        {
            if (file.Name is not { } id || ParseStoreId(id) is not { } parsed)
            {
                log.LogWarning("universe {Universe}: data store file {File} has no readable name, left behind", universe, file.File);
                continue;
            }
            var content = await ReadFile(universe, file.File) ?? throw ApiException.Conflict(20, "A data store file could not be read.");
            global |= id == "global//global";
            var existing = stores.FindIndex(s => s.Item1 == parsed.Kind && s.Item2 == parsed.Name && s.Item3 == parsed.Scope);
            var entries = Decompose(content);
            if (existing >= 0)
            {
                var merged = stores[existing].Item4.Concat(entries).GroupBy(e => e.Key).Select(g => g.OrderByDescending(e => e.Updated).First()).ToList();
                stores[existing] = (parsed.Kind, parsed.Name, parsed.Scope, merged);
                log.LogWarning("universe {Universe}: two data stores map to {Name}/{Scope} on the engine; merged", universe, parsed.Name, parsed.Scope);
            }
            else stores.Add((parsed.Kind, parsed.Name, parsed.Scope, entries));
        }
        await engineStores.Import(universe, stores, global);
    }

    public async Task ExportFromEngine(long universe)
    {
        if (!await engineStores.Imported(universe)) return;
        var global = await engineStores.HadGlobalStore(universe);
        foreach (var s in await engineStores.Stores(universe))
        {
            var id = StoreIdOf(s.Kind, s.Name, s.Scope, global);
            await WriteFile(universe, FileOf(id), id, Compose(await engineStores.Entries(universe, s.Kind, s.Name, s.Scope)));
        }
        await engineStores.Release(universe);
        log.LogInformation("data stores of universe {Universe} written back to files", universe);
    }
}
