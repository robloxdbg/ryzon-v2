using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

             
                                                                                                                                 
                                                                                                              
              
public static class SignupAnnouncer
{
    public static void Announce(IServiceProvider request, long userId)
    {
        var scopes = request.GetRequiredService<IServiceScopeFactory>();
        _ = Task.Run(async () =>
        {
            using var scope = scopes.CreateScope();
            var services = scope.ServiceProvider;
            var log = services.GetRequiredService<ILoggerFactory>().CreateLogger("SignupAnnouncer");
            try
            {
                var cfg = services.GetRequiredService<IConfiguration>();
                var url = cfg["Discord:WebhookUrl"];
                if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("https://discord.com/api/webhooks/", StringComparison.Ordinal)) return;
                var db = services.GetRequiredService<AppDb>();
                var render = services.GetRequiredService<AvatarRender>();
                var user = await db.Users.AsNoTracking().FirstAsync(u => u.Id == userId);
                var site = "https://www." + (cfg["Discord:SiteDomain"] ?? "ryzon.wtf");
                var joined = new DateTimeOffset(DateTime.SpecifyKind(user.CreatedAt, DateTimeKind.Utc)).ToUnixTimeSeconds();
                var embed = new JsonObject
                {
                    ["title"] = "New user: " + user.Username,
                    ["url"] = $"{site}/users/{user.Id}/profile",
                    ["color"] = 0x335FFF,
                    ["fields"] = new JsonArray
                    {
                        new JsonObject { ["name"] = "Joined", ["value"] = $"<t:{joined}:F>", ["inline"] = true },
                        new JsonObject { ["name"] = "Total users", ["value"] = (await db.Users.CountAsync()).ToString(), ["inline"] = true },
                    },
                    ["footer"] = new JsonObject { ["text"] = "ID " + user.Id },
                };
                try { if (await render.Avatar2dUrl(db, user.Id, "AvatarHeadshot", AvatarRender.Size("420x420")) is { } path) embed["thumbnail"] = new JsonObject { ["url"] = site + path }; }
                catch (Exception e) { log.LogWarning("signup avatar: {Error}", e.Message); }
                var body = new JsonObject { ["username"] = "Ryzon", ["embeds"] = new JsonArray(embed), ["allowed_mentions"] = new JsonObject { ["parse"] = new JsonArray() } };
                var client = services.GetRequiredService<IHttpClientFactory>().CreateClient();
                client.Timeout = TimeSpan.FromSeconds(15);
                using var res = await client.PostAsync(url, new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"));
                if (!res.IsSuccessStatusCode) log.LogWarning("signup webhook: Discord answered {Status}", (int)res.StatusCode);
            }
                                                                                                
            catch (Exception e) { log.LogWarning("signup webhook failed ({Type})", e.GetType().Name); }
        });
    }
}