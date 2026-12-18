using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;
using Rbx.Api.Site.Security;

namespace Rbx.Api.Site;

// Roblox's two-step verification API (twostepverification/v1), which the Security tab and the sign-in challenge modal
// (Challenge.js) call. Methods: Authenticator (TOTP, Site/Security), "Email" (a code DMed to the linked Discord) and
// recovery codes. One method at a time (isSingleMethodEnforcementEnabled): turning the authenticator on replaces Discord.
// Changing or turning off two-step needs a code (a 2SV challenge the page shows, or "code" in the body); with two-step
// off, turning the authenticator on needs the password.
[ApiController]
public class TwoStepController(AppDb db, DiscordDm dm, IConfiguration cfg, IPasswordHasher<User> hasher, LoginLimiter limiter) : ControllerBase
{
    static readonly JsonObject Metadata = JsonNode.Parse("""
    {"twoStepVerificationEnabled":true,"authenticatorQrCodeSize":"420x420","emailCodeLength":6,"authenticatorCodeLength":6,
     "authenticatorHelpSiteAddress":"https://en.help.roblox.com/hc/articles/212459863","isPasswordRequiredForEnablingAuthenticator":true,
     "isPasswordRequiredForEnablingEmailTwoStepVerification":false,"isUsingTwoStepWebviewComponent":true,
     "isTwoStepEnabledRequiredForEmailPasswordRequirement":true,"isTwoStepEnabledRequiredForAuthenticatorPasswordRequirement":false,
     "isSingleMethodEnforcementEnabled":true,"isSmsTwoStepVerificationAvailable":false,"isSecurityKeyTwoStepVerificationAvailable":false,
     "isAuthenticatorWithVerifiedPhoneEnabled":false,"isPasswordRequiredForEnablingSecurityKey":false,"isPasswordRequiredForEnablingSms2SV":false,
     "isPasswordRequiredForChangingRecoveryCodes":false,"isPasswordRequiredForDisablingAuthenticator":false,
     "isPasswordRequiredForDisablingEmailTwoStepVerification":false,"isPasswordRequiredForDisablingSms2SV":false,
     "isRecoveryCodeGenerationForAuthenticatorSetupEnabled":true,"isSecurityKeyOnAllPlatformsEnabled":false,"receiveWarningsOnDisableTwoStep":false,
     "isAndroidSecurityKeyEnabled":false,"isSettingsTabRedesignEnabled":true,"twoStepCopyTextEnrollmentStatus":1,"isEppUIEnabled":false,
     "isEppRecoveryCodesEnabled":false,"maskedUserEmail":"","isUserU13":false,"isDelayedUiEnabled":true,"is2svRecoveryEnabled":true}
    """)!.AsObject();

    [HttpGet("/_h/twostepverification/v1/metadata")]
    public async Task<IActionResult> GetMetadata([FromQuery] long? userId, [FromQuery] string? challengeId)
    {
        var meta = Metadata.DeepClone().AsObject();
        // The challenge modal shows "Enter the code we sent to your Discord: @n****e." like Roblox's masked email.
        string? masked = null;
        if (userId is { } id && (HttpContext.CurrentUserOrNull()?.Id == id || await TwoStepChallenges.FindAsync(db, challengeId, id) is not null)
            && await DiscordOf(id) is { } discord && await dm.Username(discord) is { Length: > 0 } name)
            masked = DiscordDm.Mask(name);
        meta["maskedUserEmail"] = masked ?? "";
        meta["twoStepCopyTextEnrollmentStatus"] = masked is null ? 0 : 1;
        return Content(meta.ToJsonString(), "application/json");
    }

    // Is any two-step method on (authenticator or Discord codes)? Login, Discord sign-in and the settings page ask this.
    public static Task<bool> IsEnabled(AppDb db, long userId) => SecurityStore.AnyTwoStepAsync(db, userId);

    async Task Authorize(long userId, string? challengeId)
    {
        // A live login challenge for this user (also while another account is signed in: Add Account), or the user themselves.
        if (await TwoStepChallenges.FindAsync(db, challengeId, userId) is not null) return;
        if (HttpContext.CurrentUserOrNull() is { } me) { if (me.Id != userId) throw ApiException.Forbidden(0, "Forbidden."); return; }
        throw ApiException.Unauthorized();
    }

