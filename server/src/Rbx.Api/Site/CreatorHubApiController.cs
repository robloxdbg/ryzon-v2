using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

             
                                                                                                                                
                                                                                                                                    
              
[ApiController]
public class CreatorHubApiController(AppDb db) : ControllerBase
{
                                                                                                                    

    [HttpGet("/_h/apis/creator-home-api/v1/groups")]
    public async Task<object> Groups()
    {
        var me = HttpContext.RequireUser();
                                                                            
                                                                         
        var rows = await db.Groups.AsNoTracking().Where(g => g.OwnerId == me.Id)
            .OrderBy(g => g.Name).ThenBy(g => g.Id)
            .Select(g => new { id = g.Id, name = g.Name, roleSetName = "Owner", createdAt = g.CreatedAt, hasVerifiedBadge = false })
            .ToListAsync();
        Response.Headers.CacheControl = "no-store";
        return new { groups = rows };
    }

                                                                                                                    

    async Task<bool> CanSee(CreatorType type, long target)
    {
        var me = HttpContext.RequireUser();
        return await new CreatorScope(db).CanManage(me.Id, type, target, CreatorScope.Experiences);
    }

    [HttpGet("/_h/apis/universes/v1/search")]
    public async Task<object> SearchUniverses([FromQuery(Name = "CreatorType")] string? creatorType, [FromQuery(Name = "CreatorTargetId")] long creatorTargetId,
        [FromQuery(Name = "PageSize")] int? pageSize, [FromQuery(Name = "PageIndex")] int? pageIndex, [FromQuery(Name = "Search")] string? search,
        [FromQuery(Name = "IsArchived")] bool? isArchived, [FromQuery(Name = "IsPublic")] bool? isPublic,
        [FromQuery(Name = "SortParam")] string? sortParam, [FromQuery(Name = "SortOrder")] string? sortOrder)
    {
        var type = string.Equals(creatorType, "Group", StringComparison.OrdinalIgnoreCase) ? CreatorType.Group : CreatorType.User;
        if (!await CanSee(type, creatorTargetId)) return new { data = Array.Empty<object>(), totalResults = 0, totalHits = 0 };
        var q = db.Experiences.AsNoTracking().Where(e => e.CreatorType == type && e.CreatorTargetId == creatorTargetId);
        if (isArchived == true) q = q.Where(_ => false);
        if (isPublic == true) q = q.Where(e => e.IsPublic);
        if (!string.IsNullOrWhiteSpace(search)) q = q.Where(e => EF.Functions.ILike(e.Name, "%" + search.Trim() + "%"));
        var desc = !string.Equals(sortOrder, "Asc", StringComparison.OrdinalIgnoreCase);
        q = (sortParam ?? "LastUpdated") switch
        {
            "Name" => desc ? q.OrderByDescending(e => e.Name) : q.OrderBy(e => e.Name),
            "DateCreated" or "Created" => desc ? q.OrderByDescending(e => e.CreatedAt) : q.OrderBy(e => e.CreatedAt),
            _ => desc ? q.OrderByDescending(e => e.UpdatedAt) : q.OrderBy(e => e.UpdatedAt),
        };
        var total = await q.CountAsync();
        var size = Math.Clamp(pageSize ?? 50, 1, 100);
        var rows = await q.Skip((pageIndex ?? 0) * size).Take(size).ToListAsync();
        var owner = type == CreatorType.User
            ? await db.Users.Where(u => u.Id == creatorTargetId).Select(u => u.Username).FirstOrDefaultAsync()
            : await db.Groups.Where(g => g.Id == creatorTargetId).Select(g => g.Name).FirstOrDefaultAsync();
        return new
        {
            totalResults = total, totalHits = total,
            nextResultIndex = (pageIndex ?? 0) * size + rows.Count < total ? (pageIndex ?? 0) * size + rows.Count : (int?)null,
            data = rows.Select(e => new
            {
                id = e.Id, name = e.Name, description = e.Description, rootPlaceId = e.RootPlaceId,
                isArchived = false, isActive = e.IsPublic, privacyType = e.IsPublic ? "Public" : "Private",
                creatorType = type.ToString(), creatorTargetId = e.CreatorTargetId, creatorName = owner,
                created = e.CreatedAt, updated = e.UpdatedAt, hasPublishedVersion = true,
                isTeamCreateEnabled = false, isShared = false,
            }),
        };
    }

                                                                                                                    

