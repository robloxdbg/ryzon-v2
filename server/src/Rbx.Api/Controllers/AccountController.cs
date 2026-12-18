using System.Net.Mail;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Controllers;






[ApiController]
public partial class AccountController(AppDb db, SessionService sessions, IPasswordHasher<User> hasher, LoginLimiter limiter) : ControllerBase
{
    public const long UsernamePrice = 250;

    [GeneratedRegex(@"^[A-Za-z0-9_ ]{3,20}$")] private static partial Regex DisplayNameChars();

    async Task<User> Me() { var id = HttpContext.RequireUser().Id; return await db.Users.SingleAsync(u => u.Id == id); }

    void CheckPassword(User u, string? password)
    {
        if (!limiter.Take(u.Username)) throw new ApiException(429, 0, "Too many attempts. Please wait a bit.");
        if (string.IsNullOrEmpty(password) || password.Length > 200 || hasher.VerifyHashedPassword(u, u.PasswordHash, password) == PasswordVerificationResult.Failed)
            throw ApiException.Forbidden(8, "Your password is incorrect.");
        limiter.Reset(u.Username);
    }

    
    async Task EndOtherSessions(long userId)
    {
        var keep = HttpContext.RequireUser().TokenHash;
        await db.Sessions.Where(s => s.UserId == userId && s.TokenHash != keep).ExecuteDeleteAsync();
        SessionCache.Clear();
    }

    public record PasswordChange(string? CurrentPassword, string? NewPassword);

    [HttpPost("/_h/auth/v2/user/passwords/change")]
    [HttpPost("/v2/user/passwords/change")]
    public async Task<object> ChangePassword(PasswordChange req)
    {
        var u = await Me(); CheckPassword(u, req.CurrentPassword);
        var next = req.NewPassword ?? "";
        if (next.Length is < 8 or > 200 || string.Equals(next, u.Username, StringComparison.OrdinalIgnoreCase)) throw ApiException.BadRequest(7, "Password is too simple.");
        if (next == req.CurrentPassword) throw ApiException.BadRequest(9, "The new password must differ from the current one.");
        u.PasswordHash = hasher.HashPassword(u, next);
        await db.SaveChangesAsync();
        await EndOtherSessions(u.Id);
        await Site.Security.SecurityStore.LogAsync(db, HttpContext, u.Id, "password-changed");
        await Site.Security.SecurityStore.RevokeAllDevicesAsync(db, HttpContext, u.Id, "password-changed");
        return new { };
    }

    public record UsernameChange(string? Username, string? Password);

    
    
    // The Change Username dialog's price (Roblox charges 1000; Ryzon charges UsernamePrice).
    [HttpGet("/_h/auth/v1/username/change/price")]
    [HttpGet("/v1/username/change/price")]
    public async Task<object> UsernamePriceInfo()
    {
        await Me();
        return new { priceInRobux = UsernamePrice, basePriceInRobux = UsernamePrice, isFreeUsernameChange = false };
    }

