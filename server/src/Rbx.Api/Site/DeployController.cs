using System.Security.Cryptography;
using Rbx.Api.Infrastructure;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Site;

[ApiController]
public class DeployController : ControllerBase
{
    static readonly Regex Artifact = new(@"^version-(?<hash>[0-9a-f]{16})-(?<name>.+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    static readonly Dictionary<string, string> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        [".zip"] = "application/zip",
        [".exe"] = "application/octet-stream",
        [".txt"] = "text/plain; charset=utf-8",
        [".json"] = "application/json",
        [".dll"] = "application/octet-stream",
    };

    readonly IConfiguration cfg;
    readonly IHttpClientFactory http;
    readonly AppDb db;
    readonly ILogger<DeployController> log;

    public DeployController(IConfiguration cfg, IHttpClientFactory http, AppDb db, ILogger<DeployController> log)
    {
        this.cfg = cfg; this.http = http; this.db = db; this.log = log;
    }

    // While client downloads are off, members with the Discord Tester role can still get the player: the installer from
    // /download/client (signed in, role checked with the bot), then the player's packages from the setup host. The
    // installer itself (and its self-update manifest) stays off the setup host for everyone.
    static readonly System.Collections.Concurrent.ConcurrentDictionary<long, (bool Tester, DateTime Until)> Testers = new();

