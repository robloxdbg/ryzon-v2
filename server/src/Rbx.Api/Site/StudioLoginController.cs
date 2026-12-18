using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// Studio's sign-in, as Roblox does it: Studio reads apis.<domain>/oauth/.well-known/openid-configuration, opens the
// browser on the authorize endpoint with PKCE, and the browser hands the code back to Studio (roblox-studio-auth:/ or a
// loopback port). The code is exchanged for tokens: the access token carries a new session of the signed-in account
// (Infrastructure/StudioTokens.cs), the refresh token is that session, and .ROBLOSECURITY is set for Studio's
// cookie-based calls. Studio is a first-party client, so a signed-in account is sent straight back, as on Roblox.
[ApiController]
public class StudioLoginController(AppDb db, IConfiguration config, SessionService sessions) : ControllerBase
{
    sealed record Grant(long UserId, string Session, string RedirectUri, string? Challenge, string? Method, string? Nonce, string ClientId, DateTime Until);
    static readonly ConcurrentDictionary<string, Grant> Grants = new();
    static readonly TimeSpan CodeLife = TimeSpan.FromMinutes(5);
    // Authorize requests waiting for the user to sign in (id -> original query string).
    static readonly ConcurrentDictionary<string, (string Query, DateTime Until)> Parked = new();
    static readonly TimeSpan ParkLife = TimeSpan.FromMinutes(15);

