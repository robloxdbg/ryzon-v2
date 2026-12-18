using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site.Security;

// Account security state: authenticator (TOTP), recovery codes, trusted devices, the security event log and server keys.
// All raw SQL on the tables in Schema; secrets are encrypted (TOTP) or HMAC-hashed (codes, tokens) before they are stored.
public static class SecurityStore
{
    public const string Schema = """
        ALTER TABLE users ADD COLUMN IF NOT EXISTS "EmailVerifiedAt" timestamptz;
        ALTER TABLE sessions ADD COLUMN IF NOT EXISTS "Ip" text;
        ALTER TABLE sessions ADD COLUMN IF NOT EXISTS "UserAgent" text;
        ALTER TABLE sessions ADD COLUMN IF NOT EXISTS "LastSeenAt" timestamptz;
        ALTER TABLE sessions ADD COLUMN IF NOT EXISTS "TwoStepAt" timestamptz;
        CREATE TABLE IF NOT EXISTS two_step_configs ("UserId" bigint PRIMARY KEY, "EnabledAt" timestamptz NOT NULL DEFAULT now());
        CREATE TABLE IF NOT EXISTS security_keys ("Name" text PRIMARY KEY, "Value" text NOT NULL);
        CREATE TABLE IF NOT EXISTS user_totp (
            "UserId" bigint PRIMARY KEY REFERENCES users("Id") ON DELETE CASCADE,
            "Secret" text, "EnabledAt" timestamptz, "PendingSecret" text, "PendingToken" text, "PendingAt" timestamptz,
            "LastStep" bigint NOT NULL DEFAULT 0);
        CREATE TABLE IF NOT EXISTS recovery_codes (
            "Id" bigserial PRIMARY KEY, "UserId" bigint NOT NULL REFERENCES users("Id") ON DELETE CASCADE,
            "CodeHash" text NOT NULL, "CreatedAt" timestamptz NOT NULL DEFAULT now(), "UsedAt" timestamptz);
        CREATE INDEX IF NOT EXISTS ix_recovery_codes_user ON recovery_codes ("UserId");
        CREATE TABLE IF NOT EXISTS trusted_devices (
            "Id" bigserial PRIMARY KEY, "UserId" bigint NOT NULL REFERENCES users("Id") ON DELETE CASCADE,
            "TokenHash" text NOT NULL UNIQUE, "Label" text NOT NULL DEFAULT '', "Ip" text,
            "CreatedAt" timestamptz NOT NULL DEFAULT now(), "ExpiresAt" timestamptz NOT NULL, "LastUsedAt" timestamptz, "RevokedAt" timestamptz);
        CREATE INDEX IF NOT EXISTS ix_trusted_devices_user ON trusted_devices ("UserId");
        CREATE TABLE IF NOT EXISTS security_events (
            "Id" bigserial PRIMARY KEY, "UserId" bigint NULL, "Kind" text NOT NULL, "Ip" text, "UserAgent" text,
            "Details" text NOT NULL DEFAULT '', "CreatedAt" timestamptz NOT NULL DEFAULT now());
        CREATE INDEX IF NOT EXISTS ix_security_events_user ON security_events ("UserId", "CreatedAt" DESC);
        CREATE INDEX IF NOT EXISTS ix_security_events_kind_ip ON security_events ("Kind", "Ip", "CreatedAt" DESC);
        CREATE TABLE IF NOT EXISTS two_step_challenges (
            "Id" text PRIMARY KEY, "UserId" bigint NOT NULL, "ActionType" text NOT NULL DEFAULT 'Login',
            "CreatedAt" timestamptz NOT NULL DEFAULT now(), "ExpiresAt" timestamptz NOT NULL,
            "CodeHash" text, "CodeExpiresAt" timestamptz, "CodeSentAt" timestamptz, "Sends" int NOT NULL DEFAULT 0,
            "Tries" int NOT NULL DEFAULT 0, "TokenHash" text, "UsedAt" timestamptz);
        CREATE INDEX IF NOT EXISTS ix_two_step_challenges_expires ON two_step_challenges ("ExpiresAt");
        CREATE TABLE IF NOT EXISTS email_codes (
            "UserId" bigint PRIMARY KEY REFERENCES users("Id") ON DELETE CASCADE, "Email" text NOT NULL,
            "CodeHash" text NOT NULL, "SentAt" timestamptz NOT NULL, "ExpiresAt" timestamptz NOT NULL,
            "Tries" int NOT NULL DEFAULT 0, "UsedAt" timestamptz);
        -- Once: full admins from before toolboxRoles existed get it written out (StaffGate.RolesOf no longer assumes it).
        DO $$ BEGIN
            IF NOT EXISTS (SELECT 1 FROM security_keys WHERE "Name" = 'staff-roles-explicit') THEN
                UPDATE users SET "Settings" = (COALESCE(NULLIF(btrim("Settings"), ''), '{}')::jsonb || '{"toolboxRoles":["admins"]}'::jsonb)::text
                    WHERE "IsAdmin" AND COALESCE("Settings", '') NOT LIKE '%"toolboxRoles"%';
                INSERT INTO security_keys ("Name", "Value") VALUES ('staff-roles-explicit', 'done');
            END IF;
        END $$;
        """;

