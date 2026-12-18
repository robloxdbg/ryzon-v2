using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Site;

// Every write to an item's stock or sale state happens in a transaction holding this per-item lock, the same one a
// purchase holds, so a buyer never sees half an admin edit and two copies never get the same serial.
// Stock rule: every serialized copy handed out (purchase, creator self-purchase, admin grant) takes one unit of
// RemainingQuantity; the unit that brings it to 0 also takes the item off sale in the same statement.
public static class Stock
{
    // Backfill (idempotent): items that sold out before the sold-out-goes-off-sale rule still carry IsForSale.
    public const string Schema = """UPDATE catalog_items SET "IsForSale" = false WHERE "RemainingQuantity" = 0 AND "IsForSale";""";

    public static Task LockAsync(AppDb db, long itemId) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(724996232, {(int)(itemId % int.MaxValue)})");

    // Caller holds LockAsync. Returns the new copy's serial, or null when sold out. A null after the decrement (serials
    // exhausted) means the caller MUST throw so its transaction rolls the decrement back.
    public static async Task<int?> TakeAsync(AppDb db, long itemId)
    {
        var total = await db.Database.SqlQuery<int>($@"UPDATE catalog_items SET ""RemainingQuantity"" = ""RemainingQuantity"" - 1,
            ""IsForSale"" = ""IsForSale"" AND ""RemainingQuantity"" > 1
            WHERE ""Id"" = {itemId} AND ""RemainingQuantity"" > 0 RETURNING COALESCE(""TotalQuantity"", 2147483647) AS ""Value""").ToListAsync();
        if (total.Count == 0) return null;
        var serial = (await db.UserAssets.Where(a => a.CatalogItemId == itemId && a.SerialNumber != null).MaxAsync(a => (int?)a.SerialNumber) ?? 0) + 1;
        return serial > total[0] ? null : serial;
    }

    // Item pictures for admin lists: one 4 s render budget for the whole batch; a missing picture is null, never an error.
    // The admin host rewrites every path to /__admin, so site-relative pictures point at the main site's host.
    public static async Task<Dictionary<long, string?>> PicturesAsync(AvatarRender render, Microsoft.AspNetCore.Http.HttpRequest req, IEnumerable<CatalogItem> items)
    {
        AvatarRender.Start(TimeSpan.FromSeconds(4));
        var host = req.Host.Value ?? "";
        if (host.StartsWith("admin.", StringComparison.OrdinalIgnoreCase)) host = host[6..];
        var pics = await Task.WhenAll(items.DistinctBy(i => i.Id).Select(async i =>
        {
            string? url = null;
            try { url = await render.Item2dUrl(i, 150); } catch { }
            return (i.Id, Url: url is not null && url.StartsWith('/') && !url.StartsWith("//") ? "//" + host + url : url);
        }));
        return pics.ToDictionary(x => x.Id, x => x.Url);
    }

    // Sold out is never on sale (CatalogController.OnSaleNow already refuses to sell it; this keeps the flag honest).
    public static void Settle(CatalogItem i) { if (i.RemainingQuantity == 0) i.IsForSale = false; }
}
