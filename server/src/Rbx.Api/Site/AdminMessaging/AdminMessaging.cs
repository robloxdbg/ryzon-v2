using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;
using Rbx.Api.Realtime;

namespace Rbx.Api.Site.AdminMessaging;

// Admin messages from the official Ryzon account (SenderId null, like MessagesController.Send): every send is a row in
// admin_broadcasts that BroadcastWorker delivers in chunks of one SQL statement each, so a send to everyone never loads
// all users into memory, resumes after a restart (Cursor) and never delivers twice (unique BroadcastId+UserId).
public static class AdminBroadcasts
{
    public const string Schema = """
        CREATE TABLE IF NOT EXISTS admin_broadcasts (
            "Id" bigserial PRIMARY KEY,
            "AdminUserId" bigint NULL REFERENCES users ("Id") ON DELETE SET NULL,
            "Audience" text NOT NULL CHECK ("Audience" IN ('users', 'all')),
            "UserIds" bigint[] NULL,
            "Subject" text NOT NULL,
            "Body" text NOT NULL,
            "Total" integer NOT NULL,
            "Delivered" integer NOT NULL DEFAULT 0,
            "Cursor" bigint NOT NULL DEFAULT 0,
            "UpToId" bigint NOT NULL,
            "Status" text NOT NULL DEFAULT 'queued',
            "Attempts" integer NOT NULL DEFAULT 0,
            "Error" text NULL,
            "CreatedAt" timestamp with time zone NOT NULL DEFAULT now(),
            "StartedAt" timestamp with time zone NULL,
            "FinishedAt" timestamp with time zone NULL,
            "UpdatedAt" timestamp with time zone NOT NULL DEFAULT now()
        );
        CREATE INDEX IF NOT EXISTS "IX_admin_broadcasts_open" ON admin_broadcasts ("Id") WHERE "Status" IN ('queued', 'running');
        CREATE INDEX IF NOT EXISTS "IX_admin_broadcasts_admin" ON admin_broadcasts ("AdminUserId", "CreatedAt");
        ALTER TABLE system_messages ADD COLUMN IF NOT EXISTS "BroadcastId" bigint NULL;
        CREATE UNIQUE INDEX IF NOT EXISTS "UX_system_messages_broadcast" ON system_messages ("BroadcastId", "UserId") WHERE "BroadcastId" IS NOT NULL;
        """;

    public const int MaxRecipients = 200, ManualPerHour = 30, EveryonePerHour = 2, ChunkSize = 1000;
    public const int MaxSubject = MessagesController.MaxSubject, MaxBody = MessagesController.MaxBody;
    static readonly TimeSpan DuplicateWindow = TimeSpan.FromMinutes(2);

    static readonly SemaphoreSlim Wake = new(0, 1);
    public static void Signal() { try { Wake.Release(); } catch (SemaphoreFullException) { } }
    internal static Task WaitAsync(TimeSpan max, CancellationToken stop) => Wake.WaitAsync(max, stop);

    public record Enqueued(long Id, int Total, bool Duplicate);

