using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// A termed copy of a limited still exists (same serial, same history) but nobody has it: it belongs to a system account that
// can't be logged into. Keeping the user_assets row is what stops its serial being handed out again (serials continue after the
// highest one, and the table has a unique index on item + serial). Stock is not touched, so the unit never goes back on sale.
// To give one back, use the Asset Transfer tool with its user asset id.
public static class TermedCopies
{
    public const long HolderId = -1;   // never collides with real ids; brackets can't appear in a real username

    public const string Schema = """
        INSERT INTO users ("Id", "Username", "DisplayName", "PasswordHash", "Birthdate", "IsUnder13", "About", "Robux", "CreatedAt", "Source")
        VALUES (-1, '[termed]', 'Termed', '', '2000-01-01', false, '', 0, now(), 2) ON CONFLICT DO NOTHING;
        CREATE TABLE IF NOT EXISTS termed_copies (
            "UserAssetId" bigint PRIMARY KEY REFERENCES user_assets ("Id") ON DELETE CASCADE,
            "FormerUserId" bigint NOT NULL,
            "TermedBy" bigint NOT NULL,
            "TermedAt" timestamp with time zone NOT NULL DEFAULT now());
        -- Only a tradeable copy somebody holds can be listed, at a real price. A listing is the one way another player can take a copy.
        DO $$ BEGIN
            IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_user_assets_resale') THEN
                UPDATE user_assets SET "ResalePrice" = NULL WHERE "ResalePrice" IS NOT NULL AND ("ResalePrice" <= 0 OR NOT "Collectible" OR "UserId" = -1);
                ALTER TABLE user_assets ADD CONSTRAINT ck_user_assets_resale CHECK ("ResalePrice" IS NULL OR ("ResalePrice" > 0 AND "Collectible" AND "UserId" <> -1));
            END IF;
        END $$;
        """;
}

[ApiController]
public class TermedCopiesController(AppDb db) : ControllerBase
{
    // OwnerId = the owner staff saw when they confirmed: refused if the copy was sold or traded meanwhile.
    public record Body(long OwnerId);

    [HttpPost("/__admin/api/stock/copies/{id:long}/term")]
    public async Task<object> Term(long id, Body b)
    {
        var me = await StaffGate.RequireAsync(HttpContext, db, "marketplace");
        var copy = await db.UserAssets.AsNoTracking().Where(a => a.Id == id).Select(a => new { a.UserId, a.CatalogItemId, a.SerialNumber, a.Collectible }).FirstOrDefaultAsync()
            ?? throw ApiException.NotFound("That copy doesn't exist.");
        if (copy.UserId == TermedCopies.HolderId) throw ApiException.Conflict(1, "That copy is already termed.");
        if (!copy.Collectible) throw ApiException.BadRequest(2, "Only copies of limiteds can be termed.");
        await using var t = await db.Database.BeginTransactionAsync();
        var moved = await db.UserAssets.Where(a => a.Id == id && a.UserId == b.OwnerId && a.UserId != TermedCopies.HolderId)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.UserId, TermedCopies.HolderId).SetProperty(a => a.ResalePrice, (long?)null));
        if (moved == 0) throw ApiException.Conflict(3, "This copy changed hands. Reload the list and try again.");
        if (!await db.UserAssets.AnyAsync(a => a.UserId == b.OwnerId && a.CatalogItemId == copy.CatalogItemId))
            await db.UserWornItems.Where(w => w.UserId == b.OwnerId && w.CatalogItemId == copy.CatalogItemId).ExecuteDeleteAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO termed_copies ("UserAssetId", "FormerUserId", "TermedBy") VALUES ({id}, {b.OwnerId}, {me.Id})
            ON CONFLICT ("UserAssetId") DO UPDATE SET "FormerUserId" = EXCLUDED."FormerUserId", "TermedBy" = EXCLUDED."TermedBy", "TermedAt" = now()
            """);
        await StaffGate.AuditAsync(db, me.Id, "copy-term", "CatalogItem", copy.CatalogItemId,
            $"{(copy.SerialNumber is { } n ? $"serial #{n}" : "copy")} (user asset {id}) taken from user {b.OwnerId}");
        await t.CommitAsync();
        return new { ok = true };
    }
}
