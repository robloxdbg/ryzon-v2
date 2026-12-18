using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

[ApiController]
[Route("/_h/groups/v1/groups")]
public partial class GroupConfigurationController(AppDb db, GroupImageStore images) : ControllerBase
{
    static readonly HashSet<string> BooleanSettings = ["areEnemiesAllowed", "areGroupFundsVisible", "areGroupGamesVisible", "isMemberListVisibleToPublic"];
    static readonly HashSet<string> VerificationLevels = ["None", "Low", "Medium", "High"];
    static readonly HashSet<string> TenureLevels = ["None", "OneDay", "ThreeDays", "OneWeek", "OneMonth", "ThreeMonths"];

                                                                                                                        
    internal static JsonObject TierOf(Group group) => new()
    {
        ["groupId"] = group.Id, ["currentTier"] = 2, ["previousTier"] = null, ["tierUpdatedTime"] = null,
        ["lastEvaluatedTime"] = DateTime.UtcNow.ToString("o"),
        ["requirements"] = new JsonArray(Enumerable.Range(1, 5).Select(k => (JsonNode)new JsonObject { ["key"] = k, ["satisfied"] = k < 5 }).ToArray()),
        ["capabilities"] = new JsonObject { ["isEligibleForUnrestrictedMessages"] = false },
    };

    [HttpPost("/_h/groups/v1/groups/{id:long}/community-tier/evaluate")]
    public async Task<object> EvaluateTier(long id)
    {
        var group = await db.Groups.AsNoTracking().FirstOrDefaultAsync(g => g.Id == id) ?? throw ApiException.NotFound("Community not found.");
        return new { tierInfo = TierOf(group) };
    }

    internal static JsonObject SettingsOf(Group group)
    {
        var settings = JsonNode.Parse(group.ConfigurationJson)?.AsObject() ?? new JsonObject();
        foreach (var key in settings.Select(kv => kv.Key).Where(key => key.StartsWith("_")).ToList()) settings.Remove(key);
        settings["isApprovalRequired"] = group.JoinMode == JoinMode.Manual;
        settings["isBuildersClubRequired"] = false;
        settings["isGroupNameChangeEnabled"] = true;
        settings["hasLegacyAutoAssignRole"] = false;
        settings["communityTier"] = TierOf(group);
        foreach (var key in BooleanSettings) if (!settings.ContainsKey(key)) settings[key] = key != "areEnemiesAllowed";
        if (!settings.ContainsKey("verificationLevel")) settings["verificationLevel"] = "None";
        if (!settings.ContainsKey("accountTenureRequirement")) settings["accountTenureRequirement"] = "None";
        if (!settings.ContainsKey("slowmode")) settings["slowmode"] = 0;
        return settings;
    }

    internal static async Task EnsureCanJoin(AppDb db, Group group, long userId)
    {
        var settings = SettingsOf(group);
        var user = await db.Users.AsNoTracking().FirstAsync(u => u.Id == userId);
        var cutoff = settings["accountTenureRequirement"]?.GetValue<string>() switch
        {
            "OneDay" => DateTime.UtcNow.AddDays(-1), "ThreeDays" => DateTime.UtcNow.AddDays(-3),
            "OneWeek" => DateTime.UtcNow.AddDays(-7), "OneMonth" => DateTime.UtcNow.AddMonths(-1),
            "ThreeMonths" => DateTime.UtcNow.AddMonths(-3), _ => DateTime.MaxValue,
        };
        if (user.CreatedAt > cutoff) throw ApiException.Forbidden(18, "This account does not meet the community's account age requirement.");
                                                                                              
                                                                                          
        if (settings["verificationLevel"]?.GetValue<string>() is not (null or "None"))
            throw ApiException.Forbidden(38, "This account does not meet the community's verification requirement.");
    }

    internal static async Task EnsureCanViewMembers(AppDb db, Group group, long? userId)
    {
        if (SettingsOf(group)["isMemberListVisibleToPublic"]!.GetValue<bool>() || group.OwnerId == userId) return;
        if (userId is null || !await db.GroupMembers.AnyAsync(m => m.GroupId == group.Id && m.UserId == userId))
            throw ApiException.Forbidden(3, "The community's member list is private.");
    }