    // Validates nothing about the caller: callers check StaffGate first. Duplicate detection, limits, the insert and the
    // audit row run in one transaction under one global advisory lock (sends are rare), so a double-click, two tabs or
    // two staffers can't slip past the limits, and a queued broadcast always has its audit entry.
    public static async Task<Enqueued> EnqueueAsync(AppDb db, long adminId, bool everyone, long[] userIds, string subject, string body)
    {
        var ids = everyone ? null : userIds.Distinct().OrderBy(x => x).ToArray();
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(7007, 0)");
        var audience = everyone ? "all" : "users";
        var dup = (await db.Database.SqlQuery<DupRow>($"""
            SELECT "Id", "Total" FROM admin_broadcasts
            WHERE "AdminUserId" = {adminId} AND "Audience" = {audience} AND "Subject" = {subject} AND "Body" = {body}
              AND "UserIds" IS NOT DISTINCT FROM {ids}::bigint[] AND "Status" <> 'failed' AND "CreatedAt" > {DateTime.UtcNow - DuplicateWindow}
            ORDER BY "Id" DESC LIMIT 1
            """).ToListAsync()).FirstOrDefault();
        if (dup is not null) return new(dup.Id, dup.Total, true);
        // Everyone: a site-wide limit (all staff together). Picked users: per admin.
        var hourAgo = DateTime.UtcNow.AddHours(-1);
        var recent = (await db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM admin_broadcasts
            WHERE "Audience" = {audience} AND ({everyone} OR "AdminUserId" = {adminId}) AND "CreatedAt" > {hourAgo}
            """).ToListAsync())[0];
        if (recent >= (everyone ? EveryonePerHour : ManualPerHour))
            throw new ApiException(429, 3, everyone ? $"Staff can message everyone {EveryonePerHour} times per hour. Try again later." : $"You can send {ManualPerHour} messages per hour. Try again later.");
        var row = (await db.Database.SqlQuery<DupRow>($"""
            INSERT INTO admin_broadcasts ("AdminUserId", "Audience", "UserIds", "Subject", "Body", "Total", "UpToId")
            SELECT {adminId}, {audience}, {ids}::bigint[], {subject}, {body}, count(*)::int, COALESCE(max("Id"), 0) FROM users
            WHERE {everyone} OR "Id" = ANY({ids ?? []})
            RETURNING "Id", "Total"
            """).ToListAsync())[0];
        var who = everyone ? "everyone" : "users " + string.Join(",", ids!.Take(20)) + (ids!.Length > 20 ? ",…" : "");
        await StaffGate.AuditAsync(db, adminId, "send-message", everyone ? "All" : "User", everyone ? 0 : ids![0], $"broadcast {row.Id}: {who} -> {row.Total} user(s): {subject}");
        await tx.CommitAsync();
        Signal();
        return new(row.Id, row.Total, false);
    }

    class DupRow { public long Id { get; set; } public int Total { get; set; } }
    class ChunkRow { public int Scanned { get; set; } public long[] UserIds { get; set; } = []; }

    // One chunk = one statement: insert the messages and bell notifications for the next ChunkSize users after Cursor
    // and move Cursor/Delivered, atomically. FOR UPDATE serializes two workers (e.g. during a deploy overlap).
    // Returns null when the broadcast is finished, else the user ids that got a message in this chunk.
    internal static async Task<long[]?> DeliverChunkAsync(AppDb db, long id)
    {
        // shortcut: the "New messages" opt-out is matched with a regex on users.Settings (text, may hold invalid JSON),
        // which mirrors NotificationPreferencesController.Wants; switch to a jsonb test if Settings becomes jsonb.
        var r = (await db.Database.SqlQuery<ChunkRow>($$"""
            WITH b AS (SELECT * FROM admin_broadcasts WHERE "Id" = {{id}} AND "Status" IN ('queued', 'running') FOR UPDATE),
            batch AS (
                SELECT u."Id", COALESCE(u."Settings", '') AS "Settings" FROM users u, b
                WHERE u."Id" > b."Cursor" AND u."Id" <= b."UpToId" AND (b."Audience" = 'all' OR u."Id" = ANY(b."UserIds"))
                ORDER BY u."Id" LIMIT {{ChunkSize}}),
            ins AS (
                INSERT INTO system_messages ("UserId", "SenderId", "Subject", "Body", "IsRead", "IsArchived", "CreatedAt", "UpdatedAt", "BroadcastId")
                SELECT batch."Id", NULL, b."Subject", b."Body", false, false, now(), now(), b."Id" FROM batch, b
                ON CONFLICT ("BroadcastId", "UserId") WHERE "BroadcastId" IS NOT NULL DO NOTHING
                RETURNING "Id", "UserId"),
            note AS (
                INSERT INTO notifications ("UserId", "Category", "ActorUserId", "Amount", "Detail", "CreatedAt")
                SELECT ins."UserId", {{(int)NotificationCategory.PrivateMessageReceived}}, NULL, ins."Id", left(b."Body", 160), now()
                FROM ins JOIN batch ON batch."Id" = ins."UserId", b
                WHERE batch."Settings" !~ '"PrivateMessageReceived"\s*:\s*"None"'),
            upd AS (
                UPDATE admin_broadcasts a SET "Cursor" = (SELECT max("Id") FROM batch), "Delivered" = a."Delivered" + (SELECT count(*) FROM ins),
                    "Status" = 'running', "StartedAt" = COALESCE(a."StartedAt", now()), "UpdatedAt" = now(), "Attempts" = 0
                WHERE a."Id" = {{id}} AND EXISTS (SELECT 1 FROM batch))
            SELECT (SELECT count(*)::int FROM batch) AS "Scanned", COALESCE((SELECT array_agg("UserId") FROM ins), '{}'::bigint[]) AS "UserIds"
            """).ToListAsync())[0];
        if (r.Scanned > 0) return r.UserIds;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE admin_broadcasts SET "Status" = 'done', "FinishedAt" = now(), "UpdatedAt" = now(), "Error" = NULL WHERE "Id" = {id} AND "Status" IN ('queued', 'running')
            """);
        return null;
    }
}

