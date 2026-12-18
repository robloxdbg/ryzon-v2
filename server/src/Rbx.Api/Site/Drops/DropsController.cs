using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// Admin release API for protected drops (role marketplace, every write audited; keys never appear in the audit).
// Read/list APIs live in DropsAdminRead.cs (agent D); the announcement call in DropAnnouncements.cs (agent B).
[ApiController]
public class DropsController(AppDb db) : ControllerBase
{
    public record CreateDrop(long CatalogItemId, long Price, int Quantity, int? VisibilityDelaySeconds, string? Type);

    Task<User> Staff() => StaffGate.RequireAsync(HttpContext, db, "marketplace");

    // Creates the drop and prepares the item in one transaction under the item's stock lock: price, stock (serials continue
    // after any copies already handed out), limited, on sale. The drop row hides and gates it from the same commit.
    [HttpPost("/__admin/api/drops")]
    public async Task<object> Create(CreateDrop req)
    {
        var me = await Staff();
        var type = req.Type ?? "normal";
        if (type is not ("normal" or "donator")) throw ApiException.BadRequest(1, "Type must be normal or donator.");
        if (req.Price is < 0 or > 1_000_000_000) throw ApiException.BadRequest(2, "Price must be 0..1,000,000,000.");
        if (req.Quantity is < 1 or > 1_000_000) throw ApiException.BadRequest(3, "Quantity must be 1..1,000,000.");
        var delay = req.VisibilityDelaySeconds ?? 60;
        if (delay is < 0 or > 86_400) throw ApiException.BadRequest(4, "Visibility delay must be 0..86400 seconds.");
        await using var t = await db.Database.BeginTransactionAsync();
        await Stock.LockAsync(db, req.CatalogItemId);
        var i = await db.CatalogItems.FirstOrDefaultAsync(x => x.Id == req.CatalogItemId) ?? throw ApiException.NotFound("Item not found.");
        if (i.TakenDownAt is not null) throw ApiException.BadRequest(5, "The item is taken down.");
        if (await Drops.LiveForItemAsync(db, i.Id) is not null) throw ApiException.Conflict(6, "This item already has an active drop.");
        // Bundle purchases hand out their parts without a per-part gate, so a drop can be neither a bundle nor a bundle part.
        if (i.ItemType == ItemType.Bundle || await db.BundleItems.AnyAsync(b => b.CatalogItemId == i.Id))
            throw ApiException.BadRequest(13, "Bundles and items included in a bundle can't be protected drops.");
        var used = Math.Max(await db.UserAssets.CountAsync(a => a.CatalogItemId == i.Id), await db.UserAssets.Where(a => a.CatalogItemId == i.Id).MaxAsync(a => a.SerialNumber) ?? 0);
        var before = $"price {i.PriceRobux?.ToString() ?? "none"}, {(i.IsForSale ? "for sale" : "off sale")}, stock {i.RemainingQuantity?.ToString() ?? "-"}/{i.TotalQuantity?.ToString() ?? "unlimited"}";
        var now = DateTime.UtcNow;
        var id = (await db.Database.SqlQuery<long>($"""
            INSERT INTO drops ("CatalogItemId","Type","State","VisibilityDelaySeconds","LimitedAt","CreatedBy")
            VALUES ({i.Id}, {type}, {(int)DropState.Prepared}, {delay}, {now}, {me.Id}) RETURNING "Id" AS "Value"
            """).ToListAsync()).Single();   // INSERT ... RETURNING is not composable
        i.PriceRobux = req.Price;
        if (i.Limited == LimitedKind.None) i.Limited = LimitedKind.LimitedUnique;
        i.TotalQuantity = used + req.Quantity; i.RemainingQuantity = req.Quantity;
        if (i.RecentAveragePrice == 0) i.RecentAveragePrice = req.Price;
        i.OffSaleAt = null; i.IsForSale = true; i.UpdatedAt = now;
        await StaffGate.AuditAsync(db, me.Id, "drop-create", "CatalogItem", i.Id,
            $"drop {id} ({type}, delay {delay}s): {before} -> price {req.Price}, for sale, stock {req.Quantity}/{i.TotalQuantity}");
        await t.CommitAsync();
        Drops.Invalidate();
        return new { id, state = DropState.Prepared.ToString() };
    }

