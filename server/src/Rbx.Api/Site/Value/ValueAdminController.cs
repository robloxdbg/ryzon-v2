using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site.Value;

// Staff value overrides (table value_overrides): a hand-set value, demand, trend, Projected flag and public note per
// limited. Economy and marketplace staff (and admins); every write is audited with the old and new row.
[ApiController]
public class ValueAdminController(AppDb db) : ControllerBase
{
    static readonly string[] Roles = ["economy", "marketplace"];

    internal sealed class Row
    {
        public long ItemId { get; set; } public string Name { get; set; } = ""; public long? Value { get; set; } public short? Demand { get; set; } public short? Trend { get; set; }
        public bool Projected { get; set; } public string Note { get; set; } = ""; public long? UpdatedBy { get; set; } public string? UpdatedByName { get; set; } public DateTime UpdatedAt { get; set; }
    }

    public record OverrideBody(long ItemId, long? Value, short? Demand, short? Trend, bool Projected, string? Note);

    Task<List<Row>> RowsAsync(long? itemId) => db.Database.SqlQuery<Row>($"""
        SELECT o."ItemId", i."Name", o."Value", o."Demand", o."Trend", o."Projected", o."Note", o."UpdatedBy", u."Username" AS "UpdatedByName", o."UpdatedAt"
        FROM value_overrides o JOIN catalog_items i ON i."Id" = o."ItemId" LEFT JOIN users u ON u."Id" = o."UpdatedBy"
        WHERE {itemId}::bigint IS NULL OR o."ItemId" = {itemId} ORDER BY o."UpdatedAt" DESC
        """).ToListAsync();

    [HttpGet("/__admin/api/value/overrides")]
    public async Task<object> List()
    {
        await StaffGate.RequireAsync(HttpContext, db, Roles);
        var s = ValueStore.Current;
        return new
        {
            data = (await RowsAsync(null)).Select(r => new
            {
                r.ItemId, r.Name, r.Value, r.Demand, r.Trend, r.Projected, r.Note, r.UpdatedBy, r.UpdatedByName, r.UpdatedAt,
                computed = s?.ById.GetValueOrDefault(r.ItemId) is { } i ? new { i.Rap, i.BestPrice, i.Sales30d, i.Copies } : null,
            }),
        };
    }

    // The item as Value currently shows it, to fill the form before an override is saved.
    [HttpGet("/__admin/api/value/items/{id:long}")]
    public async Task<object> Item(long id)
    {
        await StaffGate.RequireAsync(HttpContext, db, Roles);
        var i = ValueStore.Current?.ById.GetValueOrDefault(id) ?? throw ApiException.NotFound("Not a Ryzon limited (or Value hasn't computed it yet).");
        return new { i.ItemId, i.Name, i.Rap, i.Value, i.ValueSource, i.Demand, i.Trend, i.BestPrice, i.Copies, i.Sales30d, i.Projected, i.Note, overridden = (await RowsAsync(id)).FirstOrDefault() };
    }

    [HttpPost("/__admin/api/value/overrides")]
    public async Task<object> Set([FromBody] OverrideBody b)
    {
        var me = await StaffGate.RequireAsync(HttpContext, db, Roles);
        if (b.Value is < 0 or > 1_000_000_000_000) throw ApiException.BadRequest(1, "Value must be between 0 and 1,000,000,000,000.");
        if (b.Demand is < 0 or > 4) throw ApiException.BadRequest(2, "Demand must be 0 (Terrible) to 4 (Amazing).");
        if (b.Trend is < 0 or > 3) throw ApiException.BadRequest(3, "Trend must be 0 (Lowering) to 3 (Raising).");
        var note = (b.Note ?? "").Trim();
        if (note.Length > 500) throw ApiException.BadRequest(4, "The note can be at most 500 characters.");
        if (!await db.CatalogItems.AnyAsync(i => i.Id == b.ItemId && (i.Limited != LimitedKind.None || i.TotalQuantity != null)))
            throw ApiException.BadRequest(5, "That item is not a limited.");
        if (b.Value is null && b.Demand is null && b.Trend is null && !b.Projected && note.Length == 0)
            throw ApiException.BadRequest(6, "Nothing to override; remove the override instead.");

        await using var tx = await db.Database.BeginTransactionAsync();
        var before = (await db.Database.SqlQuery<Row>($"""
            SELECT o."ItemId", '' AS "Name", o."Value", o."Demand", o."Trend", o."Projected", o."Note", o."UpdatedBy", NULL::text AS "UpdatedByName", o."UpdatedAt"
            FROM value_overrides o WHERE o."ItemId" = {b.ItemId} FOR UPDATE
            """).ToListAsync()).FirstOrDefault();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO value_overrides ("ItemId", "Value", "Demand", "Trend", "Projected", "Note", "UpdatedBy", "UpdatedAt")
            VALUES ({b.ItemId}, {b.Value}, {b.Demand}, {b.Trend}, {b.Projected}, {note}, {me.Id}, now())
            ON CONFLICT ("ItemId") DO UPDATE SET "Value" = EXCLUDED."Value", "Demand" = EXCLUDED."Demand", "Trend" = EXCLUDED."Trend",
                "Projected" = EXCLUDED."Projected", "Note" = EXCLUDED."Note", "UpdatedBy" = EXCLUDED."UpdatedBy", "UpdatedAt" = now()
            """);
        await StaffGate.AuditAsync(db, me.Id, "value-override-set", "CatalogItem", b.ItemId, JsonSerializer.Serialize(new
        {
            before = before is null ? null : new { before.Value, before.Demand, before.Trend, before.Projected, before.Note },
            after = new { b.Value, b.Demand, b.Trend, b.Projected, Note = note },
        }));
        await tx.CommitAsync();
        ValueWorker.Poke();
        return new { ok = true };
    }

    [HttpPost("/__admin/api/value/overrides/{itemId:long}/delete")]
    public async Task<object> Delete(long itemId)
    {
        var me = await StaffGate.RequireAsync(HttpContext, db, Roles);
        await using var tx = await db.Database.BeginTransactionAsync();
        var removed = await db.Database.SqlQuery<Row>($"""
            DELETE FROM value_overrides o WHERE o."ItemId" = {itemId}
            RETURNING o."ItemId", '' AS "Name", o."Value", o."Demand", o."Trend", o."Projected", o."Note", o."UpdatedBy", NULL::text AS "UpdatedByName", o."UpdatedAt"
            """).ToListAsync();
        if (removed.Count == 0) throw ApiException.NotFound("This item has no override.");
        var r = removed[0];
        await StaffGate.AuditAsync(db, me.Id, "value-override-clear", "CatalogItem", itemId, JsonSerializer.Serialize(new { before = new { r.Value, r.Demand, r.Trend, r.Projected, r.Note } }));
        await tx.CommitAsync();
        ValueWorker.Poke();
        return new { ok = true };
    }
}
