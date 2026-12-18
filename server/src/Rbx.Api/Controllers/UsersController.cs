using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Controllers;

public record StatusRequest([MaxLength(254)] string? Status);
public record DescriptionRequest([Required(AllowEmptyStrings = true), MaxLength(1000)] string Description);

[ApiController]
public class UsersController(AppDb db) : ControllerBase
{
    public const int SearchMinLength = 1; // one-letter usernames (staff-given) must be findable

    [HttpGet("/v1/users/{id:long}")]
    [HttpGet("/_h/users/v1/users/{id:long}")]
    public async Task<object> Get(long id)
    {
        var u = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) ?? throw ApiException.NotFound("The user id is invalid.");
        if (Rbx.Api.Infrastructure.GameServerCaller.Is(HttpContext))
            return new
            {
                description = u.About, created = u.CreatedAt, isBanned = await IsBanned(u.Id), externalAppDisplayName = (string?)null,
                hasVerifiedBadge = u.HasVerifiedBadge, id = u.Id, name = u.Username, displayName = u.DisplayName,
                isPremium = await db.PremiumMemberships.AnyAsync(m => m.UserId == u.Id && m.ExpiresAt > DateTime.UtcNow),
                hasAdminBadge = u.IsAdmin,
            };
        return new
        {
            description = u.About, created = u.CreatedAt, isBanned = await IsBanned(u.Id), externalAppDisplayName = (string?)null,
            hasVerifiedBadge = u.HasVerifiedBadge, id = u.Id, name = u.Username, displayName = u.DisplayName,
        };
    }

    // A user's previous usernames, as users.roblox.com gives them: {previousPageCursor, nextPageCursor, data: [{name}]}.
    [HttpGet("/v1/users/{userId:long}/username-history")]
    [HttpGet("/_h/users/v1/users/{userId:long}/username-history")]
    public async Task<IActionResult> UsernameHistory(long userId, int limit = 10, string? cursor = null, string sortOrder = "Asc")
    {
        if (!await db.Users.AnyAsync(u => u.Id == userId)) return NotFound(new { errors = new[] { new { code = 3, message = "The user id is invalid." } } });
        limit = limit is 10 or 25 or 50 or 100 ? limit : 10;
        var skip = int.TryParse(cursor, out var c) && c > 0 ? c : 0;
        var q = db.UsernameHistory.Where(h => h.UserId == userId);
        q = sortOrder.Equals("Desc", StringComparison.OrdinalIgnoreCase) ? q.OrderByDescending(h => h.ChangedAt).ThenByDescending(h => h.Id) : q.OrderBy(h => h.ChangedAt).ThenBy(h => h.Id);
        var rows = await q.Skip(skip).Take(limit + 1).Select(h => h.Username).ToListAsync();
        return Ok(new
        {
            previousPageCursor = skip > 0 ? Math.Max(0, skip - limit).ToString() : null,
            nextPageCursor = rows.Count > limit ? (skip + limit).ToString() : null,
            data = rows.Take(limit).Select(name => new { name }),
        });
    }

    public record UsersByNameRequest(List<string>? Usernames);

    
    [HttpPost("/v1/usernames/users")]
    [HttpPost("/_h/users/v1/usernames/users")]
    public async Task<object> ByNames(UsersByNameRequest req)
    {
        var data = new List<object>();
        foreach (var name in (req.Usernames ?? []).Where(n => !string.IsNullOrWhiteSpace(n) && n.Length <= 20).Distinct(StringComparer.OrdinalIgnoreCase).Take(100))
            if (await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Username == name) is { } u)
                data.Add(new { requestedUsername = name, id = u.Id, name = u.Username, displayName = u.DisplayName, hasVerifiedBadge = u.HasVerifiedBadge });
        return new { data };
    }

    public record UsersByIdRequest(List<long>? UserIds, bool ExcludeBannedUsers = false);

    
    [HttpPost("/v1/users")]
    [HttpPost("/_h/users/v1/users")]
    public async Task<object> ByIds(UsersByIdRequest req)
    {
        var ids = (req.UserIds ?? []).Distinct().Take(100).ToList();
        var users = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToListAsync();
        var now = DateTime.UtcNow;
        var banned = req.ExcludeBannedUsers
            ? (await db.ModerationActions.Where(m => ids.Contains(m.UserId) && m.Kind != ModerationKind.Warning && (m.EndsAt == null || m.EndsAt > now)).Select(m => m.UserId).ToListAsync()).ToHashSet()
            : [];
        return new { data = users.Where(u => !banned.Contains(u.Id)).OrderBy(u => ids.IndexOf(u.Id)).Select(u => new { hasVerifiedBadge = u.HasVerifiedBadge, id = u.Id, name = u.Username, displayName = u.DisplayName }) };
    }

    
    [HttpPost("/v1/users/status")]
    public async Task<object> SetStatus(StatusRequest req)
    {
        var me = HttpContext.RequireUser();
        var status = (req.Status ?? "").Trim();
        await db.Users.Where(u => u.Id == me.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Status, status));
        return new { status };
    }

    
    [HttpGet("/_h/accountinformation/v1/description")]
    [HttpGet("/_h/users/v1/description")]
    public async Task<object> GetDescription()
    {
        var me = HttpContext.RequireUser();
        return new { description = await db.Users.Where(u => u.Id == me.Id).Select(u => u.About).SingleAsync() };
    }

    
    [HttpGet("/v1/users/{id:long}/profile-counts")]
    public async Task<object> Counts(long id)
    {
        if (!await db.Users.AnyAsync(x => x.Id == id)) throw ApiException.NotFound("The user id is invalid.");
        return new
        {
            friends = await db.Friendships.CountAsync(f => f.UserA == id || f.UserB == id),
            followers = await db.Follows.CountAsync(f => f.FolloweeId == id),
            following = await db.Follows.CountAsync(f => f.FollowerId == id),
        };
    }

    [HttpPost("/v1/description")]
    [HttpPost("/_h/accountinformation/v1/description")]
    [HttpPost("/_h/users/v1/description")]
    public async Task<object> SetDescription()
    {
        var me = HttpContext.RequireUser();
        // Roblox's Edit Profile page posts a form (description=...), the apps and account settings post JSON
        string? text;
        if (Request.HasFormContentType) text = (await Request.ReadFormAsync())["description"].ToString();
        else try { text = (await Request.ReadFromJsonAsync<DescriptionRequest>(new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)))?.Description; }
            catch (System.Text.Json.JsonException) { throw ApiException.BadRequest(0, "Invalid request."); }
        text ??= "";
        if (text.Length > 1000) throw ApiException.BadRequest(1, "The description is too long.");
        await db.Users.Where(u => u.Id == me.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.About, text));
        return new { description = text };
    }

    
    [HttpGet("/v1/users/search")]
    [HttpGet("/_h/users/v1/users/search")]
    public async Task<object> Search([FromQuery] string? keyword, [FromQuery] int limit = 10, [FromQuery] string? cursor = null)
    {
        keyword = (keyword ?? "").Trim();
        if (keyword.Length < SearchMinLength) throw ApiException.BadRequest(5, $"The keyword is too short. Minimum length is {SearchMinLength}.");
        if (keyword.Length > 50) throw ApiException.BadRequest(6, "The keyword is too long.");
        limit = limit is 10 or 25 or 50 or 100 ? limit : 10;
        var offset = Cursor.Decode(cursor);
        var pattern = "%" + Like.Escape(keyword) + "%";
        var q = db.Users.AsNoTracking()
            .Where(u => u.Id > 0 && (EF.Functions.ILike(u.Username, pattern, "\\") || EF.Functions.ILike(u.DisplayName, pattern, "\\")))
            .OrderByDescending(u => u.Username == keyword).ThenBy(u => u.Username.Length).ThenBy(u => u.Id);
        var rows = await q.Skip(offset).Take(limit + 1).Select(u => new { id = u.Id, name = u.Username, displayName = u.DisplayName }).ToListAsync();
        return new
        {
            previousPageCursor = offset > 0 ? Cursor.Encode(Math.Max(0, offset - limit)) : null,
            nextPageCursor = rows.Count > limit ? Cursor.Encode(offset + limit) : null,
            data = rows.Take(limit),
        };
    }

    Task<bool> IsBanned(long id) => db.ModerationActions.AnyAsync(m => m.UserId == id && m.Kind != ModerationKind.Warning && (m.EndsAt == null || m.EndsAt > DateTime.UtcNow));
}

public static class Cursor
{
    public static string Encode(int offset) => Convert.ToBase64String(BitConverter.GetBytes(offset));
    public static int Decode(string? c)
    {
        if (string.IsNullOrEmpty(c)) return 0;
        try { var b = Convert.FromBase64String(c); return b.Length == 4 ? Math.Max(0, BitConverter.ToInt32(b)) : throw new FormatException(); }
        catch (FormatException) { throw ApiException.BadRequest(0, "Invalid cursor."); }
    }
}

public static class Like
{
    public static string Escape(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
}
