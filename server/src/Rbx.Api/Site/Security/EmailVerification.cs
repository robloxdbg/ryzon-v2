using System.Net.Mail;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site.Security;

// Email address + verification by a 6-digit code mailed from support@ryzon.wtf. The address being verified waits in
// email_codes and only becomes users.Email (with EmailVerifiedAt) once its code is entered. Codes are HMAC-hashed,
// expire after 15 minutes, die after 5 wrong tries (20 a day per account, over all its codes); sends have a 60 s cooldown, 5 per hour per account, 20 per hour
// per IP, 5 per hour per destination address. Without SMTP config nothing is stored and the caller gets "not set up yet".
public static class EmailVerification
{
    public static IEmailSender Sender(IServiceProvider sp) =>
        sp.GetService<IEmailSender>() ?? ActivatorUtilities.CreateInstance<SmtpEmailSender>(sp);

    public static string? Valid(string? raw)
    {
        var address = (raw ?? "").Trim();
        if (address.Length is 0 or > 254 || !MailAddress.TryCreate(address, out var parsed) || parsed.Address != address
            || !address[(address.IndexOf('@') + 1)..].Contains('.') || address.Any(char.IsWhiteSpace)) return null;
        return address;
    }

    public record State(string? Email, DateTime? VerifiedAt, string? Pending, DateTime? PendingSentAt);

    public static async Task<State> StateAsync(AppDb db, long userId) =>
        (await db.Database.SqlQuery<State>($"""
            SELECT u."Email", u."EmailVerifiedAt" AS "VerifiedAt", c."Email" AS "Pending", c."SentAt" AS "PendingSentAt"
            FROM users u LEFT JOIN email_codes c ON c."UserId" = u."Id" AND c."UsedAt" IS NULL AND c."ExpiresAt" > now() AND c."Tries" < 5
            WHERE u."Id" = {userId}
            """).ToListAsync()).Single();

    static Task<bool> TakenAsync(AppDb db, long userId, string email) =>
        db.Database.SqlQuery<int>($"""SELECT 1 AS "Value" FROM users WHERE lower("Email") = lower({email}) AND "EmailVerifiedAt" IS NOT NULL AND "Id" <> {userId}""").AnyAsync();

