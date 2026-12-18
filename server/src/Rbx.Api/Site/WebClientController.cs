using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

             
                                                                                                                    
                                                                                                                               
                                                                                                             
              
[ApiController]
public class WebClientController(IConfiguration cfg) : ControllerBase
{
    string Root => cfg["WebClient:Root"] ?? Path.Combine(cfg["Pages:Root"] ?? AppContext.BaseDirectory, "webclient");
    static readonly string ShimPath = Path.Combine(AppContext.BaseDirectory, "Site", "webclient", "shim.js");

    void Isolate()
    {
                                                                                 
        Response.Headers["Cross-Origin-Opener-Policy"] = "same-origin";
        Response.Headers["Cross-Origin-Embedder-Policy"] = "require-corp";
        Response.Headers["Cross-Origin-Resource-Policy"] = "cross-origin";
    }

    string? Current()
    {
        var f = Path.Combine(Root, "current");
        return System.IO.File.Exists(f) ? System.IO.File.ReadAllText(f).Trim() : null;
    }

    [HttpGet("/webclient/shim.js")]
    public IActionResult Shim() { Isolate(); Response.Headers.CacheControl = "no-cache"; return PhysicalFile(ShimPath, "text/javascript"); }

    // Voice chat on the play page (the engine has none in the browser); see voice.js.
    [HttpGet("/webclient/voice.js")]
    public IActionResult VoiceScript() { Isolate(); Response.Headers.CacheControl = "no-cache"; return PhysicalFile(Path.Combine(Path.GetDirectoryName(ShimPath)!, "voice.js"), "text/javascript"); }

