using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Economy;

// Pending Robux, as on Roblox: what a creator earns from a sale (and a seller from a Limited resale) is held for a while
// before it can be spent. Each payout is a SalePayout row; until ReleaseAt it shows as Pending Robux on the
// Transactions pages, then PendingRobuxWorker adds it to the user's balance or the group's funds.
public static class PendingRobux
{
    // Economy:PendingMinutes (default 3), set at startup.
    public static TimeSpan Hold { get; set; } = TimeSpan.FromMinutes(3);

    // Payouts held under a longer hold (an earlier setting) are due as soon as the current hold has passed.
    public static Task<int> ShortenAsync(AppDb db) => db.Database.ExecuteSqlInterpolatedAsync(
        $"UPDATE sale_payouts SET \"ReleaseAt\" = \"CreatedAt\" + {Hold} WHERE \"ReleasedAt\" IS NULL AND \"ReleaseAt\" > \"CreatedAt\" + {Hold}");

    // Holds a payout. tx is the seller's Sale/ResaleSale row (users only) so the row can show as pending.
    public static void Add(AppDb db, long amount, long buyerId, long? catalogItemId, long? userId = null, long? groupId = null, Transaction? tx = null)
    {
        if (amount <= 0 || (userId is null) == (groupId is null)) return;
        var now = DateTime.UtcNow;
        db.SalePayouts.Add(new SalePayout { UserId = userId, GroupId = groupId, Transaction = tx, Amount = amount, BuyerId = buyerId, CatalogItemId = catalogItemId, CreatedAt = now, ReleaseAt = now + Hold });
    }

    // Moves every payout that is due to its owner, in one statement so a payout is never paid twice.
    public static Task<int> ReleaseDueAsync(AppDb db) => db.Database.ExecuteSqlRawAsync("""
        WITH due AS (
            UPDATE sale_payouts SET "ReleasedAt" = now() WHERE "ReleasedAt" IS NULL AND "ReleaseAt" <= now()
            RETURNING "UserId", "GroupId", "Amount"),
        paid AS (
            UPDATE users x SET "Robux" = x."Robux" + s.amount
            FROM (SELECT "UserId", SUM("Amount") AS amount FROM due WHERE "UserId" IS NOT NULL GROUP BY "UserId") s
            WHERE x."Id" = s."UserId" RETURNING 1)
        UPDATE groups g SET "Funds" = g."Funds" + s.amount
        FROM (SELECT "GroupId", SUM("Amount") AS amount FROM due WHERE "GroupId" IS NOT NULL GROUP BY "GroupId") s
        WHERE g."Id" = s."GroupId"
        """);

    public static Task<long> PendingForUser(AppDb db, long userId) =>
        db.SalePayouts.Where(p => p.UserId == userId && p.ReleasedAt == null).SumAsync(p => p.Amount);

    public static Task<long> PendingForGroup(AppDb db, long groupId) =>
        db.SalePayouts.Where(p => p.GroupId == groupId && p.ReleasedAt == null).SumAsync(p => p.Amount);
}

public class PendingRobuxWorker(IServiceScopeFactory scopes, ILogger<PendingRobuxWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        try { using var scope = scopes.CreateScope(); await PendingRobux.ShortenAsync(scope.ServiceProvider.GetRequiredService<AppDb>()); }
        catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Shortening pending Robux holds failed"); }
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                await PendingRobux.ReleaseDueAsync(scope.ServiceProvider.GetRequiredService<AppDb>());
            }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Releasing pending Robux failed"); }
            try { await Task.Delay(TimeSpan.FromSeconds(15), stop); } catch (OperationCanceledException) { }
        }
    }
}
