using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;
using Rbx.Api.Premium;

namespace Rbx.Api.Site;







[ApiController]
public class SubscriptionsController(AppDb db, PremiumService premium, CreatorStore store) : ControllerBase
{
    
    public const string PlusProductId = "8043080260230709445";
    
    public const int PlusTier = 150;

    static readonly Lazy<JsonObject> Recorded = new(() =>
        JsonNode.Parse(System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Site", "platform-config-2026.json")))!["/subscriptions/v2/products"]!.AsObject());

    static bool Flag(JsonObject? cfg, string key) => cfg?[key]?.GetValue<bool>() ?? false;

                                                                                            
    public const bool DiscountsEnabled = true;

                                                                                                                   
    public static int DiscountPercent(DateTime startedAt, DateTime now) =>
        10;

    public static string DiscountTierId(DateTime startedAt, DateTime now) =>
        DiscountPercent(startedAt, now) == 20 ? "percent_20" : "percent_10";

    static JsonObject FreePrice() => new() { ["currencyCode"] = "USD", ["units"] = 0, ["nanos"] = 0 };

    [HttpGet("/_h/apis/subscriptions/v2/products")]
    public async Task<object> Products([FromQuery(Name = "IncludePurchased")] bool includePurchased = false)
    {
        var percent = 0;
        if (DiscountsEnabled && HttpContext.CurrentUserOrNull() is { } member)
        {
            var m = await db.PremiumMemberships.AsNoTracking()
                .FirstOrDefaultAsync(p => p.UserId == member.Id && p.ExpiresAt > DateTime.UtcNow);
            if (m is not null && EconomyController.Booster(await db.EconomyAccounts.AsNoTracking().SingleOrDefaultAsync(a => a.UserId == member.Id), DateTime.UtcNow)) percent = 10;
        }
        // Both tiers are always listed, members included, so /plus keeps showing the tiers next to the member's own plan
        // (user/subscriptions); the tiles' buttons say whether that tier is claimable (brand/economy.js).
        return FreeProducts(percent);
    }

    
    static JsonObject FreeProducts(int discountPercent = 10)
    {
        var o = Recorded.Value.DeepClone().AsObject();
        var template = o["products"]![0]!.DeepClone();
        var products = new JsonArray(); var keys = new JsonArray();
        foreach (var tier in new[] { 150, 2000 })
        {
            var p = template.DeepClone().AsObject();
            p["productKey"]!["id"] = tier == 150 ? PlusProductId : "ryzon-booster-plus";
            p["localizedPrice"] = FreePrice(); p["localizedPriceDisplayString"] = "Free";
            p["localizedStrikethroughPrice"] = null; p["localizedStrikethroughPriceDisplayString"] = null;
            var features = p["productTypeDetails"]!["robloxSubscriptionProductDetails"]!["featureConfig"]!;
            features["currencySubscriptionConfig"] = new JsonObject { ["currencyType"] = "Robux", ["entitledAmountMicros"] = tier * 1000000L };
                                                                                                                              
            features["isAppThemesEnabled"] = true;
            foreach (var off in new[] { "isAiBackgroundEnabled", "isProfileFrameEnabled", "isRobuxTransferEnabled", "isTradingEnabled", "isUgcPublishingEnabled" }) features[off] = false;
            features["privateServerDiscounts"] = new JsonArray();
            features["virtualTransactionDiscounts"] = tier == 2000 ? new JsonArray(new JsonObject { ["tierId"] = "percent_10", ["periodIndex"] = 0, ["discountPercent"] = 10 }) : new JsonArray();
            p["benefits"] = tier == 2000 ? new JsonArray(new JsonObject { ["plusDiscountSubscriptionBenefits"] = new JsonObject { ["discountPercentage"] = 10, ["periodType"] = "Month" } }) : new JsonArray();
            keys.Add(p["productKey"]!.DeepClone()); products.Add(p);
        }
        o["products"] = products; o["productKeys"] = keys;
        return o;
    }

    [HttpGet("/_h/apis/subscriptions/v2/user/subscriptions")]
    public async Task<object> Mine()
    {
        var me = HttpContext.RequireUser();
        var m = await db.PremiumMemberships.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == me.Id && p.ExpiresAt > DateTime.UtcNow);
        if (m is null) return new { subscriptions = Array.Empty<object>(), hasMore = false, cursor = (string?)null };
        var features = Recorded.Value["products"]?[0]?["productTypeDetails"]?["robloxSubscriptionProductDetails"]?["featureConfig"];
        var fc = features as JsonObject;
        long Ms(DateTime d) => new DateTimeOffset(DateTime.SpecifyKind(d, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
        return new
        {
            subscriptions = new[]
            {
                new
                {
                    subscriptionId = $"plus-{m.UserId}", productKey = new { type = "Blackbird", id = m.Tier == 2000 ? "ryzon-booster-plus" : PlusProductId }, periodType = "Month",
                    productInfo = FreeProducts()["products"]![m.Tier == 2000 ? 1 : 0],
                    displayPrice = FreePrice(), recurringDisplayPrice = FreePrice(),
                    activationTimestampMs = Ms(m.StartedAt), paidTenureStartTimestampMs = Ms(m.StartedAt), expirationTimestampMs = Ms(m.ExpiresAt),
                    nextRenewalTimestampMs = m.RenewalEnabled ? Ms(m.ExpiresAt) : (long?)null,
                    paymentProvider = "RobloxCredit", purchasePlatform = "Desktop", paymentProfile = (object?)null, activeOffers = Array.Empty<object>(),
                    productTypeMembershipDetails = new
                    {
                        robloxSubscriptionMembershipDetails = new
                        {
                            features = new
                            {
                                productType = "Blackbird",
                                virtualTransactionDiscountTierId = m.Tier == 2000 && EconomyController.Booster(await db.EconomyAccounts.AsNoTracking().SingleOrDefaultAsync(a => a.UserId == me.Id), DateTime.UtcNow) ? "percent_10" : null,
                                isRobuxTransferEnabled = Flag(fc, "isRobuxTransferEnabled"), isTradingEnabled = Flag(fc, "isTradingEnabled"),
                                isUgcPublishingEnabled = Flag(fc, "isUgcPublishingEnabled"),
                                privateServerDiscountTierId = fc?["privateServerDiscounts"]?["tierId"]?.GetValue<string>(),
                                isCoreContentPublishingEnabled = fc?["coreContentPublishingConfig"] is not null,
                                isAppThemesEnabled = Flag(fc, "isAppThemesEnabled"), isProfileFrameEnabled = Flag(fc, "isProfileFrameEnabled"),
                                isAiBackgroundEnabled = Flag(fc, "isAiBackgroundEnabled"),
                                isRobuxTransferElevatedLimitEnabled = false,
                            },
                            currencySubscriptionBenefit = new { currencyType = "Robux", entitledAmount = m.Tier },
                        },
                    },
                },
            },
            hasMore = false, cursor = (string?)null,
        };
    }

    
    [HttpGet("/_h/apis/subscriptions/v2/subscriptions/{id}/plan-changes")]
    public object PlanChanges(string id) { HttpContext.RequireUser(); return new { planChanges = Array.Empty<object>(), nextCursor = (string?)null, hasMore = false }; }

    
    [HttpGet("/_h/apis/subscriptions/v2/referral-eligibility")]
    public object ReferralEligibility() { HttpContext.RequireUser(); return new { eligibility = "Ineligible", ineligibilityReason = "NotOffered" }; }

    
                                                                                                                
    [HttpGet("/_h/apis/v1/subscriptions/metadata")]
    public object SubscriptionsMetadata() => new
    {
        isWebPurchasingEnabled = true,
        isPaymentMethodChangesEnabled = true,
        isSubscriptionPaymentProfileUpdatingEnabled = true,
    };

    [HttpGet("/_h/apis/v1/subscriptions/user")]
    public async Task<object> UserSubscriptions()
    {
        var me = HttpContext.RequireUser();
        var m = await db.PremiumMemberships.AsNoTracking()
            .FirstOrDefaultAsync(p => p.UserId == me.Id && p.ExpiresAt > DateTime.UtcNow);
        var list = m is null
            ? Array.Empty<object>()
            : new object[]
            {
                new
                {
                    subscriptionId = $"plus-{me.Id}",
                    subscriptionProductId = PlusProductId,
                    subscriptionProductName = "Ryzon Plus",
                    subscriptionProductType = "Blackbird",
                    subscriptionProductPrice = PlusTier,
                    subscriptionProductPriceUnit = "Robux",
                    expiration = m.ExpiresAt,
                    renewal = m.RenewalEnabled,
                    created = m.StartedAt,
                    isLifetime = false,
                },
            };
        return new { subscriptions = list, cursor = "", hasMore = false };
    }

    [HttpGet("/_h/premiumfeatures/v1/users/{id:long}/subscriptions")]
    public async Task<object> UserSubscriptions(long id)
    {
        var me = HttpContext.RequireUser();
        var now = DateTime.UtcNow;
        var m = await db.PremiumMemberships.AsNoTracking()
            .FirstOrDefaultAsync(p => p.UserId == me.Id && p.ExpiresAt > now);
        return new { subscriptions = m is null ? Array.Empty<object>() : new object[] { new {
            subscriptionId = $"plus-{me.Id}", productKey = new { type = "Blackbird", id = m.Tier == 2000 ? "ryzon-booster-plus" : PlusProductId },
            periodType = "Month", periodCount = 1, isActive = true, created = m.StartedAt, expiration = m.ExpiresAt } } };
    }

    [HttpGet("/_h/premiumfeatures/v1/users/{id:long}/subscriptions/details")]
    public async Task<object> SubscriptionDetails(long id)
    {
        var me = HttpContext.RequireUser();
        if (me.Id != id) throw ApiException.Forbidden(0, "Not authorized.");
        var m = await db.PremiumMemberships.AsNoTracking()
            .FirstOrDefaultAsync(p => p.UserId == id && p.ExpiresAt > DateTime.UtcNow);
        if (m is null)
            return new { errorCode = 20, errorMessage = "Subscription Not found for user", subscriptionProductModel = (object?)null };
        return new
        {
            errorCode = 0, errorMessage = "",
            subscriptionProductModel = new
            {
                subscriptionProductId = PlusProductId, subscriptionProductName = "Ryzon Plus",
                subscriptionProductType = "Blackbird", subscriptionProductPrice = PlusTier,
                subscriptionProductPriceUnit = "Robux", isLifetime = false,
                expiration = m.ExpiresAt, renewal = m.RenewalEnabled, created = m.StartedAt,
            },
        };
    }

    [HttpGet("/_h/apis/roblox-subscriptions/v1/roblox-plus/benefits")]
    [HttpGet("/v1/roblox-plus/benefits")]
    public async Task<object> Benefits()
    {
        var me = HttpContext.RequireUser();
        var now = DateTime.UtcNow;
        var m = await db.PremiumMemberships.AsNoTracking()
            .FirstOrDefaultAsync(p => p.UserId == me.Id && p.ExpiresAt > now);
        var since = m?.StartedAt ?? now;

        var sent = await db.Transactions
            .Where(t => t.UserId == me.Id && t.Kind == TransactionKind.Trade && t.Amount < 0 && t.CreatedAt >= since)
            .SumAsync(t => (long?)-t.Amount) ?? 0;

        var discounted = await db.UserAssets
            .Where(a => a.UserId == me.Id && a.PurchaseTransactionId != null && a.PricePaid != null)
            .Join(db.CatalogItems, a => a.CatalogItemId, c => c.Id, (a, c) => new { a.PricePaid, a.PurchaseTransactionId, c.PriceRobux })
            .Join(db.Transactions, x => x.PurchaseTransactionId, t => t.Id, (x, t) => new { x.PricePaid, x.PriceRobux, t.CreatedAt })
            .Where(x => x.CreatedAt >= since && x.PriceRobux > x.PricePaid)
            .Select(x => new { x.PriceRobux, x.PricePaid })
            .ToListAsync();

        return new
        {
            robuxSavedWithPlus = discounted.Sum(x => (x.PriceRobux ?? 0) - x.PricePaid),
            itemsBoughtWithPlusDiscount = discounted.Count,
            robuxSentToFriends = sent,
            privateServersCreatedForFree = 0, referralsCount = 0, robuxEarnedFromReferrals = 0, pendingRobuxEarnedFromReferrals = 0,
        };
    }

    [HttpGet("/upgrades/paymentmethods", Order = -1)]
    public async Task<IActionResult> Checkout([FromQuery] string? ctx, [FromQuery] string? type)
    {
        var me = HttpContext.CurrentUserOrNull();
        if (me is null) return Redirect("/login?ReturnUrl=" + Uri.EscapeDataString(Request.Path + Request.QueryString));
                                                                                                            
        return Redirect("/upgrades/robux");
    }
}
