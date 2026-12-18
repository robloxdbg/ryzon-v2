using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// The 2021 theme: the archived 2021 pages, run with their own scripts and stylesheets (pages/archived-static, served by
// CdnController) and filled from this server. Someone picks it on /themes; everyone else keeps the current site. Pages
// with no 2021 original fall through to the current ones.
public static partial class Theme2021
{
    const string CookieName = "rz_theme";
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string?> Captures = new();

    // Live updates are a signed-in script the signed-out captures never loaded; the pages only subscribe to it.
    // There is no live-update service here. Chat is told about new messages by asking every few seconds instead.
    const string RealTimeStub = """
        <script>window.Roblox=window.Roblox||{};(function(){var seen=null,handler=null;
        function look(){fetch('/_h/chat/v2/get-user-conversations?pageNumber=1&pageSize=30',{credentials:'same-origin'}).then(function(r){return r.ok?r.json():null}).then(function(rows){if(!rows)return;
        var now={};rows.forEach(function(c){now[c.id]=c.lastUpdated;if(seen&&seen[c.id]!==c.lastUpdated)handler({Type:seen[c.id]?'NewMessage':'NewConversation',ConversationId:c.id})});seen=now}).catch(function(){})}
        Roblox.RealTime={Factory:{GetClient:function(){return{Subscribe:function(name,f){if(name==='ChatNotifications'&&!handler){handler=f;look();setInterval(look,4000)}},
        Unsubscribe:function(){},SubscribeToConnectionEvents:function(){},IsConnected:function(){return false}}}}}})();</script>
        """;

    // Some 2021 scripts spell Roblox's hosts out in full; those calls belong to this site.
    const string HostShim = "<link rel=\"icon\" href=\"/brand/favicon.png\"><script>(function(){function u(a){return typeof a==='string'?a.replace(/^https?:\\/\\/([a-z0-9-]+)\\.roblox\\.com\\//,function(m,h){return h==='www'?'/':'/_h/'+h+'/'}):a}"
        + "var o=XMLHttpRequest.prototype.open;XMLHttpRequest.prototype.open=function(m,a){arguments[1]=u(a);return o.apply(this,arguments)};"
        + "var f=window.fetch;window.fetch=function(a,i){return f.call(this,u(a),i)}})();</script>";


    const string PlainPicture = "/thumbs/default/game-icon.png";

    const string Branding = "<style>"
        + ".icon-logo{background-image:url(/brand/classic-wordmark.png)!important;background-size:contain!important;background-repeat:no-repeat!important;background-position:left center!important}"
        + ".icon-logo-r{background-image:url(/brand/system-mark-white.png)!important;background-size:contain!important;background-repeat:no-repeat!important;background-position:center!important}"
        + ".light-theme .icon-logo-r{filter:brightness(0)}"
        + ".rbx-header .navbar-header .icon-logo-r{display:inline-block!important;width:30px!important;height:30px!important}"
        + "@media(min-width:1688px){.rbx-header .navbar-header .icon-logo-r{display:none!important}}.rbx-header .navbar-brand{white-space:nowrap}"
        + ".profile-header .header-title .rz-staff-badge{display:block;flex-shrink:0;width:28px;height:28px;margin-right:8px;background:url(/brand/system-mark-white.png) center/contain no-repeat}.light-theme .rz-staff-badge{filter:brightness(0)}"
        + "@media(max-width:543px){.chat-container{display:block!important}.chat-container .chat-header-label{display:block;width:calc(100% - 48px)}.dialogs-minimize{display:none!important}}"
        // signed out: this site's wordmark, no Facebook sign-in, and no arbitration clause it does not have
        + ".text-logo{background-image:url(/brand/classic-wordmark.png)!important;background-size:contain!important;background-repeat:no-repeat!important;background-position:center!important}"
        + ".fb-button,.social-login,.divider-text-container,#SocialIdentitiesInformation{display:none!important}"
        + ".signup-container .legal-text-container{clear:both!important;position:static!important;padding:12px 0!important;margin:0!important;height:auto!important;line-height:1.4!important}.signup-container .legal-text-container *:not(.terms-agreement){display:none!important}"
        + ".signup-container .terms-agreement{display:block!important;position:static!important;clear:both!important;font-size:0!important}.signup-container .terms-agreement::after{content:'By clicking Sign Up, you agree to the Terms of Use and Privacy Policy.';display:block;font-size:12px;line-height:16px;padding-top:8px}"
        // the trade window: without a width the inventories push the offer panel underneath
        + "#trades-container .trade-request-window .inventory-panel-holder{width:595px!important}"
        + "#trades-container .inventory-panel-holder>*,#trades-container .inventory-panel-holder .trade-inventory-panel{width:100%!important;max-width:575px!important}"
        + ".abp,.rbx-ads,[class*=abp-spacer],#Leaderboard-Abp,#Skyscraper-Abp-Left,#Skyscraper-Abp-Right,[class*=cookie-banner],#cookie-banner-wrapper{display:none!important}"
        + "@media(min-width:992px){.rbx-left-col,.rbx-left-col .rbx-scrollbar{width:175px!important}.rbx-left-col{display:block!important;top:40px}"
        + "#container-main{margin-left:175px!important;max-width:none!important}#container-main>.content{margin-left:auto!important;margin-right:auto!important;max-width:970px!important;padding-left:0!important;padding-right:0!important}#wrap>footer{clear:both!important;margin-left:175px!important;width:calc(100% - 175px)!important}}"
        + "</style>";

    // The shop menu as the 2021 script reads it (the current site's has another shape).
    const string ShopMenu = """
        {"defaultGearSubcategory":5,"defaultCategory":1,"defaultCategoryIdForRecommendedSearch":0,"robloxUserId":1,"robloxUserName":"Ryzon","defaultCurrency":0,"freeFilter":5,"customRobuxFilter":3,"robuxFilter":1,"allCategories":1,"gearSubcategory":5,"defaultSortType":0,"defaultSortAggregation":5,"defaultCreator":0,"categories":[{"category":"All","name":"All Items","categoryId":1,"assetTypeIds":[],"bundleTypeIds":[],"subcategories":[],"orderIndex":1,"isSearchable":true},{"category":"Collectibles","name":"Collectibles","categoryId":2,"assetTypeIds":[],"bundleTypeIds":[],"subcategories":[],"orderIndex":2,"isSearchable":true},{"category":"Clothing","name":"Clothing","categoryId":3,"assetTypeIds":[],"bundleTypeIds":[],"subcategories":[],"orderIndex":3,"isSearchable":true},{"category":"BodyParts","name":"Body Parts","categoryId":4,"assetTypeIds":[],"bundleTypeIds":[],"subcategories":[],"orderIndex":4,"isSearchable":true},{"category":"Gear","name":"Gear","categoryId":5,"assetTypeIds":[],"bundleTypeIds":[],"subcategories":[],"orderIndex":5,"isSearchable":true},{"category":"Accessories","name":"Accessories","categoryId":6,"assetTypeIds":[],"bundleTypeIds":[],"subcategories":[],"orderIndex":6,"isSearchable":true},{"category":"AvatarAnimations","name":"Animations","categoryId":7,"assetTypeIds":[],"bundleTypeIds":[],"subcategories":[],"orderIndex":7,"isSearchable":true}],"sortMenu":{"sortOptions":[{"sortType":0,"sortOrder":2,"name":"Relevance","isSelected":true},{"sortType":4,"sortOrder":2,"name":"Price (Low to High)","isSelected":false},{"sortType":5,"sortOrder":2,"name":"Price (High to Low)","isSelected":false},{"sortType":3,"sortOrder":2,"name":"Recently Updated","isSelected":false}],"sortAggregations":[{"sortAggregation":5,"name":"All Time","isSelected":true}]},"creatorFilters":[{"userId":0,"name":"All Creators","isSelected":true}],"priceFilters":[{"currencyType":0,"name":"Any Price"}],"genres":[{"genre":"All","name":"All Genres","isSelected":true}]}
        """;

