using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Infrastructure;

public record CurrentUser(long Id, string Username, string DisplayName, bool IsUnder13, string Csrf, string TokenHash);


public class SessionService(AppDb db)
{
    public const string CookieName = "rbx_session";
    public const string AdminCookieName = "rbx_admin";
    
    public const string ClientCookieName = ".ROBLOSECURITY";
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);

    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    public async Task<(string Token, Session Session)> CreateAsync(long userId)
    {
        var token = Base64Url(RandomNumberGenerator.GetBytes(32));
        var s = new Session { TokenHash = Hash(token), UserId = userId, Csrf = Base64Url(RandomNumberGenerator.GetBytes(16)), ExpiresAt = DateTime.UtcNow + Lifetime };
        db.Sessions.Add(s);
        await db.SaveChangesAsync();
        return (token, s);
    }

    public async Task<CurrentUser?> LookupAsync(string? token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 200) return null;
        var h = Hash(token);
        if (SessionCache.Session(h) is { } known) return known.User;
        var s = await db.Sessions.AsNoTracking().Include(x => x.User).FirstOrDefaultAsync(x => x.TokenHash == h);
        var user = s is null || s.ExpiresAt < DateTime.UtcNow ? null : new CurrentUser(s.User.Id, s.User.Username, s.User.DisplayName, s.User.IsUnder13, s.Csrf, h);
        SessionCache.Remember(h, user, s?.ExpiresAt);
        return user;
    }

    // For tickets a session handed out (launch tickets, Quick Login approvals, Studio codes): is that session still there?
    public Task<bool> LiveAsync(string? tokenHash, long userId) =>
        db.Sessions.AnyAsync(x => x.TokenHash == tokenHash && x.UserId == userId && x.ExpiresAt > DateTime.UtcNow);

    public async Task EndAsync(string tokenHash)
    {
        await db.Sessions.Where(x => x.TokenHash == tokenHash).ExecuteDeleteAsync();
        SessionCache.Clear();
    }

    static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}





// What the session middleware reads on every request, kept for a few seconds: a page load makes a few hundred requests,
// and each one looked up its session, checked the account's moderation and stamped LastOnlineAt. Sessions don't change
// once made, only end, and everything that ends one or moderates an account calls Clear, so the cache never outlives
// a sign-out, a password reset or a ban; anything else (a new display name) shows within SessionCache.For.
public static class SessionCache
{
    public static readonly TimeSpan For = TimeSpan.FromSeconds(5);
    public sealed record Known(CurrentUser? User);
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (Known Value, DateTime Until)> Sessions = new();
    static readonly System.Collections.Concurrent.ConcurrentDictionary<long, (bool Value, DateTime Until)> Moderation = new();
    static readonly System.Collections.Concurrent.ConcurrentDictionary<long, DateTime> Touched = new();

    public static Known? Session(string tokenHash) =>
        Sessions.TryGetValue(tokenHash, out var e) && e.Until > DateTime.UtcNow ? e.Value : null;

    public static void Remember(string tokenHash, CurrentUser? user, DateTime? expires)
    {
        var until = DateTime.UtcNow + For;
        if (expires is { } x && x < until) until = x;
        Trim(Sessions);
        Sessions[tokenHash] = (new Known(user), until);
    }

    public static bool? Moderated(long userId) =>
        Moderation.TryGetValue(userId, out var e) && e.Until > DateTime.UtcNow ? e.Value : null;

    public static bool Moderated(long userId, bool pending)
    {
        Trim(Moderation);
        Moderation[userId] = (pending, DateTime.UtcNow + For);
        return pending;
    }

    // LastOnlineAt is only written when it is a minute old; this skips asking while it is known to be fresh.
    public static bool TouchDue(long userId, DateTime cutoff)
    {
        if (Touched.TryGetValue(userId, out var at) && at >= cutoff) return false;
        if (Touched.Count > 50_000) Touched.Clear();
        Touched[userId] = DateTime.UtcNow;
        return true;
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> SessionTouched = new();

    public static bool SessionTouchDue(string tokenHash, DateTime cutoff)
    {
        if (SessionTouched.TryGetValue(tokenHash, out var at) && at >= cutoff) return false;
        if (SessionTouched.Count > 50_000) SessionTouched.Clear();
        SessionTouched[tokenHash] = DateTime.UtcNow;
        return true;
    }

    public static void Clear()
    {
        Sessions.Clear();
        Moderation.Clear();
    }

    static void Trim<TKey, TValue>(System.Collections.Concurrent.ConcurrentDictionary<TKey, (TValue Value, DateTime Until)> d) where TKey : notnull
    {
        if (d.Count < 20_000) return;
        var now = DateTime.UtcNow;
        foreach (var kv in d) if (kv.Value.Until <= now) d.TryRemove(kv.Key, out _);
        if (d.Count >= 20_000) d.Clear();
    }
}

public partial class SessionMiddleware(RequestDelegate next)
{
    public const string ItemKey = "rbx.user";

