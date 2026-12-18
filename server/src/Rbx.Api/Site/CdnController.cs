using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;





[ApiController]
[AllowModeratedAccount]
public class CdnController(IHttpClientFactory http, IConfiguration cfg, ILogger<CdnController> log) : ControllerBase
{
    static readonly HashSet<string> Hosts = ["js", "css", "static", "images"];
    
    static readonly HashSet<string> RobloxStaticHosts = ["www-assets", "cms-media"];

    [HttpGet("/cdn/{h}/{**path}")]
    public async Task<IActionResult> Get(string h, string path)
    {
        if (!SafePath(path)) return NotFound();
        if (h == "js" && path == "edb18e0e9db6584e6f19ac8e9aafde8d9ee449143717dbb22477e0bbea22e992-ReactChat.js")
            return Redirect("/brand/ReactChat.ryzon.js?v=" + SiteRewrite.Stamp);
        if (RobloxStaticHosts.Contains(h)) return await Serve(h, path, $"https://{h}.roblox.com/{path}{Request.QueryString}");
        if (!Hosts.Contains(h)) return NotFound();
        return await Serve(h, path, $"https://{h}.rbxcdn.com/{path}{Request.QueryString}");
    }

    
    [HttpGet("/js/{**path}")]
    public Task<IActionResult> OwnJs(string path) => OwnStatic("js", path);
    [HttpGet("/css/{**path}")]
    public Task<IActionResult> OwnCss(string path) => OwnStatic("css", path);
    [HttpGet("/worker-resources/{**path}")]
    public Task<IActionResult> OwnWorkers(string path) => OwnStatic("worker-resources", path);

    
    [HttpGet("/images/{**path}")]
    public Task<IActionResult> StaticImages(string path) =>
        !SafePath(path) ? Task.FromResult<IActionResult>(NotFound()) : Serve("static", "images/" + path, $"https://static.rbxcdn.com/images/{path}");

    [HttpGet("/_h/translations-cdn/{version:int}/latest/{locale}/{resource}.json")]
    public Task<IActionResult> Translations(int version, string locale, string resource)
    {
        if (version != 10 || !System.Text.RegularExpressions.Regex.IsMatch(locale, @"^[a-z]{2}_[a-z]{2}$")
            || !System.Text.RegularExpressions.Regex.IsMatch(resource, @"^[A-Za-z][A-Za-z0-9.]+$"))
            return Task.FromResult<IActionResult>(NotFound());
        var path = $"{version}/latest/{locale}/{resource}.json";
        return Serve("translations-cdn", path, "https://translations-cdn.roblox.com/" + path);
    }

    async Task<IActionResult> OwnStatic(string area, string path)
    {
        if (!SafePath(path)) return NotFound();
        return await Serve("www", area + "/" + path, $"https://www.roblox.com/{area}/{path}{Request.QueryString}");
    }

    const long MaxFile = 64L * 1024 * 1024;

    static bool SafePath(string path) =>
        path.Length > 0 && path[0] is not ('/' or '\\') && !path.Contains('\\') && !path.Contains('\0')
        && !path.Split('/').Any(seg => seg is ".." or ".");

    static string CacheDir(IConfiguration cfg) => cfg["Pages:CacheDir"] ?? Path.Combine(cfg["Pages:Root"] ?? AppContext.BaseDirectory, "cache");