    CurrentUser Self(long userId)
    {
        var me = HttpContext.RequireUser();
        if (me.Id != userId) throw ApiException.Forbidden(0, "Forbidden.");
        return me;
    }

    [HttpGet("/_h/twostepverification/v1/users/{userId:long}/configuration")]
    public async Task<object> Configuration(long userId, [FromQuery] string? challengeId)
    {
        await Authorize(userId, challengeId);
        var totp = await SecurityStore.TotpSinceAsync(db, userId);
        var discord = await SecurityStore.DiscordTwoStepAsync(db, userId);
        var methods = new List<object>();
        if (totp is { } since) methods.Add(new { mediaType = "Authenticator", enabled = true, updated = (DateTime?)since });
        if (discord) methods.Add(new { mediaType = "Email", enabled = true, updated = (DateTime?)null });
        // No "RecoveryCodes" entry: the Security tab ranks methods and an unknown type empties its list (shows "None").
        return new { primaryMediaType = totp is not null ? "Authenticator" : discord ? "Email" : null, methods };
    }

    public record ChallengeBody(string? ChallengeId, string? ActionType, string? Code);

    async Task<string?> DiscordOf(long userId) =>
        await db.EconomyAccounts.AsNoTracking().Where(a => a.UserId == userId).Select(a => a.DiscordId).FirstOrDefaultAsync();

    [HttpPost("/_h/twostepverification/v1/users/{userId:long}/challenges/email/send-code")]
    public async Task<object> SendCode(long userId, ChallengeBody req)
    {
        var c = await TwoStepChallenges.FindAsync(db, req.ChallengeId, userId) ?? throw ApiException.BadRequest(1, "This sign-in expired. Start again.");
        await DeliverCode(db, dm, cfg, c);
        return new { };
    }

    /// <summary>DMs a fresh code for a challenge. Login calls it when it issues the challenge, as Roblox emails the code then.</summary>
    public static async Task DeliverCode(AppDb db, DiscordDm dm, IConfiguration cfg, TwoStepChallenges.Row c)
    {
        var discord = await db.EconomyAccounts.AsNoTracking().Where(a => a.UserId == c.UserId).Select(a => a.DiscordId).FirstOrDefaultAsync()
            ?? throw ApiException.BadRequest(2, "No Discord account is linked.");
        // Discord codes are only a method for accounts without an authenticator; otherwise they'd bypass it.
        if (await SecurityStore.TotpEnabledAsync(db, c.UserId)) throw ApiException.BadRequest(4, "Use your authenticator app or a recovery code.");
        // Claim the send first (30 s apart, 5 per challenge, 10 per account in 15 minutes), so parallel requests can't spam DMs.
        if (!await TwoStepChallenges.ClaimSendAsync(db, c)) throw new ApiException(429, 5, "Too many requests.");
        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        if (!await dm.Send(discord, "Your Ryzon security code", $"**{code}**\n\nEnter it to confirm it's you. It expires in 10 minutes. If this was not you, change your password and do not share the code with anyone.")) throw ApiException.BadRequest(5, "Could not send the code to Discord.");
        await TwoStepChallenges.SetCodeAsync(db, cfg, c.Id, code);
    }

    async Task<TwoStepChallenges.Row> LiveChallenge(long userId, ChallengeBody req)
    {
        var c = await TwoStepChallenges.FindAsync(db, req.ChallengeId, userId) ?? throw ApiException.BadRequest(1, "This sign-in expired. Start again.");
        if (!await TwoStepChallenges.TakeTryAsync(db, c.Id)) throw new ApiException(429, 5, "Too many attempts. Start again.");
        return c;
    }

    [HttpPost("/_h/twostepverification/v1/users/{userId:long}/challenges/email/verify")]
    public async Task<object> VerifyCode(long userId, ChallengeBody req)
    {
        var c = await LiveChallenge(userId, req);
        if (await SecurityStore.TotpEnabledAsync(db, userId)) throw ApiException.BadRequest(4, "Use your authenticator app or a recovery code.");
        if (!await TwoStepChallenges.UseCodeAsync(db, cfg, HttpContext, c, req.Code)) throw ApiException.BadRequest(10, "Invalid code.");
        return new { verificationToken = await TwoStepChallenges.IssueTokenAsync(db, cfg, c.Id) };
    }

