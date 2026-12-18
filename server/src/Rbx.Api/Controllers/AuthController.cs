using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Controllers;


public record SignupRequest([Required] string Username, [Required, MaxLength(200)] string Password, [Required] string Birthday, string? InviteKey = null, string? TurnstileToken = null);
public record UsernameCheck(string? Username, string? Birthday, string? Context);
public record PasswordCheck(string? Username, string? Password);
public record LoginRequest([Required] string Ctype, [Required, MaxLength(50)] string Cvalue, [Required, MaxLength(200)] string Password, string? TurnstileToken = null, string? CaptchaToken = null);

[ApiController]
public partial class AuthController(AppDb db, SessionService sessions, IPasswordHasher<User> hasher, LoginLimiter limiter, TimeProvider clock, Turnstile turnstile, Site.DiscordDm dm) : ControllerBase
{
    [GeneratedRegex(@"^[A-Za-z0-9_]{3,20}\z")] private static partial Regex UsernameChars();

    
    bool IsNativeClient() => Request.Headers.UserAgent.ToString() is var ua && (ua.StartsWith("Roblox/", StringComparison.OrdinalIgnoreCase) || DeviceMetaMiddleware.IsMobileApp(ua));

    private async Task RequireHuman(string? token)
    {
        if (!await turnstile.VerifyAsync(token, HttpContext.Connection.RemoteIpAddress?.ToString()))
            throw ApiException.BadRequest(9, "Please complete the verification challenge.");
    }

    public static bool ValidUsername(string u) =>
        UsernameChars().IsMatch(u) && !u.StartsWith('_') && !u.EndsWith('_') && u.Count(c => c == '_') <= 1;

