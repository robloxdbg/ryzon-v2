using System.Text;
using System.Text.Json.Nodes;

namespace Rbx.Api.Site;

             
                                                                                                                                   
                                                                                                                                       
              
public sealed class DiscordDm(IConfiguration cfg, IHttpClientFactory http, ILogger<DiscordDm> log)
{
    public bool Available => cfg.GetValue("Discord:DevLogDms", false) || !string.IsNullOrWhiteSpace(Token);
    string? Token => cfg["Discord:BotToken"] ?? Environment.GetEnvironmentVariable("DISCORD_BOT_TOKEN");

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string? Name, DateTime At)> Names = new();

    /// <summary>The Discord username for an id (bot lookup, cached for an hour), or null.</summary>
    public async Task<string?> Username(string discordId)
    {
        if (Names.TryGetValue(discordId, out var hit) && DateTime.UtcNow - hit.At < TimeSpan.FromHours(1)) return hit.Name;
        string? name = null;
        if (cfg.GetValue("Discord:DevLogDms", false)) name = "devuser" + discordId[^1..];
        else if (!string.IsNullOrWhiteSpace(Token))
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, "https://discord.com/api/v10/users/" + Uri.EscapeDataString(discordId));
                req.Headers.TryAddWithoutValidation("Authorization", "Bot " + Token);
                using var res = await http.CreateClient().SendAsync(req);
                if (res.IsSuccessStatusCode) name = JsonNode.Parse(await res.Content.ReadAsStringAsync())?["username"]?.GetValue<string>();
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { log.LogWarning("discord user: {Error}", e.Message); }
        Names[discordId] = (name, DateTime.UtcNow);
        return name;
    }

    /// <summary>Masks a username the way Roblox masks an email: first and last character kept.</summary>
    public static string Mask(string name) =>
        name.Length <= 2 ? "@" + name[0] + new string('*', name.Length - 1) : "@" + name[0] + new string('*', Math.Min(name.Length - 2, 6)) + name[^1];

    public async Task<bool> Send(string discordId, string title, string description)
    {
        if (cfg.GetValue("Discord:DevLogDms", false)) { log.LogWarning("DEV DM to {Discord}: {Title} | {Body}", discordId, title, description); return true; }
        if (string.IsNullOrWhiteSpace(Token)) return false;
        try
        {
            var client = http.CreateClient();
            async Task<HttpResponseMessage> Call(string path, JsonObject body)
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, "https://discord.com/api/v10" + path) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
                req.Headers.TryAddWithoutValidation("Authorization", "Bot " + Token);
                return await client.SendAsync(req);
            }
            using var channel = await Call("/users/@me/channels", new JsonObject { ["recipient_id"] = discordId });
            if (!channel.IsSuccessStatusCode) { log.LogWarning("dm: opening the DM channel got {Status}", (int)channel.StatusCode); return false; }
            var id = JsonNode.Parse(await channel.Content.ReadAsStringAsync())?["id"]?.GetValue<string>();
            if (id is null) return false;
            var embed = new JsonObject { ["title"] = title, ["description"] = description, ["color"] = 0x335FFF };
            using var message = await Call($"/channels/{id}/messages", new JsonObject { ["embeds"] = new JsonArray(embed) });
            if (!message.IsSuccessStatusCode) log.LogWarning("dm: sending got {Status}", (int)message.StatusCode);
            return message.IsSuccessStatusCode;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { log.LogWarning("dm: {Error}", e.Message); return false; }
    }
}
