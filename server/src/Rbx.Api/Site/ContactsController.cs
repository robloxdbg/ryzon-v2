using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;








[ApiController]
public class ContactsController(AppDb db, PlatformConfig config, Rbx.Api.Realtime.RealtimePublisher realtime) : ControllerBase
{
    public const int MaxTagLength = 20; 

    [HttpGet("/_h/contacts/v1/contacts/metadata")]
    public object Metadata() => new { multiGetContactsMaxSize = 200, multiGetContactsCacheTTLinMS = 30000 }; 

    [HttpPost("/_h/contacts/v1/user/get-tags")]
    public async Task<object> GetTags()
    {
        var me = HttpContext.RequireUser();
        using var doc = await JsonDocument.ParseAsync(Request.Body);
        var ids = JsonIds.Ids(doc.RootElement, "targetUserIds", 200);
        return await db.UserAliases.AsNoTracking().Where(a => a.OwnerUserId == me.Id && ids.Contains(a.TargetUserId))
            .Select(a => new { targetUserId = a.TargetUserId, targetUserTag = a.Tag }).ToListAsync();
    }

    public record SetTagRequest(long TargetUserId, string? UserTag);

    [HttpPost("/_h/contacts/v1/user/tag")]
    public async Task<object> SetTag([FromBody] SetTagRequest req)
    {
        var me = HttpContext.RequireUser();
        var tag = (req.UserTag ?? "").Trim();
        if (req.TargetUserId == me.Id) throw ApiException.BadRequest(1, "You cannot set an alias for yourself.");
        if (tag.Length > MaxTagLength) throw ApiException.BadRequest(2, $"The alias is longer than {MaxTagLength} characters.");
        var (a, b) = me.Id < req.TargetUserId ? (me.Id, req.TargetUserId) : (req.TargetUserId, me.Id);
        if (!await db.Friendships.AnyAsync(f => f.UserA == a && f.UserB == b)) throw ApiException.BadRequest(3, "Aliases can only be set for friends.");
        var lower = tag.ToLowerInvariant();
        if (config.ChatBlockedTerms.Any(lower.Contains)) return new { status = "Moderated" };

        var row = await db.UserAliases.FindAsync(me.Id, req.TargetUserId);
        if (tag.Length == 0) { if (row is not null) db.UserAliases.Remove(row); }
        else if (row is null) db.UserAliases.Add(new UserAlias { OwnerUserId = me.Id, TargetUserId = req.TargetUserId, Tag = tag });
        else { row.Tag = tag; row.UpdatedAt = DateTime.UtcNow; }
        await db.SaveChangesAsync();

        await realtime.PublishAsync([me.Id], "UserTagChangeNotification", _ => new Dictionary<string, object?> { ["Type"] = "UserTagUpdate" });
        return new { status = "Success" };
    }
}
