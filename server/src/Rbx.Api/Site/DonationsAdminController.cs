using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// The donations ledger (Infrastructure/Donors.cs): staff list and record donations and mark them refunded/disputed;
// a payment provider (or a relay in front of one) posts signed events to the webhook once Donations:WebhookSecret is set.
[ApiController]
public partial class DonationsAdminController(AppDb db, IConfiguration cfg) : ControllerBase
{
    public record DonationRow(long Id, long UserId, string Username, long AmountCents, string Currency, string Provider, string? ExternalId, short Status, string Note, long? RecordedBy, DateTime CreatedAt);
    public record DonorTotal(long UserId, string Username, long TotalCents, int Count, DateTime LastAt);

    [GeneratedRegex(@"\A[a-z0-9_-]{1,32}\z")]
    private static partial Regex ProviderName();

    // sort=recent (default): ledger rows, newest first. sort=total: one row per donor, verified USD total, largest first.
    [HttpGet("/__admin/api/donations")]
    public async Task<object> List([FromQuery] long? userId, [FromQuery] string? username, [FromQuery] string? sort, [FromQuery] int limit = 100, [FromQuery] int offset = 0)
    {
        await StaffGate.RequireAsync(HttpContext, db, "economy");
        limit = Math.Clamp(limit, 1, 500); offset = Math.Max(0, offset);
        var uid = userId ?? 0;
        if (uid == 0 && !string.IsNullOrWhiteSpace(username))
            uid = await FindUser(null, username) ?? throw ApiException.NotFound("No user with that username.");
        if (sort == "total")
            return new
            {
                data = await db.Database.SqlQuery<DonorTotal>($"""
                    SELECT d."UserId", u."Username", SUM(d."AmountCents")::bigint AS "TotalCents", COUNT(*)::int AS "Count", MAX(d."CreatedAt") AS "LastAt"
                    FROM donations d JOIN users u ON u."Id" = d."UserId"
                    WHERE d."Status" = 0 AND d."Currency" = 'USD' AND ({uid} = 0 OR d."UserId" = {uid})
                    GROUP BY d."UserId", u."Username" ORDER BY 3 DESC, 1 LIMIT {limit} OFFSET {offset}
                    """).ToListAsync(),
            };
        return new
        {
            data = await db.Database.SqlQuery<DonationRow>($"""
                SELECT d."Id", d."UserId", u."Username", d."AmountCents", d."Currency", d."Provider", d."ExternalId", d."Status", d."Note", d."RecordedBy", d."CreatedAt"
                FROM donations d JOIN users u ON u."Id" = d."UserId"
                WHERE ({uid} = 0 OR d."UserId" = {uid}) ORDER BY d."Id" DESC LIMIT {limit} OFFSET {offset}
                """).ToListAsync(),
        };
    }

    public record RecordRequest(long? UserId, string? Username, long AmountCents, string? Currency, string? Provider, string? ExternalId, string? Note);

    [HttpPost("/__admin/api/donations")]
    public async Task<object> Record(RecordRequest req)
    {
        var me = await StaffGate.RequireAsync(HttpContext, db, "economy");
        var uid = await FindUser(req.UserId, req.Username) ?? throw ApiException.NotFound("No such user.");
        var (currency, provider, externalId, note) = Validate(req.AmountCents, req.Currency, req.Provider ?? "manual", req.ExternalId, req.Note);
        if (currency != "USD") throw ApiException.BadRequest(3, "Only USD donations count toward perks; convert the amount to USD cents.");
        await using var tx = await db.Database.BeginTransactionAsync();
        var id = await Insert(uid, req.AmountCents, currency, provider, externalId, note, me.Id)
            ?? throw ApiException.Conflict(4, "A donation with that provider and external ID is already recorded.");
        await StaffGate.AuditAsync(db, me.Id, "donation-record", "User", uid, JsonSerializer.Serialize(new { id, req.AmountCents, currency, provider, externalId, note }));
        await tx.CommitAsync();
        Donors.Forget(uid);
        return new { id, userId = uid, perks = await Donors.PerksAsync(db, uid) };
    }

    public record StatusRequest(short Status, string? Note);