    public async Task InvokeAsync(HttpContext ctx, SessionService sessions, AppDb db, TimeProvider clock)
    {
        // Studio's calls carry its sign-in as a bearer token (Infrastructure/StudioTokens.cs). Browsers never attach one by
        // themselves, so a bearer call needs no CSRF token.
        var auth = ctx.Request.Headers.Authorization.ToString();
        var bearer = auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) && !ctx.Request.Path.StartsWithSegments("/__admin")
            ? StudioTokens.Session(ctx.RequestServices.GetRequiredService<IConfiguration>(), auth[7..].Trim()) : null;
        var user = bearer is not null ? await sessions.LookupAsync(bearer) : null;
        if (user is null) bearer = null;
        // The Safety Toolbox's own sign-in (two-step passed) wins over the main site's .domain cookie on /__admin.
        if (ctx.Request.Path.StartsWithSegments("/__admin"))
            foreach (var token in CookieValues(ctx, SessionService.AdminCookieName)) { if (user is not null) break; user = await sessions.LookupAsync(token); }
        foreach (var token in CookieValues(ctx, SessionService.CookieName)) { if (user is not null) break; user = await sessions.LookupAsync(token); }
        if (!ctx.Request.Path.StartsWithSegments("/__admin"))
            foreach (var token in CookieValues(ctx, SessionService.ClientCookieName)) { if (user is not null) break; user = await sessions.LookupAsync(token); }
        if (user is not null)
        {
            var endpoint = ctx.GetEndpoint();
            if (endpoint?.Metadata.GetMetadata<AllowModeratedAccountAttribute>() is null
                && (SessionCache.Moderated(user.Id) ?? SessionCache.Moderated(user.Id,
                    await AccountModeration.Pending(db, user.Id, clock.GetUtcNow().UtcDateTime).AnyAsync(ctx.RequestAborted))))
            {
                ctx.Response.Headers.CacheControl = "no-store";
                var action = endpoint?.Metadata.GetMetadata<ControllerActionDescriptor>();
                if ((HttpMethods.IsGet(ctx.Request.Method) || HttpMethods.IsHead(ctx.Request.Method))
                    && !ctx.Request.Path.StartsWithSegments("/__admin")
                    && (action?.ControllerName == "Live2026" || ctx.Request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase)))
                {
                    ctx.Response.Redirect("/not-approved");
                    return;
                }

                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                await ctx.Response.WriteAsJsonAsync(ApiErrorEnvelope.One(3, "The account is restricted."), ctx.RequestAborted);
                return;
            }

            ctx.Items[ItemKey] = user;
            