    // Generates (or regenerates) the key; returned once. Only before announcement.
    [HttpPost("/__admin/api/drops/{id:long}/key")]
    public async Task<object> Key(long id)
    {
        var me = await Staff();
        var d = await Load(id);
        if (d.S is not (DropState.Draft or DropState.Prepared or DropState.Locked))
            throw ApiException.BadRequest(7, "Keys can only be generated before the drop is sent for announcement.");
        var key = Drops.NewKey();
        var n = await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE drops SET "KeyHash" = {await Drops.HashAsync(db, key)}, "KeyCreatedAt" = now(), "KeyRevokedAt" = NULL, "UpdatedAt" = now()
            WHERE "Id" = {id} AND "State" = {d.State}
            """);
        if (n == 0) throw ApiException.Conflict(8, "The drop changed; reload and try again.");
        await StaffGate.AuditAsync(db, me.Id, d.KeyHash is null ? "drop-key" : "drop-key-regenerate", "Drop", id, $"item {d.CatalogItemId}");
        var name = await db.CatalogItems.Where(i => i.Id == d.CatalogItemId).Select(i => i.Name).FirstAsync();
        return new { id, key, url = Drops.Url(HttpContext, d.CatalogItemId, name, key) };
    }

    [HttpPost("/__admin/api/drops/{id:long}/revoke")]
    public async Task<object> Revoke(long id)
    {
        var me = await Staff();
        var d = await Load(id);
        if (!d.KeyLive) throw ApiException.BadRequest(9, "There is no active key.");
        await using var t = await db.Database.BeginTransactionAsync();
        await Stock.LockAsync(db, d.CatalogItemId);   // waits for in-flight purchases; later ones see the revoke under the lock
        await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE drops SET "KeyRevokedAt" = now(), "UpdatedAt" = now() WHERE "Id" = {id} AND "KeyRevokedAt" IS NULL""");
        // A Locked drop without a key can't go further; send it back to Prepared so a new key can be made.
        if (d.S == DropState.Locked) await Drops.MoveAsync(db, id, DropState.Locked, DropState.Prepared);
        await StaffGate.AuditAsync(db, me.Id, "drop-key-revoke", "Drop", id, $"item {d.CatalogItemId}, state {d.S}");
        await t.CommitAsync();
        return await State(id);
    }

    [HttpPost("/__admin/api/drops/{id:long}/lock")] public Task<object> Lock(long id) => Move(id, DropState.Prepared, DropState.Locked, needKey: true);
    [HttpPost("/__admin/api/drops/{id:long}/unlock")] public Task<object> Unlock(long id) => Move(id, DropState.Locked, DropState.Prepared);
    [HttpPost("/__admin/api/drops/{id:long}/await")] public Task<object> Await(long id) => Move(id, DropState.Locked, DropState.AwaitingAnnouncement, needKey: true);

    // Staff posted the keyed link in Discord themselves (bot can't see the channel or lacks Message Content): open purchasing
    // now. The visibility delay counts from here. Audited as manual, so the timeline shows it wasn't bot-confirmed.
    [HttpPost("/__admin/api/drops/{id:long}/authorize-manual")]
    public async Task<object> AuthorizeManual(long id)
    {
        var me = await Staff();
        var d = await Load(id);
        if (d.S != DropState.AwaitingAnnouncement) throw ApiException.BadRequest(11, $"The drop is {d.S}; this needs AwaitingAnnouncement.");
        if (!d.KeyLive) throw ApiException.BadRequest(12, "Generate a key first.");
        if (!await Drops.MoveAsync(db, id, DropState.AwaitingAnnouncement, DropState.Announced) || !await Drops.MoveAsync(db, id, DropState.Announced, DropState.PurchasingAuthorized))
            throw ApiException.Conflict(8, "The drop changed; reload and try again.");
        await StaffGate.AuditAsync(db, me.Id, "drop-authorize-manual", "Drop", id, $"item {d.CatalogItemId}: announced by staff (no bot confirmation), purchasing open");
        return await State(id);
    }

    [HttpPost("/__admin/api/drops/{id:long}/cancel")]
    public async Task<object> Cancel(long id)
    {
        var me = await Staff();
        var d = await Load(id);
        if (!Drops.CanMove(d.S, DropState.Cancelled)) throw ApiException.BadRequest(10, $"A {d.S} drop can't be cancelled.");
        await using var t = await db.Database.BeginTransactionAsync();
        await Stock.LockAsync(db, d.CatalogItemId);
        if (!await Drops.MoveAsync(db, id, d.S, DropState.Cancelled)) throw ApiException.Conflict(8, "The drop changed; reload and try again.");
        // Cancelled drops stop gating, so the item must not be left buyable.
        await db.CatalogItems.Where(i => i.Id == d.CatalogItemId).ExecuteUpdateAsync(s => s.SetProperty(i => i.IsForSale, false).SetProperty(i => i.UpdatedAt, DateTime.UtcNow));
        await StaffGate.AuditAsync(db, me.Id, "drop-cancel", "Drop", id, $"item {d.CatalogItemId} taken off sale, was {d.S}");
        await t.CommitAsync();
        Drops.Invalidate();
        return await State(id);
    }

    async Task<object> Move(long id, DropState from, DropState to, bool needKey = false)
    {
        var me = await Staff();
        var d = await Load(id);
        if (d.S != from) throw ApiException.BadRequest(11, $"The drop is {d.S}; this needs {from}.");
        if (needKey && !d.KeyLive) throw ApiException.BadRequest(12, "Generate a key first.");
        if (!await Drops.MoveAsync(db, id, from, to)) throw ApiException.Conflict(8, "The drop changed; reload and try again.");
        await StaffGate.AuditAsync(db, me.Id, "drop-" + to, "Drop", id, $"item {d.CatalogItemId}: {from} -> {to}");
        return await State(id);
    }

    async Task<DropRow> Load(long id) => await Drops.GetAsync(db, id) ?? throw ApiException.NotFound("Drop not found.");
    async Task<object> State(long id) { var d = await Load(id); return new { id, state = d.S.ToString() }; }
}
