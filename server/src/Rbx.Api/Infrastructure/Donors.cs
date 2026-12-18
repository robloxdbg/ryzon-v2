using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Infrastructure;

// The donations ledger every donor perk reads. Rows come from staff (DonationsAdminController) or a payment provider's
// webhook; only Status 0 (verified) in USD counts. Refunds/disputes flip Status, they never delete rows.
public static class Donors
{
    public const string Schema = """
        CREATE TABLE IF NOT EXISTS donations (
            "Id" bigserial PRIMARY KEY,
            "UserId" bigint NOT NULL REFERENCES users ("Id"),
            "AmountCents" bigint NOT NULL CHECK ("AmountCents" > 0),
            "Currency" text NOT NULL DEFAULT 'USD',
            "Provider" text NOT NULL DEFAULT 'manual',
            "ExternalId" text NULL,
            "Status" smallint NOT NULL DEFAULT 0,
            "Note" text NOT NULL DEFAULT '',
            "RecordedBy" bigint NULL,
            "CreatedAt" timestamp with time zone NOT NULL DEFAULT now()
        );
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_donations_Provider_ExternalId" ON donations ("Provider", "ExternalId") WHERE "ExternalId" IS NOT NULL;
        CREATE INDEX IF NOT EXISTS "IX_donations_UserId" ON donations ("UserId");
        -- Signed webhook messages already handled: each one counts once, whatever address it is sent to.
        CREATE TABLE IF NOT EXISTS donation_webhook_messages ("Signature" text PRIMARY KEY, "At" timestamp with time zone NOT NULL DEFAULT now());
        """;

    // Donor tier roles in the Discord server; the highest one a linked member holds is a donation floor (the bot's verify push).
    public static readonly (string RoleId, long Cents, string Name)[] Tiers =
    [
        ("1581377539358851134", 500, "Pink Sparkle Time Fedora (5$+)"),
        ("1582184444255539230", 1000, "Red Valk (10$+)"),
        ("1582156419505856563", 2000, "Clockwork (20$+)"),
        ("1581377858222170202", 5000, "Duke of the Federation (50$+)"),
        ("1581378218374598777", 10000, "Dominus Astra (100$+)"),
        ("1582156945714843808", 25000, "Green Sparkle Time Fedora (250$+)"),
        ("1581378588924448818", 50000, "Dominus Frigidus (500$+)"),
        ("1581378901173862400", 100000, "Dominus Empyreus (1000$+)"),
    ];

    public const string DiscordSchema = """
        CREATE TABLE IF NOT EXISTS discord_donor_cents (
            "UserId" bigint PRIMARY KEY REFERENCES users ("Id"),
            "Cents" bigint NOT NULL DEFAULT 0,
            "UpdatedAt" timestamp with time zone NOT NULL DEFAULT now()
        );
        """;

    public static long RoleFloor(IEnumerable<string>? roleIds) =>
        roleIds is null ? 0 : Tiers.Where(t => roleIds.Contains(t.RoleId)).Select(t => t.Cents).DefaultIfEmpty(0).Max();

    public static string? TierName(long cents) => Tiers.LastOrDefault(t => cents >= t.Cents).Name;

    // Stores the Discord role floor; clears the perks cache when it changed.
    public static async Task SetDiscordFloorAsync(AppDb db, long userId, long cents)
    {
        var changed = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO discord_donor_cents ("UserId", "Cents") VALUES ({userId}, {cents})
            ON CONFLICT ("UserId") DO UPDATE SET "Cents" = EXCLUDED."Cents", "UpdatedAt" = now() WHERE discord_donor_cents."Cents" <> EXCLUDED."Cents"
            """);
        if (changed > 0) Forget(userId);
    }

    public const short Verified = 0, Refunded = 1, Disputed = 2;

    static readonly ConcurrentDictionary<long, (DateTime At, DonorPerks Perks)> Cache = new();

    public static Task<long> TotalCentsAsync(AppDb db, long userId) => db.Database.SqlQuery<long>(
        $"""
        SELECT GREATEST(
            (SELECT COALESCE(SUM("AmountCents"), 0) FROM donations WHERE "UserId" = {userId} AND "Status" = 0 AND "Currency" = 'USD'),
            (SELECT COALESCE(MAX("Cents"), 0) FROM discord_donor_cents WHERE "UserId" = {userId}))::bigint AS "Value"
        """).SingleAsync();

    public static async Task<DonorPerks> PerksAsync(AppDb db, long userId)
    {
        if (Cache.TryGetValue(userId, out var c) && DateTime.UtcNow - c.At < TimeSpan.FromSeconds(30)) return c.Perks;
        var perks = DonorPerks.For(await TotalCentsAsync(db, userId));
        Cache[userId] = (DateTime.UtcNow, perks);
        return perks;
    }

    public static void Forget(long userId) => Cache.TryRemove(userId, out _);
}

public record DonorPerks(long TotalCents, bool CustomPfp, bool GifPfp, bool Colors, bool Fonts, bool AutoApprove, int MaxUsernames)
{
    public static DonorPerks For(long c) => new(c, c >= 1000, c >= 2000, c >= 1000, c >= 2000, c >= 2000,
        c >= 20000 ? 4 : c >= 10000 ? 3 : c >= 5000 ? 2 : 1);
}
