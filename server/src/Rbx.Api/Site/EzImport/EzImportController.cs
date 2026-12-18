using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site.EzImport;

// Admin › EZ Imports: resolve Roblox links into previews, queue imports for EzImportWorker, watch and retry them.
[ApiController]
public class EzImportController(AppDb db, IHttpClientFactory http, IConfiguration cfg) : ControllerBase
{
    const string Role = "marketplace";
    const int MaxBatch = 500;

    public record ResolveRequest(string? Url);

    [HttpPost("/__admin/api/ez-import/resolve")]
    public async Task<object> Resolve([FromBody] ResolveRequest body)
    {
        await StaffGate.RequireAsync(HttpContext, db, Role);
        // Only the id is taken from the text; requests go to fixed Roblox API hosts, never to the given URL.
        var target = EzImports.Parse(body.Url) ?? throw ApiException.BadRequest(1, "That isn't a Roblox catalog or bundle link (roblox.com/catalog/<id>, roblox.com/bundles/<id>) or an asset id.");
        Preview p;
        try { p = (await EzImports.FetchAsync(http, target.Kind, target.Id)).Preview; }
        catch (ImportError e) { throw ApiException.BadRequest(e.Transient ? 3 : 2, e.Transient ? "Roblox is rate limiting or unavailable; try again shortly. " + e.Message : e.Message); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { throw ApiException.BadRequest(3, "Could not reach Roblox. Try again in a moment."); }
        var thumbnail = await EzImports.ThumbnailAsync(http, target.Kind, target.Id);
        var existing = target.Kind == "asset"
            ? await db.CatalogItems.AsNoTracking().Where(i => i.SourceAssetId == target.Id && i.ItemType == ItemType.Asset).OrderBy(i => i.Id).Select(i => (long?)i.Id).FirstOrDefaultAsync()
            : null;
        var job = (await db.Database.SqlQuery<EzImports.JobRow>($"""SELECT * FROM ez_import_jobs WHERE "Kind" = {target.Kind} AND "SourceId" = {target.Id}""").ToListAsync()).FirstOrDefault();
        return new
        {
            p.Kind, p.Id, p.Name, p.Description, p.AssetTypeId, p.TypeName, p.Supported, p.Unsupported, p.OriginalPrice, p.Limited, p.TotalQuantity, p.Remaining, p.OnSale,
            creator = new { id = p.CreatorId, name = p.CreatorName, type = p.CreatorType }, thumbnail,
            imported = (existing ?? job?.CatalogItemId) is { } itemId ? new { itemId } : null,
            job = job is null ? null : new { job.Id, job.Status, job.Error },
        };
    }

    public record JobItem(string? Url, long? Id, string? Kind, Overrides? Overrides);
    public record Defaults(string? SaleMode, long? Price);
    public record JobsRequest(List<JobItem>? Items, Defaults? Defaults);

    static void Check(Overrides? o, string what, bool bundle)
    {
        if (o is null) return;
        if (o.Name is { } n && n.Trim().Length is < 1 or > 50) throw ApiException.BadRequest(4, $"{what}: names are 1-50 characters.");
        if (o.Description is { Length: > 1000 }) throw ApiException.BadRequest(4, $"{what}: descriptions are up to 1000 characters.");
        if (o.Price is < 0 or > 1_000_000_000) throw ApiException.BadRequest(4, $"{what}: price must be 0 to 1,000,000,000.");
        if (o.Limited is not (null or "none" or "limited" or "limitedu")) throw ApiException.BadRequest(4, $"{what}: limited is none, limited or limitedu.");
        if (o.Quantity is < 1 or > 1_000_000) throw ApiException.BadRequest(4, $"{what}: quantity must be 1 to 1,000,000.");
        if (o.Quantity is not null && o.Price is null && o.ForSale != false) throw ApiException.BadRequest(4, $"{what}: set a price to release it, or choose Off sale.");
        if (bundle && (o.Quantity is not null || o.Limited is "limited" or "limitedu")) throw ApiException.BadRequest(4, $"{what}: bundles can't be imported as limiteds.");
        if (o.Limited == "none" && o.Quantity is not null) throw ApiException.BadRequest(4, $"{what}: only limiteds have a quantity.");
    }

    [HttpPost("/__admin/api/ez-import/jobs")]
    public async Task<object> Enqueue([FromBody] JobsRequest body)
    {
        var me = await StaffGate.RequireAsync(HttpContext, db, Role);
        var items = body.Items ?? [];
        if (items.Count is 0 or > MaxBatch) throw ApiException.BadRequest(5, $"Send 1-{MaxBatch} items.");
        var mode = body.Defaults?.SaleMode ?? "offsale";
        if (mode is not ("offsale" or "original" or "price" or "all")) throw ApiException.BadRequest(6, "Sale mode is offsale, original, price or all.");
        if (mode is "price" or "all" && body.Defaults?.Price is not (>= 0 and <= 1_000_000_000)) throw ApiException.BadRequest(6, "Choose a default price (0 to 1,000,000,000).");
        var official = EzImports.OfficialUserId(cfg);
        if (!await db.Users.AnyAsync(u => u.Id == official)) throw ApiException.BadRequest(7, $"The official account (Ryzon:OfficialUserId = {official}) doesn't exist.");

        var results = new List<object>(); var skipped = 0;
        foreach (var (it, n) in items.Select((x, i) => (x, i + 1)))
        {
            var target = it.Id is > 0 ? (it.Kind == "bundle" ? "bundle" : "asset", it.Id.Value) : EzImports.Parse(it.Url);
            if (target is not { } t) { skipped++; results.Add(new { line = n, url = it.Url, status = "rejected", error = "Not a Roblox catalog or bundle link." }); continue; }
            Check(it.Overrides, $"Item {n}", t.Kind == "bundle");
            var ov = it.Overrides is { } o ? o with { Name = o.Name?.Trim() } : null;
            if (t.Kind == "asset" && await db.CatalogItems.AsNoTracking().Where(i => i.SourceAssetId == t.Id && i.ItemType == ItemType.Asset).Select(i => (long?)i.Id).FirstOrDefaultAsync() is { } have)
            { skipped++; results.Add(new { line = n, kind = t.Kind, id = t.Id, status = "duplicate", error = $"Already on the site as item {have}.", itemId = have }); continue; }
            var options = System.Text.Json.JsonSerializer.Serialize(new JobOptions(ov, mode, body.Defaults?.Price), EzImports.Json);
            // The unique (Kind, SourceId) index makes enqueueing idempotent: a second request for the same item adds nothing,
            // except that a failed import is queued again with the new choices.
            var made = await db.Database.SqlQuery<long>($"""
                INSERT INTO ez_import_jobs ("Kind", "SourceId", "Name", "Options", "CreatedBy") VALUES ({t.Kind}, {t.Id}, {ov?.Name ?? ""}, {options}, {me.Id})
                ON CONFLICT ("Kind", "SourceId") DO UPDATE SET "Name" = EXCLUDED."Name", "Options" = EXCLUDED."Options", "CreatedBy" = EXCLUDED."CreatedBy",
                    "Status" = 'queued', "Attempts" = 0, "Error" = '', "NextAttemptAt" = now(), "UpdatedAt" = now() WHERE ez_import_jobs."Status" = 'failed'
                RETURNING "Id" AS "Value"
                """).ToListAsync();
            if (made.Count == 0)
            {
                skipped++;
                var job = (await db.Database.SqlQuery<EzImports.JobRow>($"""SELECT * FROM ez_import_jobs WHERE "Kind" = {t.Kind} AND "SourceId" = {t.Id}""").ToListAsync()).First();
                results.Add(new { line = n, kind = t.Kind, id = t.Id, status = "duplicate", error = $"Already {(job.Status == "done" ? "imported" : job.Status)} (job {job.Id}).", jobId = job.Id, itemId = job.CatalogItemId });
                continue;
            }
            results.Add(new { line = n, kind = t.Kind, id = t.Id, status = "queued", jobId = made[0] });
        }
        var queued = results.Count - skipped;
        await StaffGate.AuditAsync(db, me.Id, "ez-import-queue", "User", official, $"{queued} of {items.Count} item(s) queued, sale mode {mode}" + (mode is "price" or "all" ? $" {body.Defaults?.Price} R$" : ""));
        return new { queued, results };
    }

    [HttpGet("/__admin/api/ez-import/jobs")]
    public async Task<object> Jobs([FromQuery] string? status, [FromQuery] int limit = 200)
    {
        await StaffGate.RequireAsync(HttpContext, db, Role);
        limit = Math.Clamp(limit, 1, 1000);
        var rows = await (string.IsNullOrEmpty(status)
            ? db.Database.SqlQuery<EzImports.JobRow>($"""SELECT * FROM ez_import_jobs ORDER BY "Id" DESC LIMIT {limit}""")
            : db.Database.SqlQuery<EzImports.JobRow>($"""SELECT * FROM ez_import_jobs WHERE "Status" = {status} ORDER BY "Id" DESC LIMIT {limit}""")).ToListAsync();
        var counts = await db.Database.SqlQuery<StatusCount>($"""SELECT "Status", count(*)::int AS "Count" FROM ez_import_jobs GROUP BY "Status" """).ToListAsync();
        return new
        {
            counts = counts.ToDictionary(c => c.Status, c => c.Count),
            data = rows.Select(j => new { j.Id, j.Kind, j.SourceId, j.Name, j.Status, j.Error, j.Note, j.Attempts, j.NextAttemptAt, j.CatalogItemId, j.CreatedBy, j.CreatedAt, j.UpdatedAt }),
        };
    }

    public class StatusCount { public string Status { get; set; } = ""; public int Count { get; set; } }

    [HttpPost("/__admin/api/ez-import/jobs/{id:long}/retry")]
    public async Task<object> Retry(long id)
    {
        var me = await StaffGate.RequireAsync(HttpContext, db, Role);
        var n = await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE ez_import_jobs SET "Status" = 'queued', "Attempts" = 0, "Error" = '', "NextAttemptAt" = now(), "UpdatedAt" = now() WHERE "Id" = {id} AND "Status" = 'failed'
            """);
        if (n == 0) throw ApiException.BadRequest(8, "Only failed jobs can be retried.");
        await StaffGate.AuditAsync(db, me.Id, "ez-import-retry", "EzImportJob", id, "");
        return new { ok = true };
    }
}
