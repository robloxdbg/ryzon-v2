using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Site;

public static class StarterAvatar
{
                                                                                    
    static readonly (long Id, int Type, string Name)[] Items =
    [
        (63690008, 41, "Pal Hair"),
        (144076358, 11, "Blue and Black Motorcycle Shirt"),
        (144076760, 12, "Dark Green Jeans"),
        (86500008, 27, "Man Torso"),
        (86500036, 28, "Man Right Arm"),
        (86500054, 29, "Man Left Arm"),
        (86500064, 30, "Man Left Leg"),
        (86500078, 31, "Man Right Leg")
    ];

    public static async Task CreateAsync(AppDb db, long userId)
    {
                                                                                            
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(724996231)");
        db.UserAvatars.Add(new UserAvatar {
            UserId = userId, AvatarType = "R15",
            HeadColorId = 1, TorsoColorId = 1, RightArmColorId = 1,
            LeftArmColorId = 1, RightLegColorId = 1, LeftLegColorId = 1
        });
        foreach (var spec in Items)
        {
            var item = await db.CatalogItems.Where(i => i.SourceAssetId == spec.Id
                && i.AssetTypeId == spec.Type && i.ItemType == ItemType.Asset && i.TakenDownAt == null)
                .OrderBy(i => i.Id).FirstOrDefaultAsync();
            if (item is null)
            {
                item = new CatalogItem { Name = spec.Name, SourceAssetId = spec.Id,
                    AssetTypeId = spec.Type, ItemType = ItemType.Asset,
                    CreatorType = CreatorType.User, CreatorTargetId = 1, Source = RowSource.Operator };
                db.CatalogItems.Add(item);
                await db.SaveChangesAsync();
            }
            db.UserAssets.Add(new UserAsset { UserId = userId, CatalogItemId = item.Id,
                Acquisition = AcquisitionKind.Grant, PricePaid = 0 });
            db.UserWornItems.Add(new UserWornItem { UserId = userId, CatalogItemId = item.Id });
        }
        await db.SaveChangesAsync();
    }
}
