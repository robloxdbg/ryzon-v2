using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Controllers;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;
using Rbx.Api.Notifications;

namespace Rbx.Api.Site;





[ApiController]
public class GroupsWebController(AppDb db, Microsoft.Extensions.Options.IOptions<GroupOptions> opt, NotificationService notes, GroupImageStore images) : ControllerBase
{
    const string G = "/_h/groups";

    async Task<Group> Load(long id) => await db.Groups.AsNoTracking().FirstOrDefaultAsync(g => g.Id == id)
        ?? throw ApiException.BadRequest(1, "Group is invalid or does not exist.");

    Task<GroupMember?> Member(long groupId, long userId) =>
        db.GroupMembers.Include(m => m.Role).FirstOrDefaultAsync(m => m.GroupId == groupId && m.UserId == userId);

    async Task<Dictionary<long, (string Username, string DisplayName, bool Verified)>> Users(IEnumerable<long> ids)
    {
        var list = ids.Distinct().ToList();
        return await db.Users.AsNoTracking().Where(u => list.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => (u.Username, u.DisplayName, u.HasVerifiedBadge));
    }

    static object UserDto(long id, (string Username, string DisplayName, bool Verified) u) =>
        new { hasVerifiedBadge = u.Verified, userId = id, username = u.Username, displayName = u.DisplayName };

    static object Paged<T>(List<T> rows, int offset, int limit) => new
    {
        previousPageCursor = offset > 0 ? Cursor.Encode(Math.Max(0, offset - limit)) : null,
        nextPageCursor = rows.Count > limit ? Cursor.Encode(offset + limit) : null,
        data = rows.Take(limit),
    };

    static int Limit(int? l) => l is 10 or 25 or 50 or 100 ? l.Value : 10;

    

    [HttpGet(G + "/v1/groups/{id:long}")]
    public async Task<object> Get(long id)
    {
        var g = await Load(id);
        var count = await db.GroupMembers.CountAsync(m => m.GroupId == id);
        var people = await Users(new[] { g.OwnerId }.Concat(g.ShoutPosterId is { } p ? [p] : []));
        return new
        {
            id = g.Id, name = g.Name, description = g.Description,
            owner = UserDto(g.OwnerId, people[g.OwnerId]),
            shout = g.ShoutBody is null || g.ShoutPosterId is null || !people.ContainsKey(g.ShoutPosterId.Value) ? null : (object)new
            {
                body = g.ShoutBody, poster = UserDto(g.ShoutPosterId.Value, people[g.ShoutPosterId.Value]),
                created = g.ShoutCreatedAt, updated = g.ShoutUpdatedAt,
            },
            memberCount = count, isBuildersClubOnly = false, publicEntryAllowed = g.JoinMode == JoinMode.Anyone, isLocked = false, hasVerifiedBadge = g.HasVerifiedBadge, hasSocialModules = true,
            communityTier = GroupConfigurationController.TierOf(g),
        };
    }