    // The disk cache's file for h/path (the query string is not part of it: pages only ever add ?v= cache busters, and
    // keying the cache on it would let anyone store a new copy of a file per made-up query).
    static string CacheKey(string h, string path)
    {
        var cacheVersion = h == "js" && path.EndsWith("-PrivateMessage.js", StringComparison.Ordinal) ? "#system-mark-v1" : h == "js" && path.EndsWith("-RobuxRedesign.js", StringComparison.Ordinal) ? "#ryzon-economy-v2" : "";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(h + "/" + path + cacheVersion + "#" + SiteRewrite.RulesVersion)));
    }

    static string? StripLegacy(string path) => path.Length > 15 && path[14] == '/' && path.Take(14).All(char.IsAsciiDigit) ? path[15..] : null;

    static (byte[] Body, string ETag) Rewritten(string body, string ctype) => TextFileCache.Get(body, "cdn|" + ctype,
        cached => ChromeTrim.Apply(SiteRewrite.LatePatches(cached.Replace("New on Roblox", "New on Ryzon")), ctype));

    static string VersionOf(string etag) => etag.Trim('"')[..12].ToLowerInvariant();

    // The ?v= a page gives a /cdn text file: a hash of the bytes it is served as, once it is in the disk cache (null before).
    // Unlike SiteRewrite.Stamp it survives a deploy that leaves the file's text alone, so browsers and Cloudflare keep it.
    public static string? Version(IConfiguration cfg, string h, string path)
    {
        if (!SafePath(path)) return null;
        path = StripLegacy(path) ?? path;
        var body = Path.Combine(CacheDir(cfg), CacheKey(h, path) + ".bin");
        var meta = Path.ChangeExtension(body, ".type");
        if (!System.IO.File.Exists(body) || !System.IO.File.Exists(meta)) return null;
        try
        {
            var ctype = System.IO.File.ReadAllText(meta);
            return SiteRewrite.IsText(ctype) ? VersionOf(Rewritten(body, ctype).ETag) : null;
        }
        catch (IOException) { return null; } // evicted or being written: the page falls back to the build stamp
    }

    async Task<IActionResult> Serve(string h, string path, string upstream)
    {
        var stripped = StripLegacy(path);
        var legacy = stripped is not null;
        path = stripped ?? path;
        var name = Path.GetFileName(path);
        var versioned = legacy || (name.Length > 64 && name[..64].All(char.IsAsciiHexDigit) && (name[64] == '-' || name[64] == '.'));
        var dir = CacheDir(cfg);
        var qs = Request.QueryString.ToString();
        if (qs.Length > 0) upstream = upstream.Replace(qs, "");
        var key = CacheKey(h, path);
        var body = Path.Combine(dir, key + ".bin"); var meta = Path.Combine(dir, key + ".type");
        var archiveRoot = Path.GetFullPath(Path.Combine(cfg["Pages:Root"] ?? AppContext.BaseDirectory, "archived-static", h));
        var archived = Path.GetFullPath(Path.Combine(archiveRoot, path));
        if (!System.IO.File.Exists(body) && archived.StartsWith(archiveRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal) && System.IO.File.Exists(archived))
        {
            new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider().TryGetContentType(archived, out var ct);
            ct ??= "application/octet-stream";
            if (!SiteRewrite.IsText(ct))
            {
                Response.Headers.CacheControl = versioned ? "public, max-age=31536000, immutable" : "public, max-age=3600";
                return PhysicalFile(archived, ct);
            }
            var text = ChromeTrim.Apply(SiteRewrite.Text(await System.IO.File.ReadAllTextAsync(archived)), ct);
            Directory.CreateDirectory(dir);
            await System.IO.File.WriteAllTextAsync(body, text);
            await System.IO.File.WriteAllTextAsync(meta, ct);
        }
        if (!System.IO.File.Exists(body))
        {
            Directory.CreateDirectory(dir);
            var client = http.CreateClient("cdn"); client.MaxResponseContentBufferSize = MaxFile;
            using var res = await client.GetAsync(upstream);
            if (!res.IsSuccessStatusCode)
            {   
                log.LogWarning("cdn {H}/{P} -> {S}", h, path, (int)res.StatusCode); return StatusCode((int)res.StatusCode);
            }
            var type = res.Content.Headers.ContentType?.ToString() ?? "application/octet-stream";
            if (res.Content.Headers.ContentLength > MaxFile) return StatusCode(StatusCodes.Status502BadGateway);
            var bytes = await res.Content.ReadAsByteArrayAsync();
            if (bytes.Length > MaxFile) return StatusCode(StatusCodes.Status502BadGateway);
            if (SiteRewrite.IsText(type)) bytes = Encoding.UTF8.GetBytes(SiteRewrite.Text(Encoding.UTF8.GetString(bytes)));
            if (!DiskBudget.TryReserve(dir, bytes.Length, DiskBudget.Cap(cfg, "Cdn", 4096)))
            {
                log.LogWarning("cdn cache is full; serving {H}/{P} without storing it", h, path);
                Response.Headers.CacheControl = "no-cache";
                return SiteRewrite.IsText(type)
                    ? Content(ChromeTrim.Apply(SiteRewrite.LatePatches(Encoding.UTF8.GetString(bytes).Replace("New on Roblox", "New on Ryzon")), type), type)
                    : File(bytes, type);
            }
            await System.IO.File.WriteAllBytesAsync(body + ".tmp", bytes); System.IO.File.Move(body + ".tmp", body, true);
            await System.IO.File.WriteAllTextAsync(meta, type);
        }
        var ctype = await System.IO.File.ReadAllTextAsync(meta);
        // Pages add the file's Version (or, before it is cached, the build stamp SiteRewrite.Stamp) as ?v= to every /cdn
        // reference, so such a URL changes whenever the bytes do, and its copy can be kept for good like a content-hashed file.
        var v = Request.Query["v"].ToString();
        var pinned = versioned || v == SiteRewrite.Stamp;
        if (SiteRewrite.IsText(ctype))
        {
            var (bytes, etag) = Rewritten(body, ctype);
            pinned |= v == VersionOf(etag);
            var sent = TextFileCache.Send(this, bytes, etag, ctype, pinned);
            if (!pinned) Response.Headers.CacheControl = "public, max-age=60, stale-while-revalidate=600";
            return sent;
        }
        Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        return PhysicalFile(body, ctype);
    }
}
