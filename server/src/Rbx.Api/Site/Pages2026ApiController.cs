using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;






[ApiController]
public class Pages2026ApiController(AppDb db) : ControllerBase
{
    static readonly Lazy<JsonObject> Config = new(() =>
        JsonNode.Parse(System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Site", "platform-config-2026.json")))!.AsObject());
    IActionResult Recorded(string key) => Content(Config.Value[key]?.ToJsonString() ?? "{}", "application/json");

    
    [HttpGet("/_h/inventory/v1/users/{id:long}/categories")] public IActionResult Categories(long id) => Recorded("/inventory/v1/categories");
    [HttpGet("/_h/inventory/v1/users/{id:long}/categories/favorites")] public IActionResult FavCategories(long id) => Recorded("/inventory/v1/categories/favorites");

    
    [HttpGet("/_h/inventory/v2/users/{id:long}/inventory/{assetTypeId:int}")]
    public async Task<object> InventoryByType(long id, int assetTypeId, [FromQuery] int limit = 100, [FromQuery] string? cursor = null, [FromQuery] string sortOrder = "Desc")
    {
        var me = HttpContext.CurrentUserOrNull();
        var u = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) ?? throw ApiException.BadRequest(1, "The user is invalid.");
        if (!await Privacy.SeesInventory(db, me?.Id, u)) throw ApiException.Forbidden(11, "You don't have permissions to view the specified user's inventory.");
        var q = db.UserAssets.AsNoTracking().Where(a => a.UserId == id && a.Item.AssetTypeId == assetTypeId);
        q = sortOrder == "Asc" ? q.OrderBy(a => a.Id) : q.OrderByDescending(a => a.Id);
        var skip = int.TryParse(cursor, out var c) && c > 0 ? c : 0; limit = Math.Clamp(limit, 1, 100);
        var rows = await q.Skip(skip).Take(limit + 1).Select(a => new { a.Id, a.CatalogItemId, a.Item.Name, a.SerialNumber, a.AcquiredAt, a.Collectible }).ToListAsync();
        return new
        {
            previousPageCursor = skip > 0 ? Math.Max(0, skip - limit).ToString() : null, nextPageCursor = rows.Count > limit ? (skip + limit).ToString() : null,
            data = rows.Take(limit).Select(r => new
            {
                userAssetId = r.Id, assetId = r.CatalogItemId, assetName = r.Name, collectibleItemId = (string?)null,
                collectibleItemInstanceId = r.Collectible ? r.Id.ToString() : null, serialNumber = r.SerialNumber,
                owner = new { userId = id, username = u.Username, buildersClubMembershipType = 0 }, created = r.AcquiredAt, updated = r.AcquiredAt,
            }),
        };
    }

    [HttpGet("/_h/catalog/v1/favorites/users/{id:long}/favorites/{assetTypeId:int}/assets")]
    public async Task<object> FavoriteAssets(long id, int assetTypeId, [FromQuery] int limit = 100, [FromQuery] string? cursor = null)
    {
        var skip = int.TryParse(cursor, out var c) && c > 0 ? c : 0; limit = Math.Clamp(limit, 1, 100);
        var rows = await db.ItemFavorites.AsNoTracking().Where(f => f.UserId == id).Join(DropGate.Discoverable(db, db.CatalogItems).Where(i => i.AssetTypeId == assetTypeId), f => f.CatalogItemId, i => i.Id, (f, i) => new { i, f.CreatedAt })
            .OrderByDescending(x => x.CreatedAt).Skip(skip).Take(limit + 1).ToListAsync();
        var held = await LandingAssetsController.HeldFromAsync(HttpContext, db, rows.Select(r => r.i));
        var names = await Controllers.CatalogController.CreatorNames(db, rows.Select(r => r.i));
        var lowest = await Controllers.CatalogController.LowestResales(db, rows.Select(r => r.i.Id).ToList());
        return new
        {
            previousPageCursor = skip > 0 ? Math.Max(0, skip - limit).ToString() : null, nextPageCursor = rows.Count > limit ? (skip + limit).ToString() : null,
            data = rows.Take(limit).Where(r => !held.Contains(r.i.Id)).Select(r => Controllers.CatalogController.Details(r.i, names.GetValueOrDefault((r.i.CreatorType, r.i.CreatorTargetId), ""), DateTime.UtcNow, null, lowest.GetValueOrDefault(r.i.Id))),
        };
    }

    [HttpGet("/_h/catalog/v2/recommendations/user-inventory")]
    public async Task<object> InventoryRecommendations([FromQuery] int assetTypeId, [FromQuery] int numItems = 6)
    {
        var items = await DropGate.Discoverable(db, db.CatalogItems.AsNoTracking()).Where(i => i.TakenDownAt == null && i.TakedownReason != Rbx.Api.Controllers.CatalogController.Hidden && i.AssetTypeId == assetTypeId && i.IsForSale).OrderByDescending(i => i.FavoriteCount).Take(Math.Clamp(numItems, 1, 20)).ToListAsync();
        var names = await Controllers.CatalogController.CreatorNames(db, items);
        return new { data = items.Select(i => Controllers.CatalogController.Details(i, names.GetValueOrDefault((i.CreatorType, i.CreatorTargetId), ""), DateTime.UtcNow)) };
    }

    
    [HttpGet("/_h/itemconfiguration/v1/collectibles/check-item-configuration-access")] public object ConfigAccess() => new { isAllowed = false, deniedReason = 17 };
    [HttpGet("/_h/adconfiguration/v2/sponsored-campaigns/multi-get-can-user-sponsor")]
    public object CanSponsor([FromQuery] string? campaignTargetIds) => (campaignTargetIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToDictionary(x => x, _ => false);

    
    [HttpGet("/_h/avatar/v2/avatar/avatar")]
    [HttpGet("/_h/avatar/avatar/avatar")]
    [HttpGet("/_h/avatar/v2/avatar/avatar-fetch")]
    [HttpGet("/_h/avatar/v2/avatar/users/{userId:long}/avatar")]
    public async Task<object> AvatarV2()
    {
        
        var asked = RouteData.Values["userId"]?.ToString() ?? Request.Query["userId"].FirstOrDefault();
        long? userId = long.TryParse(asked, out var parsed) ? parsed : null;
        
        var id = userId ?? HttpContext.RequireUser().Id;
        if (userId is not null && !await db.Users.AnyAsync(u => u.Id == id)) return NotFound();
        var (a, worn) = await AvatarRender.StateAsync(db, id);
        string H(int c) => AvatarEditorApiController.HexOf(c);
        var (shirt, pants) = AvatarRender.DefaultClothing(a, worn.Select(w => w.Item));
        var dressed = new[] { (Id: shirt, Type: 11), (Id: pants, Type: 12) }.Where(d => d.Id is not null).Select(d => new { assetId = d.Id!.Value, assetTypeId = d.Type });
        if (userId is not null)
            return new
            {
                resolvedAvatarType = a.AvatarType,
                scales = new { height = a.Height, width = a.Width, head = a.Head, depth = a.Depth, proportion = a.Proportion, bodyType = a.BodyType },
                bodyColor3s = new { headColor3 = H(a.HeadColorId), torsoColor3 = H(a.TorsoColorId), rightArmColor3 = H(a.RightArmColorId), leftArmColor3 = H(a.LeftArmColorId), rightLegColor3 = H(a.RightLegColorId), leftLegColor3 = H(a.LeftLegColorId) },
                playerAvatarType = a.AvatarType,
                assets = worn.Select(w => new { id = w.Item.SourceAssetId ?? w.Item.Id, name = w.Item.Name, assetType = new { id = w.Item.AssetTypeId, name = AvatarController.TypeNames.GetValueOrDefault(w.Item.AssetTypeId, "Unknown") }, currentVersionId = 0 })
                                                                                                                                                   
                    .Concat(dressed.Select(d => new { id = d.assetId, name = d.assetTypeId == 11 ? "Default Shirt" : "Default Pants", assetType = new { id = d.assetTypeId, name = d.assetTypeId == 11 ? "Shirt" : "Pants" }, currentVersionId = 0 })),
                
                assetAndAssetTypeIds = worn.Select(w => new { assetId = w.Item.SourceAssetId ?? w.Item.Id, assetTypeId = w.Item.AssetTypeId }).Concat(dressed),
                defaultShirtApplied = shirt is not null, defaultPantsApplied = pants is not null,
                emotes = await AvatarEmotes.ListAsync(db, id),
            };
        return new
        {
            resolvedAvatarType = a.AvatarType,
            scales = new { height = a.Height, width = a.Width, head = a.Head, depth = a.Depth, proportion = a.Proportion, bodyType = a.BodyType },
            playerAvatarType = a.AvatarType,
            bodyColor3s = new { headColor3 = H(a.HeadColorId), torsoColor3 = H(a.TorsoColorId), rightArmColor3 = H(a.RightArmColorId), leftArmColor3 = H(a.LeftArmColorId), rightLegColor3 = H(a.RightLegColorId), leftLegColor3 = H(a.LeftLegColorId) },
            assets = worn.Select(w => new { id = w.Item.Id, name = w.Item.Name, assetType = new { id = w.Item.AssetTypeId, name = AvatarController.TypeNames.GetValueOrDefault(w.Item.AssetTypeId, "Unknown") }, currentVersionId = 0 }),
            defaultShirtApplied = shirt is not null, defaultPantsApplied = pants is not null, emotes = await AvatarEmotes.ListAsync(db, id), equippedBackgroundAssetId = worn.Where(w => w.Item.AssetTypeId == ProfileBackgrounds.AssetType).Select(w => (long?)w.Item.Id).FirstOrDefault(),
        };
    }

    
    [HttpGet("/_h/avatar/v2/avatar/users/{userId:long}/outfits")]
    public async Task<object> OutfitsV2(long userId)
    {
        var rows = await db.UserOutfits.AsNoTracking().Where(o => o.UserId == userId).OrderByDescending(o => o.Id).Take(50).Select(o => new { o.Id, o.Name }).ToListAsync();
        return new { data = rows.Select(o => new { id = o.Id, name = o.Name, isEditable = true, outfitType = "Avatar" }), paginationToken = "" };
    }

    
    [HttpGet("/_h/groups/v1/groups/search/metadata")]
    public IActionResult GroupSearchMeta() => new JsonResult(new { SuggestedGroupKeywords = new[] { "All communities" }, ShowFriendsGroupsSort = false }, new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = null });
    [HttpGet("/_h/groups/v1/groups/configuration/metadata")] public IActionResult GroupConfigMeta() => Recorded("/groups/v1/groups/configuration/metadata");
    [HttpGet("/_h/groups/v1/groups/{id:long}/product-features")] public IActionResult GroupFeatures(long id) => Recorded("/groups/v1/product-features");

    
    [HttpGet("/_h/games/v2/groups/{id:long}/gamesv2")]
    public async Task<object> GroupGames(long id, [FromQuery] int limit = 10)
    {
        var games = await db.Experiences.AsNoTracking().Where(e => e.CreatorType == CreatorType.Group && e.CreatorTargetId == id && e.IsPublic).OrderByDescending(e => e.Id).Take(Math.Clamp(limit, 1, 100)).ToListAsync();
        return new
        {
            previousPageCursor = (string?)null, nextPageCursor = (string?)null,
            data = games.Select(e => new { id = e.Id, name = e.Name, description = e.Description, creator = new { id = e.CreatorTargetId, type = "Group" },
                rootPlace = new { id = e.RootPlaceId, type = "Place" }, created = e.CreatedAt, updated = e.CreatedAt, placeVisits = 0 }),
        };
    }

    
    [HttpGet("/_h/apis/music-discovery/v1/experience-songs")] public object Songs() => new { };
    [HttpGet("/_h/apis/explore-api/v1/get-sort-ids")] public IActionResult SortIds() => Recorded("/explore-api/v1/get-sort-ids");
    [HttpGet("/_h/apis/asset-text-filter-settings/public/universe/{universeId:long}")] public object TextFilter(long universeId) => new { Profanity = false };

    
    
    // Search results as Roblox's omni-search returns them (reference/captures/search/omni-search-games.json): one group per game,
    // ranked by relevance, 40 a page. The first result of the first page is the "top result": emphasis = true plus its
    // description and creator, which makes the page draw it as the big card; the others leave those blank, as Roblox does.
    [HttpGet("/_h/apis/search-api/omni-search")]
    public async Task<object> OmniSearch([FromQuery] string? searchQuery, [FromServices] Rbx.Api.Infrastructure.CreatorStore store, [FromQuery] string? verticalType = null, [FromQuery] string? pageToken = null)
    {
        var q = (searchQuery ?? "").Trim();
        if (string.Equals(verticalType, "user", StringComparison.OrdinalIgnoreCase)) return await People(q, pageToken);
        const int pageSize = 40;
        var start = 0;
        if (!string.IsNullOrEmpty(pageToken))
            try { using var t = System.Text.Json.JsonDocument.Parse(Convert.FromBase64String(pageToken)); start = Math.Max(0, t.RootElement.GetProperty("start").GetInt32()); }
            catch (Exception e) when (e is FormatException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException) { }
        var lower = q.ToLowerInvariant();
        var pattern = "%" + Rbx.Api.Controllers.Like.Escape(q) + "%";
        var candidates = await db.Experiences.AsNoTracking()
            .Where(e => e.IsPublic && (q.Length == 0 || EF.Functions.ILike(e.Name, pattern, "\\")))
            .Select(e => new { e.Id, e.RootPlaceId, e.Name, e.Description, e.CreatorType, e.CreatorTargetId, e.Visits })
            .Take(1000).ToListAsync();
        var ids = candidates.Select(e => e.Id).ToList();
        var votes = await db.ExperienceVotes.Where(v => ids.Contains(v.ExperienceId)).GroupBy(v => v.ExperienceId)
            .Select(g => new { g.Key, Up = g.Count(v => v.Up), Down = g.Count(v => !v.Up) }).ToDictionaryAsync(x => x.Key);
        var playing = Occupancy.For(HttpContext);
        // Relevance: exact name, then names that start with the query, then the rest; within each, live players, likes, visits.
        var ranked = candidates
            .Select(e => new { e, players = playing(e.Id, e.RootPlaceId), up = votes.GetValueOrDefault(e.Id)?.Up ?? 0, down = votes.GetValueOrDefault(e.Id)?.Down ?? 0,
                tier = q.Length == 0 ? 2 : e.Name.ToLowerInvariant() == lower ? 0 : e.Name.ToLowerInvariant().StartsWith(lower) ? 1 : 2 })
            .OrderBy(x => x.tier).ThenByDescending(x => x.players).ThenByDescending(x => x.up - x.down).ThenByDescending(x => x.e.Visits).ThenBy(x => x.e.Id)
            .ToList();
        var page = ranked.Skip(start).Take(pageSize).ToList();
        var top = start == 0 ? page.FirstOrDefault() : null;
        (string Name, bool Verified)? creator = null;
        if (top is not null)
            creator = top.e.CreatorType == CreatorType.User
                ? await db.Users.Where(u => u.Id == top.e.CreatorTargetId).Select(u => new ValueTuple<string, bool>(u.Username, u.HasVerifiedBadge)).FirstOrDefaultAsync()
                : await db.Groups.Where(g => g.Id == top.e.CreatorTargetId).Select(g => new ValueTuple<string, bool>(g.Name, false)).FirstOrDefaultAsync();
        static string Slug(string name) { var x = System.Text.RegularExpressions.Regex.Replace(name, "[^A-Za-z0-9]+", "-").Trim('-'); return x.Length == 0 ? "unnamed" : x; }
        var end = start + pageSize >= ranked.Count;
        return new
        {
            searchResults = page.Select(x =>
            {
                var isTop = ReferenceEquals(x, top);
                var maturity = store.Read(x.e.Id).ContentMaturity is { Length: > 0 } m ? m : "Minimal";
                return new
                {
                    contentGroupType = "Game", topicId = "Invalid",
                    contents = new[] { new
                    {
                        universeId = x.e.Id, name = x.e.Name, description = isTop ? x.e.Description : "", playerCount = x.players,
                        totalUpVotes = x.up, totalDownVotes = x.down, emphasis = isTop, isSponsored = false, nativeAdData = "",
                        creatorName = isTop ? creator?.Name ?? "" : "", creatorHasVerifiedBadge = isTop && creator?.Verified == true,
                        creatorId = isTop ? x.e.CreatorTargetId : 0, rootPlaceId = x.e.RootPlaceId, minimumAge = maturity == "Restricted" ? 17 : 0,
                        ageRecommendationDisplayName = "Maturity: " + maturity, contentMaturity = maturity.ToLowerInvariant(),
                        canonicalUrlPath = $"/games/{x.e.RootPlaceId}/{Slug(x.e.Name)}", primaryWideVideoAssetId = (long?)null,
                        contentType = "Game", contentId = x.e.Id, defaultLayoutData = new { },
                    } },
                };
            }),
            nextPageToken = end ? "" : Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"{{\"start\":{start + pageSize},\"count\":{pageSize},\"endOfPage\":false}}")),
            filteredSearchQuery = (string?)null, vertical = "Game",
            sorts = new[] { new { topicId = "Invalid", treatmentType = (string?)null, feedItemKey = (string?)null, topicLayoutData = new
            {
                componentType = "GridTile", numOfRows = -1, minNumOfRows = 0, enableCollectionLayout = false, containedTile = false,
                enableCollectionGrid = true, personalizedRecommendationsSurfaceKey = "Search_Omnisearch_Experiences",
            } } },
            paginationMethod = "Scroll", sdui = (object?)null,
        };
    }

    
    async Task<object> People(string q, string? pageToken)
    {
        const int size = 20;
        var skip = int.TryParse(pageToken, out var n) && n > 0 ? n : 0;
        var users = new List<object>();
        var more = false;
        if (q.Length is >= 1 and <= 50)
        {
            var pattern = "%" + Rbx.Api.Controllers.Like.Escape(q) + "%";
            var lower = q.ToLower();
            // an exact previous username finds its account too, as on Roblox
            var renamed = db.UsernameHistory.Where(h => h.Username.ToLower() == lower).Select(h => h.UserId);
            var rows = await db.Users.AsNoTracking().Where(u => u.Id > 0 && (EF.Functions.ILike(u.Username, pattern, "\\") || EF.Functions.ILike(u.DisplayName, pattern, "\\") || renamed.Contains(u.Id)))
                .OrderByDescending(u => u.Username.ToLower() == lower).ThenByDescending(u => renamed.Contains(u.Id)).ThenBy(u => u.Username.Length).ThenBy(u => u.Id)
                .Skip(skip).Take(size + 1).Select(u => new { u.Id, u.Username, u.DisplayName, u.HasVerifiedBadge }).ToListAsync();
            more = rows.Count > size;
            var page = rows.Take(size).ToList();
            var pageIds = page.Select(u => u.Id).ToList();
            var history = (await db.UsernameHistory.Where(h => pageIds.Contains(h.UserId)).OrderByDescending(h => h.ChangedAt).Select(h => new { h.UserId, h.Username }).ToListAsync())
                .GroupBy(h => h.UserId).ToDictionary(g => g.Key, g => g.Select(h => h.Username).ToArray());
            users.AddRange(page.Select(u =>
            {
                var prev = history.GetValueOrDefault(u.Id);
                var match = prev?.Any(p => p.Equals(q, StringComparison.OrdinalIgnoreCase)) == true && !u.Username.Equals(q, StringComparison.OrdinalIgnoreCase);
                return (object)new
                {
                username = u.Username, displayName = u.DisplayName, previousUsernames = match ? prev : null, isPreviousUsernameMatch = match,
                hasVerifiedBadge = u.HasVerifiedBadge, contentType = "User", contentId = u.Id, defaultLayoutData = (object?)null,
                };
            }));
        }
        return new
        {
            searchResults = users.Count == 0 ? Array.Empty<object>() : new object[] { new { contentGroupType = "User", contents = users, topicId = "" } },
            nextPageToken = more ? (skip + size).ToString() : "", filteredSearchQuery = q, vertical = "User", sorts = (object?)null, paginationMethod = "Scroll",
        };
    }

    [HttpGet("/_h/apis/games-autocomplete/v1/get-suggestion/{prefix}")]
    public async Task<object> GameSuggest(string prefix)
    {
        var names = await db.Experiences.AsNoTracking().Where(e => e.IsPublic && EF.Functions.ILike(e.Name, Rbx.Api.Controllers.Like.Escape(prefix) + "%", "\\")).OrderBy(e => e.Name).Take(8).Select(e => e.Name).ToListAsync();
        return new { prefix, algorithmName = "site", entries = names.Select(n => new { type = 1, score = 0, universeId = 0, canonicalTitle = (string?)null, thumbnailUrl = (string?)null, searchQuery = n.ToLowerInvariant(), trendingSearchStartDateTime = (string?)null }) };
    }

    [HttpGet("/_h/apis/autocomplete-avatar/v2/suggest")]
    public async Task<object> AvatarSuggest([FromQuery] string? prefix, [FromQuery] int limit = 10)
    {
        var p = (prefix ?? "").Trim();
        var names = await DropGate.Discoverable(db, db.CatalogItems.AsNoTracking()).Where(i => i.TakenDownAt == null && i.AssetTypeId != 1 // a clothing template's picture carries its item's name
                && i.TakedownReason != Rbx.Api.Controllers.CatalogController.Hidden && EF.Functions.ILike(i.Name, Rbx.Api.Controllers.Like.Escape(p) + "%", "\\")).OrderBy(i => i.Name).Select(i => i.Name).Distinct().Take(Math.Clamp(limit, 1, 20)).ToListAsync();
        return new { Args = new { Prefix = p, Limit = limit, Algo = (string?)null }, Data = names.Select((n, k) => new { Query = n.ToLowerInvariant(), Score = 1000 - k, Meta = (object?)null }) };
    }

    
    [HttpGet("/_h/accountsettings/v1/account/settings/account-country")]
    [HttpGet("/v1/account/settings/account-country")]
    public object Country() => new { value = new { countryName = "United States", subdivisionIso = (string?)null, localizedSubdivision = (string?)null, localizedName = "United States", countryId = 1 } };

    
    [HttpGet("/my/settings/json")]
    [HttpGet("/_h/assetgame/my/settings/json")]
    public async Task<IActionResult> SettingsJson()
    {
        var me = HttpContext.RequireUser();
        var u = await db.Users.AsNoTracking().SingleAsync(x => x.Id == me.Id);
        var premium = await db.PremiumMemberships.AnyAsync(m => m.UserId == me.Id && m.ExpiresAt > DateTime.UtcNow);
        var o = Config.Value["/www/my/settings/json"]!.DeepClone().AsObject();
        o["UserId"] = u.Id; o["Name"] = u.Username; o["DisplayName"] = u.DisplayName; o["ClientIpAddress"] = "";
        o["RobuxRemainingForUsernameChange"] = Math.Max(0, Rbx.Api.Controllers.AccountController.UsernamePrice - u.Robux); o["AccountAgeInDays"] = (int)(DateTime.UtcNow - u.CreatedAt).TotalDays; o["IsPremium"] = premium; o["UserAbove13"] = !u.IsUnder13; o["CanTrade"] = true;
        
        o["MyAccountSecurityModel"]!["TwoStepVerificationViewModel"]!["UserId"] = u.Id;
                                                                                                                                        
                                                                                                                                                   
        var discordLinked = await db.EconomyAccounts.AsNoTracking().AnyAsync(a => a.UserId == me.Id && a.DiscordId != null);
        o["IsDiscordLinked"] = discordLinked;
        // The real email (Site/Security/EmailVerification) when one is set; otherwise the linked Discord still counts as a
        // verified contact, so the verified-email gates ("Finish Account Setup" etc.) don't nag Discord-linked accounts.
        var email = await Site.Security.EmailVerification.StateAsync(db, me.Id);
        var hasEmail = email.Email is not null || email.Pending is not null;
        o["IsEmailOnFile"] = hasEmail || discordLinked;
        o["IsEmailVerified"] = hasEmail ? email.Pending is null && email.VerifiedAt is not null : discordLinked;
        o["MyAccountSecurityModel"]!["IsTwoStepEnabled"] = await TwoStepController.IsEnabled(db, me.Id);
        o["MyAccountSecurityModel"]!["TwoStepVerificationViewModel"]!["IsEnabled"] = o["MyAccountSecurityModel"]!["IsTwoStepEnabled"]!.GetValue<bool>();
        return Content(o.ToJsonString(), "application/json");
    }

    [HttpGet("/_h/apis/transaction-records/v1/users/{id:long}/transaction-types")]
    public async Task<IActionResult> TransactionTypes(long id)
    {
        var me = HttpContext.RequireUser();
        if (me.Id != id) throw ApiException.Forbidden(0, "Not authorized.");
        var kinds = await db.Transactions.Where(t => t.UserId == id).Select(t => t.Kind).Distinct().ToListAsync();
        bool H(params TransactionKind[] k) => kinds.Any(k.Contains);
        // The Transactions bundle reads these flags in PascalCase (HasSale, ...), as Roblox sends them, so skip the default
        // camelCase policy. It builds both the summary rows and the "Type of Transaction" options from them.
        return new JsonResult(new
        {
            HasPurchase = H(TransactionKind.Purchase, TransactionKind.ResalePurchase, TransactionKind.GiftSent), HasSale = H(TransactionKind.Sale, TransactionKind.ResaleSale), HasAffiliatePayout = false, HasAffiliateSale = false,
            HasGroupPayout = H(TransactionKind.GroupPayout), HasCurrencyPurchase = H(TransactionKind.CurrencyPurchase), HasTradeRobux = H(TransactionKind.Trade), HasPremiumStipend = H(TransactionKind.PremiumStipend),
            HasEngagementPayout = false, HasGroupEngagementPayout = false, HasAdSpend = false, HasDevEx = false, HasPendingRobux = await db.SalePayouts.AnyAsync(p => p.UserId == id && p.ReleasedAt == null), HasIndividualToGroup = false, HasCSAdjustment = H(TransactionKind.Adjustment),
            HasAdsRevsharePayout = false, HasGroupAdsRevsharePayout = false, HasSubscriptionsRevsharePayout = false, HasGroupSubscriptionsRevsharePayout = false, HasPublishingAdvanceRebates = false,
            HasLicensingPayment = false, HasTransfer = false, HasRobloxSelectTransfer = false, HasPrivateServerEngagementPayout = false, HasCreatorRewardsPayout = false, HasSubscriptionReferralPayout = false, HasGifts = H(TransactionKind.GiftReceived),
        }, new System.Text.Json.JsonSerializerOptions());
    }

    
    // The list behind each "Type of Transaction" option. transactionType is the request enum (Sale, PremiumStipend, ...);
    // each row's transactionType is the display string the bundle maps back ("Builders Club Stipend", ...).
    static readonly Dictionary<string, (TransactionKind[] Kinds, string Label)> TxTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Purchase"] = ([TransactionKind.Purchase, TransactionKind.ResalePurchase, TransactionKind.GiftSent], "Purchase"),
        ["Sale"] = ([TransactionKind.Sale, TransactionKind.ResaleSale], "Sale"),
        ["CurrencyPurchase"] = ([TransactionKind.CurrencyPurchase], "Currency Purchase"),
        ["PremiumStipend"] = ([TransactionKind.PremiumStipend], "Builders Club Stipend"),
        ["GroupPayout"] = ([TransactionKind.GroupPayout], "Group Revenue Payout"),
        ["CsAdjustment"] = ([TransactionKind.Adjustment], "CS Adjustment"),
        ["TradeRobux"] = ([TransactionKind.Trade], "Trade System Trade"),
        // Gift Robux (GiftingController): "Gifts Received"; the sender's side is a purchase.
        ["Gifts"] = ([TransactionKind.GiftReceived], "Purchase"),
    };

    [HttpGet("/_h/apis/transaction-records/v1/users/{id:long}/transactions")]
    public async Task<IActionResult> TransactionList(long id, [FromQuery] string? transactionType, [FromQuery] string? cursor, [FromQuery] int limit = 10)
    {
        var me = HttpContext.RequireUser();
        if (me.Id != id) throw ApiException.Forbidden(0, "Not authorized.");
        if (transactionType is null || !TxTypes.TryGetValue(transactionType, out var type))
            return BadRequest(new { errors = new[] { new { code = 1, message = "Invalid transaction type." } } });
        limit = limit is 10 or 25 or 50 or 100 ? limit : 10;
        var q = db.Transactions.AsNoTracking().Where(t => t.UserId == id && type.Kinds.Contains(t.Kind));
        if (long.TryParse(cursor, out var before)) q = q.Where(t => t.Id < before);
        var rows = await q.OrderByDescending(t => t.Id).Take(limit + 1).ToListAsync();
        var more = rows.Count > limit; if (more) rows.RemoveAt(limit);

        var userIds = rows.Select(r => r.CounterpartyUserId).OfType<long>().Distinct().ToList();
        var groupIds = rows.Select(r => r.CounterpartyGroupId).OfType<long>().Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Username);
        var groups = await db.Groups.AsNoTracking().Where(g => groupIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.Name);
        // Rows only keep the item's name; resolve it back to the catalog item so the description links like Roblox's.
        var itemish = rows.Where(r => r.Kind is TransactionKind.Purchase or TransactionKind.Sale or TransactionKind.ResalePurchase or TransactionKind.ResaleSale)
            .Select(r => r.Description).Distinct().ToList();
        var items = (await db.CatalogItems.AsNoTracking().Where(c => itemish.Contains(c.Name)).Select(c => new { c.Id, c.Name, c.ItemType }).ToListAsync())
            .GroupBy(c => c.Name).ToDictionary(g => g.Key, g => g.OrderBy(c => c.Id).First());

        var rowIds = rows.Select(r => r.Id).ToList();
        var pending = (await db.SalePayouts.AsNoTracking().Where(p => p.TransactionId != null && rowIds.Contains(p.TransactionId.Value) && p.ReleasedAt == null)
            .Select(p => p.TransactionId!.Value).ToListAsync()).ToHashSet();
        var data = rows.Select(r =>
        {
            object agent = r.CounterpartyGroupId is { } g ? new { id = g, type = "Group", name = groups.GetValueOrDefault(g, "") }
                : r.CounterpartyUserId is { } u ? new { id = u, type = "User", name = users.GetValueOrDefault(u, "") }
                : new { id = 0L, type = "User", name = "Ryzon" }; // user 1 is a real account here, unlike Roblox
            object details = items.TryGetValue(r.Description, out var c)
                ? new { id = c.Id, name = c.Name, type = c.ItemType == ItemType.Bundle ? "Bundle" : "Asset" }
                : new { name = r.Description }; // no id: the bundle renders a falsy id as a literal "0"
            // Roblox's gift rows: a Purchase with transactionSubtype "GiftReceipt" ("Accepted {item}", agent = the sender) on the
            // recipient's side, and "Gift" with a recipient ("Gifted {item} to {recipient}") on the sender's.
            string? subtype = r.Kind switch { TransactionKind.GiftReceived => "GiftReceipt", TransactionKind.GiftSent => "Gift", _ => null };
            object? recipient = null;
            if (subtype is not null)
            {
                details = new { name = $"{Math.Abs(r.Amount):N0} Robux" };
                if (r.Kind == TransactionKind.GiftSent && r.CounterpartyUserId is { } to)
                    recipient = new { id = to, type = "User", name = users.GetValueOrDefault(to, "") };
            }
            return new
            {
                id = r.Id, idHash = r.Id.ToString("x8"), transactionType = type.Label, transactionSubtype = subtype, recipient, created = r.CreatedAt, isPending = pending.Contains(r.Id),
                agent, details, currency = new { amount = r.Amount, type = "Robux" }, purchaseToken = (string?)null,
            };
        }).ToList();
        return Ok(new { previousPageCursor = (string?)null, nextPageCursor = more ? rows[^1].Id.ToString() : null, data });
    }

    [HttpGet("/_h/apis/transaction-records/v1/users/{id:long}/transaction-totals")]
    public async Task<object> TransactionTotals(long id, [FromQuery] string? timeFrame)
    {
        var me = HttpContext.RequireUser();
        if (me.Id != id) throw ApiException.Forbidden(0, "Not authorized.");
        var since = timeFrame switch { "Day" => DateTime.UtcNow.AddDays(-1), "Week" => DateTime.UtcNow.AddDays(-7), "Month" => DateTime.UtcNow.AddDays(-30), "Year" => DateTime.UtcNow.AddDays(-365), _ => DateTime.MinValue };
        var t = await db.Transactions.Where(x => x.UserId == id && x.CreatedAt >= since).GroupBy(x => x.Kind).Select(g => new { g.Key, Sum = g.Sum(x => x.Amount) }).ToDictionaryAsync(x => x.Key, x => x.Sum);
        long S(params TransactionKind[] k) => k.Sum(x => t.GetValueOrDefault(x));
        long sales = S(TransactionKind.Sale, TransactionKind.ResaleSale), purchases = S(TransactionKind.Purchase, TransactionKind.ResalePurchase, TransactionKind.GiftSent);
        long tradeIn = await db.Transactions.Where(x => x.UserId == id && x.CreatedAt >= since && x.Kind == TransactionKind.Trade && x.Amount > 0).SumAsync(x => x.Amount);
        long tradeOut = await db.Transactions.Where(x => x.UserId == id && x.CreatedAt >= since && x.Kind == TransactionKind.Trade && x.Amount < 0).SumAsync(x => x.Amount);
        long inc = t.Values.Where(v => v > 0).Sum(), outg = t.Values.Where(v => v < 0).Sum();
        var pendingRobux = await db.SalePayouts.Where(p => p.UserId == id && p.ReleasedAt == null && p.CreatedAt >= since).SumAsync(p => p.Amount);
        return new
        {
            salesTotal = sales, purchasesTotal = purchases, affiliateSalesTotal = 0, groupPayoutsTotal = S(TransactionKind.GroupPayout), currencyPurchasesTotal = S(TransactionKind.CurrencyPurchase),
            premiumStipendsTotal = S(TransactionKind.PremiumStipend), tradeSystemEarningsTotal = tradeIn, tradeSystemCostsTotal = tradeOut, premiumPayoutsTotal = 0, groupPremiumPayoutsTotal = 0,
            adSpendTotal = 0, developerExchangeTotal = 0, pendingRobuxTotal = pendingRobux, incomingRobuxTotal = inc, outgoingRobuxTotal = outg, individualToGroupTotal = 0,
            csAdjustmentTotal = S(TransactionKind.Adjustment), adsRevsharePayoutsTotal = 0, groupAdsRevsharePayoutsTotal = 0, subscriptionsRevshareTotal = 0, groupSubscriptionsRevshareTotal = 0,
            subscriptionsRevshareOutgoingTotal = 0, groupSubscriptionsRevshareOutgoingTotal = 0, publishingAdvanceRebatesTotal = 0, affiliatePayoutTotal = 0, licensingPaymentTotal = 0,
        };
    }

    [HttpGet("/_h/apis/account-management-api/graphql/AccountSettingsQuery/{hash}")]
    public object AccountSettingsQuery(string hash)
    {
        var me = HttpContext.RequireUser();
        return new { data = new { userById = new { settings = new { notifications = new { promotionalOffers = new { channels = new[] { new { channel = new { value = "Email" },
            preference = new { selectedOption = new Dictionary<string, object> { ["__typename"] = "BooleanSelection", ["value"] = "Disabled", ["enabled"] = false } } } } } } },
            id = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("User:" + me.Id)) } } };
    }

    [HttpGet("/_h/apis/fiat-paid-access-service/v1/purchase/check-by-user")] public object PaidAccess() => new { hasPurchases = false };

    
    [HttpGet("/_h/groups/v1/groups/search")]
    public async Task<object> GroupSearch([FromQuery] string? keyword, [FromQuery] int limit = 25, [FromQuery] string? cursor = null)
    {
        var k = (keyword ?? "").Trim();
        var skip = int.TryParse(cursor, out var c) && c > 0 ? c : 0; limit = Math.Clamp(limit, 1, 100);
        var pattern = "%" + Rbx.Api.Controllers.Like.Escape(k) + "%";
        var rows = await db.Groups.AsNoTracking().Where(g => k == "" || k == "All communities" || EF.Functions.ILike(g.Name, pattern, "\\"))
            .Select(g => new { g, Members = db.GroupMembers.Count(m => m.GroupId == g.Id) }).OrderByDescending(x => x.Members).ThenBy(x => x.g.Id).Skip(skip).Take(limit + 1).ToListAsync();
        return new
        {
            keyword = k, previousPageCursor = skip > 0 ? Math.Max(0, skip - limit).ToString() : null, nextPageCursor = rows.Count > limit ? (skip + limit).ToString() : null,
            data = rows.Take(limit).Select(x => new { id = x.g.Id, name = x.g.Name, description = x.g.Description, memberCount = x.Members, previousName = (string?)null,
                publicEntryAllowed = x.g.JoinMode == JoinMode.Anyone, created = x.g.CreatedAt, updated = x.g.CreatedAt, hasVerifiedBadge = x.g.HasVerifiedBadge }),
        };
    }
}