    [HttpGet(G + "/v1/groups/{id:long}/membership")]
    public async Task<object> Membership(long id)
    {
        var g = await Load(id);
        var me = HttpContext.RequireUser();
        var m = await Member(id, me.Id);
        var r = m?.Role;
        var pending = m is null && await db.GroupJoinRequests.AnyAsync(x => x.GroupId == id && x.UserId == me.Id);
        var isPrimary = m is not null && await db.Users.AnyAsync(u => u.Id == me.Id && u.PrimaryGroupId == id);
        bool owner = g.OwnerId == me.Id, manage = r?.CanManageMembers ?? false;
        return new
        {
            groupId = id, isPrimary, isPendingJoin = pending,
            userRole = m is null ? null : new
            {
                user = new { hasVerifiedBadge = g.OwnerId == me.Id && g.HasVerifiedBadge, userId = me.Id, username = me.Username, displayName = me.DisplayName },
                role = new { id = r!.Id, name = r.Name, rank = r.Rank, color = 0 },
            },
            permissions = new
            {
                groupPostsPermissions = new { viewWall = true, postToWall = r?.CanPostWall ?? false, deleteFromWall = r?.CanDeleteWall ?? false, viewStatus = true, postToStatus = r?.CanPostShout ?? false },
                groupForumsPermissions = new { manageCategories = owner, createPosts = m is not null, removePosts = owner, lockPosts = owner, pinPosts = owner, createComments = m is not null, removeComments = owner, createBugReports = owner },
                groupContentModerationPermissions = new { manageKeywordBlockList = owner, viewKeywordBlockList = owner },
                groupMembershipPermissions = new { changeRank = manage, inviteMembers = manage, removeMembers = manage, banMembers = owner },
                groupManagementPermissions = new { manageRelationships = owner, manageClan = owner, viewAuditLogs = owner, bypassSlowmode = owner, viewCommunityAnalytics = owner },
                groupOpenCloudPermissions = new { useCloudAuthentication = owner, administerCloudAuthentication = owner },
                groupEconomyPermissions = new
                {
                    spendGroupFunds = owner, advertiseGroup = owner, createItems = owner, manageItems = owner, addGroupPlaces = owner,
                    manageGroupGames = owner, viewGroupPayouts = owner, viewAnalytics = owner,
                },
            },
            channelPermissions = Array.Empty<object>(),
            areGroupGamesVisible = GroupConfigurationController.SettingsOf(g)["areGroupGamesVisible"]!.GetValue<bool>(), areGroupFundsVisible = owner, areEnemiesAllowed = false, canConfigure = owner || manage, canViewMemberList = true, isOwner = owner,
            isNotificationsEnabled = false, isBannedFromGroup = false,
        };
    }

    [HttpGet(G + "/v1/groups/{id:long}/settings")]
    public async Task<object> Settings(long id)
    {
        var viewer = HttpContext.RequireUser();
        var group = await Load(id);
        if (viewer.Id != group.OwnerId && (await Member(id, viewer.Id))?.Role.CanManageMembers != true)
            throw ApiException.Forbidden(3, "You cannot configure this community.");
        return GroupConfigurationController.SettingsOf(group);
    }

