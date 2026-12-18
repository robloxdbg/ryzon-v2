using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Catalog;
using Rbx.Api.Premium;

namespace Rbx.Api.Data;













public static class OperatorCommands
{
    public record ItemImport(string Name, int AssetTypeId, string? Description, string CreatorType, long CreatorTargetId,
        bool IsForSale, long? PriceRobux, bool PremiumOnly = false, int? TotalQuantity = null, DateTime? OffSaleAt = null);

    public record ExperienceImport(string Name, string? Description, string CreatorType, long CreatorTargetId, bool IsPublic = true, int MaxPlayers = 10, string? Genre = null);

    public static async Task<bool> TryRunAsync(IServiceProvider services, string[] args)
    {
        if (args.Length == 0 || !args[0].StartsWith("--")) return false;
        using var scope = services.CreateScope();
        var sp = scope.ServiceProvider;
        switch (args[0])
        {
            case "--seed-dev":
                await DevSeed.RunAsync(sp);
                return true;
            case "--engine-export-datastores" when args.Length == 2 && long.TryParse(args[1], out var exportUniverse):
                await sp.GetRequiredService<Rbx.Api.Infrastructure.DataStoreFiles>().ExportFromEngine(exportUniverse);
                Console.WriteLine($"universe {exportUniverse}: data stores written back to files");
                return true;
            case "--engine-import-datastores" when args.Length == 2 && long.TryParse(args[1], out var importUniverse):
                await sp.GetRequiredService<Rbx.Api.Infrastructure.DataStoreFiles>().ImportToEngine(importUniverse);
                Console.WriteLine($"universe {importUniverse}: data stores are in the database");
                return true;
            case "--create-user" when args.Length == 3:
            {
                var db = sp.GetRequiredService<AppDb>();
                var hasher = sp.GetRequiredService<Microsoft.AspNetCore.Identity.IPasswordHasher<User>>();
                var name = args[1];
                if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[A-Za-z0-9_]{1,20}$"))
                    throw new InvalidOperationException("Username must be 3-20 characters of letters, digits or underscore.");
                if (args[2].Length < 8) throw new InvalidOperationException("Password must be at least 8 characters.");
                if (await Rbx.Api.Site.OwnedUsernames.TakenAsync(db, name)) throw new InvalidOperationException("Username already taken.");
                var user = new User { Username = name, DisplayName = name, Birthdate = new DateOnly(2000, 1, 1) };
                user.PasswordHash = hasher.HashPassword(user, args[2]);
                db.Users.Add(user);
                await db.SaveChangesAsync();
                await Rbx.Api.Site.StarterAvatar.CreateAsync(db, user.Id);
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO economy_accounts ("UserId", "DiscordId", "DiscordMember", "DiscordBooster", "DiscordVerifiedAt")
                    VALUES ({user.Id}, NULL, false, false, NULL)
                    ON CONFLICT ("UserId") DO NOTHING;
                    """);
                Rbx.Api.Site.MessagesController.Send(db, user.Id, Rbx.Api.Site.MessagesController.WelcomeSubject, Rbx.Api.Site.MessagesController.WelcomeBody);
                await db.SaveChangesAsync();
                Console.WriteLine($"user {user.Id} {user.Username} created");
                return true;
            }
            case "--grant-premium" when args.Length == 3 && long.TryParse(args[1], out var uid) && int.TryParse(args[2], out var tier):
                var m = await sp.GetRequiredService<PremiumService>().GrantAsync(uid, tier, DateTime.UtcNow);
                Console.WriteLine($"premium {m.Tier} active for user {uid} until {m.ExpiresAt:O}");
                return true;
            case "--import-items" when args.Length == 2:
                var items = JsonSerializer.Deserialize<List<ItemImport>>(await File.ReadAllTextAsync(args[1]), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                    ?? throw new InvalidOperationException("Empty item file.");
                Console.WriteLine($"imported {await ImportItemsAsync(sp.GetRequiredService<AppDb>(), items, RowSource.User)} items");
                return true;
            case "--import-experiences" when args.Length == 2:
                var exps = JsonSerializer.Deserialize<List<ExperienceImport>>(await File.ReadAllTextAsync(args[1]), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                    ?? throw new InvalidOperationException("Empty experience file.");
                Console.WriteLine($"imported {await ImportExperiencesAsync(sp.GetRequiredService<AppDb>(), exps, RowSource.User)} experiences");
                return true;
            case "--copy-roblox-asset" when args.Length is 3 or 4 && long.TryParse(args[1], out var rid) && long.TryParse(args[2], out var cuid):
            {
                long? price = args.Length == 4 && long.TryParse(args[3], out var pr) ? pr : null;
                var id = await CopyRobloxAssetAsync(sp.GetRequiredService<AppDb>(), rid, cuid, price);
                Console.WriteLine($"catalog item {id} copied from Roblox asset {rid}");
                return true;
            }
            case "--set-avatar" when args.Length is 3 or 9 && long.TryParse(args[1], out var auid) && args[2] is "R6" or "R15":
            {
                var db = sp.GetRequiredService<AppDb>();
                var a = await db.UserAvatars.FindAsync(auid) ?? db.UserAvatars.Add(new UserAvatar { UserId = auid }).Entity;
                a.AvatarType = args[2];
                if (args.Length == 9)
                {
                    var c = args[3..].Select(int.Parse).ToArray();
                    (a.HeadColorId, a.TorsoColorId, a.RightArmColorId, a.LeftArmColorId, a.RightLegColorId, a.LeftLegColorId) = (c[0], c[1], c[2], c[3], c[4], c[5]);
                }
                a.UpdatedAt = DateTime.UtcNow; await db.SaveChangesAsync();
                Console.WriteLine($"avatar of user {auid}: {a.AvatarType}");
                return true;
            }
            case "--wear" when args.Length >= 2 && long.TryParse(args[1], out var wuid):
            {
                var db = sp.GetRequiredService<AppDb>(); var ids = args[2..].Select(long.Parse).Distinct().ToList();
                if (await db.CatalogItems.CountAsync(i => ids.Contains(i.Id)) != ids.Count) throw new InvalidOperationException("Unknown catalog item id.");
                var owned = await db.UserAssets.Where(u => u.UserId == wuid && ids.Contains(u.CatalogItemId)).Select(u => u.CatalogItemId).ToListAsync();
                var limited = await db.CatalogItems.Where(i => ids.Contains(i.Id) && (i.Limited != LimitedKind.None || i.TotalQuantity != null)).Select(i => i.Id).ToListAsync();
                foreach (var i in ids.Except(owned)) db.UserAssets.Add(new UserAsset { UserId = wuid, CatalogItemId = i, Acquisition = AcquisitionKind.Grant, Collectible = limited.Contains(i) });
                db.UserWornItems.RemoveRange(db.UserWornItems.Where(w => w.UserId == wuid));
                foreach (var i in ids) db.UserWornItems.Add(new UserWornItem { UserId = wuid, CatalogItemId = i });
                await db.SaveChangesAsync();
                Console.WriteLine($"user {wuid} wears {string.Join(",", ids)}");
                return true;
            }
            
            
            case "--grant-copy" when args.Length is 3 or 4 && long.TryParse(args[1], out var guid) && long.TryParse(args[2], out var gitem):
            {
                var db = sp.GetRequiredService<AppDb>(); var n = args.Length == 4 ? int.Parse(args[3]) : 1;
                var it = await db.CatalogItems.SingleOrDefaultAsync(i => i.Id == gitem) ?? throw new InvalidOperationException("Unknown catalog item id.");
                if (it.Limited == LimitedKind.None && it.TotalQuantity is null) throw new InvalidOperationException("Only limited items have collectible copies.");
                if (!await db.Users.AnyAsync(u => u.Id == guid)) throw new InvalidOperationException("Unknown user id.");
                await using var tx = await db.Database.BeginTransactionAsync();
                await Rbx.Api.Site.Stock.LockAsync(db, gitem);
                var serial = await db.UserAssets.Where(a => a.CatalogItemId == gitem).MaxAsync(a => a.SerialNumber) ?? 0;
                for (var k = 0; k < n; k++)
                {
                    // Stocked items take a unit each (saved per copy: TakeAsync reads the saved MAX serial).
                    int? s = it.TotalQuantity is not null ? await Rbx.Api.Site.Stock.TakeAsync(db, gitem) ?? throw new InvalidOperationException($"No copies left (stock {it.TotalQuantity}).")
                        : it.Limited == LimitedKind.LimitedUnique ? ++serial : null;
                    db.UserAssets.Add(new UserAsset { UserId = guid, CatalogItemId = gitem, Acquisition = AcquisitionKind.Grant, SerialNumber = s, Collectible = true });
                    await db.SaveChangesAsync();
                }
                await tx.CommitAsync();
                Console.WriteLine($"user {guid} received {n} cop{(n == 1 ? "y" : "ies")} of {it.Name}");
                return true;
            }
            
            case "--create-bundle" when args.Length == 5 && int.TryParse(args[2], out var btype) && btype is >= 1 and <= 5:
            {
                var db = sp.GetRequiredService<AppDb>();
                var parts = args[4].Split(',').Select(long.Parse).Distinct().ToList();
                if (await db.CatalogItems.CountAsync(i => parts.Contains(i.Id) && i.ItemType == ItemType.Asset) != parts.Count) throw new InvalidOperationException("Every part must be an existing asset item.");
                var b = await CreateBundleAsync(db, args[1], "", btype, args[3] == "offsale" ? null : long.Parse(args[3]), parts);
                Console.WriteLine($"bundle {b.Id} {b.Name}: {parts.Count} items");
                return true;
            }
            
            case "--make-admin" when args.Length is 2 or 3 && long.TryParse(args[1], out var adm):
            {
                var db = sp.GetRequiredService<AppDb>(); var on = args.Length == 2;
                if (await db.Users.Where(u => u.Id == adm).ExecuteUpdateAsync(x => x.SetProperty(u => u.IsAdmin, on)) == 0) throw new InvalidOperationException("Unknown user id.");
                // StaffGate.RolesOf: an admin without this key has no departments.
                if (on) await Rbx.Api.Infrastructure.UserSettingsStore.UpdateAsync(db, adm, s => s["toolboxRoles"] ??= new System.Text.Json.Nodes.JsonArray("admins"));
                Console.WriteLine($"user {adm} toolbox access {(on ? "granted" : "revoked")}");
                return true;
            }
            
            case "--create-badge" when args.Length is 4 or 5 && long.TryParse(args[1], out var bu):
            {
                var db = sp.GetRequiredService<AppDb>();
                if (!await db.Experiences.AnyAsync(e => e.Id == bu)) throw new InvalidOperationException("Unknown universe id.");
                var badge = new Badge { UniverseId = bu, Name = args[2], Description = args[3], IconImageAssetId = args.Length == 5 ? long.Parse(args[4]) : null };
                db.Badges.Add(badge); await db.SaveChangesAsync();
                Console.WriteLine($"badge {badge.Id} {badge.Name}");
                return true;
            }
            
            case "--award-badge" when args.Length == 3 && long.TryParse(args[1], out var au) && long.TryParse(args[2], out var ab):
                Console.WriteLine(await Site.BadgesController.AwardAsync(sp.GetRequiredService<AppDb>(), au, ab) ? $"awarded badge {ab} to user {au}" : "already awarded (or badge disabled)");
                return true;
            
            case "--send-message" when args.Length == 4:
            {
                var db = sp.GetRequiredService<AppDb>();
                var to = args[1] == "all" ? await db.Users.Select(u => u.Id).ToListAsync()
                    : long.TryParse(args[1], out var mu) && await db.Users.AnyAsync(u => u.Id == mu) ? [mu] : throw new InvalidOperationException("Unknown user id.");
                foreach (var u in to) Site.MessagesController.Send(db, u, args[2], args[3].Replace("\\n", "\n"));
                await db.SaveChangesAsync();
                Console.WriteLine($"sent \"{args[2]}\" to {to.Count} user(s)");
                return true;
            }
            case "--group-images-pending":
                foreach (var gi in await sp.GetRequiredService<AppDb>().GroupImages.AsNoTracking().Where(x => x.Status == ReviewStatus.Pending).OrderBy(x => x.Id).ToListAsync())
                    Console.WriteLine($"{gi.Id}\tgroup {gi.GroupId}\t{gi.Kind}\t{gi.Width}x{gi.Height}\t{gi.FileName}\tuploaded by {gi.UploadedByUserId} at {gi.CreatedAt:O}");
                return true;
            case "--review-group-image" when args.Length == 3 && long.TryParse(args[1], out var imageId) && args[2] is "approve" or "reject":
                Console.WriteLine(await ReviewGroupImageAsync(sp.GetRequiredService<AppDb>(), imageId, args[2] == "approve")
                    ? $"group image {imageId} {args[2]}d" : $"no pending group image {imageId}");
                return true;
            default:
                return false;
        }
    }

    
    public static async Task<long> CopyRobloxAssetAsync(AppDb db, long robloxAssetId, long creatorUserId, long? price)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        using var doc = JsonDocument.Parse(await http.GetStringAsync($"https://economy.roblox.com/v2/assets/{robloxAssetId}/details"));
        var r = doc.RootElement;
        
        
        var unique = r.TryGetProperty("IsLimitedUnique", out var lu) && lu.ValueKind == JsonValueKind.True;
        var limited = unique || (r.TryGetProperty("IsLimited", out var li) && li.ValueKind == JsonValueKind.True);
        int? total = null;
        if (unique && r.TryGetProperty("CollectiblesItemDetails", out var cd) && cd.ValueKind == JsonValueKind.Object && cd.TryGetProperty("TotalQuantity", out var tq) && tq.ValueKind == JsonValueKind.Number) total = tq.GetInt32();
        if (unique && total is null && r.TryGetProperty("Remaining", out var rem) && rem.ValueKind == JsonValueKind.Number) total = rem.GetInt32();
        var item = new CatalogItem
        {
            Name = r.GetProperty("Name").GetString() ?? "", Description = r.GetProperty("Description").GetString() ?? "",
            AssetTypeId = r.GetProperty("AssetTypeId").GetInt32(), CreatorType = CreatorType.User, CreatorTargetId = creatorUserId,
            IsForSale = !limited && price is not null, PriceRobux = limited ? null : price, SourceAssetId = robloxAssetId, Source = RowSource.User,
            CreatedAt = r.TryGetProperty("Created", out var created) && created.ValueKind == JsonValueKind.String && created.TryGetDateTimeOffset(out var timestamp)
                ? timestamp.UtcDateTime : DateTime.UtcNow,
            Limited = unique ? LimitedKind.LimitedUnique : limited ? LimitedKind.Limited : LimitedKind.None,
            TotalQuantity = total is > 0 ? total : null, RemainingQuantity = total is > 0 ? 0 : null,
        };
        if (!await db.Users.AnyAsync(u => u.Id == creatorUserId)) throw new InvalidOperationException("Unknown creator user.");
        db.CatalogItems.Add(item); await db.SaveChangesAsync();
        await CreatorOwnership.GrantCreatorCopiesAsync(db, [item]);
        return item.Id;
    }

    
    public static async Task<int> ImportItemsAsync(AppDb db, IEnumerable<ItemImport> items, RowSource source)
    {
        var list = items.ToList();
        var made = new List<CatalogItem>();
        await using var t = await db.Database.BeginTransactionAsync();
        foreach (var x in list)
        {
            if (string.IsNullOrWhiteSpace(x.Name) || x.Name.Length > 50) throw new InvalidOperationException($"Invalid name: '{x.Name}'.");
            if (!Taxonomy.IsKnownAssetType(x.AssetTypeId)) throw new InvalidOperationException($"Unknown asset type {x.AssetTypeId}.");
            if ((x.Description ?? "").Length > 1000) throw new InvalidOperationException("Description too long.");
            if (x.IsForSale && x.PriceRobux is null or < 0) throw new InvalidOperationException($"'{x.Name}': for-sale items need a price >= 0.");
            if (x.TotalQuantity is <= 0) throw new InvalidOperationException($"'{x.Name}': quantity must be positive.");
            var ct = Enum.Parse<CreatorType>(x.CreatorType, true);
            var creatorExists = ct == CreatorType.User ? await db.Users.AnyAsync(u => u.Id == x.CreatorTargetId) : await db.Groups.AnyAsync(g => g.Id == x.CreatorTargetId);
            if (!creatorExists) throw new InvalidOperationException($"'{x.Name}': creator {ct} {x.CreatorTargetId} does not exist.");
            var item = new CatalogItem
            {
                Name = x.Name.Trim(), AssetTypeId = x.AssetTypeId, Description = x.Description ?? "", CreatorType = ct, CreatorTargetId = x.CreatorTargetId,
                IsForSale = x.IsForSale, PriceRobux = x.IsForSale ? x.PriceRobux : null, PremiumOnly = x.PremiumOnly,
                TotalQuantity = x.TotalQuantity, RemainingQuantity = x.TotalQuantity, OffSaleAt = x.OffSaleAt, Source = source,
            };
            db.CatalogItems.Add(item);
            made.Add(item);
        }
        await db.SaveChangesAsync();
        await CreatorOwnership.GrantCreatorCopiesAsync(db, made);
        await t.CommitAsync();
        return list.Count;
    }

    
    public static async Task<int> ImportExperiencesAsync(AppDb db, IEnumerable<ExperienceImport> items, RowSource source)
    {
        var list = items.ToList();
        var made = new List<CatalogItem>();
        await using var t = await db.Database.BeginTransactionAsync();
        foreach (var x in list)
        {
            if (string.IsNullOrWhiteSpace(x.Name) || x.Name.Length > 50) throw new InvalidOperationException($"Invalid name: '{x.Name}'.");
            if ((x.Description ?? "").Length > 1000) throw new InvalidOperationException("Description too long.");
            if (x.MaxPlayers is < 1 or > 700) throw new InvalidOperationException($"'{x.Name}': max players must be 1-700.");
            var ct = Enum.Parse<CreatorType>(x.CreatorType, true);
            var creatorExists = ct == CreatorType.User ? await db.Users.AnyAsync(u => u.Id == x.CreatorTargetId) : await db.Groups.AnyAsync(g => g.Id == x.CreatorTargetId);
            if (!creatorExists) throw new InvalidOperationException($"'{x.Name}': creator {ct} {x.CreatorTargetId} does not exist.");
            if (x.Genre is not null && !Genres.All.Contains(x.Genre)) throw new InvalidOperationException($"Unknown genre '{x.Genre}'. Known: {string.Join(", ", Genres.All)}.");
            db.Experiences.Add(new Experience { Name = x.Name.Trim(), Description = x.Description ?? "", CreatorType = ct, CreatorTargetId = x.CreatorTargetId, IsPublic = x.IsPublic, MaxPlayers = x.MaxPlayers, Genre = x.Genre, Source = source });
        }
        await db.SaveChangesAsync();
        await t.CommitAsync();
        return list.Count;
    }

    
    public static async Task<bool> ReviewGroupImageAsync(AppDb db, long imageId, bool approve)
    {
        var n = await db.GroupImages.Where(x => x.Id == imageId && x.Status == ReviewStatus.Pending)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, approve ? ReviewStatus.Approved : ReviewStatus.Rejected).SetProperty(x => x.ReviewedAt, DateTime.UtcNow));
        return n == 1;
    }

    
    public static async Task<CatalogItem> CreateBundleAsync(AppDb db, string name, string description, int bundleType, long? price, IReadOnlyList<long> parts, long creatorId = 1)
    {
        if (parts.Count == 0 || bundleType is < 1 or > 5) throw new ArgumentException("A bundle must have a valid type and components.");
        var partIds = parts.Distinct().ToList();
        var componentItems = await db.CatalogItems.Where(i => partIds.Contains(i.Id) && i.ItemType == ItemType.Asset).ToListAsync();
        if (componentItems.Count != partIds.Count) throw new ArgumentException("A bundle contains unknown or non-asset components.");
        await using var transaction = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync() : null;
        var b = new CatalogItem { ItemType = ItemType.Bundle, AssetTypeId = 0, Name = name, Description = description, CreatorType = CreatorType.User, CreatorTargetId = creatorId,
            IsForSale = price is not null, PriceRobux = price, BundleType = bundleType, Source = RowSource.Operator };
        db.CatalogItems.Add(b); await db.SaveChangesAsync();
        foreach (var p in parts.Distinct()) db.BundleItems.Add(new BundleItem { BundleId = b.Id, CatalogItemId = p });
        await db.SaveChangesAsync();
        await CreatorOwnership.GrantCreatorCopiesAsync(db, [b]);
        await Rbx.Api.Site.PurchasedBundleOutfits.GrantContentsAsync(db, creatorId, parts.ToList(), AcquisitionKind.CreatorCopy);
        await Rbx.Api.Site.PurchasedBundleOutfits.EnsureAsync(db, b, componentItems);
        if (transaction is not null) await transaction.CommitAsync();
        return b;
    }
}