    [HttpGet("/_h/apis/barista-feature-flags/v1/override-status")]
    public object OverrideStatus() => new { };

    [HttpGet("/_h/apis/barista-feature-flags/v1/applications/{app}/namespaces/{ns}/flags")]
    public object Flags(string app, string ns) => new { flags = Array.Empty<object>() };

    [HttpGet("/_h/apis/creator-transparency-service/v1/creator-acknowledgments")]
    public object Acknowledgments() => new { creatorAcknowledgments = Array.Empty<object>() };

    [HttpGet("/_h/apis/core-content/v2/user/{userId:long}/publish-permissions")]
    public object PublishPermissions(long userId) => new
    {
        currentTier = (object?)null, tierOrder = Array.Empty<object>(), requirements = Array.Empty<object>(),
        ageBracket = "Over13", countryCode = "US", hasExemptSubscription = true,
    };

                                                                   
    internal static readonly string[] UgcTypes =
        ["Hat", "HairAccessory", "FaceAccessory", "NeckAccessory", "ShoulderAccessory", "FrontAccessory", "BackAccessory", "WaistAccessory",
         "TShirtAccessory", "ShirtAccessory", "PantsAccessory", "JacketAccessory", "SweaterAccessory", "ShortsAccessory", "DressSkirtAccessory",
         "EyebrowAccessory", "EyelashAccessory"];

                                                                                                                                  
    internal static bool IsUgcWhitelisted(User u)
    {
        try { return System.Text.Json.Nodes.JsonNode.Parse(u.Settings)?["ugcWhitelisted"]?.GetValue<bool>() == true; }
        catch { return false; }
    }

                                                                                                           
    static readonly int[] ClassicAssetTypes = [2, 11, 12];
    static readonly string[] ClassicTypes = ["TShirt", "Shirt", "ClassicPantsAsset"];

    [HttpGet("/_h/itemconfiguration/v1/permissions/item-types")]
    public async Task<object> ItemTypes()
    {
        var me = HttpContext.RequireUser();
        var u = await db.Users.AsNoTracking().FirstAsync(x => x.Id == me.Id);
        return new { allowedAssetTypes = IsUgcWhitelisted(u) ? UgcTypes.Concat(ClassicTypes).ToArray() : ClassicTypes, allowedBundleTypes = Array.Empty<string>() };
    }

    [HttpGet("/_h/itemconfiguration/v1/collectibles/metadata")]
    public object CollectiblesMetadata() => new { };

    [HttpGet("/_h/apis/affiliate-links/v1/links/metadata")]
    public object LinkMetadata() => new { };

    [HttpGet("/_h/apis/affiliate-links/v1/links/requirements")]
    public object LinkRequirements() => new { };

    [HttpGet("/_h/apis/toolbox-service/v1/frontend-flags/values")]
    public object ToolboxFlags() => new { };

    [HttpGet("/_h/apis/creator-notifications/v1/creator-stream-notifications/users/{userId:long}/notifications")]
    public object Notifications(long userId) => new { notifications = Array.Empty<object>(), unreadCount = 0 };

                                                                                                                    

    public class UniverseIds
    {
        public long[] universeIds { get; set; } = [];
    }

    [HttpPost("/_h/apis/team-create-service/v1/AreUniversesImpacted")]
    public object AreImpacted([FromBody] UniverseIds body) => new { Results = body.universeIds.Select(id => new { UniverseId = id, IsImpacted = false }) };

