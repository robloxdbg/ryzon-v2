using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

[ApiController]
public class DiscordController(AppDb db, SessionService sessions, IConfiguration cfg, IHttpClientFactory http, Notifications.NotificationService notes, ILogger<DiscordController> log) : ControllerBase
{
    const string DefaultGuildId = "1363553262682378422";
    const string DefaultInvite = "https://discord.gg/qJT2P7JsNg";
    const string DefaultBoosterRoleId = "1568275706084073665";
    string GuildId => cfg["Discord:GuildId"] ?? DefaultGuildId;
    string Invite => cfg["Discord:InviteUrl"] ?? DefaultInvite;
    // Empty/"0" locks sign-ups: no Discord member can hold that role id.
    string TesterRoleId => cfg["Discord:TesterRoleId"] ?? "";
    string BoosterRoleId => cfg["Discord:BoosterRoleId"] ?? DefaultBoosterRoleId;
    const string StateCookie = "ryzon_discord_oauth";

    record OAuthState(string Nonce, long? UserId, DateTime Expires, string? Return = null);

    string RedirectUri => cfg["Discord:RedirectUri"] ?? "https://ryzon.wtf/auth/discord/callback";
    string Key => DiscordToken.RequireKey(cfg);

    bool Configured => !string.IsNullOrEmpty(cfg["Discord:ClientId"]) && !string.IsNullOrEmpty(cfg["Discord:ClientSecret"]);

    CookieOptions Cookie(DateTime? expires = null, string path = "/auth/discord")
    {
        var opts = new CookieOptions
        {
            HttpOnly = true,
            Secure = cfg.GetValue("Cookies:Secure", true),
            SameSite = SameSiteMode.Lax,
            Path = path,
            Expires = expires
        };
        // Verification starts on whatever host the visitor used but Discord always returns
        // to Discord:RedirectUri, so a host-only cookie is lost on www -> apex hops.
        var site = cfg["Discord:SiteDomain"] ?? "ryzon.wtf";
        var host = Request.Host.Host;
        if (host.Equals(site, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + site, StringComparison.OrdinalIgnoreCase))
            opts.Domain = "." + site;
        return opts;
    }

