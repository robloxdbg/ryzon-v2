using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Controllers;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// Owned usernames (donor perk, BRIEF §7). owned_usernames holds every reserved name: each account's active name plus
// the extra names donors claim ($50: 2 total, $100: 3, $200: 4). A trigger on users makes this table the one uniqueness
// point for EVERY path that sets users.Username (signup, paid change, admin rename, CLI): the new name is upserted for
// that user, and the write fails with unique_violation when another account owns it. So reservation can't be skipped.
// Decisions:
// - Claiming is free for eligible donors (the perk is the price); switching between owned names is free too.
// - A paid username change keeps the old name owned only while the owner is within their limit; otherwise it's released.
// - When a perk lapses (refund), the active name and the extra names stay reserved for that account indefinitely (no
//   one else can take them); the owner can't switch or claim until they release down to their limit. Staff can release
//   or transfer names through /__admin/api/usernames.
// - Switching adds the old name to username_history (like a rename) once; switching back and forth adds no duplicates.
// - Login, recovery and name->id lookups use the active name only; owned extras are reservations, not aliases.
public static class OwnedUsernames
{
    public const string Schema = """
        CREATE TABLE IF NOT EXISTS owned_usernames (
            "Username" citext PRIMARY KEY,
            "UserId" bigint NOT NULL REFERENCES users ("Id") ON DELETE CASCADE,
            "ClaimedAt" timestamp with time zone NOT NULL DEFAULT now()
        );
        CREATE INDEX IF NOT EXISTS "IX_owned_usernames_UserId" ON owned_usernames ("UserId");
        CREATE OR REPLACE FUNCTION owned_usernames_guard() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
            INSERT INTO owned_usernames ("Username", "UserId") VALUES (NEW."Username", NEW."Id")
            ON CONFLICT ("Username") DO UPDATE SET "Username" = EXCLUDED."Username" WHERE owned_usernames."UserId" = EXCLUDED."UserId";
            IF NOT FOUND THEN
                RAISE EXCEPTION 'username % is owned by another account', NEW."Username" USING ERRCODE = 'unique_violation';
            END IF;
            RETURN NULL;
        END $$;
        DO $$ BEGIN
            IF NOT EXISTS (SELECT 1 FROM pg_trigger WHERE tgname = 'owned_usernames_guard') THEN
                CREATE TRIGGER owned_usernames_guard AFTER INSERT OR UPDATE OF "Username" ON users
                FOR EACH ROW EXECUTE FUNCTION owned_usernames_guard();
            END IF;
        END $$;
        INSERT INTO owned_usernames ("Username", "UserId") SELECT "Username", "Id" FROM users ON CONFLICT DO NOTHING;
        """;

    public record Owned(string Username, DateTime ClaimedAt, string Source)
    {
        // Names bought or traded for (UsernameMarket) don't count against the donor limit; only claimed ones do.
        public bool Counts => Source == "claim";
    }

    // Free names this account has used up: the claimed ones it holds plus the ones it claimed and then sold or traded away
    // (ClaimedBy), so passing names to another account doesn't make room for more free ones.
    public static Task<int> UsedClaimsAsync(AppDb db, long userId) => db.Database.SqlQuery<int>(
        $"""SELECT count(*)::int AS "Value" FROM owned_usernames WHERE ("UserId" = {userId} AND "Source" = 'claim') OR "ClaimedBy" = {userId}""").SingleAsync();