    async Task<Group> Manage(long id, bool ownerOnly = false)
    {
        var viewer = HttpContext.RequireUser();
        var group = await db.Groups.FirstOrDefaultAsync(g => g.Id == id) ?? throw ApiException.NotFound("Community not found.");
        if (group.OwnerId != viewer.Id && (ownerOnly || !await db.GroupMembers.AnyAsync(m => m.GroupId == id && m.UserId == viewer.Id && m.Role.CanManageMembers)))
            throw ApiException.Forbidden(3, "You cannot configure this community.");
        return group;
    }

    [HttpGet("{id:long}/configuration")]
    public async Task<object> Configuration(long id)
    {
        await Manage(id);
        var emblemId = await db.GroupImages.Where(i => i.GroupId == id && i.Kind == GroupImageKind.Emblem && i.Status == ReviewStatus.Approved)
            .OrderByDescending(i => i.ReviewedAt).ThenByDescending(i => i.Id).Select(i => (long?)(i.Id + GroupImageStore.EmblemAssetBase)).FirstOrDefaultAsync();
        return new { groupId = id, emblemId };
    }

    [HttpGet("/_h/economy/v1/groups/{id:long}/addfunds/allowed")]
    public async Task<object> AddFunds(long id)
    {
        await Manage(id);
        return false;
    }

    [HttpGet("/_h/groups/v2/groups/{id:long}/permissions/resolved")]
    [HttpGet("/_h/groups/v2/groups/{id:long}/groups/{repeated:long}/permissions/resolved")]                                             
    public async Task<object> ResolvedPermissions(long id)
    {
        await Manage(id);
        var owner = await db.Groups.AnyAsync(g => g.Id == id && g.OwnerId == HttpContext.RequireUser().Id);
        return new { permissions = new { canViewAnnouncements = true,
            canCreateAnnouncements = owner,
            canInviteMembers = true,
            canKickMembers = true,
            canBanMembers = owner,
            canCreateRoles = owner,
            canDeleteRoles = owner,
            canManageRelationships = owner,
            canSpendGroupFunds = owner,
            canViewRevenueDetails = owner,
            canConfigurePayouts = owner,
            canCreateItems = owner,
            canManageItems = owner,
            canCreateDevelopmentItems = owner,
            canManageGroupFeatures = owner,
            canManageExperiences = owner,
            canManageAssetPermissions = owner,
            canManageExperienceEvents = owner,
            canViewCommunityAnalytics = owner,
            canViewUniverseAnalytics = owner,
            canViewAuditLogs = owner,
            canManageForumCategories = owner,
            canManageKeywordBlockList = owner,
            canViewKeywordBlockList = owner,
            canConfigureGroupProfile = true,
            canConfigureGroup = true,
            canViewMemberList = true } };
    }

    [HttpGet("/_h/groups/v2/groups/{id:long}/roles/permissions/resolved")]
    public async Task<object> ResolvedRolePermissions(long id)
    {
                                                                                                                        
        var viewer = HttpContext.CurrentUserOrNull();
        var forumEntries = await new GroupForumsController(db) { ControllerContext = ControllerContext }.ResolvedCategoryEntries(id);
        var group = await db.Groups.AsNoTracking().FirstOrDefaultAsync(g => g.Id == id) ?? throw ApiException.NotFound("Community not found.");
        var canManage = viewer is not null && (group.OwnerId == viewer.Id || await db.GroupMembers.AnyAsync(m => m.GroupId == id && m.UserId == viewer.Id && m.Role.CanManageMembers));
        var roleEntries = new List<object>();
        if (canManage)
        {
            var roles = await db.GroupRoles.Where(r => r.GroupId == id).OrderBy(r => r.Rank).ToListAsync();
            var owner = group.OwnerId == viewer!.Id;
            roleEntries.AddRange(roles.Select(r => (object)new { entityId = r.Id.ToString(), permissions = new { canAssign = owner && r.Rank is > 0 and < 255,
                canEditPermissions = owner && r.Rank is > 0 and < 255, canViewPermissions = true, canEditMetadata = owner && r.Rank is > 0 and < 255,
                canUpdatePosition = owner && r.Rank is > 0 and < 255 } }));
        }
        return new { previousPageCursor = (string?)null, nextPageCursor = (string?)null, data = roleEntries.Concat(forumEntries) };
    }