    [HttpPost("/_h/auth/v2/username")]
    [HttpPost("/v2/username")]
    [HttpPost("/_h/auth/v1/username")]
    [HttpPost("/v1/username")]
    public async Task<object> ChangeUsername(UsernameChange req)
    {
        var u = await Me();
        if (req.Password is not null || Request.Path.Value!.Contains("/v2/")) CheckPassword(u, req.Password);
        var name = req.Username ?? "";
        if (!AuthController.ValidUsername(name)) throw ApiException.BadRequest(5, "Username is not valid.");
        if (name == u.Username) throw ApiException.BadRequest(6, "Username already taken.");
        if (await Site.OwnedUsernames.OwnerAsync(db, name) is { } owner)
            throw owner == u.Id ? ApiException.BadRequest(6, "You already own this username. Switch to it for free under Owned Usernames.") : ApiException.BadRequest(6, "Username already taken.");
        await Privacy.EnsureCanSpend(db, u.Id);
        await using var t = await db.Database.BeginTransactionAsync();
        // One change at a time per account: a second one must see the first one's name, or it pays twice and keeps the old name too.
        await Site.OwnedUsernames.LockUserAsync(db, u.Id);
        await db.Entry(u).ReloadAsync();
        if (name == u.Username) throw ApiException.BadRequest(6, "Username already taken.");
        var paid = await db.Users.Where(x => x.Id == u.Id && x.Robux >= UsernamePrice).ExecuteUpdateAsync(s => s.SetProperty(x => x.Robux, x => x.Robux - UsernamePrice));
        if (paid == 0) throw ApiException.BadRequest(10, "You do not have enough Robux to change your username.");
        var display = u.DisplayName == u.Username ? name : u.DisplayName;
        db.Transactions.Add(new Transaction { UserId = u.Id, Kind = TransactionKind.Purchase, Description = "Username change", Amount = -UsernamePrice });
        // the old name goes on the user's Previous usernames, for good
        db.UsernameHistory.Add(new UsernameHistory { UserId = u.Id, Username = u.Username, ChangedAt = DateTime.UtcNow });
        try
        {
            await db.SaveChangesAsync();
            await db.Users.Where(x => x.Id == u.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Username, name).SetProperty(x => x.DisplayName, display));
            await Site.OwnedUsernames.ReleaseIfOverLimitAsync(db, u.Id, u.Username);
        }
        catch (Exception e) when (e is DbUpdateException or Npgsql.PostgresException) { throw ApiException.BadRequest(6, "Username already taken."); }
        await t.CommitAsync();
        SessionCache.Clear(); // CurrentUser carries the username
        return new { };
    }

    public record DisplayNameChange(string? NewDisplayName);

    
    [HttpGet("/_h/users/v1/users/{id:long}/display-names/validate")]
    [HttpGet("/v1/users/{id:long}/display-names/validate")]
    public object ValidateDisplayName(long id, [FromQuery] string? displayName)
    {
        if (HttpContext.RequireUser().Id != id) throw ApiException.Forbidden(0, "You can only change your own display name.");
        CheckDisplayName(displayName);
        return new { };
    }

    static string CheckDisplayName(string? wanted)
    {
        var name = (wanted ?? "").Trim();
        if (!DisplayNameChars().IsMatch(name) || name.Contains("  ") || name.Trim().Length < 3) throw ApiException.BadRequest(2, "Display name is not valid.");
        return name;
    }

    [HttpPatch("/_h/users/v1/users/{id:long}/display-names")]
    [HttpPatch("/v1/users/{id:long}/display-names")]
    public async Task<object> ChangeDisplayName(long id, DisplayNameChange req)
    {
        var u = await Me();
        if (u.Id != id) throw ApiException.Forbidden(0, "You can only change your own display name.");
        u.DisplayName = CheckDisplayName(req.NewDisplayName);
        await db.SaveChangesAsync();
        return new { };
    }

    [HttpGet("/_h/accountsettings/v1/email")]
    [HttpGet("/v1/email")]
    // The account's real email (Site/Security/EmailVerification): an address waiting for its code shows as unverified.
    public async Task<object> Email()
    {
        var s = await Site.Security.EmailVerification.StateAsync(db, HttpContext.RequireUser().Id);
        return new { emailAddress = s.Pending ?? s.Email ?? "", verified = s.Pending is null && s.Email is not null && s.VerifiedAt is not null };
    }


    [HttpGet("/_h/accountsettings/v1/emails")]
    [HttpGet("/v1/emails")]
    public async Task<object> Emails()
    {
        var s = await Site.Security.EmailVerification.StateAsync(db, HttpContext.RequireUser().Id);
        return new { verifiedEmail = s.VerifiedAt is not null ? s.Email : null, pendingEmail = s.Pending ?? (s.VerifiedAt is null ? s.Email : null) };
    }

    
    static string Masked(string? email)
    {
        var at = email?.IndexOf('@') ?? -1;
        return email is null || at < 1 ? "" : email[..1] + new string('*', at - 1) + email[at..];
    }

    public record EmailChange(string? EmailAddress, string? Password);

    [HttpPost("/_h/accountsettings/v1/email")]
    [HttpPost("/v1/email")]
    [HttpPatch("/_h/accountsettings/v1/email")]
    [HttpPatch("/v1/email")]
    public async Task<object> SetEmail(EmailChange req)
    {
        var u = await Me(); CheckPassword(u, req.Password);
        // An empty address removes it; a new one is only saved once its emailed code is entered (email/verify-code).
        if (string.IsNullOrWhiteSpace(req.EmailAddress)) { await Site.Security.EmailVerification.RemoveAsync(db, HttpContext, u.Id); return new { }; }
        var address = Site.Security.EmailVerification.Valid(req.EmailAddress) ?? throw ApiException.BadRequest(3, "The email address is not valid.");
        await Site.Security.EmailVerification.SendCodeAsync(db, HttpContext.RequestServices.GetRequiredService<IConfiguration>(), HttpContext, u.Id, address);
        return new { };
    }

    [HttpGet("/_h/users/v1/gender")]
    [HttpGet("/v1/gender")]
    public async Task<object> Gender() => new { gender = (await Me()).Gender };

    public record GenderChange(int Gender);

    
    [HttpPost("/_h/users/v1/gender")]
    [HttpPost("/v1/gender")]
    public async Task<object> SetGender(GenderChange req)
    {
        var u = await Me();
        u.Gender = req.Gender is >= 1 and <= 3 ? req.Gender : throw ApiException.BadRequest(1, "Invalid gender.");
        await db.SaveChangesAsync();
        return new { };
    }

    [HttpGet("/_h/users/v1/birthdate")]
    [HttpGet("/v1/birthdate")]
    public async Task<object> Birthdate()
    {
        var b = (await Me()).Birthdate;
        return new { birthMonth = b.Month, birthDay = b.Day, birthYear = b.Year };
    }

    public record BirthdateChange(int BirthMonth, int BirthDay, int BirthYear, string? Password);

    [HttpPost("/_h/users/v1/birthdate")]
    [HttpPost("/v1/birthdate")]
    public async Task<object> SetBirthdate(BirthdateChange req)
    {
        var u = await Me();
        if (req.Password is not null) CheckPassword(u, req.Password);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        DateOnly birth;
        try { birth = new DateOnly(req.BirthYear, req.BirthMonth, req.BirthDay); }
        catch (ArgumentOutOfRangeException) { throw ApiException.BadRequest(1, "Birthday is not valid."); }
        if (birth > today || AuthController.AgeOn(birth, today) > 120) throw ApiException.BadRequest(1, "Birthday is not valid.");
        
        if (AuthController.AgeOn(birth, today) < 13 != u.IsUnder13) throw ApiException.BadRequest(2, "This change needs help from support.");
        u.Birthdate = birth;
        await db.SaveChangesAsync();
        return new { };
    }

    

    
    [HttpGet("/_h/apis/hba-service/v1/getServerNonce")]
    public IActionResult ServerNonce() => new JsonResult(Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)));

    [HttpGet("/_h/accountinformation/v1/phone")]
    [HttpGet("/v1/phone")]
    public object Phone() { HttpContext.RequireUser(); return new { countryCode = (string?)null, prefix = (string?)null, phone = (string?)null, isVerified = false, verificationCodeLength = 6, canBypassPasswordForPhoneUpdate = false }; }

    [HttpGet("/_h/auth/v1/xbox/connection")]
    public object Xbox() { HttpContext.RequireUser(); return new { hasConnectedXboxAccount = false, gamertag = (string?)null }; }

    
    [HttpGet("/_h/auth/v1/palisades-live/is-live")]
    public IActionResult PlayStation() => new JsonResult(false);

    [HttpGet("/_h/apis/transfer/v1/robux-transfer/user-transfer-limit")]
    [HttpGet("/v1/robux-transfer/user-transfer-limit")]
    public object TransferLimit() { HttpContext.RequireUser(); return new { perTransferLimit = 0, dailyLimit = 0, monthlyLimit = 0, isHigherLimitEligible = false, isEligibleForHigherLimitsUpsell = false }; }

    [HttpGet("/_h/apis/payments-gateway/v1/payment-profiles")]
    public object PaymentProfiles() { HttpContext.RequireUser(); return Array.Empty<object>(); }

    [HttpGet("/_h/apis/payments-gateway/v1/stripe/enabled-for-user")]
    public object StripeEnabled() => new { isEnabled = false };

    [HttpGet("/_h/apis/credit-balance/v1/get-credit-balance")]
    public object CreditBalance() { HttpContext.RequireUser(); return new { balance = 0, currencyCode = "USD" }; }

    

    
    static string Name(string hash) => hash[..16];
    static string Millis(DateTime utc) => new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeMilliseconds().ToString();

    [HttpGet("/_h/apis/token-metadata-service/v1/sessions")]
    public async Task<object> Sessions()
    {
        var me = HttpContext.RequireUser();
        var rows = await Site.Security.SecurityStore.SessionsAsync(db, me.Id);
        return new
        {
            sessions = rows.Select(s => new
            {
                token = Name(s.TokenHash), isCurrentSession = s.TokenHash == me.TokenHash,
                createdTimestampEpochMilliseconds = Millis(s.CreatedAt),
                lastAccessedTimestampEpochMilliseconds = Millis(s.LastSeenAt ?? s.CreatedAt), lastAccessedIp = s.Ip,
                parentSessionToken = (string?)null, agent = Site.Security.SecurityStore.AgentInfo(s.UserAgent), location = (object?)null,
            }),
            hasMore = false, nextCursor = "",
        };
    }

    public record SessionName(string? Token);

    [HttpPost("/_h/apis/token-metadata-service/v1/logout")]
    public async Task<object> EndSession(SessionName req)
    {
        var me = HttpContext.RequireUser();
        if (req.Token is not { Length: 16 } token) throw ApiException.BadRequest(1, "Invalid session.");
        var n = await db.Sessions.Where(s => s.UserId == me.Id && s.TokenHash.StartsWith(token) && s.TokenHash != me.TokenHash).ExecuteDeleteAsync();
        SessionCache.Clear();
        if (n > 0) await Site.Security.SecurityStore.LogAsync(db, HttpContext, me.Id, "session-ended");
        return new { };
    }

    [HttpPost("/_h/auth/v1/logoutfromallsessionsandreauthenticate")]
    [HttpPost("/_h/auth/v2/logoutfromallsessionsandreauthenticate")]
    public async Task<object> EndAll()
    {
        var id = HttpContext.RequireUser().Id;
        await EndOtherSessions(id);
        await Site.Security.SecurityStore.LogAsync(db, HttpContext, id, "signed-out-everywhere");
        await Site.Security.SecurityStore.RevokeAllDevicesAsync(db, HttpContext, id, "signed-out-everywhere");
        return new { };
    }
}
