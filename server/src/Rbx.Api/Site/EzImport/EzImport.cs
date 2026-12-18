using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Catalog;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site.EzImport;

// What Roblox says about an asset or bundle, as the preview shows it. Null = Roblox didn't expose it ("unknown").
public record Preview(string Kind, long Id, string? Name, string? Description, int? AssetTypeId, string? TypeName, bool Supported, string? Unsupported,
    long? OriginalPrice, string Limited, long? TotalQuantity, long? Remaining, bool? OnSale, long? CreatorId, string? CreatorName, string? CreatorType);

// Limited: none, limited or limitedu (null = as on Roblox). Quantity releases a limited with that stock.
public record Overrides(string? Name, string? Description, long? Price, bool? ForSale, string? Limited = null, int? Quantity = null);

// Saved per job: the admin's overrides plus the defaults chosen for the batch.
public record JobOptions(Overrides? Overrides, string SaleMode, long? DefaultPrice);

public static partial class EzImports
{
    public const string Schema = """
        CREATE TABLE IF NOT EXISTS ez_import_jobs (
            "Id" bigserial PRIMARY KEY,
            "Kind" text NOT NULL,
            "SourceId" bigint NOT NULL,
            "Name" text NOT NULL DEFAULT '',
            "Status" text NOT NULL DEFAULT 'queued',
            "Error" text NOT NULL DEFAULT '',
            "Note" text NOT NULL DEFAULT '',
            "Attempts" integer NOT NULL DEFAULT 0,
            "NextAttemptAt" timestamp with time zone NOT NULL DEFAULT now(),
            "CatalogItemId" bigint NULL REFERENCES catalog_items ("Id") ON DELETE SET NULL,
            "Options" text NOT NULL DEFAULT '{}',
            "CreatedBy" bigint NOT NULL REFERENCES users ("Id"),
            "CreatedAt" timestamp with time zone NOT NULL DEFAULT now(),
            "UpdatedAt" timestamp with time zone NOT NULL DEFAULT now(),
            CONSTRAINT ck_ez_import_kind CHECK ("Kind" IN ('asset', 'bundle')),
            CONSTRAINT ck_ez_import_status CHECK ("Status" IN ('queued', 'running', 'done', 'failed'))
        );
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_ez_import_jobs_Kind_SourceId" ON ez_import_jobs ("Kind", "SourceId");
        CREATE INDEX IF NOT EXISTS "IX_ez_import_jobs_queue" ON ez_import_jobs ("NextAttemptAt") WHERE "Status" = 'queued';
        """;

    public const int MaxAttempts = 5;

    public static long OfficialUserId(IConfiguration cfg) => cfg.GetValue<long>("Ryzon:OfficialUserId", 1);