    public const int TrustDays = 14;
    public const string TrustCookie = "rz_trust";

    // ---- keys -------------------------------------------------------------------------------------------------------
    // Master key from config Security:Key (base64, >= 32 bytes). Without it a random key is created once and kept in
    // security_keys, so secrets survive restarts; the config key is better (a DB dump alone then can't decrypt them).
    static byte[]? _master;
    static readonly SemaphoreSlim KeyLock = new(1, 1);

    static async Task<byte[]> Master(AppDb db, IConfiguration cfg)
    {
        if (_master is { } m) return m;
        await KeyLock.WaitAsync();
        try
        {
            if (_master is { } m2) return m2;
            if (cfg["Security:Key"] is { Length: > 0 } configured)
            {
                var k = Convert.FromBase64String(configured);
                if (k.Length < 32) throw new InvalidOperationException("Security:Key must be at least 32 bytes (base64).");
                return _master = k;
            }
            var fresh = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            await db.Database.ExecuteSqlInterpolatedAsync($"""INSERT INTO security_keys ("Name", "Value") VALUES ('master', {fresh}) ON CONFLICT DO NOTHING""");
            var stored = await db.Database.SqlQuery<string>($"""SELECT "Value" FROM security_keys WHERE "Name" = 'master'""").SingleAsync();
            return _master = Convert.FromBase64String(stored);
        }
        finally { KeyLock.Release(); }
    }