    [HttpGet("/games/start")]
    public async Task<IActionResult> Start([FromServices] Rbx.Api.Data.AppDb db, [FromServices] CreatorStore store, [FromServices] EngineHost engine)
    {
        if (long.TryParse(Request.Query["placeId"], out var placeId) && placeId > 0)
        {
            var universe = store.Shared().SubPlaces.TryGetValue(placeId, out var owner) ? owner
                : await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstOrDefaultAsync(db.Experiences.Where(e => e.RootPlaceId == placeId).Select(e => e.Id));
            if (universe > 0 && engine.For(universe)) return Redirect("/play/" + placeId);
        }
        Isolate();
        var page = Path.Combine(Root, "site", "start.html");
        if (!System.IO.File.Exists(page)) return StatusCode(503, "The web client files are not installed (tools/fetch-webclient.sh).");
        if (HttpContext.CurrentUserOrNull() is null) return Redirect("/login?returnUrl=" + Uri.EscapeDataString(Request.Path + Request.QueryString));
        var html = System.IO.File.ReadAllText(page).Replace("<head>", "<head><script src=\"/webclient/shim.js\"></script>", StringComparison.Ordinal);
        Response.Headers.CacheControl = "no-store";
        return Content(html, "text/html");
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string?> Patched = new();
    static readonly System.Text.RegularExpressions.Regex Leave = new(
        @"(?:window\.)?location\.(?:replace|assign)\(\s*""https://www\.""\.concat\(\w+\)\.concat\((?<path>[^()]+)\)\s*\)", System.Text.RegularExpressions.RegexOptions.Compiled);
    static readonly System.Text.RegularExpressions.Regex Params = new(@"function\s+\w*\s*\(\s*(\w+)\s*,", System.Text.RegularExpressions.RegexOptions.Compiled);

                                                                                   
    [HttpGet("/{build:regex(^[[0-9a-f]]{{40}}$)}/{**rest}")]
    public IActionResult Site(string build, string rest)
    {
        if (SafeFiles.Under(Path.Combine(Root, "site", build), rest) is not { } path) return NotFound();
        if (!rest.EndsWith(".js", StringComparison.Ordinal) || !System.IO.File.Exists(path)) return Serve(path);
                                                                                                                                                     
                                                                                                                                                    
                                                                                                                                                  
        var patched = Patched.GetOrAdd(path + "|" + System.IO.File.GetLastWriteTimeUtc(path).Ticks, _ =>
        {
            var js = System.IO.File.ReadAllText(path);
            var hit = Leave.Match(js);
            if (!hit.Success) return null;
            return Leave.Replace(js, m =>
            {
                var head = js.LastIndexOf("function ", m.Index, StringComparison.Ordinal);
                var reason = head >= 0 && Params.Match(js, head) is { Success: true, Index: var at } pm && at == head ? pm.Groups[1].Value : "undefined";
                return "window.__ryzonRedirect(String(" + reason + ")," + m.Groups["path"].Value + ")";
            });
        });
        if (patched is null) return Serve(path);
        Isolate();
        Response.Headers.CacheControl = "no-cache";
        return Content(patched, "text/javascript", Encoding.UTF8);
    }

                                                                                                                                                           
    [HttpGet("/_h/setup/webclient/{dir}/{**file}", Order = -100)]
    public IActionResult Engine(string dir, string file)
    {
        var upload = dir.EndsWith("-RobloxWebClient", StringComparison.Ordinal) ? dir[..^"-RobloxWebClient".Length] : "";
        var cur = Current();
        if (upload.Length == 0 || cur is null || upload != cur && (SafeFiles.Under(Path.Combine(Root, "engine"), upload) is not { } u || !System.IO.Directory.Exists(u))) upload = cur ?? "";
        if (upload.Length == 0 || SafeFiles.Under(Path.Combine(Root, "engine", upload), file) is not { } path) return NotFound();
        // The engine's own files never change within a version folder, so a browser keeps them (the 108 MB engine above all).
        var versioned = dir == upload + "-RobloxWebClient";
        if (file.EndsWith(".br", StringComparison.Ordinal) || file.EndsWith(".gz", StringComparison.Ordinal))
            return Precompressed(path, versioned);
        if (file == "WebClient.js" && System.IO.File.Exists(path))
        {
            // Every engine worker loads it (about a dozen per start): cached briefly, so they share one download.
            Isolate();
            var js = ShimAnd(path);
            if (Fresh(js.ETag)) return StatusCode(304);
            Response.Headers.CacheControl = "public, max-age=300";
            return Content(js.Text, "text/javascript", Encoding.UTF8);
        }
        if (file == "WasmPlayer.js" && System.IO.File.Exists(path))
        {
            Isolate();
            Response.Headers.CacheControl = "no-cache";
            return Content(System.IO.File.ReadAllText(path).Replace("window.close(),window.location.replace(\"about:blank\")", "window.__ryzonLeft()"), "text/javascript", Encoding.UTF8);
        }
        return Serve(path, versioned ? "public, max-age=31536000, immutable" : null);
    }

    static (string Key, string Text, string ETag)? shimAndEngine;

    // The shim followed by the engine's WebClient.js, rebuilt when either file changes.
    static (string Text, string ETag) ShimAnd(string path)
    {
        var key = path + "|" + System.IO.File.GetLastWriteTimeUtc(path).Ticks + "|" + System.IO.File.GetLastWriteTimeUtc(ShimPath).Ticks;
        if (shimAndEngine is { } c && c.Key == key) return (c.Text, c.ETag);
        var text = System.IO.File.ReadAllText(ShimPath) + "\n" + System.IO.File.ReadAllText(path);
        var etag = "\"" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..32] + "\"";
        shimAndEngine = (key, text, etag);
        return (text, etag);
    }

    bool Fresh(string etag)
    {
        Response.Headers.ETag = etag;
        return Request.Headers.IfNoneMatch.ToString().Split(',').Any(t => t.Trim() == etag);
    }

    // WasmPlayer asks for WebClient.wasm.br, then .gz, then the plain file, and takes the first that the browser decodes to
    // WebAssembly. Roblox's CDN keeps Brotli copies; here one is made from the plain file once, in the background (a 108 MB
    // engine is about a fifth of that as Brotli), and kept beside it. Until it exists these answer 404 and the browser takes
    // the plain file (compressed on the fly). Only the engine itself (WebClient.wasm) gets a copy.
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Task> Compressing = new();
    static readonly string[] Compressible = ["WebClient.wasm"];

