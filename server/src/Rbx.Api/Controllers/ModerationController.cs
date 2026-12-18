using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Controllers;

                                                                                                                             
[ApiController]
[AllowModeratedAccount]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class ModerationController(AppDb db, TimeProvider clock) : ControllerBase
{
    [HttpGet("/v1/not-approved")]
    [HttpGet("/_h/usermoderation/v1/not-approved")]
    public async Task<object> Notice()
    {
        var me = HttpContext.RequireUser();
        var now = clock.GetUtcNow().UtcDateTime;
        var action = await AccountModeration.Notice(db, me.Id, now);
        if (action is null) return new { };

        var message = string.IsNullOrWhiteSpace(action.Note)
            ? action.Reason
            : string.IsNullOrWhiteSpace(action.Reason) ? action.Note : $"{action.Reason}\n{action.Note}";
        var description = AccountModeration.Description(action);
        return new
        {
            punishmentType = action.Kind.ToString(),
            punishmentTypeDescription = description,
                                                                                         
                                                                                          
            verificationCategory = description == "Ban" ? "None" : null,
            punishedUserId = me.Id,
            interventionId = action.Id.ToString(),
            beginDate = action.CreatedAt,
            endDate = action.EndsAt,
            reason = action.Reason,
            messageToUser = Request.Path.StartsWithSegments("/_h") ? message : action.Note,
            offensiveItem = action.OffensiveItem,
            badUtterances = string.IsNullOrWhiteSpace(action.OffensiveItem) ? [] : new[] { new { utteranceText = action.OffensiveItem } },
            canReactivate = AccountModeration.CanReactivate(action, now),
        };
    }

                                                                                                   
    [HttpGet("/_h/usermoderation/v2/not-approved")]
    public async Task<object> Restriction()
    {
        var me = HttpContext.RequireUser();
        var now = clock.GetUtcNow().UtcDateTime;
        var action = await AccountModeration.Notice(db, me.Id, now);
        return new
        {
            restriction = action is null ? null : new
            {
                source = 1,              
                moderationStatus = (int)action.Kind,
                startTime = action.CreatedAt,
                endTime = action.EndsAt,
                durationSeconds = action.EndsAt is { } end ? (long?)(end - action.CreatedAt).TotalSeconds : null,
            },
        };
    }

    [HttpGet("/_h/apis/moderation-appeal-service/v2/consequence-commutation-eligibility")]
    public object CommutationEligibility()
    {
        HttpContext.RequireUser();
        return new { educational_pass_eligible = false };
    }

    [HttpPost("/v1/not-approved/reactivate")]
    [HttpPost("/_h/usermoderation/v1/not-approved/reactivate")]
    public async Task<object> Reactivate()
    {
        var me = HttpContext.RequireUser();
        var now = clock.GetUtcNow().UtcDateTime;
        var pending = AccountModeration.Pending(db, me.Id, now);
        if (await pending.AnyAsync(m => m.Kind != ModerationKind.Warning && (m.EndsAt == null || m.EndsAt > now)))
            throw ApiException.Forbidden(1, "The account cannot be reactivated yet.");

        await pending.Where(m => !m.Acknowledged && (m.Kind == ModerationKind.Warning || m.EndsAt <= now))
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.Acknowledged, true));
        SessionCache.Clear();
        return new { };
    }
}
