using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Catalog;
using Rbx.Api.Data;

namespace Rbx.Api.Site.EzImport;

// Transient = worth retrying later (Roblox rate limit or outage); everything else is final for that item.
public sealed class ImportError(string message, bool transient = false) : Exception(message)
{
    public bool Transient { get; } = transient;
}

// The Roblox → catalog copy machinery shared by the Toolbox ops (asset-copy, background-copy, bundle-copy) and EZ Imports.
// Items copy metadata only; their content is fetched lazily through SourceAssetId by asset delivery.
public static class RobloxImport
{
    public static readonly HashSet<int> CopyableTypes = [2, 8, 11, 12, 17, 18, 19, 24, 27, 28, 29, 30, 31, 41, 42, 43, 44, 45, 46, 47, 48, 49, 50, 51, 52, 53, 54, 55, 56, 57, 58, 61, 64, 65, 66, 67, 68, 69, 70, 71, 72, 76, 77, 78, 79, ProfileBackgrounds.AssetType];

    // Every Roblox call from here is spaced out so a bulk import can't trip Roblox's per-IP limits.
    static readonly SemaphoreSlim Gate = new(1, 1);
    static DateTime next = DateTime.MinValue;
    static readonly TimeSpan Spacing = TimeSpan.FromMilliseconds(200);

