using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// Site-wide maintenance switch, toggled from the Safety Toolbox. The state lives in the uploads directory so it survives
// deploys and restarts.
public sealed class MaintenanceMode
{
    public sealed record State(bool Enabled, DateTime? Since, long? By);

    readonly string file;
    readonly object gate = new();
    volatile State state;

    public MaintenanceMode(IConfiguration cfg, ILogger<MaintenanceMode> log)
    {
        var dir = Path.GetFullPath(cfg["Uploads:Dir"] ?? Path.Combine(AppContext.BaseDirectory, "uploads"));
        file = Path.Combine(dir, "maintenance.json");
        try { state = File.Exists(file) ? JsonSerializer.Deserialize<State>(File.ReadAllText(file)) ?? Off : Off; }
        catch (Exception e) { log.LogWarning(e, "maintenance state unreadable, starting with maintenance off"); state = Off; }
        if (state.Enabled) log.LogWarning("maintenance mode is ON (since {Since})", state.Since);
    }

    static readonly State Off = new(false, null, null);
    public State Current => state;

    public State Set(bool enabled, long by)
    {
        lock (gate)
        {
            var next = enabled ? state.Enabled ? state : new State(true, DateTime.UtcNow, by) : Off;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var tmp = file + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(next));
            File.Move(tmp, file, overwrite: true);
            return state = next;
        }
    }

    // Reachable by everyone during maintenance: the toolbox, the offline page's own assets, and the main site's sign-in
    // (staff sign in there to get past the offline page). Logged-out visitors may also call the public APIs the sign-in
    // page needs; signed-in non-staff get nothing.
    static bool AlwaysOpen(PathString p) =>
        p.StartsWithSegments("/__admin") || p.StartsWithSegments("/health") || p.StartsWithSegments("/brand")
        || p.Value is "/login" or "/newlogin" or "/favicon.ico" or "/robots.txt"
        || p.StartsWithSegments("/auth/discord")
        || p.StartsWithSegments("/v2/login") || p.StartsWithSegments("/_h/auth/v2/login")
        || p.StartsWithSegments("/v2/logout") || p.StartsWithSegments("/_h/auth/v2/logout");

    static bool SignInSupport(PathString p) =>
        p.StartsWithSegments("/cdn") || p.StartsWithSegments("/js") || p.StartsWithSegments("/css") || p.StartsWithSegments("/fonts")
        || p.StartsWithSegments("/images") || p.StartsWithSegments("/pages") || p.StartsWithSegments("/_h")
        || p.StartsWithSegments("/v1") || p.StartsWithSegments("/v2");

    // Game servers reach the API over the tunnel on loopback; public traffic comes through Cloudflare.
    static bool Internal(HttpContext ctx) => Rbx.Api.Infrastructure.GameServerCaller.Is(ctx);

    static string? page;
    static string Page(IConfiguration cfg) => page ??= OfflinePage(cfg);

    static string? template;
    static readonly System.Text.RegularExpressions.Regex StatusLine = new("<div class=\"maintenance-status\">.*?</div>", System.Text.RegularExpressions.RegexOptions.Singleline);

    // The edited roblox.com offline.html. Its last line points to the Discord server, or is statusHtml when one is given.
    public static string OfflinePage(IConfiguration cfg, string? statusHtml = null)
    {
        var html = template ??= File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Site", "maintenance", "offline.html"));
        if (statusHtml is not null) return StatusLine.Replace(html, "<div class=\"maintenance-status\">" + statusHtml.Replace("$", "$$") + "</div>", 1);
        return html.Replace("[[DISCORD]]", WebUtility.HtmlEncode(cfg["Discord:InviteUrl"] ?? EconomyController.DefaultInvite));
    }

    public static void Use(WebApplication app) => app.Use(async (ctx, next) =>
    {
        var mm = ctx.RequestServices.GetRequiredService<MaintenanceMode>();
        var path = ctx.Request.Path;
        if (!mm.Current.Enabled || AlwaysOpen(path) || Internal(ctx)) { await next(); return; }
        var me = ctx.CurrentUserOrNull();
        if (me is null && SignInSupport(path)) { await next(); return; }
        if (me is not null && await ctx.RequestServices.GetRequiredService<AppDb>().Users.AsNoTracking().AnyAsync(u => u.Id == me.Id && u.IsAdmin))
        { await next(); return; }

        ctx.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        ctx.Response.Headers.RetryAfter = "60";
        ctx.Response.Headers.CacheControl = "no-store";
        var api = path.StartsWithSegments("/_h") || path.StartsWithSegments("/v1") || path.StartsWithSegments("/v2")
            || !(HttpMethods.IsGet(ctx.Request.Method) || HttpMethods.IsHead(ctx.Request.Method));
        if (api) await ctx.Response.WriteAsJsonAsync(new { errors = new[] { new { code = 0, message = "Ryzon is down for maintenance. Please try again later." } } });
        else { ctx.Response.ContentType = "text/html; charset=utf-8"; await ctx.Response.WriteAsync(Page(app.Configuration)); }
    });
}
