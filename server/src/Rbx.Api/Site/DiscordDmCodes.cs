using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

             
                                                                                                                                        
                                                                                                                                          
                                                                                                                                   
                                                                                                      
              
[ApiController]
public class DiscordDmCodes(AppDb db, DiscordDm dm, TimeProvider clock) : ControllerBase
{
    public static readonly string[] Purposes = ["two-step", "passwordless"];
    sealed record Entry(string Hash, DateTime Expires, DateTime Sent) { public int Tries; }
    static readonly ConcurrentDictionary<string, Entry> Codes = new();
    static readonly ConcurrentDictionary<long, List<DateTime>> Sends = new();

    public record SendRequest(string? Purpose);
    public record VerifyRequest(string? Purpose, string? Code);

    static string Key(long userId, string purpose) => userId + "|" + purpose;
    static string Hash(long userId, string purpose, string code) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(userId + "|" + purpose + "|" + code)));

    static string PurposeOf(string? p) => Purposes.Contains(p) ? p! : throw ApiException.BadRequest(1, "Unknown verification purpose.");

                                                                                   
    [HttpPost("/v1/discord/dm-code/send")]
    public async Task<object> Send(SendRequest req)
    {
        var me = HttpContext.RequireUser();
        var purpose = PurposeOf(req.Purpose);
        var now = clock.GetUtcNow().UtcDateTime;
        var discordId = await db.EconomyAccounts.AsNoTracking().Where(a => a.UserId == me.Id).Select(a => a.DiscordId).FirstOrDefaultAsync();
        if (string.IsNullOrEmpty(discordId)) throw ApiException.BadRequest(2, "Link your Discord account first (Settings > Connections).");
        if (!dm.Available) throw ApiException.BadRequest(3, "Discord codes are not available right now.");

        var sent = Sends.GetOrAdd(me.Id, _ => []);
        lock (sent)
        {
            sent.RemoveAll(t => t < now.AddHours(-1));
            if (Codes.TryGetValue(Key(me.Id, purpose), out var last) && now - last.Sent < TimeSpan.FromSeconds(60)) throw ApiException.BadRequest(4, "Wait a minute before asking for another code.");
            if (sent.Count >= 5) throw ApiException.BadRequest(4, "Too many codes requested. Try again later.");
            sent.Add(now);
        }

        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        var what = purpose == "two-step" ? "two-step verification" : "passwordless sign-in";
        var ok = await dm.Send(discordId, "Your Ryzon code",
            $"**{code}**\n\nUse it to finish {what}. It expires in 10 minutes. If you did not ask for this, ignore it and do not share it with anyone.");
        if (!ok) throw ApiException.BadRequest(5, "Could not send the DM. Allow direct messages from server members and try again.");
        Codes[Key(me.Id, purpose)] = new Entry(Hash(me.Id, purpose, code), now.AddMinutes(10), now);
        return new { sent = true, expiresInSeconds = 600 };
    }

                                                                                                                                                 
    public static async Task<(int Code, string Message)?> CheckAsync(AppDb db, HttpContext ctx, long userId, string purpose, string? code, DateTime now)
    {
        var attempt = await Security.SecurityStore.AttemptAsync(db, ctx, userId, "discord-code-fail", Security.SecurityStore.Settings);
        var key = Key(userId, purpose);
        if (!Codes.TryGetValue(key, out var e) || e.Expires < now) { Codes.TryRemove(key, out _); return (6, "That code expired. Ask for a new one."); }
        if (Interlocked.Increment(ref e.Tries) > 5) { Codes.TryRemove(key, out _); return (6, "Too many tries. Ask for a new code."); }
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Hash(userId, purpose, (code ?? "").Trim())), Encoding.UTF8.GetBytes(e.Hash)))
            return (7, "That code is not right.");
        if (!Codes.TryRemove(new KeyValuePair<string, Entry>(key, e))) return (6, "That code expired. Ask for a new one.");   // used by another request just now
        await Security.SecurityStore.Succeeded(db, attempt);
        return null;
    }

    [HttpPost("/v1/discord/dm-code/verify")]
    public async Task<object> Verify(VerifyRequest req)
    {
        var me = HttpContext.RequireUser();
        var purpose = PurposeOf(req.Purpose);
        if (await CheckAsync(db, HttpContext, me.Id, purpose, req.Code, clock.GetUtcNow().UtcDateTime) is { } err) throw ApiException.BadRequest(err.Code, err.Message);
        return new { verified = true };
    }
}
