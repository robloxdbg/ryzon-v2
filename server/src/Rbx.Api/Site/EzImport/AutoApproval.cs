using Microsoft.EntityFrameworkCore;
using Rbx.Api.Catalog;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site.EzImport;

// Donors with AutoApprove ($20+) and staff skip the review queue for every UGC upload (creator uploads, Roblox links and
// .rbxm files; owner decision 2026-12-15). Every upload check still runs first; only the human review is skipped. Auto-approved submissions are Approved with ReviewedByUserId null and Reason "auto-approved".
public static class AutoApproval
{
    public const string Reason = "auto-approved";

    public static async Task<bool> EligibleAsync(AppDb db, long userId) =>
        await db.Users.AsNoTracking().AnyAsync(u => u.Id == userId && u.IsAdmin) || (await Donors.PerksAsync(db, userId)).AutoApprove;

    // Approves a Link/File UGC submission (also used by the Toolbox's manual review): creates the item, makes its content
    // deliverable (a link item streams from Roblox via SourceAssetId; an uploaded .rbxm is stored as the item's own asset)
    // and gives the creator their copy. reviewer null = automatic.
    public static async Task<CatalogItem> ApproveUgcAsync(AppDb db, CreatorStore store, IConfiguration cfg, UgcSubmission sub, long? reviewer)
    {
        byte[]? file = null;
        if (sub.Method == "File")
        {
            var path = SafeFiles.Under(UgcController.UgcDir(cfg), sub.FileName) ?? throw new InvalidOperationException("The submission's file name is invalid.");
            file = await File.ReadAllBytesAsync(path);
        }
        var item = new CatalogItem
        {
            ItemType = ItemType.Asset, AssetTypeId = sub.AssetTypeId, Name = sub.Name.Length > 50 ? sub.Name[..50] : sub.Name,
            Description = sub.Description.Length > 1000 ? sub.Description[..1000] : sub.Description,
            CreatorType = CreatorType.User, CreatorTargetId = sub.UserId, IsForSale = false, SourceAssetId = sub.SourceAssetId, Source = RowSource.User,
        };
        // One transaction: a failed file write or save leaves no stray item and the submission still Pending.
        await using var tx = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync() : null;
        db.CatalogItems.Add(item); await db.SaveChangesAsync();
        if (file is not null)
        {
            await CreatorUploadController.SaveAsset(store, cfg, item.Id, file);
            item.SourceAssetId = item.Id;
        }
        sub.CatalogItemId = item.Id; sub.Status = ReviewStatus.Approved; sub.ReviewedAt = DateTime.UtcNow; sub.ReviewedByUserId = reviewer;
        if (reviewer is null) sub.Reason = Reason;
        await db.SaveChangesAsync();
        await CreatorOwnership.GrantCreatorCopiesAsync(db, [item]);
        if (tx is not null) await tx.CommitAsync();
        return item;
    }
}
