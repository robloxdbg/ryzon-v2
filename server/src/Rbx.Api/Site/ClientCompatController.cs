using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Catalog;
using Rbx.Api.Controllers;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// Endpoints the 0.742 desktop player calls (seen in the access log) that had no route here. Each answer is Roblox's
// shape for an account with nothing special going on: no ads, no regional rules, no pending prompts.
[ApiController]
public class ClientCompatController(AppDb db) : ControllerBase
{
    // The app probes its API hosts with HEAD / before using them (apis, users, accountsettings, locale, ...).
    [HttpHead("/_h/{service}", Order = -1)]
    public IActionResult Probe() => Ok();

    // PolicyService:GetPolicyInfoForPlayerAsync reads these.
    [HttpGet("/_h/gameinternationalization/v1/player-policies-client")]
    public object PlayerPolicies() => new
    {
        isSubjectToChinaPolicies = false,
        arePaidRandomItemsRestricted = false,
        isPaidItemTradingAllowed = true,
        areAdsAllowed = false,
        allowedExternalLinkReferences = new[] { "Discord", "YouTube", "Twitch", "Facebook", "X", "GitHub", "Guilded" },
        isContentSharingAllowed = true,
        isEligibleToPurchaseSubscription = false,
        isEligibleToPurchaseCommerceProduct = false,
    };

    // Rewarded video ads: never eligible here.
    [HttpPost("/_h/apis/ads/v2/gma-eligibility-check")]
    public object GmaEligibility() => new { isEligible = false, gmaEligibility = false };

    // Experience invite prompts (SocialService:CanSendGameInviteAsync's "prompt" variant).
    [HttpGet("/_h/apis/notifications/v1/can-prompt-experience-invite")]
    public object CanPromptInvite() => new { canPrompt = false };

    // Network quality measurement: accepted and discarded.
    [HttpPost("/_h/apis/realtime-measurement-api/initiate")]
    [HttpPost("/_h/apis/realtime-measurement-api/record")]
    public object Measurement() => new { };

    // The app checks whether the account's password needs resetting.
    [HttpGet("/_h/auth/v2/passwords/current-status")]
    public object PasswordStatus() => new { valid = true };

    // The legacy chat host's settings (the app still asks it before using platform-chat-api).
    [HttpGet("/_h/chat/v2/chat-settings")]
    public object LegacyChatSettings() => new { chatEnabled = true, isActiveChatUser = true, isConnectTabEnabled = true };

    // The player's translation choice for a game; nobody has picked one (the game plays in its source language).
    [HttpGet("/_h/gameinternationalization/v1/user-localization-settings/universe/{universeId:long}")]
    public object UniverseLocalization(long universeId) => new { };

    // Private playtests (Studio's team test): nobody is a private playtester here.
    [HttpGet("/_h/apis/universes/v1/universes/{universeId:long}/is-private-playtester")]
    public object PrivatePlaytester(long universeId) => new { isPrivatePlaytester = false };

    [HttpPost("/_h/apis/look-api/v1/looks/purchase-details")]
    public async Task<object> LookPurchaseDetails([FromBody] JsonElement body)
    {
        var ids = new List<long>();
        if (body.ValueKind == JsonValueKind.Object && body.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            foreach (var asset in assets.EnumerateArray())
                if (asset.ValueKind == JsonValueKind.Object && asset.TryGetProperty("id", out var raw) && JsonIds.Id(raw) is long id && !ids.Contains(id))
                    ids.Add(id);
        var found = ids.Count == 0 ? [] : await CatalogController.Visible(db).Where(i => ids.Contains(i.SourceAssetId ?? i.Id)).ToListAsync();
        var byRequest = found.GroupBy(i => i.SourceAssetId ?? i.Id).ToDictionary(g => g.Key, g => g.OrderBy(i => i.Id).First());
        var items = byRequest.Values.ToList();
        var itemIds = items.Select(i => i.Id).ToList();
        var me = HttpContext.CurrentUserOrNull();
        var owned = me is null || itemIds.Count == 0 ? new Dictionary<long, int>() : await db.UserAssets.AsNoTracking()
            .Where(a => a.UserId == me.Id && itemIds.Contains(a.CatalogItemId))
            .GroupBy(a => a.CatalogItemId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
        var resales = itemIds.Count == 0 ? new Dictionary<long, long?>() : await CatalogController.LowestResales(db, itemIds);
        var names = await CatalogController.CreatorNames(db, items);
        var now = DateTime.UtcNow;
        var look = ids.Where(byRequest.ContainsKey).Select(requested =>
        {
            var i = byRequest[requested];
            var price = CatalogController.OnSaleNow(i, now) ? i.PriceRobux : resales.GetValueOrDefault(i.Id);
            var quantity = owned.GetValueOrDefault(i.Id);
            return new
            {
                id = requested,
                name = i.Name,
                description = i.Description,
                priceInRobux = price,
                collectibleItemId = (string?)null,
                collectibleProductId = (string?)null,
                isPurchasable = price is not null,
                quantityOwned = quantity,
                assetType = i.AssetTypeId,
                bundleType = (int?)null,
                creator = new
                {
                    type = i.CreatorType == CreatorType.Group ? "Group" : "User",
                    id = i.CreatorTargetId,
                    name = names.GetValueOrDefault((i.CreatorType, i.CreatorTargetId), ""),
                    hasVerifiedBadge = false,
                },
                assetsInBundle = Array.Empty<object>(),
                noPriceStatus = price is null ? "OffSale" : null,
                itemRestrictions = i.TotalQuantity != null ? new[] { "Collectible" }
                    : i.Limited switch { LimitedKind.Limited => new[] { "Limited" }, LimitedKind.LimitedUnique => new[] { "LimitedUnique" }, _ => Array.Empty<string>() },
                itemType = "Asset",
            };
        }).OrderBy(x => x.quantityOwned > 0).ThenBy(x => !x.isPurchasable).ToList();
        return new
        {
            look = new
            {
                totalValue = look.Sum(x => x.priceInRobux ?? 0),
                totalPrice = look.Where(x => x.quantityOwned == 0).Sum(x => x.priceInRobux ?? 0),
                items = look,
            },
            nonVisibleAssetIds = (object?)null,
        };
    }
}