    public static void Use(WebApplication app) => app.Use(async (HttpContext ctx, RequestDelegate next) =>
    {
        var file = new[] { "/cdn", "/brand", "/css", "/js", "/images", "/pages" }.Any(p => ctx.Request.Path.StartsWithSegments(p));
        if (!file && SettingsPath(ctx.Request.Path.Value ?? "") && ctx.CurrentUserOrNull() is { } asker && Chosen(ctx) && await SettingsCompat(ctx, asker.Id)) return;
        if (HttpMethods.IsGet(ctx.Request.Method) && !file && await TryServe(ctx)) return;
        if (HttpMethods.IsPost(ctx.Request.Method) && ctx.Request.Path == "/_h/catalog/v1/catalog/items/details" && Chosen(ctx))
        {
            await WithoutFalseResales(ctx, next);
            return;
        }
        if (HttpMethods.IsPost(ctx.Request.Method) && ctx.Request.Path.StartsWithSegments("/_h/economy/v1/purchases/products") && Chosen(ctx))
        {
            await PurchaseReply(ctx, next);
            return;
        }
        if (HttpMethods.IsPost(ctx.Request.Method) && ctx.Request.Path == "/home/updatestatus" && Chosen(ctx) && ctx.CurrentUserOrNull() is { } poster)
        {
            var form = ctx.Request.HasFormContentType ? await ctx.Request.ReadFormAsync() : null;
            var text = (form?["status"].ToString() ?? "").Trim();
            if (text.Length > 254) text = text[..254];
            text = ChatFilter.Apply(text, ctx.RequestServices.GetRequiredService<PlatformConfig>().ChatBlockedTerms);
            await ctx.RequestServices.GetRequiredService<AppDb>().Users.Where(u => u.Id == poster.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.Status, text));
            await ctx.Response.WriteAsJsonAsync(new { success = true, message = text });
            return;
        }
        if (HttpMethods.IsGet(ctx.Request.Method) && ctx.Request.Path == "/_h/catalog/v1/search/items" && Chosen(ctx)) ctx.Items["rz2021"] = true;
        if (HttpMethods.IsGet(ctx.Request.Method) && IsPageVisit(ctx) && ctx.CurrentUserOrNull() is not null && Chosen(ctx))
        {
            await MissingPage(ctx, next);
            return;
        }
        await next(ctx);
    });

    static bool IsPageVisit(HttpContext ctx) => ctx.Request.Headers.Accept.ToString().Contains("text/html", StringComparison.Ordinal)
        && !new[] { "/_h", "/cdn", "/brand", "/api", "/thumbs" }.Any(p => ctx.Request.Path.StartsWithSegments(p));

    // Whatever the current site cannot find is answered with the 2021 "page not found" screen.
    static async Task MissingPage(HttpContext ctx, RequestDelegate next)
    {
        var real = ctx.Response.Body;
        using var buffer = new MemoryStream();
        ctx.Response.Body = buffer;
        try { await next(ctx); }
        finally { ctx.Response.Body = real; }
        if (ctx.Response.StatusCode == StatusCodes.Status404NotFound && !ctx.Response.HasStarted)
        {
            ctx.Response.Headers.Clear();
            if (await TryServe(ctx, "notfound")) return;
        }
        buffer.Position = 0;
        await buffer.CopyToAsync(real);
    }

    static async Task PurchaseReply(HttpContext ctx, RequestDelegate next)
    {
        var real = ctx.Response.Body;
        using var buffer = new MemoryStream();
        ctx.Response.Body = buffer;
        try { await next(ctx); }
        finally { ctx.Response.Body = real; }
        var bytes = buffer.ToArray();
        System.Text.Json.Nodes.JsonNode? json = null;
        try { json = System.Text.Json.Nodes.JsonNode.Parse(bytes); }
        catch (System.Text.Json.JsonException) { }
        object? reply = null;
        if (json?["errors"]?[0]?["message"]?.GetValue<string>() is { } why)
            reply = new { statusCode = 500, showDivID = "TransactionFailureView", title = "Purchase Failed", errorMsg = System.Net.WebUtility.HtmlEncode(why) };
        else if (ctx.Response.StatusCode == 200 && json?["purchased"]?.GetValue<bool>() == true && long.TryParse(ctx.Request.Path.Value!.Split('/')[^1], out var id))
        {
            var db = ctx.RequestServices.GetRequiredService<AppDb>();
            if (await db.CatalogItems.AsNoTracking().SingleOrDefaultAsync(i => i.Id == id) is { } item)
            {
                var seller = (item.CreatorType == CreatorType.Group
                    ? await db.Groups.AsNoTracking().Where(g => g.Id == item.CreatorTargetId).Select(g => g.Name).SingleOrDefaultAsync()
                    : await db.Users.AsNoTracking().Where(u => u.Id == item.CreatorTargetId).Select(u => u.Username).SingleOrDefaultAsync()) ?? "";
                var type = TypeName(item, seller);
                reply = new { purchased = true, reason = "Success", assetId = id, productId = id, assetName = item.Name, assetType = type, assetTypeDisplayName = type,
                    assetIsWearable = true, currency = 1, price = json["price"]?.GetValue<long>() ?? 0, sellerName = seller, transactionVerb = "bought", isMultiPrivateSale = false };
            }
        }
        if (reply is not null)
        {
            ctx.Response.StatusCode = 200;
            bytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(reply);
            ctx.Response.ContentType = "application/json; charset=utf-8";
            ctx.Response.ContentLength = bytes.Length;
        }
        await real.WriteAsync(bytes);
    }

    static string TypeName(CatalogItem item, string creator)
    {
        var name = System.Text.Json.JsonSerializer.SerializeToNode(Rbx.Api.Controllers.CatalogController.Details(item, creator, DateTime.UtcNow, null, null),
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))?["assetTypeName"]?.GetValue<string>() ?? "Accessory";
        if (name == "TShirt") return "T-Shirt";
        return name.EndsWith("Accessory") && name.Length > "Accessory".Length ? name[..^"Accessory".Length] : name;
    }

    static bool Chosen(HttpContext ctx) => ThemeOf(ctx).GetAwaiter().GetResult() is not null;

    static readonly System.Collections.Concurrent.ConcurrentDictionary<long, (string? Theme, DateTime Until)> Themes = new();
    public static void Forget(long userId) => Themes.TryRemove(userId, out _);

    // "2021" or "2021-light" when the visitor's Website year is 2021, otherwise nothing.
    static async Task<string?> ThemeOf(HttpContext ctx)
    {
        // Only browsers get dressed: the game app and Studio say "Roblox" in their names and need the usual answers.
        if (ctx.Request.Headers.UserAgent.ToString().Contains("Roblox", StringComparison.OrdinalIgnoreCase)
            || ctx.Request.Headers.Authorization.Count > 0 || ctx.Request.Path.StartsWithSegments("/__admin")) return null;
        // The game's own domain serves the app and Studio's sign-in, never a website look.
        if (Infrastructure.ClientDomainMiddleware.MatchesHost(ctx.Request.Host.Host, ctx.RequestServices.GetRequiredService<IConfiguration>()["Site:ClientDomain"])) return null;
        if (ctx.CurrentUserOrNull() is not { } me) return WebsiteYear.Resolve(ctx, null) == 2021 ? "2021" : null;
        if (Themes.TryGetValue(me.Id, out var known) && known.Until > DateTime.UtcNow) return known.Theme;
        var settings = await ctx.RequestServices.GetRequiredService<AppDb>().Users.AsNoTracking().Where(u => u.Id == me.Id).Select(u => u.Settings).SingleAsync();
        string? theme = null;
        if (WebsiteYear.Resolve(ctx, settings) == 2021)
            theme = !string.IsNullOrWhiteSpace(settings) && System.Text.Json.Nodes.JsonNode.Parse(settings)?["themeType"]?.GetValue<string>() == "Dark" ? "2021" : "2021-light";
        if (Themes.Count > 20_000) Themes.Clear();
        Themes[me.Id] = (theme, DateTime.UtcNow.AddSeconds(20));
        return theme;
    }

    // The 2021 shop reads any lowestPrice as a resale and strikes the price through; only items with resellers keep it.
    static async Task WithoutFalseResales(HttpContext ctx, RequestDelegate next)
    {
        var real = ctx.Response.Body;
        using var buffer = new MemoryStream();
        ctx.Response.Body = buffer;
        try { await next(ctx); }
        finally { ctx.Response.Body = real; }
        var bytes = buffer.ToArray();
        if (ctx.Response.StatusCode == StatusCodes.Status200OK && System.Text.Json.Nodes.JsonNode.Parse(bytes) is { } json && json["data"] is System.Text.Json.Nodes.JsonArray rows)
        {
            var stock = rows.OfType<System.Text.Json.Nodes.JsonObject>().Where(r => r["itemRestrictions"] is System.Text.Json.Nodes.JsonArray a && a.Any(x => x?.GetValue<string>() == "Collectible"))
                .Select(r => r["id"]!.GetValue<long>()).ToList();
            var unique = stock.Count == 0 ? new HashSet<long>() : (await ctx.RequestServices.GetRequiredService<AppDb>().CatalogItems.AsNoTracking()
                .Where(i => stock.Contains(i.Id) && i.Limited == LimitedKind.LimitedUnique).Select(i => i.Id).ToListAsync()).ToHashSet();
            foreach (var row in rows.OfType<System.Text.Json.Nodes.JsonObject>())
            {
                if (row["hasResellers"]?.GetValue<bool>() != true) row.Remove("lowestPrice");
                // 2021 knew Limited and Limited U only; the stock-based collectibles wear those badges
                if (row["itemRestrictions"] is System.Text.Json.Nodes.JsonArray kinds && kinds.Any(x => x?.GetValue<string>() == "Collectible"))
                    row["itemRestrictions"] = new System.Text.Json.Nodes.JsonArray(unique.Contains(row["id"]!.GetValue<long>()) ? "LimitedUnique" : "Limited");
            }
            bytes = System.Text.Encoding.UTF8.GetBytes(json.ToJsonString());
            ctx.Response.ContentLength = bytes.Length;
        }
        await real.WriteAsync(bytes);
    }

    static async Task<bool> TryServe(HttpContext ctx, string? forced = null)
    {
        var path = ctx.Request.Path.Value ?? "/";
        if (path == "/themes") { ctx.Response.Redirect("/my/account?tab=preferences"); return true; }
        if (ctx.Request.Query["rz"] == "raw") return false;
        var theme = await ThemeOf(ctx);
        if (theme is "2021" or "2021-light" && ctx.CurrentUserOrNull() is null) return await Visitor(ctx, theme, path);
        if (theme is not ("2021" or "2021-light") || ctx.CurrentUserOrNull() is not { } me) return false;
        // The 2021 Discover page asks for its rows the old way, which the current site no longer answers.
        if (path == "/_h/games/v1/games/sorts") return await Json(ctx, new
        {
            sorts = new[] { ("Popular", "popular"), ("Top Rated", "rated"), ("Recently Updated", "updated") }.Select((s, i) => new
            {
                token = s.Item2, name = s.Item2, displayName = s.Item1, gameSetTypeId = i + 1, gameSetTargetId = (long?)null, timeOptionsAvailable = false,
                genreOptionsAvailable = false, numberOfRows = 1, contextCountryRegionId = 0,
            }),
            timeFilters = Array.Empty<object>(), genreFilters = Array.Empty<object>(),
        });
        if (path == "/_h/games/v1/games/list") return await Json(ctx, await GameList(ctx, ctx.Request.Query["model.sortToken"].ToString() is { Length: > 0 } token ? token : ctx.Request.Query["sortToken"].ToString()));
        // Calls the 2021 scripts make that the current site answers elsewhere, or not at all.
        var alias = path switch
        {
            "/_h/avatar/v1/avatar" => $"/_h/avatar/v1/users/{me.Id}/avatar", "/_h/accountinformation/v1/birthdate" => "/_h/users/v1/birthdate",
            "/_h/accountinformation/v1/gender" => "/_h/users/v1/gender", _ => null,
        };
        if (path.StartsWith("/_h/economy/v2/", StringComparison.Ordinal)) alias = path["/_h/economy".Length..] + ctx.Request.QueryString;
        // the 2021 Transactions page asks the economy host for its types and list; this site keeps those with the transaction records
        if (System.Text.RegularExpressions.Regex.Match(path, @"^/_h/economy/v2/users/(\d+)/(transaction-types|transactions)$") is { Success: true } tx)
            alias = $"/_h/apis/transaction-records/v1/users/{tx.Groups[1].Value}/{tx.Groups[2].Value}" + ctx.Request.QueryString;
        if (alias is not null) { ctx.Response.Redirect(alias); return true; }
        object? stub = path switch
        {
            "/usercheck/show-tos" => new { success = true, show = false },
            _ when path.StartsWith("/_h/catalog/v1/recommendations/") => new { data = Array.Empty<long>() },
            "/_h/accountsettings/v1/themes/types" => new { data = new[] { "Light", "Dark" } },
            "/_h/notifications/v2/notifications/get-settings" => new { notificationBandSettings = Array.Empty<object>(), optedOutNotificationSourceTypes = Array.Empty<string>(), optedOutReceiverDestinationTypes = Array.Empty<string>() },
            "/_h/auth/v1/social/connected-providers" => new { providers = Array.Empty<object>() },
            "/_h/auth/v1/xbox/connection" => new { hasConnectedXboxAccount = false },
            "/_h/accountsettings/v1/trade-privacy" => new { tradePrivacy = "All" },
            "/_h/accountsettings/v1/trade-value" => new { tradeValue = "None" },
            "/_h/accountsettings/v1/inventory-privacy" => new { inventoryPrivacy = "AllUsers" },
            "/_h/accountsettings/v1/content-restriction" => new { contentRestrictionLevel = "NoRestriction" },
            "/_h/auth/v1/security-prompt-parameters" or "/account/settings/account-restrictions" or "/account/settings/account-country"
                or "/account/settings/private-server-invite-privacy" or "/account/settings/follow-me-privacy" or "/account/settings/app-chat-privacy"
                or "/account/settings/game-chat-privacy" or "/account/settings/private-message-privacy" => new { },
            "/account/settings/settings-groups" => new[] { ("info", "Account Info"), ("security", "Security"), ("privacy", "Privacy"), ("billing", "Billing"), ("notifications", "Notifications") }
                .Select(t => new { suffix = t.Item1, title = t.Item2 }).ToArray(),
            "/_h/apis/universal-app-configuration/v1/behaviors/account-settings-ui/content" => new { displayBillingTab = true },
            "/account/settings/countries" => Array.Empty<object>(),
            "/_h/ads/v1/sponsored-pages" => new { data = Array.Empty<object>() },
            "/_h/accountinformation/v1/metadata" => new { isAllowedNotificationsEndpointDisabled = false, isAccountSettingsPolicyEnabled = false, isPhoneNumberEnabled = false, MaxUserDescriptionLength = 1000, isUserDescriptionEnabled = true, isUserBlockEndpointsUpdated = true },
            _ => null,
        };
        if (stub is not null) return await Json(ctx, stub);
        if (path.EndsWith("/v1/restrictions", StringComparison.Ordinal)) return await Json(ctx, new { restrictions = Array.Empty<object>() });
        if (path == "/_h/premiumfeatures/v1/products")
        {
            var only = ctx.Request.Query["typeName"].ToString();
            var usd = new { currencyType = "USD", currencyName = "USD", currencySymbol = "$" };
            var products = new[] { (80, 0.99m), (400, 4.99m), (800, 9.99m), (1700, 19.99m), (4500, 49.99m), (10000, 99.99m) }
                .Select((r, i) => (Kind: "Robux", Plan: "", r.Item1, Price: r.Item2, Id: 100 + i))
                .Concat(new[] { (150, 0m, "RyzonPlus"), (2000, 0m, "BoostPlus") }.Select((r, i) => (Kind: "Subscription", Plan: r.Item3, r.Item1, Price: r.Item2, Id: 200 + i)))
                .Where(x => only.Length == 0 || x.Kind.Equals(only, StringComparison.OrdinalIgnoreCase))
                .Select(x => new { productId = x.Id, name = x.Plan == "RyzonPlus" ? "Ryzon Plus" : x.Plan == "BoostPlus" ? "Boost Plus" : x.Item3 + " Robux", robuxAmount = x.Item3, premiumFeatureId = x.Id, premiumFeatureTypeName = x.Kind,
                    subscriptionTypeName = x.Plan, mobileProductId = "com.roblox.robux" + x.Id, price = new { amount = x.Price, currency = usd } });
            return await Json(ctx, new { products });
        }
        if (path.StartsWith("/_h/inventory/v1/users/", StringComparison.Ordinal) && ctx.Request.Query["assetType"] == "null")
        {
            ctx.Response.Redirect(path + ctx.Request.QueryString.Value!.Replace("assetType=null&", "").Replace("assetType=null", ""));
            return true;
        }
        if (Moved(ctx, path) is { } moved) { ctx.Response.Redirect(moved); return true; }
        if (path.StartsWith("/search/users/", StringComparison.Ordinal))
        {
            // the old people search, capitalised names and all
            var plainNames = new System.Text.Json.JsonSerializerOptions();
            object reply = path switch
            {
                "/search/users/metadata" => new { Keyword = ctx.Request.Query["keyword"].ToString(), MaxRows = 12, KeywordMinLength = 1, IsChatDisabledByPrivacySetting = false },
                "/search/users/results" => await People(ctx),
                _ => new { PlayerRelationships = new { }, PlayerPresences = new { } },
            };
            await ctx.Response.WriteAsJsonAsync(reply, plainNames);
            return true;
        }
        if (path == "/_h/billing/v1/toys/redeem/metadata") return await Json(ctx, new { howToRedeemToysCodeVideoId = "" });
        if (path == "/upgrades/giftcard.ashx") return await Json(ctx, await RedeemCode(ctx));
        if (path == "/upgrades/paymentmethods") { ctx.Response.Redirect("/redeem"); return true; }
        if (path == "/users/inventory/list-json")
        {
            // the old endpoint's names are capitalised
            await ctx.Response.WriteAsJsonAsync(await InventoryList(ctx, me.Id), new System.Text.Json.JsonSerializerOptions());
            return true;
        }
        // The avatar editor's Recent tab: what they own, newest first.
        if (path.StartsWith("/_h/avatar/v1/recent-items/", StringComparison.Ordinal))
        {
            var items = await ctx.RequestServices.GetRequiredService<AppDb>().UserAssets.AsNoTracking().Where(a => a.UserId == me.Id)
                .OrderByDescending(a => a.Id).Take(100).Select(a => new { a.Item.Id, a.Item.Name, a.Item.AssetTypeId }).ToListAsync();
            var rows = items.DistinctBy(i => i.Id).Select(i => new { id = i.Id, name = i.Name, type = "Asset", assetType = new { id = i.AssetTypeId, name = i.AssetTypeId.ToString() } }).ToList();
            return await Json(ctx, new { data = rows, total = rows.Count });
        }
        if (path == "/_h/catalog/v1/search/navigation-menu-items")
        {
            ctx.Response.ContentType = "application/json";
            await ctx.Response.WriteAsync(ShopMenu);
            return true;
        }

        string? capture;
        Match m;
        var db = ctx.RequestServices.GetRequiredService<AppDb>();
        if ((m = ProfilePath().Match(path)).Success) capture = "profile";
        else if ((m = GamePath().Match(path)).Success) capture = "game";
        else if ((m = ItemPath().Match(path)).Success)
        {
            capture = "item";
            if (long.TryParse(m.Groups[1].Value, out var asked) && await db.CatalogItems.AnyAsync(i => i.Id == asked && i.ItemType == ItemType.Bundle))
            { ctx.Response.Redirect($"/bundles/{asked}"); return true; }
        }
        else if ((m = BundlePath().Match(path)).Success) capture = "bundle";
        else if ((m = GroupPath().Match(path)).Success) capture = "group";
        else if (path.TrimEnd('/') is "/my/groups" or "/groups" or "/communities")
        {
            var first = await db.GroupMembers.AsNoTracking().Where(g => g.UserId == me.Id).OrderBy(g => g.JoinedAt).Select(g => (long?)g.GroupId).FirstOrDefaultAsync()
                ?? await db.Groups.AsNoTracking().OrderBy(g => g.Id).Select(g => (long?)g.Id).FirstOrDefaultAsync();
            if (first is null) return false;
            ctx.Response.Redirect($"/groups/{first}/group");
            return true;
        }
        else capture = path.TrimEnd('/') switch { "/feeds" or "/my/feeds" or "/my/feed" => "feeds", "/giftcards" or "/giftcards-us" => "giftcards",
            "/robux" or "/upgrades/robux" or "/upgrade/robux" => "robux", "/premium/membership" or "/premium" => "premium", "/transactions" or "/my/money" or "/my/money.aspx" => "transactions",
            "/my/account" or "/settings" => "settings", "/toys/redeem" => "redeem", "/download" => "download", "/trade" => "trades",
            var partner when TradeWithPath().IsMatch(partner) => "trades", "/request-error" or "/404" => "notfound",
            "/search/users" => "searchusers", "/search/groups" or "/groups/search" => "searchgroups", "/catalog" => "catalog",
            var friends when OtherFriendsPath().IsMatch(friends) => "friends", _ => null } ?? path.TrimEnd('/') switch { "/discover" or "/games" or "/charts" => "discover", "/catalog" => "catalog", "/users/friends" => "friends",
            "/home" => "home", "/my/avatar" => "avatar", "/my/messages" or "/messages" => "messages", "/trades" or "/my/trades" => "trades",
            "/inventory" => "inventory", _ => InventoryPath().IsMatch(path.TrimEnd('/')) ? "inventory" : null };
        // Pages that were only ever shown signed in have no archived original: theme2021.js draws them inside the frame.
        if (forced is not null) capture = forced;
        var plain = capture is null ? await PlainPage(ctx, db, me.Id, path) : null;
        if (plain is not null) capture = "plain";
        var own = capture is null ? OwnPage(path) : null;
        if (own is not null) capture = "friends";
        if (capture is null || Load(ctx, capture == "plain" ? "notfound" : capture) is not { } html) return false;
        if (capture == "settings") html = html.Replace("<div user-account-base></div>", "<div user-account-base></div>" + await SettingsBody(ctx, db, me.Id), StringComparison.Ordinal);
        if (capture == "redeem") html = Title().Replace(html, "<title>Redeem - Roblox</title>", 1);
        if (plain is { } page) html = ErrorBlock().Replace(html, _ => page.Body, 1).Replace("<title>Page Not found - Roblox</title>", $"<title>{E(page.Title)} - Roblox</title>");
        if (capture == "notfound") ctx.Response.StatusCode = StatusCodes.Status404NotFound;
        if (capture == "giftcards") html = Title().Replace(html, "<title>Gift Cards</title>", 1).Replace("document.title = \"Roblox - Gift Cards\"", "document.title = \"Gift Cards\"");
        if (capture == "feeds") html = html.Replace("<!--feed-->", await Feed(db, me.Id));

        if (capture == "group") html = html.Replace("groups/7/Roblox", $"groups/{m.Groups[1].Value}/group");
        if (capture is "profile" or "game" or "item" or "bundle")
        {
            if (!long.TryParse(m.Groups[1].Value, out var id)) return false;
            var filled = capture == "profile" ? await Profile(ctx, db, html, id) : capture == "game" ? await Game(ctx, db, html, id) : await Item(ctx, db, html, id, capture == "bundle");
            if (filled is null) return false;   // unknown subject: the current site answers (its not-found page)
            html = filled;
        }

        if (capture == "inventory")
        {
            var owner = InventoryPath().Match(path.TrimEnd('/')) is { Success: true } im && long.TryParse(im.Groups[1].Value, out var oid) ? oid : me.Id;
            var subject = await db.Users.AsNoTracking().Where(u => u.Id == owner).Select(u => new { u.Username, u.DisplayName }).SingleOrDefaultAsync();
            if (subject is null) return false;
            html = html.Replace("<inventory>", $"<inventory user-id={owner} username=\"{E(subject.Username)}\" display-name=\"{E(subject.DisplayName)}\">");
            html = html.Replace("<div id=\"inventory-container\">", "<script>Roblox.AssetsExplorerModel=" + InventoryModel(owner, owner == me.Id) + ";</script><div id=\"inventory-container\">");
        }
        var scripts = "";
        if (own is { } o)
        {
            var version = SiteRewrite.Stamp;
            html = FriendsBundle().Replace(html, "");
            html = html.Replace("<div id=friends-container><div friends-page-base></div></div>",
                $"<div id=rz-page data-page=\"{o.Page}\" data-id=\"{o.Id}\" data-me=\"{me.Id}\" data-name=\"{E(me.Username)}\" data-theme=\"{theme}\"></div>");
            html = Title().Replace(html, $"<title>{o.Title} - Ryzon</title>", 1);
            scripts = $"<link rel=\"stylesheet\" href=\"/brand/theme2021.css?v={version}\"><script src=\"/brand/theme2021.js?v={version}\" defer></script>";
        }

        if (await db.Users.AsNoTracking().Where(u => u.Id == me.Id).Select(u => u.IsAdmin).SingleOrDefaultAsync()) scripts += AdminNav;
        var account = await ctx.RequestServices.GetRequiredService<SiteShell>().AccountAsync(db, me.Id);
        var meta = $"<meta name=\"user-data\" data-userid=\"{me.Id}\" data-name=\"{E(me.Username)}\" data-displayname=\"{E(me.DisplayName)}\""
            + $" data-isunder13=\"{(me.IsUnder13 ? "true" : "false")}\" data-created=\"{account.Created.ToUniversalTime().ToString("MM/dd/yyyy HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)}\""
            + $" data-ispremiumuser=\"{(account.IsPremium ? "true" : "false")}\" data-hasverifiedbadge=\"{(account.HasVerifiedBadge ? "true" : "false")}\">";
        html = Dress(html, theme, meta, scripts);

        // Chat is on every 2021 page, but only the signed-in captures came with it: borrow its files from the home page.
        if (capture != "giftcards" && !html.Contains("chat-base") && Load(ctx, "home") is { } home)
            html = html.Replace("</body>", SiteRewrite.Html(string.Concat(ChatTags().Matches(home).Select(t => t.Value))) // the older pages do not pick up the chat's words from its own file by themselves
                + "<script>Roblox.Lang=Roblox.Lang||{};Roblox.Lang.ChatResources=Object.assign({},(Roblox.LangDynamicDefault||{})['Feature.Chat'],(Roblox.LangDynamic||{})['Feature.Chat']);</script>"
                + "<div id=\"chat-container\" class=\"chat chat-container\" chat-base></div></body>");

        html = PageAddons.Inject(html, capture);
        await Send(ctx, html);
        return true;
    }

    // Admins only: a copy of the sidebar's Trade item that opens the admin panel. The 2021 sidebar is drawn by script and can load late, so it is re-added whenever it is missing.
    const string AdminNav = """<script data-ryzon-admin-nav>(function(){function add(){if(document.querySelector('[data-ryzon-admin]'))return;var t=document.querySelector('li>a[href$="/trades"]');if(!t)return;var li=t.parentNode.cloneNode(true);li.setAttribute('data-ryzon-admin','');var a=li.querySelector('a');a.href='https://admin.ryzon.wtf/';var ic=li.querySelector('[class*="icon-nav-"]');if(ic){ic.className=ic.className.replace(/icon-nav-\S+/,'icon-nav-settings');ic.style.filter='brightness(.74)'}a.id='nav-admin';var s=a.querySelectorAll('span');if(s.length)s[s.length-1].textContent='Admin';t.parentNode.after(li)}new MutationObserver(add).observe(document.documentElement,{childList:true,subtree:true});add()})()</script>""";

    static string Dress(string html, string theme, string meta, string scripts)
    {
        // the captured Download button points at Roblox's installer; this site's is served here
        html = html.Replace("https://www.roblox.com/install/setup.ashx", "/download/client");
        html = UserData().Replace(html, "");
        html = FavIcon().Replace(html, "");
        html = Head().Replace(html, x => x.Value + Live2026Controller.BuyGuardTag + meta + RealTimeStub + HostShim, 1);
        if (theme == "2021") html = html.Replace("light-theme", "dark-theme");
        // Pictures baked into a capture are the captured person's or game's, not ours.
        html = CapturedPicture().Replace(html, "/thumbs/default/game-icon.png");
        // The captures are minified without a closing body tag, which SiteRewrite needs to add the script that shows the page.
        if (!html.Contains("</body>")) html += "</body>";
        return SiteRewrite.Html(html).Replace("</body>", Branding + scripts + (theme.StartsWith("2021") ? Tidy2021 : "") + "</body>");
    }

    // The captured scripts carry ad and analytics tags: nothing may leave this site.
    static async Task Send(HttpContext ctx, string html)
    {
        ctx.Response.Headers.ContentSecurityPolicy = "default-src 'self' 'unsafe-inline' 'unsafe-eval' data: blob: wss: https://challenges.cloudflare.com; img-src 'self' data: blob: https://images.rbxcdn.com https://i.ytimg.com; frame-src 'self' https://challenges.cloudflare.com";
        ctx.Response.Headers.CacheControl = "private, no-cache";
        ctx.Response.ContentType = "text/html; charset=utf-8";
        await ctx.Response.WriteAsync(html);
    }

    // Signed out: Roblox's 2021 sign-up front page and log-in page.
    static async Task<bool> Visitor(HttpContext ctx, string theme, string path)
    {
        var page = path.TrimEnd('/').ToLowerInvariant() switch
        {
            "" or "/signup" or "/createaccount" or "/account/signupredir" => "landing", "/login" or "/newlogin" => "login", "/download" => "download", _ => null,
        };
        if (page is null || Load(ctx, page) is not { } html) return false;
        await Send(ctx, Dress(html, theme, "", ""));
        return true;
    }

    static (string Page, long Id, string Title)? OwnPage(string path)
    {
        path = path.TrimEnd('/');
        Match m;
        if ((m = InventoryPath().Match(path)).Success) return ("inventory", long.TryParse(m.Groups[1].Value, out var owner) ? owner : 0, "Inventory");
        return path switch
        {
            "/home" => ("home", 0, "Home"), "/my/avatar" => ("avatar", 0, "Avatar"), "/inventory" => ("inventory", 0, "Inventory"),
            "/my/messages" or "/messages" => ("messages", 0, "Messages"), "/trades" or "/my/trades" => ("trades", 0, "Trade"),
            "/my/account" or "/settings" => ("settings", 0, "Settings"),
            _ => null,
        };
    }

    // The 2021 page redeems with a plain GET. Only this site's own script may do that, so a link elsewhere cannot.
    static async Task<object> RedeemCode(HttpContext ctx)
    {
        if (ctx.Request.Headers["Sec-Fetch-Site"].ToString() != "same-origin" || ctx.Request.Headers["Sec-Fetch-Mode"].ToString() == "navigate")
            return new { errorMsg = "Please enter your code on the Redeem page." };
        var controller = ActivatorUtilities.CreateInstance<RedeemController>(ctx.RequestServices);
        controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext { HttpContext = ctx };
        var result = await controller.Redeem(new RedeemController.RedeemRequest(null, ctx.Request.Query["code"].ToString()));
        var json = System.Text.Json.JsonSerializer.SerializeToNode((result as Microsoft.AspNetCore.Mvc.ObjectResult)?.Value,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        if (json?["errors"]?[0]?["code"]?.GetValue<int>() is { } code)
            return new { errorMsg = code switch { 10 => "This code has already been redeemed.", 170 => "This item is sold out.", _ => "Invalid code, please try again." } };
        return json?["itemName"] is null ? new { } : new { itemName = json["itemName"]!.GetValue<string>() };
    }

    static async Task<object> People(HttpContext ctx)
    {
        var word = ctx.Request.Query["keyword"].ToString().Trim();
        _ = int.TryParse(ctx.Request.Query["startIdx"], out var start);
        var db = ctx.RequestServices.GetRequiredService<AppDb>();
        var like = "%" + word.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
        var q = db.Users.AsNoTracking().Where(u => u.Id > 0 && (EF.Functions.ILike(u.Username, like) || EF.Functions.ILike(u.DisplayName, like)));
        var total = word.Length == 0 ? 0 : await q.CountAsync();
        var rows = word.Length == 0 ? [] : await q.OrderBy(u => u.Username).Skip(Math.Max(start, 0)).Take(12).Select(u => new { u.Id, u.Username, u.DisplayName }).ToListAsync();
        return new
        {
            Keyword = word, StartIndex = Math.Max(start, 0), TotalResults = total,
            UserSearchResults = rows.Select(u => new { UserId = u.Id, Name = u.Username, u.DisplayName, PreviousUserNamesCsv = "", PrimaryGroup = "" }),
        };
    }

    // My Feed: what friends have set as their status, and shouts from the groups you are in.
    static async Task<string> Feed(AppDb db, long me)
    {
        var friendIds = await db.Friendships.AsNoTracking().Where(f => f.UserA == me || f.UserB == me).Select(f => f.UserA == me ? f.UserB : f.UserA).ToListAsync();
        friendIds.Add(me);
        var statuses = await db.Users.AsNoTracking().Where(u => friendIds.Contains(u.Id) && u.Status != "").Select(u => new { u.Id, u.Username, u.Status }).ToListAsync();
        var shouts = await db.GroupMembers.AsNoTracking().Where(m => m.UserId == me).Join(db.Groups, m => m.GroupId, g => g.Id, (m, g) => g)
            .Where(g => g.ShoutBody != null && g.ShoutBody != "").OrderByDescending(g => g.ShoutCreatedAt).Take(30).ToListAsync();
        var posters = shouts.Select(g => g.ShoutPosterId ?? 0).ToList();
        var names = await db.Users.AsNoTracking().Where(u => posters.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Username);

        static string Row(string link, string title, string text, string extra) =>
            $"<li class=\"list-item\"><a href=\"{link}\" class=\"list-header\"><img class=\"header-thumb\" src=\"{PlainPicture}\" alt=\"\"/></a><div class=\"list-body\">"
            + $"<p class=\"list-content\"><a href=\"{link}\">{E(title)}</a></p><p class=\"feedtext linkify\">\"{E(text)}\"</p>{extra}</div></li>";

        var rows = shouts.Select(g => Row($"/groups/{g.Id}/group", g.Name, g.ShoutBody!,
            (g.ShoutPosterId is { } by && names.TryGetValue(by, out var who) ? $"<span class=\"xsmall\">(posted by <a href=\"/users/{by}/profile\" class=\"text-name\">{E(who)}</a>)</span> " : "")
            + $"<span class=\"xsmall text-date-hint\">{g.ShoutCreatedAt?.ToString("MMM d, yyyy h:mm tt", System.Globalization.CultureInfo.InvariantCulture)}</span>"))
            .Concat(statuses.Select(u => Row($"/users/{u.Id}/profile", u.Username, u.Status, "")));
        return string.Concat(rows);
    }

    // The inventory script's item list, in the shape its old endpoint answered.
    static async Task<object> InventoryList(HttpContext ctx, long viewer)
    {
        var q = ctx.Request.Query;
        long owner = long.TryParse(q["userId"], out var o) ? o : viewer;
        _ = int.TryParse(q["assetTypeId"], out var type);
        var page = int.TryParse(q["pageNumber"], out var p) && p > 0 ? p : 1;
        const int per = 100;
        var db = ctx.RequestServices.GetRequiredService<AppDb>();
        var holder = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == owner);
        if (holder is null || (owner != viewer && !await Privacy.SeesInventory(db, viewer, holder))) return new { IsValid = false, Data = "You cannot see this player's inventory." };
        var render = ctx.RequestServices.GetRequiredService<AvatarRender>();
        var owned = db.UserAssets.AsNoTracking().Where(a => a.UserId == owner && a.Item.AssetTypeId == type);
        var total = await owned.CountAsync();
        var rows = await owned.OrderByDescending(a => a.Id).Skip((page - 1) * per).Take(per).Select(a => new { a.Id, a.SerialNumber, a.Item }).ToListAsync();
        var creatorIds = rows.Select(r => r.Item.CreatorTargetId).ToList();
        var users = await db.Users.AsNoTracking().Where(u => creatorIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Username);
        var groups = await db.Groups.AsNoTracking().Where(g => creatorIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.Name);
        var items = new List<object>();
        foreach (var r in rows)
        {
            var i = r.Item;
            var group = i.CreatorType == CreatorType.Group;
            var name = (group ? groups : users).GetValueOrDefault(i.CreatorTargetId) ?? "";
            var picture = await render.Item2dUrl(i, 150) ?? PlatformController.DefaultGameIcon;
            items.Add(new
            {
                AssetRestrictionIcon = new { TooltipText = (string?)null, CssTag = i.Limited == LimitedKind.LimitedUnique ? "icon-limited-unique-label" : i.Limited != LimitedKind.None || i.TotalQuantity != null ? "icon-limited-label" : null, LoadAssetRestrictionIconCss = true },
                Item = new { AssetId = i.Id, UniverseId = (long?)null, i.Name, AbsoluteUrl = $"/catalog/{i.Id}/item", AssetType = i.AssetTypeId, AssetTypeDisplayName = (string?)null, i.Description, IsApproved = true },
                Creator = new { Id = i.CreatorTargetId, Name = name, Type = group ? 2 : 1, CreatorProfileLink = group ? $"/groups/{i.CreatorTargetId}" : $"/users/{i.CreatorTargetId}/profile", HasVerifiedBadge = false },
                Product = new
                {
                    Id = i.Id, PriceInRobux = i.PriceRobux, IsForSale = i.IsForSale && i.PriceRobux != null, IsPublicDomain = false, IsResellable = i.Limited != LimitedKind.None || i.TotalQuantity != null,
                    IsLimited = i.Limited != LimitedKind.None || i.TotalQuantity != null, IsLimitedUnique = i.Limited == LimitedKind.LimitedUnique, r.SerialNumber, IsRental = false, SellerId = i.CreatorTargetId, SellerName = name,
                    NoPriceText = "Off Sale", IsFree = i.IsForSale && i.PriceRobux == 0,
                },
                UserItem = new { UserAssetId = r.Id },
                Thumbnail = new { Final = true, Url = picture, RetryUrl = (string?)null, IsApproved = true },
            });
        }
        return new
        {
            IsValid = true,
            Data = new { TotalItems = total, Start = (page - 1) * per, End = (page - 1) * per + items.Count - 1, Page = page, ItemsPerPage = per, PageType = "inventory", nextPageCursor = total > page * per ? (page + 1).ToString() : null, previousPageCursor = page > 1 ? (page - 1).ToString() : null, Items = items },
        };
    }

    // The inventory script reads its categories and owner from the page.
    static string InventoryModel(long owner, bool own)
    {
        static object Item(string name, int id, string category) => new { name, displayName = name, filter = (string?)null, id, type = "AssetType", categoryType = category };
        static object Group(string category, string name, params object[] items) => new { items, name, displayName = name, categoryType = category };
        static object One(string category, string name, int id) => Group(category, name, Item(name, id, category));
        var accessories = Group("Accessories", "Accessories", new[] { ("Hat", 8), ("Hair", 41), ("Face", 42), ("Neck", 43), ("Shoulder", 44), ("Front", 45), ("Back", 46), ("Waist", 47) }.Select(x => Item(x.Item1, x.Item2, "Accessories")).ToArray());
        var categories = new[]
        {
            accessories, One("Animation", "Animations", 24), One("Audio", "Audio", 3),
            Group("AvatarAnimations", "Avatar Animations", new[] { ("Run", 53), ("Walk", 55), ("Fall", 50), ("Jump", 52), ("Idle", 51), ("Swim", 54), ("Climb", 48) }.Select(x => Item(x.Item1, x.Item2, "AvatarAnimations")).ToArray()),
            One("Badge", "Badges", 21), One("Decal", "Decals", 13), One("EmoteAnimation", "Emotes", 61), One("Face", "Faces", 18), One("GamePass", "Passes", 34), One("Gear", "Gear", 19),
            One("Head", "Heads", 17), One("MeshPart", "Meshes", 40), One("Model", "Models", 10), One("Pants", "Pants", 12), One("Place", "Places", 9), One("Plugin", "Plugins", 38),
            One("Shirt", "Shirts", 11), One("TShirt", "T-Shirts", 2),
        };
        return System.Text.Json.JsonSerializer.Serialize(new
        {
            assetCategories = categories, defaultCategory = accessories, userId = owner, isOwnPage = own, canViewInventory = true,
            absoluteLibraryUrl = "/develop/library", absoluteCatalogUrl = "/catalog/", isLibraryLinkEnabled = true,
        });
    }

    static async Task<bool> Json(HttpContext ctx, object value)
    {
        await ctx.Response.WriteAsJsonAsync(value);
        return true;
    }

    static async Task<object> GameList(HttpContext ctx, string sort)
    {
        var db = ctx.RequestServices.GetRequiredService<AppDb>();
        var games = await db.Experiences.AsNoTracking().Where(e => e.IsPublic).OrderByDescending(e => e.Visits).ThenBy(e => e.Id).Take(60).ToListAsync();
        var ids = games.Select(g => g.Id).ToList();
        var votes = await db.ExperienceVotes.AsNoTracking().Where(v => ids.Contains(v.ExperienceId)).GroupBy(v => v.ExperienceId)
            .Select(g => new { g.Key, Up = g.Count(v => v.Up), Down = g.Count(v => !v.Up) }).ToDictionaryAsync(x => x.Key);
        var userIds = games.Where(g => g.CreatorType == CreatorType.User).Select(g => g.CreatorTargetId).ToList();
        var groupIds = games.Where(g => g.CreatorType == CreatorType.Group).Select(g => g.CreatorTargetId).ToList();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Username);
        var groups = await db.Groups.AsNoTracking().Where(g => groupIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.Name);
        var playing = Occupancy.For(ctx);
        var rows = games.Select(g => new
        {
            universeId = g.Id, placeId = g.RootPlaceId, name = g.Name, playerCount = playing(g.Id, g.RootPlaceId),
            totalUpVotes = votes.GetValueOrDefault(g.Id)?.Up ?? 0, totalDownVotes = votes.GetValueOrDefault(g.Id)?.Down ?? 0,
            creatorId = g.CreatorTargetId, creatorName = (g.CreatorType == CreatorType.User ? users : groups).GetValueOrDefault(g.CreatorTargetId) ?? "",
            isSponsored = false, price = (int?)null, updated = g.UpdatedAt,
        });
        var ordered = sort switch
        {
            "rated" => rows.OrderByDescending(r => r.totalUpVotes - r.totalDownVotes),
            "updated" => rows.OrderByDescending(r => r.updated),
            _ => rows.OrderByDescending(r => r.playerCount),
        };
        return new { games = ordered.ToList(), suggestedKeyword = (string?)null, hasMoreRows = false };
    }

    static string? Load(HttpContext ctx, string name)
    {
        var shell = ctx.RequestServices.GetRequiredService<SiteShell>();
        var root = ctx.RequestServices.GetRequiredService<IConfiguration>()["Captures2021:Root"]
            ?? Path.Combine(Directory.GetParent(Path.GetFullPath(shell.Root).TrimEnd(Path.DirectorySeparatorChar))!.FullName, "reference", "captures", "2021");
        return Captures.GetOrAdd(Path.Combine(root, name, "page.html"), file => File.Exists(file) ? File.ReadAllText(file) : null);
    }


    static async Task<string?> Profile(HttpContext ctx, AppDb db, string html, long id)
    {
        var user = await db.Users.AsNoTracking().Where(u => u.Id == id).Select(u => new { u.Id, u.Username, u.IsAdmin }).SingleOrDefaultAsync();
        if (user is null) return null;
        // Everyone with Safety Toolbox access (users.IsAdmin) gets the R staff badge beside the Plus badge.
        if (user.IsAdmin) html = PremiumIcons().Replace(html, m => m.Value + "<span class=\"rz-staff-badge\" title=\"Ryzon Staff\" aria-label=\"Ryzon Staff\"></span>", 1);
        var friends = await db.Friendships.CountAsync(f => f.UserA == id || f.UserB == id);
        var followers = await db.Follows.CountAsync(f => f.FolloweeId == id);
        var followings = await db.Follows.CountAsync(f => f.FollowerId == id);
        html = FriendsCount().Replace(html, $"data-friendscount={friends}");
        html = FollowersCount().Replace(html, $"data-followerscount={followers}");
        html = FollowingsCount().Replace(html, $"data-followingscount={followings}");

        // The page was saved from someone else's view of someone else: who may message, add or follow whom has to be worked out again.
        var viewer = ctx.CurrentUserOrNull()!.Id;
        var own = viewer == id;
        var areFriends = !own && await db.Friendships.AnyAsync(f => (f.UserA == viewer && f.UserB == id) || (f.UserA == id && f.UserB == viewer));
        var outgoing = !own && await db.FriendRequests.AnyAsync(r => r.FromUserId == viewer && r.ToUserId == id);
        var incoming = !own && await db.FriendRequests.AnyAsync(r => r.FromUserId == id && r.ToUserId == viewer);
        var following = !own && await db.Follows.AnyAsync(f => f.FollowerId == viewer && f.FolloweeId == id);
        var iBlocked = !own && await db.UserBlocks.AnyAsync(b => b.BlockerId == viewer && b.BlockedId == id);
        var blocked = iBlocked || (!own && await db.UserBlocks.AnyAsync(b => b.BlockerId == id && b.BlockedId == viewer));
        var status = await db.Users.AsNoTracking().Where(u => u.Id == id).Select(u => u.Status).SingleAsync();
        static string Flag(bool v) => v ? "true" : "false";
        html = SetData(html, "arefriends", Flag(areFriends));
        html = SetData(html, "friendrequestpending", Flag(outgoing));
        html = SetData(html, "incomingfriendrequestpending", Flag(incoming));
        html = SetData(html, "maysendfriendinvitation", Flag(!own && !areFriends && !outgoing && !incoming && !blocked));
        html = SetData(html, "mayfollow", Flag(!own && !following && !blocked));
        html = SetData(html, "isfollowing", Flag(following));
        html = SetData(html, "canmessage", Flag(!own && !blocked));
        html = SetData(html, "isblockbuttonvisible", Flag(!own));
        html = SetData(html, "ismorebtnvisible", Flag(true));
        html = SetData(html, "isvieweeblocked", Flag(iBlocked));
        html = SetData(html, "mayupdatestatus", Flag(own));
        html = SetData(html, "updatestatusurl", own ? "/home/updatestatus" : "");
        html = SetData(html, "statustext", status);
        html = SetData(html, "statusdate", DateTime.UtcNow.ToString("M/d/yyyy h:mm:ss tt", System.Globalization.CultureInfo.InvariantCulture));

        // Roblox shows no friend or message buttons on your own profile (nothing to do with yourself).
        if (own) html = html.Replace("<div class=\"section profile-header\">", "<style>.profile-header .details-actions{display:none!important}</style><div class=\"section profile-header\">", StringComparison.Ordinal)
            .Replace("<div id=profile-header-more class=profile-header-more", "<div id=profile-header-more class=\"profile-header-more\"", StringComparison.Ordinal)
            .Replace("data-toggle=profile-header-popover-content><ul class=dropdown-menu role=menu>", "data-toggle=profile-header-popover-content><ul class=dropdown-menu role=menu><li><a tabindex=0 role=button href=\"/users/profile/edit?rz=raw\">Edit Profile</a></li>", StringComparison.Ordinal);

        // What they wear is in the page itself, as it was.
        var worn = await db.UserWornItems.AsNoTracking().Where(w => w.UserId == id).Include(w => w.Item).Select(w => w.Item).Take(8).ToListAsync();
        var render = ctx.RequestServices.GetRequiredService<AvatarRender>();
        var list = new StringBuilder("<ul class=accoutrement-items-container>");
        foreach (var item in worn)
        {
            var picture = await render.Item2dUrl(item, 150) ?? PlatformController.DefaultGameIcon;
            // The page sizes each tile by its picture, and four to a row only fits at the 100 pixels it was made for.
            list.Append($"<li class=accoutrement-item ng-non-bindable><a href=\"/catalog/{item.Id}/item\"><img title=\"{E(item.Name)}\" alt=\"{E(item.Name)}\" class=accoutrement-image width=100 height=100 style=\"width:100px;height:100px\" src=\"{E(picture)}\"></a></li>");
        }
        list.Append("</ul>");
        html = WornLists().Replace(html, _ => list.ToString(), 1); // _ =>: "$_" in a name must not expand to the page
        html = WornLists().Replace(html, m => m.Value.StartsWith(list.ToString(), StringComparison.Ordinal) ? m.Value : "", -1);
        // The picture of the person in the saved page is the captured person's too.
        var picture2d = await render.Avatar2dUrl(db, id, "Avatar", 352);
        if (picture2d is not null) html = OriginalAvatar().Replace(html, m => m.Groups[1].Value + E(picture2d) + m.Groups[2].Value);
        if (friends > 0) html = html.Replace("<div class=\"section layer profile-collections\"", await FriendsSection(db, id, friends) + "<div class=\"section layer profile-collections\"", StringComparison.Ordinal);
        // The captured person's favourite games are not this person's.
        html = FavoriteCards().Replace(html, "$1$2", 1);

        html = html.Replace("data-profileuserid=156", $"data-profileuserid={user.Id}").Replace("/users/156/", $"/users/{user.Id}/")
            .Replace("recipientId=156", $"recipientId={user.Id}").Replace("display-user-id=156", $"display-user-id={user.Id}");
        return html.Replace("builderman", E(user.Username));
    }

    [GeneratedRegex(@"<span class=""?icon-premium-small""?></span>")] private static partial Regex PremiumIcons();

    static string SetData(string html, string name, string value) =>
        new Regex($@"data-{name}=(?:""[^""]*""|'[^']*'|[^\s>]*)").Replace(html, _ => $"data-{name}=\"{E(value)}\"", 1);

    // The friends row of a 2021 profile: round pictures with names, and a link to all of them.
    static async Task<string> FriendsSection(AppDb db, long id, int count)
    {
        var ids = await db.Friendships.AsNoTracking().Where(f => f.UserA == id || f.UserB == id).OrderByDescending(f => f.CreatedAt).Take(9)
            .Select(f => f.UserA == id ? f.UserB : f.UserA).ToListAsync();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Username);
        var tiles = string.Concat(ids.Where(names.ContainsKey).Select(f => $"<li style=\"width:100px;text-align:center\"><a href=\"/users/{f}/profile\"><img data-rz-head=\"{f}\" alt=\"\" width=84 height=84 style=\"border-radius:50%;background:rgba(127,127,127,.25)\">"
            + $"<div class=\"text-overflow text-name\" style=\"margin-top:4px\">{E(names[f])}</div></a></li>"));
        return $"<div class=section><div class=container-header><h3>Friends <span class=\"text-secondary\">({count:N0})</span></h3><a class=\"btn-secondary-xs btn-more see-all-link-icon\" href=\"/users/{id}/friends#!/friends\">See All</a></div>"
            + $"<div class=\"section-content remove-panel\"><ul style=\"display:flex;gap:6px;list-style:none;margin:0;padding:0;overflow:hidden\">{tiles}</ul></div>"
            + "<script>(function(){var im=[].slice.call(document.querySelectorAll('img[data-rz-head]'));if(!im.length)return;fetch('/_h/thumbnails/v1/users/avatar-headshot?size=150x150&format=png&'+im.map(function(i){return 'userIds='+i.getAttribute('data-rz-head')}).join('&')).then(function(r){return r.json()}).then(function(j){(j.data||[]).forEach(function(d){im.forEach(function(i){if(i.getAttribute('data-rz-head')==d.targetId&&d.imageUrl)i.src=d.imageUrl})})})})()</script></div>";
    }

    static async Task<string?> Game(HttpContext ctx, AppDb db, string html, long placeId)
    {
        var me = ctx.CurrentUserOrNull()!;
        var game = await db.Experiences.AsNoTracking().SingleOrDefaultAsync(e => e.RootPlaceId == placeId);
        if (game is null || (!game.IsPublic && !(game.CreatorType == CreatorType.User && game.CreatorTargetId == me.Id))) return null;
        var creator = game.CreatorType == CreatorType.User
            ? await db.Users.AsNoTracking().Where(u => u.Id == game.CreatorTargetId).Select(u => u.Username).SingleOrDefaultAsync()
            : await db.Groups.AsNoTracking().Where(g => g.Id == game.CreatorTargetId).Select(g => g.Name).SingleOrDefaultAsync();
        var creatorUrl = game.CreatorType == CreatorType.User ? $"/users/{game.CreatorTargetId}/profile" : $"/groups/{game.CreatorTargetId}";

        var pictures = (await GameMediaStore.ForAsync(db, game.Id)).Where(x => x.Kind == GameMediaKind.Image).Select(x => GameMediaStore.ImageUrl(x)!).ToList();
        if (pictures.Count == 0) pictures.Add(PlatformController.DefaultGameThumbnail);
        var slides = string.Concat(pictures.Select((url, i) => $"<div class=\"item{(i == 0 ? " active" : "")}\"><span><img class=carousel-thumb src=\"{E(url)}\"></span></div>"));
        html = Slides().Replace(html, x => x.Groups[1].Value + slides + "</div>" + x.Groups[2].Value, 1);

        var playing = Occupancy.For(ctx)(game.Id, game.RootPlaceId);
        var favorites = await db.ExperienceFavorites.CountAsync(f => f.ExperienceId == game.Id);
        static string Stat(string label, string value) =>
            $"<li class=game-stat><p class=\"text-label text-overflow font-caption-header\">{label}<p class=\"text-lead font-caption-body\">{value}";
        var date = (DateTime d) => d.ToString("M/d/yyyy", System.Globalization.CultureInfo.InvariantCulture);
        var stats = Stat("Playing", playing.ToString("N0")) + Stat("Favorites", favorites.ToString("N0")) + Stat("Visits", game.Visits.ToString("N0"))
            + Stat("Created", date(game.CreatedAt)) + Stat("Updated", date(game.UpdatedAt)) + Stat("Server Size", game.MaxPlayers.ToString()) + Stat("Genre", E(game.Genre ?? "All"));
        html = Stats().Replace(html, x => x.Groups[1].Value + stats + x.Groups[2].Value, 1);
        html = Description().Replace(html, x => x.Groups[1].Value + E(game.Description) + x.Groups[2].Value, 1);
        html = Creator().Replace(html, x => x.Groups[1].Value + $"<a class=text-name href=\"{creatorUrl}\">{E(creator)}</a>", 1);

        // the capture was taken signed out: its Play button opens the sign-up prompt unless the page knows who is playing
        html = html.Replace("data-isguest=True", "data-isguest=False").Replace("data-is-guest=true", "data-is-guest=false")
            .Replace("data-authenticateduser-isnull=True", "data-authenticateduser-isnull=False").Replace("data-user-id=0", $"data-user-id={me.Id}")
            .Replace("data-user-id=\"\"", $"data-user-id=\"{me.Id}\"").Replace("data-is-user-logged-in=False", "data-is-user-logged-in=True");
        return (html + PlayInBrowser(game.RootPlaceId, "background:#393b3d;color:#fff!important;border-radius:8px;")).Replace("606849621", game.RootPlaceId.ToString()).Replace("245662005", game.Id.ToString())
            .Replace("data-private-server-price=200", "data-private-server-price=0").Replace("Badimo", E(creator)).Replace("Jailbreak", E(game.Name));
    }

    // The 2021 top bar and side menu come with entries this site has no use for (Quick Login, Help, My Feed, Official Store); Robux gets Redeem.
    const string Tidy2021 = """
        <style>ul.item-cards-stackable>li.item-card{width:160px!important;min-width:160px;flex:none;vertical-align:top}ul.item-cards-stackable .item-card-name{overflow:hidden}</style>
        <script>(function(){try{var lk='Roblox.Api.Locales.getLocales',lv=JSON.parse(localStorage.getItem(lk)||'null');if(lv&&lv.data&&lv.data.data&&lv.data.data.length<2)localStorage.removeItem(lk)}catch(e){}var gone=/^(quick\s*log\s*in|quick\s*login|help|my feed|official store)$/i;
        function tidy(){document.querySelectorAll('a[href="/develop"],a[href="/develop/"]').forEach(function(a){a.setAttribute('href','/creator-hub')});if(/\/premium/.test(location.pathname)){var w=document.createTreeWalker(document.body,NodeFilter.SHOW_TEXT),n;while(n=w.nextNode()){var t=n.nodeValue.trim();if(t==='Premium 150')n.nodeValue='Ryzon Plus';else if(t==='Premium 2000')n.nodeValue='Boost Plus'}}document.querySelectorAll('li').forEach(function(li){if(li.querySelector('li'))return;var t=li.textContent.replace(/\s+/g,' ').trim();
        if(gone.test(t)&&(li.closest('.popover-menu,.dropdown-menu,.settings-popover,[class*=popover],#navigation,.left-col-list,.rbx-left-col,[class*=nav]')))li.remove();
        else if(/^buy robux$/i.test(t)&&li.closest('[class*=popover]')&&!li.parentNode.querySelector('[data-redeem]')){var r=li.cloneNode(true);r.setAttribute('data-redeem','1');var a=r.querySelector('a')||r;
        if(r.querySelector('a')){a.href='/redeem';a.removeAttribute('target')}else{r.onclick=function(){location.href='/redeem'}}
        var txt=a.querySelector('span,div')||a;if(txt.firstChild&&txt.children.length===0)txt.textContent='Redeem Codes';else a.textContent='Redeem Codes';li.parentNode.appendChild(r)}})}
        new MutationObserver(tidy).observe(document.documentElement,{childList:true,subtree:true});tidy()})()</script>
        """;

    // "Play in Browser": the web client (/games/start) beside the app's Play button, for the themed game pages.
    static string PlayInBrowser(long placeId, string colors) =>
        "<script>(function(){var s=document.createElement('style');s.textContent='#ryzon-play-web{display:flex;align-items:center;justify-content:center;box-sizing:border-box;width:100%;min-height:40px;margin:8px 0 0;padding:8px 16px;"
        + "font-size:16px;font-weight:600;text-decoration:none!important;cursor:pointer;" + colors + "}';document.head.appendChild(s);"
        + "function add(){var p=document.querySelector('.game-play-button-container,#game-details-play-button-container,a[href^=robloxmobile]');if(!p||document.getElementById('ryzon-play-web'))return;"
        + "var a=document.createElement('a');a.id='ryzon-play-web';a.href='/games/start?placeId=" + placeId + "';a.textContent='Play in Browser';a.title='Play in your browser, no install needed';"
        + "p.insertAdjacentElement('afterend',a)}"
        + "new MutationObserver(add).observe(document.documentElement,{childList:true,subtree:true});add()})()</script>";

    [GeneratedRegex(@"https://(?:t\d|tr)\.rbxcdn\.com/[A-Za-z0-9/_\-]+")] private static partial Regex CapturedPicture();

    [GeneratedRegex(@"^/catalog/(\d+)(/[^/]*)?$")] private static partial Regex ItemPath();
    [GeneratedRegex(@"^/users/(?:(\d+)/)?inventory$")] private static partial Regex InventoryPath();
    [GeneratedRegex(@"^/(?:groups|communities)/(\d+)(/[^/]*)?$")] private static partial Regex GroupPath();
    [GeneratedRegex(@"<script\b[^>]*data-bundlename=[""']?Friends[""'\s>][^>]*>\s*</script>")] private static partial Regex FriendsBundle();
    [GeneratedRegex(@"<title>.*?</title>", RegexOptions.Singleline)] private static partial Regex Title();

    static async Task<string?> Item(HttpContext ctx, AppDb db, string html, long id, bool bundle)
    {
        var me = ctx.CurrentUserOrNull()!;
        var item = await db.CatalogItems.AsNoTracking().SingleOrDefaultAsync(i => i.Id == id);
        if (item is null || (item.ItemType == ItemType.Bundle) != bundle || item.TakedownReason == Rbx.Api.Controllers.CatalogController.Hidden
            || await DropGate.HiddenForAsync(db, ctx, id)) return null;
        var group = item.CreatorType == CreatorType.Group;
        var creator = (group
            ? await db.Groups.AsNoTracking().Where(g => g.Id == item.CreatorTargetId).Select(g => g.Name).SingleOrDefaultAsync()
            : await db.Users.AsNoTracking().Where(u => u.Id == item.CreatorTargetId).Select(u => u.Username).SingleOrDefaultAsync()) ?? "";
        var creatorUrl = group ? $"/groups/{item.CreatorTargetId}" : $"/users/{item.CreatorTargetId}/profile";
        var owned = await db.UserAssets.AnyAsync(a => a.UserId == me.Id && a.CatalogItemId == id);
        var limited = item.Limited != LimitedKind.None || item.TotalQuantity != null;
        var unique = item.Limited == LimitedKind.LimitedUnique;
        var forSale = Rbx.Api.Controllers.CatalogController.OnSaleNow(item, DateTime.UtcNow);
        // a limited with no stock left is bought from whoever lists it cheapest
        var cheapest = limited && !forSale ? await db.UserAssets.AsNoTracking().Where(a => a.CatalogItemId == id && a.ResalePrice != null).OrderBy(a => a.ResalePrice).ThenBy(a => a.Id)
            .Select(a => new { a.Id, a.UserId, Price = a.ResalePrice!.Value }).FirstOrDefaultAsync() : null;
        var typeName = bundle ? "Bundle" : TypeName(item, creator);
        var captured = CapturedItem().Match(html).Groups[1].Value;
        var address = bundle ? $"/bundles/{id}" : $"/catalog/{id}/item";
        var picture = await ctx.RequestServices.GetRequiredService<AvatarRender>().Item2dUrl(item, 420) ?? PlatformController.DefaultGameIcon;
        var price = forSale ? item.PriceRobux!.Value.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) : "";

        string Attribute(string page, string name, string value) =>
            Regex.Replace(page, $"data-{name}=\"[^\"]*\"", _ => $"data-{name}=\"{E(value)}\"");
        // the capture was taken signed out: say who is buying, with their balance
        var balance = await db.Users.AsNoTracking().Where(u => u.Id == me.Id).Select(u => u.Robux).SingleAsync();
        html = Attribute(html, "authenticateduser-isnull", "False");
        html = Attribute(html, "isguest", "False");
        html = Attribute(html, "user-id", me.Id.ToString());
        html = Attribute(html, "user-balance-robux", balance.ToString());
        html = Attribute(html, "continueshopping-url", address);
        html = Regex.Replace(html, "data-imageurl =\"[^\"]*\"", _ => $"data-imageurl =\"{E(picture)}\"");
        html = Attribute(html, "item-name", item.Name);
        html = Attribute(html, "asset-type", typeName);
        html = Attribute(html, "asset-type-display-name", typeName);
        html = Attribute(html, "product-id", id.ToString());
        html = Attribute(html, "expected-price", forSale ? item.PriceRobux!.Value.ToString() : cheapest is null ? "0" : cheapest.Price.ToString());
        html = Attribute(html, "seller-name", creator);
        html = Attribute(html, "expected-seller-id", (cheapest?.UserId ?? item.CreatorTargetId).ToString());
        html = Attribute(html, "lowest-private-sale-userasset-id", cheapest?.Id.ToString() ?? "");
        html = Attribute(html, "is-limited-unique", unique ? "true" : "false");
        html = Attribute(html, "is-purchase-enabled", (forSale && !owned) || limited ? "true" : "false");

        html = ItemHeading().Replace(html, x => x.Groups[1].Value + E(item.Name) + x.Groups[2].Value, 1);
        html = ItemCreator().Replace(html, _ => $"<span class=\"text-label\">By <a href=\"{creatorUrl}\" class=\"text-name\">{E(creator)}</a></span>" + (owned ? " <span class=\"label-checkmark\"><span class=\"icon-checkmark-white-bold\"></span></span><span class=\"text-label\">Item Owned</span>" : ""), 1);
        html = ItemPicture().Replace(html, E(picture));
        html = PriceLabel().Replace(html, x => x.Groups[1].Value + (limited ? "Best Price" : "Price") + x.Groups[2].Value, 1);
        html = PriceValue().Replace(html, x => x.Groups[1].Value + (forSale ? price : cheapest is not null ? cheapest.Price.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) : limited ? "No Resellers" : "Off Sale") + x.Groups[2].Value, 1);
        if (!forSale && cheapest is null) html = html.Replace("<span class=\"icon-robux-16x16 wait-for-i18n-format-render \"></span>", "");
        if (!limited) html = Resellers().Replace(html, "", 1);
        if (owned && !limited)
            html = PriceBlock().Replace(html, $"<div class=\"price-container-text\"><div class=\"font-body\">This item is available in your inventory.</div></div><div class=\"action-button\"><a class=\"btn-fixed-width-lg btn-control-md\" href=\"/users/{me.Id}/inventory\">Inventory</a></div>", 1);
        else if (forSale && item.PremiumOnly && !await ctx.RequestServices.GetRequiredService<Rbx.Api.Premium.PremiumService>().IsActiveAsync(me.Id, DateTime.UtcNow))
            html = BuyButton().Replace(html, "<a class=\"btn-fixed-width-lg btn-growth-lg\" href=\"/premium/membership\">Get Premium</a><div class=\"font-caption-body\" style=\"clear:both;text-align:right;padding-top:6px\">Available for Premium users only</div>", 1);
        else if (!forSale && (!limited || cheapest is null)) html = BuyButton().Replace(html, "", 1);
        var description = E(string.IsNullOrWhiteSpace(item.Description) ? "No description." : item.Description);
        html = DescriptionText().Replace(html, x => x.Groups[1].Value + description + x.Groups[2].Value);
        html = TypeText().Replace(html, x => x.Groups[1].Value + E(typeName) + x.Groups[2].Value, 1);
        html = GenreLink().Replace(html, "<a class=\"text-name item-genre\" href=\"/catalog\">All</a>", 1);
        html = Title().Replace(html, _ => $"<title>{E(item.Name)} - Roblox</title>", 1);
        var favorites = item.FavoriteCount.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
        html = FavoriteText().Replace(html, $"<span title=\"{favorites}\" class=\"text-favorite favoriteCount\" id=\"result\">{favorites}</span>", 1);
        if (!limited) html = ResalePane().Replace(RestrictionIcon().Replace(html, "", 1), "");
        else if (unique) html = RestrictionIcon().Replace(html, m => m.Value.Replace("icon-limited-label", "icon-limited-unique-label"), 1);
        if (bundle)
        {
            var parts = await db.BundleItems.AsNoTracking().Where(b => b.BundleId == id).Join(db.CatalogItems, b => b.CatalogItemId, i => i.Id, (b, i) => i).OrderBy(i => i.Id).ToListAsync();
            var cards = string.Concat(parts.Select(i => $"<li class=\"list-item item-card\"><div class=\"item-card-container\"><a href=\"/catalog/{i.Id}/item\" class=\"item-card-link\">"
                + $"<div class=\"item-card-thumb-container\"><img src=\"/thumbs/default/game-icon.png\" alt=\"\" class=\"item-card-thumb\"/></div><div class=\"text-overflow item-card-name\">{E(i.Name)}</div></a>"
                + $"<div class=\"text-overflow item-card-creator\"><span class=\"xsmall font-caption-body text-label\">{E(TypeName(i, creator))}</span></div></div></li>"));
            html = BundleCards().Replace(html, x => x.Groups[1].Value + cards + x.Groups[2].Value, 1);
        }
        return captured.Length > 0 ? html.Replace($"recommendation-target-id=\"{captured}\"", $"recommendation-target-id=\"{id}\"").Replace($"data-item-id=\"{captured}\"", $"data-item-id=\"{id}\"").Replace(captured, id.ToString()) : html;
    }

    [GeneratedRegex(@"<div class=""price-container-text"">.*?<div class=""action-button"">\s*<button.*?</button>.*?</div>", RegexOptions.Singleline)] private static partial Regex PriceBlock();
    [GeneratedRegex(@"<button type=""button""\s+class=""[^""]*PurchaseButton[^""]*"".*?</button>", RegexOptions.Singleline)] private static partial Regex BuyButton();
    [GeneratedRegex(@"<div class=""request-error-page-content"">.*?</a></div></div></div>", RegexOptions.Singleline)] private static partial Regex ErrorBlock();
    [GeneratedRegex(@"<(?:link\b[^>]*data-bundlename=""Chat""[^>]*>|script\b[^>]*data-bundlename=""(?:Contacts|Chat|DynamicLocalizationResourceScript_Feature\.Chat)""[^>]*></script>)")] private static partial Regex ChatTags();
    [GeneratedRegex(@"(<div class=""container-list bundle-items"">\s*<h3>[^<]*</h3>\s*<ul class=""hlist item-cards"">).*?(</ul>)", RegexOptions.Singleline)] private static partial Regex BundleCards();
    [GeneratedRegex(@"data-item-id=""(\d+)""")] private static partial Regex CapturedItem();
    [GeneratedRegex(@"(<div class=""border-bottom item-name-container"">\s*<h2>)[^<]*(</h2>)")] private static partial Regex ItemHeading();
    [GeneratedRegex(@"^/bundles/(\d+)(/[^/]*)?$")] private static partial Regex BundlePath();
    [GeneratedRegex(@"^/users/\d+/trade$")] private static partial Regex TradeWithPath();
    [GeneratedRegex(@"<span title=""[^""]*"" class=""text-favorite [^""]*"" id=""result"">[^<]*</span>")] private static partial Regex FavoriteText();
    [GeneratedRegex(@"<span class=""rbx-tooltip""[^>]*>\s*<span class=""icon-label icon-limited[^""]*""></span>\s*</span>")] private static partial Regex RestrictionIcon();
    [GeneratedRegex(@"<asset-resale-pane[^>]*></asset-resale-pane>")] private static partial Regex ResalePane();
    [GeneratedRegex(@"<span class=""text-label"">By <a [^>]*>[^<]*</a></span>")] private static partial Regex ItemCreator();
    [GeneratedRegex(@"https://tr\.rbxcdn\.com/[A-Za-z0-9]+/420/420/[A-Za-z_]+/Png")] private static partial Regex ItemPicture();
    [GeneratedRegex(@"(<div class=""text-label field-label price-label"">)[^<]*(</div>)")] private static partial Regex PriceLabel();
    [GeneratedRegex(@"(<span class=""text-robux-lg[^""]*"">)[^<]*(</span>)")] private static partial Regex PriceValue();
    [GeneratedRegex(@"<div class=""font-caption-body item-note has-price-label"">.*?</div>", RegexOptions.Singleline)] private static partial Regex Resellers();
    [GeneratedRegex(@"(<p[^>]*class=""[^""]*description-content[^""]*"">)[^<]*(</p>)")] private static partial Regex DescriptionText();
    [GeneratedRegex(@"(<span id=""type-content""[^>]*>)[^<]*(</span>)")] private static partial Regex TypeText();
    [GeneratedRegex(@"<a class=""text-name item-genre[^>]*>[^<]*</a>")] private static partial Regex GenreLink();

    // The 2021 pages are compiled by AngularJS, which runs {{...}} found in the text: a zero-width space keeps a person's braces as text.
    static string E(string? s) => Regex.Replace(WebUtility.HtmlEncode(s ?? ""), @"\{(?=\{)", "{\u200B");

    [GeneratedRegex(@"^/users/(\d+)/profile/?$")] private static partial Regex ProfilePath();
    [GeneratedRegex(@"^/games/(\d+)(/[^/]*)?/?$")] private static partial Regex GamePath();
    [GeneratedRegex(@"<head[^>]*>|<meta charset[^>]*>", RegexOptions.IgnoreCase)] private static partial Regex Head();
    [GeneratedRegex(@"<link[^>]+rel=[""']?(?:shortcut |apple-touch-)?icon[^>]*>", RegexOptions.IgnoreCase)] private static partial Regex FavIcon();
    [GeneratedRegex(@"(<span class=""thumbnail-span-original hidden""[^>]*><img [^>]*?src=)[^ >]+([^>]*>)")] private static partial Regex OriginalAvatar();
    [GeneratedRegex(@"<meta name=[""']?user-data[""']?[^>]*>")] private static partial Regex UserData();
    [GeneratedRegex(@"data-friendscount=[""']?\d+[""']?")] private static partial Regex FriendsCount();
    [GeneratedRegex(@"data-followerscount=[""']?\d+[""']?")] private static partial Regex FollowersCount();
    [GeneratedRegex(@"data-followingscount=[""']?\d+[""']?")] private static partial Regex FollowingsCount();
    [GeneratedRegex(@"<ul class=accoutrement-items-container>.*?</ul>", RegexOptions.Singleline)] private static partial Regex WornLists();
    [GeneratedRegex(@"(favorite-games-container[^>]*>.*?<ul class=""hlist game-cards"">).*?(</ul>)", RegexOptions.Singleline)] private static partial Regex FavoriteCards();
    [GeneratedRegex(@"(<div class=carousel-inner role=listbox>).*?(<a class=""left carousel-control"")", RegexOptions.Singleline)] private static partial Regex Slides();
    [GeneratedRegex(@"(<ul class=""[^""]*game-stats-container[^""]*"">).*?(</ul>)", RegexOptions.Singleline)] private static partial Regex Stats();
    [GeneratedRegex(@"(<pre class=""text game-description linkify"">).*?(</pre>)", RegexOptions.Singleline)] private static partial Regex Description();
    [GeneratedRegex(@"(<div class=game-creator><span class=text-label>By</span> )<a class=text-name[^>]*>[^<]*</a>")] private static partial Regex Creator();
}
