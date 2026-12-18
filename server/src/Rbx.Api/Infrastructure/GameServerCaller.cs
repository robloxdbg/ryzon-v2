using System.Net;

namespace Rbx.Api.Infrastructure;

// Whether a request came from the game server machine. The RCC reaches Kestrel directly over the SSH tunnel (loopback, no
// proxy headers). Public traffic always passes through Caddy, which reaches Kestrel on loopback too but always adds
// X-Forwarded-For, and through Cloudflare, which adds CF-Connecting-IP. Checking only for CF-Connecting-IP would trust
// anyone who reaches Caddy on the origin's address without going through Cloudflare.
public static class GameServerCaller
{
    public static bool Is(HttpContext ctx) =>
        ctx.Connection.RemoteIpAddress is { } ip && IPAddress.IsLoopback(ip)
        && !ctx.Request.Headers.ContainsKey("CF-Connecting-IP")
        && !ctx.Request.Headers.ContainsKey("X-Forwarded-For")
        && !ctx.Request.Headers.ContainsKey("X-Forwarded-Host")
        && !ctx.Request.Headers.ContainsKey("Forwarded")
        && !ctx.Request.Headers.ContainsKey("Via");
}
