using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Rbx.Api.Site;

public record DiscordIdentity(string DiscordId, bool Member, bool Booster, bool Tester, DateTime Expires);

public static class DiscordToken
{
    public const string Cookie = "ryzon_discord_verified";

    public static string RequireKey(IConfiguration cfg)
    {
        var k = cfg["Discord:BotApiSecret"];
        if (string.IsNullOrWhiteSpace(k) || k.Length < 24 || k == "ryzon-discord-state") throw new InvalidOperationException("Discord:BotApiSecret must be set to a long random value.");
        return k;
    }
    static string Key(IConfiguration cfg) => RequireKey(cfg);

    static string Encode(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    static string Decode(string value) => Encoding.UTF8.GetString(Convert.FromBase64String(value.Replace('-', '+').Replace('_', '/').PadRight((value.Length + 3) / 4 * 4, '=')));
    // The purpose is signed too: DiscordController's OAuth state cookie uses the same key, and any visitor can get one of those.
    static string Sign(IConfiguration cfg, string payload) => Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(Key(cfg)), Encoding.UTF8.GetBytes("discord-verified|" + payload)));

    public static string Seal(IConfiguration cfg, DiscordIdentity identity)
    {
        var json = JsonSerializer.Serialize(identity);
        return Encode(json) + "." + Sign(cfg, json);
    }

    public static DiscordIdentity? Read(IConfiguration cfg, HttpContext ctx)
    {
        var cookie = ctx.Request.Cookies[Cookie];
        if (string.IsNullOrEmpty(cookie)) return null;
        var parts = cookie.Split('.', 2);
        if (parts.Length != 2) return null;
        string json;
        try { json = Decode(parts[0]); } catch (FormatException) { return null; }
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Sign(cfg, json)), Encoding.UTF8.GetBytes(parts[1]))) return null;
        var identity = JsonSerializer.Deserialize<DiscordIdentity>(json);
        return identity is { DiscordId.Length: > 0 } && identity.Expires > DateTime.UtcNow ? identity : null;
    }

    public static void Clear(HttpContext ctx) =>
        ctx.Response.Cookies.Delete(Cookie, Infrastructure.SessionCookies.Options(ctx, null));   // with the domain it was set for, or the browser keeps it
}