    static async Task<byte[]> SubKey(AppDb db, IConfiguration cfg, string purpose) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, await Master(db, cfg), 32, info: Encoding.UTF8.GetBytes(purpose));

    // Keyed hash for codes and tokens (a leaked table can't be brute-forced offline without the key).
    public static async Task<string> Mac(AppDb db, IConfiguration cfg, string purpose, string value) =>
        Convert.ToHexString(HMACSHA256.HashData(await SubKey(db, cfg, "mac:" + purpose), Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    static async Task<string> Encrypt(AppDb db, IConfiguration cfg, long userId, byte[] plain)
    {
        using var aes = new AesGcm(await SubKey(db, cfg, "totp"), 16);
        var nonce = RandomNumberGenerator.GetBytes(12); var tag = new byte[16]; var ct = new byte[plain.Length];
        aes.Encrypt(nonce, plain, ct, tag, BitConverter.GetBytes(userId));
        return "v1:" + Convert.ToBase64String([.. nonce, .. tag, .. ct]);
    }

    static async Task<byte[]> Decrypt(AppDb db, IConfiguration cfg, long userId, string stored)
    {
        var raw = Convert.FromBase64String(stored[3..]);
        using var aes = new AesGcm(await SubKey(db, cfg, "totp"), 16);
        var plain = new byte[raw.Length - 28];
        aes.Decrypt(raw.AsSpan(0, 12), raw.AsSpan(28), raw.AsSpan(12, 16), plain, BitConverter.GetBytes(userId));
        return plain;
    }

    // ---- request info -----------------------------------------------------------------------------------------------
    public static string? Ip(HttpContext ctx) => MarketLimiter.ClientIp(ctx);   // ignores proxy headers the client wrote itself

    public static string Agent(HttpContext ctx) { var ua = ctx.Request.Headers.UserAgent.ToString(); return ua.Length > 400 ? ua[..400] : ua; }

    // "Chrome on Windows" from a user agent, for device lists.
    public static string Label(string? ua)
    {
        ua ??= "";
        string browser = DeviceMetaMiddleware.IsMobileApp(ua) ? "Roblox app" : ua.Contains("Edg/") ? "Edge" : ua.Contains("OPR/") ? "Opera" : ua.Contains("Firefox/") ? "Firefox"
            : ua.Contains("Chrome/") ? "Chrome" : ua.Contains("Safari/") ? "Safari" : ua.StartsWith("Roblox/") ? "Roblox app" : "Browser";
        string os = DeviceMetaMiddleware.IsAndroidApp(ua) ? "Android" : ua.Contains("Windows") ? "Windows" : ua.Contains("iPhone") || ua.Contains("iPad") ? "iOS" : ua.Contains("Android") ? "Android"
            : ua.Contains("Mac OS X") ? "macOS" : ua.Contains("Linux") ? "Linux" : "";
        return os.Length > 0 ? $"{browser} on {os}" : browser;
    }

    // ---- events -----------------------------------------------------------------------------------------------------
    public static Task LogAsync(AppDb db, HttpContext? ctx, long? userId, string kind, string details = "") =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO security_events ("UserId", "Kind", "Ip", "UserAgent", "Details") VALUES ({userId}, {kind}, {(ctx is null ? null : Ip(ctx))}, {(ctx is null ? null : Agent(ctx))}, {(details.Length > 1000 ? details[..1000] : details)})
            """);

    public static Task<int> CountAsync(AppDb db, long? userId, string? ip, string kind, TimeSpan window)
    {
        var since = DateTime.UtcNow - window;
        return userId is { } u
            ? db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM security_events WHERE "UserId" = {u} AND "Kind" = {kind} AND "CreatedAt" > {since}""").SingleAsync()
            : db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM security_events WHERE "Ip" = {ip} AND "Kind" = {kind} AND "CreatedAt" > {since}""").SingleAsync();
    }

    public record EventRow(long Id, long? UserId, string Kind, string? Ip, string? UserAgent, string Details, DateTime CreatedAt);

    public static Task<List<EventRow>> EventsAsync(AppDb db, long userId, int limit) =>
        db.Database.SqlQuery<EventRow>($"""
            SELECT "Id", "UserId", "Kind", "Ip", "UserAgent", "Details", "CreatedAt" FROM security_events
            WHERE "UserId" = {userId} ORDER BY "CreatedAt" DESC LIMIT {limit}
            """).ToListAsync();

    // ---- two-step status --------------------------------------------------------------------------------------------
    public static Task<bool> TotpEnabledAsync(AppDb db, long userId) =>
        db.Database.SqlQuery<int>($"""SELECT 1 AS "Value" FROM user_totp WHERE "UserId" = {userId} AND "Secret" IS NOT NULL""").AnyAsync();

    public static Task<bool> DiscordTwoStepAsync(AppDb db, long userId) =>
        db.Database.SqlQuery<int>($"""SELECT 1 AS "Value" FROM two_step_configs WHERE "UserId" = {userId}""").AnyAsync();

    public static async Task<bool> AnyTwoStepAsync(AppDb db, long userId) => await TotpEnabledAsync(db, userId) || await DiscordTwoStepAsync(db, userId);

    public static Task<DateTime?> TotpSinceAsync(AppDb db, long userId) =>
        db.Database.SqlQuery<DateTime?>($"""SELECT "EnabledAt" AS "Value" FROM user_totp WHERE "UserId" = {userId} AND "Secret" IS NOT NULL""").FirstOrDefaultAsync();

    // ---- authenticator enrolment ------------------------------------------------------------------------------------
    // A pending secret (10 min) plus a setup token the page sends back with the first code.
    public static async Task<(string SetupToken, byte[] Key)> BeginTotpAsync(AppDb db, IConfiguration cfg, long userId)
    {
        var key = RandomNumberGenerator.GetBytes(20);
        var setup = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var enc = await Encrypt(db, cfg, userId, key);
        var tok = await Mac(db, cfg, "totp-setup", setup);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO user_totp ("UserId", "PendingSecret", "PendingToken", "PendingAt") VALUES ({userId}, {enc}, {tok}, now())
            ON CONFLICT ("UserId") DO UPDATE SET "PendingSecret" = EXCLUDED."PendingSecret", "PendingToken" = EXCLUDED."PendingToken", "PendingAt" = now()
            """);
        return (setup, key);
    }

    record Pending(string? PendingSecret, string? PendingToken, DateTime? PendingAt);

    // Turns the pending secret on if the code matches it. False on a wrong code; throws when there's nothing to confirm.
    public static async Task<bool> ConfirmTotpAsync(AppDb db, IConfiguration cfg, long userId, string? setupToken, string? code)
    {
        var p = await db.Database.SqlQuery<Pending>($"""SELECT "PendingSecret", "PendingToken", "PendingAt" FROM user_totp WHERE "UserId" = {userId}""").FirstOrDefaultAsync();
        if (p?.PendingSecret is null || p.PendingAt < DateTime.UtcNow.AddMinutes(-10)) throw ApiException.BadRequest(1, "This setup expired. Start again.");
        if (setupToken is null || !FixedEq(await Mac(db, cfg, "totp-setup", setupToken), p.PendingToken)) throw ApiException.BadRequest(1, "This setup expired. Start again.");
        var attempt = await AttemptAsync(db, null, userId, "totp-fail", Settings);
        if (Totp.Match(await Decrypt(db, cfg, userId, p.PendingSecret), code, DateTimeOffset.UtcNow) is not { } step) return false;
        var n = await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE user_totp SET "Secret" = "PendingSecret", "EnabledAt" = now(), "LastStep" = {step}, "PendingSecret" = NULL, "PendingToken" = NULL, "PendingAt" = NULL
            WHERE "UserId" = {userId} AND "PendingSecret" = {p.PendingSecret}
            """);
        return n == 1 && await Succeeded(db, attempt);
    }

    // Checks a current authenticator code: ±1 step, each step usable once (no replay), at most 10 failures per 15 minutes.
    public static async Task<bool> CheckTotpAsync(AppDb db, IConfiguration cfg, HttpContext? ctx, long userId, string? code, string at)
    {
        var attempt = await AttemptAsync(db, ctx, userId, "totp-fail", at);
        var secret = await db.Database.SqlQuery<string?>($"""SELECT "Secret" AS "Value" FROM user_totp WHERE "UserId" = {userId}""").FirstOrDefaultAsync();
        if (secret is null) return false;
        if (Totp.Match(await Decrypt(db, cfg, userId, secret), code, DateTimeOffset.UtcNow) is { } step
            && await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE user_totp SET "LastStep" = {step} WHERE "UserId" = {userId} AND "LastStep" < {step}""") == 1)
            return await Succeeded(db, attempt);
        return false;
    }

    // Where a code is entered. Each place has its own count, so someone holding a stolen session (settings) can't use up the
    // owner's tries at sign-in, which needs the password first.
    public const string SignIn = "sign-in", Settings = "settings";
    public static string At(TwoStepChallenges.Row c) => c.ActionType == "Login" ? SignIn : Settings;

    // Logs the attempt as a failure BEFORE checking, then counts: parallel guesses each see the ones before them, so
    // at most `max` get checked per user in the window (10 per 15 minutes). A success deletes its row again, and so does a
    // refused attempt: trying on while refused doesn't make the wait longer.
    public static async Task<long> AttemptAsync(AppDb db, HttpContext? ctx, long userId, string kind, string at, int max = 10, int minutes = 15)
    {
        var id = (await db.Database.SqlQuery<long>($"""
            INSERT INTO security_events ("UserId", "Kind", "Ip", "UserAgent", "Details") VALUES ({userId}, {kind}, {(ctx is null ? null : Ip(ctx))}, {(ctx is null ? null : Agent(ctx))}, {at}) RETURNING "Id" AS "Value"
            """).ToListAsync())[0];
        var since = DateTime.UtcNow.AddMinutes(-minutes);
        if (await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM security_events WHERE "UserId" = {userId} AND "Kind" = {kind} AND "Details" = {at} AND "CreatedAt" > {since}""").SingleAsync() <= max) return id;
        await Succeeded(db, id);
        throw new ApiException(429, 5, "Too many incorrect codes. Try again later.");
    }

    // Has this account signed in from this address before (a live session, or a sign-in in the last 90 days)? Limits that anyone
    // can reach without the password count such addresses apart, so strangers can't use up the owner's tries.
    public static async Task<bool> KnownAddressAsync(AppDb db, HttpContext ctx, long userId)
    {
        var ip = Ip(ctx); var since = DateTime.UtcNow.AddDays(-90);
        return (await db.Database.SqlQuery<int>($"""
            SELECT 1 AS "Value" WHERE EXISTS (SELECT 1 FROM sessions WHERE "UserId" = {userId} AND "Ip" = {ip} AND "ExpiresAt" > now())
                OR EXISTS (SELECT 1 FROM security_events WHERE "UserId" = {userId} AND "Kind" = 'login' AND "Ip" = {ip} AND "CreatedAt" > {since})
            """).ToListAsync()).Count > 0;
    }

    public static async Task<bool> Succeeded(AppDb db, long attempt)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM security_events WHERE "Id" = {attempt}""");
        return true;
    }

    public static async Task DisableTotpAsync(AppDb db, long userId)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM user_totp WHERE "UserId" = {userId}""");
        await db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM recovery_codes WHERE "UserId" = {userId}""");
    }

    // ---- recovery codes ---------------------------------------------------------------------------------------------
    const string CodeAlphabet = "abcdefghjkmnpqrstuvwxyz23456789";

    static string Normalize(string? code) => (code ?? "").Replace(" ", "").Replace("-", "").Trim().ToLowerInvariant();

    // Replaces the set with 10 fresh 9-character codes (Roblox's recovery code input takes 9). Returned once, stored hashed.
    public static async Task<List<string>> RegenerateRecoveryAsync(AppDb db, IConfiguration cfg, long userId)
    {
        var codes = Enumerable.Range(0, 10).Select(_ => new string(Enumerable.Range(0, 9).Select(_ => CodeAlphabet[RandomNumberGenerator.GetInt32(CodeAlphabet.Length)]).ToArray())).ToList();
        var hashes = new List<string>();
        foreach (var c in codes) hashes.Add(await Mac(db, cfg, "recovery:" + userId, c));
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM recovery_codes WHERE "UserId" = {userId}""");
        foreach (var h in hashes) await db.Database.ExecuteSqlInterpolatedAsync($"""INSERT INTO recovery_codes ("UserId", "CodeHash") VALUES ({userId}, {h})""");
        await tx.CommitAsync();
        return codes;
    }

    public record RecoveryInfo(int ActiveCount, DateTime? Created);

    public static Task<RecoveryInfo> RecoveryInfoAsync(AppDb db, long userId) =>
        db.Database.SqlQuery<RecoveryInfo>($"""
            SELECT count(*) FILTER (WHERE "UsedAt" IS NULL)::int AS "ActiveCount", max("CreatedAt") AS "Created" FROM recovery_codes WHERE "UserId" = {userId}
            """).SingleAsync();

    public static Task ClearRecoveryAsync(AppDb db, long userId) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM recovery_codes WHERE "UserId" = {userId}""");

    // Single use: the conditional UPDATE is the only check, so two racing requests can't both spend one code.
    public static async Task<bool> UseRecoveryAsync(AppDb db, IConfiguration cfg, HttpContext? ctx, long userId, string? code, string at)
    {
        var attempt = await AttemptAsync(db, ctx, userId, "recovery-fail", at);
        var c = Normalize(code);
        if (c.Length == 9 && await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE recovery_codes SET "UsedAt" = now() WHERE "UserId" = {userId} AND "CodeHash" = {await Mac(db, cfg, "recovery:" + userId, c)} AND "UsedAt" IS NULL
                """) == 1)
        {
            await LogAsync(db, ctx, userId, "recovery-code-used");
            return await Succeeded(db, attempt);
        }
        return false;
    }

    // ---- trusted devices --------------------------------------------------------------------------------------------
    static List<string> TrustTokens(HttpContext ctx) =>
        (ctx.Request.Cookies[TrustCookie] ?? "").Split('.', StringSplitOptions.RemoveEmptyEntries).Where(t => t.Length is > 10 and <= 100).Distinct().Take(10).ToList();

    static CookieOptions TrustCookieOptions(HttpContext ctx, DateTime? expires)
    {
        var o = SessionCookies.Options(ctx, expires);
        o.Secure |= ctx.Request.IsHttps || ctx.Request.Headers["X-Forwarded-Proto"] == "https" || ctx.Request.Headers.ContainsKey("CF-Connecting-IP");
        return o;
    }

    // Is this browser trusted for this account? Touches LastUsedAt. Never cached: a revoke applies to the next request.
    public static async Task<bool> IsTrustedAsync(AppDb db, IConfiguration cfg, HttpContext ctx, long userId)
    {
        var tokens = TrustTokens(ctx);
        if (tokens.Count == 0) return false;
        var hashes = new List<string>();
        foreach (var t in tokens) hashes.Add(await Mac(db, cfg, "trust", t));
        var arr = hashes.ToArray();
        return await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE trusted_devices SET "LastUsedAt" = now(), "Ip" = {Ip(ctx)}
            WHERE "UserId" = {userId} AND "TokenHash" = ANY({arr}) AND "RevokedAt" IS NULL AND "ExpiresAt" > now()
            """) > 0;
    }

    public static async Task TrustAsync(AppDb db, IConfiguration cfg, HttpContext ctx, long userId)
    {
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var expires = DateTime.UtcNow.AddDays(TrustDays);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO trusted_devices ("UserId", "TokenHash", "Label", "Ip", "ExpiresAt", "LastUsedAt") VALUES ({userId}, {await Mac(db, cfg, "trust", token)}, {Label(Agent(ctx))}, {Ip(ctx)}, {expires}, now())
            """);
        // One cookie per browser holding a token per trusted account; each token only works for its own account.
        var list = new List<string> { token };
        list.AddRange(TrustTokens(ctx));
        ctx.Response.Cookies.Append(TrustCookie, string.Join('.', list.Take(5)), TrustCookieOptions(ctx, expires));
        await LogAsync(db, ctx, userId, "device-trusted", Label(Agent(ctx)));
    }

    public record DeviceRow(long Id, string Label, string? Ip, DateTime CreatedAt, DateTime ExpiresAt, DateTime? LastUsedAt);

    public static Task<List<DeviceRow>> DevicesAsync(AppDb db, long userId) =>
        db.Database.SqlQuery<DeviceRow>($"""
            SELECT "Id", "Label", "Ip", "CreatedAt", "ExpiresAt", "LastUsedAt" FROM trusted_devices
            WHERE "UserId" = {userId} AND "RevokedAt" IS NULL AND "ExpiresAt" > now() ORDER BY "CreatedAt" DESC
            """).ToListAsync();

    public static Task<int> RevokeDeviceAsync(AppDb db, long userId, long id) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE trusted_devices SET "RevokedAt" = now() WHERE "UserId" = {userId} AND "Id" = {id} AND "RevokedAt" IS NULL""");

    // Security events (password change/reset, 2FA change, recovery codes, sign out everywhere) end all trust at once.
    public static async Task RevokeAllDevicesAsync(AppDb db, HttpContext? ctx, long userId, string reason)
    {
        var n = await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE trusted_devices SET "RevokedAt" = now() WHERE "UserId" = {userId} AND "RevokedAt" IS NULL""");
        if (n > 0) await LogAsync(db, ctx, userId, "devices-revoked", reason);
    }

    // ---- sessions ---------------------------------------------------------------------------------------------------
    // Called right after a session row is made: who/where, and whether two-step was passed for it (admins need that).
    public static Task StampSessionAsync(AppDb db, HttpContext ctx, string tokenHash, bool twoStep) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE sessions SET "Ip" = {Ip(ctx)}, "UserAgent" = {Agent(ctx)}, "LastSeenAt" = now(), "TwoStepAt" = {(twoStep ? DateTime.UtcNow : null)} WHERE "TokenHash" = {tokenHash}
            """);

    public record SessionRow(string TokenHash, DateTime CreatedAt, string? Ip, string? UserAgent, DateTime? LastSeenAt);

    public static Task<List<SessionRow>> SessionsAsync(AppDb db, long userId) =>
        db.Database.SqlQuery<SessionRow>($"""
            SELECT "TokenHash", "CreatedAt", "Ip", "UserAgent", "LastSeenAt" FROM sessions
            WHERE "UserId" = {userId} AND "ExpiresAt" > now() ORDER BY COALESCE("LastSeenAt", "CreatedAt") DESC LIMIT 100
            """).ToListAsync();

    // Roblox's session "agent": {type, value, os}.
    public static object? AgentInfo(string? ua)
    {
        if (string.IsNullOrEmpty(ua)) return null;
        var label = Label(ua);
        var i = label.IndexOf(" on ", StringComparison.Ordinal);
        return new { type = ua.StartsWith("Roblox/") || DeviceMetaMiddleware.IsMobileApp(ua) ? "App" : "Browser", value = i < 0 ? label : label[..i], os = i < 0 ? "" : label[(i + 4)..] };
    }

    public static Task MarkSessionTwoStepAsync(AppDb db, string tokenHash) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE sessions SET "TwoStepAt" = now() WHERE "TokenHash" = {tokenHash}""");

    public static Task<bool> SessionPassedTwoStepAsync(AppDb db, string tokenHash) =>
        db.Database.SqlQuery<int>($"""SELECT 1 AS "Value" FROM sessions WHERE "TokenHash" = {tokenHash} AND "TwoStepAt" IS NOT NULL""").AnyAsync();

    public static bool FixedEq(string? a, string? b) =>
        a is not null && b is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}