    // Studio's Start Page: none of these have Ryzon data, but an empty answer in the shape its models validate keeps it
    // from logging errors (release statuses, the unrated-experience banner, pinned experiences, Roblox's doc feed) and
    // takes its activity history writes.
    [HttpPost("/_h/apis/experience-releases/v1beta1/experience_releases_api/multi_release_statuses")]
    public object ReleaseStatuses() => new { universeIds = Array.Empty<long>(), releaseTypes = Array.Empty<string>() };

    [HttpGet("/_h/apis/creator-home-api/v1/users/{userId:long}/homepage/banner/experience-unrated")]
    public object UnratedBanner(long userId) => new { universeIds = Array.Empty<long>() };

    [HttpGet("/_h/apis/studio-user-data-api/pinned-experiences")]
    public object PinnedExperiences() => new { pinnedExperiences = Array.Empty<object>() };

    [HttpGet("/_h/apis/doc-site/v2/feeds")]
    public object KnowledgeFeeds() => new { feedItems = Array.Empty<object>(), meta = new { currentPage = 1, lastPage = 1, perPage = 10, total = 0 } };

    [HttpPost("/_h/apis/activity-feed-api/v1/history")]
    public object ActivityHistory() => new { };

    [HttpPost("/_h/apis/experience-guidelines-service/v1beta1/multi-age-recommendation")]
    public object AgeRecommendation([FromBody] UniverseIds body) => new { ageRecommendationDetailsByUniverse = Array.Empty<object>() };

    [HttpPost("/_h/apis/core-content/v1/universe-eligibility/batch")]
    public object Eligibility([FromBody] UniverseIds body) => new { universeEligibilities = Array.Empty<object>() };

    [HttpGet("/_h/apis/teamcreate/v1/MultiGetUniversesActiveSessionMembers")]
    public object ActiveMembers() => new { data = Array.Empty<object>() };

    [HttpGet("/_h/apis/content-safety/v1/places/{placeId:long}/safety-status")]
    public object SafetyStatus(long placeId) => new { placeSafetyStatus = "Safe" };

                                                                                                         
    [HttpGet("/_h/ecsv2/{**path}")]
    public IActionResult Events() => File(Convert.FromBase64String("R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7"), "image/gif");

                                                                                                                    

    [HttpGet("/_h/itemconfiguration/v1/items/categories")]
    public object ItemCategories() => new
    {
        categoriesVersionId = 1,
        categories = Taxonomy.Select(t => new
        {
            webStableId = t.Id, id = t.Key, name = t.Name, isPublishable = false,
            children = t.Children.Select(c => new { webStableId = c.Id, id = c.Key, name = c.Name, isPublishable = c.Types.Length > 0, assetTypeIds = c.Types, bundleTypeIds = Array.Empty<int>(), children = Array.Empty<object>() }).ToArray(),
        }).ToArray(),
    };

                                                                                                                               
    record Leaf(string Id, string Key, string Name, int[] Types);
    record Branch(string Id, string Key, string Name, Leaf[] Children);

    static Leaf L(string id, string name, params int[] types) => new("Ryzon" + id, id.ToLowerInvariant(), name, types);

