using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace Rbx.Api.Infrastructure;

// Studio's sign-in page on the game domain (Live2026Controller.StudioSignIn) is Roblox's own login page and has no
// Turnstile widget. Serving it hands the browser a short-lived pass (an HttpOnly cookie on that host only); a login
// on the game domain that carries a live pass is not asked for a Turnstile token (AuthController.Login). Wrong
// passwords are still limited per username (LoginLimiter), 2-step verification still applies, and each pass allows
// only a few attempts.
public static class StudioSignInPass
{
    public const string CookieName = "rz_studio_signin";
    static readonly TimeSpan Life = TimeSpan.FromMinutes(15);
    const int MaxUses = 10;
    const int MaxLive = 20000;

    sealed class Pass { public DateTime Until; public int Uses; }
    static readonly ConcurrentDictionary<string, Pass> Live = new();

    public static void Issue(HttpContext ctx)
    {
        var now = DateTime.UtcNow;
        foreach (var kv in Live) if (kv.Value.Until < now) Live.TryRemove(kv.Key, out _);
        if (Live.Count >= MaxLive) return;
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        Live[token] = new Pass { Until = now + Life };
        ctx.Response.Cookies.Append(CookieName, token, new CookieOptions
        {
            HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = "/", MaxAge = Life,
        });
    }

    // Counts one use. True while the pass is live and has uses left.
    public static bool Use(HttpContext ctx)
    {
        var token = ctx.Request.Cookies[CookieName];
        if (string.IsNullOrEmpty(token) || !Live.TryGetValue(token, out var pass)) return false;
        if (pass.Until < DateTime.UtcNow) { Live.TryRemove(token, out _); return false; }
        return Interlocked.Increment(ref pass.Uses) <= MaxUses;
    }
}
