using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// Settings › Account info "Show my Discord username on my profile" (users.Settings key showDiscord, off by default) and the
// profile More area data (Discord card + sales statistics). The Discord name comes from discord_profiles, refreshed from the
// Discord bot API at most once a day per user (discord_profiles was only filled on link-while-signed-in, so most rows are
// missing; a successful lookup is cached there for everyone).
[ApiController]
public partial class DiscordDisplayController(AppDb db, IConfiguration cfg, IHttpClientFactory http, DiscordDm dm, IServiceScopeFactory scopes, ILogger<DiscordDisplayController> log) : ControllerBase
{
    public const string Schema = """
        CREATE TABLE IF NOT EXISTS discord_profiles ("UserId" bigint PRIMARY KEY, "DiscordId" text NOT NULL, "Username" text NOT NULL DEFAULT '', "DisplayName" text NOT NULL DEFAULT '', "Avatar" text NULL);
        ALTER TABLE discord_profiles ADD COLUMN IF NOT EXISTS "UpdatedAt" timestamp with time zone NULL;
        """;

    const string Key = "showDiscord";
    static readonly TimeSpan Fresh = TimeSpan.FromHours(24), RetryAfterFailure = TimeSpan.FromMinutes(10);
    static readonly ConcurrentDictionary<string, DateTime> FailedAt = new();

    public record Profile(string Id, string Username, string DisplayName, string AvatarUrl);
    class Row { public string DiscordId { get; init; } = ""; public string Username { get; init; } = ""; public string DisplayName { get; init; } = ""; public string? Avatar { get; init; } public DateTime? UpdatedAt { get; init; } }

    [GeneratedRegex(@"^\d{5,25}$")] private static partial Regex Snowflake();
    [GeneratedRegex(@"^(a_)?[0-9a-f]{32}$")] private static partial Regex AvatarHash();

    static string AvatarUrl(string id, string? hash) => hash is not null && AvatarHash().IsMatch(hash)
        ? $"https://cdn.discordapp.com/avatars/{id}/{hash}.{(hash.StartsWith("a_") ? "gif" : "png")}?size=128"
        : $"https://cdn.discordapp.com/embed/avatars/{(ulong.Parse(id) >> 22) % 6}.png";

