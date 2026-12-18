using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Site;

// Weekly Discord boost rewards: 200 R$ per boost (max 2) for every full 7 days a linked member stays boosted.
// The bot reports boostingSince (premium_since) and boostCount through /v1/discord/bot/verify; BoostRewardWorker pays.
// PaidThrough starts at the row's creation (deploy time or later), so boosting from before the feature is never paid.
public static class BoostRewards
{
    public const string Schema = """
        CREATE TABLE IF NOT EXISTS discord_boost_rewards (
            "UserId" bigint PRIMARY KEY REFERENCES users ("Id"),
            "BoostingSince" timestamp with time zone NULL,
            "BoostCount" integer NOT NULL DEFAULT 1,
            "PaidThrough" timestamp with time zone NOT NULL DEFAULT now()
        );
        -- The Discord account this clock belongs to. Clocks from before the column belong to the Discord linked today.
        ALTER TABLE discord_boost_rewards ADD COLUMN IF NOT EXISTS "DiscordId" text NULL;
        UPDATE discord_boost_rewards r SET "DiscordId" = a."DiscordId" FROM economy_accounts a
            WHERE a."UserId" = r."UserId" AND r."DiscordId" IS NULL AND a."DiscordId" IS NOT NULL;
        -- The monthly Plus claim belongs to the Discord account, whichever Ryzon account it is linked to (kept when that account goes).
        CREATE TABLE IF NOT EXISTS discord_plus_claims (
            "DiscordId" text PRIMARY KEY,
            "UserId" bigint NOT NULL,
            "PeriodStart" timestamp with time zone NOT NULL
        );
        INSERT INTO discord_plus_claims SELECT "DiscordId", "UserId", "PlusPeriodStart" FROM economy_accounts
            WHERE "DiscordId" IS NOT NULL AND "PlusPeriodStart" IS NOT NULL AND "PlusPaidThisPeriod" > 0 ON CONFLICT DO NOTHING;
        """;

    public const int PerBoost = 200;
    public static readonly TimeSpan Period = TimeSpan.FromDays(7);

    // The clock runs only while this Discord is linked here and boosting. Stopping (since == null) moves PaidThrough to now, and
    // so does starting again or with another Discord: the weeks in between were not boosted from this account.
    public static Task RecordAsync(AppDb db, long userId, string discordId, DateTime? since, int count, DateTime now) => since is { } s
        ? db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO discord_boost_rewards AS r ("UserId", "DiscordId", "BoostingSince", "BoostCount", "PaidThrough") VALUES ({userId}, {discordId}, {s}, {Math.Clamp(count, 1, 2)}, {now})
            ON CONFLICT ("UserId") DO UPDATE SET "DiscordId" = EXCLUDED."DiscordId", "BoostingSince" = EXCLUDED."BoostingSince", "BoostCount" = EXCLUDED."BoostCount",
              "PaidThrough" = CASE WHEN r."BoostingSince" IS NULL OR r."DiscordId" IS DISTINCT FROM EXCLUDED."DiscordId" THEN GREATEST(r."PaidThrough", {now}) ELSE r."PaidThrough" END
            """)
        : db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE discord_boost_rewards SET "BoostingSince" = NULL, "PaidThrough" = GREATEST("PaidThrough", {now})
            WHERE "UserId" = {userId} AND "BoostingSince" IS NOT NULL
            """);

    record Due(DateTime BoostingSince, int BoostCount, DateTime PaidThrough);

    public static async Task<int> PayDueAsync(AppDb db, DateTime now, ILogger log)
    {
        // A Discord unlinked or moved outside the bot's reports (staff) stops its clock here.
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE discord_boost_rewards r SET "BoostingSince" = NULL, "PaidThrough" = GREATEST(r."PaidThrough", {now})
            WHERE r."BoostingSince" IS NOT NULL AND NOT EXISTS (SELECT 1 FROM economy_accounts a WHERE a."UserId" = r."UserId" AND a."DiscordId" = r."DiscordId")
            """);
        // Only members the bot confirmed recently; a stale record waits rather than paying on old information.
        var fresh = now.AddMinutes(-30);
        var ids = await db.Database.SqlQuery<long>($"""
            SELECT r."UserId" AS "Value" FROM discord_boost_rewards r JOIN economy_accounts a ON a."UserId" = r."UserId"
            WHERE r."BoostingSince" IS NOT NULL AND a."DiscordMember" AND a."DiscordBooster" AND a."DiscordVerifiedAt" > {fresh}
              AND GREATEST(r."BoostingSince", r."PaidThrough") + interval '7 days' <= {now}
            """).ToListAsync();
        var paid = 0;
        foreach (var id in ids)
        {
            // One account that fails must not hold up the rest. PaidThrough and the payment are one transaction, so a retry can't pay twice.
            try
            {
                await using var tx = await db.Database.BeginTransactionAsync();
                // Row lock: a second instance waits here and then sees the advanced PaidThrough.
                var r = (await db.Database.SqlQuery<Due>($"""
                    SELECT r."BoostingSince", r."BoostCount", r."PaidThrough" FROM discord_boost_rewards r
                    JOIN economy_accounts a ON a."UserId" = r."UserId" AND a."DiscordId" = r."DiscordId"
                    WHERE r."UserId" = {id} AND r."BoostingSince" IS NOT NULL AND a."DiscordMember" AND a."DiscordBooster" AND a."DiscordVerifiedAt" > {fresh}
                    FOR UPDATE OF r
                    """).ToListAsync()).SingleOrDefault();
                if (r == null) continue;
                var start = r.BoostingSince > r.PaidThrough ? r.BoostingSince : r.PaidThrough;
                var periods = (int)((now - start).Ticks / Period.Ticks);
                if (periods < 1) continue;
                var amount = (long)periods * PerBoost * Math.Clamp(r.BoostCount, 1, 2);
                var end = start + Period * periods;
                await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE discord_boost_rewards SET \"PaidThrough\" = {end} WHERE \"UserId\" = {id}");
                await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Robux, u => u.Robux + amount));
                db.Transactions.Add(new Transaction { UserId = id, Kind = TransactionKind.PremiumStipend, Amount = amount,
                    Description = $"Discord boost reward ({r.BoostCount.ToString()} boost{(r.BoostCount > 1 ? "s" : "")}, {periods * 7} days)" });
                await db.SaveChangesAsync(); await tx.CommitAsync();
                db.ChangeTracker.Clear();
                paid++;
            }
            catch (Exception e) { log.LogError(e, "Discord boost reward failed for user {User}", id); db.ChangeTracker.Clear(); }
        }
        return paid;
    }
}

public class BoostRewardWorker(IServiceScopeFactory scopes, ILogger<BoostRewardWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var paid = await BoostRewards.PayDueAsync(scope.ServiceProvider.GetRequiredService<AppDb>(), DateTime.UtcNow, log);
                if (paid > 0) log.LogInformation("Paid Discord boost rewards to {Count} users", paid);
            }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Paying Discord boost rewards failed"); }
            try { await Task.Delay(TimeSpan.FromMinutes(10), stop); } catch (OperationCanceledException) { }
        }
    }
}