    static object PermissionsOf(GroupRole role) => new
    {
        groupPostsPermissions = new { viewWall = true, postToWall = role.CanPostWall, deleteFromWall = role.CanDeleteWall, viewStatus = true, postToStatus = role.CanPostShout },
        groupMembershipPermissions = new { changeRank = role.CanManageMembers, inviteMembers = role.CanManageMembers, removeMembers = role.CanManageMembers },
        groupManagementPermissions = new { manageRelationships = role.Rank == 255, viewAuditLogs = role.Rank == 255 },
        groupEconomyPermissions = new { spendGroupFunds = role.Rank == 255, viewGroupPayouts = role.Rank == 255 },
    };

    [HttpGet("{id:long}/roles/permissions")]
    public async Task<object> RolePermissions(long id)
    {
        await Manage(id);
        var roles = await db.GroupRoles.Where(r => r.GroupId == id).OrderBy(r => r.Rank).ToListAsync();
        return new { data = roles.Select(r => new { groupId = id, role = new { id = r.Id, name = r.Name, description = r.Description, rank = r.Rank }, permissions = PermissionsOf(r) }) };
    }

    [HttpGet("{id:long}/roles/{roleId:long}/permissions")]
    public async Task<object> RolePermissions(long id, long roleId)
    {
        await Manage(id);
        var role = await db.GroupRoles.FirstOrDefaultAsync(r => r.GroupId == id && r.Id == roleId) ?? throw ApiException.NotFound();
        return new { groupId = id, roleId, permissions = PermissionsOf(role) };
    }

