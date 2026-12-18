using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

             
                                                                                                                              
                                                                          
              
[ApiController]
public class RedeemController(AppDb db) : ControllerBase
{
    public record RedeemRequest(string? PinCode, string? Code);

    public static string Normalize(string? s) => new string((s ?? "").Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

    static IActionResult Fail(ControllerBase c, int code, string? message = null) => c.Ok(new { errors = new[] { new { code, message = message ?? code switch
    {
        20 => "That code isn't valid or has expired.",
        10 => "This code has already been used.",
        170 => "The prize for this code is out of stock. Ask staff to restock it.",
        _ => "This code can't be redeemed right now.",
    } } } });

    public const string Schema = """ALTER TABLE redeem_codes ADD COLUMN IF NOT EXISTS "Requirement" text;""";

    // Requirement: null = everyone, "verified" (users.HasVerifiedBadge), "staff" (users.IsAdmin), "donor:<cents>" (Donors.TotalCentsAsync).
    public static string Label(string? req) => req switch
    {
        null => "Everyone", "verified" => "Verified accounts", "staff" => "Staff",
        _ => $"Donators ${long.Parse(req[6..]) / 100}+",
    };

    public static async Task<string?> RequirementErrorAsync(AppDb db, long userId, string? req)
    {
        if (req is null) return null;
        var u = await db.Users.AsNoTracking().Where(x => x.Id == userId).Select(x => new { x.HasVerifiedBadge, x.IsAdmin }).SingleAsync();
        return req switch
        {
            "verified" => u.HasVerifiedBadge ? null : "This code is only for verified accounts.",
            "staff" => u.IsAdmin ? null : "This code is only for staff.",
            _ when req.StartsWith("donor:") && long.TryParse(req[6..], out var c) =>
                await Donors.TotalCentsAsync(db, userId) >= c ? null : $"This code needs a ${c / 100}+ donation.",
            _ => "This code can't be redeemed.",
        };
    }

    [HttpPost("/_h/apis/payments-gateway/v1/gift-card/redeem")]
    [HttpPost("/_h/billing/v1/promocodes/redeem")]
    public async Task<IActionResult> Redeem(RedeemRequest req)
    {
        var me = HttpContext.RequireUser();
        var code = Normalize(req.PinCode ?? req.Code);
        if (code.Length < 4) return Fail(this, 20);
        var rc = await db.RedeemCodes.FirstOrDefaultAsync(x => x.Code == code);
        if (rc is null || (rc.ExpiresAt is { } exp && exp < DateTime.UtcNow)) return Fail(this, 20);
        if (await db.RedeemCodeUses.AnyAsync(u => u.CodeId == rc.Id && u.UserId == me.Id)) return Fail(this, 10);
        if (rc.Uses >= rc.MaxUses) return Fail(this, 10);
        // Checked before anything is claimed, so a refusal never uses up the code.
        if (await RequirementErrorAsync(db, me.Id, rc.Requirement) is { } why) return Fail(this, 30, why);

        CatalogItem? item = rc.CatalogItemId is { } iid ? await db.CatalogItems.FirstOrDefaultAsync(i => i.Id == iid) : null;
        if (item is not null && rc.Robux == 0 && await db.UserAssets.AnyAsync(a => a.UserId == me.Id && a.CatalogItemId == item.Id)
            && item.Limited == LimitedKind.None && item.TotalQuantity is null) return Fail(this, 10);
        // A protected drop item is only obtainable through its keyed release (Site/Drops), never a code.
        if (item is not null && await Drops.LiveForItemAsync(db, item.Id) is { S: not DropState.SoldOut }) return Fail(this, 170);

        await using var t = await db.Database.BeginTransactionAsync();
        if (item is not null) await Stock.LockAsync(db, item.Id);
                                                                                
        var claimed = await db.RedeemCodes.Where(x => x.Id == rc.Id && x.Uses < x.MaxUses).ExecuteUpdateAsync(s => s.SetProperty(x => x.Uses, x => x.Uses + 1));
        if (claimed == 0) return Fail(this, 10);
        db.RedeemCodeUses.Add(new RedeemCodeUse { CodeId = rc.Id, UserId = me.Id });

        if (rc.Robux > 0)
        {
            await db.Users.Where(u => u.Id == me.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Robux, u => u.Robux + rc.Robux));
            db.Transactions.Add(new Transaction { UserId = me.Id, Kind = TransactionKind.Adjustment, Description = "Redeemed a code", Amount = rc.Robux });
        }
        if (item is not null)
        {
            var limited = item.Limited != LimitedKind.None || item.TotalQuantity is not null;
            if (limited || !await db.UserAssets.AnyAsync(a => a.UserId == me.Id && a.CatalogItemId == item.Id))
            {
                int? serial = null;
                if (item.TotalQuantity is not null)
                {
                    serial = await Stock.TakeAsync(db, item.Id);
                    if (serial is null) { await t.RollbackAsync(); return Fail(this, 170); }
                }
                else if (item.Limited == LimitedKind.LimitedUnique)
                    serial = (await db.UserAssets.Where(a => a.CatalogItemId == item.Id).MaxAsync(a => a.SerialNumber) ?? 0) + 1;
                db.UserAssets.Add(new UserAsset { UserId = me.Id, CatalogItemId = item.Id, Acquisition = AcquisitionKind.Grant, SerialNumber = serial, Collectible = limited });
            }
        }
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException e) when (e.InnerException is Npgsql.PostgresException { SqlState: "23505" }) { return Fail(this, 10); }   // sent twice at once
        await t.CommitAsync();

        return Ok(new
        {
            grantedRobux = rc.Robux, itemName = item?.Name, itemId = item?.Id, itemType = item is null ? null : item.ItemType == ItemType.Bundle ? "Bundle" : "Asset",
            redeemedCredit = 0, redeemedRobux = rc.Robux,
        });
    }
}
