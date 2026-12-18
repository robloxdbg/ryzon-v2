using Microsoft.EntityFrameworkCore;
using Rbx.Api.Controllers;
using Rbx.Api.Data;

namespace Rbx.Api.Site;

public static class PurchasedBundleOutfits
{
    public static async Task<UserOutfit?> EnsureAsync(AppDb db, CatalogItem bundle, List<CatalogItem> parts)
    {
        if (parts.Count == 0) return null;
        var existing = await db.UserOutfits.FirstOrDefaultAsync(o => o.SourceBundleId == bundle.Id);
        if (existing is not null) return existing;
        long? owner = bundle.CreatorType == CreatorType.User ? bundle.CreatorTargetId
            : await db.Groups.Where(g => g.Id == bundle.CreatorTargetId).Select(g => (long?)g.OwnerId).FirstOrDefaultAsync();
        if (owner is null || !await db.Users.AnyAsync(u => u.Id == owner)) return null;
        var known = BundleOutfits.Find(bundle.Name);
        var outfit = new UserOutfit {
            SourceBundleId = bundle.Id, UserId = owner.Value, Name = bundle.Name,
            AvatarType = known?.AvatarType ?? "R15", BodyColor3s = known?.BodyColor3s,
            CatalogItemIds = parts.Select(p => p.Id).Distinct().ToArray(),
            Height = known?.Height ?? 1, Width = known?.Width ?? 1, Head = known?.Head ?? 1, Depth = known?.Depth ?? 1,
            Proportion = known?.Proportion ?? 0, BodyType = known?.BodyType ?? 0
        };
        db.UserOutfits.Add(outfit);
        try { await db.SaveChangesAsync(); return outfit; }
        catch (DbUpdateException e) when (e.InnerException is Npgsql.PostgresException { SqlState: "23505", ConstraintName: "IX_user_outfits_SourceBundleId" })
        {
            db.Entry(outfit).State = EntityState.Detached;
            return await db.UserOutfits.SingleAsync(o => o.SourceBundleId == bundle.Id);
        }
    }

    // user_outfits.SourceHeadBundleId (migration 20261212210000_BundleHeadOutfits), also run at startup.
    public const string HeadOutfitSchema = """
        ALTER TABLE user_outfits ADD COLUMN IF NOT EXISTS "SourceHeadBundleId" bigint NULL;
        DO $$ BEGIN
            IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'FK_user_outfits_catalog_items_SourceHeadBundleId') THEN
                ALTER TABLE user_outfits ADD CONSTRAINT "FK_user_outfits_catalog_items_SourceHeadBundleId" FOREIGN KEY ("SourceHeadBundleId") REFERENCES catalog_items("Id") ON DELETE CASCADE;
            END IF;
        END $$;
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_user_outfits_SourceHeadBundleId" ON user_outfits ("SourceHeadBundleId");
        """;

    static bool IsHead(CatalogItem p) => p.AssetTypeId is 17 or 79;

    // A body bundle that carries a head (Headless Horseman) also gets a head-only outfit, Roblox's "<bundle> Head": the
    // head and its mood. It is what the Heads tab lists and wears.
    public static async Task<UserOutfit?> EnsureHeadAsync(AppDb db, CatalogItem bundle, List<CatalogItem> parts)
    {
        if (!parts.Any(IsHead)) return null;
        var existing = await db.UserOutfits.FirstOrDefaultAsync(o => o.SourceHeadBundleId == bundle.Id);
        if (existing is not null) return existing;
        long? owner = bundle.CreatorType == CreatorType.User ? bundle.CreatorTargetId
            : await db.Groups.Where(g => g.Id == bundle.CreatorTargetId).Select(g => (long?)g.OwnerId).FirstOrDefaultAsync();
        if (owner is null || !await db.Users.AnyAsync(u => u.Id == owner)) return null;
        var outfit = new UserOutfit {
            SourceHeadBundleId = bundle.Id, UserId = owner.Value, Name = bundle.Name + " Head", AvatarType = "R15",
            CatalogItemIds = parts.Where(p => IsHead(p) || p.AssetTypeId == 78).Select(p => p.Id).Distinct().ToArray(),
        };
        db.UserOutfits.Add(outfit);
        try { await db.SaveChangesAsync(); return outfit; }
        catch (DbUpdateException e) when (e.InnerException is Npgsql.PostgresException { SqlState: "23505", ConstraintName: "IX_user_outfits_SourceHeadBundleId" })
        {
            db.Entry(outfit).State = EntityState.Detached;
            return await db.UserOutfits.SingleAsync(o => o.SourceHeadBundleId == bundle.Id);
        }
    }

