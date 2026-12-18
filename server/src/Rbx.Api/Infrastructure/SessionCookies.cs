namespace Rbx.Api.Infrastructure;

// The session cookies, and the accounts the browser has signed in to (Roblox's account switcher).
//
// Roblox keeps the signed-in accounts in an encrypted blob that the page stores in localStorage (RBXASBlob). Here the
// session tokens stay in an HttpOnly cookie, rbx_accounts, so page scripts never see them; the blob handed to the page
// is only a marker that account switching is in use.
public static class SessionCookies
{
    public const string AccountsCookie = "rbx_accounts";
    // Roblox's limit: five accounts per browser, the active one included.
    public const int MaxAccounts = 5;

    static string? Domain(HttpContext ctx)
    {
        var cfg = ctx.RequestServices.GetRequiredService<IConfiguration>();
        var host = ctx.Request.Host.Host;
        var domains = (cfg["Site:Domains"] ?? cfg["Site:Domain"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var d in domains)
            if (host.Equals(d, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase)) return "." + d;
        return null;
    }

    public static CookieOptions Options(HttpContext ctx, DateTime? expires) => new()
    {
        Domain = Domain(ctx), HttpOnly = true, SameSite = SameSiteMode.Lax, Path = "/", Expires = expires,
        Secure = ctx.RequestServices.GetRequiredService<IConfiguration>().GetValue("Cookies:Secure", true),
    };

    static CookieOptions ClientOptions(string domain, DateTime? expires) => new()
    {
        Domain = domain, HttpOnly = true, SameSite = SameSiteMode.Lax, Path = "/", Expires = expires, Secure = true,
    };

    // Makes token the browser's active session (the site cookie, and the game client's cookie where it applies).
    public static void SetActive(HttpContext ctx, string token, DateTime expires, bool desktopRedemption = false)
    {
        ctx.Response.Cookies.Append(SessionService.CookieName, token, Options(ctx, expires));
        var cfg = ctx.RequestServices.GetRequiredService<IConfiguration>();
        if (ClientAuthentication.CookieDomain(ctx.Request, cfg, desktopRedemption) is { } domain)
            ctx.Response.Cookies.Append(SessionService.ClientCookieName, token, ClientOptions(domain, expires));
    }

    public static void ClearActive(HttpContext ctx)
    {
        ctx.Response.Cookies.Delete(SessionService.CookieName, Options(ctx, null));
        var cfg = ctx.RequestServices.GetRequiredService<IConfiguration>();
        if (ClientAuthentication.CookieDomain(ctx.Request, cfg, includeWebsiteHost: true) is { } domain)
            ctx.Response.Cookies.Delete(SessionService.ClientCookieName, ClientOptions(domain, null));
    }

    // The remembered session tokens, newest first.
    public static List<string> Remembered(HttpContext ctx) =>
        (ctx.Request.Cookies[AccountsCookie] ?? "").Split('.', StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Length is > 0 and <= 200).Distinct().Take(MaxAccounts * 2).ToList();

    public static void WriteRemembered(HttpContext ctx, IEnumerable<string> tokens)
    {
        var list = tokens.Distinct().Take(MaxAccounts).ToList();
        if (list.Count == 0) ctx.Response.Cookies.Delete(AccountsCookie, Options(ctx, null));
        else ctx.Response.Cookies.Append(AccountsCookie, string.Join('.', list), Options(ctx, DateTime.UtcNow + SessionService.Lifetime));
    }

    // Signing in adds an account to the browser: the session it starts joins the remembered list, along with the session
    // that was active before it, so the account switcher can go back to it. A second sign-in to the same account
    // replaces that account's old session. Over the limit, the oldest account is dropped.
    public static async Task SignedIn(HttpContext ctx, SessionService sessions, string token, long userId)
    {
        var previous = ctx.Request.Cookies[SessionService.CookieName];
        var candidates = new List<string> { token };
        if (!string.IsNullOrEmpty(previous) && previous != token) candidates.Add(previous);
        candidates.AddRange(Remembered(ctx));
        var kept = new List<string>(); var users = new HashSet<long> { userId };
        kept.Add(token);
        foreach (var t in candidates.Skip(1).Distinct())
        {
            if (await sessions.LookupAsync(t) is not { } u || !users.Add(u.Id)) continue;
            kept.Add(t);
            if (kept.Count == MaxAccounts) break;
        }
        WriteRemembered(ctx, kept);
    }

    // Starts a session for userId and makes it the active one, remembering the account for switching.
    // twoStep: the sign-in passed a two-step code (recorded on the session; the Safety Toolbox requires it).
    public static async Task StartAsync(HttpContext ctx, SessionService sessions, long userId, bool desktopRedemption = false, bool twoStep = false)
    {
        var (token, s) = await sessions.CreateAsync(userId);
        await Site.Security.SecurityStore.StampSessionAsync(ctx.RequestServices.GetRequiredService<Data.AppDb>(), ctx, s.TokenHash, twoStep);
        SetActive(ctx, token, s.ExpiresAt, desktopRedemption);
        await SignedIn(ctx, sessions, token, userId);
        ctx.Response.Headers["x-csrf-token"] = s.Csrf;
    }
}
