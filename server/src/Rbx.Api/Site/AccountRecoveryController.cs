using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// Roblox's account recovery service, behind its own Forgot Password or Username page (AccountRecovery.js).
// The account's contact method is its linked Discord: the page asks for the username, then for the Discord
// username (shown masked as the hint), and the code is DMed there. Verified sessions reset the password
// through /v2/passwords/reset (AuthController.ResetPassword). Error codes are Roblox's:
// 3 identifier invalid, 4 too many requests, 6 invalid code, 7 invalid user.
[ApiController]
public class AccountRecoveryController(AppDb db, DiscordDm dm, TimeProvider clock) : ControllerBase
{
    const string Required = "RECOVERY_STATE_CONTACT_METHOD_VERIFICATION_REQUIRED";
    const string Awaiting = "RECOVERY_STATE_AWAITING_CONTACT_METHOD_VERIFICATION";
    const string Verified = "RECOVERY_STATE_ACCOUNT_VERIFIED";

    public sealed class Session
    {
        public required string Id { get; init; }
        public required long UserId { get; init; }
        public required DateTime Expires { get; set; }
        public string? CodeHash; public DateTime CodeExpires; public DateTime? Sent; public int Sends, Tries;
        public bool Verified, Used;
    }

    static readonly ConcurrentDictionary<string, Session> Sessions = new();
    static readonly ConcurrentDictionary<(long UserId, bool Known), (int Count, DateTime Window)> Requests = new();
    // Code tries per account per day: new sessions and resends each bring 5 more, which adds up to thousands of guesses.
    const int MaxGuessesPerDay = 20;

    DateTime Now => clock.GetUtcNow().UtcDateTime;

    Session Get(string? id) =>
        id is not null && Sessions.TryGetValue(id, out var s) && s.Expires >= Now && !s.Used ? s : throw ApiException.BadRequest(1, "Unknown error.");

    /// <summary>The verified, unused recovery session for a password reset, or null.</summary>
    public static Session? VerifiedSession(string? id, long userId, DateTime now) =>
        id is not null && Sessions.TryGetValue(id, out var s) && s.UserId == userId && s.Verified && !s.Used && s.Expires >= now ? s : null;

    public record RequestRecoveryBody(string? Identifier, string? IdentifierType, string? RecoverySessionId, string[]? RequestedRecoveryTypes);

    [HttpPost("/_h/apis/account-recovery-service/v1/request-recovery")]
    public async Task<object> RequestRecovery(RequestRecoveryBody req)
    {
        var identifier = (req.Identifier ?? "").Trim().TrimStart('@');
        if (identifier.Length == 0 || !string.Equals(req.IdentifierType, "username", StringComparison.OrdinalIgnoreCase))
            throw ApiException.BadRequest(3, "Account not found.");
        var lower = identifier.ToLowerInvariant();
        var user = await db.Users.AsNoTracking().Where(u => u.Username.ToLower() == lower).Select(u => (long?)u.Id).FirstOrDefaultAsync()
            ?? await DiscordUser(lower);
        if (user is not { } userId) throw ApiException.BadRequest(3, "Account not found.");
        var discord = await DiscordOf(userId) ?? throw ApiException.BadRequest(3, "Account not found.");
        var now = Now;
        // Anyone can start this with just a username, so addresses the owner signed in from have their own count (and tries).
        var r = Requests.AddOrUpdate((userId, await Security.SecurityStore.KnownAddressAsync(db, HttpContext, userId)), _ => (1, now), (_, v) => now - v.Window > TimeSpan.FromHours(1) ? (1, now) : (v.Count + 1, v.Window));
        if (r.Count > 10) throw new ApiException(429, 4, "Too many requests.");

        foreach (var k in Sessions.Where(p => p.Value.Expires < now).Select(p => p.Key).ToList()) Sessions.TryRemove(k, out _);
        var s = new Session { Id = Guid.NewGuid().ToString(), UserId = userId, Expires = now.AddMinutes(30) };
        Sessions[s.Id] = s;
        var name = await dm.Username(discord);
        return new
        {
            recoverySessionId = s.Id,
            recoveryState = Required,
            requestRecoveryMetadata = new { userID = userId, shouldResetPassword = true, shouldRecover2sv = false, contactMethodHint = name is { Length: > 0 } ? DiscordDm.Mask(name) : "" }
        };
    }

    async Task<long?> DiscordUser(string lower)
    {
        try { return await db.Database.SqlQuery<long>($"SELECT \"UserId\" AS \"Value\" FROM discord_profiles WHERE lower(\"Username\") = {lower}").Select(x => (long?)x).FirstOrDefaultAsync(); }
        catch (Npgsql.PostgresException) { return null; }
    }

