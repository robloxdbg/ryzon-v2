using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

             
                                                                                                                        
                                                                                                                          
                                                                                                                          
                                                                                                                          
                                                                                                                 
                                                                                         
              
public class RobloxAssetFetch(IConfiguration cfg, IHttpClientFactory http, ILogger<RobloxAssetFetch> log)
{
    const int MaxAsset = 40 * 1024 * 1024;
    const string DefaultFallback = "https://assetdelivery.good3d.xyz";
    const string Ua = "Roblox/WinInetRobloxApp/0.726.0.7261140 (GlobalDist; RobloxDirectDownload)";
    static readonly TimeSpan PlaceTtl = TimeSpan.FromHours(6), PlaceMissTtl = TimeSpan.FromMinutes(30);
    static readonly Regex SessionCookie = new(@"\.ROBLOSECURITY=([^;]+)", RegexOptions.Compiled);

                                                                                                                                    
    static readonly Dictionary<string, string> Materials = new(StringComparer.OrdinalIgnoreCase)
    {
        ["rbx-format/color_dxt"] = "color_dxt", ["rbx-format/spec_dxt"] = "spec_dxt",
        ["rbx-format/norm_dxt"] = "norm_dxt", ["ktx/dxt"] = "ktx_dxt",
    };
    public static bool IsMaterial(string accept) => Materials.ContainsKey(accept);

                                                                                                                         
    static readonly HashSet<string> ModelClasses =
    [
        "Accessory", "Accoutrement", "Hat", "Tool", "Model", "Folder", "Part", "MeshPart", "UnionOperation",
        "SpecialMesh", "CharacterMesh", "Decal", "Shirt", "Pants", "ShirtGraphic", "Humanoid",
    ];

    readonly ConcurrentDictionary<long, (long Place, DateTime Until)> _places = new();
    readonly ConcurrentDictionary<string, (long Place, DateTime Until)> _creatorPlaces = new();
    readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new();

    public string Root => Path.GetFullPath(cfg["Assets:CacheDir"] is { Length: > 0 } dir ? dir
        : Path.Combine(cfg["Uploads:Dir"] ?? Path.Combine(AppContext.BaseDirectory, "uploads"), "asset-cache"));

                                                                                                                     
                                                                                                            
    public IReadOnlyList<(string File, string Value)> Cookies()
    {
        var found = new List<(string, string)>();
        foreach (var (key, env) in new[] { ("Assets:CookieFile", "RBX_COOKIE_FILE"), ("Assets:CookieFile2", "RBX_COOKIE_FILE_2") })
        {
            var file = cfg[key] is { Length: > 0 } configured ? configured : Environment.GetEnvironmentVariable(env);
            if (string.IsNullOrWhiteSpace(file)) continue;
            var value = CookieValue(file);
            if (value.Length > 50) found.Add((file, value));
        }
        return found;
    }

                                                                                                                                             
                                                                       
    public bool Available => true;

                                                                                             
    Uri? FallbackBase => Uri.TryCreate(cfg["Assets:FallbackBaseUrl"] ?? DefaultFallback, UriKind.Absolute, out var u)
        && u.Scheme == Uri.UriSchemeHttps && u.IsDefaultPort && u.UserInfo.Length == 0 ? u : null;

    string? FallbackUrl(string primaryUrl) => FallbackBase is { } origin && Uri.TryCreate(primaryUrl, UriKind.Absolute, out var primary)
        ? new Uri(origin, primary.PathAndQuery).AbsoluteUri : null;


                                                                                                             
                                                                                                    
                                                                                          
    static string CookieValue(string file)
    {
        try
        {
            var value = System.IO.File.ReadAllText(file).Trim();
            value = Regex.Replace(value, "^_\\|WARNING:.*?\\|_", "", RegexOptions.Singleline).Trim();
            if (value.StartsWith(".ROBLOSECURITY=", StringComparison.Ordinal)) value = value[".ROBLOSECURITY=".Length..].Trim();
            return value;
        }
        catch (IOException) { return ""; }
    }

                                                                                                                      
                                                                                                                         
