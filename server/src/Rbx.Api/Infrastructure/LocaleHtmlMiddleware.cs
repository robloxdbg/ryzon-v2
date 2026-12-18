using System.Text;
using System.Text.RegularExpressions;
namespace Rbx.Api.Infrastructure;

                                                                                                                                     
public partial class LocaleHtmlMiddleware(RequestDelegate next)
{
    public const string BundlePatchVersion = "ryzon-chat-members-20261201-4";
    // Derived from the deployed assembly so a release always mints new asset URLs;
    // a hardcoded version left browsers and the edge on stale JS for a week.
    static string AssetVersion => Rbx.Api.Site.SiteRewrite.Stamp;
    static readonly string DiscordAssets = "<link rel=\"stylesheet\" href=\"/brand/discord.css?v=" + AssetVersion + "\"><script src=\"/brand/discord.js?v=" + AssetVersion + "\" defer></script>";
    [GeneratedRegex("(?<=src=[\"'])(?:https://js\\.rbxcdn\\.com|/cdn/js)/8572bd95fd1c3e96b8ed7e644153460692e84098198b183a1c201a0f1e390bef-GroupDetails\\.js(?:\\?[^\"']*)?")]
    private static partial Regex GroupChunk();

    static bool IsAuthPage(PathString path) =>
        path == "/" || path.StartsWithSegments("/login") || path.StartsWithSegments("/signup") || path.StartsWithSegments("/CreateAccount");

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path;
        var htmlPage = path.StartsWithSegments("/communities") || path == "/" || path.StartsWithSegments("/home")
            || IsAuthPage(path);
        if (!htmlPage) { await next(context); return; }

        var original = context.Response.Body;
        await using var buffered = new MemoryStream(); context.Response.Body = buffered;
        try
        {
            await next(context); buffered.Position = 0;
            if (context.Response.ContentType?.Contains("text/html", StringComparison.OrdinalIgnoreCase) == true)
            {
                var html = await new StreamReader(buffered, Encoding.UTF8, leaveOpen:true).ReadToEndAsync();
                html = GroupChunk().Replace(html, "/brand/GroupDetails.ryzon.js?v=" + AssetVersion);
                if (!html.Contains("/brand/discord.js") && html.Contains("</body>"))
                    html = html.Replace("</body>", DiscordAssets + "</body>");
                context.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
                var bytes = Encoding.UTF8.GetBytes(html); context.Response.ContentLength = bytes.Length;
                await original.WriteAsync(bytes);
            }
            else await buffered.CopyToAsync(original);
        }
        finally { context.Response.Body = original; }
    }
}
