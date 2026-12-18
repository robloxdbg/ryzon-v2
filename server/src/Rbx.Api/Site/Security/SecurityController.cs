using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site.Security;

// What Roblox's Security tab has no UI for (Settings add-on brand/addons/settings/security-*.js): trusted devices,
// the account's security log, and email code entry. Plus the Safety Toolbox's read/reset API (/__admin/api/security).
[ApiController]
public class SecurityController(AppDb db, IConfiguration cfg) : ControllerBase
{
    static string Millis(DateTime t) => new DateTimeOffset(DateTime.SpecifyKind(t, DateTimeKind.Utc)).ToUnixTimeMilliseconds().ToString();

    [HttpGet("/_h/ryzon/security")]
    public async Task<object> Overview()
    {
        var me = HttpContext.RequireUser();
        var email = await EmailVerification.StateAsync(db, me.Id);
        var recovery = await SecurityStore.RecoveryInfoAsync(db, me.Id);
        var events = await SecurityStore.EventsAsync(db, me.Id, 30);
        return new
        {
            userId = me.Id,
            authenticator =await SecurityStore.TotpSinceAsync(db, me.Id) is { } since ? Millis(since) : null,
            discordCodes = await SecurityStore.DiscordTwoStepAsync(db, me.Id),
            recoveryCodes = recovery.ActiveCount,
            thisDeviceTrusted = await SecurityStore.IsTrustedAsync(db, cfg, HttpContext, me.Id),
            devices = (await SecurityStore.DevicesAsync(db, me.Id)).Select(d => new { d.Id, d.Label, d.Ip, created = Millis(d.CreatedAt), expires = Millis(d.ExpiresAt), lastUsed = d.LastUsedAt is { } l ? Millis(l) : null }),
            events = events.Select(e => new { e.Kind, e.Ip, device = SecurityStore.Label(e.UserAgent), at = Millis(e.CreatedAt) }),
            email = new { address = email.Email, verified = email.VerifiedAt is not null, pending = email.Pending, sendingConfigured = EmailVerification.Sender(HttpContext.RequestServices).Configured },
        };
    }

    [HttpPost("/_h/ryzon/security/devices/{id:long}/revoke")]
    public async Task<object> Revoke(long id)
    {
        var me = HttpContext.RequireUser();
        if (await SecurityStore.RevokeDeviceAsync(db, me.Id, id) == 0) throw ApiException.NotFound("That device is not trusted.");
        await SecurityStore.LogAsync(db, HttpContext, me.Id, "device-revoked");
        return new { };
    }

    [HttpPost("/_h/ryzon/security/devices/revoke-all")]
    public async Task<object> RevokeAll()
    {
        var me = HttpContext.RequireUser();
        await SecurityStore.RevokeAllDevicesAsync(db, HttpContext, me.Id, "by-user");
        return new { };
    }

    public record CodeBody(string? Code);

    // Roblox's "Verify email" (resend) and the code the add-on asks for.
    [HttpPost("/_h/accountsettings/v1/email/verify")]
    [HttpPost("/v1/email/verify")]
    public async Task<object> Resend()
    {
        await EmailVerification.ResendAsync(db, cfg, HttpContext, HttpContext.RequireUser().Id);
        return new { };
    }

    [HttpPost("/_h/accountsettings/v1/email/verify-code")]
    public async Task<object> VerifyEmail(CodeBody req)
    {
        await EmailVerification.VerifyAsync(db, cfg, HttpContext, HttpContext.RequireUser().Id, req.Code);
        return new { };
    }

    // ---- Safety Toolbox ---------------------------------------------------------------------------------------------
    [HttpGet("/__admin/api/security/events")]
    public async Task<object> AdminEvents([FromQuery] long userId, [FromQuery] int limit = 100)
    {
        var me = await StaffGate.RequireAsync(HttpContext, db, "account_integrity", "moderators");
        var user = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => new { u.Id, u.Username }).FirstOrDefaultAsync() ?? throw ApiException.NotFound("No such user.");
        var events = await SecurityStore.EventsAsync(db, userId, Math.Clamp(limit, 1, 500));
        var sessions = await SecurityStore.SessionsAsync(db, userId);
        var email = await EmailVerification.StateAsync(db, userId);
        return new
        {
            user,
            twoStep = new { authenticatorSince = await SecurityStore.TotpSinceAsync(db, userId), discordCodes = await SecurityStore.DiscordTwoStepAsync(db, userId), recoveryCodes = (await SecurityStore.RecoveryInfoAsync(db, userId)).ActiveCount },
            // Email addresses are for account_integrity only, as on the Users page (AdminPanelUsers).
            email = new { address = StaffGate.Allowed(StaffGate.RolesOf(me), "account_integrity") ? email.Email : null, verified = email.VerifiedAt is not null },
            devices = (await SecurityStore.DevicesAsync(db, userId)).Select(d => d with { Ip = IpDisplay.Mask(d.Ip) }),
            sessions = sessions.Select(s => new { s.CreatedAt, s.LastSeenAt, Ip = IpDisplay.Mask(s.Ip), device = SecurityStore.Label(s.UserAgent) }),
            events = events.Select(e => new { e.Id, e.Kind, Ip = IpDisplay.Mask(e.Ip), device = SecurityStore.Label(e.UserAgent), Details = IpDisplay.MaskText(e.Details), e.CreatedAt }),
        };
    }

    public record ResetBody(long UserId, string? Reason);

    // Lost authenticator + recovery codes: staff turn two-step off, end every session and trusted device. Audited.
    [HttpPost("/__admin/api/security/reset-2fa")]
    public async Task<object> AdminReset(ResetBody req)
    {
        var admin = await StaffGate.RequireAsync(HttpContext, db, "account_integrity");
        if (string.IsNullOrWhiteSpace(req.Reason)) throw ApiException.BadRequest(1, "Give a reason.");
        if (req.UserId == admin.Id) throw ApiException.BadRequest(2, "Ask another staff member to reset your own two-step.");
        var target = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == req.UserId) ?? throw ApiException.NotFound("No such user.");
        if (target.IsAdmin && !StaffGate.RolesOf(admin).Contains("admins")) throw ApiException.Forbidden(2, "Only full admins can reset a staff account's two-step.");
        await SecurityStore.DisableTotpAsync(db, req.UserId);
        await db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM two_step_configs WHERE "UserId" = {req.UserId}""");
        await SecurityStore.RevokeAllDevicesAsync(db, HttpContext, req.UserId, "staff-2fa-reset");
        await db.Sessions.Where(s => s.UserId == req.UserId).ExecuteDeleteAsync();
        SessionCache.Clear();
        await SecurityStore.LogAsync(db, null, req.UserId, "two-step-reset-by-staff", admin.Username);
        await StaffGate.AuditAsync(db, admin.Id, "security-reset-2fa", "User", req.UserId, req.Reason.Trim());
        if (await db.EconomyAccounts.AsNoTracking().Where(a => a.UserId == req.UserId).Select(a => a.DiscordId).FirstOrDefaultAsync() is { } discord)
            await HttpContext.RequestServices.GetRequiredService<DiscordDm>().Send(discord, "Two-step verification was reset",
                "Ryzon staff turned off two-step verification on your account and signed it out everywhere. If you did not ask for this, change your password and contact support.");
        return new { };
    }
}