    [HttpPost("/__admin/api/donations/{id:long}/status")]
    public async Task<object> SetStatus(long id, StatusRequest req)
    {
        var me = await StaffGate.RequireAsync(HttpContext, db, "economy");
        if (req.Status is not (Donors.Verified or Donors.Refunded or Donors.Disputed)) throw ApiException.BadRequest(5, "Status must be 0 (verified), 1 (refunded) or 2 (disputed).");
        var note = (req.Note ?? "").Trim();
        if (note.Length > 500) throw ApiException.BadRequest(6, "Note is too long.");
        await using var tx = await db.Database.BeginTransactionAsync();
        var uid = (await db.Database.SqlQuery<long>($"""
            UPDATE donations SET "Status" = {req.Status}, "Note" = CASE WHEN {note} = '' THEN "Note" ELSE {note} END
            WHERE "Id" = {id} RETURNING "UserId" AS "Value"
            """).ToListAsync()).Cast<long?>().FirstOrDefault() ?? throw ApiException.NotFound("No such donation.");
        await StaffGate.AuditAsync(db, me.Id, "donation-status", "Donation", id, JsonSerializer.Serialize(new { userId = uid, status = req.Status, note }));
        await tx.CommitAsync();
        Donors.Forget(uid);
        return new { id, userId = uid, status = req.Status, perks = await Donors.PerksAsync(db, uid) };
    }

    // Provider webhook. 404 unless Donations:WebhookSecret is set. Headers: X-Ryzon-Timestamp (unix seconds, within 5 min)
    // and X-Ryzon-Signature: sha256=<hex HMAC-SHA256(secret, "<timestamp>.<raw body>")>. Body (JSON):
    // { "externalId": "...", "userId": 1 | "username": "...", "amountCents": 1000, "currency": "USD", "status": "verified"|"refunded"|"disputed", "note": "" }
    // Idempotent on (provider, externalId): a repeat with the same status is a no-op, a new status updates the row, except that a
    // refund is final here (a late "verified" must not bring the perks back; staff can still correct it). One signed message counts once.
    [HttpPost("/v1/donations/webhook/{provider}")]
    [RequestSizeLimit(65536)]
    public async Task<IActionResult> Webhook(string provider)
    {
        var secret = cfg["Donations:WebhookSecret"];
        if (string.IsNullOrEmpty(secret)) return NotFound();
        if (!ProviderName().IsMatch(provider) || provider == "manual") return NotFound();
        string body;
        using (var reader = new StreamReader(Request.Body, Encoding.UTF8)) body = await reader.ReadToEndAsync();
        var ts = Request.Headers["X-Ryzon-Timestamp"].ToString();
        var sig = Request.Headers["X-Ryzon-Signature"].ToString();
        if (!long.TryParse(ts, out var unix) || Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - unix) > 300
            || !sig.StartsWith("sha256=") || !Signed(secret, ts + "." + body, sig[7..]))
            return Unauthorized(ApiErrorEnvelope.One(0, "Bad signature."));

        WebhookEvent? e;
        try { e = JsonSerializer.Deserialize<WebhookEvent>(body, new JsonSerializerOptions(JsonSerializerDefaults.Web)); }
        catch (JsonException) { e = null; }
        if (e is null || string.IsNullOrWhiteSpace(e.ExternalId)) return BadRequest(ApiErrorEnvelope.One(1, "externalId is required."));
        short status = e.Status switch { null or "verified" => Donors.Verified, "refunded" => Donors.Refunded, "disputed" => Donors.Disputed, _ => -1 };
        if (status < 0) return BadRequest(ApiErrorEnvelope.One(5, "Unknown status."));
        var externalId = e.ExternalId.Trim();