    string SiteDomain
    {
        get
        {
            var host = Request.Host.Host;
            // Every configured site domain, including the client domain (ryzonx.xyz) that Studio talks to; a host outside
            // them all would otherwise come back whole and be prefixed again (apis.apis.ryzonx.xyz).
            var domains = new[] { config["Site:Domain"], config["Site:ClientDomain"], config["Site:Domains"], config["Site:Aliases"] }
                .SelectMany(v => (v ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
            var match = domains.FirstOrDefault(d => host.Equals(d, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase));
            if (match is not null) return match;
            // Unknown host: drop a leading service label so apis.<domain> never becomes apis.apis.<domain>.
            var dot = host.IndexOf('.');
            return dot > 0 && host.IndexOf('.', dot + 1) > 0 ? host[(dot + 1)..] : host;
        }
    }
    string Issuer => $"https://apis.{SiteDomain}/oauth/";

    [HttpGet("/oauth/.well-known/openid-configuration")]
    [HttpGet("/_h/{service}/oauth/.well-known/openid-configuration")]
    public IActionResult Discovery()
    {
        var b = $"https://apis.{SiteDomain}/oauth";
        return Ok(new
        {
            issuer = Issuer,
            authorization_endpoint = $"{b}/v1/authorize",
            token_endpoint = $"{b}/v1/token",
            introspection_endpoint = $"{b}/v1/token/introspect",
            revocation_endpoint = $"{b}/v1/token/revoke",
            resources_endpoint = $"{b}/v1/token/resources",
            userinfo_endpoint = $"{b}/v1/userinfo",
            jwks_uri = $"{b}/v1/certs",
            registration_endpoint = $"https://create.{SiteDomain}/dashboard/credentials",
            service_documentation = $"https://create.{SiteDomain}/docs/reference/cloud",
            scopes_supported = new[] { "openid", "profile", "email", "verification", "credentials", "age", "premium", "roles" },
            response_types_supported = new[] { "none", "code" },
            subject_types_supported = new[] { "public" },
            id_token_signing_alg_values_supported = new[] { "ES256" },
            claims_supported = new[] { "sub", "type", "iss", "aud", "exp", "iat", "nonce", "name", "nickname", "preferred_username", "created_at", "profile", "picture", "email", "email_verified", "verified", "age_bracket", "premium", "roles", "internal_user" },
            token_endpoint_auth_methods_supported = new[] { "none", "client_secret_post", "client_secret_basic" },
            code_challenge_methods_supported = new[] { "S256" },
        });
    }

    // Studio's own redirect targets: its protocol handler, or a port on this machine.
    static bool StudioTarget(string? redirectUri, out Uri target) =>
        Uri.TryCreate(redirectUri, UriKind.Absolute, out target!)
        // ryzonx-studio-auth-ryzonx: Studio builds before the environment-label patch (build_studio.py) add the site's
        // second host label to the scheme; their embedded sign-in still catches it in the web view.
        && (target.Scheme is "roblox-studio-auth" or "ryzonx-studio-auth" or "ryzonx-studio-auth-ryzonx"
            || (target.Scheme == "http" && target.IsLoopback));

    [HttpGet("/oauth/v1/authorize")]
    [HttpGet("/_h/{service}/oauth/v1/authorize")]
    public IActionResult Authorize([FromQuery(Name = "redirect_uri")] string? redirectUri, string? state, string? nonce,
        [FromQuery(Name = "client_id")] string? clientId, [FromQuery(Name = "code_challenge")] string? challenge,
        [FromQuery(Name = "code_challenge_method")] string? method, [FromQuery(Name = "response_type")] string? responseType)
    {
        // Back from sign-in: the request parked below continues as it arrived (once, while fresh).
        if (redirectUri is null && Request.Query["resume"].FirstOrDefault() is { Length: 32 } resume)
            return Parked.TryRemove(resume, out var parked) && parked.Until > DateTime.UtcNow
                ? Redirect("/oauth/v1/authorize" + parked.Query)
                : BadRequest(new { error = "invalid_request", error_description = "The sign-in request expired. Sign in from Studio again." });
        if (!StudioTarget(redirectUri, out var target))
            return BadRequest(new { error = "invalid_request", error_description = "redirect_uri is not Studio's" });
        if (responseType is not (null or "code")) return BadRequest(new { error = "unsupported_response_type" });
        if (challenge is not null && method is not (null or "S256")) return BadRequest(new { error = "invalid_request", error_description = "code_challenge_method must be S256" });
        var user = HttpContext.CurrentUserOrNull();
        if (user is null)
        {
            // Sign in on the site (its canonical host, the bare domain, where the page's API calls are same-origin), then
            // come back here. Roblox's login page (ReactLogin's aa()) sends a relative returnUrl that changes under
            // decodeURIComponent to "/" instead, and this query is full of escapes (redirect_uri, state), so the request is
            // parked here and the returnUrl carries only its id.
            foreach (var kv in Parked) if (kv.Value.Until < DateTime.UtcNow) Parked.TryRemove(kv.Key, out _);
            if (Parked.Count >= 20000) return StatusCode(503);
            var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
            Parked[id] = (Request.QueryString.Value ?? "", DateTime.UtcNow + ParkLife);
            return Redirect($"https://{SiteDomain}/login?returnUrl={Uri.EscapeDataString("/oauth/v1/authorize?resume=" + id)}");
        }
        foreach (var kv in Grants) if (kv.Value.Until < DateTime.UtcNow) Grants.TryRemove(kv.Key, out _);
        var code = StudioTokens.B64(RandomNumberGenerator.GetBytes(32));
        Grants[code] = new Grant(user.Id, user.TokenHash, redirectUri!, challenge, challenge is null ? null : "S256", nonce, clientId ?? "", DateTime.UtcNow + CodeLife);
        var sep = target.Query.Length > 0 ? "&" : "?";
        return Redirect($"{redirectUri}{sep}code={Uri.EscapeDataString(code)}" + (state is null ? "" : $"&state={Uri.EscapeDataString(state)}"));
    }

    [HttpPost("/oauth/v1/token")]
    [HttpPost("/_h/{service}/oauth/v1/token")]
    public async Task<IActionResult> Token()
    {
        var form = Request.HasFormContentType ? await Request.ReadFormAsync() : null;
        string? F(string k) => form?[k].FirstOrDefault();
        var grantType = F("grant_type") ?? "authorization_code";
        string sessionToken;
        long userId;
        string clientId = F("client_id") ?? "";
        string? nonce = null;
        if (grantType == "authorization_code")
        {
            var code = F("code");
            if (code is null || !Grants.TryRemove(code, out var g) || g.Until < DateTime.UtcNow) return Invalid("invalid_grant", "The code is invalid or expired.");
            if (F("redirect_uri") is { } r && r != g.RedirectUri) return Invalid("invalid_grant", "redirect_uri does not match.");
            if (g.Challenge is not null)
            {
                var verifier = F("code_verifier") ?? "";
                var hash = StudioTokens.B64(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
                if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(hash), Encoding.ASCII.GetBytes(g.Challenge)))
                    return Invalid("invalid_grant", "code_verifier does not match.");
            }
            // The browser session that asked is gone (password change, "sign out everywhere"): so is its code.
            if (!await sessions.LiveAsync(g.Session, g.UserId)) return Invalid("invalid_grant", "The code is invalid or expired.");
            userId = g.UserId;
            nonce = g.Nonce;
            if (clientId == "") clientId = g.ClientId;
            (sessionToken, _) = await sessions.CreateAsync(userId);
        }
        else if (grantType == "refresh_token")
        {
            sessionToken = F("refresh_token") ?? "";
            if (await sessions.LookupAsync(sessionToken) is not { } u) return Invalid("invalid_grant", "The refresh token is invalid.");
            userId = u.Id;
        }
        else return Invalid("unsupported_grant_type", "");

        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId);
        if (user is null) return Invalid("invalid_grant", "");
        var expires = await db.Sessions.AsNoTracking().Where(s => s.TokenHash == SessionService.Hash(sessionToken)).Select(s => s.ExpiresAt).FirstOrDefaultAsync();
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var exp = Math.Max(now + 60, new DateTimeOffset(DateTime.SpecifyKind(expires, DateTimeKind.Utc)).ToUnixTimeSeconds());
        var claims = Claims(user, clientId, now, exp);
        var access = StudioTokens.Sign(config, new Dictionary<string, object?>(claims) { ["sid"] = sessionToken, ["jti"] = Guid.NewGuid().ToString() });
        if (nonce is not null) claims["nonce"] = nonce;
        var idToken = StudioTokens.Sign(config, claims);

        Response.Cookies.Append(SessionService.ClientCookieName, sessionToken, new CookieOptions
        {
            Domain = "." + SiteDomain, Path = "/", Secure = true, HttpOnly = true, SameSite = SameSiteMode.None,
            Expires = DateTimeOffset.FromUnixTimeSeconds(exp),
        });
        Response.Headers.CacheControl = "no-store";
        return Ok(new
        {
            access_token = access, refresh_token = sessionToken, token_type = "Bearer", expires_in = exp - now, id_token = idToken,
            scope = "age credentials openid premium profile roles",
        });
    }