    public static async Task GrantContentsAsync(AppDb db, long userId, List<long> parts, AcquisitionKind acquisition)
    {
        await using var transaction = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync() : null;
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT \"Id\" FROM users WHERE \"Id\" = {userId} FOR UPDATE");
        var have = await db.UserAssets.Where(a => a.UserId == userId && parts.Contains(a.CatalogItemId)).Select(a => a.CatalogItemId).ToListAsync();
        foreach (var id in parts.Distinct().Except(have))
            db.UserAssets.Add(new UserAsset { UserId = userId, CatalogItemId = id, Acquisition = acquisition, PricePaid = 0 });
        await db.SaveChangesAsync();
        if (transaction is not null) await transaction.CommitAsync();
    }

    // The avatar editor's outfit tabs, like Roblox's: Outfit subtype 1 (Characters › Purchased) lists body bundles,
    // subtype 2 (Head & Body › Heads) lists dynamic head bundles and the heads of body bundles that carry one.
    public static async Task<List<object>> InventoryRowsAsync(AppDb db, long userId, bool heads = false)
    {
        var owned = await db.UserAssets.AsNoTracking().Include(a => a.Item)
            .Where(a => a.UserId == userId && a.Item.ItemType == ItemType.Bundle && a.Item.TakenDownAt == null
                && (heads || a.Item.BundleType == null || a.Item.BundleType == 1 || a.Item.BundleType == 5))
            .OrderByDescending(a => a.AcquiredAt).ThenByDescending(a => a.Id).ToListAsync();
        var contents = await BundlesController.ContentsAsync(db, owned.Select(a => a.CatalogItemId));
        var result = new List<object>();
        foreach (var asset in owned.DistinctBy(a => a.CatalogItemId))
        {
            var parts = contents[asset.CatalogItemId];
            var dynamicHead = asset.Item.BundleType == 4;
            if (heads && asset.Item.BundleType == 2) continue;
            var outfit = !heads ? await EnsureAsync(db, asset.Item, parts)
                : dynamicHead ? await EnsureAsync(db, asset.Item, parts) : await EnsureHeadAsync(db, asset.Item, parts);
            if (outfit is null) continue;
            await GrantContentsAsync(db, userId, parts.Select(p => p.Id).ToList(), asset.Acquisition);
            if (heads && !dynamicHead) parts = parts.Where(p => outfit.CatalogItemIds.Contains(p.Id)).ToList();
            result.Add(new {
                itemId = outfit.Id, bundleId = asset.CatalogItemId,
                itemCategory = new { itemType = 2, itemSubType = heads ? 2 : 1 }, itemName = outfit.Name,
                availabilityStatus = "Available", acquisitionTime = asset.AcquiredAt,
                outfitDetail = new {
                    playerAvatarType = outfit.AvatarType,
                    bodyColor3s = AvatarOutfitsController.Colors(outfit, "Color3"),
                    scales = new { height = outfit.Height, width = outfit.Width, head = outfit.Head, depth = outfit.Depth, proportion = outfit.Proportion, bodyType = outfit.BodyType },
                    assets = parts.Select(p => new { id = p.Id, assetType = new { id = p.AssetTypeId, name = AvatarController.TypeNames.GetValueOrDefault(p.AssetTypeId, "Unknown") } })
                }
            });
        }
        return result;
    }
}