        await using var tx = await db.Database.BeginTransactionAsync();
        // Older ones fail the 5-minute check anyway. A copy sent at the same moment waits here for the first one's commit.
        await db.Database.ExecuteSqlAsync($"""DELETE FROM donation_webhook_messages WHERE "At" < now() - interval '1 day'""");
        if (await db.Database.ExecuteSqlInterpolatedAsync($"""INSERT INTO donation_webhook_messages ("Signature") VALUES ({sig[7..].ToUpperInvariant()}) ON CONFLICT DO NOTHING""") == 0)
            return Ok(new { ok = true, duplicate = true });
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({provider + ":" + externalId}))");
        var existing = (await db.Database.SqlQuery<long>($"""SELECT "UserId" AS "Value" FROM donations WHERE "Provider" = {provider} AND "ExternalId" = {externalId}""").ToListAsync()).Cast<long?>().FirstOrDefault();
        long uid;
        if (existing is { } known)
        {
            uid = known;
            await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE donations SET "Status" = {status} WHERE "Provider" = {provider} AND "ExternalId" = {externalId} AND "Status" <> {Donors.Refunded}""");
        }
        else
        {
            if (await FindUser(e.UserId, e.Username) is not { } found) return UnprocessableEntity(ApiErrorEnvelope.One(2, "Unknown user."));
            uid = found;
            string currency, note;
            try { (currency, _, _, note) = Validate(e.AmountCents, e.Currency, provider, externalId, e.Note); }
            catch (ApiException ex) { return BadRequest(ApiErrorEnvelope.One(ex.Code, ex.Message)); }
            var id = await Insert(uid, e.AmountCents, currency, provider, externalId, note, null);
            if (id is not null && status != Donors.Verified)
                await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE donations SET "Status" = {status} WHERE "Id" = {id}""");
        }
        await tx.CommitAsync();
        Donors.Forget(uid);
        return Ok(new { ok = true, duplicate = existing is not null });
    }

    record WebhookEvent(string? ExternalId, long? UserId, string? Username, long AmountCents, string? Currency, string? Status, string? Note);

    static bool Signed(string secret, string payload, string hex)
    {
        var want = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(payload));
        try { return CryptographicOperations.FixedTimeEquals(want, Convert.FromHexString(hex)); }
        catch (FormatException) { return false; }
    }

    static (string Currency, string Provider, string? ExternalId, string Note) Validate(long amountCents, string? currency, string provider, string? externalId, string? note)
    {
        if (amountCents is <= 0 or > 10_000_000) throw ApiException.BadRequest(1, "Amount must be between 1 cent and $100,000.");
        var cur = string.IsNullOrWhiteSpace(currency) ? "USD" : currency.Trim().ToUpperInvariant();
        if (!Regex.IsMatch(cur, "^[A-Z]{3}$")) throw ApiException.BadRequest(2, "Currency must be a 3-letter code.");
        provider = provider.Trim().ToLowerInvariant();
        if (!ProviderName().IsMatch(provider)) throw ApiException.BadRequest(7, "Provider must be 1-32 characters: a-z, 0-9, _ or -.");
        var ext = string.IsNullOrWhiteSpace(externalId) ? null : externalId.Trim();
        if (ext?.Length > 200) throw ApiException.BadRequest(8, "External ID is too long.");
        var n = (note ?? "").Trim();
        if (n.Length > 500) throw ApiException.BadRequest(6, "Note is too long.");
        return (cur, provider, ext, n);
    }

    // Null when (Provider, ExternalId) already exists.
    async Task<long?> Insert(long uid, long cents, string currency, string provider, string? externalId, string note, long? by) =>
        (await db.Database.SqlQuery<long>($"""
            INSERT INTO donations ("UserId", "AmountCents", "Currency", "Provider", "ExternalId", "Note", "RecordedBy")
            VALUES ({uid}, {cents}, {currency}, {provider}, {externalId}, {note}, {by})
            ON CONFLICT DO NOTHING RETURNING "Id" AS "Value"
            """).ToListAsync()).Cast<long?>().FirstOrDefault();

    async Task<long?> FindUser(long? id, string? username)
    {
        if (id is > 0) return await db.Users.AsNoTracking().Where(u => u.Id == id).Select(u => (long?)u.Id).FirstOrDefaultAsync();
        if (string.IsNullOrWhiteSpace(username)) return null;
        var lower = username.Trim().ToLowerInvariant();
        return await db.Users.AsNoTracking().Where(u => u.Username.ToLower() == lower).Select(u => (long?)u.Id).FirstOrDefaultAsync();
    }
}
