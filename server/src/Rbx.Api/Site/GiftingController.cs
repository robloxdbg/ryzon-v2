using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// Gift Robux: Roblox's own /gift-robux page (capture `gift-robux`, GiftingProducts bundle), answered with Roblox's shapes.
// On Roblox the gift is paid for by card through Stripe; here it is paid for with the sender's own Robux, so a gift is a
// Robux transfer between two accounts. prepare-payment moves the Robux and hands back a "checkout" URL that is the
// recipient's profile, since there is nothing left to pay. The purchaser is always eligible without phone verification
// (purchaserEligibilityType 3), which makes the bundle go straight from Checkout to prepare-payment.
[ApiController]
public class GiftingController(AppDb db, IConfiguration cfg, ILogger<GiftingController> log) : ControllerBase
{
    // Roblox's GiftRobuxProduct products (ids, names and translation keys are Roblox's), plus two smaller amounts that suit
    // this economy. The price is the Robux the sender pays (ChromeTrim shows it as Robux instead of a currency).
    static readonly (long ProductId, int Robux, string MobileId, string TranslationKey, bool Popular)[] Products =
    [
        (3240, 100, "100_Robux", "RobuxPackage.100Robux", false),
        (3241, 250, "250_Robux", "RobuxPackage.250Robux", false),
        (3242, 500, "500_Robux", "RobuxPackage.500Robux", true),
        (3243, 1000, "1000_Robux", "RobuxPackage.1000Robux", false),
        (3244, 2000, "2000_Robux", "RobuxPackage.2000Robux", false),
        (3245, 5250, "5250_Robux", "RobuxPackage.5250Robux", false),
    ];

    // Roblox's preset gift messages (Feature.GiftingProducts); the chosen key is sent back with the gift.
    static readonly string[] MessageKeys = ["Message.Gifting.GiftMessage1", "Message.Gifting.GiftMessage2", "Message.Gifting.GiftMessage3", "Message.Gifting.GiftMessage4", "Message.Gifting.GiftMessage5"];

    // How many Robux one account may receive as gifts in 24 hours (Roblox's BlockedReceiverGiftLimitExceeded past it).
    // 0 (the default) = no limit. The owner asked for no gifting requirements beyond not being banned.
    long DailyReceiveLimit => cfg.GetValue<long?>("Gifting:DailyReceiveLimit") ?? 0;
    // A sender's account must be this old, so fresh accounts can't farm daily rewards into another one.
    int MinSenderAgeDays => cfg.GetValue<int?>("Gifting:MinAccountAgeDays") ?? 0;

    async Task<bool> MaySend(long id) => !await Banned(db, id)
        && await db.Users.AnyAsync(u => u.Id == id && u.CreatedAt <= DateTime.UtcNow.AddDays(-MinSenderAgeDays));

    [HttpGet("/_h/premiumfeatures/v1/products")]
    public object GiftProducts([FromQuery] string? flowTypeName)
    {
        var list = string.Equals(flowTypeName, "GiftRobuxProduct", StringComparison.OrdinalIgnoreCase) ? Products : [];
        return new
        {
            products = list.Select((p, i) => new
            {
                productId = p.ProductId, premiumFeatureId = 3460 + i, mobileProductId = p.MobileId, robuxAmount = p.Robux,
                premiumFeatureTypeName = "Robux", isSubscriptionOnly = false,
                price = new { amount = p.Robux, usdAmount = 0.0, currency = new { id = 0, currencyType = 0, currencyCode = "USD", currencyName = (string?)null, currencySymbol = "$" } },
                description = "", name = "", defaultDisplayName = $"{p.Robux} Robux", translationKey = p.TranslationKey, isPopular = p.Popular,
                grantedAssetListItems = Array.Empty<object>(), isEligibleForBonuses = false, robuxProductName = $"{p.Robux} Robux",
            }),
            twentyPercentMoreRobuxCanadaExpVariant = (object?)null, underHighCogsExperiment = false, underPriceTestingExperiment = (object?)null, webProducts = (object?)null,
        };
    }

    public static Task<bool> Banned(AppDb db, long id) => db.ModerationActions.AnyAsync(m => m.UserId == id && m.Kind != ModerationKind.Warning && (m.EndsAt == null || m.EndsAt > DateTime.UtcNow));

    async Task<bool> CanReceive(long recipientId, long senderId) =>
        recipientId > 0 && recipientId != senderId && await db.Users.AnyAsync(u => u.Id == recipientId) && !await Banned(db, recipientId);

    [HttpGet("/_h/apis/payments-gateway/v1/gifting/metadata")]
    public async Task<object> Metadata([FromQuery] long recipientUserId)
    {
        var me = HttpContext.RequireUser();
        var eligible = await CanReceive(recipientUserId, me.Id);
        var maySend = await MaySend(me.Id);
        if (!eligible || !maySend)
            log.LogInformation("gift metadata sender={Sender} recipient={Recipient}: recipient {Reason}, sender {SenderState}", me.Id, recipientUserId,
                eligible ? "ok" : recipientUserId == me.Id ? "is the sender" : !await db.Users.AnyAsync(u => u.Id == recipientUserId) ? "does not exist" : "is banned",
                maySend ? "ok" : await Banned(db, me.Id) ? "banned" : "too new");
        return new
        {
            recipientEligibilityType = eligible ? 1 : 2,
            messageForRecipientTranslationKeys = MessageKeys,
            giftingUrlWithPreselectedRecipientUserId = $"{Request.Scheme}://{Request.Host}/gift-robux?user={recipientUserId}",
            purchaserEligibilityType = maySend ? 3 : 2,
            legalDisclosureTranslationKey = "Message.Gifting.GiftingProductsLegalDisclosure",
        };
    }

