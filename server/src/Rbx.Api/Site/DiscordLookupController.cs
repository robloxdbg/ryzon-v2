using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

             
                                                                                                                                
                                                                                                                                  
                                                                                                                                 
                                                                              
   
                                                                                                                                   
                                                                                                                              
              
[ApiController]
public class DiscordLookupController(AppDb db, IConfiguration cfg, IHttpClientFactory http, PresenceService presence, AvatarRender render, ILogger<DiscordLookupController> log) : ControllerBase
{
    void AuthorizeBot()
    {
        var secret = cfg["Discord:BotApiSecret"];
        if (string.IsNullOrEmpty(secret) || secret.Length < 32 || !CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(Request.Headers.Authorization.ToString())), SHA256.HashData(Encoding.UTF8.GetBytes("Bearer " + secret))))
            throw ApiException.Forbidden(0, "Not authorized.");
    }

                                                                                                               
    string Site => "https://www." + (cfg["Discord:SiteDomain"] ?? "ryzon.wtf");

    const string GuildId = "1363553262682378422";
    static readonly (string Key, string Name, string Label)[] BadgeNames =
        [("Plus", "ryzon_plus", "Plus"), ("BoosterPlus", "ryzon_booster_plus", "Booster Plus"), ("Verified", "ryzon_verified", "Verified"), ("Staff", "ryzon_staff", "Staff")];
    static Dictionary<string, string> _emojis = new(); static DateTime _emojisAt;

                                                                                                                                                                
    async Task<Dictionary<string, string>> Emojis()
    {
        var token = cfg["Discord:BotToken"] ?? Environment.GetEnvironmentVariable("DISCORD_BOT_TOKEN");
        if (string.IsNullOrWhiteSpace(token) || DateTime.UtcNow - _emojisAt < TimeSpan.FromMinutes(10)) return _emojis;
        _emojisAt = DateTime.UtcNow;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://discord.com/api/v10/guilds/{GuildId}/emojis");
            req.Headers.TryAddWithoutValidation("Authorization", "Bot " + token);
            using var res = await http.CreateClient().SendAsync(req);
            if (!res.IsSuccessStatusCode) { log.LogWarning("lookup emojis: Discord answered {Status}", (int)res.StatusCode); return _emojis; }
            var found = new Dictionary<string, string>();
            foreach (var e in JsonNode.Parse(await res.Content.ReadAsStringAsync())!.AsArray())
                if (e?["name"]?.GetValue<string>() is { } n && e["id"]?.GetValue<string>() is { } id) found[n] = (e["animated"]?.GetValue<bool>() == true ? "<a:" : "<:") + n + ":" + id + ">";
            _emojis = found;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { log.LogWarning("lookup emojis: {Error}", e.Message); }
        return _emojis;
    }

                                                                                                                                      
                                                                                                                      
    string Badge(Dictionary<string, string> emojis, string key)
    {
        var (_, name, _) = BadgeNames.First(b => b.Key == key);
        return cfg["Discord:Emoji:" + key] is { Length: > 0 } fixedEmoji ? fixedEmoji : emojis.GetValueOrDefault(name) ?? ":" + name + ":";
    }

    [HttpGet("/v1/discord/bot/lookup")]
    public async Task<IActionResult> Lookup([FromQuery] string? username, [FromQuery] long? userId, [FromQuery] bool webhook = false)
    {
        AuthorizeBot();
        var name = username?.Trim().TrimStart('@');
        if (string.IsNullOrEmpty(name) && userId is null) throw ApiException.BadRequest(1, "Give a username or a userId.");
        var q = db.Users.AsNoTracking();
        var user = userId is { } id ? await q.FirstOrDefaultAsync(u => u.Id == id)
            : await q.FirstOrDefaultAsync(u => u.Username.ToLower() == name!.ToLower()) ?? await q.FirstOrDefaultAsync(u => u.DisplayName.ToLower() == name!.ToLower());
        if (user is null) return NotFound(new { found = false, message = "No Ryzon user with that name." });

        var now = DateTime.UtcNow;
        var friends = await db.Friendships.CountAsync(f => f.UserA == user.Id || f.UserB == user.Id);
        var followers = await db.Follows.CountAsync(f => f.FolloweeId == user.Id);
        var following = await db.Follows.CountAsync(f => f.FollowerId == user.Id);
        var groups = await db.GroupMembers.AsNoTracking().Where(m => m.UserId == user.Id).Join(db.Groups, m => m.GroupId, g => g.Id, (m, g) => g.Name).ToListAsync();
        var tier = await db.PremiumMemberships.Where(p => p.UserId == user.Id && p.ExpiresAt > now).Select(p => (int?)p.Tier).FirstOrDefaultAsync();
        var boosterLinked = await db.EconomyAccounts.AnyAsync(a => a.UserId == user.Id && a.DiscordBooster);

        var badges = new List<string>();
        if (user.IsAdmin) badges.Add("staff");
        if (user.HasVerifiedBadge) badges.Add("verified");
        if (tier == 2000 || boosterLinked) badges.Add("boosterPlus");
        else if (tier is not null) badges.Add("plus");
        var emojis = await Emojis();
        var badgeText = string.Join(" ", badges.Select(b => Badge(emojis, b switch { "staff" => "Staff", "verified" => "Verified", "boosterPlus" => "BoosterPlus", _ => "Plus" })));

        var status = presence.Snapshot(user.Id, user.LastOnlineAt) is { Type: not PresenceType.Offline } ? "Online" : "Offline";
        var profile = $"{Site}/users/{user.Id}/profile";
                                                                                                                              
        string? headshot = null;
        try { if ((await Rbx.Api.Site.ProfilePictures.ProfilePictures.HeadshotAsync(db, user.Id) ?? await render.Avatar2dUrl(db, user.Id, "AvatarHeadshot", AvatarRender.Size("420x420"))) is { } path) headshot = Site + path; }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { log.LogWarning("lookup avatar: {Error}", e.Message); }
        var inventory = user.InventoryPublic ? $"[Public]({Site}/users/{user.Id}/inventory)" : "Private";
        var joined = new DateTimeOffset(DateTime.SpecifyKind(user.CreatedAt, DateTimeKind.Utc)).ToUnixTimeSeconds();
        var title = (user.DisplayName == user.Username ? user.Username : user.DisplayName + " (@" + user.Username + ")") + (badgeText.Length > 0 ? " " + badgeText : "");

        var embed = new JsonObject
        {
            ["title"] = title.Length > 250 ? title[..250] : title,
            ["url"] = profile,
            ["description"] = $"{friends} friends  {followers} followers  {following} following",
            ["color"] = 0x335FFF,
            ["fields"] = new JsonArray
            {
                new JsonObject { ["name"] = "Status", ["value"] = status, ["inline"] = true },
                new JsonObject { ["name"] = "Profile status", ["value"] = string.IsNullOrWhiteSpace(user.Status) ? "None" : Clip(user.Status, 200), ["inline"] = true },
                new JsonObject { ["name"] = "Inventory", ["value"] = inventory, ["inline"] = true },
                new JsonObject { ["name"] = "Joined", ["value"] = $"<t:{joined}:F>", ["inline"] = false },
                new JsonObject { ["name"] = $"Groups ({groups.Count})", ["value"] = groups.Count == 0 ? "None" : Clip(string.Join(", ", groups.Take(10)) + (groups.Count > 10 ? ", …" : ""), 1000), ["inline"] = false },
            },
            ["footer"] = new JsonObject { ["text"] = "ID " + user.Id },
        };
        if (headshot is not null) embed["thumbnail"] = new JsonObject { ["url"] = headshot };
                                                                                             
        if (!string.IsNullOrWhiteSpace(user.About)) embed["description"] = embed["description"]!.GetValue<string>() + "\n\n> " + Clip(user.About.Replace("\n", " "), 300);

        var posted = webhook && await Post(embed);
        return new JsonResult(new
        {
            found = true,
            userId = user.Id, username = user.Username, displayName = user.DisplayName,
            friends, followers, following, status, groups = groups.Count, inventoryPublic = user.InventoryPublic,
            joinedAt = user.CreatedAt, badges, badgeEmojis = BadgeNames.Select(b => b.Name), profileUrl = profile, headshotUrl = headshot,
            embed, webhookPosted = posted,
        });
    }

    static string Clip(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "…";

                                                                                                                                                    
    async Task<bool> Post(JsonObject embed)
    {
                                                                                            
        var text = embed.ToJsonString();
        foreach (var (_, name, label) in BadgeNames) text = System.Text.RegularExpressions.Regex.Replace(text, "(?<!<a?):" + name + ":(?!\\d)", "**" + label + "**");
        embed = JsonNode.Parse(text)!.AsObject();
        var url = cfg["Discord:WebhookUrl"];
        if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("https://discord.com/api/webhooks/", StringComparison.Ordinal)) return false;
        try
        {
            var body = new JsonObject { ["username"] = "Ryzon", ["embeds"] = new JsonArray(embed.DeepClone()), ["allowed_mentions"] = new JsonObject { ["parse"] = new JsonArray() } };

            // Upload our own render: Discord's image proxy cannot always reach the site,
            // and a failed fetch is cached, so hotlinked headshots silently disappear.
            byte[]? headshot = null;
            string headshotType = "image/png";
            if (embed["thumbnail"]?["url"]?.GetValue<string>() is { } thumb && thumb.Contains("/thumbs/3d/", StringComparison.Ordinal))
            {
                var hash = thumb[(thumb.LastIndexOf('/') + 1)..];
                if (hash.Length == 32 && await render.File(hash) is { } file)
                {
                    headshot = file.Body;
                    headshotType = file.Type;
                    embed["thumbnail"] = new JsonObject { ["url"] = "attachment://headshot.png" };
                    body["embeds"] = new JsonArray(embed.DeepClone());
                }
            }

            using var client = http.CreateClient();
            if (headshot is null)
            {
                using var plain = await client.PostAsync(url, new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"));
                if (!plain.IsSuccessStatusCode) log.LogWarning("lookup webhook: Discord answered {Status}", (int)plain.StatusCode);
                return plain.IsSuccessStatusCode;
            }

            body["attachments"] = new JsonArray(new JsonObject { ["id"] = 0, ["filename"] = "headshot.png" });
            using var form = new MultipartFormDataContent();
            form.Add(new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), "payload_json");
            var image = new ByteArrayContent(headshot);
            image.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(headshotType.Split(';')[0].Trim());
            form.Add(image, "files[0]", "headshot.png");
            using var res = await client.PostAsync(url, form);
            if (!res.IsSuccessStatusCode) log.LogWarning("lookup webhook: Discord answered {Status} {Body}", (int)res.StatusCode, await res.Content.ReadAsStringAsync());
            return res.IsSuccessStatusCode;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { log.LogWarning("lookup webhook: {Error}", e.Message); return false; }
    }
}
