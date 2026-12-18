using Microsoft.AspNetCore.RateLimiting;
using System.Net;
using System.Threading.RateLimiting;

namespace Rbx.Api.Infrastructure;

// One client must not be able to spend the whole process on database work. A loop posting
// catalog/v1/catalog/items/details every few milliseconds took the site down for everyone: each of those requests runs
// several queries (the items, their creators' names, verified creators, the viewer's discount, lowest resale prices), so
// a few hundred a second exhaust the Postgres pool and every other request then fails to open a connection.
//
// Two per-IP token buckets answer 429 past their rate: one for everything, and a much tighter one for the expensive
// batch endpoints. The limits are per client address (CF-Connecting-IP behind Cloudflare), generous enough that a page
// load pulling a hundred files is untouched. The game server's own calls arrive on the tunnel (loopback, no proxy
// headers) and are never limited.
public static class RateLimits
{
    // Batch POSTs that fan out into several queries each. Matched on the path, which carries the same name whether the
    // call came to the site, to a client host (/_h/<host>/…) or to apis./avatar. (Program.cs matches these the same way.)
    static readonly string[] Expensive =
    [
        "catalog/items/details", "marketplace-items/v1/items/details", "get-profiles", "assets/batch",
        "thumbnails/v1/batch", "avatar-thumbnails", "widgets/hydrate", "items/details",
        "avatar/v1/avatar/render",   // open to signed-out callers; every new look is rendered and stored
    ];

    // Doubled slashes count as one: Program.cs collapses them after this check, so "items//details" reaches the same endpoint.
    public static bool IsExpensive(PathString path) =>
        path.Value is { } raw && System.Text.RegularExpressions.Regex.Replace(raw, "/{2,}", "/") is var p && Expensive.Any(e => p.Contains(e, StringComparison.OrdinalIgnoreCase));

    // The address the request is billed to: the real client behind Cloudflare, else the peer. Proxy headers are only
    // trusted from loopback (Caddy); an IPv6 client is billed by its /64.
    static string Client(HttpContext ctx) => Site.MarketLimiter.BillingIp(ctx);

    // The RCC over the SSH tunnel, and the process's own health checks, are not public traffic.
    // Caddy-proxied requests carry X-Forwarded-For, so direct-to-origin traffic through Caddy is still limited.
    static bool Exempt(HttpContext ctx) =>
        GameServerCaller.Is(ctx)
        || ctx.Connection.RemoteIpAddress is { } ip && IPAddress.IsLoopback(ip)
           && !ctx.Request.Headers.ContainsKey("CF-Connecting-IP") && !ctx.Request.Headers.ContainsKey("X-Forwarded-For");

    public static void Add(IServiceCollection services, IConfiguration cfg)
    {
        // Marketplace buckets + drop telemetry writer/detection (Site/Drops/DropTelemetry.cs).
        Site.MarketLimiter.Add(services);
        var window = TimeSpan.FromSeconds(Math.Max(1, cfg.GetValue("RateLimits:WindowSeconds", 10)));
        var all = Math.Max(1, cfg.GetValue("RateLimits:Requests", 600));
        var heavy = Math.Max(1, cfg.GetValue("RateLimits:ExpensiveRequests", 120));

        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.OnRejected = (ctx, _) =>
            {
                ctx.HttpContext.Response.Headers.RetryAfter = ((int)window.TotalSeconds).ToString();
                return ValueTask.CompletedTask;
            };
            o.GlobalLimiter = PartitionedRateLimiter.CreateChained(
                PartitionedRateLimiter.Create<HttpContext, string>(ctx => Exempt(ctx)
                    ? RateLimitPartition.GetNoLimiter("local")
                    : RateLimitPartition.GetFixedWindowLimiter("all:" + Client(ctx), _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = all, Window = window, QueueLimit = 0,
                    })),
                PartitionedRateLimiter.Create<HttpContext, string>(ctx => Exempt(ctx) || !IsExpensive(ctx.Request.Path)
                    ? RateLimitPartition.GetNoLimiter("cheap")
                    : RateLimitPartition.GetFixedWindowLimiter("heavy:" + Client(ctx), _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = heavy, Window = window, QueueLimit = 0,
                    })));
        });
    }
}