    static int _ensured;
    // owned_usernames.Source (claim / purchase / trade) and the market's tables; also made where migrations don't run.
    public static async Task EnsureAsync(AppDb db)
    {
        if (Volatile.Read(ref _ensured) == 1) return;
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE owned_usernames ADD COLUMN IF NOT EXISTS "Source" text NOT NULL DEFAULT 'claim';
            ALTER TABLE owned_usernames ADD COLUMN IF NOT EXISTS "ClaimedBy" bigint NULL;
            CREATE TABLE IF NOT EXISTS username_listings ("Username" citext PRIMARY KEY, "SellerId" bigint NOT NULL REFERENCES users ("Id") ON DELETE CASCADE,
                "Price" bigint NOT NULL, "ListedAt" timestamp with time zone NOT NULL DEFAULT now());
            CREATE TABLE IF NOT EXISTS username_trades ("Id" bigserial PRIMARY KEY, "FromUserId" bigint NOT NULL REFERENCES users ("Id") ON DELETE CASCADE,
                "ToUserId" bigint NOT NULL REFERENCES users ("Id") ON DELETE CASCADE, "Give" citext NULL, "Want" citext NOT NULL, "Robux" bigint NOT NULL DEFAULT 0,
                "Status" text NOT NULL DEFAULT 'open', "CreatedAt" timestamp with time zone NOT NULL DEFAULT now(), "ClosedAt" timestamp with time zone NULL);
            CREATE INDEX IF NOT EXISTS "IX_username_trades_open" ON username_trades ("ToUserId", "FromUserId") WHERE "Status" = 'open';
            """);
        Volatile.Write(ref _ensured, 1);
    }

    // Who owns the name (active or extra), or null when it's free.
    public static async Task<long?> OwnerAsync(AppDb db, string name) =>
        (await db.Database.SqlQuery<long>($"""SELECT "UserId" AS "Value" FROM owned_usernames WHERE "Username" = {name}::citext""").ToListAsync())
        .Cast<long?>().FirstOrDefault();

    public static async Task<bool> TakenAsync(AppDb db, string name, long exceptUserId = 0) =>
        await OwnerAsync(db, name) is { } o && o != exceptUserId;

    public static async Task<List<Owned>> OfAsync(AppDb db, long userId)
    {
        await EnsureAsync(db);
        return await db.Database.SqlQuery<Owned>(
            $"""SELECT "Username"::text AS "Username", "ClaimedAt", "Source" FROM owned_usernames WHERE "UserId" = {userId} ORDER BY "ClaimedAt", "Username" """).ToListAsync();
    }

    // Fresh (uncached) limit: a refund must take effect immediately for claims and switches.
    // Staff get the top tier (4).
    public static async Task<int> LimitAsync(AppDb db, long userId) =>
        await db.Users.AnyAsync(u => u.Id == userId && u.IsAdmin) ? 4 : DonorPerks.For(await Donors.TotalCentsAsync(db, userId)).MaxUsernames;

    // Two-key advisory locks (a different lock space from the single-key hashtext locks elsewhere).
    public static Task LockUserAsync(AppDb db, long userId) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext('owned_usernames:user'), {(int)userId})");
    public static Task LockNameAsync(AppDb db, string name) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext('owned_usernames:name'), hashtext(lower({name})))");

    // After a rename (paid change or admin): the old name stays owned only while the owner is within their limit.
    public static async Task ReleaseIfOverLimitAsync(AppDb db, long userId, string oldName)
    {
        await LockUserAsync(db, userId);
        await EnsureAsync(db);
        var max = await LimitAsync(db, userId);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            DELETE FROM owned_usernames WHERE "UserId" = {userId} AND "Username" = {oldName}::citext
              AND "Username" <> (SELECT "Username" FROM users WHERE "Id" = {userId})
              AND "Source" = 'claim' -- a bought or traded name is never lost to a rename
              AND (SELECT count(*) FROM owned_usernames WHERE ("UserId" = {userId} AND "Source" = 'claim') OR "ClaimedBy" = {userId}) > {max}
            """);
    }
}

[ApiController]
public class OwnedUsernamesController(AppDb db) : ControllerBase
{
    public record NameRequest(string? Username);
    public record TransferRequest(string? Username, long ToUserId);