    public string CachePath(long id, string? version, string? contentRepList, bool? doNotFallback, string? assetResolutionMode, string accept)
    {
        var file = Path.Combine(Root, id.ToString());
        if (Materials.TryGetValue(accept, out var material)) file += "-" + material;
        if (version is not null) file += "-ver" + Token(version);
        if (contentRepList is not null) file += "-BASE64_" + Token(contentRepList);
        if (doNotFallback == true) file += "-NoFallback";
        if (assetResolutionMode is not null) file += "-AssetRes_" + Token(assetResolutionMode);
        return file;
    }

                                                                                                                       
    static string Token(string value) => Regex.IsMatch(value, "^[A-Za-z0-9+=_-]{1,120}$") ? value
        : "h" + Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    static readonly Regex PlaceAssetRef = new(@"(?:rbxassetid://|asset/?\?id=|assetdelivery\.roblox\.com/v1/asset/?\?id=|rbxthumb://type=\w+&id=)([0-9]{4,18})(?![0-9])", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    readonly ConcurrentDictionary<string, DateTime> _warmed = new();
                                                                                                                                    
    readonly ConcurrentDictionary<string, DateTime> _misses = new();

    /// <summary>How many assets a place file refers to and how many of them are not cached yet.</summary>
    public (int Total, int Missing) Scan(string placeFile)
    {
        var ids = PlaceAssetRef.Matches(System.IO.File.ReadAllText(placeFile)).Select(m => long.Parse(m.Groups[1].Value)).Distinct().ToList();
        return (ids.Count, ids.Count(i => Cached(CachePath(i, null, null, null, null, "*/*")) is null));
    }

    // Ryzon place id -> the Roblox place it copies (ExperienceData.RobloxPlaceId). Roblox hands out a game's own assets, copylocked
    // or not, to requests made as that game's place, so asset requests for a copy speak for the original.
    readonly ConcurrentDictionary<long, long> _aliases = new();
    public void Alias(long ryzonPlace, long? robloxPlace)
    {
        if (ryzonPlace <= 0) return;
        if (robloxPlace is > 0) _aliases[ryzonPlace] = robloxPlace.Value; else _aliases.TryRemove(ryzonPlace, out _);
    }
    long SpeakFor(long place) => place > 0 && _aliases.TryGetValue(place, out var original) ? original : place;

    public void Warm(string? placeFile, long place = 0)
    {
        if (placeFile is null || !System.IO.File.Exists(placeFile)) return;
        var key = placeFile + "|" + System.IO.File.GetLastWriteTimeUtc(placeFile).Ticks + "|" + SpeakFor(place);
        if (_warmed.TryGetValue(key, out var at) && DateTime.UtcNow - at < TimeSpan.FromHours(1)) return;
        _warmed[key] = DateTime.UtcNow;
        _ = Task.Run(async () =>
        {
            try
            {
                var text = await System.IO.File.ReadAllTextAsync(placeFile);
                var ids = PlaceAssetRef.Matches(text).Select(m => long.Parse(m.Groups[1].Value)).Distinct().ToList();
                var todo = ids.Where(i => Cached(CachePath(i, null, null, null, null, "*/*")) is null).ToList();
                log.LogInformation("asset warm-up: {Place}: {Total} assets referenced, {Todo} not cached", Path.GetFileName(placeFile), ids.Count, todo.Count);
                var done = 0; var missing = 0;
                await Parallel.ForEachAsync(todo, new ParallelOptions { MaxDegreeOfParallelism = 6 }, async (id, ct) =>
                {
                    try { if (await Get(id, place: place, ct: ct) is null) Interlocked.Increment(ref missing); else Interlocked.Increment(ref done); }
                    catch (Exception e) when (e is not OperationCanceledException) { Interlocked.Increment(ref missing); }
                });
                log.LogInformation("asset warm-up: {Place}: fetched {Done}, unavailable {Missing}", Path.GetFileName(placeFile), done, missing);
            }
            catch (Exception e) { log.LogWarning("asset warm-up failed: {Error}", e.Message); }
        });
    }

                                                                                                                         
                                                                                                                       
                                                                                                            
    public async Task<byte[]?> Get(long id, string? version = null, string? contentRepList = null, bool? doNotFallback = null,
        string? assetResolutionMode = null, string accept = "*/*", long place = 0, CancellationToken ct = default)
    {
        var file = CachePath(id, version, contentRepList, doNotFallback, assetResolutionMode, accept);
        if (Cached(file) is { } cached) return cached;
        place = SpeakFor(place);
        var missKey = file + "|" + place;
        if (_misses.TryGetValue(missKey, out var until) && until > DateTime.UtcNow) return null;
        var cookies = Cookies();
        var gate = _gates.GetOrAdd(file, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            if (Cached(file) is { } raced) return raced;
            var speaksFor = place > 0 ? place : await PlaceFor(id, ct);
            var url = BuildUrl(id, version, contentRepList, doNotFallback, assetResolutionMode);
                                                                                                                          
                                                                                                              
            var accounts = new List<(string File, string Cookie)> { ("", "") };
            accounts.AddRange(cookies);
            byte[]? bytes = null; var refused = false;
            foreach (var (cookieFile, cookie) in accounts)
            {
                for (var attempt = 0; attempt < 3 && bytes is null; attempt++)
                {
                    var (body, status) = await TryFetch(url, speaksFor, cookie, cookieFile, accept, ct);
                    if ((int)status == 0) break;                                                              
                    if (status == HttpStatusCode.Forbidden) { refused = true; break; }
                    if (body is { Length: > 0 }) { bytes = body; break; }
                    if (status is HttpStatusCode.NotFound or HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized) break;                                    
                    await Task.Delay(TimeSpan.FromMilliseconds(750 * (attempt + 1)), ct);
                }
                if (bytes is not null) break;
            }
            if (bytes is null && FallbackUrl(url) is { } fallback)
            {
                (bytes, _) = await TryFetch(fallback, speaksFor, "", "", accept, ct, allowRobloxSession: false);
                if (bytes is { Length: > 0 }) log.LogInformation("asset {Id}: fetched from fallback asset delivery", id);
            }
            // The 0.742 clients ask for KTX2/FMD representations with doNotFallbackToBaselineRepresentation=true and do not
            // retry without them. Roblox serves those representations only to a signed-in account, so anonymously they
            // 404 and textures, texture packs (materials) and meshes come out grey. The baseline asset (the PNG, the mesh
            // file, the texture pack's XML) is public and the engine reads it, so answer with that instead.
            if (bytes is null && !refused && contentRepList is not null)
            {
                var baseline = await Get(id, version, null, null, assetResolutionMode, accept, place, ct);
                if (baseline is not null)
                {
                    log.LogInformation("asset {Id}: representation unavailable, served the baseline asset", id);
                    return baseline;
                }
            }
            if (bytes is null)
            {
                if (refused) log.LogInformation("asset {Id} is private or moderated, or no account may read it", id);
                else log.LogWarning("asset {Id}: no account could fetch it", id);
                if (_misses.Count > 20000) _misses.Clear();
                _misses[missKey] = DateTime.UtcNow.Add(refused ? TimeSpan.FromMinutes(10) : TimeSpan.FromMinutes(2));
                return null;
            }
            bytes = await Unwrap(bytes, cookies.Count > 0 ? cookies[0].Value : "", ct);
            // Anyone can ask for any asset id, so the cache is capped (Caches:AssetsMaxMB); past it, assets are served uncached.
            if (DiskBudget.TryReserve(Root, bytes.Length, DiskBudget.Cap(cfg, "Assets", 20480)))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                await System.IO.File.WriteAllBytesAsync(file, bytes, ct);
            }
            else log.LogWarning("asset cache is full; asset {Id} served without storing it", id);
            return bytes;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or InvalidDataException
            || e is TaskCanceledException && !ct.IsCancellationRequested)
        {
            log.LogWarning("asset {Id}: {Error}", id, e.Message);
            return null;
        }
        finally { gate.Release(); }
    }

