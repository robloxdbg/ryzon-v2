using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// Roblox's account switcher (AccountSwitcher.js: the navigation's Switch Account, and the sign-in page after a logout).
// The page sends the blob it keeps in localStorage; the accounts themselves are the sessions in the HttpOnly
// rbx_accounts cookie (SessionCookies), so the blob returned is only a marker. user_id values are strings, as Roblox's are.
[ApiController]
public class AccountSwitcherController(SessionService sessions) : ControllerBase
{
    const string Blob = "ryzon-account-switcher";

    // The remembered accounts that are still signed in, one session per user, newest first. Ended sessions are dropped.
    async Task<List<(string Token, CurrentUser User)>> Accounts()
    {
        var list = new List<(string, CurrentUser)>(); var seen = new HashSet<long>();
        var active = Request.Cookies[SessionService.CookieName];
        var tokens = SessionCookies.Remembered(HttpContext);
        if (!string.IsNullOrEmpty(active) && !tokens.Contains(active)) tokens.Insert(0, active);
        foreach (var t in tokens)
            if (await sessions.LookupAsync(t) is { } u && seen.Add(u.Id)) list.Add((t, u));
        return list;
    }

    [HttpPost("/_h/apis/account-switcher/v1/getLoggedInUsersMetadata")]
    public async Task<object> LoggedInUsers()
    {
        var accounts = await Accounts();
        var remembered = SessionCookies.Remembered(HttpContext);
        if (!accounts.Select(a => a.Token).SequenceEqual(remembered)) SessionCookies.WriteRemembered(HttpContext, accounts.Select(a => a.Token));
        var active = HttpContext.CurrentUserOrNull();
        return new
        {
            encrypted_users_data_blob = accounts.Count > 0 ? Blob : "",
            logged_in_users_metadata = accounts.Select(a => new { user_id = a.User.Id.ToString() }),
            active_user_id = active?.Id.ToString() ?? "",
            removed_user_metadata = (object?)null,
        };
    }

    [HttpPost("/_h/apis/account-switcher/v1/switch")]
    public async Task<object> Switch([FromBody] JsonElement body)
    {
        var to = body.TryGetProperty("switched_to_user_id", out var t) ? t.ValueKind == JsonValueKind.Number ? t.GetRawText() : t.GetString() : null;
        var accounts = await Accounts();
        var target = accounts.FirstOrDefault(a => a.User.Id.ToString() == to);
        // Code 1 is Roblox's "invalid session": the switcher then asks the user to sign in to that account again.
        if (target.Token is null) return new { encrypted_users_data_blob = accounts.Count > 0 ? Blob : "", errors = new[] { new { code = 1, message = "The session is no longer valid." } } };
        var expires = DateTime.UtcNow + SessionService.Lifetime;
        SessionCookies.SetActive(HttpContext, target.Token, expires);
        SessionCookies.WriteRemembered(HttpContext, accounts.Select(a => a.Token));
        return new { encrypted_users_data_blob = Blob };
    }
}