    IActionResult Precompressed(string path, bool versioned)
    {
        var plain = path[..^3];
        var encoding = path.EndsWith(".br", StringComparison.Ordinal) ? "br" : "gzip";
        if (!Compressible.Contains(Path.GetFileName(plain)) || !System.IO.File.Exists(plain)) return NotFound();
        if (!Request.Headers.AcceptEncoding.ToString().Contains(encoding == "br" ? "br" : "gzip", StringComparison.OrdinalIgnoreCase)) return NotFound();
        var copy = PrecompressedCopy(plain, encoding);
        if (copy is null) return NotFound();
        Isolate();
        Response.Headers.ContentEncoding = encoding;
        Response.Headers.Vary = "Accept-Encoding";
        Response.Headers.CacheControl = versioned ? "public, max-age=31536000, immutable" : "public, max-age=3600";
        var type = plain.EndsWith(".wasm", StringComparison.Ordinal) ? "application/wasm" : "text/plain";
        return PhysicalFile(copy, type, enableRangeProcessing: false);
    }

    // The copy's path once it is made (stamped with the plain file's time, so a new engine gets a new copy); null while it
    // is being made.
    string? PrecompressedCopy(string plain, string encoding)
    {
        var stamp = System.IO.File.GetLastWriteTimeUtc(plain).Ticks;
        // Under the uploads folder (always writable by the API), not beside the engine.
        var dir = cfg["WebClient:CompressedDir"] ?? Path.Combine(cfg["Uploads:Dir"] ?? Path.Combine(AppContext.BaseDirectory, "uploads"), "webclient-compressed");
        var name = Path.GetFileName(Path.GetDirectoryName(plain)) + "-" + Path.GetFileName(plain) + "-" + stamp + (encoding == "br" ? ".br" : ".gz");
        var copy = Path.Combine(dir, name);
        if (System.IO.File.Exists(copy)) return copy;
        Compressing.GetOrAdd(copy, key => Task.Run(() =>
        {
            var temporary = copy + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(dir);
                using (var input = System.IO.File.OpenRead(plain))
                using (var output = System.IO.File.Create(temporary))
                {
                    if (encoding == "br")
                    {
                        // Quality 11 with the largest window: slow once (minutes), smallest for every visitor after.
                        using var brotli = new System.IO.Compression.BrotliEncoder(11, 24);
                        var source = new byte[1 << 20];
                        var target = new byte[1 << 21];
                        int read;
                        while ((read = input.Read(source, 0, source.Length)) > 0)
                        {
                            var rest = source.AsSpan(0, read);
                            while (rest.Length > 0)
                            {
                                brotli.Compress(rest, target, out var used, out var written, isFinalBlock: false);
                                output.Write(target, 0, written);
                                rest = rest[used..];
                            }
                        }
                        System.Buffers.OperationStatus status;
                        do
                        {
                            status = brotli.Compress(ReadOnlySpan<byte>.Empty, target, out _, out var written, isFinalBlock: true);
                            output.Write(target, 0, written);
                        } while (status == System.Buffers.OperationStatus.DestinationTooSmall);
                    }
                    else
                        using (var gzip = new System.IO.Compression.GZipStream(output, System.IO.Compression.CompressionLevel.SmallestSize, leaveOpen: true))
                            input.CopyTo(gzip);
                }
                System.IO.File.Move(temporary, copy, overwrite: true);
                foreach (var old in Directory.GetFiles(dir, Path.GetFileName(Path.GetDirectoryName(plain)) + "-" + Path.GetFileName(plain) + "-*"))
                    if (old != copy && !old.EndsWith(".tmp", StringComparison.Ordinal) && Path.GetExtension(old) == Path.GetExtension(copy)) System.IO.File.Delete(old);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"web client: could not compress {plain}: {e.Message}");
            }
            finally
            {
                if (System.IO.File.Exists(temporary)) System.IO.File.Delete(temporary);
                Compressing.TryRemove(copy, out _);
            }
        }));
        return null;
    }

    [HttpGet("/_h/clientsettings/v2/client-version/WebClientApp")]
    [HttpGet("/_h/clientsettingscdn/v2/client-version/WebClientApp")]
    public IActionResult ClientVersion()
    {
        var cur = Current();
        var f = cur is null ? null : Path.Combine(Root, "engine", cur, "client-version.json");
        return f is not null && System.IO.File.Exists(f) ? PhysicalFile(f, "application/json") : NotFound();
    }

                                                                                                                                            
    [HttpGet("/_h/apis/guac-v2/v1/playtest-access/{placeId}", Order = -100)]
    public object PlaytestAccess(string placeId) => new { hasAccess = true };

                                                                                                                   
    // The engine's flags: Roblox's own for the web client (flags.json, saved by tools/fetch-webclient.sh), with the ones Ryzon needs on
    // top. The page asks for WindowsWebClientApp (or another platform's); every platform gets the same set.
    static readonly Dictionary<string, string> FlagOverrides = new()
    {
        ["FFlagAssetProviderUseAssetDeliveryV3"] = "False",   // v3/assets/batch is not served here; v1 is
        ["FFlagUseRbxTransportClient3"] = "True",          // game servers are reached over RbxTransport (the /wt-relay WebSocket)
        ["DFFlagRbxTransportTakeServerCapabilitiesFromJoin"] = "True", // NetStackConfig.caps in the join reply: Ryzon's servers have none
        // Badges: 0.750's player list and chat otherwise wait for per-player profile settings (RequestPlayerProfileSettings /
        // SendPlayerProfileSettings, badge visibility) that Ryzon's game servers don't send, so no verified or staff badge
        // ever shows. Off, they read Player.HasVerifiedBadge and NewPlayerGroupDetails (Admin = staff), like 0.742.
        ["FFlagEnableVerifiedBadgeStore"] = "False",
        ["FFlagInExperienceRequestProfileSettings"] = "False",
        ["FFlagBadgeVisibilitySettingEnabled"] = "False",
    };
    static (DateTime Stamp, string Json)? flagsCache;

    [HttpGet("/_h/clientsettings/v2/settings/application/{app:regex(^[[A-Za-z]]*WebClientApp$)}", Order = -100)]
    [HttpGet("/_h/clientsettingscdn/v2/settings/application/{app:regex(^[[A-Za-z]]*WebClientApp$)}", Order = -100)]
    [HttpGet("/_h/clientsettingscdn/v2/settings/application/{app:regex(^[[A-Za-z]]*WebClientApp$)}/bucket/{bucket}", Order = -100)]
    public IActionResult WebFlags(string app)
    {
        var f = Path.Combine(Root, "flags.json");
        var stamp = System.IO.File.Exists(f) ? System.IO.File.GetLastWriteTimeUtc(f) : DateTime.MinValue;
        if (flagsCache is not { } c || c.Stamp != stamp)
        {
            var settings = new Dictionary<string, JsonElement>();
            if (System.IO.File.Exists(f))
                using (var doc = JsonDocument.Parse(System.IO.File.ReadAllText(f)))
                    if (doc.RootElement.TryGetProperty("applicationSettings", out var all))
                        foreach (var p in all.EnumerateObject()) settings[p.Name] = p.Value.Clone();
            foreach (var (k, v) in FlagOverrides) settings[k] = JsonSerializer.SerializeToElement(v);
            flagsCache = c = (stamp, JsonSerializer.Serialize(new { applicationSettings = settings }));
        }
        Response.Headers.CacheControl = "no-cache";
        return Content(c.Json, "application/json");
    }

    IActionResult Serve(string path, string? cacheControl = null)
    {
        Isolate();
        var full = Path.GetFullPath(path);
        if (!full.StartsWith(Path.GetFullPath(Root) + Path.DirectorySeparatorChar, StringComparison.Ordinal) || !System.IO.File.Exists(full)) return NotFound();
        new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider { Mappings = { [".wasm"] = "application/wasm", [".webm"] = "video/webm", [".woff2"] = "font/woff2" } }
            .TryGetContentType(full, out var ct);
        Response.Headers.CacheControl = cacheControl ?? "public, max-age=3600";
        return PhysicalFile(full, ct ?? "application/octet-stream", enableRangeProcessing: true);
    }

    // The engine reaches game servers over WebTransport; the shim carries those sessions over this WebSocket instead
    // (?u=https://<fqdn>:<port>/wt...). The port names the job; its RyzonRCC takes web clients on the game port's TCP twin
    // on its own machine, reached through the arbiter (or directly for a local RCC). Messages are carried unchanged.
    // Voice in the browser (Site/webclient/voice.js): the engine has no microphone or WebRTC there, so the page talks to the
    // game server's voice relay itself. It takes a one-use token here (signed in, for a running job's port), opens a
    // WebSocket to the job (/web/<port>, the same way as the game) and sends the token as its first text frame; the RCC
    // trades it at web-voice/verify (game servers only) for the user it belongs to.
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (long User, int Port, DateTime Expires)> VoiceTokens = new();

    [HttpGet("/web-voice/token")]
    public IActionResult WebVoiceToken([FromServices] GameJobs jobs, [FromQuery] int port)
    {
        if (HttpContext.CurrentUserOrNull() is not { } me) return StatusCode(401);
        if (port <= 0 || jobs.ByPort(port) is null) return NotFound();
        var now = DateTime.UtcNow;
        foreach (var (key, value) in VoiceTokens) if (value.Expires < now) VoiceTokens.TryRemove(key, out _);
        if (VoiceTokens.Count > 20000) return StatusCode(429);
        var token = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24));
        VoiceTokens[token] = (me.Id, port, now.AddMinutes(2));
        Response.Headers.CacheControl = "no-store";
        return Ok(new { token });
    }

    public record WebVoiceVerifyRequest(string? Token, int Port);

    [HttpPost("/_h/gamejoin/v1/web-voice/verify")]
    public IActionResult WebVoiceVerify([FromBody] WebVoiceVerifyRequest request)
    {
        if (!GameServerCaller.Is(HttpContext)) return NotFound();
        if (request.Token is not { Length: > 0 } token || !VoiceTokens.TryRemove(token, out var t) || t.Expires < DateTime.UtcNow || t.Port != request.Port)
            return Ok(new { userId = (long?)null });
        return Ok(new { userId = (long?)t.User });
    }

    // Caddy's forward_auth for /wt-relay: Caddy carries the relay WebSocket to the arbiter itself, so an API restart
    // (every deploy) doesn't drop the players in browser games. This only checks the session and names the job's
    // arbiter path (X-Relay-Path); Caddy adds the arbiter token. Local (non-arbitrated) jobs answer 404 here and are
    // relayed by WebTransportRelay below.
    [HttpGet("/wt-relay/auth")]
    public IActionResult WebTransportRelayAuth([FromServices] GameJobs jobs, [FromQuery] string? u)
    {
        if (HttpContext.CurrentUserOrNull() is null) return StatusCode(401);
        if (!Uri.TryCreate(u, UriKind.Absolute, out var target) || target.Port <= 0 || jobs.ByPort(target.Port) is not { } job || !job.Arbitrated)
            return NotFound();
        Response.Headers["X-Relay-Path"] = "/web/" + job.Port;
        return NoContent();
    }

    [HttpGet("/wt-relay")]
    public async Task WebTransportRelay([FromServices] GameJobs jobs, [FromQuery] string? u)
    {
        if (!HttpContext.WebSockets.IsWebSocketRequest) { Response.StatusCode = 400; return; }
        if (HttpContext.CurrentUserOrNull() is null) { Response.StatusCode = 401; return; }
        if (!Uri.TryCreate(u, UriKind.Absolute, out var target) || target.Port <= 0 || jobs.ByPort(target.Port) is not { } job) { Response.StatusCode = 404; return; }
        var client = Request.Headers["CF-Connecting-IP"].FirstOrDefault() ?? HttpContext.Connection.RemoteIpAddress?.ToString() ?? "";
        using var server = new ClientWebSocket();
        server.Options.SetRequestHeader("X-Ryzon-Client", client);
        Uri to;
        if (job.Arbitrated)
        {
            if (cfg["Rcc:Arbiter"] is not { Length: > 0 } arbiter || cfg["Rcc:ArbiterTokenFile"] is not { Length: > 0 } tokenFile) { Response.StatusCode = 503; return; }
            server.Options.SetRequestHeader("X-Arbiter-Token", System.IO.File.ReadAllText(tokenFile).Trim());
            to = new Uri(arbiter.Replace("http://", "ws://", StringComparison.Ordinal).TrimEnd('/') + "/web/" + job.Port);
        }
        else to = new Uri("ws://127.0.0.1:" + job.Port + "/");
        var ct = HttpContext.RequestAborted;
        try { await server.ConnectAsync(to, ct); }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or HttpRequestException) { Response.StatusCode = 502; return; }
        using var browser = await HttpContext.WebSockets.AcceptWebSocketAsync(new WebSocketAcceptContext { KeepAliveInterval = TimeSpan.FromSeconds(20) });
        using var done = CancellationTokenSource.CreateLinkedTokenSource(ct);
        async Task Copy(WebSocket from, WebSocket into)
        {
            var buffer = new byte[64 * 1024];
            try
            {
                while (!done.IsCancellationRequested)
                {
                    var r = await from.ReceiveAsync(buffer, done.Token);
                    if (r.MessageType == WebSocketMessageType.Close) break;
                    await into.SendAsync(buffer.AsMemory(0, r.Count), r.MessageType, r.EndOfMessage, done.Token);
                }
            }
            catch (Exception e) when (e is WebSocketException or OperationCanceledException or IOException) { }
            finally { done.Cancel(); }
        }
        await Task.WhenAll(Copy(browser, server), Copy(server, browser));
        foreach (var socket in new WebSocket[] { browser, server })
            try { if (socket.State == WebSocketState.Open) await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None); }
            catch (Exception e) when (e is WebSocketException or IOException or ObjectDisposedException) { }
    }
}

             
                                                                                                                                                  
                                                                                                                           
              