    [HttpPatch("{id:long}/roles/{roleId:long}/permissions")]
    public async Task<object> UpdateRolePermissions(long id, long roleId, [FromBody] JsonElement body)
    {
        await Manage(id, ownerOnly: true);
        var role = await db.GroupRoles.FirstOrDefaultAsync(r => r.GroupId == id && r.Id == roleId) ?? throw ApiException.NotFound();
        if (role.Rank is 0 or 255) throw ApiException.Forbidden(3, "This role's permissions cannot be changed.");
        if (body.ValueKind != JsonValueKind.Object) throw ApiException.BadRequest(1, "Invalid permissions.");
        var updates = new Dictionary<string, bool>();
        foreach (var category in body.EnumerateObject())
        {
            if (category.Value.ValueKind != JsonValueKind.Object) throw ApiException.BadRequest(1, "Invalid permission category.");
            foreach (var permission in category.Value.EnumerateObject())
            {
                if (permission.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw ApiException.BadRequest(1, "Invalid permission value.");
                var key = category.Name + "/" + permission.Name;
                if (key is not ("groupPostsPermissions/postToWall" or "groupPostsPermissions/deleteFromWall" or "groupPostsPermissions/postToStatus"
                    or "groupMembershipPermissions/changeRank" or "groupMembershipPermissions/inviteMembers" or "groupMembershipPermissions/removeMembers"))
                    throw ApiException.BadRequest(1, "This permission is not supported.");
                updates[key] = permission.Value.GetBoolean();
            }
        }
        if (updates.TryGetValue("groupPostsPermissions/postToWall", out var post)) role.CanPostWall = post;
        if (updates.TryGetValue("groupPostsPermissions/deleteFromWall", out var delete)) role.CanDeleteWall = delete;
        if (updates.TryGetValue("groupPostsPermissions/postToStatus", out var shout)) role.CanPostShout = shout;
        var membership = updates.Where(p => p.Key.StartsWith("groupMembershipPermissions/")).Select(p => p.Value).Distinct().ToList();
        if (membership.Count > 1) throw ApiException.BadRequest(1, "Membership permissions currently share one role capability.");
        if (membership.Count == 1) role.CanManageMembers = membership[0];
        await db.SaveChangesAsync();
        return new { groupId = id, roleId, permissions = PermissionsOf(role) };
    }

    public record MemberRoleRequest(long RoleId);
    [HttpPatch("{id:long}/users/{userId:long}")]
    public async Task<object> UpdateMemberRole(long id, long userId, MemberRoleRequest request)
    {
        var group = await Manage(id);
        var viewer = HttpContext.RequireUser();
        if (userId == group.OwnerId || userId == viewer.Id) throw ApiException.Forbidden(3, "You cannot change this member's role.");
        var member = await db.GroupMembers.Include(m => m.Role).FirstOrDefaultAsync(m => m.GroupId == id && m.UserId == userId)
            ?? throw ApiException.NotFound("Member not found.");
        var role = await db.GroupRoles.FirstOrDefaultAsync(r => r.GroupId == id && r.Id == request.RoleId && r.Rank > 0 && r.Rank < 255)
            ?? throw ApiException.BadRequest(1, "Invalid role.");
        var rank = group.OwnerId == viewer.Id ? 255 : await db.GroupMembers.Where(m => m.GroupId == id && m.UserId == viewer.Id).Select(m => m.Role.Rank).SingleAsync();
        if (member.Role.Rank >= rank || role.Rank >= rank) throw ApiException.Forbidden(3, "You cannot assign this role.");
        member.RoleId = role.Id;
        await db.SaveChangesAsync();
        return new { };
    }

    static readonly Lazy<HashSet<string>> PermissionNames = new(() =>
        JsonSerializer.Deserialize<HashSet<string>>(System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Site", "group-permission-names.json")))!);

    [HttpGet("/_h/apis/orgs/v1/organizations")]
    public async Task<object> Organization([FromQuery] long groupId)
    {
        await Manage(groupId);
        return new { id = groupId.ToString(), groupId = groupId.ToString() };
    }

                                                                                                                           
    [HttpGet("/_h/apis/orgs/v1/organizations/{orgId:long}/invitations")]
    [HttpGet("/_h/apis/orgs/v1/organizations/{orgId:long}/roles/{roleId:long}/invitations")]
    [HttpGet("/_h/apis/orgs/v1/organizations/{orgId:long}/users/{userId:long}/invitations")]
    public async Task<object> Invitations(long orgId) { await Manage(orgId); return new { invitations = Array.Empty<object>() }; }

    [HttpGet("/_h/groups/v2/groups/{id:long}/{entityType}/{entityId}/early-tester")]
    public async Task<object> EarlyTester(long id, string entityType, string entityId) { await Manage(id); return new { groupRole = (object?)null, universeRole = (object?)null, earlyTesters = Array.Empty<object>() }; }

    [HttpGet("/_h/groups/v2/groups/{id:long}/roles/{roleId:long}/permissions/groups/{entityId:long}")]
    public async Task<object> ModernRolePermissions(long id, long roleId, long entityId)
    {
        await Manage(id);
        if (entityId != id) throw ApiException.BadRequest(1, "Invalid permission scope.");
        var role = await db.GroupRoles.AsNoTracking().FirstOrDefaultAsync(r => r.GroupId == id && r.Id == roleId) ?? throw ApiException.NotFound();
        var stored = JsonSerializer.Deserialize<Dictionary<string, bool>>(role.PermissionsJson)!;
        var owner = await db.Groups.AnyAsync(g => g.Id == id && g.OwnerId == HttpContext.RequireUser().Id);
        bool Granted(string key) => key switch
        {
            "Group.RoleAssigner" or "Group.MemberInviter" or "Group.MemberKicker" => role.CanManageMembers || role.Rank == 255,
            "Group.AnnouncementCreator" => role.CanPostShout || role.Rank == 255,
            "Group.GroupConfigurer" => role.CanManageMembers || role.Rank == 255,
            _ => role.Rank == 255 || stored.GetValueOrDefault(key),
        };
        return new { permissions = PermissionNames.Value.ToDictionary(key => key, key => new
        {
            isGranted = Granted(key), isGrantedByParentScope = false, canEdit = owner && role.Rank is > 0 and < 255,
        }) };
    }

    [HttpPatch("/_h/groups/v2/groups/{id:long}/roles/{roleId:long}/permissions/groups/{entityId:long}")]
    public async Task<object> UpdateModernRolePermissions(long id, long roleId, long entityId, [FromBody] JsonElement body)
    {
        await Manage(id, ownerOnly: true);
        if (entityId != id) throw ApiException.BadRequest(1, "Invalid permission scope.");
        var role = await db.GroupRoles.FirstOrDefaultAsync(r => r.GroupId == id && r.Id == roleId) ?? throw ApiException.NotFound();
        if (role.Rank is 0 or 255) throw ApiException.Forbidden(3, "This role's permissions cannot be changed.");
        if (!body.TryGetProperty("permissions", out var permissions) || permissions.ValueKind != JsonValueKind.Object)
            throw ApiException.BadRequest(1, "Invalid permissions.");
        var values = JsonSerializer.Deserialize<Dictionary<string, bool>>(role.PermissionsJson)!;
        foreach (var p in permissions.EnumerateObject())
        {
                                                                                                 
            bool? granted = p.Value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.String => p.Value.GetString()?.ToLowerInvariant() switch { "granted" => true, "denied" or "unset" or "inherit" => false, _ => null },
                _ => null,
            };
            if (!PermissionNames.Value.Contains(p.Name) || granted is null) throw ApiException.BadRequest(1, "Invalid permission.");
            values[p.Name] = granted.Value;
        }
        role.PermissionsJson = JsonSerializer.Serialize(values);
        // Only the ones sent now: a stored grant may since have been revoked through the other permissions page.
        if (permissions.TryGetProperty("Group.RoleAssigner", out _)) role.CanManageMembers = values["Group.RoleAssigner"];
        if (permissions.TryGetProperty("Group.AnnouncementCreator", out _)) role.CanPostShout = values["Group.AnnouncementCreator"];
        await db.SaveChangesAsync();
        return new { };
    }

    public record RoleRequest(string? Name, string? Description, int Rank);

    [HttpPost("{id:long}/rolesets/create")]
    public async Task<object> CreateRole(long id, RoleRequest request)
    {
        await Manage(id, ownerOnly: true);
        var role = new GroupRole { GroupId = id };
                                                                                                    
        var used = await db.GroupRoles.Where(r => r.GroupId == id).Select(r => r.Rank).ToListAsync();
        if (request.Rank < 1 || used.Contains(request.Rank))
        {
            var free = Enumerable.Range(2, 253).FirstOrDefault(r => !used.Contains(r));
            request = request with { Rank = free == 0 ? 254 : free };
        }
        await SetRole(role, request);
        db.GroupRoles.Add(role);
        await SaveRole();
        return new { id = role.Id, role.Name, description = role.Description, role.Rank };
    }

    [HttpPatch("{id:long}/rolesets/{roleId:long}")]
    public async Task<object> UpdateRole(long id, long roleId, RoleRequest request)
    {
        await Manage(id, ownerOnly: true);
        var role = await db.GroupRoles.FirstOrDefaultAsync(r => r.GroupId == id && r.Id == roleId) ?? throw ApiException.NotFound();
        if (role.Rank is 0 or 255) throw ApiException.Forbidden(3, "This role cannot be changed.");
        await SetRole(role, request);
        await SaveRole();
        return new { id = role.Id, role.Name, description = role.Description, role.Rank };
    }

    async Task SetRole(GroupRole role, RoleRequest request)
    {
        var name = request.Name?.Trim() ?? "";
        if (name.Length is < 1 or > 100 || request.Rank is < 1 or > 254) throw ApiException.BadRequest(1, "Invalid role name or rank.");
        if ((request.Description?.Length ?? 0) > 1000) throw ApiException.BadRequest(1, "Role description is too long.");
        role.Description = request.Description ?? "";
        if (await db.GroupRoles.AnyAsync(r => r.GroupId == role.GroupId && r.Id != role.Id && (r.Rank == request.Rank || r.Name == name)))
            throw ApiException.Conflict(1, "Role name or rank is already in use.");
        role.Name = name;
        role.Rank = request.Rank;
    }

    async Task SaveRole()
    {
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { throw ApiException.Conflict(1, "Role name or rank is already in use."); }
    }

    [HttpDelete("{id:long}/rolesets/{roleId:long}")]
    public async Task<object> DeleteRole(long id, long roleId)
    {
        await Manage(id, ownerOnly: true);
        var role = await db.GroupRoles.FirstOrDefaultAsync(r => r.GroupId == id && r.Id == roleId) ?? throw ApiException.NotFound();
        if (role.Rank is 0 or 255 || await db.GroupMembers.AnyAsync(m => m.RoleId == roleId)) throw ApiException.Forbidden(3, "This role cannot be removed while it is in use.");
        db.GroupRoles.Remove(role);
        await SaveRole();
        return new { };
    }

    [HttpPatch("{id:long}/settings")]
    public async Task<object> UpdateSettings(long id, [FromBody] JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object) throw ApiException.BadRequest(1, "Invalid settings.");
        await using var transaction = await db.Database.BeginTransactionAsync();
                                                                                                       
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM groups WHERE \"Id\" = {id} FOR UPDATE");
        var group = await Manage(id);
        var settings = JsonNode.Parse(group.ConfigurationJson)!.AsObject();
        foreach (var property in body.EnumerateObject())
        {
            var key = property.Name;
            if (key == "isApprovalRequired" || BooleanSettings.Contains(key))
            {
                if (property.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw ApiException.BadRequest(1, "Expected a boolean setting.");
                if (key == "isApprovalRequired") group.JoinMode = property.Value.GetBoolean() ? JoinMode.Manual : JoinMode.Anyone;
                else settings[key] = property.Value.GetBoolean();
            }
            else if (key is "verificationLevel" or "accountTenureRequirement")
            {
                var options = key == "verificationLevel" ? VerificationLevels : TenureLevels;
                if (property.Value.ValueKind != JsonValueKind.String || !options.Contains(property.Value.GetString()!)) throw ApiException.BadRequest(1, "Invalid membership requirement.");
                settings[key] = property.Value.GetString();
            }
            else if (key == "slowmode")
            {
                if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt32(out var seconds) || seconds < 0 || seconds > 86400) throw ApiException.BadRequest(1, "Invalid slowmode interval.");
                settings[key] = seconds;
            }
            else throw ApiException.BadRequest(1, "Unknown or read-only setting.");
        }
        group.ConfigurationJson = settings.ToJsonString();
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return SettingsOf(group);
    }