    IActionResult Invalid(string error, string description) => BadRequest(new { error, error_description = description });

    Dictionary<string, object?> Claims(User user, string clientId, long now, long exp) => new()
    {
        ["sub"] = user.Id.ToString(), ["name"] = user.DisplayName, ["nickname"] = user.DisplayName,
        ["preferred_username"] = user.Username, ["created_at"] = new DateTimeOffset(DateTime.SpecifyKind(user.CreatedAt, DateTimeKind.Utc)).ToUnixTimeSeconds(),
        ["profile"] = $"https://www.{SiteDomain}/users/{user.Id}/profile",
        ["iss"] = Issuer, ["aud"] = clientId, ["iat"] = now, ["nbf"] = now, ["exp"] = exp,
    };

    [HttpGet("/oauth/v1/userinfo")]
    [HttpGet("/_h/{service}/oauth/v1/userinfo")]
    [HttpPost("/oauth/v1/userinfo")]
    [HttpPost("/_h/{service}/oauth/v1/userinfo")]
    public async Task<IActionResult> UserInfo()
    {
        if (HttpContext.CurrentUserOrNull() is not { } me) return Unauthorized(new { error = "invalid_token" });
        var user = await db.Users.AsNoTracking().FirstAsync(u => u.Id == me.Id);
        return Ok(new
        {
            sub = user.Id.ToString(), name = user.DisplayName, nickname = user.DisplayName, preferred_username = user.Username,
            created_at = new DateTimeOffset(DateTime.SpecifyKind(user.CreatedAt, DateTimeKind.Utc)).ToUnixTimeSeconds(),
            profile = $"https://www.{SiteDomain}/users/{user.Id}/profile",
            age_bracket = user.IsUnder13 ? "AgeUnder13" : "Age13OrOver", premium = false, roles = Array.Empty<string>(), internal_user = false,
        });
    }

    [HttpPost("/oauth/v1/token/introspect")]
    [HttpPost("/_h/{service}/oauth/v1/token/introspect")]
    public async Task<IActionResult> Introspect()
    {
        var form = Request.HasFormContentType ? await Request.ReadFormAsync() : null;
        var token = form?["token"].FirstOrDefault();
        var user = await sessions.LookupAsync(StudioTokens.Session(config, token) ?? token);
        return Ok(user is null ? new { active = false } : (object)new { active = true, sub = user.Id.ToString(), token_type = "Bearer", iss = Issuer });
    }

    [HttpGet("/oauth/v1/certs")]
    [HttpGet("/_h/{service}/oauth/v1/certs")]
    public IActionResult Certs()
    {
        var p = StudioTokens.Key(config).ExportParameters(false);
        return Ok(new { keys = new[] { new { kty = "EC", crv = "P-256", kid = StudioTokens.KeyId, use = "sig", alg = "ES256", x = StudioTokens.B64(p.Q.X!), y = StudioTokens.B64(p.Q.Y!) } } });
    }

    // Signing out of Studio ends its session.
    [HttpPost("/oauth/v1/token/revoke")]
    [HttpPost("/_h/{service}/oauth/v1/token/revoke")]
    public async Task<IActionResult> Revoke()
    {
        var form = Request.HasFormContentType ? await Request.ReadFormAsync() : null;
        var token = form?["token"].FirstOrDefault();
        var session = StudioTokens.Session(config, token) ?? token;
        if (!string.IsNullOrEmpty(session) && session.Length <= 200) await sessions.EndAsync(SessionService.Hash(session));
        return Ok(new { success = true });
    }

    [HttpGet("/_h/{service}/studio-login/v1/login")]
    [HttpPost("/_h/{service}/studio-login/v1/login")]
    [HttpGet("/studio-login/v1/login")]
    [HttpPost("/studio-login/v1/login")]
    public async Task<IActionResult> StudioAccount()
    {
        if (HttpContext.CurrentUserOrNull() is not { } me) return Unauthorized(ApiErrorEnvelope.One(0, "Authorization has been denied for this request."));
        var user = await db.Users.AsNoTracking().FirstAsync(u => u.Id == me.Id);
        return Ok(new
        {
            user = new
            {
                UserId = user.Id, user.Username, AgeBracket = user.IsUnder13 ? 1 : 0, Roles = Array.Empty<string>(),
                Email = new { value = "", isVerified = true }, IsBanned = false, user.DisplayName,
            },
            userAgreements = Array.Empty<object>(),
        });
    }
}