    [HttpGet(G + "/v1/groups/{id:long}/roles")]
    public async Task<object> Roles(long id)
    {
        await Load(id);
        var roles = await db.GroupRoles.AsNoTracking().Where(r => r.GroupId == id).OrderBy(r => r.Rank).ToListAsync();
        var counts = await db.GroupMembers.Where(m => m.GroupId == id).GroupBy(m => m.RoleId).Select(x => new { x.Key, n = x.Count() }).ToDictionaryAsync(x => x.Key, x => x.n);
        return new { groupId = id, roles = roles.Select(r => new { id = r.Id, name = r.Name, description = r.Description, rank = r.Rank, memberCount = counts.GetValueOrDefault(r.Id), color = 0 }) };
    }

    
    [HttpGet(G + "/v1/groups/{id:long}/roles/{roleId:long}/users")]
    public async Task<object> RoleMembers(long id, long roleId, [FromQuery] int? limit, [FromQuery] string? cursor, [FromQuery] string? sortOrder)
    {
        var group = await Load(id);
        await GroupConfigurationController.EnsureCanViewMembers(db, group, HttpContext.CurrentUserOrNull()?.Id);
        var l = Limit(limit); var offset = Cursor.Decode(cursor);
        var q = db.GroupMembers.AsNoTracking().Where(m => m.GroupId == id && m.RoleId == roleId);
        q = sortOrder == "Asc" ? q.OrderBy(m => m.JoinedAt).ThenBy(m => m.UserId) : q.OrderByDescending(m => m.JoinedAt).ThenBy(m => m.UserId);
        var rows = await q.Skip(offset).Take(l + 1)
            .Select(m => new { hasVerifiedBadge = m.User.HasVerifiedBadge, userId = m.UserId, username = m.User.Username, displayName = m.User.DisplayName }).ToListAsync();
        return Paged(rows, offset, l);
    }

    
    [HttpGet(G + "/v1/groups/{id:long}/name-history")]
    public async Task<object> NameHistory(long id) { var group = await Load(id); return new { previousPageCursor = (string?)null, nextPageCursor = (string?)null, data = GroupConfigurationController.StateArray(group, "_nameHistory").Reverse() }; }

                                                                                                                     

                                                                                     
    [HttpGet(G + "/v2/groups/{id:long}/users")]
    public async Task<object> UsersV2(long id, [FromQuery] int? limit, [FromQuery] string? cursor, [FromQuery] string? sortOrder, [FromQuery] string? userIds)
    {
        var group = await Load(id);
        await GroupConfigurationController.EnsureCanViewMembers(db, group, HttpContext.CurrentUserOrNull()?.Id);
        var l = Limit(limit); var offset = Cursor.Decode(cursor);
        var q = db.GroupMembers.AsNoTracking().Where(m => m.GroupId == id);
        var only = (userIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(v => long.TryParse(v, out var n) ? n : 0).Where(n => n > 0).ToList();
        if (only.Count > 0) q = q.Where(m => only.Contains(m.UserId));
        q = sortOrder == "Asc" ? q.OrderBy(m => m.JoinedAt).ThenBy(m => m.UserId) : q.OrderByDescending(m => m.JoinedAt).ThenBy(m => m.UserId);
        var rows = await q.Skip(offset).Take(l + 1).Select(m => new
        {
            user = new { hasVerifiedBadge = m.User.HasVerifiedBadge, userId = m.UserId, username = m.User.Username, displayName = m.User.DisplayName },
            roles = new[] { new { id = m.RoleId, name = m.Role.Name, rank = m.Role.Rank, color = 0 } }
        }).ToListAsync();
        return Paged(rows, offset, l);
    }

    [HttpGet("/_h/apis/transaction-records/v1/groups/{id:long}/revenue/summary/{period}")]
    public async Task<object> RevenueSummary(long id, string period)
    {
        await Load(id);
        return new
        {
            recurringRobuxStipend = 0, itemSaleRobux = 0, purchasedRobux = 0, tradeSystemRobux = 0, pendingRobux = 0, groupPayoutRobux = 0,
            individualToGroupRobux = 0, premiumPayouts = 0, groupPremiumPayouts = 0, adjustmentRobux = 0, immersiveAdPayouts = 0,
            subscriptionPayouts = 0, subscriptionClawbacks = 0, isShowImmersiveAdPayoutSummaryOnZeroEnabled = false, commissionRobux = 0,
            publishingAdvanceRebates = 0, groupAffiliatePayoutRobux = 0, creatorRewardsPayoutRobux = 0
        };
    }

    [HttpGet(G + "/v1/groups/{id:long}/blocked-keywords")]
    public async Task<object> BlockedKeywords(long id) { await Load(id); return new { totalActiveKeywordsCount = 0, previousPageCursor = (string?)null, nextPageCursor = (string?)null, data = Array.Empty<object>() }; }

    [HttpGet(G + "/v1/groups/{id:long}/features")]
    public async Task<object> Features(long id)
    {
        await Load(id);
        return new { isLocked = false, features = new[] { "Payouts", "ContentUpload", "GroupOwnershipTransfer", "GameOwnershipTransfer", "ForumRead", "ForumWrite" }
            .Select(f => new { feature = f, isFeatureBlocked = false }) };
    }

    [HttpGet(G + "/v1/groups/{id:long}/community-feature-freezes")]
    public async Task<object> FeatureFreezes(long id)
    {
        await Load(id);
        return new { features = new[] { "ForumsRead", "ForumsWrite" }.Select(f => new { feature = f, isDisabled = false }) };
    }

                                                                                                                                        
    [HttpPost("/_h/apis/analytics-query-gateway/v1/metrics/metadata")]
    public object AnalyticsMetadata([FromBody] System.Text.Json.Nodes.JsonObject body)
    {
        var metrics = (body["query"]?["metrics"] as System.Text.Json.Nodes.JsonArray)?.Select(m => m!.GetValue<string>()).ToArray() ?? [];
        return new
        {
            operation = new
            {
                path = Guid.NewGuid().ToString("N"), metadata = new { createdTime = DateTime.UtcNow.ToString("o") }, done = true,
                metricMetadataResult = new
                {
                    metadata = metrics.Select(m => new { metric = m, latestAvailableTime = DateTime.UtcNow.Date.AddDays(-1).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"), meanOfBucketsGranularities = Array.Empty<object>() })
                }
            }
        };
    }

    [HttpPost("/_h/apis/analytics-query-gateway/v1/metrics/resource/{type}/id/{id:long}")]
    public async Task<object> AnalyticsQuery(string type, long id, [FromBody] System.Text.Json.Nodes.JsonObject body)
    {
        var q = body["query"] as System.Text.Json.Nodes.JsonObject ?? new System.Text.Json.Nodes.JsonObject();
        var metric = q["metric"]?.GetValue<string>();
                                                                                                               
        var g = metric is not null && metric.StartsWith("Community", StringComparison.Ordinal) ? await Load(id) : null;
        DateTime.TryParse(q["startTime"]?.GetValue<string>(), null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var start);
        DateTime.TryParse(q["endTime"]?.GetValue<string>(), null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var end);
        if (start == default) start = DateTime.UtcNow.Date.AddDays(-13);
        if (end == default) end = DateTime.UtcNow.Date.AddDays(-1);
        if (end > DateTime.UtcNow) end = DateTime.UtcNow;
        if ((end - start).TotalDays > 366) start = end.AddDays(-366); // one point per day
        var points = new List<object>();
        object Point(DateTime d, int v) => new { time = d.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"), value = v, stringValues = Array.Empty<string>(), status = "DATA_STATUS_INVALID" };
        if (metric == "CommunityMembershipCount")
        {
            var joins = await db.GroupMembers.AsNoTracking().Where(m => m.GroupId == id).Select(m => m.JoinedAt).ToListAsync();
            for (var d = start.Date; d <= end.Date; d = d.AddDays(1)) points.Add(Point(d, joins.Count(j => j < d.AddDays(1))));
        }
        else if (metric == "CommunityForumContentEventCount")
        {
            var type2 = (q["filter"] as System.Text.Json.Nodes.JsonArray)?.FirstOrDefault()?["values"]?[0]?.GetValue<string>();
            var times = new List<DateTime>();
            foreach (var post in (g is not null && g.ConfigurationJson.Length > 2 ? System.Text.Json.Nodes.JsonNode.Parse(g.ConfigurationJson)!["_forums"]?["posts"] as System.Text.Json.Nodes.JsonArray : null) ?? [])
            {
                var comments = (post?["comments"] as System.Text.Json.Nodes.JsonArray)?.OfType<System.Text.Json.Nodes.JsonObject>().ToList() ?? [];
                var first = comments.FirstOrDefault(c => c["repliesToPostCommentId"] is null);
                if (type2 == "PostCreate" && first is not null) times.Add(first["createdAt"]!.GetValue<DateTime>());
                if (type2 == "CommentCreate") times.AddRange(comments.Where(c => c != first).Select(c => c["createdAt"]!.GetValue<DateTime>()));
            }
            foreach (var grp in times.Where(t => t >= start && t < end.Date.AddDays(1)).GroupBy(t => t.Date).OrderBy(x => x.Key)) points.Add(Point(grp.Key, grp.Count()));
        }
        var values = points.Count == 0 ? Array.Empty<object>() : [new { breakdownValue = Array.Empty<object>(), dataPoints = points }];
        return new { operation = new { path = Guid.NewGuid().ToString("N"), metadata = new { createdTime = DateTime.UtcNow.ToString("o") }, done = true, queryResult = new { values, truncated = false } } };
    }

    [HttpGet("/_h/apis/community-links/v1/groups/{id:long}/community")]
    public IActionResult CommunityLink(long id) => NoContent();

    [HttpGet(G + "/v1/featured-content/event")]
    public IActionResult FeaturedEvent() => Content("null", "application/json");

    [HttpGet(G + "/v1/groups/{id:long}/emotes")]
    public async Task<object> Emotes(long id)
    {
        await Load(id);
        return new { emoteSets = new[] { new { id = "419b32c0-a50d-4e2e-900e-109f94e20190", name = "GroupsStockEmotes",
            emotes = StockEmotes.Select(e => new { id = e.Id, name = e.Name }) } } };
    }

    // Only the stock emotes the client has artwork for (its emoteNameToUrl map). A reaction under any other id would render
    // as an empty chip, so reaction endpoints accept only these ids.
    static readonly (string Id, string Name)[] StockEmotes = new[] { "love", "very-positive", "thumbs-up", "fire", "wow", "thinking", "sad", "angry", "skull" }
        .Select(n => (new Guid(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes("group-emote:" + n))).ToString(), n)).ToArray();
    static readonly HashSet<string> StockEmoteIds = new(StockEmotes.Select(e => e.Id), StringComparer.OrdinalIgnoreCase);
    public static bool IsStockEmote(string emoteId) => StockEmoteIds.Contains(emoteId);

    [HttpGet("/_h/apis/creator-settings/v2/settings/user/{userId:long}/setting/{setting}")]
    public IActionResult CreatorSetting(long userId, string setting) => Ok(new { userId, settingType = setting, settingValue = "" });

    [HttpGet(G + "/v2/groups")]
    public async Task<object> GroupsV2([FromQuery] string? groupIds)
    {
        var ids = (groupIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => long.TryParse(s, out var v) ? v : 0).Where(v => v > 0).Take(100).ToList();
        var rows = await db.Groups.AsNoTracking().Where(x => ids.Contains(x.Id)).ToListAsync();
        return new { data = rows.Select(x => new { id = x.Id, name = x.Name, description = x.Description, owner = new { id = x.OwnerId, type = "User" }, created = x.CreatedAt, hasVerifiedBadge = x.HasVerifiedBadge }) };
    }

    [HttpGet(G + "/v1/groups/{id:long}/social-links")]
    public async Task<object> SocialLinks(long id) { var group = await Load(id); return new { data = GroupConfigurationController.StateArray(group, "_socialLinks"), socialLinksVerificationStatus = "3" }; }

    
    [HttpGet(G + "/v1/groups/{id:long}/relationships/{type}")]
    public async Task<object> Relationships(long id, string type)
    {
        await Load(id);
        return new { groupId = id, relationshipType = type.Length > 0 ? char.ToUpperInvariant(type[0]) + type[1..].ToLowerInvariant() : type, totalGroupCount = 0, relatedGroups = Array.Empty<object>(), nextRowIndex = (int?)null };
    }

    
    [HttpGet(G + "/v1/groups/{id:long}/payouts")]
    public async Task<IActionResult> Payouts(long id)
    {
        var g = await Load(id); var me = HttpContext.CurrentUserOrNull();
        if (me is null || g.OwnerId != me.Id)
            return StatusCode(403, new { errors = new[] { new { code = 9, message = "You don't have permission to view this group's payouts.", userFacingMessage = "You don't have permission to view this community's payouts." } } });
        return Ok(new { data = Array.Empty<object>() });
    }

    [HttpGet("/_h/economy/v1/groups/{id:long}/currency")] 
    public async Task<object> Currency(long id) { var g = await RequireOwner(id); return new { robux = g.Funds }; }

    async Task<Group> RequireOwner(long id)
    {
        var me = HttpContext.RequireUser();
        var g = await Load(id);
        if (g.OwnerId != me.Id) throw ApiException.Forbidden(4, "Insufficient permissions to complete the request.");
        return g;
    }

    

    
    
    
    
    [HttpPost(G + "/v1/groups/create")]
    [RequestSizeLimit(12 * 1024 * 1024)]
    public async Task<object> Create()
    {
        var me = HttpContext.RequireUser();
        // Roblox's create page posts multipart (icon, coverPhoto — the string "undefined" when none — name, description, publicGroup);
        // the 2021 form posts JSON with no images.
        string? name, description; bool publicGroup; IFormFile? coverPhoto = null, icon = null;
        if (Request.HasFormContentType)
        {
            var f = await Request.ReadFormAsync();
            name = f["name"]; description = f["description"];
            publicGroup = !string.Equals(f["publicGroup"], "false", StringComparison.OrdinalIgnoreCase);
            icon = f.Files["icon"]; coverPhoto = f.Files["coverPhoto"];
        }
        else
        {
            CreateGroupRequest? req;
            try { req = await Request.ReadFromJsonAsync<CreateGroupRequest>(); }
            catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException) { req = null; }   // bad JSON or not JSON at all
            if (req is null) throw ApiException.BadRequest(13, "Name is invalid.");
            (name, description, publicGroup) = (req.Name, req.Description, req.PublicGroup);
        }
        var uploads = new List<(GroupImageKind Kind, byte[] Bytes, GroupImageStore.Probe Probe)>();
        foreach (var (file, kind) in new[] { (icon, GroupImageKind.Emblem), (coverPhoto, GroupImageKind.Cover) })
        {
            if (file is null) continue;
            var (bytes, probe) = await GroupImageStore.ReadAsync(file, kind);
            uploads.Add((kind, bytes, probe));
        }
        var g = await GroupsController.CreateGroupAsync(db, opt.Value, me.Id, name ?? "", description, publicGroup,
            async created => { foreach (var u in uploads) await images.StoreAsync(db, created.Id, me.Id, u.Kind, u.Bytes, u.Probe); });
        return new { id = g.Id, name = g.Name };
    }

    
    [HttpGet("/group-images/{file:regex(^[[0-9a-f]]{{32}}\\.(png|jpg)$)}")]
    public async Task<IActionResult> Image(string file)
    {
        var img = await db.GroupImages.AsNoTracking().FirstOrDefaultAsync(x => x.FileName == file && x.Status == ReviewStatus.Approved);
        var path = Path.Combine(images.Dir, file);
        if (img is null || !System.IO.File.Exists(path)) return NotFound();
        Response.Headers.CacheControl = "public, max-age=3600";
        return PhysicalFile(path, img.ContentType);
    }

    

    public record ShoutRequest([MaxLength(255)] string? Message);

    [HttpPatch(G + "/v1/groups/{id:long}/status")]
    public async Task<object> Shout(long id, ShoutRequest req)
    {
        var me = HttpContext.RequireUser();
        await Load(id);
        var m = await Member(id, me.Id);
        if (m is null || !m.Role.CanPostShout) throw ApiException.Forbidden(5, "You do not have permission to set the group's status.");
        var body = (req.Message ?? "").Trim();
        var now = DateTime.UtcNow;
        var g = await db.Groups.FirstAsync(x => x.Id == id);
        if (body.Length == 0) { g.ShoutBody = null; g.ShoutPosterId = null; g.ShoutCreatedAt = null; g.ShoutUpdatedAt = null; }
        else { g.ShoutBody = body; g.ShoutPosterId = me.Id; g.ShoutCreatedAt = now; g.ShoutUpdatedAt = now; }
        await db.SaveChangesAsync();
        return body.Length == 0 ? new { } : new
        {
            body, poster = new { hasVerifiedBadge = false, userId = me.Id, username = me.Username, displayName = me.DisplayName }, created = now, updated = now,
        };
    }

    

    [HttpPost(G + "/v1/groups/{id:long}/users")]
    public async Task<object> Join(long id)
    {
        var me = HttpContext.RequireUser();
        var g = await Load(id);
        await Rbx.Api.Site.GroupConfigurationController.EnsureCanJoin(db, g, me.Id);
        if (await Member(id, me.Id) is not null) throw ApiException.Conflict(7, "You are already a member of this group.");
        if (await db.GroupMembers.CountAsync(m => m.UserId == me.Id) >= opt.Value.MaxMemberships) throw ApiException.Forbidden(6, "You are already in the maximum number of groups.");
        if (g.JoinMode == JoinMode.Manual)
        {
            if (!await db.GroupJoinRequests.AnyAsync(r => r.GroupId == id && r.UserId == me.Id))
            {
                db.GroupJoinRequests.Add(new GroupJoinRequest { GroupId = id, UserId = me.Id });
                notes.Add(g.OwnerId, NotificationCategory.GroupJoinRequestReceived, me.Id, groupId: id);
                try { await db.SaveChangesAsync(); } catch (DbUpdateException) {  }
            }
            return new { };
        }
        var role = await db.GroupRoles.Where(r => r.GroupId == id && r.Rank > 0).OrderBy(r => r.Rank).FirstAsync();
        db.GroupMembers.Add(new GroupMember { GroupId = id, UserId = me.Id, RoleId = role.Id });
        try { await db.SaveChangesAsync(); } catch (DbUpdateException) { throw ApiException.Conflict(7, "You are already a member of this group."); }
        return new { };
    }

    
    [HttpDelete(G + "/v1/groups/{id:long}/users/{userId:long}")]
    public async Task<object> Remove(long id, long userId)
    {
        var me = HttpContext.RequireUser();
        var g = await Load(id);
        var target = await Member(id, userId);
        if (target is null)
        {
            if (userId == me.Id && await db.GroupJoinRequests.Where(r => r.GroupId == id && r.UserId == me.Id).ExecuteDeleteAsync() > 0) return new { };
            throw ApiException.BadRequest(3, "The user is invalid or does not exist.");
        }
        if (userId == me.Id) { if (g.OwnerId == me.Id) throw ApiException.Forbidden(17, "You cannot leave a group you own."); }
        else
        {
            var mine = await Member(id, me.Id);
            if (mine is null || !mine.Role.CanManageMembers || mine.Role.Rank <= target.Role.Rank) throw ApiException.Forbidden(4, "You do not have permission to manage this member.");
        }
        db.GroupMembers.Remove(target);
        await db.Users.Where(u => u.Id == userId && u.PrimaryGroupId == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.PrimaryGroupId, (long?)null));
        await db.SaveChangesAsync();
        return new { };
    }

    public record PrimaryRequest(long GroupId);

    [HttpPost(G + "/v1/user/groups/primary")]
    public async Task<object> SetPrimary(PrimaryRequest req)
    {
        var me = HttpContext.RequireUser();
        if (await Member(req.GroupId, me.Id) is null) throw ApiException.BadRequest(3, "You are not a member of this group.");
        await db.Users.Where(u => u.Id == me.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.PrimaryGroupId, req.GroupId));
        return new { };
    }

