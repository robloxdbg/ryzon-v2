using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// Per-item purchase options for limiteds: no serial numbers, and/or no one-copy-per-person limit.
// Multi-buy only applies to collectible copies (the user_assets unique index exempts them); normal items stay one per person.
public static class ItemFlags
{
    public const string Schema = """
        CREATE TABLE IF NOT EXISTS item_flags (
            "CatalogItemId" bigint PRIMARY KEY REFERENCES catalog_items ("Id") ON DELETE CASCADE,
            "NoSerials" boolean NOT NULL DEFAULT false,
            "MultiBuy" boolean NOT NULL DEFAULT false,
            "UpdatedAt" timestamp with time zone NOT NULL DEFAULT now());
        """;

    public record Flags(bool NoSerials, bool MultiBuy);

    // Item ids with multi-buy on, for the catalog details (sync, hot path). Loaded at startup, updated on every save.
    static volatile HashSet<long> multi = [];
    public static bool IsMulti(long itemId) => multi.Contains(itemId);
    public static void Load(AppDb db) =>
        multi = db.Database.SqlQueryRaw<long>("""SELECT "CatalogItemId" AS "Value" FROM item_flags WHERE "MultiBuy" """).ToHashSet();

    public static async Task<Flags> GetAsync(AppDb db, long itemId) =>
        (await db.Database.SqlQuery<Flags>($"""SELECT "NoSerials", "MultiBuy" FROM item_flags WHERE "CatalogItemId" = {itemId}""").ToListAsync())
        .FirstOrDefault() ?? new(false, false);
}

[ApiController]
public class ItemFlagsController(AppDb db, AvatarRender render) : ControllerBase
{
    public record Body(bool NoSerials, bool MultiBuy);

    [HttpGet("/__admin/api/item-flags/{id:long}")]
    public async Task<object> Get(long id)
    {
        await StaffGate.RequireAsync(HttpContext, db, "marketplace");
        var item = await db.CatalogItems.AsNoTracking().Where(i => i.Id == id)
            .FirstOrDefaultAsync() ?? throw ApiException.NotFound("Unknown item id.");
        var f = await ItemFlags.GetAsync(db, id);
        var thumbnail = (await Stock.PicturesAsync(render, Request, [item]))[id];
        return new { item.Id, item.Name, limited = item.Limited != LimitedKind.None || item.TotalQuantity is not null, item.TotalQuantity, item.RemainingQuantity, noSerials = f.NoSerials, multiBuy = f.MultiBuy, thumbnail };
    }

    [HttpPost("/__admin/api/item-flags/{id:long}")]
    public async Task<object> Set(long id, Body b)
    {
        var me = await StaffGate.RequireAsync(HttpContext, db, "marketplace");
        if (!await db.CatalogItems.AnyAsync(i => i.Id == id)) throw ApiException.NotFound("Unknown item id.");
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO item_flags ("CatalogItemId", "NoSerials", "MultiBuy", "UpdatedAt") VALUES ({id}, {b.NoSerials}, {b.MultiBuy}, now())
            ON CONFLICT ("CatalogItemId") DO UPDATE SET "NoSerials" = EXCLUDED."NoSerials", "MultiBuy" = EXCLUDED."MultiBuy", "UpdatedAt" = now()
            """);
        ItemFlags.Load(db);
        await StaffGate.AuditAsync(db, me.Id, "item-flags", "CatalogItem", id, $"serials {(b.NoSerials ? "off" : "on")}, {(b.MultiBuy ? "unlimited per person" : "one per person")}");
        return new { ok = true };
    }
}