    [HttpPost("/_h/twostepverification/v1/users/{userId:long}/challenges/authenticator/verify")]
    public async Task<object> VerifyAuthenticator(long userId, ChallengeBody req)
    {
        var c = await LiveChallenge(userId, req);
        if (!await SecurityStore.CheckTotpAsync(db, cfg, HttpContext, userId, req.Code, SecurityStore.At(c))) throw ApiException.BadRequest(10, "Invalid code.");
        return new { verificationToken = await TwoStepChallenges.IssueTokenAsync(db, cfg, c.Id) };
    }

    [HttpPost("/_h/twostepverification/v1/users/{userId:long}/challenges/recovery-codes/verify")]
    public async Task<object> VerifyRecovery(long userId, ChallengeBody req)
    {
        var c = await LiveChallenge(userId, req);
        if (!await SecurityStore.TotpEnabledAsync(db, userId) || !await SecurityStore.UseRecoveryAsync(db, cfg, HttpContext, userId, req.Code, SecurityStore.At(c)))
            throw ApiException.BadRequest(10, "Invalid code.");
        return new { verificationToken = await TwoStepChallenges.IssueTokenAsync(db, cfg, c.Id) };
    }

    public record ContinueBody(string? ChallengeId, string? ChallengeMetadata, string? ChallengeType);

    [HttpPost("/_h/apis/challenge/v1/continue")]
    public async Task<object> Continue(ContinueBody req)
    {
        var id = req.ChallengeId;
        if (!string.Equals(req.ChallengeType, "twostepverification", StringComparison.OrdinalIgnoreCase)) throw ApiException.BadRequest(1, "Unsupported challenge.");
        var meta = TwoStepChallenges.ParseMetadata(req.ChallengeMetadata);
        if (!await TwoStepChallenges.TokenMatchesAsync(db, cfg, id, meta?.Token, consume: false)) throw ApiException.BadRequest(3, "The verification is not valid.");
        // An empty challengeType tells Roblox's Challenge.js nothing else is required, so it retries the original request.
        return new { challengeId = id, challengeMetadata = "", challengeType = "" };
    }

    // ---- step-up for settings changes -------------------------------------------------------------------------------
    public record ChangeBody(string? Password, string? Code, string? SetupToken, string? ReauthenticationToken);

    // With two-step on: a current authenticator/recovery code in the body, or a finished 2SV challenge in the headers;
    // otherwise a challenge is issued (403 + rblx-challenge-* headers, which Roblox's page turns into the code modal).
    // With two-step off: the password.
    async Task StepUp(long userId, ChangeBody? req, bool passwordWhenOff)
    {
        var totp = await SecurityStore.TotpEnabledAsync(db, userId);
        if (await SecurityStore.AnyTwoStepAsync(db, userId))
        {
            if (req?.Code is { Length: > 0 } code)
            {
                if (totp && (await SecurityStore.CheckTotpAsync(db, cfg, HttpContext, userId, code, SecurityStore.Settings) || await SecurityStore.UseRecoveryAsync(db, cfg, HttpContext, userId, code, SecurityStore.Settings))) return;
                throw ApiException.BadRequest(10, "Invalid code.");
            }
            if ((await TwoStepChallenges.RedeemAsync(Request, db, cfg, userId, "Generic")).Ok) return;
            var c = await TwoStepChallenges.StartAsync(db, userId, "Generic");
            if (!totp) await DeliverCode(db, dm, cfg, c);
            TwoStepChallenges.Headers(Response, c, showRememberDevice: false);
            throw ApiException.Forbidden(0, "Challenge is required to authorize the request");
        }
        if (!passwordWhenOff) return;
        var u = await db.Users.AsNoTracking().SingleAsync(x => x.Id == userId);
        if (!limiter.Take(u.Username)) throw new ApiException(429, 0, "Too many attempts. Please wait a bit.");
        if (string.IsNullOrEmpty(req?.Password) || req.Password.Length > 200 || hasher.VerifyHashedPassword(u, u.PasswordHash, req.Password) == PasswordVerificationResult.Failed)
            throw ApiException.Forbidden(8, "Your password is incorrect.");
        limiter.Reset(u.Username);
    }

    async Task Changed(long userId, string kind)
    {
        await SecurityStore.LogAsync(db, HttpContext, userId, kind);
        await SecurityStore.RevokeAllDevicesAsync(db, HttpContext, userId, kind);
    }