public static class WebClientProxy
{
    /// <summary>Set on requests the web client's engine made through /proxy/ (rather than the site's own pages).</summary>
    public const string ProxiedKey = "ryzon.webclient-proxy";

    public static void Use(WebApplication app) => app.Use((ctx, next) =>
    {
        var p = ctx.Request.Path.Value;
        if (p is not null && p.StartsWith("/proxy/", StringComparison.Ordinal))
        {
            var rest = p["/proxy/".Length..];
            var m = System.Text.RegularExpressions.Regex.Match(rest, @"^https?:/+(?<h>[^/]+)(?<p>/.*)?$");
            if (m.Success)
            {
                var host = m.Groups["h"].Value.ToLowerInvariant();
                var path = m.Groups["p"].Success ? m.Groups["p"].Value : "/";
                // Some 0.750 calls build "https://voice.roblox.com/" + "/v1/..." (voice's age-verification overlay check):
                // Roblox's servers accept the doubled slash, so collapse it rather than 404.
                if (path.Contains("//", StringComparison.Ordinal)) path = System.Text.RegularExpressions.Regex.Replace(path, "/{2,}", "/");
                var mm = System.Text.RegularExpressions.Regex.Match(host, @"^(?<sub>[a-z0-9-]+(?:\.[a-z0-9-]+)*?)\.(?<dom>roblox\.com|robloxlabs\.com|rbxinfra\.com|rbxcdn\.com)$");
                ctx.Items[ProxiedKey] = true;
                if (mm.Success)
                {
                    var sub = mm.Groups["sub"].Value;
                    // Our own images, handed to the engine as tr.rbxcdn.com addresses (PlatformController.ForClient).
                    if (mm.Groups["dom"].Value == "rbxcdn.com" && sub == "tr" && PlatformController.IsImagePath(path)) ctx.Request.Path = path;
                    else if (mm.Groups["dom"].Value == "rbxcdn.com" && sub is not "setup" and not "apis") ctx.Request.Path = "/cdn/" + sub + path;
                    else if (sub is "www") ctx.Request.Path = path;
                    else ctx.Request.Path = "/_h/" + sub.Split('.')[0] + path;
                }
                else if (host is "roblox.com") ctx.Request.Path = path;
            }
        }
        return next();
    });
}