    static readonly Branch[] Taxonomy =
    [
        new("RyzonBody", "body", "Body", [L("BodyHeads", "Heads"), L("BodyTorsos", "Torsos"), L("BodyArms", "Arms"), L("BodyLegs", "Legs")]),
        new("RyzonClothing", "clothing", "Clothing", [L("ClothTShirts", "T-Shirts", 64), L("ClothShirts", "Shirts", 65), L("ClothPants", "Pants", 66), L("ClothJackets", "Jackets", 67),
            L("ClothSweaters", "Sweaters", 68), L("ClothShorts", "Shorts", 69), L("ClothDresses", "Dresses & Skirts", 72)]),
        new("RyzonAccessories", "accessories", "Accessories", [L("AccHats", "Hats", 8), L("AccHair", "Hair", 41), L("AccFace", "Face", 42), L("AccNeck", "Neck", 43),
            L("AccShoulder", "Shoulder", 44), L("AccFront", "Front", 45), L("AccBack", "Back", 46), L("AccWaist", "Waist", 47), L("AccEyebrows", "Eyebrows", 76), L("AccEyelashes", "Eyelashes", 77)]),
        new("RyzonBackgrounds", "backgrounds", "Backgrounds", []),
        new("RyzonAnimations", "animations", "Animations", []),
        new("RyzonMakeup", "makeup", "Makeup", []),
        new("RyzonClassics", "classics", "Classics", [L("ClassicTShirts", "Classic T-Shirts", 2), L("ClassicShirts", "Classic Shirts", 11), L("ClassicPants", "Classic Pants", 12)]),
    ];

    [HttpGet("/_h/itemconfiguration/v1/folders")]
    public object Folders() => new { folders = Array.Empty<object>() };

    [HttpGet("/_h/apis/marketplace-sales/v1/item/check-creation-access")]
    public object CreationAccess() => new { accessAllowed = true };

    [HttpGet("/_h/itemconfiguration/v1/items/by-creator")]
    public async Task<object> ItemsByCreator([FromQuery] int limit = 30, [FromQuery] string? taxonomy = null)
    {
        var me = HttpContext.RequireUser();
        var q = db.CatalogItems.AsNoTracking().Where(i => i.CreatorType == CreatorType.User && i.CreatorTargetId == me.Id && i.AssetTypeId != 1);
        if (!string.IsNullOrEmpty(taxonomy))
        {
            var types = Taxonomy.SelectMany(t => t.Children.Prepend(new Leaf(t.Id, t.Key, t.Name, t.Children.SelectMany(c => c.Types).ToArray())))
                .Where(l => l.Id == taxonomy).SelectMany(l => l.Types).ToArray();
                                                                                                  
            if (taxonomy == "RyzonClothing") types = types.Concat(ClassicAssetTypes).ToArray();
            q = q.Where(i => types.Contains(i.AssetTypeId));
        }
        var rows = await q.OrderByDescending(i => i.CreatedAt).Take(Math.Clamp(limit, 1, 100)).ToListAsync();
        return new
        {
            items = rows.Select(i => new
            {
                id = i.Id, name = i.Name, description = i.Description, price = i.PriceRobux, createdTime = i.CreatedAt,
                saleStatus = i.IsForSale ? 0 : 1, moderationStatus = 3,                                                                                        
                collectibleItemType = 0, cannotBePublishedReason = 0,
                delistingStatus = new Dictionary<string, int> { ["Status"] = 2 },                                                     
                marketplaceItemDetails = new { assetDetails = new { assetType = AssetTypeName(i.AssetTypeId) } },
            }),
            nextCursor = "",
        };
    }

    static string AssetTypeName(int id) => id switch
    {
        2 => "TShirt", 11 => "Shirt", 12 => "ClassicPantsAsset", 8 => "Hat", 41 => "HairAccessory", 42 => "FaceAccessory", 43 => "NeckAccessory", 44 => "ShoulderAccessory",
        45 => "FrontAccessory", 46 => "BackAccessory", 47 => "WaistAccessory", 64 => "TShirtAccessory", 65 => "ShirtAccessory", 66 => "PantsAccessory",
        67 => "JacketAccessory", 68 => "SweaterAccessory", 69 => "ShortsAccessory", 72 => "DressSkirtAccessory", 76 => "EyebrowAccessory", 77 => "EyelashAccessory",
        _ => "Hat",
    };

                                                                                                                                        
    [HttpGet("/_h/apis/creator-inventory-api/v1/-/creator-inventory-items:search")]
    public object InventorySearch() => new { items = Array.Empty<object>(), inventoryStatus = "Available" };

                                                                                                                    