    async Task<object> State(long userId)
    {
        var active = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.Username).SingleAsync();
        var owned = await OwnedUsernames.OfAsync(db, userId);
        var max = await OwnedUsernames.LimitAsync(db, userId);
        var counted = owned.Count(o => o.Counts);
        var used = await OwnedUsernames.UsedClaimsAsync(db, userId);
        var listed = (await db.Database.SqlQuery<UsernameMarketController.Listing>($"""
            SELECT l."Username"::text AS "Username", l."SellerId", l."Price", l."ListedAt", '' AS "SellerName" FROM username_listings l WHERE l."SellerId" = {userId}
            """).ToListAsync()).ToDictionary(l => l.Username, l => l.Price, StringComparer.OrdinalIgnoreCase);
        return new
        {
            userId, active, limit = max, count = counted, total = owned.Count, used, canClaim = used < max, canSwitch = counted <= max,
            owned = owned.Select(o => new { username = o.Username, claimedAt = o.ClaimedAt, source = o.Source, listedPrice = listed.TryGetValue(o.Username, out var price) ? (long?)price : null,
                active = string.Equals(o.Username, active, StringComparison.OrdinalIgnoreCase) }),
            perks = await Donors.PerksAsync(db, userId),
        };
    }

    static string Valid(string? username)
    {
        var name = (username ?? "").Trim();
        if (!AuthController.ValidUsername(name)) throw ApiException.BadRequest(1, "Usernames are 3-20 letters or numbers, with at most one underscore (not first or last).");
        return name;
    }

    [HttpGet("/_h/ryzon/usernames")]
    public Task<object> List() => State(HttpContext.RequireUser().Id);

    [HttpPost("/_h/ryzon/usernames/claim")]
    public async Task<object> Claim(NameRequest req)
    {
        var me = HttpContext.RequireUser();
        var name = Valid(req.Username);
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            await OwnedUsernames.LockNameAsync(db, name); // name before user everywhere (admin paths too), so no deadlock
            await OwnedUsernames.LockUserAsync(db, me.Id);
            var max = await OwnedUsernames.LimitAsync(db, me.Id);
            await OwnedUsernames.EnsureAsync(db);
            var count = await OwnedUsernames.UsedClaimsAsync(db, me.Id);
            if (max <= 1) throw ApiException.Forbidden(2, "Owning more than one username is a donor perk: donate $50 to own 2 names.");
            if (count >= max) throw ApiException.Forbidden(3, $"You've used {count} of your {max} free usernames. Ones you sold or traded away still count.");
            var won = await db.Database.SqlQuery<int>($"""
                INSERT INTO owned_usernames ("Username", "UserId") VALUES ({name}::citext, {me.Id}) ON CONFLICT DO NOTHING RETURNING 1 AS "Value"
                """).ToListAsync();
            if (won.Count == 0) throw ApiException.Conflict(4, "That username is taken.");
            await tx.CommitAsync();
        }
        return await State(me.Id);
    }

    [HttpPost("/_h/ryzon/usernames/switch")]
    public async Task<object> Switch(NameRequest req)
    {
        var me = HttpContext.RequireUser();
        var name = (req.Username ?? "").Trim(); // owned names were validated when claimed (staff may grant others, e.g. "_")
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            await OwnedUsernames.LockUserAsync(db, me.Id);
            var owned = await OwnedUsernames.OfAsync(db, me.Id);
            var target = owned.FirstOrDefault(o => string.Equals(o.Username, name, StringComparison.OrdinalIgnoreCase))?.Username
                ?? throw ApiException.Forbidden(5, "You don't own that username.");
            var old = (await db.Database.SqlQuery<string>($"""SELECT "Username"::text AS "Value" FROM users WHERE "Id" = {me.Id} FOR UPDATE""").ToListAsync()).Single();
            if (string.Equals(old, target, StringComparison.OrdinalIgnoreCase)) throw ApiException.BadRequest(6, "That username is already active.");
            var max = await OwnedUsernames.LimitAsync(db, me.Id);
            if (owned.Count(o => o.Counts) > max) throw ApiException.Forbidden(7, $"Your donor perk covers {max} username{(max == 1 ? "" : "s")} but you claimed {owned.Count(o => o.Counts)}. Release some to switch.");
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO username_history ("UserId", "Username", "ChangedAt")
                SELECT {me.Id}, {old}, now() WHERE NOT EXISTS (SELECT 1 FROM username_history WHERE "UserId" = {me.Id} AND lower("Username") = lower({old}))
                """);
            // the active name is never a "previous" one (switching back must not leave it there)
            await db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM username_history WHERE "UserId" = {me.Id} AND lower("Username") = lower({target})""");
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE users SET "Username" = {target}, "DisplayName" = {target} WHERE "Id" = {me.Id}
                """);
            await tx.CommitAsync();
        }
        SessionCache.Clear(); // CurrentUser carries the username
        return await State(me.Id);
    }

    [HttpPost("/_h/ryzon/usernames/release")]
    public async Task<object> Release(NameRequest req)
    {
        var me = HttpContext.RequireUser();
        var name = Valid(req.Username);
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            await OwnedUsernames.LockUserAsync(db, me.Id);
            var active = await db.Users.Where(u => u.Id == me.Id).Select(u => u.Username).SingleAsync();
            if (string.Equals(active, name, StringComparison.OrdinalIgnoreCase)) throw ApiException.BadRequest(8, "You can't release your active username. Switch to another one first.");
            var gone = await db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM owned_usernames WHERE "UserId" = {me.Id} AND "Username" = {name}::citext""");
            if (gone == 0) throw ApiException.NotFound("You don't own that username.");
            await tx.CommitAsync();
        }
        return await State(me.Id);
    }

    async Task NotOnStaff(User me, params long[] targets)
    {
        if (!(await db.Users.AsNoTracking().Where(u => targets.Contains(u.Id)).ToListAsync()).All(u => StaffGate.MayActOn(me, u)))
            throw ApiException.Forbidden(2, "Only administrators can do this to a staff account.");
    }

    // Staff (account_integrity): look up by user or by name.
    [HttpGet("/__admin/api/usernames")]
    public async Task<object> AdminGet([FromQuery] long? userId, [FromQuery] string? username)
    {
        await StaffGate.RequireAsync(HttpContext, db, "account_integrity");
        var uid = userId is > 0 ? userId.Value
            : !string.IsNullOrWhiteSpace(username) ? await OwnedUsernames.OwnerAsync(db, username.Trim()) ?? throw ApiException.NotFound("Nobody owns that username.")
            : throw ApiException.BadRequest(1, "Pass userId or username.");
        if (!await db.Users.AnyAsync(u => u.Id == uid)) throw ApiException.NotFound("No such user.");
        return await State(uid);
    }

    [HttpPost("/__admin/api/usernames/release")]
    public async Task<object> AdminRelease(NameRequest req)
    {
        var me = await StaffGate.RequireAsync(HttpContext, db, "account_integrity");
        var name = (req.Username ?? "").Trim();
        await using var tx = await db.Database.BeginTransactionAsync();
        await OwnedUsernames.LockNameAsync(db, name);
        var owner = await OwnedUsernames.OwnerAsync(db, name) ?? throw ApiException.NotFound("Nobody owns that username.");
        await NotOnStaff(me, owner);
        await OwnedUsernames.LockUserAsync(db, owner);
        if (await db.Users.AnyAsync(u => u.Id == owner && u.Username == name)) throw ApiException.BadRequest(2, "That is the account's active username; rename the account first.");
        await db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM owned_usernames WHERE "Username" = {name}::citext AND "UserId" = {owner}""");
        await StaffGate.AuditAsync(db, me.Id, "username-release", "User", owner, JsonSerializer.Serialize(new { username = name }));
        await tx.CommitAsync();
        return await State(owner);
    }

    // Moves a non-active owned name (or assigns a free one) to another account, ignoring that account's donor limit.
    [HttpPost("/__admin/api/usernames/transfer")]
    public async Task<object> AdminTransfer(TransferRequest req)
    {
        var me = await StaffGate.RequireAsync(HttpContext, db, "account_integrity");
        // Staff may hand out names down to one character, like the Toolbox rename.
        var name = (req.Username ?? "").Trim();
        if (name.Length is < 1 or > 20 || !System.Text.RegularExpressions.Regex.IsMatch(name, @"^[A-Za-z0-9]+(_[A-Za-z0-9]+)?\z"))
            throw ApiException.BadRequest(1, "Usernames are 1-20 letters or numbers, with at most one underscore (not first or last).");
        if (!await db.Users.AnyAsync(u => u.Id == req.ToUserId)) throw ApiException.NotFound("No such user.");
        await using var tx = await db.Database.BeginTransactionAsync();
        await OwnedUsernames.LockNameAsync(db, name);
        var owner = await OwnedUsernames.OwnerAsync(db, name);
        await NotOnStaff(me, owner ?? req.ToUserId, req.ToUserId);
        if (owner == req.ToUserId) throw ApiException.BadRequest(3, "That account already owns the username.");
        if (owner is { } o)
        {
            await OwnedUsernames.LockUserAsync(db, o);
            if (await db.Users.AnyAsync(u => u.Id == o && u.Username == name)) throw ApiException.BadRequest(2, "That is the owner's active username; rename the account first.");
        }
        if (await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO owned_usernames ("Username", "UserId") VALUES ({name}::citext, {req.ToUserId})
            ON CONFLICT ("Username") DO UPDATE SET "UserId" = EXCLUDED."UserId", "ClaimedAt" = now() WHERE owned_usernames."UserId" = {owner}
            """) == 0) throw ApiException.Conflict(4, "That username was just taken. Look it up again.");
        await StaffGate.AuditAsync(db, me.Id, "username-transfer", "User", req.ToUserId, JsonSerializer.Serialize(new { username = name, from = owner }));
        await tx.CommitAsync();
        return await State(req.ToUserId);
    }
}