    [GeneratedRegex(@"^\s*(?:https?://)?(?:(?:www|web)\.)?roblox\.com/(?:[a-z]{2}(?:[-_][a-z]{2})?/)?(catalog|library|bundles)/(\d{1,19})(?:[/?#].*)?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex UrlPattern();

    // ("asset"|"bundle", id), or null for anything that isn't a Roblox catalog/bundle link or a bare asset id.
    public static (string Kind, long Id)? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (long.TryParse(text.Trim(), out var raw)) return raw > 0 ? ("asset", raw) : null;
        var m = UrlPattern().Match(text);
        if (!m.Success || !long.TryParse(m.Groups[2].Value, out var id) || id <= 0) return null;
        return (m.Groups[1].Value.Equals("bundles", StringComparison.OrdinalIgnoreCase) ? "bundle" : "asset", id);
    }

    static string? Str(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    static long? Num(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : null;
    static bool? Bool(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;
    static JsonElement Obj(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v : default;

    // economy.roblox.com/v2/assets/{id}/details
    public static Preview DescribeAsset(long id, JsonElement d)
    {
        var type = (int?)Num(d, "AssetTypeId");
        var collectible = Obj(d, "CollectiblesItemDetails");
        // Classic limiteds set IsLimited/IsLimitedUnique; new (serialized) limiteds only flag the collectible details.
        var limited = Bool(d, "IsLimitedUnique") == true || Bool(collectible, "IsLimited") == true ? "limitedu" : Bool(d, "IsLimited") == true ? "limited" : "none";
        string? unsupported = type is null ? "Roblox didn't say what type this asset is."
            : type == ProfileBackgrounds.AssetType ? "Profile backgrounds need their picture stored; use the Toolbox's Background Copy."
            : !RobloxImport.CopyableTypes.Contains(type.Value) ? $"{Taxonomy.AssetTypes.GetValueOrDefault(type.Value, "Asset type " + type)} isn't an avatar item EZ Imports supports." : null;
        var creator = Obj(d, "Creator");
        bool? onSale = Bool(d, "IsForSale") is { } s ? s || Bool(collectible, "IsForSale") == true : null;
        return new Preview("asset", id, Str(d, "Name"), Str(d, "Description"), type, type is { } t ? Taxonomy.AssetTypes.GetValueOrDefault(t) : null, unsupported is null, unsupported,
            Num(d, "PriceInRobux"), limited, limited == "none" ? null : Num(collectible, "TotalQuantity"), limited == "none" ? null : Num(d, "Remaining"),
            onSale, Num(creator, "Id"), Str(creator, "Name"), Str(creator, "CreatorType"));
    }

    // catalog.roblox.com/v1/bundles/{id}/details
    public static Preview DescribeBundle(long id, JsonElement d)
    {
        var product = Obj(d, "product"); var collectible = Obj(d, "collectibleItemDetail"); var creator = Obj(d, "creator");
        var total = Num(collectible, "totalQuantity");
        var typeName = Str(d, "bundleType");
        var known = typeName is not null && RobloxImport.BundleTypes.ContainsKey(typeName);
        return new Preview("bundle", id, Str(d, "name"), Str(d, "description"), null, typeName is null ? null : "Bundle: " + typeName, known,
            known ? null : $"Bundle type {typeName ?? "unknown"} isn't supported.",
            Num(product, "priceInRobux") ?? Num(collectible, "price"), total > 0 ? "limited" : "none", total > 0 ? total : null, total > 0 ? Num(collectible, "unitsAvailable") : null,
            Bool(product, "isForSale") ?? (Str(collectible, "saleStatus") is { } st ? st == "OnSale" : null), Num(creator, "id"), Str(creator, "name"), Str(creator, "type"));
    }

    public static async Task<(Preview Preview, JsonElement Details)> FetchAsync(IHttpClientFactory http, string kind, long id)
    {
        try
        {
            if (kind == "bundle")
            {
                var b = await RobloxImport.JsonAsync(http, $"https://catalog.roblox.com/v1/bundles/{id}/details");
                return (DescribeBundle(id, b), b);
            }
            var d = await RobloxImport.AssetDetailsAsync(http, id);
            return (DescribeAsset(id, d), d);
        }
        catch (ImportError e) when (!e.Transient) { throw new ImportError($"Roblox has no {kind} {id}, or it isn't available ({e.Message})"); }
    }

    public static async Task<string?> ThumbnailAsync(IHttpClientFactory http, string kind, long id)
    {
        try
        {
            var r = await RobloxImport.JsonAsync(http, kind == "bundle"
                ? $"https://thumbnails.roblox.com/v1/bundles/thumbnails?bundleIds={id}&size=420x420&format=Png"
                : $"https://thumbnails.roblox.com/v1/assets?assetIds={id}&size=420x420&format=Png");
            var first = r.GetProperty("data").EnumerateArray().FirstOrDefault();
            return Str(first, "state") == "Completed" ? Str(first, "imageUrl") : null;
        }
        catch (Exception e) when (e is ImportError or HttpRequestException or TaskCanceledException or KeyNotFoundException or InvalidOperationException) { return null; }
    }

    // The sale settings an import gets (BRIEF §10): limiteds start at stock 0 off sale (released later through the Restock API) unless
    // the admin gives a quantity; a price typed for one item puts it on sale; otherwise items off sale on Roblox stay off sale unless
    // the batch says "all", and on-sale items follow the batch default (off sale unless chosen).
    public static (bool ForSale, long? Price, int? Stock, string Note) Sale(Preview p, JobOptions o)
    {
        var ov = o.Overrides;
        if (p.Kind == "asset" && LimitedOf(p, ov) != "none")
        {
            if (ov?.Quantity is { } quantity)
            {
                if (ov.ForSale == false) return (false, null, quantity, $"limited: stock {quantity}, off sale (chosen)");
                var release = ov.Price ?? throw new ImportError("Set a price to release this limited.");
                return (true, release, quantity, $"limited: released with stock {quantity} at {release} R$");
            }
            return (false, null, 0, "limited: stock 0, off sale until released with a price and quantity in Stock");
        }
        var kindNote = p.Limited != "none" ? "limited on Roblox, imported as a regular bundle; " : "";
        if ((ov?.ForSale ?? (ov?.Price is null ? null : true)) is { } explicitSale)
        {
            if (!explicitSale) return (false, null, null, kindNote + "off sale (chosen)");
            var price = ov!.Price ?? p.OriginalPrice ?? throw new ImportError("Set a price to put this item on sale; Roblox doesn't list one.");
            return (true, price, null, kindNote + $"on sale at {price} R$ (chosen)");
        }
        if (o.SaleMode == "all" && o.DefaultPrice is { } every) return (true, every, null, kindNote + $"on sale at {every} R$ (batch price)");
        if (p.OnSale != true) return (false, null, null, kindNote + (p.OnSale == false ? "off sale on Roblox, imported off sale" : "Roblox sale status unknown, imported off sale"));
        var on = o.SaleMode switch { "original" => ov?.Price ?? p.OriginalPrice, "price" => ov?.Price ?? o.DefaultPrice, _ => null };
        return on is { } sp ? (true, sp, null, kindNote + $"on sale on Roblox for {p.OriginalPrice?.ToString() ?? "unknown"} R$, imported on sale at {sp} R$")
            : (false, null, null, kindNote + $"on sale on Roblox for {p.OriginalPrice?.ToString() ?? "unknown"} R$, imported off sale");
    }

    public static string LimitedOf(Preview p, Overrides? ov) => ov?.Limited ?? p.Limited;

    public class JobRow
    {
        public long Id { get; set; } public string Kind { get; set; } = ""; public long SourceId { get; set; } public string Name { get; set; } = "";
        public string Status { get; set; } = ""; public string Error { get; set; } = ""; public string Note { get; set; } = ""; public int Attempts { get; set; }
        public DateTime NextAttemptAt { get; set; } public long? CatalogItemId { get; set; } public string Options { get; set; } = "{}";
        public long CreatedBy { get; set; } public DateTime CreatedAt { get; set; } public DateTime UpdatedAt { get; set; }
    }

    // Inside the item's transaction: the update locks the job row, so a second run of one job waits, finds it done and takes its item back.
    static async Task MarkDone(AppDb db, long jobId, long itemId, string name, string note)
    {
        if (await db.Database.ExecuteSqlInterpolatedAsync(
            $"""UPDATE ez_import_jobs SET "Status" = 'done', "CatalogItemId" = {itemId}, "Name" = {name}, "Note" = {note}, "Error" = '', "UpdatedAt" = now() WHERE "Id" = {jobId} AND "Status" <> 'done'""") == 0)
            throw new ImportError("This job was already imported.");
    }

    // One job, start to finish. Item creation and marking the job done commit together, so a crash can't create a second item.
    public static async Task RunAsync(AppDb db, IHttpClientFactory http, IConfiguration cfg, ILogger log, JobRow job)
    {
        var official = OfficialUserId(cfg);
        if (!await db.Users.AnyAsync(u => u.Id == official)) throw new ImportError($"The official account (Ryzon:OfficialUserId = {official}) doesn't exist.");
        var options = JsonSerializer.Deserialize<JobOptions>(job.Options, Json) ?? new JobOptions(null, "offsale", null);
        if (job.Kind == "asset" && await db.CatalogItems.AsNoTracking().Where(i => i.SourceAssetId == job.SourceId && i.ItemType == ItemType.Asset)
                .Select(i => new { i.Id, i.Name }).FirstOrDefaultAsync() is { } already)
        {
            await MarkDone(db, job.Id, already.Id, already.Name, "already on the site; no new item created");
            return;
        }
        var (p, d) = await FetchAsync(http, job.Kind, job.SourceId);
        if (!p.Supported) throw new ImportError(p.Unsupported ?? "Unsupported item.");
        var (forSale, price, stock, note) = Sale(p, options);
        var ov = options.Overrides;
        if (job.Kind == "bundle")
        {
            await RobloxImport.ImportBundleAsync(db, http, log, job.SourceId, ov?.Name, forSale ? price : null, official, official, d, async b =>
            {
                if (ov?.Description is { } desc) { b.Description = desc; await db.SaveChangesAsync(); }
                await MarkDone(db, job.Id, b.Id, b.Name, note);
            });
            return;
        }
        var item = RobloxImport.NewAsset(d, job.SourceId, ov?.Name, ov?.Description, null, "none", null, official);
        item.Limited = LimitedOf(p, ov) switch { "limited" => LimitedKind.Limited, "limitedu" => LimitedKind.LimitedUnique, _ => LimitedKind.None };
        item.IsForSale = forSale; item.PriceRobux = forSale ? price : null;
        item.TotalQuantity = item.RemainingQuantity = stock;
        if (item.Limited != LimitedKind.None) item.RecentAveragePrice = item.PriceRobux ?? 0;
        item.CreatedAt = item.UpdatedAt = DateTime.UtcNow; // new on the site (and first in the creator dashboard), whatever Roblox's date
        await using var tx = await db.Database.BeginTransactionAsync();
        // Serializes imports of one Roblox asset (the Toolbox's asset-copy doesn't take this lock; it has its own duplicate check).
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext('ez-import-asset'), hashtext({job.SourceId.ToString()}))");
        if (await db.CatalogItems.AsNoTracking().Where(i => i.SourceAssetId == job.SourceId && i.ItemType == ItemType.Asset)
                .Select(i => new { i.Id, i.Name }).FirstOrDefaultAsync() is { } raced)
        {
            await MarkDone(db, job.Id, raced.Id, raced.Name, "already on the site; no new item created");
            await tx.CommitAsync();
            return;
        }
        db.CatalogItems.Add(item); await db.SaveChangesAsync();
        await CreatorOwnership.GrantCreatorCopiesAsync(db, [item]);
        await MarkDone(db, job.Id, item.Id, item.Name, note);
        await tx.CommitAsync();
    }

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
}

// Works the ez_import_jobs queue one job at a time (Roblox calls are throttled in RobloxImport). Survives restarts: jobs left
// 'running' by a stopped process go back to the queue, and finished work is never redone (see EzImports.RunAsync).
public class EzImportWorker(IServiceScopeFactory scopes, IHttpClientFactory http, IConfiguration cfg, ILogger<EzImportWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromSeconds(10), ct); // after StartupSchema has created the table
        using (var scope = scopes.CreateScope())
            await scope.ServiceProvider.GetRequiredService<AppDb>().Database.ExecuteSqlRawAsync("""UPDATE ez_import_jobs SET "Status" = 'queued', "UpdatedAt" = now() WHERE "Status" = 'running'""", ct);
        // Several jobs at once (SKIP LOCKED hands each its own job); Roblox calls stay spaced by RobloxImport's shared throttle.
        await Task.WhenAll(Enumerable.Range(0, Math.Clamp(cfg.GetValue("EzImport:Workers", 4), 1, 10)).Select(_ => Loop(ct)));
    }

    async Task Loop(CancellationToken ct)
    {
        var recovered = true;
        while (!ct.IsCancellationRequested)
        {
            var worked = false;
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDb>();
                if (!recovered)
                {
                    await db.Database.ExecuteSqlRawAsync("""UPDATE ez_import_jobs SET "Status" = 'queued', "UpdatedAt" = now() WHERE "Status" = 'running'""", ct);
                    recovered = true;
                }
                var job = (await db.Database.SqlQuery<EzImports.JobRow>($"""
                    UPDATE ez_import_jobs SET "Status" = 'running', "Attempts" = "Attempts" + 1, "UpdatedAt" = now()
                    WHERE "Id" = (SELECT "Id" FROM ez_import_jobs WHERE "Status" = 'queued' AND "NextAttemptAt" <= now() ORDER BY "Id" LIMIT 1 FOR UPDATE SKIP LOCKED)
                    RETURNING *
                    """).ToListAsync(ct)).FirstOrDefault();
                if (job is not null)
                {
                    worked = true;
                    await Process(db, job);
                }
            }
            catch (Exception e) when (!ct.IsCancellationRequested) { log.LogWarning(e, "ez import queue"); }
            await Task.Delay(TimeSpan.FromSeconds(worked ? 1 : 3), ct);
        }
    }

    async Task Process(AppDb db, EzImports.JobRow job)
    {
        try
        {
            await EzImports.RunAsync(db, http, cfg, log, job);
            var done = (await db.Database.SqlQuery<EzImports.JobRow>($"""SELECT * FROM ez_import_jobs WHERE "Id" = {job.Id}""").ToListAsync()).Single();
            await StaffGate.AuditAsync(db, job.CreatedBy, "ez-import", "CatalogItem", done.CatalogItemId ?? 0,
                $"from Roblox {job.Kind} {job.SourceId} (job {job.Id}): {done.Note}");
        }
        catch (Exception e)
        {
            db.ChangeTracker.Clear();
            var transient = e is ImportError ie ? ie.Transient : true; // network errors, timeouts and unexpected failures are worth another try
            var final = !transient || job.Attempts >= EzImports.MaxAttempts;
            if (e is not ImportError) log.LogWarning(e, "ez import job {Id}", job.Id);
            var message = e is ImportError ? e.Message : "Unexpected error: " + e.Message;
            var delay = TimeSpan.FromSeconds(Math.Min(1800, 30 * Math.Pow(2, job.Attempts)));
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE ez_import_jobs SET "Status" = {(final ? "failed" : "queued")}, "Error" = {message[..Math.Min(message.Length, 1000)]},
                    "NextAttemptAt" = {DateTime.UtcNow + delay}, "UpdatedAt" = now() WHERE "Id" = {job.Id} AND "Status" = 'running'
                """);
        }
    }
}