    static async Task Throttle()
    {
        await Gate.WaitAsync();
        try
        {
            var wait = next - DateTime.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait);
            next = DateTime.UtcNow + Spacing;
        }
        finally { Gate.Release(); }
    }

    public static async Task<JsonElement> JsonAsync(IHttpClientFactory http, string url)
    {
        var c = http.CreateClient("roblox-api"); c.Timeout = TimeSpan.FromSeconds(20); c.MaxResponseContentBufferSize = 4 * 1024 * 1024;
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0"); // redirects are off for roblox-api (Program.cs): the cookie below would go along
        // Optional signed-in alt (env RBX_ALT_COOKIE_FILE); the public endpoints used here also answer without it.
        var cookiePath = Environment.GetEnvironmentVariable("RBX_ALT_COOKIE_FILE");
        if (!string.IsNullOrEmpty(cookiePath) && File.Exists(cookiePath))
        {
            var token = File.ReadAllText(cookiePath).Trim();
            if (!token.StartsWith(".ROBLOSECURITY=")) token = ".ROBLOSECURITY=" + token;
            c.DefaultRequestHeaders.Add("Cookie", token);
        }

        for (var attempt = 0; ; attempt++)
        {
            await Throttle();
            using var res = await c.GetAsync(url);
            if (res.IsSuccessStatusCode) return JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement.Clone();
            var transient = res.StatusCode == HttpStatusCode.TooManyRequests || (int)res.StatusCode >= 500;
            if (attempt < 4 && transient)
            {
                var wait = res.Headers.RetryAfter?.Delta ?? TimeSpan.FromMilliseconds(750 * Math.Pow(2, attempt));
                await Task.Delay(wait > TimeSpan.FromSeconds(10) ? TimeSpan.FromSeconds(10) : wait);
                continue;
            }
            throw new ImportError($"Roblox answered {(int)res.StatusCode} for {new Uri(url).AbsolutePath}.", transient);
        }
    }

    public static Task<JsonElement> AssetDetailsAsync(IHttpClientFactory http, long robloxId) => JsonAsync(http, $"https://economy.roblox.com/v2/assets/{robloxId}/details");

    static string Cut(string s, int max) => s.Length > max ? s[..max] : s;

    // An unsaved catalog row for a Roblox asset's economy details, with the Toolbox's limited/stock rules.
    public static CatalogItem NewAsset(JsonElement d, long robloxId, string? name, string? description, long? price, string limited, int? quantity, long creatorUserId)
    {
        var type = d.GetProperty("AssetTypeId").GetInt32();
        if (!CopyableTypes.Contains(type)) throw new ImportError($"Asset {robloxId} is asset type {type}, which isn't an avatar item.");
        var item = new CatalogItem
        {
            ItemType = ItemType.Asset, AssetTypeId = type, Name = Cut(name ?? d.GetProperty("Name").GetString() ?? $"Asset {robloxId}", 50),
            Description = Cut(description ?? (d.TryGetProperty("Description", out var de) ? de.GetString() ?? "" : ""), 1000),
            CreatorType = CreatorType.User, CreatorTargetId = creatorUserId, IsForSale = price is not null, PriceRobux = price, SourceAssetId = robloxId, Source = RowSource.Operator,
            CreatedAt = d.TryGetProperty("Created", out var created) && created.ValueKind == JsonValueKind.String && created.TryGetDateTimeOffset(out var timestamp)
                ? timestamp.UtcDateTime : DateTime.UtcNow,
            Limited = limited switch { "limited" => LimitedKind.Limited, "limitedu" => LimitedKind.LimitedUnique, _ => LimitedKind.None },
        };
        if (item.Limited == LimitedKind.LimitedUnique && quantity is null) throw new ImportError("A Limited U item needs a stock quantity.");
        if (item.Limited != LimitedKind.None && quantity is not null) { if (quantity < 1) throw new ImportError("Stock must be at least 1."); item.TotalQuantity = item.RemainingQuantity = quantity; }
        if (item.Limited != LimitedKind.None) item.RecentAveragePrice = price ?? 0;
        return item;
    }

    public static readonly Dictionary<string, int> BundleTypes = new() { ["BodyParts"] = 1, ["AvatarAnimations"] = 2, ["Shoes"] = 3, ["DynamicHead"] = 4, ["DynamicHeadAvatar"] = 5 };

    // A Roblox bundle with its components (reusing components already on the site) and its default outfit. Every Roblox call
    // happens first; the new components, the bundle and onCreated (the caller's bookkeeping) then commit in one transaction,
    // so a failure leaves nothing behind.
    public static async Task<(CatalogItem Bundle, int Parts, int Copied)> ImportBundleAsync(AppDb db, IHttpClientFactory http, ILogger log, long rid, string? name, long? price,
        long creatorId, long partsCreatorId, JsonElement? details = null, Func<CatalogItem, Task>? onCreated = null)
    {
        var d = details ?? await JsonAsync(http, $"https://catalog.roblox.com/v1/bundles/{rid}/details");
        var type = BundleTypes.GetValueOrDefault(d.GetProperty("bundleType").GetString() ?? "", 1);
        JsonElement? defaultOutfit = null;
        var outfitRef = d.GetProperty("items").EnumerateArray().FirstOrDefault(i => i.GetProperty("type").GetString() == "UserOutfit");
        if (outfitRef.ValueKind == JsonValueKind.Object)
        {
            var outfitId = outfitRef.GetProperty("id").GetInt64();
            try { defaultOutfit = await JsonAsync(http, $"https://avatar.roblox.com/v1/outfits/{outfitId}/details"); }
            catch (Exception e) { log.LogWarning(e, "bundle default outfit {Id}", outfitId); throw new ImportError("Could not load the bundle's default outfit; the bundle was not created.", e is not ImportError { Transient: false }); }
        }
        var sourceItems = d.GetProperty("items").EnumerateArray().Where(i => i.GetProperty("type").GetString() == "Asset").ToList();
        // The default outfit's classic head/shirt/pants complete body bundles whose item list leaves them out.
        if (defaultOutfit is { } defaultModel && defaultModel.TryGetProperty("assets", out var defaultAssets))
            foreach (var asset in defaultAssets.EnumerateArray())
                if (asset.TryGetProperty("assetType", out var assetType) && assetType.GetProperty("id").GetInt32() is 2 or 11 or 12
                    && sourceItems.All(i => i.GetProperty("id").GetInt64() != asset.GetProperty("id").GetInt64())) sourceItems.Add(asset);
        var parts = new List<long>(); var fresh = new List<CatalogItem>(); var skipped = new List<string>(); var transient = false;
        foreach (var it in sourceItems)
        {
            var aid = it.GetProperty("id").GetInt64();
            var existing = await db.CatalogItems.Where(i => i.SourceAssetId == aid && i.ItemType == ItemType.Asset).Select(i => (long?)i.Id).FirstOrDefaultAsync();
            if (existing is { } e) { parts.Add(e); continue; }
            if (fresh.Any(x => x.SourceAssetId == aid)) continue;
            try { fresh.Add(NewAsset(await AssetDetailsAsync(http, aid), aid, null, null, null, "none", null, partsCreatorId)); }
            catch (ImportError err) { transient |= err.Transient; var partName = it.TryGetProperty("name", out var n) ? n.GetString() : aid.ToString(); skipped.Add($"{partName}: {err.Message}"); }
            catch (Exception err) { transient = true; log.LogWarning(err, "bundle copy item {Id}", aid); skipped.Add($"asset {aid}: {err.Message}"); }
        }
        if (skipped.Count > 0) throw new ImportError("Bundle was not created because some components failed to import: " + string.Join("; ", skipped), transient);
        if (parts.Count + fresh.Count == 0) throw new ImportError("None of the bundle's items could be copied.");
        await using var tx = await db.Database.BeginTransactionAsync();
        if (fresh.Count > 0)
        {
            db.CatalogItems.AddRange(fresh); await db.SaveChangesAsync();
            await CreatorOwnership.GrantCreatorCopiesAsync(db, fresh);
            parts.AddRange(fresh.Select(x => x.Id));
        }
        var b = await OperatorCommands.CreateBundleAsync(db, Cut(name ?? d.GetProperty("name").GetString() ?? $"Bundle {rid}", 50),
            Cut(d.TryGetProperty("description", out var de) ? de.GetString() ?? "" : "", 1000), type, price, parts, creatorId);
        if (defaultOutfit is { } definition)
        {
            var outfit = await db.UserOutfits.SingleAsync(o => o.SourceBundleId == b.Id);
            BundleOutfits.ApplyDefaultOutfit(outfit, definition);
            await db.SaveChangesAsync();
        }
        if (onCreated is not null) await onCreated(b);
        await tx.CommitAsync();
        return (b, parts.Count, fresh.Count);
    }
}