    public static async Task SendCodeAsync(AppDb db, IConfiguration cfg, HttpContext ctx, long userId, string email)
    {
        var sender = Sender(ctx.RequestServices);
        if (!sender.Configured) throw ApiException.BadRequest(30, "Email sending is not set up yet on Ryzon, so the address can't be verified right now.");
        var to = email.ToLowerInvariant();
        var hourAgo = DateTime.UtcNow.AddHours(-1);
        if (await SecurityStore.CountAsync(db, userId, null, "email-code-sent", TimeSpan.FromHours(1)) >= 5
            || await SecurityStore.CountAsync(db, null, SecurityStore.Ip(ctx), "email-code-sent", TimeSpan.FromHours(1)) >= 20
            || await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM security_events WHERE "Kind" = 'email-code-sent' AND "Details" = {to} AND "CreatedAt" > {hourAgo}""").SingleAsync() >= 5)
            throw new ApiException(429, 5, "Too many codes sent. Try again in an hour.");
        // After the caps, and counted by them: the answer tells whether an address has an account here.
        if (await TakenAsync(db, userId, email))
        {
            await SecurityStore.LogAsync(db, ctx, userId, "email-code-sent", to);
            throw ApiException.BadRequest(32, "That email address is already verified on another account.");
        }
        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        var hash = await SecurityStore.Mac(db, cfg, $"email:{userId}:{email.ToLowerInvariant()}", code);
        var expires = DateTime.UtcNow.AddMinutes(15);
        var cooldown = DateTime.UtcNow.AddSeconds(-60);
        // The cooldown is part of the write, so two quick clicks can't both send.
        var claimed = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO email_codes ("UserId", "Email", "CodeHash", "SentAt", "ExpiresAt", "Tries", "UsedAt") VALUES ({userId}, {email}, {hash}, now(), {expires}, 0, NULL)
            ON CONFLICT ("UserId") DO UPDATE SET "Email" = EXCLUDED."Email", "CodeHash" = EXCLUDED."CodeHash", "SentAt" = now(), "ExpiresAt" = EXCLUDED."ExpiresAt", "Tries" = 0, "UsedAt" = NULL
            WHERE email_codes."SentAt" < {cooldown}
            """);
        if (claimed == 0) throw new ApiException(429, 6, "A code was just sent. Wait a minute before asking for another.");
        await SecurityStore.LogAsync(db, ctx, userId, "email-code-sent", to); // Details = destination, for the per-address cap
        try
        {
            await sender.SendAsync(email, "Your Ryzon verification code",
                $"Your Ryzon verification code is {code}\n\nEnter it in Settings to verify this email address. It expires in 15 minutes.\n\nIf you didn't ask for this, you can ignore this email.");
        }
        catch
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM email_codes WHERE "UserId" = {userId} AND "CodeHash" = {hash}""");
            throw;
        }
    }

    public static async Task ResendAsync(AppDb db, IConfiguration cfg, HttpContext ctx, long userId)
    {
        var s = await StateAsync(db, userId);
        var target = s.Pending ?? (s.VerifiedAt is null ? s.Email : null) ?? throw ApiException.BadRequest(3, "There is no unverified email address to verify.");
        await SendCodeAsync(db, cfg, ctx, userId, target);
    }

    record Pending(string Email, string CodeHash);

    public static async Task VerifyAsync(AppDb db, IConfiguration cfg, HttpContext ctx, long userId, string? code)
    {
        code = (code ?? "").Trim();
        var attempt = await SecurityStore.AttemptAsync(db, ctx, userId, "email-verify-failed", SecurityStore.Settings, max: 20, minutes: 24 * 60);
        // The try is counted before the code is compared (conditional UPDATE), so parallel guesses can't exceed 5.
        var row = (await db.Database.SqlQuery<Pending>($"""
            UPDATE email_codes SET "Tries" = "Tries" + 1 WHERE "UserId" = {userId} AND "UsedAt" IS NULL AND "ExpiresAt" > now() AND "Tries" < 5
            RETURNING "Email", "CodeHash"
            """).ToListAsync()).FirstOrDefault()
            ?? throw ApiException.BadRequest(11, "This code has expired or was entered wrong too many times. Ask for a new code.");
        var hash = await SecurityStore.Mac(db, cfg, $"email:{userId}:{row.Email.ToLowerInvariant()}", code);
        if (code.Length != 6 || !SecurityStore.FixedEq(hash, row.CodeHash)
            || await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE email_codes SET "UsedAt" = now() WHERE "UserId" = {userId} AND "CodeHash" = {hash} AND "UsedAt" IS NULL""") != 1)
            throw ApiException.BadRequest(10, "That code is not right.");
        await SecurityStore.Succeeded(db, attempt);
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext('email:' || lower({row.Email})))");
        if (await TakenAsync(db, userId, row.Email)) throw ApiException.BadRequest(32, "That email address is already verified on another account.");
        await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE users SET "Email" = {row.Email}, "EmailVerifiedAt" = now() WHERE "Id" = {userId}""");
        await tx.CommitAsync();
        await SecurityStore.LogAsync(db, ctx, userId, "email-verified", row.Email[(row.Email.IndexOf('@') + 1)..]);
    }

    public static async Task RemoveAsync(AppDb db, HttpContext ctx, long userId)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE users SET "Email" = NULL, "EmailVerifiedAt" = NULL WHERE "Id" = {userId}""");
        await db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM email_codes WHERE "UserId" = {userId}""");
        await SecurityStore.LogAsync(db, ctx, userId, "email-removed");
    }
}
