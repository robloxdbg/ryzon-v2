using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace RyzonRCC.World.ServerLuau;

// Web requests made off the script thread, so a slow server never stalls the game: the script that asked yields until
// its answer is in (like Roblox's *Async calls). Two kinds:
//  - the site's own API (game passes, developer product receipts, product info): a path under Appearance.Api, sent as
//    the game server, only to the paths the game server uses;
//  - HttpService (GetAsync, PostAsync, RequestAsync): the open internet only. Like Roblox it refuses its own domains,
//    and it never connects to loopback, private, link-local or other internal addresses (checked on the address it
//    actually connects to, so DNS can't point it inside), since the API trusts loopback callers as the game server.
public sealed partial class ScriptRuntime
{
    sealed record HttpAnswer(bool Ok, int Status, string StatusMessage, string Body, Dictionary<string, string> Headers, string? Error);

    static readonly ConcurrentDictionary<long, Task<HttpAnswer>> HttpPending = new();
    static long _httpNext;

    static readonly HttpClient ApiHttp = new() { Timeout = TimeSpan.FromSeconds(10) };

    static readonly HttpClient OpenHttp = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.All,
        ConnectTimeout = TimeSpan.FromSeconds(8),
        ConnectCallback = async (ctx, ct) =>
        {
            var addresses = await Dns.GetHostAddressesAsync(ctx.DnsEndPoint.Host, ct);
            var allowed = addresses.Where(IsPublicAddress).ToArray();
            if (allowed.Length == 0) throw new HttpRequestException("Access to that address is not allowed");
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try { await socket.ConnectAsync(allowed, ctx.DnsEndPoint.Port, ct); return new NetworkStream(socket, ownsSocket: true); }
            catch { socket.Dispose(); throw; }
        },
    }) { Timeout = TimeSpan.FromSeconds(30) };

    static bool IsPublicAddress(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) || ip.Equals(IPAddress.Broadcast)) return false;
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            return !(b[0] == 0 || b[0] == 10 || b[0] == 127 || (b[0] == 100 && b[1] >= 64 && b[1] < 128) || (b[0] == 169 && b[1] == 254)
                || (b[0] == 172 && b[1] >= 16 && b[1] < 32) || (b[0] == 192 && b[1] == 168) || (b[0] == 192 && b[1] == 0 && b[2] == 0)
                || (b[0] == 198 && (b[1] == 18 || b[1] == 19)) || b[0] >= 224);
        }
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var b = ip.GetAddressBytes();
            return !(ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast || (b[0] & 0xfe) == 0xfc || ip.IsIPv6Teredo);
        }
        return false;
    }

    static readonly string[] BlockedDomains = ["roblox.com", "rbxcdn.com", "robloxlabs.com", "ryzon.wtf", "ryzonx.xyz", "localhost"];
    // The site paths the game server may call (always as the game server, with no player's credentials).
    static readonly string[] ApiPaths = ["/_h/gamejoin/v1/", "/_h/apis/game-passes/", "/_h/apis/developer-products/", "/_h/economy/v2/assets/", "/_h/inventory/v1/users/", "/_h/groups/v1/"];
    static readonly System.Text.RegularExpressions.Regex RobloxGroup = new(@"^roblox-group:(\d{1,12})(/roles)?$");

    // Per-server budget, like Roblox's 500 requests a minute.
    static readonly Queue<long> OpenRecent = new();

    // Starts a request; returns its id, or throws with Roblox's message when it can't be made.
    static long StartHttp(bool api, string method, string url, string? headersJson, string? body)
    {
        method = method.ToUpperInvariant();
        if (method is not ("GET" or "POST" or "PUT" or "PATCH" or "DELETE" or "HEAD" or "OPTIONS")) throw new InvalidOperationException("Http method not supported");
        Uri uri;
        if (api && RobloxGroup.Match(url) is { Success: true } rg && method == "GET")
        {
            // A group that only exists on Roblox (an admin script's group id): its public info, read-only.
            uri = new Uri("https://groups.roblox.com/v1/groups/" + rg.Groups[1].Value + rg.Groups[2].Value);
        }
        else if (api)
        {
            if (!ApiPaths.Any(p => url.StartsWith(p, StringComparison.Ordinal)) || url.Contains("..") || url.Contains("//")) throw new InvalidOperationException("Not an allowed API path");
            uri = new Uri(Protocol.Appearance.Api + url);
            // The game server's calls name this server by its game port.
            if (body is not null && System.Text.Json.Nodes.JsonNode.Parse(body) is System.Text.Json.Nodes.JsonObject obj)
            {
                obj["port"] = Badges.GamePort;
                body = obj.ToJsonString();
            }
        }
        else
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri!) || uri.Scheme is not ("http" or "https")) throw new InvalidOperationException("Url is not valid");
            var host = uri.IdnHost.TrimEnd('.').ToLowerInvariant();
            if (BlockedDomains.Any(d => host == d || host.EndsWith("." + d, StringComparison.Ordinal))) throw new InvalidOperationException("Http requests can only be executed by game server");
            if (IPAddress.TryParse(host.Trim('[', ']'), out var literal) && !IsPublicAddress(literal)) throw new InvalidOperationException("Access to that address is not allowed");
            if (!uri.IsDefaultPort && uri.Port < 1024) throw new InvalidOperationException("Port is not allowed");
            lock (OpenRecent)
            {
                long now = Environment.TickCount64;
                while (OpenRecent.Count > 0 && now - OpenRecent.Peek() > 60_000) OpenRecent.Dequeue();
                if (OpenRecent.Count >= 500) throw new InvalidOperationException("Number of requests exceeded limit");
                OpenRecent.Enqueue(now);
            }
        }
        var req = new HttpRequestMessage(new HttpMethod(method), uri);
        string? contentType = null;
        if (!string.IsNullOrEmpty(headersJson))
            foreach (var h in JsonDocument.Parse(headersJson).RootElement.EnumerateObject())
            {
                var value = h.Value.ValueKind == JsonValueKind.String ? h.Value.GetString() ?? "" : h.Value.ToString();
                if (h.Name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)) { contentType = value; continue; }
                if (h.Name.StartsWith("Roblox-", StringComparison.OrdinalIgnoreCase) || h.Name.Equals("Host", StringComparison.OrdinalIgnoreCase)) continue;
                req.Headers.TryAddWithoutValidation(h.Name, value);
            }
        if (body is not null && method is not ("GET" or "HEAD"))
        {
            req.Content = new StringContent(body, Encoding.UTF8);
            req.Content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.TryParse(contentType ?? (api ? "application/json" : "application/json"), out var ct) ? ct : null;
        }
        if (!api) req.Headers.UserAgent.ParseAdd("Roblox/Linux");
        long id = Interlocked.Increment(ref _httpNext);
        HttpPending[id] = SendAsync(api ? ApiHttp : OpenHttp, req);
        return id;
    }

    static async Task<HttpAnswer> SendAsync(HttpClient client, HttpRequestMessage req)
    {
        try
        {
            using var res = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var h in res.Headers.Concat(res.Content.Headers)) headers[h.Key.ToLowerInvariant()] = string.Join(", ", h.Value);
            await using var stream = await res.Content.ReadAsStreamAsync();
            var buffer = new MemoryStream();
            var chunk = new byte[81920]; int n;
            while ((n = await stream.ReadAsync(chunk)) > 0)
            {
                buffer.Write(chunk, 0, n);
                if (buffer.Length > 16 * 1024 * 1024) return new(false, 0, "", "", headers, "Response too large");
            }
            var text = Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
            return new((int)res.StatusCode is >= 200 and < 300, (int)res.StatusCode, res.ReasonPhrase ?? "", text, headers, null);
        }
        catch (TaskCanceledException) { return new(false, 0, "", "", new(), "HttpError: Timedout"); }
        catch (HttpRequestException e) { return new(false, 0, "", "", new(), e.Message.Contains("not allowed") ? e.Message : "HttpError: ConnectFail"); }
        catch (Exception e) { return new(false, 0, "", "", new(), "HttpError: " + e.GetType().Name); }
        finally { req.Dispose(); }
    }

    // false while pending; else the answer (removed once read).
    static HttpAnswer? PollHttp(long id, out bool pending)
    {
        pending = false;
        if (!HttpPending.TryGetValue(id, out var task)) return new(false, 0, "", "", new(), "HttpError: Unknown request");
        if (!task.IsCompleted) { pending = true; return null; }
        HttpPending.TryRemove(id, out _);
        return task.Result;
    }
}
