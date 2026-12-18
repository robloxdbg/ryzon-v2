using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site.AdminPanel;

// Activity module: one user's timeline merged from every table that records something they did (or that was done to them).
// account_integrity only: it shows IPs, devices and message subjects. Chat message text is never shown, only that one was sent.
public partial class AdminPanelController
{
    public record Ev(DateTime At, string Kind, string Summary, long? Ref);

    // Each source: an indexed "newest first, before the cursor" query for one user. @id, @before, @lim.
    static readonly (string Source, string Sql)[] ActivitySources =
    [
        ("security", """SELECT "CreatedAt" AS "At", "Kind", trim(concat_ws(' · ', NULLIF("Details", ''), NULLIF("Ip", ''))) AS "Summary", NULL::bigint AS "Ref" FROM security_events WHERE "UserId" = @id AND "CreatedAt" <= @before ORDER BY "CreatedAt" DESC LIMIT @lim"""),
        ("session", """SELECT "CreatedAt" AS "At", 'session-start' AS "Kind", concat_ws(' · ', NULLIF("Ip", ''), left("UserAgent", 120)) AS "Summary", NULL::bigint AS "Ref" FROM sessions WHERE "UserId" = @id AND "CreatedAt" <= @before ORDER BY "CreatedAt" DESC LIMIT @lim"""),
        ("join", """SELECT p."LastPlayedAt" AS "At", 'game-join' AS "Kind", concat('Last played ', e."Name", ' (', round(p."SecondsPlayed" / 60.0), ' min total)') AS "Summary", e."RootPlaceId" AS "Ref" FROM experience_plays p JOIN experiences e ON e."Id" = p."ExperienceId" WHERE p."UserId" = @id AND p."LastPlayedAt" <= @before ORDER BY p."LastPlayedAt" DESC LIMIT @lim"""),
        ("message", """SELECT "CreatedAt" AS "At", 'message-sent' AS "Kind", concat('To #', "UserId", ': ', left("Subject", 120)) AS "Summary", "UserId" AS "Ref" FROM system_messages WHERE "SenderId" = @id AND "CreatedAt" <= @before ORDER BY "CreatedAt" DESC LIMIT @lim"""),
        ("chat", """SELECT "CreatedAt" AS "At", 'chat-sent' AS "Kind", 'Sent a chat message' AS "Summary", NULL::bigint AS "Ref" FROM chat_messages WHERE "SenderUserId" = @id AND "CreatedAt" <= @before ORDER BY "CreatedAt" DESC LIMIT @lim"""),
        ("username", """SELECT "ChangedAt" AS "At", 'username-change' AS "Kind", concat('Changed username (previous: ', "Username", ')') AS "Summary", NULL::bigint AS "Ref" FROM username_history WHERE "UserId" = @id AND "ChangedAt" <= @before ORDER BY "ChangedAt" DESC LIMIT @lim"""),
        ("username", """SELECT "ClaimedAt" AS "At", 'username-owned' AS "Kind", concat('Claimed username ', "Username"::text) AS "Summary", NULL::bigint AS "Ref" FROM owned_usernames WHERE "UserId" = @id AND "ClaimedAt" <= @before ORDER BY "ClaimedAt" DESC LIMIT @lim"""),
        ("pfp", """SELECT "CreatedAt" AS "At", 'pfp-upload' AS "Kind", concat('Uploaded a ', "Kind", ' profile picture (now ', "Status", ')') AS "Summary", "Id" AS "Ref" FROM profile_pictures WHERE "UserId" = @id AND "CreatedAt" <= @before ORDER BY "CreatedAt" DESC LIMIT @lim"""),
        ("pfp", """SELECT "RemovedAt" AS "At", 'pfp-removed' AS "Kind", concat('Profile picture removed: ', coalesce("RemovedReason", '')) AS "Summary", "Id" AS "Ref" FROM profile_pictures WHERE "UserId" = @id AND "RemovedAt" IS NOT NULL AND "RemovedAt" <= @before ORDER BY "RemovedAt" DESC LIMIT @lim"""),
        ("transaction", """SELECT "CreatedAt" AS "At", CASE "Kind" WHEN 0 THEN 'purchase' WHEN 1 THEN 'sale' WHEN 2 THEN 'currency-purchase' WHEN 3 THEN 'premium-stipend' WHEN 4 THEN 'group-payout' WHEN 5 THEN 'adjustment' WHEN 6 THEN 'trade' WHEN 7 THEN 'resale-purchase' WHEN 8 THEN 'resale-sale' WHEN 9 THEN 'gift-sent' WHEN 10 THEN 'gift-received' ELSE 'transaction' END AS "Kind", concat(CASE WHEN "Amount" > 0 THEN '+' ELSE '' END, "Amount", ' R$ · ', left("Description", 160)) AS "Summary", "CounterpartyUserId" AS "Ref" FROM transactions WHERE "UserId" = @id AND "CreatedAt" <= @before ORDER BY "CreatedAt" DESC LIMIT @lim"""),
        ("moderation", """SELECT "CreatedAt" AS "At", CASE "Kind" WHEN 0 THEN 'warning' WHEN 1 THEN 'ban' ELSE 'termination' END AS "Kind", concat(left("Reason", 200), CASE WHEN "EndsAt" IS NOT NULL THEN concat(' (until ', to_char("EndsAt", 'YYYY-MM-DD HH24:MI'), ' UTC)') ELSE '' END) AS "Summary", NULL::bigint AS "Ref" FROM moderation_actions WHERE "UserId" = @id AND "CreatedAt" <= @before ORDER BY "CreatedAt" DESC LIMIT @lim"""),
        ("staff", """SELECT "CreatedAt" AS "At", "Action" AS "Kind", left("Details", 240) AS "Summary", "AdminUserId" AS "Ref" FROM admin_audit WHERE "TargetType" = 'User' AND "TargetId" = @id AND "CreatedAt" <= @before ORDER BY "CreatedAt" DESC LIMIT @lim"""),
        ("donation", """SELECT "CreatedAt" AS "At", 'donation' AS "Kind", concat(to_char("AmountCents" / 100.0, 'FM999999990.00'), ' ', "Currency", ' via ', "Provider", CASE "Status" WHEN 1 THEN ' (refunded)' WHEN 2 THEN ' (disputed)' ELSE '' END) AS "Summary", "Id" AS "Ref" FROM donations WHERE "UserId" = @id AND "CreatedAt" <= @before ORDER BY "CreatedAt" DESC LIMIT @lim"""),
        ("account", """SELECT "CreatedAt" AS "At", 'account-created' AS "Kind", 'Account created' AS "Summary", NULL::bigint AS "Ref" FROM users WHERE "Id" = @id AND "CreatedAt" <= @before"""),
    ];

