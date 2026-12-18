namespace Rbx.Api.Infrastructure;

public sealed class ClientDomainMiddleware(RequestDelegate next, IConfiguration config)
{
    const string RootPage = "<!doctype html><meta charset=\"utf-8\"><body>hi u found the game server domain good boy</body>";

    public static bool MatchesHost(string host, string? domain) =>
        !string.IsNullOrEmpty(domain) && (host.Equals(domain, StringComparison.OrdinalIgnoreCase)
            || host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase));

    public async Task InvokeAsync(HttpContext context)
    {
        var domain = config["Site:ClientDomain"];
        var host = context.Request.Host.Host;
        if (!MatchesHost(host, domain))
        {
            await next(context);
            return;
        }

        var path = context.Request.Path.Value?.TrimEnd('/') ?? "";
        if (path.Equals("/signup", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/CreateAccount", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/account/signupredir", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        if (path.Length == 0 && (host.Equals(domain, StringComparison.OrdinalIgnoreCase)
            || host.Equals("www." + domain, StringComparison.OrdinalIgnoreCase))
            && (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)))
        {
            context.Response.ContentType = "text/html; charset=utf-8";
            context.Response.Headers.CacheControl = "no-store";
            await context.Response.WriteAsync(RootPage);
            return;
        }

        await next(context);
    }
}