    // The user's linked Discord account, or null when none is linked (or Discord can't name it). wait=false (public profile
    // views) never blocks on Discord when a stored name exists: a stale one is returned and refreshed in the background.
    async Task<Profile?> DiscordOf(long userId, bool wait = true)
    {
        var id = await db.EconomyAccounts.AsNoTracking().Where(a => a.UserId == userId).Select(a => a.DiscordId).FirstOrDefaultAsync();
        if (id is null || !Snowflake().IsMatch(id)) return null;
        var row = (await db.Database.SqlQuery<Row>($"""
            SELECT "DiscordId", "Username", "DisplayName", "Avatar", "UpdatedAt" FROM discord_profiles WHERE "UserId" = {userId}
            """).ToListAsync()).FirstOrDefault(r => r.DiscordId == id && r.Username != "");
        Profile? stored = row is null ? null : new(id, row.Username, row.DisplayName, AvatarUrl(id, row.Avatar));
        if (row is not null && row.UpdatedAt > DateTime.UtcNow - Fresh) return stored;
        var due = !(FailedAt.TryGetValue(id, out var failed) && DateTime.UtcNow - failed < RetryAfterFailure);
        if (due && stored is not null && !wait)
        {
            FailedAt[id] = DateTime.UtcNow;   // also marks the refresh as in flight, so concurrent views don't start another
            _ = Task.Run(async () =>
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    await ActivatorUtilities.CreateInstance<DiscordDisplayController>(scope.ServiceProvider).RefreshAsync(userId, id);
                }
                catch (Exception e) { log.LogWarning("discord profile refresh {User}: {Error}", userId, e.Message); }
            });
            return stored;
        }
        if (due && await RefreshAsync(userId, id) is { } live) return live;
        FailedAt[id] = DateTime.UtcNow;
        if (stored is not null) return stored;   // stale beats nothing
        return await dm.Username(id) is { Length: > 0 } name ? new(id, name, "", AvatarUrl(id, null)) : null;
    }

    async Task<Profile?> RefreshAsync(long userId, string id)
    {
        if (await FetchAsync(id) is not { } live) return null;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO discord_profiles ("UserId", "DiscordId", "Username", "DisplayName", "Avatar", "UpdatedAt") VALUES ({userId}, {id}, {live.Username}, {live.DisplayName}, {live.Avatar}, now())
            ON CONFLICT ("UserId") DO UPDATE SET "DiscordId" = EXCLUDED."DiscordId", "Username" = EXCLUDED."Username", "DisplayName" = EXCLUDED."DisplayName", "Avatar" = EXCLUDED."Avatar", "UpdatedAt" = now()
            """);
        FailedAt.TryRemove(id, out _);
        return new(id, live.Username, live.DisplayName, AvatarUrl(id, live.Avatar));
    }

    async Task<(string Username, string DisplayName, string? Avatar)?> FetchAsync(string id)
    {
        var token = cfg["Discord:BotToken"] ?? Environment.GetEnvironmentVariable("DISCORD_BOT_TOKEN");
        if (string.IsNullOrWhiteSpace(token)) return null;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://discord.com/api/v10/users/" + id);
            req.Headers.TryAddWithoutValidation("Authorization", "Bot " + token);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            using var res = await http.CreateClient().SendAsync(req, cts.Token);
            if (!res.IsSuccessStatusCode) { log.LogWarning("discord profile {Id}: HTTP {Status}", id, (int)res.StatusCode); return null; }
            var o = JsonNode.Parse(await res.Content.ReadAsStringAsync(cts.Token));
            var name = o?["username"]?.GetValue<string>();
            if (string.IsNullOrEmpty(name)) return null;
            string? Str(string k) => o?[k] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
            return (name, Str("global_name") ?? "", Str("avatar"));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            log.LogWarning("discord profile {Id}: {Error}", id, e.Message);
            return null;
        }
    }

    static bool Shows(JsonObject settings) => settings[Key] is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    async Task<object> Mine(long userId)
    {
        var discord = await DiscordOf(userId);
        return new { linked = discord is not null, show = discord is not null && Shows(await UserSettingsStore.ReadAsync(db, userId)), discord };
    }

    [HttpGet("/_h/ryzon/settings/discord")]
    public async Task<object> Get() => await Mine(HttpContext.RequireUser().Id);

    public record ShowRequest(JsonElement Show);

    [HttpPost("/_h/ryzon/settings/discord")]
    public async Task<object> Set([FromBody] ShowRequest req)
    {
        var me = HttpContext.RequireUser();
        if (req.Show.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw ApiException.BadRequest(1, "show must be true or false.");
        var show = req.Show.GetBoolean();
        if (show && await DiscordOf(me.Id) is null) throw ApiException.BadRequest(2, "Link a Discord account first.");
        await UserSettingsStore.UpdateAsync(db, me.Id, s => { if (show) s[Key] = true; else s.Remove(Key); });
        return await Mine(me.Id);
    }

    // Profile "More" area: the Discord card (only when the owner turned it on) and sales statistics. Public, like the profile.
    [HttpGet("/_h/ryzon/users/{id:long}/profile-more")]
    public async Task<IActionResult> ProfileMore(long id)
    {
        if (!await db.Users.AnyAsync(u => u.Id == id)) return NotFound(new { errors = new[] { new { code = 1, message = "User not found." } } });
        var discord = Shows(await UserSettingsStore.ReadAsync(db, id)) ? await DiscordOf(id, wait: false) : null;
        var sales = await SalesStats.ForUserAsync(db, id);
        Response.Headers.CacheControl = "private, no-cache";
        var donorTier = Donors.TierName((await Donors.PerksAsync(db, id)).TotalCents);
        return Ok(new { discord, donorTier, sales = new { sales = sales.Sales, groupSales = sales.GroupSales, verifiedSales = sales.VerifiedSales } });
    }
}