    public record DescriptionRequest(string? Description);
    [HttpPatch("{id:long}/description")]
    public Task<object> Description(long id, DescriptionRequest request)
    {
        var text = request.Description ?? "";
        if (text.Length > 1000) throw ApiException.BadRequest(1, "Description is too long.");
        return EditState(id, "Change Description", (group, _) => { group.Description = text; return new { description = text }; });
    }

    public record NameRequest(string? Name);
    [HttpPatch("{id:long}/name")]
    public Task<object> Name(long id, NameRequest request)
    {
        var name = request.Name?.Trim() ?? "";
        if (name.Length is < 3 or > 50) throw ApiException.BadRequest(1, "Name must contain 3 to 50 characters.");
        return EditState(id, "Rename", (group, state) =>
        {
            if (group.Name != name)
            {
                var history = state["_nameHistory"] as JsonArray ?? [];
                if (!state.ContainsKey("_nameHistory")) state["_nameHistory"] = history;
                history.Add(new JsonObject { ["name"] = group.Name, ["created"] = DateTime.UtcNow });
                group.Name = name;
            }
            return new { name };
        }, ownerOnly: true);
    }

    [HttpPatch("icon")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public Task<object> Icon([FromQuery] long groupId, IFormFile file) => Upload(groupId, file, GroupImageKind.Emblem);

    [HttpPatch("cover-photo")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public Task<object> Cover([FromQuery] long groupId, IFormFile file) => Upload(groupId, file, GroupImageKind.Cover);

    async Task<object> Upload(long id, IFormFile file, GroupImageKind kind)
    {
        await Manage(id);
        var (bytes, probe) = await GroupImageStore.ReadAsync(file, kind);
        await images.StoreAsync(db, id, HttpContext.RequireUser().Id, kind, bytes, probe);
        await db.SaveChangesAsync();
        return new { };
    }

    [HttpDelete("cover-photo")]
    public async Task<object> DeleteCover([FromQuery] long groupId)
    {
        await Manage(groupId);
        await db.GroupImages.Where(i => i.GroupId == groupId && i.Kind == GroupImageKind.Cover)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.Status, ReviewStatus.Rejected));
        return new { };
    }
}
