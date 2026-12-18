using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

[ApiController]
public class EconomyController(AppDb db, IConfiguration cfg, Notifications.NotificationService notes) : ControllerBase
{
    public static readonly int[] DailyRewards = [30, 45, 60, 75, 90, 120, 180];
    public const string DefaultGuildId = "1363553262682378422";
    public const string DefaultInvite = "https://discord.gg/qJT2P7JsNg";
    string GuildId => cfg["Discord:GuildId"] ?? DefaultGuildId;
    string Invite => cfg["Discord:InviteUrl"] ?? DefaultInvite;
    public static bool FreshMember(EconomyAccount? a, DateTime now) => a is { DiscordMember: true, DiscordId: not null, DiscordVerifiedAt: { } verified } && verified > now.AddMinutes(-5);
    public static bool Booster(EconomyAccount? a, DateTime now) => FreshMember(a, now) && a!.DiscordBooster;
    public static int NextDay(EconomyAccount? a, DateTime now) => a?.LastDailyClaimAt?.Date == now.Date.AddDays(-1) ? a.DailyStreak % 7 + 1 : 1;

    async Task<EconomyAccount> Locked(long id)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO economy_accounts (\"UserId\") VALUES ({id}) ON CONFLICT DO NOTHING");
        return await db.EconomyAccounts.FromSqlInterpolated($"SELECT * FROM economy_accounts WHERE \"UserId\"={id} FOR UPDATE").SingleAsync();
    }

    [HttpGet("/v1/economy/status")]
    public async Task<object> Status()
    {
        var id = HttpContext.RequireUser().Id; var now = DateTime.UtcNow;
        var a = await db.EconomyAccounts.AsNoTracking().SingleOrDefaultAsync(x => x.UserId == id);
                                                                                                                                     
        if (Booster(a, now) && !await db.PremiumMemberships.AnyAsync(p => p.UserId == id && p.Tier == 2000 && p.ExpiresAt > now))
        {
            await AutoGrantBoostPlus(db, notes, id, now);
            a = await db.EconomyAccounts.AsNoTracking().SingleOrDefaultAsync(x => x.UserId == id);
        }
        return new { rewards = DailyRewards, day = a?.LastDailyClaimAt?.Date == now.Date ? a.DailyStreak : NextDay(a, now),
            claimed = a?.LastDailyClaimAt?.Date == now.Date, nextReset = now.Date.AddDays(1),
            balance = await db.Users.Where(u => u.Id == id).Select(u => u.Robux).SingleAsync(),
            discordLinked = a?.DiscordId != null, discordMember = FreshMember(a, now), booster = Booster(a, now),
            inviteUrl = Invite, guildId = GuildId, plusAmount = Booster(a, now) ? 0 : 150,
            plusClaimable = FreshMember(a, now) && !Booster(a, now) && (a!.PlusPeriodStart == null || a.PlusPeriodStart.Value.AddMonths(1) <= now || a.PlusPaidThisPeriod < 150),
            nextPlusClaim = a?.PlusPeriodStart?.AddMonths(1) };
    }

                                                                                                                                        
    [HttpGet("/v1/users/{id:long}/boost-plus")]
    public async Task<object> BoostPlus(long id)
    {
        HttpContext.RequireUser();
        return new { isBoostPlus = await db.PremiumMemberships.AnyAsync(p => p.UserId == id && p.Tier == 2000 && p.ExpiresAt > DateTime.UtcNow) };
    }

                                                                                                                                             
    public static async Task AutoGrantBoostPlus(AppDb db, Notifications.NotificationService notes, long id, DateTime now)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO economy_accounts (\"UserId\") VALUES ({id}) ON CONFLICT DO NOTHING");
        var a = await db.EconomyAccounts.FromSqlInterpolated($"SELECT * FROM economy_accounts WHERE \"UserId\"={id} FOR UPDATE").SingleAsync();
        if (!(a.DiscordMember && a.DiscordBooster)) return;
        if (a.PlusPeriodStart == null || a.PlusPeriodStart.Value.AddMonths(1) <= now) { a.PlusPeriodStart = now; a.PlusPaidThisPeriod = 0; }
        var amount = 0; // Boost Plus Robux is paid weekly while boosted (BoostRewards), never up front.
        var m = await db.PremiumMemberships.SingleOrDefaultAsync(p => p.UserId == id);
        var already = m is { Tier: 2000 } && m.ExpiresAt > now;
        if (amount == 0 && already) return;
        a.PlusPaidThisPeriod += amount;
        if (m == null) { m = new PremiumMembership { UserId = id }; db.PremiumMemberships.Add(m); }
        m.Tier = 2000; m.StartedAt = a.PlusPeriodStart.Value; m.CurrentPeriodStart = a.PlusPeriodStart.Value;
        m.ExpiresAt = a.PlusPeriodStart.Value.AddMonths(1); m.LastStipendPeriodStart = a.PlusPeriodStart; m.RenewalEnabled = false;
        if (amount > 0)
        {
            await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Robux, u => u.Robux + amount));
            db.Transactions.Add(new Transaction { UserId = id, Kind = TransactionKind.PremiumStipend, Amount = amount, Description = "Boost Plus monthly reward" });
        }
        if (!already) notes.Add(id, NotificationCategory.PremiumStarted, detail: "Boost Plus");
        if (amount > 0) notes.Add(id, NotificationCategory.PremiumStipend, amount: amount, detail: "Boost Plus");
        MessagesController.Send(db, id, "Welcome to Boost Plus", $"Thanks for boosting! Boost Plus is active until {m.ExpiresAt:yyyy-MM-dd} UTC" + (amount > 0 ? $" and {amount:N0} Robux were added to your balance." : "."));
        await db.SaveChangesAsync(); await tx.CommitAsync();
    }

    // The "You're now a member of Boost Plus" popup (brand/economy.js, on any page): shown once per Boost Plus membership,
    // the first time the member visits after boosting. The Discord bot reports the boost as it happens
    // (/v1/discord/bot/verify grants Boost Plus); this also grants it if the boost was seen but the grant hadn't run yet.
    [HttpGet("/v1/economy/boost-welcome")]
    public async Task<object> BoostWelcome()
    {
        var id = HttpContext.RequireUser().Id; var now = DateTime.UtcNow;
        var m = await db.PremiumMemberships.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == id);
        if (m is not { Tier: 2000 } || m.ExpiresAt <= now)
        {
            if (!Booster(await db.EconomyAccounts.AsNoTracking().SingleOrDefaultAsync(x => x.UserId == id), now)) return new { show = false };
            await AutoGrantBoostPlus(db, notes, id, now);
            m = await db.PremiumMemberships.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == id);
            if (m is not { Tier: 2000 } || m.ExpiresAt <= now) return new { show = false };
        }
        // Boost Plus renews monthly with a new StartedAt, so "seen" keeps the membership's expiry as last checked: a period
        // starting within a day of it is a renewal; a later start means Boost Plus lapsed and this is a new boost.
        var user = await db.Users.SingleAsync(u => u.Id == id);
        var node = Settings(user);
        var seen = DateTime.TryParse(node["boostPlusWelcomed"]?.GetValue<string>(), null, System.Globalization.DateTimeStyles.RoundtripKind, out var until) ? until.ToUniversalTime() : (DateTime?)null;
        var show = seen is null || m.StartedAt > seen.Value.AddDays(1);
        if (!show && seen != m.ExpiresAt) await UserSettingsStore.UpdateAsync(db, id, s => s["boostPlusWelcomed"] = WelcomeKey(m));
        return new { show, expiresAt = m.ExpiresAt, amount = 0 };
    }

    static System.Text.Json.Nodes.JsonObject Settings(User user) =>
        (string.IsNullOrWhiteSpace(user.Settings) ? null : System.Text.Json.Nodes.JsonNode.Parse(user.Settings)) as System.Text.Json.Nodes.JsonObject ?? new();

    [HttpPost("/v1/economy/boost-welcome/seen")]
    public async Task<object> BoostWelcomeSeen()
    {
        var id = HttpContext.RequireUser().Id;
        var m = await db.PremiumMemberships.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == id && p.Tier == 2000);
        if (m is null) return new { ok = true };
        await UserSettingsStore.UpdateAsync(db, id, s => s["boostPlusWelcomed"] = WelcomeKey(m));
        return new { ok = true };
    }

    // The membership expiry the member has been welcomed up to.
    static string WelcomeKey(PremiumMembership m) => DateTime.SpecifyKind(m.ExpiresAt, DateTimeKind.Utc).ToString("O");

    [HttpPost("/v1/economy/daily/claim")]
    public async Task<object> ClaimDaily()
    {
        var id = HttpContext.RequireUser().Id; var now = DateTime.UtcNow;
        await using var tx = await db.Database.BeginTransactionAsync();
        var a = await Locked(id);
        if (a.LastDailyClaimAt?.Date == now.Date) throw ApiException.Conflict(1, "Today's reward has already been claimed.");
        var day = NextDay(a, now); var amount = DailyRewards[day - 1];
        a.DailyStreak = day; a.LastDailyClaimAt = now;
        await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Robux, u => u.Robux + amount));
        db.Transactions.Add(new Transaction { UserId = id, Kind = TransactionKind.Adjustment, Amount = amount, Description = $"Daily reward: day {day}" });
        await db.SaveChangesAsync(); await tx.CommitAsync();
        return new { amount, day, nextReset = now.Date.AddDays(1) };
    }

    [HttpPost("/v1/economy/plus/claim")]
    public async Task<object> ClaimPlus()
    {
        var id = HttpContext.RequireUser().Id; var now = DateTime.UtcNow;
        await using var tx = await db.Database.BeginTransactionAsync(); var a = await Locked(id);
        if (!FreshMember(a, now)) throw ApiException.Forbidden(1, "Join Discord and use /link or /refresh to verify your membership.");
        if (a.PlusPeriodStart == null || a.PlusPeriodStart.Value.AddMonths(1) <= now) { a.PlusPeriodStart = now; a.PlusPaidThisPeriod = 0; }
        if (Booster(a, now)) throw ApiException.Conflict(3, "Boost Plus pays 200 Robux a week per boost (up to 2) while you stay boosted.");
        var tier = 150; var amount = Math.Max(0, tier - a.PlusPaidThisPeriod);
        if (amount == 0) throw ApiException.Conflict(2, "This month's Plus reward has already been claimed.");
        if (await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO discord_plus_claims AS c ("DiscordId", "UserId", "PeriodStart") VALUES ({a.DiscordId}, {id}, {a.PlusPeriodStart})
            ON CONFLICT ("DiscordId") DO UPDATE SET "UserId" = EXCLUDED."UserId", "PeriodStart" = EXCLUDED."PeriodStart"
            WHERE c."UserId" = EXCLUDED."UserId" OR c."PeriodStart" + interval '1 month' <= {now}
            """) == 0) throw ApiException.Conflict(2, "Your Discord account already claimed this month's Plus reward on another Ryzon account.");
        a.PlusPaidThisPeriod += amount;
        var m = await db.PremiumMemberships.SingleOrDefaultAsync(p => p.UserId == id);
        if (m == null) { m = new PremiumMembership { UserId = id }; db.PremiumMemberships.Add(m); }
        m.Tier = tier; m.StartedAt = a.PlusPeriodStart.Value; m.CurrentPeriodStart = a.PlusPeriodStart.Value;
        m.ExpiresAt = a.PlusPeriodStart.Value.AddMonths(1); m.LastStipendPeriodStart = a.PlusPeriodStart; m.RenewalEnabled = false;
        await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Robux, u => u.Robux + amount));
        db.Transactions.Add(new Transaction { UserId = id, Kind = TransactionKind.PremiumStipend, Amount = amount, Description = tier == 2000 ? "Boost Plus monthly reward" : "Ryzon Plus monthly reward" });
        MessagesController.Send(db, id, "Your Plus reward", $"You received {amount:N0} Ryzon currency. Your next monthly claim is available {m.ExpiresAt:yyyy-MM-dd} UTC.");
        await db.SaveChangesAsync(); await tx.CommitAsync(); return new { amount, tier, expiresAt = m.ExpiresAt };
    }

    [HttpPost("/v1/discord/link-code")]
    public async Task<object> LinkCode()
    {
        var id = HttpContext.RequireUser().Id;
        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(12));
        await using var tx = await db.Database.BeginTransactionAsync(); var a = await Locked(id);
        a.LinkCodeHash = SessionService.Hash(code); a.LinkCodeExpiresAt = DateTime.UtcNow.AddMinutes(10);
        await db.SaveChangesAsync(); await tx.CommitAsync(); return new { code, expiresAt = a.LinkCodeExpiresAt, inviteUrl = Invite };
    }

    void AuthorizeBot()
    {
        var secret = cfg["Discord:BotApiSecret"];
        if (string.IsNullOrEmpty(secret) || secret.Length < 32 || !CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(Request.Headers.Authorization.ToString())), SHA256.HashData(Encoding.UTF8.GetBytes("Bearer " + secret))))
            throw ApiException.Forbidden(0, "Not authorized.");
    }

    [HttpGet("/v1/discord/bot/accounts")]
    public async Task<object> BotAccounts([FromQuery] long after = 0)
    {
        AuthorizeBot();
        return await db.EconomyAccounts.AsNoTracking().Where(a => a.DiscordId != null && a.UserId > after)
            .OrderBy(a => a.UserId).Take(500).Select(a => new { a.UserId, a.DiscordId }).ToListAsync();
    }

    // Discord Owner, "." and "*" roles get the admin panel (still behind their own password + 2-step). Access granted this way
    // is marked adminViaDiscord and removed when the role goes; admins added by hand are never touched.
    static readonly HashSet<string> AdminRoles = ["1555652431956680704", "1578851671923232888", "1582160482230476900"];

    static async Task SyncDiscordAdminAsync(AppDb db, long userId, bool hasRole)
    {
        // Decided on the locked row and written key by key, so a role change staff make at the same moment is kept.
        await using var t = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM users WHERE \"Id\" = {userId} FOR UPDATE");
        var u = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId);
        if (u is null) return;
        var node = System.Text.Json.Nodes.JsonNode.Parse(string.IsNullOrWhiteSpace(u.Settings) ? "{}" : u.Settings)!.AsObject();
        var viaDiscord = node["adminViaDiscord"]?.GetValue<bool>() == true;
        // A Discord asset moderator who also gets an admin role is raised to admins (asset-mod access came from Discord too).
        if (hasRole && (!u.IsAdmin || node["assetModViaDiscord"]?.GetValue<bool>() == true && !StaffGate.RolesOf(u).Contains("admins")))
        {
            await UserSettingsStore.UpdateAsync(db, userId, s => { s["toolboxRoles"] = new System.Text.Json.Nodes.JsonArray("admins"); s["adminViaDiscord"] = true; });
            await SetAdminAsync(db, userId, true);
            await StaffGate.AuditAsync(db, userId, "toolbox-access", "User", userId, "granted (Discord Owner/./* role)");
            await t.CommitAsync();
            Infrastructure.SessionCache.Clear();
        }
        else if (!hasRole && u.IsAdmin && viaDiscord)
        {
            await UserSettingsStore.UpdateAsync(db, userId, s => s.Remove("adminViaDiscord"));
            await SetAdminAsync(db, userId, false);
            await db.Sessions.Where(s => s.UserId == userId).ExecuteDeleteAsync();
            await StaffGate.AuditAsync(db, userId, "toolbox-access", "User", userId, "revoked (Discord role removed)");
            await t.CommitAsync();
            Infrastructure.SessionCache.Clear();
        }
    }

    static Task SetAdminAsync(AppDb db, long userId, bool on) => db.Users.Where(x => x.Id == userId).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsAdmin, on));

    // Discord "Asset Moderator" role: adds the assetmods department (Asset Mods review queue), marked assetModViaDiscord and
    // taken away when the role goes. Departments granted by hand (Toolbox Access clears the mark) are never touched.
    const string AssetModRole = "1579261687427502202";

    static async Task SyncDiscordAssetModAsync(AppDb db, long userId, bool hasRole)
    {
        // Decided on the locked row and written key by key, so a role change staff make at the same moment is kept.
        await using var t = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM users WHERE \"Id\" = {userId} FOR UPDATE");
        var u = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId);
        if (u is null) return;
        var node = System.Text.Json.Nodes.JsonNode.Parse(string.IsNullOrWhiteSpace(u.Settings) ? "{}" : u.Settings)!.AsObject();
        var roles = u.IsAdmin ? StaffGate.RolesOf(u) : [];
        if (hasRole && !roles.Contains("admins") && !roles.Contains("assetmods"))
        {
            roles.Add("assetmods");
            await UserSettingsStore.UpdateAsync(db, userId, s =>
            {
                s["toolboxRoles"] = new System.Text.Json.Nodes.JsonArray(roles.Select(r => (System.Text.Json.Nodes.JsonNode)r).ToArray());
                s["assetModViaDiscord"] = true;
            });
            await SetAdminAsync(db, userId, true);
            await StaffGate.AuditAsync(db, userId, "toolbox-access", "User", userId, "granted assetmods (Discord Asset Moderator role)");
            await t.CommitAsync();
            Infrastructure.SessionCache.Clear();
        }
        else if (!hasRole && node["assetModViaDiscord"]?.GetValue<bool>() == true)
        {
            var left = roles.Where(r => r != "assetmods").ToArray();
            var had = u.IsAdmin && roles.Contains("assetmods");
            var stays = u.IsAdmin && !(had && left.Length == 0);
            await UserSettingsStore.UpdateAsync(db, userId, s =>
            {
                s.Remove("assetModViaDiscord");
                if (had) s["toolboxRoles"] = new System.Text.Json.Nodes.JsonArray(left.Select(r => (System.Text.Json.Nodes.JsonNode)r).ToArray());
            });
            await SetAdminAsync(db, userId, stays);
            if (!stays) await db.Sessions.Where(s => s.UserId == userId).ExecuteDeleteAsync();
            await StaffGate.AuditAsync(db, userId, "toolbox-access", "User", userId, "revoked assetmods (Discord role removed)");
            await t.CommitAsync();
            Infrastructure.SessionCache.Clear();
        }
    }

    public record DiscordVerification(string DiscordId, bool IsMember, bool IsBooster, DateTime ObservedAt, string? Code, string[]? RoleIds = null, DateTime? BoostingSince = null, int BoostCount = 0);

    [HttpPost("/v1/discord/bot/verify")]
    public async Task<object> Verify(DiscordVerification request)
    {
        AuthorizeBot();
        var now = DateTime.UtcNow;
        if (!ulong.TryParse(request.DiscordId, out _) || request.ObservedAt < now.AddMinutes(-2) || request.ObservedAt > now.AddSeconds(30))
            throw ApiException.BadRequest(1, "Invalid verification.");
        await using var tx = await db.Database.BeginTransactionAsync();
                                                                                                          
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({request.DiscordId}))");
        var hash = request.Code is { Length: <= 64 } ? SessionService.Hash(request.Code.Trim().ToUpperInvariant()) : null;
        var id = hash != null ? await db.EconomyAccounts.Where(a => a.LinkCodeHash == hash && a.LinkCodeExpiresAt > now).Select(a => (long?)a.UserId).SingleOrDefaultAsync()
            : await db.EconomyAccounts.Where(a => a.DiscordId == request.DiscordId).Select(a => (long?)a.UserId).SingleOrDefaultAsync();
        if (id == null) throw ApiException.BadRequest(2, "The link code expired or this Discord account is not linked.");
        var a = await Locked(id.Value);
        if (hash != null && (a.LinkCodeHash != hash || a.LinkCodeExpiresAt <= now)) throw ApiException.BadRequest(2, "The link code expired.");
        if (a.DiscordId != null && a.DiscordId != request.DiscordId) throw ApiException.Conflict(3, "This Ryzon account is already linked.");
        if (await db.EconomyAccounts.AnyAsync(x => x.DiscordId == request.DiscordId && x.UserId != id)) throw ApiException.Conflict(3, "This Discord account is already linked.");
        if (request.ObservedAt < a.DiscordVerifiedAt) throw ApiException.BadRequest(4, "Outdated verification.");
        a.DiscordId = request.DiscordId; a.DiscordMember = request.IsMember; a.DiscordBooster = request.IsMember && request.IsBooster;
        a.DiscordVerifiedAt = request.ObservedAt; a.LinkCodeHash = null; a.LinkCodeExpiresAt = null;
        await db.SaveChangesAsync();
        // Weekly boost rewards (BoostRewards.cs) need premium_since; a role-only or older-bot report counts as not boosting.
        // In the link's transaction, so two reports at once can't leave the older one's clock.
        await BoostRewards.RecordAsync(db, id.Value, request.DiscordId, a.DiscordBooster ? request.BoostingSince?.ToUniversalTime() : null, request.BoostCount, now);
        await tx.CommitAsync();
        if (a.DiscordBooster) await AutoGrantBoostPlus(db, notes, id.Value, now);
        // Donor tier roles set a donation floor; leaving the server or losing the role drops it. Older bots send no roleIds.
        if (request.RoleIds != null || !request.IsMember) await Donors.SetDiscordFloorAsync(db, id.Value, request.IsMember ? Donors.RoleFloor(request.RoleIds) : 0);
        if (request.RoleIds != null || !request.IsMember) await SyncDiscordAdminAsync(db, id.Value, request.IsMember && request.RoleIds!.Any(AdminRoles.Contains));
        if (request.RoleIds != null || !request.IsMember) await SyncDiscordAssetModAsync(db, id.Value, request.IsMember && request.RoleIds!.Contains(AssetModRole));
        return new { linked = true, userId = id, booster = a.DiscordBooster };
    }
}