    public record PreparePaymentRequest(string? PaymentMethod, long ProductId);
    public record PrepareGift(PreparePaymentRequest? PreparePaymentRequest, string? MessageForRecipientTranslationKey, string? IdempotencyKey, string? VerifiedPhoneId, long RecipientUserId);

    [HttpPost("/_h/apis/payments-gateway/v1/gifting/prepare-payment")]
    public async Task<object> PreparePayment(PrepareGift request)
    {
        var me = HttpContext.RequireUser();
        var product = Products.FirstOrDefault(p => p.ProductId == request.PreparePaymentRequest?.ProductId);
        if (product.ProductId == 0) throw ApiException.BadRequest(1, "Invalid product.");
        await Privacy.EnsureCanSpend(db, me.Id);
        if (!await MaySend(me.Id) || !await CanReceive(request.RecipientUserId, me.Id)) return Failed("BlockedReceiverIneligible");
        var message = MessageKeys.Contains(request.MessageForRecipientTranslationKey) ? request.MessageForRecipientTranslationKey : null;
        // The bundle sends a fresh idempotency key per Checkout click; a retried request with the same key is not charged twice.
        var key = request.IdempotencyKey is { Length: > 0 and <= 64 } k ? $"{me.Id}:{k}" : null;
        if (key is not null)
        {
            foreach (var old in Recent.Where(r => r.Value < DateTime.UtcNow.AddHours(-1)).Select(r => r.Key).ToList()) Recent.TryRemove(old, out _);
            if (!Recent.TryAdd(key, DateTime.UtcNow)) return Done(request.RecipientUserId);
        }
        object result;
        try { result = await Send(me, request, product.Robux, message); }
        catch { if (key is not null) Recent.TryRemove(key, out _); throw; }
        // Only a delivered gift holds its key: after a refusal the same Checkout may be tried again.
        if (result is Refusal && key is not null) Recent.TryRemove(key, out _);
        return result;
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> Recent = new();

    async Task<object> Send(CurrentUser me, PrepareGift request, int robux, string? message)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        // One gift at a time per recipient, so the daily limit can't be raced past.
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({"gift-to:" + request.RecipientUserId}))");
        var since = DateTime.UtcNow.AddDays(-1);
        var received = await db.Transactions.Where(t => t.UserId == request.RecipientUserId && t.Kind == TransactionKind.GiftReceived && t.CreatedAt >= since).SumAsync(t => (long?)t.Amount) ?? 0;
        if (DailyReceiveLimit > 0 && received + robux > DailyReceiveLimit) return Failed("BlockedReceiverGiftLimitExceeded");

        var debited = await db.Users.Where(u => u.Id == me.Id && u.Robux >= robux)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.Robux, u => u.Robux - robux));
        if (debited == 0) return Failed("InsufficientFunds");
        await db.Users.Where(u => u.Id == request.RecipientUserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Robux, u => u.Robux + robux));

        var recipient = await db.Users.AsNoTracking().Where(u => u.Id == request.RecipientUserId).Select(u => new { u.Username }).SingleAsync();
        var sent = new Transaction { UserId = me.Id, Kind = TransactionKind.GiftSent, Amount = -robux, CounterpartyUserId = request.RecipientUserId,
            Description = $"Gift Robux: {robux} Robux for @{recipient.Username}" };
        db.Transactions.Add(sent);
        db.Transactions.Add(new Transaction { UserId = request.RecipientUserId, Kind = TransactionKind.GiftReceived, Amount = robux, CounterpartyUserId = me.Id,
            Description = $"{robux} Robux" });
        await db.SaveChangesAsync();
        // Roblox's own gift receipt (Message.Gifting.InboxMessageReceiptHeader / InboxMessageReceiptBody).
        MessagesController.Send(db, request.RecipientUserId, "You got a gift!",
            $"{me.DisplayName} (@{me.Username}) gifted you {robux:N0} Robux." + (message is null ? "" : $"\n\n\"{GiftMessage(message)}\"") + $"\n\nGift ID: {sent.Id}");
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return Done(request.RecipientUserId);
    }

    // The preset messages' English text (Feature.GiftingProducts), for the recipient's inbox.
    static string GiftMessage(string key) => key switch
    {
        "Message.Gifting.GiftMessage2" => "Happy birthday! Enjoy your Robux gift!",
        "Message.Gifting.GiftMessage3" => "Congratulations! Here’s some Robux!",
        "Message.Gifting.GiftMessage4" => "Thank you! Have some Robux, on me.",
        "Message.Gifting.GiftMessage5" => "Get well soon! Enjoy your Robux.",
        _ => "Enjoy your Robux!",
    };

    // The bundle follows providerPayload.checkoutUrl. The gift is already delivered, so it goes to the recipient's profile.
    object Done(long recipientId) => new { providerPayload = new { checkoutUrl = $"/users/{recipientId}/profile" }, failureReason = (string?)null };

    // Anything without a checkoutUrl shows the bundle's error dialog (BlockedReceiverGiftLimitExceeded: "Gift limit reached").
    static Refusal Failed(string reason) => new(null, reason);
    public record Refusal(object? ProviderPayload, string FailureReason);
}
