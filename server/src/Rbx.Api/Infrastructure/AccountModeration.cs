using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Infrastructure;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class AllowModeratedAccountAttribute : Attribute;

public static class AccountModeration
{
    public static IQueryable<ModerationAction> Pending(AppDb db, long userId, DateTime now) =>
        db.ModerationActions.AsNoTracking().Where(m => m.UserId == userId
            && (!m.Acknowledged || (m.Kind != ModerationKind.Warning && (m.EndsAt == null || m.EndsAt > now))));

    public static Task<ModerationAction?> Notice(AppDb db, long userId, DateTime now) =>
        Pending(db, userId, now)
            .OrderByDescending(m => m.Kind != ModerationKind.Warning && m.EndsAt == null)
            .ThenByDescending(m => m.Kind != ModerationKind.Warning && m.EndsAt > now)
            .ThenByDescending(m => m.Kind != ModerationKind.Warning && m.EndsAt > now ? m.EndsAt : null)
            .ThenByDescending(m => m.Id)
            .FirstOrDefaultAsync();

    public static bool CanReactivate(ModerationAction action, DateTime now) =>
        action.Kind == ModerationKind.Warning || action.EndsAt <= now;

    public static string Description(ModerationAction action)
    {
        if (action.Kind == ModerationKind.Warning) return "Warn";
        if (action.EndsAt is not { } end) return "Delete";

                                                                                               
                                                                                                    
        var duration = end - action.CreatedAt;
        return (long)Math.Round(duration.TotalHours) switch
        {
            1 => "Ban 1 Hour",
            6 => "Ban 6 Hours",
            24 => "Ban 1 Day",
            72 => "Ban 3 Days",
            168 => "Ban 7 Days",
            336 => "Ban 14 Days",
            720 => "Ban 30 Days",
            1440 => "Ban 60 Days",
            _ when end == action.CreatedAt.AddMonths(6) || Math.Abs(duration.TotalDays - 180) < 0.01 => "Ban 6 Months",
            _ when end == action.CreatedAt.AddYears(1) || Math.Abs(duration.TotalDays - 365) < 0.01 => "Ban 1 Year",
            _ => "Ban",
        };
    }
}