    // GET /__admin/api/panel/activity/{id}?before=<iso>&skip=<n>&limit=50&sources=security,join,... -> {data:[{at,source,kind,summary,ref}], next, nextSkip, unavailable:[...]}
    // Cursor = (before, skip): rows at or before `before`, minus the `skip` rows at exactly `before` already shown, so ties at a page edge aren't lost.
    [HttpGet("/__admin/api/panel/activity/{id:long}")]
    public async Task<object> Activity(long id, [FromQuery] DateTime? before, [FromQuery] string? sources, [FromQuery] int limit = 50, [FromQuery] int skip = 0)
    {
        await Staff(PiiRoles);
        if (!await db.Users.AnyAsync(u => u.Id == id)) throw ApiException.NotFound("No such user.");
        limit = Math.Clamp(limit, 1, 200);
        skip = before is null ? 0 : Math.Clamp(skip, 0, 10_000);
        var cursor = before is { } b ? Utc(b) : DateTime.UtcNow.AddYears(1);
        var want = string.IsNullOrWhiteSpace(sources) ? null : sources.Split(',').ToHashSet();
        var all = new List<(string Source, Ev E)>(); var unavailable = new HashSet<string>();
        foreach (var (src, sql) in ActivitySources)
        {
            if (want is not null && !want.Contains(src)) continue;
            try
            {
                var rows = await db.Database.SqlQueryRaw<Ev>(sql, new NpgsqlParameter("id", id), new NpgsqlParameter("before", cursor), new NpgsqlParameter("lim", limit + skip)).ToListAsync();
                all.AddRange(rows.Select(r => (src, r)));
            }
            catch (PostgresException e) when (e.SqlState is "42P01" or "42703") { unavailable.Add(src); } // that feature's table isn't installed
        }
        // Stable order so the same tie rows are skipped on the next page.
        var page = all.OrderByDescending(x => x.E.At).ThenBy(x => x.Source, StringComparer.Ordinal).ThenBy(x => x.E.Kind, StringComparer.Ordinal)
            .ThenBy(x => x.E.Summary, StringComparer.Ordinal).ThenBy(x => x.E.Ref).Skip(skip).Take(limit).ToList();
        DateTime? next = page.Count == limit ? page[^1].E.At : null;
        var nextSkip = next is { } n ? page.Count(x => x.E.At == n) + (n == cursor ? skip : 0) : 0;
        return new
        {
            data = page.Select(x => new { at = x.E.At, source = x.Source, kind = x.E.Kind, summary = IpDisplay.MaskText(x.E.Summary), @ref = x.E.Ref }),
            next, nextSkip,
            unavailable,
        };
    }
}