public class BroadcastWorker(IServiceScopeFactory scopes, RealtimePublisher realtime, ILogger<BroadcastWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            long? id = null;
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDb>();
                // One chunk per pass, picked-user sends first, so a long send to everyone never holds up a one-user message.
                var open = await db.Database.SqlQuery<long>($"""
                    SELECT "Id" AS "Value" FROM admin_broadcasts WHERE "Status" IN ('queued', 'running') ORDER BY "Audience" = 'all', "Id" LIMIT 1
                    """).ToListAsync(stop);
                if (open.Count > 0)
                {
                    id = open[0];
                    var all = (await db.Database.SqlQuery<string>($"""SELECT "Audience" AS "Value" FROM admin_broadcasts WHERE "Id" = {id}""").ToListAsync(stop))[0] == "all";
                    // A send to everyone skips realtime (it would be one SignalR push per user); badges and the bell
                    // pick it up on the next page load or poll. Picked users get the same pushes as a user message.
                    if (await AdminBroadcasts.DeliverChunkAsync(db, id.Value) is { Length: > 0 } got && !all)
                    {
                        await realtime.PublishAsync(got, "PrivateMessages", _ => new Dictionary<string, object?> { ["Type"] = "NewMessage" });
                        await realtime.PublishAsync(got, "NotificationStream", _ => new Dictionary<string, object?> { ["Type"] = "NewNotification" });
                    }
                    continue;
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogError(e, "Admin broadcast {Id} failed", id);
                if (id is { } bad) await Fail(bad, e.Message);
                try { await Task.Delay(TimeSpan.FromSeconds(10), stop); } catch (OperationCanceledException) { }
                continue;
            }
            try { await AdminBroadcasts.WaitAsync(TimeSpan.FromSeconds(30), stop); } catch (OperationCanceledException) { }
        }
    }

    // Retries are safe (each chunk is idempotent); after 5 failures in a row the broadcast stops as 'failed'.
    async Task Fail(long id, string error)
    {
        try
        {
            using var scope = scopes.CreateScope();
            await scope.ServiceProvider.GetRequiredService<AppDb>().Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE admin_broadcasts SET "Attempts" = "Attempts" + 1, "Error" = left({error}, 500), "UpdatedAt" = now(),
                    "Status" = CASE WHEN "Attempts" + 1 >= 5 THEN 'failed' ELSE "Status" END,
                    "FinishedAt" = CASE WHEN "Attempts" + 1 >= 5 THEN now() ELSE "FinishedAt" END
                WHERE "Id" = {id}
                """);
        }
        catch (Exception e) { log.LogError(e, "Recording broadcast {Id} failure failed", id); }
    }
}

[ApiController]
public class AdminMessagingController(AppDb db) : ControllerBase
{
    const string Role = "comms";

    public record Compose(string? Audience, long[]? UserIds, string? Subject, string? Body, string? ConfirmText);

    async Task<(bool Everyone, long[] Ids, string Subject, string Body, List<User> Users)> Check(Compose c, bool forSend)
    {
        var everyone = c.Audience switch { "all" => true, "users" => false, _ => throw ApiException.BadRequest(1, "Choose who receives the message.") };
        var subject = (c.Subject ?? "").Trim(); var body = (c.Body ?? "").Trim();
        if (forSend && subject.Length == 0 || subject.Length > AdminBroadcasts.MaxSubject) throw ApiException.BadRequest(2, $"The subject needs 1 to {AdminBroadcasts.MaxSubject} characters.");
        if (forSend && body.Length == 0 || body.Length > AdminBroadcasts.MaxBody) throw ApiException.BadRequest(3, $"The message needs 1 to {AdminBroadcasts.MaxBody} characters.");
        var ids = everyone ? [] : (c.UserIds ?? []).Distinct().ToArray();
        if (!everyone && ids.Length == 0) throw ApiException.BadRequest(4, "Pick at least one recipient.");
        if (ids.Length > AdminBroadcasts.MaxRecipients) throw ApiException.BadRequest(5, $"Pick at most {AdminBroadcasts.MaxRecipients} recipients, or send to everyone.");
        var users = everyone ? [] : await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToListAsync();
        if (users.Count != ids.Length)
        {
            var missing = ids.Except(users.Select(u => u.Id)).Take(10);
            throw ApiException.BadRequest(6, "Unknown user id(s): " + string.Join(", ", missing));
        }
        return (everyone, ids, subject, body, users);
    }

    static object Card(User u) => new { id = u.Id, name = u.Username, displayName = u.DisplayName, hasVerifiedBadge = u.HasVerifiedBadge };

    // Exactly what the inbox would show: sender Ryzon (verified), the body HTML-encoded by the same code as the inbox.
    [HttpPost("/__admin/api/messages/preview")]
    public async Task<object> Preview(Compose c)
    {
        await StaffGate.RequireAsync(HttpContext, db, Role);
        var (everyone, _, subject, body, users) = await Check(c, false);
        var count = everyone ? await db.Users.CountAsync() : users.Count;
        return new
        {
            recipients = count, users = users.Take(50).Select(Card),
            sender = new { id = 1L, name = "Ryzon", displayName = "Ryzon", hasVerifiedBadge = true },
            subject, body = MessagesController.Html(body), isSystemMessage = true,
        };
    }

    [HttpPost("/__admin/api/messages/send")]
    public async Task<object> Send(Compose c)
    {
        var me = await StaffGate.RequireAsync(HttpContext, db, Role);
        var (everyone, ids, subject, body, _) = await Check(c, true);
        if (everyone && c.ConfirmText?.Trim() != "SEND") throw ApiException.BadRequest(7, "Type SEND to confirm a message to everyone.");
        var q = await AdminBroadcasts.EnqueueAsync(db, me.Id, everyone, ids, subject, body);
        return new { id = q.Id, total = q.Total, duplicate = q.Duplicate };
    }

    public class HistoryRow
    {
        public long Id { get; set; } public long? AdminUserId { get; set; } public string? AdminName { get; set; } public string Audience { get; set; } = "";
        public string Subject { get; set; } = ""; public string Body { get; set; } = ""; public int Total { get; set; } public int Delivered { get; set; }
        public string Status { get; set; } = ""; public string? Error { get; set; } public DateTime CreatedAt { get; set; } public DateTime? StartedAt { get; set; } public DateTime? FinishedAt { get; set; }
    }

    [HttpGet("/__admin/api/messages/broadcasts")]
    public async Task<object> Broadcasts([FromQuery] long? before = null, [FromQuery] long? id = null)
    {
        await StaffGate.RequireAsync(HttpContext, db, Role);
        var b = before ?? long.MaxValue;
        var rows = await db.Database.SqlQuery<HistoryRow>($"""
            SELECT a."Id", a."AdminUserId", u."Username"::text AS "AdminName", a."Audience", a."Subject", a."Body", a."Total", a."Delivered",
                   a."Status", a."Error", a."CreatedAt", a."StartedAt", a."FinishedAt"
            FROM admin_broadcasts a LEFT JOIN users u ON u."Id" = a."AdminUserId"
            WHERE a."Id" < {b} AND ({id}::bigint IS NULL OR a."Id" = {id})
            ORDER BY a."Id" DESC LIMIT 50
            """).ToListAsync();
        return new { data = rows, nextBefore = rows.Count == 50 ? rows[^1].Id : (long?)null };
    }

    [HttpGet("/__admin/api/messages/user-search")]
    public async Task<object> UserSearch([FromQuery] string? q)
    {
        await StaffGate.RequireAsync(HttpContext, db, Role);
        q = (q ?? "").Trim().TrimStart('@');
        if (q.Length == 0) return new { data = Array.Empty<object>() };
        var pattern = q.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
        var idMatch = long.TryParse(q, out var asId) ? asId : -1;
        // shortcut: ILIKE prefix on citext scans users; add a text_pattern_ops index on lower("Username") if users grow past ~1M.
        var users = await db.Users.AsNoTracking()
            .Where(u => u.Id == idMatch || EF.Functions.ILike(u.Username, pattern, "\\"))
            .OrderBy(u => u.Id != idMatch).ThenBy(u => u.Username.Length).ThenBy(u => u.Username).Take(20).ToListAsync();
        return new { data = users.Select(Card) };
    }
}