    [HttpGet("/_h/apis/affiliate-links/v1/groups/{groupId:long}/links/metadata")]
    public object GroupLinkMetadata(long groupId) => new { };

    [HttpGet("/_h/apis/affiliate-links/v1/groups/{groupId:long}/eligibility")]
    public object GroupLinkEligibility(long groupId) => new { eligible = false };

                                                                                                                    

    [HttpGet("/_h/apis/analytics-query-gateway/v1/status-config")]
    public object AnalyticsStatus() => new { };

    [HttpGet("/_h/apis/analytics-watchlists/v1/watchlists/{type}")]
    public object Watchlist(string type) => new { items = Array.Empty<object>() };

    [HttpGet("/_h/apis/developer-analytics-aggregations/v1/analytics-home/order/{type}/{id:long}")]
    public object AnalyticsOrder(string type, long id) => new { order = Array.Empty<object>() };

    [HttpGet("/_h/apis/rights-management-api/rights/v1/accounts/current")]
    public object RightsAccount() => new { };

    [HttpGet("/_h/locale/v1/locales/supported-locales-for-creators")]
    public object CreatorLocales() => new { supportedLocales = Array.Empty<object>() };

    [HttpGet("/_h/locale/v1/country-regions")]
    public object CountryRegions() => new { countryRegionList = Array.Empty<object>() };

    [HttpPost("/_h/apis/analytics-it-service/v1/watermarks/encode")]
    public object Watermark() => new { };

                                                                                                                    

    [HttpGet("/_h/users/v1/users/authenticated/age-bracket")]
    public object AgeBracket() => new { ageBracket = 0 };

    [HttpGet("/_h/apis/age-verification-service/v1/age-verification/verified-age")]
    public object VerifiedAge() => new { isVerified = true, verifiedAge = 18 };

                                                                                                                      

                                                                                                                                
    async Task<Experience?> Manageable(long universeId)
    {
        var e = await db.Experiences.AsNoTracking().FirstOrDefaultAsync(x => x.Id == universeId);
        return e is not null && await CanSee(e.CreatorType, e.CreatorTargetId) ? e : null;
    }

    static readonly string[] UniversePermissions =
    [
        "deleteDataStore", "deleteDataStoreEntry", "edit", "publish", "listDataStores", "manageBans", "viewAnalytics", "monetizeExperience",
        "createSecrets", "deleteSecrets", "editSecrets", "manageWebhooks", "manageApiKeys", "manageTeamCreate", "viewDataStores", "manageDataStores",
        "editDataStoreEntry", "readDataStoreEntry", "listSecrets", "viewSecrets", "manageOAuth", "manageSettings", "manageBadges", "managePasses",
    ];

    [HttpGet("/_h/groups/v2/universes/{universeId:long}/permissions/resolved")]
    public async Task<object> UniversePermissionsResolved(long universeId)
    {
        var allowed = await Manageable(universeId) is not null;
        return UniversePermissions.ToDictionary(n => n, _ => allowed);
    }

    [HttpGet("/_h/develop/v1/universes/{universeId:long}/configuration")]
    public async Task<object> UniverseConfiguration(long universeId)
    {
        var e = await Manageable(universeId) ?? throw ApiException.NotFound("Experience not found.");
        return new
        {
            allowPrivateServers = false, privateServerPrice = (long?)null, isMeshTextureApiAccessAllowed = false,
            id = e.Id, name = e.Name, description = e.Description, universeAvatarType = "MorphToR15", universeScaleType = "NoScales",
            universeAnimationType = "Standard", universeCollisionType = "OuterBox", universeBodyType = "Standard", universeJointPositioningType = "Standard",
            isArchived = false, isFriendsOnly = false, genre = e.Genre ?? "All", playableDevices = new[] { "Computer", "Phone", "Tablet", "Console" },
            isForSale = false, price = 0, studioAccessToApisAllowed = false, isStudioAccessToApisAllowed = false,
            permissions = new { IsThirdPartyTeleportAllowed = false, IsThirdPartyAssetAllowed = false, IsThirdPartyPurchaseAllowed = false },
            optInRegions = Array.Empty<object>(), maxPlayers = e.MaxPlayers, privacyType = e.IsPublic ? "Public" : "Private",
        };
    }