    static byte[]? Cached(string file)
    {
        try { return System.IO.File.Exists(file) && new FileInfo(file).Length > 0 ? System.IO.File.ReadAllBytes(file) : null; }
        catch (IOException) { return null; }
    }

    static string BuildUrl(long id, string? version, string? contentRepList, bool? doNotFallback, string? assetResolutionMode)
    {
        var url = "https://assetdelivery.roblox.com/v1/asset/?id=" + id;
        if (version is not null) url += "&version=" + Uri.EscapeDataString(version);
        if (contentRepList is not null) url += "&contentRepresentationPriorityList=" + Uri.EscapeDataString(contentRepList);
        if (doNotFallback is not null) url += "&doNotFallbackToBaselineRepresentation=" + (doNotFallback.Value ? "true" : "false");
        if (assetResolutionMode is not null) url += "&assetResolutionMode=" + Uri.EscapeDataString(assetResolutionMode);
        return url;
    }

                                                                                                                        
                                                                                        
    async Task<(byte[]? Body, HttpStatusCode Status)> TryFetch(string url, long place, string cookie, string cookieFile,
        string accept, CancellationToken ct, bool allowRobloxSession = true)
    {
        try { return await Fetch(url, place, cookie, cookieFile, accept, ct, allowRobloxSession); }
        catch (Exception e) when (e is HttpRequestException or InvalidDataException or UriFormatException
            || e is TaskCanceledException && !ct.IsCancellationRequested)
        {
            log.LogWarning("asset delivery {Host}: {Failure}", Uri.TryCreate(url, UriKind.Absolute, out var at) ? at.Host : "(bad address)", e.GetType().Name);
            return (null, (HttpStatusCode)0);
        }
    }