    async Task<string?> DiscordOf(long userId) =>
        await db.EconomyAccounts.AsNoTracking().Where(a => a.UserId == userId).Select(a => a.DiscordId).FirstOrDefaultAsync() is { Length: > 0 } id ? id : null;

    public record SendCodeBody(string? ContactMethod, int ContactMethodType, string? RecoverySessionId, int ContactMethodNumber);

    // The contact method is the Discord username. A wrong one is accepted without sending anything, as Roblox does with an
    // email that is not on the account, so the page does not confirm which Discord an account uses.
    [HttpPost("/_h/apis/account-recovery-service/v1/send-code")]
    public async Task<object> SendCode(SendCodeBody req)
    {
        var s = Get(req.RecoverySessionId);
        var discord = await DiscordOf(s.UserId) ?? throw ApiException.BadRequest(3, "Account not found.");
        var typed = (req.ContactMethod ?? "").Trim().TrimStart('@');
        var name = await dm.Username(discord);
        var matches = typed.Length > 0 && (string.Equals(typed, name, StringComparison.OrdinalIgnoreCase) || typed == discord);
        if (matches) await Deliver(s, discord);
        return new { };
    }

    public record ResendBody(string? RecoverySessionId, int ContactMethodNumber);

    [HttpPost("/_h/apis/account-recovery-service/v1/resend-code")]
    public async Task<object> ResendCode(ResendBody req)
    {
        var s = Get(req.RecoverySessionId);
        if (s.CodeHash is not null || s.Sent is not null)
            await Deliver(s, await DiscordOf(s.UserId) ?? throw ApiException.BadRequest(3, "Account not found."));
        return new { };
    }

    async Task Deliver(Session s, string discord)
    {
        var now = Now;
        if (s.Sent is { } last && now - last < TimeSpan.FromSeconds(30) || s.Sends >= 5) throw new ApiException(429, 4, "Too many requests.");
        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        if (!await dm.Send(discord, "Your Ryzon account recovery code", $"**{code}**\n\nEnter it to reset your password. It expires in 15 minutes. If you did not ask for this, ignore it and do not share the code with anyone."))
            throw ApiException.BadRequest(1, "Unknown error.");
        s.CodeHash = Hash(code); s.CodeExpires = now.AddMinutes(15); s.Sent = now; s.Sends++; s.Tries = 0;
    }

    static string Hash(string c) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(c)));

    public record VerifyBody(string? RecoverySessionId, string? Code, int ContactMethodNumber);

    [HttpPost("/_h/apis/account-recovery-service/v1/verify-code")]
    public async Task<object> VerifyCode(VerifyBody req)
    {
        var s = Get(req.RecoverySessionId);
        var now = Now;
        if (s.CodeHash is not { } hash || s.CodeExpires < now || Interlocked.Increment(ref s.Tries) > 5) { s.CodeHash = null; throw ApiException.BadRequest(6, "Invalid code."); }
        // Counted before the code is compared, so parallel guesses can't exceed it.
        long attempt;
        try
        {
            attempt = await Security.SecurityStore.AttemptAsync(db, HttpContext, s.UserId, "account-recovery-fail",
                await Security.SecurityStore.KnownAddressAsync(db, HttpContext, s.UserId) ? "known address" : "new address", MaxGuessesPerDay, 24 * 60);
        }
        catch (ApiException) { throw new ApiException(429, 4, "Too many requests."); }   // the page's own code for this
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Hash((req.Code ?? "").Trim())), Encoding.UTF8.GetBytes(hash)))
            throw ApiException.BadRequest(6, "Invalid code.");
        await Security.SecurityStore.Succeeded(db, attempt);
        s.CodeHash = null; s.Verified = true; s.Expires = Now.AddMinutes(30);
        return new { recoveryState = Verified };
    }

    public record ContinueBody(string? RecoverySessionId, long UserId);

    [HttpPost("/_h/apis/account-recovery-service/v1/continue-recovery")]
    public object Continue(ContinueBody req)
    {
        var s = Get(req.RecoverySessionId);
        if (!s.Verified) return new { recoveryState = Awaiting };
        if (req.UserId != s.UserId) throw ApiException.BadRequest(7, "Invalid user.");
        return new { recoveryState = Verified };
    }

    public record SessionBody(string? RecoverySessionId);

    [HttpPost("/_h/apis/account-recovery-service/v1/recovery-session-metadata")]
    public object Metadata(SessionBody req)
    {
        var s = Get(req.RecoverySessionId);
        return new { eligibleUserIDsToRecover = s.Verified ? new[] { s.UserId } : Array.Empty<long>(), shouldAddContactMethod = false };
    }

    // Roblox adds the verified email to the account here; the Discord is already linked.
    [HttpPost("/_h/apis/account-recovery-service/v1/set-email")]
    public object SetEmail(SessionBody req) => new { };
}