    [HttpDelete(G + "/v1/user/groups/primary")]
    public async Task<object> ClearPrimary()
    {
        var me = HttpContext.RequireUser();
        await db.Users.Where(u => u.Id == me.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.PrimaryGroupId, (long?)null));
        return new { };
    }

    
    [HttpGet(G + "/v1/users/{id:long}/groups/primary/role")]
    public async Task<IActionResult> PrimaryRole(long id)
    {
        var pg = await db.Users.AsNoTracking().Where(u => u.Id == id).Select(u => u.PrimaryGroupId).FirstOrDefaultAsync();
        var m = pg is null ? null : await db.GroupMembers.AsNoTracking().Include(x => x.Role).FirstOrDefaultAsync(x => x.GroupId == pg && x.UserId == id);
        if (m is null) return Content("null", "application/json");
        var g = await Load(m.GroupId);
        var owner = (await Users([g.OwnerId]))[g.OwnerId];
        return Ok(new
        {
            group = new
            {
                id = g.Id, name = g.Name, description = g.Description, owner = UserDto(g.OwnerId, owner),
                memberCount = await db.GroupMembers.CountAsync(x => x.GroupId == g.Id), hasVerifiedBadge = false,
            },
            role = new { id = m.RoleId, name = m.Role.Name, rank = m.Role.Rank },
        });
    }

    

    [HttpGet(G + "/v2/groups/{id:long}/wall/posts")]
    public async Task<object> Wall(long id, [FromQuery] int? limit, [FromQuery] string? cursor)
    {
        await Load(id);
        var l = Limit(limit); var offset = Cursor.Decode(cursor);
        var posts = await db.GroupWallPosts.AsNoTracking().Where(p => p.GroupId == id).OrderByDescending(p => p.Id).Skip(offset).Take(l + 1).ToListAsync();
        var people = await Users(posts.Select(p => p.AuthorId));
        var authorIds = posts.Select(p => p.AuthorId).Distinct().ToList();
        var roles = await db.GroupMembers.AsNoTracking().Where(m => m.GroupId == id && authorIds.Contains(m.UserId)).Include(m => m.Role)
            .ToDictionaryAsync(m => m.UserId, m => new { id = m.Role.Id, name = m.Role.Name, rank = m.Role.Rank });
        var rows = posts.Select(p => (object)new
        {
            id = p.Id,
            poster = people.TryGetValue(p.AuthorId, out var u) ? new { user = UserDto(p.AuthorId, u), role = roles.GetValueOrDefault(p.AuthorId) } : null,
            body = p.Body, created = p.CreatedAt, updated = p.CreatedAt,
        }).ToList();
        return Paged(rows, offset, l);
    }

    [HttpPost(G + "/v1/groups/{id:long}/wall/posts")] 
    [HttpPost(G + "/v2/groups/{id:long}/wall/posts")]
    public async Task<object> Post(long id, WallPostRequest req)
    {
        var me = HttpContext.RequireUser();
        await Load(id);
        var body = req.Body.Trim();
        if (body.Length == 0) throw ApiException.BadRequest(5, "Your post was empty.");
        var m = await Member(id, me.Id);
        if (m is null || !m.Role.CanPostWall) throw ApiException.Forbidden(2, "You do not have permission to access this group wall.");
        var p = new GroupWallPost { GroupId = id, AuthorId = me.Id, Body = body };
        db.GroupWallPosts.Add(p);
        await db.SaveChangesAsync();
        var u = (await Users([me.Id]))[me.Id];
        return new { id = p.Id, poster = new { user = UserDto(me.Id, u), role = new { id = m.RoleId, name = m.Role.Name, rank = m.Role.Rank } }, body = p.Body, created = p.CreatedAt, updated = p.CreatedAt };
    }

    [HttpDelete(G + "/v1/groups/{id:long}/wall/posts/{postId:long}")]
    public async Task<object> DeletePost(long id, long postId)
    {
        var me = HttpContext.RequireUser();
        var p = await db.GroupWallPosts.FirstOrDefaultAsync(x => x.Id == postId && x.GroupId == id) ?? throw ApiException.BadRequest(4, "The post is invalid.");
        var m = await Member(id, me.Id);
        if (p.AuthorId != me.Id && (m is null || !m.Role.CanDeleteWall)) throw ApiException.Forbidden(2, "You do not have permission to delete this post.");
        db.GroupWallPosts.Remove(p);
        await db.SaveChangesAsync();
        return new { };
    }

    [HttpDelete(G + "/v1/groups/{id:long}/wall/users/{userId:long}/posts")]
    public async Task<object> DeleteUserPosts(long id, long userId)
    {
        var me = HttpContext.RequireUser();
        var m = await Member(id, me.Id);
        if (m is null || !m.Role.CanDeleteWall) throw ApiException.Forbidden(2, "You do not have permission to delete posts.");
        await db.GroupWallPosts.Where(p => p.GroupId == id && p.AuthorId == userId).ExecuteDeleteAsync();
        return new { };
    }

    

    
    [HttpGet("/_h/apis/ads-management-api/v1/metadata")]
    public object AdsMetadata() => new { isAdvertiseGroupDisabled = true };

    
    [HttpGet("/_h/accountsettings/v1/app-chat-privacy")]
    public object AppChatPrivacy() { HttpContext.RequireUser(); return new { appChatPrivacy = "AllUsers" }; }

    

    [HttpGet("/_h/games/v2/groups/{id:long}/games")]
    public async Task<object> Games(long id, [FromQuery] int? limit, [FromQuery] string? cursor, [FromQuery] string? sortOrder)
    {
        await Load(id);
        var l = Limit(limit); var offset = Cursor.Decode(cursor);
        var q = db.Experiences.AsNoTracking().Where(e => e.CreatorType == CreatorType.Group && e.CreatorTargetId == id && e.IsPublic);
        q = sortOrder == "Desc" ? q.OrderByDescending(e => e.Id) : q.OrderBy(e => e.Id);
        var rows = await q.Skip(offset).Take(l + 1).Select(e => (object)new
        {
            id = e.Id, name = e.Name, description = e.Description, creator = new { id, type = "Group" },
            rootPlace = new { id = e.RootPlaceId, type = "Place" }, created = e.CreatedAt, updated = e.UpdatedAt, placeVisits = e.Visits,
        }).ToListAsync();
        return Paged(rows, offset, l);
    }
}
