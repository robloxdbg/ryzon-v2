using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Infrastructure;

// The one staff gate: AdminController.Admin() and every /__admin/api/<feature> controller go through RequireAsync,
// so a check added here (e.g. mandatory 2FA) applies to all staff tools at once.
public static class StaffGate
{
    public static readonly string[] AllRoles = ["admins", "moderators", "account_integrity", "creator_relations", "economy", "marketplace", "comms", "assetmods"];

    // Tracked entity on purpose: some admin handlers modify the returned user.
    public static async Task<User> RequireAsync(HttpContext http, AppDb db, params string[] roles)
    {
        var me = http.CurrentUserOrNull() ?? throw ApiException.Unauthorized();
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == me.Id);
        if (u is null || !u.IsAdmin) throw ApiException.Forbidden(1, "This account is not allowed to use the Safety Toolbox.");
        // Mandatory staff two-step: an authenticator app, and this session must have been signed in with its code.
        if (!await Site.Security.SecurityStore.TotpEnabledAsync(db, u.Id))
            throw ApiException.Forbidden(20, "Turn on an authenticator app (Settings › Security on the main site) before using the Safety Toolbox.");
        if (!await Site.Security.SecurityStore.SessionPassedTwoStepAsync(db, me.TokenHash))
            throw ApiException.Forbidden(21, "Sign in again with the code from your authenticator app.");
        if (roles.Length > 0 && !Allowed(RolesOf(u), roles)) throw ApiException.Forbidden(2, "Your department is not allowed to use this tool.");
        return u;
    }

    // A missing or unreadable toolboxRoles fails closed (no departments): users.Settings is also written by the account
    // itself, so a lost key must never mean full admin. Admins from before the key got ["admins"] in SecurityStore.Schema.
    public static HashSet<string> RolesOf(User u)
    {
        try
        {
            if (JsonNode.Parse(string.IsNullOrWhiteSpace(u.Settings) ? "{}" : u.Settings) is not JsonObject o || o["toolboxRoles"] is not JsonArray a) return [];
            var roles = new HashSet<string>();
            foreach (var x in a)
            {
                if (x is not JsonValue v || !v.TryGetValue<string>(out var s)) return [];   // any non-string entry: corrupt
                if (AllRoles.Contains(s)) roles.Add(s);
            }
            return roles;
        }
        catch (System.Text.Json.JsonException) { return []; }
    }

    // Departments act on players; only admins act on other staff accounts.
    public static bool MayActOn(User me, User target) => !target.IsAdmin || target.Id == me.Id || RolesOf(me).Contains("admins");

    public static bool Allowed(HashSet<string> have, params string[] need) => have.Contains("admins") || need.Any(have.Contains);

    // Saves through the context, so pending tracked changes are saved with the entry (same as the Toolbox always did).
    public static async Task AuditAsync(AppDb db, long adminId, string action, string targetType, long targetId, string details)
    {
        db.AdminAudit.Add(new AdminAuditEntry { AdminUserId = adminId, Action = action, TargetType = targetType, TargetId = targetId, Details = details.Length > 2000 ? details[..2000] : details });
        await db.SaveChangesAsync();
    }
}
