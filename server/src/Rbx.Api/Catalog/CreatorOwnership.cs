using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Catalog;





public static class CreatorOwnership
{
    public static async Task GrantCreatorCopiesAsync(AppDb db, IEnumerable<CatalogItem> items)
    {
        var granted = false;
        foreach (var item in items)
        {
            if (item.CreatorType != CreatorType.User || item.Id == 0) continue;
            // Limiteds start with zero copies anywhere (owner decision): no creator copy either.
            if (item.Limited != LimitedKind.None || item.TotalQuantity is not null) continue;
            if (!await db.Users.AnyAsync(u => u.Id == item.CreatorTargetId)) continue;
            if (await db.UserAssets.AnyAsync(a => a.UserId == item.CreatorTargetId && a.CatalogItemId == item.Id)) continue;
            db.UserAssets.Add(new UserAsset
            {
                UserId = item.CreatorTargetId, CatalogItemId = item.Id, Acquisition = AcquisitionKind.CreatorCopy, PricePaid = 0,
                // Untradeable even for limiteds (owner decision): a free copy outside the stock must not reach the market.
                Collectible = false,
            });
            granted = true;
        }
        if (granted) await db.SaveChangesAsync();
    }
}