    [HttpGet("/_h/apis/commerce/v1/experiences/{universeId:long}/configuration")]
    public object CommerceConfiguration(long universeId) => new { };

    [HttpGet("/_h/apis/developer-analytics-aggregations/v1/feature-permissions")]
    public object AnalyticsFeaturePermissions() => new
    {
        userCanViewAnalyticsForUniverse = true, userCanManageAnalyticsAlertForUniverse = true, canSaveCustomDashboards = true,
        experienceHasPerformanceMonitoringAccess = false, newCreatorOverviewPageAccess = true, experienceHasInsightsAccess = false,
    };

    [HttpGet("/_h/apis/price-configuration-api/v1/universes/{universeId:long}/managed-pricing")]
    public object ManagedPricing(long universeId) => new { };

    [HttpGet("/_h/apis/service-efficiency-api/v1/is_allowed")]
    public object EfficiencyAllowed() => new { isAllowed = false };

    [HttpPost("/_h/apis/ownership-transfer/v1/transfers/resource")]
    public object OwnershipTransfers() => new { transfers = Array.Empty<object>() };

    [HttpPost("/_h/apis/experience-guidelines-service/v1beta1/multi-creator-eligibility")]
    public object CreatorEligibility()
    {
        var me = HttpContext.RequireUser();
        return new { eligibilityByCreator = new[] { new { userId = me.Id, userIsEligible = true } } };
    }

    [HttpPost("/_h/apis/team-create-service/v1/GetUniverseCollaborationStatus")]
    public object CollaborationStatus() => new { IsAdmin = true, AdminView = Array.Empty<object>() };

                                                                                                                      

    [HttpGet("/_h/apis/core-content/v1/universe-eligibility/{universeId:long}/creator-eligibility")]
    public object CreatorEligibilityFor(long universeId) => new { isEligible = true };

    [HttpPost("/_h/apis/experience-guidelines-service/v2beta1/detailed-guidelines")]
    [HttpPost("/_h/apis/experience-guidelines-service/v1beta1/detailed-guidelines")]
    public object DetailedGuidelines() => new { };

    [HttpGet("/_h/apis/rights-management-api/rights/v1/content/{id:long}/content_type/{type}/status")]
    [HttpGet("/_h/apis/content-quality-api/v1/universes/{id:long}/quality-status")]
    public object EmptyStatus(long id) => new { };

    [HttpGet("/_h/apis/developer-analytics-aggregations/v1/modal-history/modals/{name}/visibility")]
    public object ModalVisibility(string name) => new { shouldShow = false, isVisible = false };

    [HttpGet("/_h/apis/analytics-custom-dashboards/v1/universes/{id:long}/custom-dashboards/pinned")]
    public object PinnedDashboards(long id) => new { dashboards = Array.Empty<object>() };

    [HttpPost("/_h/apis/analytics-benchmark/v1/benchmarks/resource/{type}/id/{id:long}")]
    [HttpPost("/_h/apis/analytics-query-gateway/v1/dag/execute")]
    public object EmptyAnalytics() => new { results = Array.Empty<object>(), metrics = Array.Empty<object>(), data = Array.Empty<object>() };

                                                                                                                       

                                                                                                                        
    [HttpGet("/_h/itemconfiguration/v1/items/upload-fee")]
    public async Task<object> UploadFee()
    {
        var me = HttpContext.RequireUser();
        var balance = await db.Users.AsNoTracking().Where(u => u.Id == me.Id).Select(u => u.Robux).FirstAsync();
        return new { canAfford = true, price = 0, balance };
    }
}
