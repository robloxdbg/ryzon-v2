using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;
using Rbx.Api.Controllers;

namespace Rbx.Api.Site;

// In-experience purchases: game passes and developer products, bought with Robux from the game's purchase prompt.
//
// The creator defines them on the Creator Hub (CreatorStore, ExperienceData.GamePasses / DeveloperProducts); their ids are
// universeId * 100000 + n (developer products from + 50000), so an id names its game. The 0.742 player buys a pass with
// POST game-passes/v1/game-passes/{id}/purchase (or economy v1/purchases/products/{id}) and a product with
// POST developer-products/v1/developer-products/{id}/purchase. A pass is owned from then on (game_pass_owners). A product
// purchase is a receipt (product_receipts) that the game server hands to the game's MarketplaceService.ProcessReceipt and
// completes only once the game answers PurchaseGranted, so a crash or a failed grant retries it, as on Roblox.
// The creator's share is held as Pending Robux like a catalog sale. The game server reads ownership and receipts through
// the /_h/gamejoin/v1 endpoints at the end (game server machine only).
public static class GameProducts
{
    public const long Span = 100_000, ProductOffset = 50_000;
    public static long UniverseOf(long id) => id / Span;
    public static bool IsPassId(long id) => id > Span && id % Span is > 0 and < ProductOffset;
    public static bool IsProductId(long id) => id > Span && id % Span > ProductOffset;

    public static Product? Pass(CreatorStore store, long id) =>
        IsPassId(id) ? store.Read(UniverseOf(id)).GamePasses.FirstOrDefault(p => p.Id == id) : null;
    public static Product? DevProduct(CreatorStore store, long id) =>
        IsProductId(id) ? store.Read(UniverseOf(id)).DeveloperProducts.FirstOrDefault(p => p.Id == id) : null;