    static string Encode(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    static string Decode(string value) => Encoding.UTF8.GetString(Convert.FromBase64String(value.Replace('-', '+').Replace('_', '/').PadRight((value.Length + 3) / 4 * 4, '=')));
    string Sign(string payload) => Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(Key), Encoding.UTF8.GetBytes(payload)));

    string SealState(OAuthState state)
    {
        var json = JsonSerializer.Serialize(state);
        return Encode(json) + "." + Sign(json);
    }

    OAuthState? OpenState(string? cookie)
    {
        if (string.IsNullOrEmpty(cookie)) return null;
        var parts = cookie.Split('.', 2);
        if (parts.Length != 2) return null;
        string json;
        try { json = Decode(parts[0]); } catch (FormatException) { return null; }
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Sign(json)), Encoding.UTF8.GetBytes(parts[1]))) return null;
        return JsonSerializer.Deserialize<OAuthState>(json);
    }

    static string? SafeReturn(string? r) => Infrastructure.SafeRedirect.Local(r);

    async Task EnsureProfiles() => await db.Database.ExecuteSqlRawAsync("CREATE TABLE IF NOT EXISTS discord_profiles (\"UserId\" bigint PRIMARY KEY, \"DiscordId\" text NOT NULL, \"Username\" text NOT NULL DEFAULT '', \"DisplayName\" text NOT NULL DEFAULT '', \"Avatar\" text NULL)");

    // Roblox Help Center links are rewritten to /help/... (SiteRewrite.HelpCenter); Ryzon's support lives in its Discord.
    [HttpGet("/help")]
    [HttpGet("/help/{**rest}")]
    [AllowModeratedAccount]
    public IActionResult Help() => Redirect(Invite);

    [HttpGet("/auth/discord/me")]
    public async Task<IActionResult> Me()
    {
        Response.Headers.CacheControl = "no-store";
        var user = HttpContext.CurrentUserOrNull();
        if (user == null) return new JsonResult(new { linked = false, configured = Configured });
        await EnsureProfiles();
        var row = await db.Database.SqlQuery<ProfileRow>($"SELECT d.\"DiscordId\" AS \"DiscordId\", d.\"Username\" AS \"Username\", d.\"DisplayName\" AS \"DisplayName\", d.\"Avatar\" AS \"Avatar\" FROM discord_profiles d WHERE d.\"UserId\" = {user.Id}").FirstOrDefaultAsync();
        if (row == null)
        {
            var id = await db.Database.SqlQuery<string>($"SELECT \"DiscordId\" AS \"Value\" FROM economy_accounts WHERE \"UserId\" = {user.Id} AND \"DiscordId\" IS NOT NULL").FirstOrDefaultAsync();
            return new JsonResult(id == null ? new { linked = false, configured = Configured } : new { linked = true, configured = Configured, discordId = id, username = "", displayName = "", avatarUrl = (string?)null });
        }
        var avatar = row.Avatar != null ? $"https://cdn.discordapp.com/avatars/{row.DiscordId}/{row.Avatar}.png?size=128" : $"https://cdn.discordapp.com/embed/avatars/{(ulong.TryParse(row.DiscordId, out var n) ? (n >> 22) % 6 : 0)}.png";
        return new JsonResult(new { linked = true, configured = Configured, discordId = row.DiscordId, username = row.Username, displayName = string.IsNullOrEmpty(row.DisplayName) ? row.Username : row.DisplayName, avatarUrl = avatar });
    }
    record ProfileRow(string DiscordId, string Username, string DisplayName, string? Avatar);

    [HttpGet("/auth/discord")]
    public IActionResult Start([FromQuery(Name = "return")] string? returnUrl, [FromQuery] string? signup)
    {
        if (!Configured) throw ApiException.BadRequest(0, "Discord verification is not configured yet.");

        // The sign-in page's button (signup=1) verifies a new sign-up, or signs in the account linked to that Discord, even
        // while another account is signed in (Add Account); otherwise the Discord is linked to the signed-in account.
        var linkTo = signup == "1" ? null : HttpContext.CurrentUserOrNull()?.Id;
        var state = new OAuthState(Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), linkTo, DateTime.UtcNow.AddMinutes(10), SafeReturn(returnUrl));
        Response.Cookies.Append(StateCookie, SealState(state), Cookie(state.Expires));

        var url = "https://discord.com/oauth2/authorize"
            + "?client_id=" + Uri.EscapeDataString(cfg["Discord:ClientId"]!)
            + "&response_type=code"
            + "&scope=" + Uri.EscapeDataString("identify guilds.members.read guilds.join")
            + "&redirect_uri=" + Uri.EscapeDataString(RedirectUri)
            + "&state=" + state.Nonce;
        return Redirect(url);
    }

    [HttpGet("/auth/discord/callback")]
    public async Task<IActionResult> Callback([FromQuery] string? code, [FromQuery] string? state)
    {
        var saved = OpenState(Request.Cookies[StateCookie]);
        Response.Cookies.Delete(StateCookie, Cookie());

        if (saved == null || saved.Expires < DateTime.UtcNow || saved.Nonce != state || string.IsNullOrEmpty(code))
            throw ApiException.BadRequest(1, "Discord verification expired. Please try again.");

        using var client = http.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(20);

        using var token = await client.PostAsync("https://discord.com/api/v10/oauth2/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = cfg["Discord:ClientId"]!,
            ["client_secret"] = cfg["Discord:ClientSecret"]!,
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = RedirectUri
        }));
        if (!token.IsSuccessStatusCode) throw ApiException.BadRequest(2, "Discord verification could not be completed.");

        using var td = JsonDocument.Parse(await token.Content.ReadAsStringAsync());
        var accessToken = td.RootElement.GetProperty("access_token").GetString()!;
        client.DefaultRequestHeaders.Authorization = new("Bearer", accessToken);

        using var identity = await client.GetAsync("https://discord.com/api/v10/users/@me");
        if (!identity.IsSuccessStatusCode) throw ApiException.BadRequest(2, "Discord identity could not be verified.");
        using var me = JsonDocument.Parse(await identity.Content.ReadAsStringAsync());
        var discordId = me.RootElement.GetProperty("id").GetString()!;

        var member = await client.GetAsync($"https://discord.com/api/v10/users/@me/guilds/{GuildId}/member");
        // Not in the server yet (404, Unknown Guild): about a third of sign-ups. They used to be sent to the invite and had to
        // start over after joining; with guilds.join the bot adds them (Add Guild Member) and verification carries on.
        if (member.StatusCode == System.Net.HttpStatusCode.NotFound && await JoinGuildAsync(discordId, accessToken))
        {
            member.Dispose();
            member = await client.GetAsync($"https://discord.com/api/v10/users/@me/guilds/{GuildId}/member");
        }
        if (!member.IsSuccessStatusCode)
        {
            log.LogWarning("discord verification: member check for {Discord} answered {Status}; sent to the invite", discordId, (int)member.StatusCode);
            member.Dispose();
            return Redirect(Invite);
        }
        using var md = JsonDocument.Parse(await member.Content.ReadAsStringAsync());
        member.Dispose();
        var roles = md.RootElement.TryGetProperty("roles", out var roleList) && roleList.ValueKind == JsonValueKind.Array
            ? roleList.EnumerateArray().Select(r => r.GetString()).ToHashSet(StringComparer.Ordinal)
            : new HashSet<string?>();
        var booster = roles.Contains(BoosterRoleId);
        var tester = roles.Contains(TesterRoleId);

        var verified = new DiscordIdentity(discordId, true, booster, tester, DateTime.UtcNow.AddMinutes(30));
        Response.Cookies.Append(DiscordToken.Cookie, DiscordToken.Seal(cfg, verified), Cookie(verified.Expires, "/"));

        // The sealed state only proves who started the flow; the browser finishing it must still hold that session,
        // otherwise a forged/replayed state could bind an attacker's Discord to someone else's account.
        if (saved.UserId is { } stateUser && HttpContext.CurrentUserOrNull()?.Id != stateUser)
            throw ApiException.BadRequest(1, "Discord verification expired. Please try again.");

        if (saved.UserId is { } userId)
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({discordId}))");
            var taken = await db.Database.SqlQuery<long>($"SELECT \"UserId\" FROM economy_accounts WHERE \"DiscordId\" = {discordId}").ToListAsync();
            if (taken.Any(x => x != userId)) return LinkRefused("This Discord account is already linked.", saved.Return);
            // A linked Discord is the account's recovery contact: a stolen session must not be able to replace it (the bot's /link refuses too).
            if (await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO economy_accounts AS e ("UserId", "DiscordId", "DiscordMember", "DiscordBooster", "DiscordVerifiedAt")
                VALUES ({userId}, {discordId}, true, {booster}, {DateTime.UtcNow})
                ON CONFLICT ("UserId") DO UPDATE SET "DiscordId" = EXCLUDED."DiscordId", "DiscordMember" = true,
                  "DiscordBooster" = EXCLUDED."DiscordBooster", "DiscordVerifiedAt" = EXCLUDED."DiscordVerifiedAt"
                WHERE e."DiscordId" IS NULL OR e."DiscordId" = EXCLUDED."DiscordId"
                """) == 0) return LinkRefused("This Ryzon account is already linked to another Discord account.", saved.Return);
            await tx.CommitAsync();
            await EnsureProfiles();
            var uname = me.RootElement.TryGetProperty("username", out var un) ? un.GetString() ?? "" : "";
            var gname = me.RootElement.TryGetProperty("global_name", out var gn) && gn.ValueKind == JsonValueKind.String ? gn.GetString() ?? "" : "";
            var av = me.RootElement.TryGetProperty("avatar", out var ap) && ap.ValueKind == JsonValueKind.String ? ap.GetString() : null;
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO discord_profiles (\"UserId\", \"DiscordId\", \"Username\", \"DisplayName\", \"Avatar\") VALUES ({userId}, {discordId}, {uname}, {gname}, {av}) ON CONFLICT (\"UserId\") DO UPDATE SET \"DiscordId\" = EXCLUDED.\"DiscordId\", \"Username\" = EXCLUDED.\"Username\", \"DisplayName\" = EXCLUDED.\"DisplayName\", \"Avatar\" = EXCLUDED.\"Avatar\"");
        }

        if (saved.UserId is { } boostUser && booster) await EconomyController.AutoGrantBoostPlus(db, notes, boostUser, DateTime.UtcNow);

        if (saved.UserId is null)
        {
            var linked = await db.Database.SqlQuery<long>($"SELECT \"UserId\" FROM economy_accounts WHERE \"DiscordId\" = {discordId}").ToListAsync();
            // Toolbox (admin) accounts must sign in with their password, never through a Discord link.
            if (linked.Count == 1 && !await db.Users.AnyAsync(u => u.Id == linked[0] && u.IsAdmin))
            {
                // Discord proves only the Discord account: with two-step on, only a trusted browser may skip the password + code.
                if (await TwoStepController.IsEnabled(db, linked[0]) && !await Security.SecurityStore.IsTrustedAsync(db, cfg, HttpContext, linked[0]))
                {
                    await Security.SecurityStore.LogAsync(db, HttpContext, linked[0], "discord-login-needs-two-step");
                    return Redirect("/login?twoStep=1");
                }
                await SessionCookies.StartAsync(HttpContext, sessions, linked[0]);
                await Security.SecurityStore.LogAsync(db, HttpContext, linked[0], "login", "discord");
                return Redirect("/home");
            }
        }

        if (saved.UserId != null && saved.Return != null) return Redirect(saved.Return);
        return Redirect("/?discord=verified");
    }

    // Discord sends the browser here, so a refusal is a page, not JSON.
    ContentResult LinkRefused(string message, string? back) => new()
    {
        StatusCode = StatusCodes.Status409Conflict, ContentType = "text/html; charset=utf-8",
        Content = "<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\"><title>Discord not linked</title></head>"
            + "<body style=\"font:16px/1.5 Arial,sans-serif;max-width:480px;margin:15vh auto;padding:0 16px\"><h1 style=\"font-size:24px\">Discord not linked</h1><p>"
            + System.Net.WebUtility.HtmlEncode(message) + "</p><p><a href=\"" + System.Net.WebUtility.HtmlEncode(back ?? "/home") + "\">Go back</a></p></body></html>",
    };

    // Discord's Add Guild Member: the bot puts the user in the server with their OAuth token (guilds.join). 201 added, 204 already in.
    async Task<bool> JoinGuildAsync(string discordId, string accessToken)
    {
        var bot = cfg["Discord:BotToken"] ?? Environment.GetEnvironmentVariable("DISCORD_BOT_TOKEN");
        if (string.IsNullOrEmpty(bot)) return false;
        try
        {
            using var c = http.CreateClient();
            c.Timeout = TimeSpan.FromSeconds(15);
            using var req = new HttpRequestMessage(HttpMethod.Put, $"https://discord.com/api/v10/guilds/{GuildId}/members/{discordId}")
            {
                Content = new StringContent(JsonSerializer.Serialize(new { access_token = accessToken }), System.Text.Encoding.UTF8, "application/json"),
            };
            req.Headers.TryAddWithoutValidation("Authorization", "Bot " + bot);
            using var res = await c.SendAsync(req);
            if (res.IsSuccessStatusCode) return true;
            log.LogWarning("discord verification: adding {Discord} to the server answered {Status}", discordId, (int)res.StatusCode);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { log.LogWarning("discord verification: adding {Discord} to the server failed: {Error}", discordId, e.Message); }
        return false;
    }

    [HttpGet("/auth/discord/verified")]
    public IActionResult Verified()
    {
        Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        var saved = DiscordToken.Read(cfg, HttpContext);
        if (saved == null) return new JsonResult(new { verified = false });
        return new JsonResult(new { verified = true, discordId = saved.DiscordId, member = saved.Member, booster = saved.Booster, tester = saved.Tester });
    }
}