    public static int AgeOn(DateOnly birth, DateOnly today)
    {
        var age = today.Year - birth.Year;
        if (today < birth.AddYears(age)) age--;
        return age;
    }

    
    public static DateOnly? ParseBirthday(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        if (DateOnly.TryParseExact(s, "yyyy-MM-dd", out var d)) return d;
        if (!DateTimeOffset.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var t)) return null;
        var u = t.UtcDateTime; return DateOnly.FromDateTime(u.Hour >= 12 ? u.Date.AddDays(1) : u.Date);
    }

    
    
    [HttpPost("/v1/signup")]
    [HttpPost("/_h/auth/v2/signup")]
    public async Task<object> Signup(SignupRequest req)
    {
        var clientDomain = HttpContext.RequestServices.GetRequiredService<IConfiguration>()["Site:ClientDomain"];
        if (ClientDomainMiddleware.MatchesHost(Request.Host.Host, clientDomain)) throw ApiException.NotFound();
        await RequireHuman(req.TurnstileToken);
        if (!ValidUsername(req.Username)) throw ApiException.BadRequest(5, "Username is not valid.");
        if (req.Password.Length < 8) throw ApiException.BadRequest(7, "Password must be at least 8 characters.");
        if (string.Equals(req.Password, req.Username, StringComparison.OrdinalIgnoreCase)) throw ApiException.BadRequest(8, "Password cannot match username.");
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        if (ParseBirthday(req.Birthday) is not { } birth || birth > today || AgeOn(birth, today) > 120) throw ApiException.BadRequest(4, "Birthday is not valid.");
        var now = clock.GetUtcNow().UtcDateTime;
        // Test sites have no Discord verification: anyone can sign up there.
        var discord = Site.DiscordToken.Read(HttpContext.RequestServices.GetRequiredService<IConfiguration>(), HttpContext);
        // Open to everyone (no Tester role since release); the Discord account is still required: it's the account's
        // recovery contact and where its codes are sent.
        if (discord is null) throw ApiException.BadRequest(10, "Verify with Discord before signing up.");
        if (await Site.OwnedUsernames.TakenAsync(db, req.Username)) throw ApiException.BadRequest(6, "Username already taken.");
        if (discord is not null && await db.Database.SqlQuery<int>($"""SELECT 1 AS "Value" FROM economy_accounts WHERE "DiscordId" = {discord.DiscordId}""").AnyAsync()) throw ApiException.BadRequest(11, "This Discord account is already linked to a Ryzon account.");

        await using var signupTransaction = await db.Database.BeginTransactionAsync();
        var user = new User { Username = req.Username, DisplayName = req.Username, Birthdate = birth, IsUnder13 = AgeOn(birth, today) < 13 };
        user.PasswordHash = hasher.HashPassword(user, req.Password);
        db.Users.Add(user);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { throw ApiException.BadRequest(6, "Username already taken."); } 
        await Site.StarterAvatar.CreateAsync(db, user.Id);
        try
        {
            if (discord is not null) await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO economy_accounts ("UserId", "DiscordId", "DiscordMember", "DiscordBooster", "DiscordVerifiedAt")
            VALUES ({user.Id}, {discord.DiscordId}, true, {discord.Booster}, {now})
            ON CONFLICT ("UserId") DO UPDATE SET "DiscordId" = EXCLUDED."DiscordId", "DiscordMember" = true,
              "DiscordBooster" = EXCLUDED."DiscordBooster", "DiscordVerifiedAt" = EXCLUDED."DiscordVerifiedAt";
            """);
        }
        // Another sign-up with the same Discord finished since the check above.
        catch (Npgsql.PostgresException e) when (e.SqlState == Npgsql.PostgresErrorCodes.UniqueViolation) { throw ApiException.BadRequest(11, "This Discord account is already linked to a Ryzon account."); }
        Site.DiscordToken.Clear(HttpContext);
        Site.MessagesController.Send(db, user.Id, Site.MessagesController.WelcomeSubject, Site.MessagesController.WelcomeBody);
        await db.SaveChangesAsync();
        await signupTransaction.CommitAsync();
        Site.SignupAnnouncer.Announce(HttpContext.RequestServices, user.Id);
        await StartSession(user.Id);
        return new { userId = user.Id, starterPlaceId = 0, returnUrl = "/home?nu=true" };
    }

    
    [HttpPost("/_h/auth/v1/usernames/validate")]
    public async Task<object> ValidateUsername(UsernameCheck req)
    {
        var u = req.Username ?? "";
        if (!ValidUsername(u)) return new { code = 2, message = "Username not appropriate for Roblox" };
        if (await Site.OwnedUsernames.TakenAsync(db, u)) return new { code = 1, message = "Username is already in use" };
        return new { code = 0, message = "Username is valid" };
    }

    
    [HttpPost("/_h/auth/v2/passwords/validate")]
    public object ValidatePassword(PasswordCheck req)
    {
        var p = req.Password ?? "";
        if (p.Length < 8 || string.Equals(p, req.Username, StringComparison.OrdinalIgnoreCase)) return new { code = 5, message = "Password is too simple." };
        return new { code = 0, message = "Password is valid" };
    }

    
    public record PasswordReset(string? TargetType, string? Ticket, long UserId, string? Password, string? PasswordRepeated);

    // Roblox's password reset, reached from account recovery (Forgot Password or Username) once the Discord code is
    // verified. Like Roblox it signs the user in and ends their other sessions. Error codes are Roblox's.
    [HttpPost("/_h/auth/v2/passwords/reset")]
    [HttpPost("/v2/passwords/reset")]
    public async Task<object> ResetPassword(PasswordReset req)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        if (!string.Equals(req.TargetType, "RecoverySessionID", StringComparison.OrdinalIgnoreCase)
            || Site.AccountRecoveryController.VerifiedSession(req.Ticket, req.UserId, now) is not { } recovery)
            throw ApiException.Forbidden(0, "Unknown error.");
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == req.UserId) ?? throw ApiException.Forbidden(0, "Unknown error.");
        var password = req.Password ?? "";
        if (password != (req.PasswordRepeated ?? "")) throw ApiException.BadRequest(21, "Passwords do not match.");
        if (password.Length is < 8 or > 200) throw ApiException.BadRequest(27, "Password is too simple.");
        if (password.Contains(user.Username, StringComparison.OrdinalIgnoreCase)) throw ApiException.BadRequest(28, "Password is too similar to the username.");
        user.PasswordHash = hasher.HashPassword(user, password);
        recovery.Used = true;
        await db.SaveChangesAsync();
        await db.Sessions.Where(s => s.UserId == user.Id).ExecuteDeleteAsync();
        SessionCache.Clear();
        limiter.Reset(user.Username);
        await Site.Security.SecurityStore.RevokeAllDevicesAsync(db, HttpContext, user.Id, "password-reset");
        await Site.Security.SecurityStore.LogAsync(db, HttpContext, user.Id, "password-reset");
        // Recovery only proves the Discord account: with two-step on, the user still signs in with a code afterwards.
        if (!await Site.TwoStepController.IsEnabled(db, user.Id)) await StartSession(user.Id);
        return new { shouldPromptCredentialInvalidation = false, shouldPromptPasskeyAddition = false, shouldPrompt2svRemoval = false, shouldUpdateEmail = false, recoveryEmail = (string?)null };
    }

    [HttpGet("/_h/auth/v2/metadata")]
    public IActionResult SignupMetadata() => Content(@"{""isUpdateUsernameEnabled"":true,""ftuxAvatarAssetMap"":null,""IsEmailUpsellAtLogoutEnabled"":true,""ShouldFetchEmailUpsellIXPValuesAtLogout"":true,""IsAccountRecoveryPromptEnabled"":true,""IsContactMethodRequiredAtSignup"":false,""IsUserAgreementsSignupIntegrationEnabled"":true,""IsPasswordRequiredForUsernameChange"":false,""IsPasskeyFeatureEnabled"":false,""IsAltBrowserTracker"":false,""IsLoginRedirectPageEnabled"":true}", "application/json");                                                 

    [HttpPost("/v2/login")]
    [HttpPost("/_h/auth/v2/login")]
    public async Task<object> Login(LoginRequest req)
    {
                                                                                                                                    
        if (req.Ctype == "AuthToken")
        {
            // The approval lives only as long as the session that gave it (a password change or "sign out everywhere" ends it).
            if (Site.LoginCodes.Redeem(req.Cvalue, req.Password, clock.GetUtcNow().UtcDateTime) is not { } approved
                || !await sessions.LiveAsync(approved.Session, approved.UserId)
                || await db.Users.FindAsync(approved.UserId) is not { } linked)
                throw ApiException.Forbidden(1, "This login code is invalid or has expired.");
            await StartSession(linked.Id);
            await Site.Security.SecurityStore.LogAsync(db, HttpContext, linked.Id, "login", "quick-login");
            return new { user = new { id = linked.Id, name = linked.Username, displayName = linked.DisplayName }, twoStepVerificationData = (object?)null, identityVerificationLoginTicket = (string?)null, isBanned = false, accountBlob = (string?)null };
        }
        if (req.Ctype != "Username") throw ApiException.BadRequest(0, "Unsupported credential type.");
                                                                                                                                          
                                                     
                                                                                                                                                                 
        var resumed = await Site.TwoStepChallenges.ExistsAsync(db, Request.Headers["rblx-challenge-id"].ToString());
        var humanToken = req.TurnstileToken ?? req.CaptchaToken;
        // Studio's sign-in page on the game domain has no Turnstile widget; its pass stands in (StudioSignInPass).
        var studioPage = string.IsNullOrEmpty(humanToken) && ClientDomainMiddleware.MatchesHost(Request.Host.Host,
            HttpContext.RequestServices.GetRequiredService<IConfiguration>()["Site:ClientDomain"]) && StudioSignInPass.Use(HttpContext);
        if (!resumed && !studioPage && !(string.IsNullOrEmpty(humanToken) && IsNativeClient())) await RequireHuman(humanToken);
        var user = await db.Users.FirstOrDefaultAsync(u => u.Username == req.Cvalue);
        var account = user?.Username ?? req.Cvalue;   // the database matches more spellings than the limiter's keys do
        var client = Site.Security.SecurityStore.Ip(HttpContext);
        if (!limiter.TakeClient(client) || !limiter.Take(account)) throw new ApiException(429, 0, "Too many attempts. Please wait a bit.");
        if (user is null || hasher.VerifyHashedPassword(user, user.PasswordHash, req.Password) == PasswordVerificationResult.Failed)
        {
            if (user is not null) await Site.Security.SecurityStore.LogAsync(db, HttpContext, user.Id, "login-failed");
            throw ApiException.Forbidden(1, "Incorrect username or password. Please try again.");
        }
        limiter.Reset(account);
        limiter.RefundClient(client);
        // Two-step: a finished challenge (its "trust this device" box remembers the browser for 14 days), or a trusted
        // device. The game client can't show the challenge and its user agent is easy to fake, so it gets no exemption:
        // two-step accounts sign in to the game client with Quick Login, which a signed-in browser approves. The phone apps
        // get the challenge like the website (their web view shows Roblox's /challenge/cdn/hybrid page), so two-step still applies.
        var passed = false;
        if (await Site.TwoStepController.IsEnabled(db, user.Id))
        {
            var cfg = HttpContext.RequestServices.GetRequiredService<IConfiguration>();
            var (ok, remember) = await Site.TwoStepChallenges.RedeemAsync(Request, db, cfg, user.Id, "Login");
            if (ok)
            {
                passed = true;
                if (remember) await Site.Security.SecurityStore.TrustAsync(db, cfg, HttpContext, user.Id);
            }
            else if (!await Site.Security.SecurityStore.IsTrustedAsync(db, cfg, HttpContext, user.Id))
            {
                if (IsNativeClient() && !DeviceMetaMiddleware.IsMobileApp(Request.Headers.UserAgent.ToString())) throw ApiException.Forbidden(40, "Two-step verification is on for this account. Use Quick Login (sign in with another device) and approve it from the website.");
                var challenge = await Site.TwoStepChallenges.StartAsync(db, user.Id, "Login");
                // Roblox emails the code as it issues the challenge; its modal only calls send-code for Resend Code.
                if (!await Site.Security.SecurityStore.TotpEnabledAsync(db, user.Id)) await Site.TwoStepController.DeliverCode(db, dm, cfg, challenge);
                Site.TwoStepChallenges.Headers(Response, challenge, showRememberDevice: true);
                throw ApiException.Forbidden(0, "Challenge is required to authorize the request");
            }
        }
        await StartSession(user.Id, twoStep: passed);
        await Site.Security.SecurityStore.LogAsync(db, HttpContext, user.Id, "login", passed ? "two-step" : "password");
                                                                                                                             
        return new { user = new { id = user.Id, name = user.Username, displayName = user.DisplayName }, twoStepVerificationData = (object?)null, identityVerificationLoginTicket = (string?)null, isBanned = false, accountBlob = (string?)null };
    }

    [AllowModeratedAccount]
    [HttpPost("/v2/logout")]
    [HttpPost("/_h/auth/v2/logout")]
    public async Task<object> Logout()
    {
        if (HttpContext.CurrentUserOrNull() is { } u) await sessions.EndAsync(u.TokenHash);
        SessionCookies.ClearActive(HttpContext);
        // The other accounts stay signed in on this browser, for the account switcher on the sign-in page.
        var active = Request.Cookies[SessionService.CookieName];
        SessionCookies.WriteRemembered(HttpContext, SessionCookies.Remembered(HttpContext).Where(t => t != active));
        return new { };
    }

    
    
    
    
    [HttpPost("/_h/auth/v1/authentication-ticket/")] 
    public object AuthenticationTicket()
    {
        var me = HttpContext.RequireUser();
        Response.Headers["RBX-Authentication-Ticket"] = LaunchTickets.Issue(me, clock.GetUtcNow().UtcDateTime);
        return new { };
    }

    public record RedeemRequest(string? AuthenticationTicket);

    
    
    [HttpPost("/_h/auth/v1/authentication-ticket/redeem")]
    public async Task<object> RedeemTicket(RedeemRequest req)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        if (LaunchTickets.Redeem(req.AuthenticationTicket, now) is not { } ticket
            || !await sessions.LiveAsync(ticket.Session, ticket.UserId))
            throw ApiException.Forbidden(1, "Invalid authentication ticket.");
        if (await AccountModeration.Pending(db, ticket.UserId, now).AnyAsync())
            throw ApiException.Forbidden(3, "The account is restricted.");
        await StartSession(ticket.UserId, desktopRedemption: true);
        return new { };
    }

    
    [HttpGet("/v1/users/authenticated")]
    [HttpGet("/_h/users/v1/users/authenticated")]
    public async Task<object> Authenticated()
    {
        var me = HttpContext.RequireUser();
        var u = await db.Users.AsNoTracking().FirstAsync(x => x.Id == me.Id);
        return new { id = u.Id, name = u.Username, displayName = u.DisplayName, hasVerifiedBadge = u.HasVerifiedBadge, robux = u.Robux };
    }

    
    
    [HttpGet("/_h/users/v1/users/authenticated/app-launch-info")]
    public async Task<object> AppLaunchInfo()
    {
        var me = HttpContext.RequireUser();
        var u = await db.Users.AsNoTracking().FirstAsync(x => x.Id == me.Id);
        var premium = await db.PremiumMemberships.AnyAsync(m => m.UserId == me.Id && m.ExpiresAt > DateTime.UtcNow);
        return new
        {
            id = u.Id, name = u.Username, displayName = u.DisplayName, hasVerifiedBadge = u.HasVerifiedBadge,
            ageBracket = u.IsUnder13 ? 1 : 0, countryCode = "US", isPremium = premium, hasRobloxSubscription = premium,
        };
    }

    [HttpGet("/_h/users/v1/users/authenticated/roles")]
    public object Roles() { HttpContext.RequireUser(); return new { roles = Array.Empty<string>() }; }

    Task StartSession(long userId, bool desktopRedemption = false, bool twoStep = false) => SessionCookies.StartAsync(HttpContext, sessions, userId, desktopRedemption, twoStep);
}