    [HttpPost("/_h/twostepverification/v1/users/{userId:long}/configuration/authenticator/enable")]
    public async Task<object> EnableAuthenticator(long userId, ChangeBody? req)
    {
        Self(userId);
        await StepUp(userId, req, passwordWhenOff: true);
        var (setup, key) = await SecurityStore.BeginTotpAsync(db, cfg, userId);
        var name = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.Username).SingleAsync();
        var uri = Totp.Uri("Ryzon", name, key);
        return new { setupToken = setup, qrCodeImageUrl = QrSvg.DataUri(uri), manualEntryKey = Totp.Base32(key), otpauthUri = uri };
    }

    [HttpPost("/_h/twostepverification/v1/users/{userId:long}/configuration/authenticator/enable-verify")]
    public async Task<object> EnableAuthenticatorVerify(long userId, ChangeBody req)
    {
        var me = Self(userId);
        if (!await SecurityStore.ConfirmTotpAsync(db, cfg, userId, req.SetupToken, req.Code)) throw ApiException.BadRequest(10, "Invalid code.");
        await db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM two_step_configs WHERE "UserId" = {userId}""");
        await SecurityStore.MarkSessionTwoStepAsync(db, me.TokenHash);
        await Changed(userId, "totp-enabled");
        // Staff enrolment unlocks the Safety Toolbox, so it goes in the staff audit log too.
        if (await db.Users.AnyAsync(u => u.Id == userId && u.IsAdmin)) await StaffGate.AuditAsync(db, userId, "security-totp-enrolled", "User", userId, SecurityStore.Ip(HttpContext) ?? "");
        return new { recoveryCodes = await SecurityStore.RegenerateRecoveryAsync(db, cfg, userId) };
    }

    [HttpPost("/_h/twostepverification/v1/users/{userId:long}/configuration/authenticator/disable")]
    public async Task<object> DisableAuthenticator(long userId, ChangeBody? req)
    {
        Self(userId);
        if (!await SecurityStore.TotpEnabledAsync(db, userId)) return new { };
        if (await db.Users.AnyAsync(u => u.Id == userId && u.IsAdmin)) throw ApiException.Forbidden(22, "Staff accounts must keep an authenticator app turned on.");
        await StepUp(userId, req, passwordWhenOff: false);
        await SecurityStore.DisableTotpAsync(db, userId);
        await Changed(userId, "totp-disabled");
        return new { };
    }

    [HttpGet("/_h/twostepverification/v1/users/{userId:long}/recovery-codes")]
    public async Task<object> RecoveryCodes(long userId)
    {
        Self(userId);
        var info = await SecurityStore.RecoveryInfoAsync(db, userId);
        return new { activeCount = info.ActiveCount, created = info.Created };
    }

    [HttpPost("/_h/twostepverification/v1/users/{userId:long}/recovery-codes/regenerate")]
    public async Task<object> RegenerateRecoveryCodes(long userId, ChangeBody? req)
    {
        Self(userId);
        if (!await SecurityStore.TotpEnabledAsync(db, userId)) throw ApiException.BadRequest(2, "Turn on an authenticator app first.");
        await StepUp(userId, req, passwordWhenOff: false);
        var codes = await SecurityStore.RegenerateRecoveryAsync(db, cfg, userId);
        await Changed(userId, "recovery-codes-regenerated");
        return new { recoveryCodes = codes };
    }

    [HttpPost("/_h/twostepverification/v1/users/{userId:long}/recovery-codes/clear")]
    public async Task<object> ClearRecoveryCodes(long userId, ChangeBody? req)
    {
        Self(userId);
        await StepUp(userId, req, passwordWhenOff: false);
        await SecurityStore.ClearRecoveryAsync(db, userId);
        await Changed(userId, "recovery-codes-cleared");
        return new { };
    }

    [HttpPost("/_h/twostepverification/v1/users/{userId:long}/configuration/email/enable")]
    public async Task<object> EnableEmail(long userId)
    {
        Self(userId);
        if (await SecurityStore.TotpEnabledAsync(db, userId)) throw ApiException.BadRequest(3, "Your authenticator app already protects this account. Turn it off first to use Discord codes instead.");
        var discord = await DiscordOf(userId) ?? throw ApiException.BadRequest(2, "Link your Discord account first (Settings > Connections).");
        if (!await dm.Send(discord, "Two-step verification is on", "Ryzon will DM you a code when you sign in. If you did not turn this on, change your password now.")) throw ApiException.BadRequest(5, "Ryzon could not message your Discord. Allow direct messages from server members, then try again.");
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO two_step_configs (\"UserId\") VALUES ({userId}) ON CONFLICT DO NOTHING");
        await Changed(userId, "discord-2sv-enabled");
        return new { };
    }

    [HttpPost("/_h/twostepverification/v1/users/{userId:long}/configuration/email/disable")]
    public async Task<object> DisableEmail(long userId, ChangeBody? req)
    {
        Self(userId);
        if (!await SecurityStore.DiscordTwoStepAsync(db, userId)) return new { };
        await StepUp(userId, req, passwordWhenOff: false);
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM two_step_configs WHERE \"UserId\" = {userId}");
        await Changed(userId, "discord-2sv-disabled");
        return new { };
    }
}

// Two-step challenges, kept in Postgres (two_step_challenges) so they survive restarts and attempt limits can't be
// reset. A challenge is a 10-minute ticket for one user and action; a verified code yields a one-time token that the
// retried request carries in rblx-challenge-metadata.
public static class TwoStepChallenges
{
    public record Row(string Id, long UserId, string ActionType, DateTime ExpiresAt, string? CodeHash, DateTime? CodeExpiresAt, DateTime? CodeSentAt, int Sends, int Tries, string? TokenHash, DateTime? UsedAt);

    public static async Task<Row> StartAsync(AppDb db, long userId, string actionType)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM two_step_challenges WHERE "ExpiresAt" < now() - interval '1 day'""");
        var id = Guid.NewGuid().ToString();
        var expires = DateTime.UtcNow.AddMinutes(10);
        await db.Database.ExecuteSqlInterpolatedAsync($"""INSERT INTO two_step_challenges ("Id", "UserId", "ActionType", "ExpiresAt") VALUES ({id}, {userId}, {actionType}, {expires})""");
        return new Row(id, userId, actionType, expires, null, null, null, 0, 0, null, null);
    }

    public static async Task<Row?> FindAsync(AppDb db, string? id, long userId)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 64) return null;
        return (await db.Database.SqlQuery<Row>($"""
            SELECT "Id", "UserId", "ActionType", "ExpiresAt", "CodeHash", "CodeExpiresAt", "CodeSentAt", "Sends", "Tries", "TokenHash", "UsedAt"
            FROM two_step_challenges WHERE "Id" = {id} AND "UserId" = {userId} AND "UsedAt" IS NULL AND "ExpiresAt" > now()
            """).ToListAsync()).FirstOrDefault();
    }

    public static async Task<bool> ExistsAsync(AppDb db, string? id) =>
        !string.IsNullOrEmpty(id) && id.Length <= 64
        && (await db.Database.SqlQuery<int>($"""SELECT 1 AS "Value" FROM two_step_challenges WHERE "Id" = {id} AND "UsedAt" IS NULL AND "ExpiresAt" > now()""").ToListAsync()).Count > 0;

    // Counts the attempt before the code is checked; false once 5 are spent (the challenge is then useless).
    public static async Task<bool> TakeTryAsync(AppDb db, string id) =>
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE two_step_challenges SET "Tries" = "Tries" + 1 WHERE "Id" = {id} AND "Tries" < 5 AND "UsedAt" IS NULL AND "ExpiresAt" > now()
            """) == 1;

    public static async Task<bool> ClaimSendAsync(AppDb db, Row c)
    {
        if (await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE two_step_challenges SET "CodeSentAt" = now(), "Sends" = "Sends" + 1
            WHERE "Id" = {c.Id} AND "Sends" < 5 AND ("CodeSentAt" IS NULL OR "CodeSentAt" < now() - interval '30 seconds') AND "UsedAt" IS NULL AND "ExpiresAt" > now()
            """) != 1) return false;
        // Over all of the account's challenges of this kind: every sign-in with the right password starts a new one.
        if (await db.Database.SqlQuery<int>($"""
            SELECT COALESCE(sum("Sends"), 0)::int AS "Value" FROM two_step_challenges WHERE "UserId" = {c.UserId} AND "ActionType" = {c.ActionType} AND "CodeSentAt" > now() - interval '15 minutes'
            """).SingleAsync() <= 10) return true;
        await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE two_step_challenges SET "Sends" = "Sends" - 1 WHERE "Id" = {c.Id}""");
        return false;
    }

    public static async Task SetCodeAsync(AppDb db, IConfiguration cfg, string id, string code) =>
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE two_step_challenges SET "CodeHash" = {await SecurityStore.Mac(db, cfg, "challenge:" + id, code)}, "CodeExpiresAt" = {DateTime.UtcNow.AddMinutes(10)} WHERE "Id" = {id}
            """);

    // A Discord code: right, unexpired, and spent by this call (conditional update, so it works once). Wrong ones count per
    // account, over all its challenges.
    public static async Task<bool> UseCodeAsync(AppDb db, IConfiguration cfg, HttpContext ctx, Row c, string? code)
    {
        var attempt = await SecurityStore.AttemptAsync(db, ctx, c.UserId, "discord-code-fail", SecurityStore.At(c));
        var h = await SecurityStore.Mac(db, cfg, "challenge:" + c.Id, (code ?? "").Trim());
        return c.CodeHash is not null && c.CodeExpiresAt > DateTime.UtcNow && SecurityStore.FixedEq(h, c.CodeHash)
            && await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE two_step_challenges SET "CodeHash" = NULL WHERE "Id" = {c.Id} AND "CodeHash" = {h}""") == 1
            && await SecurityStore.Succeeded(db, attempt);
    }

    public static async Task<string> IssueTokenAsync(AppDb db, IConfiguration cfg, string id)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE two_step_challenges SET "TokenHash" = {await SecurityStore.Mac(db, cfg, "challenge-token", token)} WHERE "Id" = {id}""");
        return token;
    }

    public sealed record Meta(string? Token, string? ChallengeId, bool RememberDevice);

    public static Meta? ParseMetadata(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        try
        {
            var text = raw.TrimStart().StartsWith('{') ? raw : Encoding.UTF8.GetString(Convert.FromBase64String(raw));
            using var d = JsonDocument.Parse(text);
            string? Get(string n) => d.RootElement.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            var remember = d.RootElement.TryGetProperty("rememberDevice", out var r) && r.ValueKind == JsonValueKind.True;
            return new Meta(Get("verificationToken"), Get("challengeId"), remember);
        }
        catch (Exception e) when (e is FormatException or JsonException) { return null; }
    }

    // consume: marks the challenge used in the same statement that checks the token (one redemption only).
    public static async Task<bool> TokenMatchesAsync(AppDb db, IConfiguration cfg, string? id, string? token, bool consume, long? userId = null, string? actionType = null)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 64 || string.IsNullOrEmpty(token) || token.Length > 100) return false;
        var h = await SecurityStore.Mac(db, cfg, "challenge-token", token);
        if (!consume)
            return (await db.Database.SqlQuery<int>($"""
                SELECT 1 AS "Value" FROM two_step_challenges WHERE "Id" = {id} AND "TokenHash" = {h} AND "UsedAt" IS NULL AND "ExpiresAt" > now()
                """).ToListAsync()).Count > 0;
        return await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE two_step_challenges SET "UsedAt" = now() WHERE "Id" = {id} AND "TokenHash" = {h} AND "UsedAt" IS NULL AND "ExpiresAt" > now()
              AND "UserId" = {userId} AND "ActionType" = {actionType}
            """) == 1;
    }

    // The retried request's rblx-challenge-* headers: a verified, unused challenge for this user and action.
    public static async Task<(bool Ok, bool RememberDevice)> RedeemAsync(HttpRequest request, AppDb db, IConfiguration cfg, long userId, string actionType)
    {
        if (!string.Equals(request.Headers["rblx-challenge-type"].ToString(), "twostepverification", StringComparison.OrdinalIgnoreCase)) return (false, false);
        var meta = ParseMetadata(request.Headers["rblx-challenge-metadata"].ToString());
        var ok = await TokenMatchesAsync(db, cfg, request.Headers["rblx-challenge-id"].ToString(), meta?.Token, consume: true, userId, actionType);
        return (ok, ok && meta!.RememberDevice);
    }

    public static void Headers(HttpResponse response, Row e, bool showRememberDevice)
    {
        var metadata = JsonSerializer.Serialize(new { userId = e.UserId.ToString(), challengeId = e.Id, shouldShowRememberDeviceCheckbox = showRememberDevice, actionType = e.ActionType });
        response.Headers["rblx-challenge-id"] = e.Id;
        response.Headers["rblx-challenge-type"] = "twostepverification";
        response.Headers["rblx-challenge-metadata"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(metadata));
    }
}