            var cutoff = DateTime.UtcNow.AddMinutes(-1);
            if (SessionCache.TouchDue(user.Id, cutoff))
                await db.Users.Where(u => u.Id == user.Id && (u.LastOnlineAt == null || u.LastOnlineAt < cutoff))
                    .ExecuteUpdateAsync(s => s.SetProperty(u => u.LastOnlineAt, DateTime.UtcNow));
            // The session's last use and address, for Settings › Security's session list: at most once a minute per session.
            if (SessionCache.SessionTouchDue(user.TokenHash, cutoff))
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    UPDATE sessions SET "LastSeenAt" = now(), "Ip" = {Site.Security.SecurityStore.Ip(ctx)}, "UserAgent" = COALESCE("UserAgent", {Site.Security.SecurityStore.Agent(ctx)})
                    WHERE "TokenHash" = {user.TokenHash} AND ("LastSeenAt" IS NULL OR "LastSeenAt" < {cutoff})
                    """, ctx.RequestAborted);
        }

        var write = !(HttpMethods.IsGet(ctx.Request.Method) || HttpMethods.IsHead(ctx.Request.Method) || HttpMethods.IsOptions(ctx.Request.Method));
        
        var exempt = ctx.Request.Path.Equals(new PathString("/_h/apis/platform-chat-api/v1/get-chat-moderation-statuses"), StringComparison.OrdinalIgnoreCase)
            || ctx.Request.Headers.UserAgent.ToString().StartsWith("Roblox/", StringComparison.OrdinalIgnoreCase)
            || ctx.Request.Path.StartsWithSegments("/_h/metrics") || ctx.Request.Path.StartsWithSegments("/_h/assetgame")
            || ctx.Request.Path.StartsWithSegments("/_h/apis/product-experimentation-platform")
            || ctx.Request.Path.StartsWithSegments("/_h/apis/user-profile-api/v1/user/profiles/get-profiles")
            || ctx.Request.Path.Equals(new PathString("/_h/groups/v1/groups/policies"), StringComparison.OrdinalIgnoreCase)
            || ctx.Request.Path.Equals(new PathString("/_h/apis/profile-platform-api/v1/profiles/get"), StringComparison.OrdinalIgnoreCase)
            
            || ctx.Request.Path.StartsWithSegments("/_h/apis/browser-tracker-api/device/initialize")
            || ctx.Request.Path.StartsWithSegments("/_h/apis/experience-signals-ingest")
            || ctx.Request.Path.StartsWithSegments("/_h/ecsv2")
            || ctx.Request.Path.StartsWithSegments("/_h/apis/profile-insights-api/v1/multiProfileInsights") 
            || ctx.Request.Path.StartsWithSegments("/_h/apis/marketplace-widgets/v1/widgets/hydrate")   
            || ctx.Request.Path.StartsWithSegments("/_h/apis/validate-machine")        
            || ctx.Request.Path.StartsWithSegments("/_h/assetdelivery/v1/assets/batch") 
            
            || Rbx.Api.Site.GameServicesController.IsLookup(ctx.Request.Path)
            || ctx.Request.Path.StartsWithSegments("/_h/thumbnails/v1/measurements")
            || ctx.Request.Path.StartsWithSegments("/_h/thumbnails/v1/batch") 
            || ctx.Request.Path.StartsWithSegments("/_h/apis/beacon-api")                                                                  
            || ctx.Request.Path.StartsWithSegments("/_h/apis/account-security-service/v1/metrics")             
            || ctx.Request.Path.StartsWithSegments("/_h/presence")                    
            || ctx.Request.Path.StartsWithSegments("/_h/apis/user-heartbeats-api")
            || ctx.Request.Path.StartsWithSegments("/_h/gamejoin")                    
            || ctx.Request.Path.StartsWithSegments("/_h/avatar/v1/avatar/render");   
        if (write && !exempt && bearer is null && user is not null && !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(ctx.Request.Headers["x-csrf-token"].ToString()), Encoding.UTF8.GetBytes(user.Csrf)))
        {
            ctx.Response.StatusCode = 403;
            ctx.Response.Headers["x-csrf-token"] = user.Csrf;
            await ctx.Response.WriteAsJsonAsync(ApiErrorEnvelope.One(0, "Token Validation Failed"));
            return;
        }
        await next(ctx);
    }
}

public partial class SessionMiddleware
{
    // Every value the browser sent under a cookie name: a cookie set for .<domain> and one set for this host can both
    // arrive under the same name, so the one that is valid here may not be the first.
    static IEnumerable<string> CookieValues(HttpContext ctx, string name)
    {
        var seen = 0;
        foreach (var header in ctx.Request.Headers.Cookie)
            foreach (var part in (header ?? "").Split(';'))
            {
                var eq = part.IndexOf('=');
                if (eq <= 0 || !part.AsSpan(0, eq).Trim().SequenceEqual(name)) continue;
                var value = part[(eq + 1)..].Trim();
                if (value.Length == 0) continue;
                if (++seen > 4) yield break;
                yield return Uri.UnescapeDataString(value);
            }
    }
}

public static class HttpContextUserExtensions
{
    public static CurrentUser? CurrentUserOrNull(this HttpContext ctx) => ctx.Items[SessionMiddleware.ItemKey] as CurrentUser;
    public static CurrentUser RequireUser(this HttpContext ctx) => ctx.CurrentUserOrNull() ?? throw ApiException.Unauthorized();
}


// Sign-in attempts per account and per client address. An attempt is counted before the password is checked, so parallel
// guesses each see the ones before them.
public class LoginLimiter
{
    readonly Dictionary<string, (int N, DateTime Start)> _m = new(StringComparer.OrdinalIgnoreCase);
    readonly object _lock = new();
    public int Max { get; init; } = 5;
    public int MaxPerClient { get; init; } = 30;
    public TimeSpan Window { get; init; } = TimeSpan.FromMinutes(1);

    // False once the account's (or the client's) attempts for this window are spent.
    // Names are at most 20 characters; a longer one is refused so that callers can't fill memory with keys.
    public bool Take(string username) => username.Length <= 100 && Count("user:" + username, Max);
    public bool TakeClient(string? ip) => Count("ip:" + ip, MaxPerClient);
    public void Reset(string username) { lock (_lock) _m.Remove("user:" + username); }
    // A right password gives its own attempt back, not the client's wrong ones.
    public void RefundClient(string? ip) { lock (_lock) if (_m.TryGetValue("ip:" + ip, out var e) && e.N > 0) _m["ip:" + ip] = (e.N - 1, e.Start); }

    bool Count(string key, int max)
    {
        lock (_lock)
        {
            var now = DateTime.UtcNow;
            if (_m.Count > 50_000) foreach (var old in _m.Where(p => now - p.Value.Start >= Window).Select(p => p.Key).ToList()) _m.Remove(old);
            var e = _m.TryGetValue(key, out var v) && now - v.Start < Window ? v : (N: 0, Start: now);
            if (e.N >= max) return false;
            _m[key] = (e.N + 1, e.Start);
            return true;
        }
    }
}