    static int _ensured;
    // The tables come with the GamePurchases migration; this also makes them where migrations don't run on startup.
    public static async Task EnsureAsync(AppDb db)
    {
        if (Volatile.Read(ref _ensured) == 1) return;
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS game_pass_owners ("UserId" bigint NOT NULL REFERENCES users ("Id") ON DELETE CASCADE,
                "GamePassId" bigint NOT NULL, "UniverseId" bigint NOT NULL, "PricePaid" bigint NOT NULL,
                "PurchasedAt" timestamp with time zone NOT NULL DEFAULT now(), PRIMARY KEY ("UserId", "GamePassId"));
            CREATE TABLE IF NOT EXISTS product_receipts ("Id" uuid PRIMARY KEY, "UserId" bigint NOT NULL REFERENCES users ("Id") ON DELETE CASCADE,
                "ProductId" bigint NOT NULL, "UniverseId" bigint NOT NULL, "PlaceId" bigint NOT NULL, "PricePaid" bigint NOT NULL,
                "CreatedAt" timestamp with time zone NOT NULL DEFAULT now(), "CompletedAt" timestamp with time zone NULL);
            CREATE INDEX IF NOT EXISTS "IX_product_receipts_pending" ON product_receipts ("UniverseId", "UserId") WHERE "CompletedAt" IS NULL;
            """);
        Volatile.Write(ref _ensured, 1);
    }

    public static async Task<HashSet<long>> OwnedPassesAsync(AppDb db, long userId, IReadOnlyCollection<long> passIds)
    {
        if (passIds.Count == 0) return [];
        await EnsureAsync(db);
        var ids = passIds.ToArray();
        var owned = await db.Database.SqlQuery<long>($"""SELECT "GamePassId" AS "Value" FROM game_pass_owners WHERE "UserId" = {userId} AND "GamePassId" = ANY({ids})""").ToListAsync();
        return owned.ToHashSet();
    }
}

[ApiController]
public class GamePurchasesController(AppDb db, CreatorStore store, GameJobs jobs, Microsoft.Extensions.Options.IOptions<EconomyOptions> econ, EngineHost engine) : ControllerBase
{
    // A player may have this many developer product purchases the game hasn't granted yet (Roblox's PendingProductsLimitExceeded).
    const int MaxPendingReceipts = 20;

    // None for a private experience this caller may not see; its players keep their passes and purchases.
    async Task<Experience?> Game(long universeId) =>
        await db.Experiences.AsNoTracking().FirstOrDefaultAsync(e => e.Id == universeId) is { } e && await PlacePermissions.CanSee(HttpContext, db, e) ? e : null;

    async Task<object> CreatorOf(Experience game)
    {
        static Dictionary<string, object> Of(long id, string name, string type, long target, bool verified) =>
            new() { ["Id"] = id, ["Name"] = name, ["CreatorType"] = type, ["CreatorTargetId"] = target, ["HasVerifiedBadge"] = verified };
        if (game.CreatorType == CreatorType.Group)
        {
            var g = await db.Groups.AsNoTracking().Where(x => x.Id == game.CreatorTargetId).Select(x => new { x.Name, x.OwnerId }).FirstOrDefaultAsync();
            return Of(g?.OwnerId ?? 0, g?.Name ?? "", "Group", game.CreatorTargetId, false);
        }
        var u = await db.Users.AsNoTracking().Where(x => x.Id == game.CreatorTargetId).Select(x => new { x.Username, x.HasVerifiedBadge }).FirstOrDefaultAsync();
        return Of(game.CreatorTargetId, u?.Username ?? "", "User", game.CreatorTargetId, u?.HasVerifiedBadge ?? false);
    }

    // MarketplaceService:GetProductInfo's table (PascalCase, as the engine returns it) plus the camelCase names the
    // newer list endpoints use.
    // Dictionaries keep both spellings: the camelCase policy makes them collide in an object.
    async Task<object> Info(Product p, Experience game, string productType)
    {
        long? price = p.ForSale ? p.Price : null;
        return new Dictionary<string, object?>
        {
            ["TargetId"] = p.Id, ["ProductType"] = productType, ["AssetId"] = 0, ["ProductId"] = p.Id, ["Name"] = p.Name, ["Description"] = p.Description,
            ["AssetTypeId"] = 0, ["Creator"] = await CreatorOf(game), ["IconImageAssetId"] = p.IconAssetId ?? 0, ["Created"] = p.Created, ["Updated"] = p.Created,
            ["PriceInRobux"] = price, ["PremiumPriceInRobux"] = null, ["Sales"] = 0, ["IsNew"] = false,
            ["IsForSale"] = p.ForSale, ["IsPublicDomain"] = false, ["IsLimited"] = false, ["IsLimitedUnique"] = false, ["Remaining"] = null,
            ["MinimumMembershipLevel"] = 0, ["ContentRatingTypeId"] = 0,
            ["id"] = p.Id, ["productId"] = p.Id, ["name"] = p.Name, ["displayName"] = p.Name, ["description"] = p.Description, ["displayDescription"] = p.Description,
            ["price"] = price, ["priceInRobux"] = price, ["isForSale"] = p.ForSale, ["iconImageAssetId"] = p.IconAssetId ?? 0, ["universeId"] = game.Id,
        };
    }

    [HttpGet("/_h/apis/game-passes/v1/game-passes/{id:long}/product-info")]
    [HttpGet("/_h/economy/v1/game-pass/{id:long}/game-pass-product-info")]
    [HttpGet("/_h/apis/game-passes/v1/game-passes/{id:long}/details")]
    public async Task<IActionResult> PassInfo(long id) =>
        GameProducts.Pass(store, id) is { } p && await Game(GameProducts.UniverseOf(id)) is { } game
            ? Ok(await Info(p, game, "Game Pass")) : NotFound(new { errors = new[] { new { code = 1, message = "The game pass does not exist." } } });

    [HttpGet("/_h/apis/developer-products/v1/developer-products/{id:long}/details")]
    [HttpGet("/_h/apis/developer-products/v2/developer-products/{id:long}/details")]
    [HttpGet("/_h/apis/v2/developer-products/{id:long}/details")]
    public async Task<IActionResult> ProductInfo(long id) =>
        GameProducts.DevProduct(store, id) is { } p && await Game(GameProducts.UniverseOf(id)) is { } game
            ? Ok(await Info(p, game, "Developer Product")) : NotFound(new { errors = new[] { new { code = 1, message = "The developer product does not exist." } } });

    static long? Field(JsonElement body, string name) =>
        body.ValueKind == JsonValueKind.Object && body.TryGetProperty(name, out var v) ? JsonIds.Id(v) : null;

    async Task<JsonElement> Body()
    {
        try { return Request.ContentLength is > 0 || Request.Headers.TransferEncoding.Count > 0 ? (await JsonDocument.ParseAsync(Request.Body)).RootElement : default; }
        catch (JsonException) { return default; }
    }

    // Charges the buyer and holds the creator's share as Pending Robux. Inside the caller's transaction.
    async Task<bool> ChargeAsync(long buyerId, Experience game, long charge, string description)
    {
        if (charge <= 0) return true;
        var debited = await db.Users.Where(u => u.Id == buyerId && u.Robux >= charge).ExecuteUpdateAsync(s => s.SetProperty(u => u.Robux, u => u.Robux - charge));
        if (debited == 0) return false;
        db.Transactions.Add(new Transaction { UserId = buyerId, Kind = TransactionKind.Purchase, Description = description, Amount = -charge,
            CounterpartyUserId = game.CreatorType == CreatorType.User ? game.CreatorTargetId : null,
            CounterpartyGroupId = game.CreatorType == CreatorType.Group ? game.CreatorTargetId : null });
        var payout = (long)Math.Floor(charge * econ.Value.CreatorShare);
        if (payout > 0 && game.CreatorType == CreatorType.User && await db.Users.AnyAsync(u => u.Id == game.CreatorTargetId))
        {
            var sale = new Transaction { UserId = game.CreatorTargetId, Kind = TransactionKind.Sale, Description = description, Amount = payout, CounterpartyUserId = buyerId };
            db.Transactions.Add(sale);
            Economy.PendingRobux.Add(db, payout, buyerId, null, userId: game.CreatorTargetId, tx: sale);
        }
        else if (payout > 0 && game.CreatorType == CreatorType.Group && await db.Groups.AnyAsync(g => g.Id == game.CreatorTargetId))
            Economy.PendingRobux.Add(db, payout, buyerId, null, groupId: game.CreatorTargetId);
        return true;
    }

    bool IsCreator(Experience game, long userId) => game.CreatorType == CreatorType.User && game.CreatorTargetId == userId;

    async Task<long> Balance(long userId) => await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.Robux).FirstAsync();

    // The game page's Store tab. Its Passes section (GamePassLazyLoading.js) loads ready-made cards from
    // /Games/GetGamePassesInnerPartial; the markup is Roblox's own (reference/captures/game-store/GetGamePassesInnerPartial.html),
    // filled with this experience's passes. The Buy button's data-product-id is the pass id, which the purchase endpoints take.
    [HttpGet("/Games/GetGamePassesInnerPartial")]
    [HttpGet("/_h/www/Games/GetGamePassesInnerPartial")]
    public async Task<IActionResult> PassCards([FromQuery] long placeId, [FromQuery] int startIndex = 0, [FromQuery] int maxRows = 50)
    {
        var game = await db.Experiences.AsNoTracking().FirstOrDefaultAsync(e => e.RootPlaceId == placeId)
            ?? (store.Shared().SubPlaces.TryGetValue(placeId, out var universe) ? await db.Experiences.AsNoTracking().FirstOrDefaultAsync(e => e.Id == universe) : null);
        if (game is null || !await PlacePermissions.CanSee(HttpContext, db, game)) return Content("", "text/html; charset=utf-8");
        var passes = store.Read(game.Id).GamePasses.Where(p => p.ForSale).OrderBy(p => p.Id).Skip(Math.Max(0, startIndex)).Take(Math.Clamp(maxRows, 1, 200)).ToList();
        var owned = HttpContext.CurrentUserOrNull() is { } me ? await GameProducts.OwnedPassesAsync(db, me.Id, passes.Select(p => p.Id).ToArray()) : [];
        var seller = await CreatorOf(game) as Dictionary<string, object>;
        var sellerName = seller?["Name"] as string ?? "";
        var sellerId = game.CreatorType == CreatorType.User ? game.CreatorTargetId : 0;
        static string H(string? s) => System.Net.WebUtility.HtmlEncode(s ?? "");
        static string Slug(string name) { var x = System.Text.RegularExpressions.Regex.Replace(name, "[^A-Za-z0-9]+", "-").Trim('-'); return x.Length == 0 ? "unnamed" : x; }
        var html = new System.Text.StringBuilder();
        foreach (var p in passes)
        {
            var icon = p.IconFile is { } f ? "/game-media/" + f : "/thumbs/default/game-icon.png";
            var footer = owned.Contains(p.Id)
                ? "<span class=\"text-label\">Owned</span>"
                : $"""
                            <button class="PurchaseButton btn-buy-md btn-full-width rbx-gear-passes-purchase"
                                data-item-id="{p.Id}" data-item-name="{H(p.Name)}"
                                data-product-id="{p.Id}" data-expected-price="{p.Price}"
                                data-asset-type="Game Pass" data-bc-requirement=""
                                data-expected-seller-id="{sellerId}" data-seller-name="{H(sellerName)}"
                                data-expected-currency="1" data-discount-information="">
                                <span>Buy</span>
                            </button>
            """;
            html.Append($"""
                    <li class="list-item real-game-pass">
                        <div class="store-card">
                            <a href="/game-pass/{p.Id}/{Slug(p.Name)}" class="gear-passes-asset" ><img  class='' src='{H(icon)}'/></a>
                    <div class="store-card-caption">
                        <div class="text-overflow store-card-name" title="{H(p.Name)}">
                            {H(p.Name)}
                        </div>

                        <div class="store-card-price">
                            <span class="icon-robux-16x16"></span>
                            <span class="text-robux">{p.Price}</span>
                        </div>

                        <div class="store-card-footer">
                {footer}
                                </div>
                            </div>
                        </div>
                    </li>

            """);
        }
        Response.Headers.CacheControl = "no-cache";
        return Content(html.ToString(), "text/html; charset=utf-8");
    }

    // The Store tab's Developer Products row (GameStore.js) reads these PascalCase fields; it drops a product without a price.
    [HttpGet("/_h/apis/experience-store/v1/universes/{universeId:long}/store")]
    public async Task<object> StoreProducts(long universeId)
    {
        var game = await Game(universeId);
        var list = game is null ? [] : store.Read(universeId).DeveloperProducts.Where(p => p.ForSale).OrderBy(p => p.Id).ToList();
        return new
        {
            nextPageCursor = "",
            developerProducts = list.Select(p => new Dictionary<string, object?>
            {
                ["ProductId"] = p.Id, ["DeveloperProductId"] = p.Id, ["Name"] = p.Name, ["displayName"] = p.Name, ["Description"] = p.Description,
                ["displayDescription"] = p.Description, ["PriceInRobux"] = p.Price, ["IconImageAssetId"] = p.IconAssetId, ["PriceDiscountDetails"] = null,
            }),
        };
    }

    [HttpPost("/_h/apis/game-passes/v1/game-passes/{id:long}/purchase")]
    public async Task<object> BuyPass(long id)
    {
        var body = await Body();
        return await BuyPassAsync(HttpContext, id, Field(body, "expectedPrice"));
    }

    // Also reached from economy v1/purchases/products/{id} (InventoryController) when the id is a game pass.
    [NonAction]
    public async Task<object> BuyPassAsync(HttpContext ctx, long id, long? expectedPrice)
    {
        var me = ctx.RequireUser();
        await GameProducts.EnsureAsync(db);
        var pass = GameProducts.Pass(store, id) ?? throw ApiException.NotFound("The game pass does not exist.");
        var game = await Game(GameProducts.UniverseOf(id)) ?? throw ApiException.NotFound("The game pass does not exist.");
        object Result(bool ok, string reason, long price) => new
        {
            purchased = ok, reason, productId = id, price, statusCode = ok ? 200 : 500, title = ok ? "Purchase completed" : "Purchase failed",
            errorMsg = ok ? "" : reason, showDivId = ok ? "CompletedPurchase" : "TransactionFailureView", shortfallPrice = 0,
            expectedPrice = pass.Price, expectedSellerName = game.Name, assetName = pass.Name, assetType = "Game Pass", transactionVerb = "bought",
        };
        if (!pass.ForSale) return Result(false, "NotForSale", pass.Price);
        if (expectedPrice is { } asked && asked != pass.Price) return Result(false, "PriceChanged", pass.Price);
        await Privacy.EnsureCanSpend(db, me.Id);
        var charge = IsCreator(game, me.Id) ? 0 : pass.Price;

        await using var t = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(724996233, {(int)(me.Id % int.MaxValue)})");
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO game_pass_owners ("UserId", "GamePassId", "UniverseId", "PricePaid") VALUES ({me.Id}, {id}, {game.Id}, {charge})
            ON CONFLICT DO NOTHING
            """);
        if (inserted == 0) { await t.RollbackAsync(); return Result(false, "AlreadyOwned", pass.Price); }
        if (!await ChargeAsync(me.Id, game, charge, $"{pass.Name} ({game.Name})"))
        {
            await t.RollbackAsync();
            return Result(false, "InsufficientFunds", pass.Price);
        }
        await db.SaveChangesAsync();
        await t.CommitAsync();
        return Result(true, "Success", charge);
    }

    [HttpPost("/_h/apis/developer-products/v1/developer-products/{id:long}/purchase")]
    public async Task<object> BuyProduct(long id)
    {
        var me = HttpContext.RequireUser();
        await GameProducts.EnsureAsync(db);
        var body = await Body();
        var product = GameProducts.DevProduct(store, id) ?? throw ApiException.NotFound("The developer product does not exist.");
        var game = await Game(GameProducts.UniverseOf(id)) ?? throw ApiException.NotFound("The developer product does not exist.");
        object Failed(string reason) => new { purchased = false, success = false, productId = id, price = product.Price, reason, errorMsg = reason };
        if (!product.ForSale) return Failed("NotForSale");
        if (Field(body, "expectedPrice") is { } asked && asked != product.Price) return Failed("PriceChanged");
        await Privacy.EnsureCanSpend(db, me.Id);
        var placeId = Field(body, "placeId") is { } p && p > 0 ? p : game.RootPlaceId;
        var charge = IsCreator(game, me.Id) ? 0 : product.Price;

        await using var t = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(724996233, {(int)(me.Id % int.MaxValue)})");
        var pending = await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM product_receipts WHERE "UniverseId" = {game.Id} AND "UserId" = {me.Id} AND "CompletedAt" IS NULL""").FirstAsync();
        if (pending >= MaxPendingReceipts) { await t.RollbackAsync(); return Failed("PendingProductsLimitExceeded"); }
        if (!await ChargeAsync(me.Id, game, charge, $"{product.Name} ({game.Name})")) { await t.RollbackAsync(); return Failed("InsufficientFunds"); }
        var receipt = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO product_receipts ("Id", "UserId", "ProductId", "UniverseId", "PlaceId", "PricePaid") VALUES ({receipt}, {me.Id}, {id}, {game.Id}, {placeId}, {charge})
            """);
        await db.SaveChangesAsync();
        await t.CommitAsync();
        return new { purchased = true, success = true, productId = id, price = charge, receipt = receipt.ToString(), reason = "Success" };
    }

    // ---- Ownership (the engine's UserOwnsGamePassAsync and the experience page's store) ----

    [HttpGet("/_h/inventory/v1/users/{userId:long}/items/gamepass/{passId:long}")]
    [HttpGet("/_h/inventory/v1/users/{userId:long}/items/1/{passId:long}")]
    public async Task<object> OwnsPass(long userId, long passId)
    {
        var owned = GameProducts.Pass(store, passId) is { } p && (HttpContext.CurrentUserOrNull()?.Id == userId || await Game(GameProducts.UniverseOf(passId)) is not null) && (await GameProducts.OwnedPassesAsync(db, userId, [passId])).Contains(passId);
        var data = owned ? new object[] { new { type = "GamePass", id = passId, name = GameProducts.Pass(store, passId)!.Name, instanceId = (long?)null } } : [];
        return new { previousPageCursor = (string?)null, nextPageCursor = (string?)null, data };
    }

    [HttpGet("/_h/inventory/v1/users/{userId:long}/items/gamepass/{passId:long}/is-owned")]
    public async Task<bool> PassIsOwned(long userId, long passId) =>
        (await GameProducts.OwnedPassesAsync(db, userId, [passId])).Contains(passId);

    // ---- Game server (the RCC's MarketplaceService) ----

    public record PortRequest(int Port);
    public record OwnedRequest(int Port, long UserId, long[] GamePassIds);
    public record ReceiptsRequest(int Port, long[] UserIds);
    public record CompleteRequest(int Port, Guid ReceiptId);

    async Task<long?> JobUniverse(int port)
    {
        if (!GameServerCaller.Is(HttpContext) || jobs.ByPort(port) is not { } job) return null;
        var owning = store.Shared().SubPlaces.GetValueOrDefault(job.PlaceId);
        return owning != 0 ? owning : await db.Experiences.AsNoTracking().Where(e => e.RootPlaceId == job.PlaceId).Select(e => (long?)e.Id).FirstOrDefaultAsync();
    }

    [HttpPost("/_h/gamejoin/v1/game-passes/owned")]
    public async Task<IActionResult> ServerOwned(OwnedRequest req)
    {
        if (!GameServerCaller.Is(HttpContext)) return NotFound();
        if (jobs.ByPort(req.Port) is null) return Ok(new { owned = Array.Empty<long>(), error = "This server is not a known game server." });
        var owned = await GameProducts.OwnedPassesAsync(db, req.UserId, (req.GamePassIds ?? []).Take(100).ToArray());
        return Ok(new { owned });
    }

    public record PendingReceipt(Guid Id, long UserId, long ProductId, long PlaceId, long PricePaid);

    [HttpPost("/_h/gamejoin/v1/receipts/pending")]
    public async Task<IActionResult> ServerPendingReceipts(ReceiptsRequest req)
    {
        if (!GameServerCaller.Is(HttpContext)) return NotFound();
        if (await JobUniverse(req.Port) is not long universe) return Ok(new { receipts = Array.Empty<object>() });
        await GameProducts.EnsureAsync(db);
        var users = (req.UserIds ?? []).Take(200).ToArray();
        var rows = await db.Database.SqlQuery<PendingReceipt>($"""
            SELECT "Id", "UserId", "ProductId", "PlaceId", "PricePaid" FROM product_receipts
            WHERE "UniverseId" = {universe} AND "UserId" = ANY({users}) AND "CompletedAt" IS NULL ORDER BY "CreatedAt" LIMIT 200
            """).ToListAsync();
        return Ok(new { receipts = rows.Select(r => new { id = r.Id.ToString(), userId = r.UserId, productId = r.ProductId, placeId = r.PlaceId, price = r.PricePaid }) });
    }

    [HttpGet("/marketplace/game-pass-product-info")]
    public async Task<IActionResult> EnginePassInfo([FromQuery] long gamePassId) => engine.Authorized(Request) ? EngineJson.Keep(await PassInfo(gamePassId)) : NotFound();

    [HttpGet("/marketplace/productDetails")]
    public async Task<IActionResult> EngineProductInfo([FromQuery] long productId) => engine.Authorized(Request) ? EngineJson.Keep(await ProductInfo(productId)) : NotFound();

    async Task<long?> UniverseOfPlace(long placeId)
    {
        var owning = store.Shared().SubPlaces.GetValueOrDefault(placeId);
        return owning != 0 ? owning : await db.Experiences.AsNoTracking().Where(e => e.RootPlaceId == placeId).Select(e => (long?)e.Id).FirstOrDefaultAsync();
    }

    [HttpGet("/gametransactions/getpendingtransactions")]
    public async Task<IActionResult> EnginePendingReceipts([FromQuery] long placeId, [FromQuery] long playerId)
    {
        if (!engine.Authorized(Request)) return NotFound();
        if (await UniverseOfPlace(placeId) is not long universe) return EngineJson.Of(Array.Empty<object>());
        await GameProducts.EnsureAsync(db);
        var rows = await db.Database.SqlQuery<PendingReceipt>($"""
            SELECT "Id", "UserId", "ProductId", "PlaceId", "PricePaid" FROM product_receipts
            WHERE "UniverseId" = {universe} AND "UserId" = {playerId} AND "CompletedAt" IS NULL ORDER BY "CreatedAt" LIMIT 50
            """).ToListAsync();
        return EngineJson.Of(rows.Select(r => new
        {
            receipt = r.Id.ToString(),
            actionArgs = new object[]
            {
                new { Key = "productId", Value = r.ProductId },
                new { Key = "unitPrice", Value = r.PricePaid },
                new { Key = "placeId", Value = r.PlaceId },
            },
        }));
    }

    [HttpPost("/gametransactions/settransactionstatuscomplete")]
    public async Task<IActionResult> EngineCompleteReceipt()
    {
        if (!engine.Authorized(Request)) return NotFound();
        var form = (Request.HasFormContentType ? await Request.ReadFormAsync() : Microsoft.AspNetCore.Http.FormCollection.Empty);
        if (!Guid.TryParse(form["receipt"].ToString(), out var receipt)) return BadRequest();
        if (!long.TryParse(Request.Headers["Roblox-Place-Id"].ToString(), out var placeId) || await UniverseOfPlace(placeId) is not long universe)
            return BadRequest();
        await GameProducts.EnsureAsync(db);
        var n = await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE product_receipts SET "CompletedAt" = now() WHERE "Id" = {receipt} AND "UniverseId" = {universe} AND "CompletedAt" IS NULL
            """);
        return Ok(new { completed = n > 0 });
    }

    [HttpPost("/_h/gamejoin/v1/receipts/complete")]
    public async Task<IActionResult> ServerCompleteReceipt(CompleteRequest req)
    {
        if (!GameServerCaller.Is(HttpContext)) return NotFound();
        if (await JobUniverse(req.Port) is not long universe) return Ok(new { completed = false });
        await GameProducts.EnsureAsync(db);
        var n = await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE product_receipts SET "CompletedAt" = now() WHERE "Id" = {req.ReceiptId} AND "UniverseId" = {universe} AND "CompletedAt" IS NULL
            """);
        return Ok(new { completed = n > 0 });
    }
}