    async Task<bool> IsTesterAsync(long userId)
    {
        if (Testers.TryGetValue(userId, out var known) && known.Until > DateTime.UtcNow) return known.Tester;
        var role = cfg["Discord:TesterRoleId"];
        var bot = cfg["Discord:BotToken"] ?? Environment.GetEnvironmentVariable("DISCORD_BOT_TOKEN");
        var guild = cfg["Discord:GuildId"] ?? "1363553262682378422";
        if (string.IsNullOrEmpty(role) || role == "0" || string.IsNullOrEmpty(bot)) return false;
        var discordId = await db.Database.SqlQuery<string>($"""SELECT "DiscordId" AS "Value" FROM economy_accounts WHERE "UserId" = {userId}""").FirstOrDefaultAsync();
        if (string.IsNullOrEmpty(discordId) || !discordId.All(char.IsAsciiDigit)) return false;
        var tester = false;
        try
        {
            using var c = http.CreateClient();
            c.Timeout = TimeSpan.FromSeconds(10);
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://discord.com/api/v10/guilds/{guild}/members/{discordId}");
            req.Headers.TryAddWithoutValidation("Authorization", "Bot " + bot);
            using var res = await c.SendAsync(req);
            if (res.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
                tester = doc.RootElement.TryGetProperty("roles", out var roles) && roles.ValueKind == JsonValueKind.Array
                    && roles.EnumerateArray().Any(r => r.GetString() == role);
            }
            else if (res.StatusCode != System.Net.HttpStatusCode.NotFound) { log.LogWarning("tester check for {User}: Discord answered {Status}", userId, (int)res.StatusCode); return false; }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { log.LogWarning("tester check for {User} failed: {Error}", userId, e.Message); return false; }
        Testers[userId] = (tester, DateTime.UtcNow.AddMinutes(5));
        return tester;
    }

    static bool InstallerFile(string name) => name.Contains("Installer", StringComparison.OrdinalIgnoreCase);

    string Root => cfg["Deploy:Root"] ?? @"C:\ryzon-local\deploy";

    bool SetupHost => (Request.Host.Host.StartsWith("setup.", StringComparison.OrdinalIgnoreCase) || Request.Host.Host.StartsWith("setup1.", StringComparison.OrdinalIgnoreCase));

    bool ClientDownloadsEnabled => cfg.GetValue("Deploy:ClientDownloads", true);

    // Studio has its own switch, so it can be handed out while the player's downloads are off.
    bool StudioDownloadsEnabled => cfg.GetValue("Deploy:StudioDownloads", true);

    IActionResult Fail(int code, string message)
    {
        Response.StatusCode = code;
        return new JsonResult(new { errors = new[] { new { code, message } } });
    }

    (string Version, string Hash)? Current() => Read("current.json");

    // Studio is published beside the player by tools/studio-package/build_studio.py: Root/<hash>/version-<hash>-*.zip,
    // the installer, and Root/studio.json, which is also served as the WindowsStudio64 client version.
    (string Version, string Hash)? Studio() => Read("studio.json");

    (string Version, string Hash)? Read(string file)
    {
        var path = Path.Combine(Root, file);
        if (!System.IO.File.Exists(path)) return null;
        using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(path));
        var version = doc.RootElement.TryGetProperty("version", out var v) ? v.GetString() ?? "" : "";
        var upload = doc.RootElement.TryGetProperty("clientVersionUpload", out var u) ? u.GetString() ?? "" : "";
        var hash = upload.StartsWith("version-", StringComparison.OrdinalIgnoreCase) ? upload[8..] : "";
        return hash.Length == 0 ? null : (version, hash);
    }

                                                                                                                            
                                                                                                                          
                                                                                                                       
                                                                                                     
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime Stamp, string Etag)> Etags = new();

    IActionResult S3Denied()
    {
        string Rand(int n, string alphabet) => new(Enumerable.Range(0, n).Select(_ => alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)]).ToArray());
        Response.StatusCode = 403;
        var xml = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<Error><Code>AccessDenied</Code><Message>Access Denied</Message><RequestId>"
            + Rand(16, "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789") + "</RequestId><HostId>"
            + Convert.ToBase64String(RandomNumberGenerator.GetBytes(66)) + "</HostId></Error>";
        return Content(xml, "application/xml");
    }

    IActionResult Text(string body, string disposition)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(body);
        Response.Headers.CacheControl = "max-age=0, no-cache, no-store";
        Response.Headers.ContentDisposition = $"inline; filename={disposition}";
        Response.Headers.AcceptRanges = "bytes";
        Response.Headers.ETag = "\"" + Convert.ToHexString(MD5.HashData(bytes)).ToLowerInvariant() + "\"";
        return File(bytes, "text/plain", enableRangeProcessing: true);
    }

    IActionResult Artifact_(string path, string servedName, bool versioned)
    {
        var info = new FileInfo(path);
        var key = path;
        var etag = Etags.AddOrUpdate(key, _ => (info.LastWriteTimeUtc, Md5(path)),
            (_, old) => old.Stamp == info.LastWriteTimeUtc ? old : (info.LastWriteTimeUtc, Md5(path))).Etag;
        var ext = Path.GetExtension(servedName);
        var exe = ext.Equals(".exe", StringComparison.OrdinalIgnoreCase);
        var type = exe ? "application/exe" : Types.TryGetValue(ext, out var t) ? t.Replace("; charset=utf-8", "") : "application/octet-stream";
        Response.Headers.CacheControl = versioned ? "public, max-age=31536000" : "no-cache";
        var forDownload = Request.Query.ContainsKey("dummyToken");
        var download = servedName.Contains("Studio", StringComparison.Ordinal) ? "RyzonStudio.exe" : "ryzoninstaller.exe";
        if (exe) Response.Headers.ContentDisposition = forDownload ? $"attachment; filename=\"{download}\"" : $"inline; filename={servedName}";
        return PhysicalFile(path, type, info.LastWriteTimeUtc, new Microsoft.Net.Http.Headers.EntityTagHeaderValue("\"" + etag + "\""), enableRangeProcessing: true);
    }

    static string Md5(string path)
    {
        using var f = System.IO.File.OpenRead(path);
        return Convert.ToHexString(MD5.HashData(f)).ToLowerInvariant();
    }

                                                                                                                                
    static readonly Dictionary<string, string> Unversioned = new(StringComparer.OrdinalIgnoreCase)
    {
        ["RobloxPlayerInstaller.exe"] = "RyzonPlayerInstaller.exe", ["RyzonPlayerInstaller.exe"] = "RyzonPlayerInstaller.exe",
        ["RobloxPlayerLauncher.exe"] = "RyzonPlayerLauncher.exe", ["RyzonPlayerLauncher.exe"] = "RyzonPlayerLauncher.exe",
    };

    [HttpGet("/_h/setup/version", Order = -100)]
    [HttpGet("/_h/setup/versionQTStudio", Order = -100)]
    [HttpGet("/_h/setup/mac/version", Order = -100)]
    [HttpGet("/_h/setup/mac/versionQTStudio", Order = -100)]
    [HttpGet("/_h/setup/channel/{channel}/version", Order = -100)]
    [HttpGet("/_h/setup/channel/{channel}/versionQTStudio", Order = -100)]
    [HttpGet("/_h/setup/mac/channel/{channel}/version", Order = -100)]
    [HttpGet("/_h/setup/mac/channel/{channel}/versionQTStudio", Order = -100)]
    public IActionResult Version()
    {
        var studio = Request.Path.Value!.EndsWith("versionQTStudio", StringComparison.Ordinal);
        if (!SetupHost || (studio ? Studio() : Current()) is not { } cur) return S3Denied();
        return Text("version-" + cur.Hash, Path.GetFileName(Request.Path.Value!));
    }

    [HttpGet("/_h/setup/DeployHistory.txt", Order = -100)]
    public IActionResult DeployHistory()
    {
        if (!SetupHost) return S3Denied();
        var path = Path.Combine(Root, "DeployHistory.txt");
        if (System.IO.File.Exists(path)) { Response.Headers.CacheControl = "no-cache"; return PhysicalFile(path, "text/plain", enableRangeProcessing: true); }
        if (Current() is not { } cur) return S3Denied();
        var parts = cur.Version.Split('.');
        var file = parts.Length == 4 ? $"{parts[0]}, {parts[1]}, {parts[2]}, {parts[3]}" : cur.Version;
        var at = DateTime.UtcNow.ToString("M/d/yyyy h:mm:ss tt", System.Globalization.CultureInfo.InvariantCulture);
        Response.Headers.CacheControl = "no-cache";
        return Content($"New WindowsPlayer version-{cur.Hash} at {at}, file version: {file}, git hash: {cur.Version} ...\r\n", "text/plain");
    }

    [HttpGet("/_h/setup/v2/client-version/WindowsPlayer", Order = -100)]
    [HttpGet("/_h/setup/v2/client-version/WindowsStudio64", Order = -100)]
    public IActionResult ClientVersion()
    {
        if (!SetupHost) return Fail(404, "Not found.");
        var path = Path.Combine(Root, Request.Path.Value!.EndsWith("WindowsStudio64", StringComparison.Ordinal) ? "studio.json" : "current.json");
        if (!System.IO.File.Exists(path)) return Fail(404, "No deployment is published.");
        Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
        return PhysicalFile(path, "application/json");
    }

    [HttpGet("/_h/setup/{file}", Order = -100)]
    [HttpGet("/_h/setup/channel/{channel}/{file}", Order = -100)]
    public IActionResult File(string file)
    {
        if (!SetupHost) return S3Denied();

        if (Unversioned.TryGetValue(file, out var published))
        {
            // Client and bootstrapper distribution is off: deny every player artifact, not just .exe.
            if (!ClientDownloadsEnabled || Current() is not { } cur) return S3Denied();
            var target = Path.Combine(Root, cur.Hash, $"version-{cur.Hash}-{published}");
            return System.IO.File.Exists(target) ? Artifact_(target, file, false) : S3Denied();
        }

        var m = Artifact.Match(file);
        if (!m.Success) return S3Denied();
        var hash = m.Groups["hash"].Value.ToLowerInvariant();
        var studio = Studio() is { } st && st.Hash.Equals(hash, StringComparison.OrdinalIgnoreCase);
        // Only the published player and Studio versions: the old version folders under Root stay unlisted and unserved.
        if (!studio && !(Current() is { } live && live.Hash.Equals(hash, StringComparison.OrdinalIgnoreCase))) return S3Denied();
        var name = m.Groups["name"].Value;
        // With client downloads off, the player's packages stay available for testers' installs; the installer does not.
        if (!(studio ? StudioDownloadsEnabled : ClientDownloadsEnabled || !InstallerFile(name))) return S3Denied();
        // {file} is one route segment, but routing decodes %2F in it: "version-<hash>-..%2F..%2Fetc%2Fpasswd" would climb out
        // of Root (File.Exists and PhysicalFile normalize the ".." away). Only a plain file name directly under Root/<hash>.
        if (file.IndexOfAny(['/', '\\']) >= 0 || SafeFiles.Under(Path.Combine(Root, hash), file) is not { } path) return S3Denied();
        if (!System.IO.File.Exists(path)) return S3Denied();
        return Artifact_(path, name, true);
    }

    [Route("/_h/setup/{**rest}", Order = -90)]
    public IActionResult Anything() => S3Denied();

                                                  
    [HttpGet("/_h/setup", Order = -100)]
    public IActionResult Index() => S3Denied();

    // Like www.roblox.com/download/studio: straight to the current Studio installer on the setup host.
    [HttpGet("/download/studio", Order = -100)]
    public IActionResult DownloadStudio()
    {
        if (HttpContext.CurrentUserOrNull() is null)
            return Redirect((SetupHost ? "https://ryzon.wtf" : "") + "/?returnUrl=%2Fdownload%2Fstudio");
        if (Studio() is not { } cur) return Fail(404, "Studio is not published.");
        if (!StudioDownloadsEnabled) return Fail(503, "The Studio installer is temporarily unavailable.");
        var name = $"version-{cur.Hash}-RobloxStudioInstaller.exe";
        if (!System.IO.File.Exists(Path.Combine(Root, cur.Hash, name))) return Fail(404, "Installer not published.");
        var token = "R" + Convert.ToHexString(RandomNumberGenerator.GetBytes(5));
        var setupUrl = (cfg["Deploy:SetupUrl"] ?? "https://setup.ryzon.wtf").TrimEnd('/');
        return Redirect($"{setupUrl}/{name}?dummyToken={token}");
    }

    [HttpGet("/download/client", Order = -100)]
    public async Task<IActionResult> DownloadClient()
    {
        if (HttpContext.CurrentUserOrNull() is null)
            return Redirect((SetupHost ? "https://ryzon.wtf" : "") + "/?returnUrl=%2Fdownload%2Fclient");

        var cur = Current();
        if (cur is null) return Fail(404, "No deployment is published.");

        var name = $"version-{cur.Value.Hash}-RyzonPlayerInstaller.exe";
        var file = Path.Combine(Root, cur.Value.Hash, name);
        if (!ClientDownloadsEnabled)
        {
            if (!await IsTesterAsync(HttpContext.CurrentUserOrNull()!.Id)) return Fail(503, "The client installer is temporarily unavailable.");
            if (!System.IO.File.Exists(file)) return Fail(404, "Installer not published.");
            // Served here, not from the setup host, which keeps the installer off for everyone else.
            Response.Headers.CacheControl = "private, no-store";
            Response.Headers.ContentDisposition = "attachment; filename=\"ryzoninstaller.exe\"";
            return PhysicalFile(file, "application/octet-stream", enableRangeProcessing: true);
        }

        if (!System.IO.File.Exists(file)) return Fail(404, "Installer not published.");

        var token = "R" + Convert.ToHexString(RandomNumberGenerator.GetBytes(5));
        var setupUrl = (cfg["Deploy:SetupUrl"] ?? "https://setup.ryzon.wtf").TrimEnd('/');
        return Redirect($"{setupUrl}/{name}?dummyToken={token}");
    }
}