    async Task<(byte[]? Body, HttpStatusCode Status)> Fetch(string url, long place, string cookie, string cookieFile,
        string accept, CancellationToken ct, bool allowRobloxSession = true)
    {
        using var client = http.CreateClient(allowRobloxSession ? "assetdelivery" : "assetdelivery-fallback");
        client.Timeout = TimeSpan.FromSeconds(60);
        client.MaxResponseContentBufferSize = MaxAsset;
        if (!allowRobloxSession) { client.DefaultRequestHeaders.Remove("Cookie"); client.DefaultRequestHeaders.Authorization = null; }
        var current = new Uri(url);
        for (var hop = 0; hop < 6; hop++)
        {
            var primary = current.Host.Equals("assetdelivery.roblox.com", StringComparison.OrdinalIgnoreCase);
            var fallbackHost = FallbackBase?.Host;
            if (current.Scheme != Uri.UriSchemeHttps || !current.IsDefaultPort || current.UserInfo.Length > 0
                || !(primary || current.Host.EndsWith(".rbxcdn.com", StringComparison.OrdinalIgnoreCase)
                    || current.Host.Equals("contentdelivery.roblox.com", StringComparison.OrdinalIgnoreCase)
                    || current.Host.Equals(fallbackHost, StringComparison.OrdinalIgnoreCase))) return (null, HttpStatusCode.BadGateway);
            using var request = new HttpRequestMessage(HttpMethod.Get, current);
            request.Headers.TryAddWithoutValidation("User-Agent", Ua);
            request.Headers.TryAddWithoutValidation("Accept", accept);
            request.Headers.TryAddWithoutValidation("Accept-Encoding", "gzip");
            request.Headers.TryAddWithoutValidation("Roblox-Place-Id", place.ToString());
            request.Headers.TryAddWithoutValidation("PlayerCount", "15");
            if (allowRobloxSession && primary && hop == 0 && cookie.Length > 0)
                request.Headers.TryAddWithoutValidation("Cookie", ".ROBLOSECURITY=" + cookie);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (allowRobloxSession && primary && hop == 0) KeepRefreshedCookie(response, cookieFile);
            if (response.IsSuccessStatusCode)
            {
                if (response.Content.Headers.ContentType?.MediaType?.Equals("text/html", StringComparison.OrdinalIgnoreCase) == true)
                    return (null, HttpStatusCode.BadGateway);
                var bytes = await Unpack(response, ct);
                var head = Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, 256)).TrimStart();
                if (head.StartsWith("<!doctype html", StringComparison.OrdinalIgnoreCase) || head.StartsWith("<html", StringComparison.OrdinalIgnoreCase))
                    return (null, HttpStatusCode.BadGateway);
                if (head.StartsWith('{'))
                {
                    try
                    {
                        using var json = JsonDocument.Parse(bytes);
                        if (json.RootElement.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array && errors.GetArrayLength() > 0)
                            return (null, HttpStatusCode.BadGateway);
                    }
                    catch (JsonException) { }                                
                }
                return (bytes.Length > 0 ? bytes : null, response.StatusCode);
            }
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location)
            {
                current = new Uri(current, location);
                continue;
            }
            return (null, response.StatusCode);
        }
        return (null, HttpStatusCode.BadGateway);
    }

    static async Task<byte[]> ReadBounded(Stream stream, CancellationToken ct)
    {
        using var output = new MemoryStream();
        var buffer = new byte[81920]; int read;
        while ((read = await stream.ReadAsync(buffer, ct)) > 0)
        {
            if (output.Length + read > MaxAsset) throw new InvalidDataException("Asset exceeds the download limit.");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }

    async Task<byte[]> Unpack(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.Content.Headers.ContentLength > MaxAsset) throw new InvalidDataException("Asset exceeds the download limit.");
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        var bytes = await ReadBounded(stream, ct);
        if (bytes.Length < 2 || bytes[0] != 0x1f || bytes[1] != 0x8b) return bytes;
        using var gzip = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
        return await ReadBounded(gzip, ct);
    }

    void KeepRefreshedCookie(HttpResponseMessage response, string file)
    {
        if (string.IsNullOrEmpty(file) || !response.Headers.TryGetValues("Set-Cookie", out var cookies)) return;
        foreach (var header in cookies)
        {
            var match = SessionCookie.Match(header); if (!match.Success) continue;
            var fresh = match.Groups[1].Value.Trim(); if (fresh.Length < 50 || fresh == CookieValue(file)) return;
            try { System.IO.File.WriteAllText(file, fresh); log.LogInformation("asset cookie refreshed -> {File}", Path.GetFileName(file)); }
            catch (IOException e) { log.LogWarning("asset cookie {File}: {Error}", file, e.Message); }
            return;
        }
    }

                                                                                                                          
                                                                                                                             
    async Task<byte[]> Unwrap(byte[] data, string cookie, CancellationToken ct)
    {
        var head = Encoding.UTF8.GetString(data, 0, Math.Min(data.Length, 512));
        if (!head.Contains("<roblox") && !head.Contains("<?xml")) return data;
        XDocument xml;
        try { xml = XDocument.Parse(Encoding.UTF8.GetString(data)); } catch (System.Xml.XmlException) { return data; }
        if (xml.Descendants("Item").Select(i => (string?)i.Attribute("class")).OfType<string>().Any(ModelClasses.Contains)) return data;
        var inner = xml.Descendants("url").Select(u => u.Value).FirstOrDefault();
        if (string.IsNullOrWhiteSpace(inner)) return data;
                                                                                                               
        var url = Regex.Replace(inner, "^https?://[^/]+", "https://assetdelivery.roblox.com");
        var (body, _) = await TryFetch(url, 0, cookie, "", "*/*", ct);
        if (body is null && FallbackUrl(url) is { } fallback)
            (body, _) = await TryFetch(fallback, 0, "", "", "*/*", ct, allowRobloxSession: false);
        return body is { Length: > 0 } ? body : data;
    }

                                                                                                                               
    public async Task<long> PlaceFor(long assetId, CancellationToken ct = default)
    {
        if (cfg.GetValue<long?>("Assets:PlaceId") is > 0 and var configured) return configured;
        if (_places.TryGetValue(assetId, out var known) && known.Until > DateTime.UtcNow) return known.Place;
        var place = await ResolvePlace(assetId, ct);
        if (_places.Count > 20000) _places.Clear();
        _places[assetId] = (place, DateTime.UtcNow.Add(place > 0 ? PlaceTtl : PlaceMissTtl));
        return place;
    }

    async Task<long> ResolvePlace(long assetId, CancellationToken ct)
    {
        try
        {
            var details = await RobloxJson($"https://economy.roblox.com/v2/assets/{assetId}/details", ct);
            if (!details.TryGetProperty("Creator", out var creator)) return 0;
            var type = creator.TryGetProperty("CreatorType", out var t) ? t.GetString() : null;
            if (!creator.TryGetProperty("CreatorTargetId", out var target) || !target.TryGetInt64(out var creatorId) || creatorId <= 0) return 0;
            var key = (string.Equals(type, "Group", StringComparison.OrdinalIgnoreCase) ? "Group" : "User") + ":" + creatorId;
            if (_creatorPlaces.TryGetValue(key, out var memo) && memo.Until > DateTime.UtcNow) return memo.Place;

            var path = key.StartsWith("Group", StringComparison.Ordinal) ? "groups" : "users";
            var games = await RobloxJson($"https://games.roblox.com/v2/{path}/{creatorId}/games?accessFilter=Public&limit=10&sortOrder=Desc", ct);
            var universes = games.TryGetProperty("data", out var data)
                ? data.EnumerateArray().Select(g => g.TryGetProperty("id", out var i) && i.TryGetInt64(out var n) ? n : 0).Where(n => n > 0).Take(10).ToList()
                : [];
            var place = 0L;
            if (universes.Count > 0)
            {
                var meta = await RobloxJson("https://games.roblox.com/v1/games?universeIds=" + string.Join(',', universes), ct);
                if (meta.TryGetProperty("data", out var list))
                {
                    var best = list.EnumerateArray()
                        .Where(g => g.TryGetProperty("rootPlaceId", out var r) && r.TryGetInt64(out var p) && p > 0)
                        .OrderByDescending(g => g.TryGetProperty("playing", out var pl) ? pl.GetInt64() : 0)
                        .ThenByDescending(g => g.TryGetProperty("visits", out var v) ? v.GetInt64() : 0)
                        .FirstOrDefault();
                    if (best.ValueKind == JsonValueKind.Object) place = best.GetProperty("rootPlaceId").GetInt64();
                }
            }
            if (_creatorPlaces.Count > 20000) _creatorPlaces.Clear();
            _creatorPlaces[key] = (place, DateTime.UtcNow.Add(place > 0 ? PlaceTtl : PlaceMissTtl));
            log.LogDebug("asset {Id}: creator {Creator} speaks for place {Place}", assetId, key, place);
            return place;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            log.LogDebug("asset {Id}: no place for its creator ({Error})", assetId, e.Message);
            return 0;
        }
    }

    async Task<JsonElement> RobloxJson(string url, CancellationToken ct)
    {
        var client = http.CreateClient("roblox-api");
        client.Timeout = TimeSpan.FromSeconds(15); client.MaxResponseContentBufferSize = 4 * 1024 * 1024;
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0");
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        using var response = await client.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) throw new HttpRequestException($"HTTP {(int)response.StatusCode}");
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct)).RootElement.Clone();
    }

                                                                                                                                    
    public static string MimeOf(byte[] b)
    {
        static bool Has(byte[] a, int at, string text) => a.Length >= at + text.Length && Encoding.Latin1.GetString(a, at, text.Length) == text;
        if (Has(b, 0, "<roblox!")) return "application/octet-stream";                                             
        if (Has(b, 0, "\u0089PNG\r\n\u001a\n")) return "image/png";
        if (b.Length >= 3 && b[0] == 0xff && b[1] == 0xd8 && b[2] == 0xff) return "image/jpeg";
        if (Has(b, 0, "GIF8")) return "image/gif";
        if (Has(b, 0, "OggS")) return "audio/ogg";
        if (Has(b, 0, "ID3")) return "audio/mpeg";
        if (Has(b, 0, "RIFF")) return "audio/wav";
        if (b.Length >= 4 && b[0] == 0xab && Has(b, 1, "KTX 20")) return "image/ktx2";
        // Never application/xml: browsers run XHTML <script> elements inside XML, so an uploaded model would be script on this site.
        if (Has(b, 0, "<roblox")) return "application/octet-stream";
        return "application/octet-stream";
    }
}

