using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

             
                                                                                                                                    
                                                                                                                                             
                                                                                                                              
                                                                                                                         
              
[ApiController]
public class PasskeyController(AppDb db, TimeProvider clock) : ControllerBase
{
    const int MaxKeys = 10;
    const string Purpose = "passwordless";

    sealed record Session(long UserId, string Challenge, DateTime Expires);
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Session> Sessions = new();

    public sealed class Row { public string Id { get; set; } = ""; public string Nickname { get; set; } = ""; public DateTime CreatedAt { get; set; } }

    public static Task Ensure(AppDb db) => db.Database.ExecuteSqlRawAsync(
        "CREATE TABLE IF NOT EXISTS passkey_credentials (\"Id\" text PRIMARY KEY, \"UserId\" bigint NOT NULL, \"Nickname\" text NOT NULL, \"CreatedAt\" timestamptz NOT NULL DEFAULT now())");

    public static async Task<bool> Has(AppDb db, long userId)
    {
        await Ensure(db);
        return await db.Database.SqlQuery<long>($"SELECT \"UserId\" AS \"Value\" FROM passkey_credentials WHERE \"UserId\" = {userId} LIMIT 1").AnyAsync();
    }

    async Task<List<Row>> List(long userId)
    {
        await Ensure(db);
        return await db.Database.SqlQuery<Row>($"SELECT \"Id\", \"Nickname\", \"CreatedAt\" FROM passkey_credentials WHERE \"UserId\" = {userId} ORDER BY \"CreatedAt\"").ToListAsync();
    }

    [HttpPost("/_h/auth/v1/passkey/ListCredentials")]
    public async Task<object> ListCredentials()
    {
        var me = HttpContext.RequireUser();
        return new { credentials = (await List(me.Id)).Select(r => new { credentialID = r.Id, nickname = r.Nickname, createdTime = r.CreatedAt }) };
    }

    static string B64(byte[] b) => Convert.ToBase64String(b);

    [HttpPost("/_h/auth/v1/passkey/StartRegistration")]
    public async Task<object> StartRegistration()
    {
        var me = HttpContext.RequireUser();
        var now = clock.GetUtcNow().UtcDateTime;
        var existing = await List(me.Id);
        if (existing.Count >= MaxKeys) throw ApiException.BadRequest(1, "You have added the most passkeys allowed.");
        foreach (var k in Sessions.Where(p => p.Value.Expires < now).Select(p => p.Key).ToList()) Sessions.TryRemove(k, out _);
        var id = Guid.NewGuid().ToString();
        var challenge = B64(RandomNumberGenerator.GetBytes(32));
        Sessions[id] = new Session(me.Id, challenge, now.AddMinutes(10));
        var options = new
        {
            publicKey = new
            {
                challenge,
                rp = new { id = Request.Host.Host, name = "Ryzon" },
                user = new { id = B64(Encoding.UTF8.GetBytes(me.Id.ToString())), name = me.Username, displayName = me.DisplayName },
                pubKeyCredParams = new[] { new { type = "public-key", alg = -7 }, new { type = "public-key", alg = -257 } },
                timeout = 600000,
                excludeCredentials = existing.Select(r => new { type = "public-key", id = B64(Encoding.UTF8.GetBytes(r.Id)) }),
                authenticatorSelection = new { authenticatorAttachment = "platform", residentKey = "preferred", userVerification = "preferred" },
                attestation = "none",
            },
        };
        return new { creationOptions = JsonSerializer.Serialize(options), sessionId = id };
    }

    public record FinishBody(string? SessionId, string? CredentialNickname, string? AttestationResponse, string? Source);

                                                                                                                          
    [HttpPost("/_h/auth/v1/passkey/FinishRegistration")]
    public async Task<object> FinishRegistration(FinishBody req)
    {
        var me = HttpContext.RequireUser();
        var now = clock.GetUtcNow().UtcDateTime;
        if (req.SessionId is null || !Sessions.TryGetValue(req.SessionId, out var s) || s.UserId != me.Id || s.Expires < now)
            throw ApiException.BadRequest(0, "This passkey request expired. Try again.");
        var nick = (req.CredentialNickname ?? "").Trim();
        if (nick.Length is 0 or > 50) throw ApiException.BadRequest(3, "Name your passkey with 1 to 50 characters.");

        string? code = null, challenge = null;
        try
        {
            using var att = JsonDocument.Parse(req.AttestationResponse ?? "");
            var cd = att.RootElement.GetProperty("response").GetProperty("clientDataJSON").GetString() ?? "";
            using var data = JsonDocument.Parse(Convert.FromBase64String(cd.Replace('-', '+').Replace('_', '/').PadRight((cd.Length + 3) / 4 * 4, '=')));
            code = data.RootElement.TryGetProperty("ryzonCode", out var c) ? c.GetString() : null;
            challenge = data.RootElement.TryGetProperty("challenge", out var ch) ? ch.GetString() : null;
        }
        catch (Exception e) when (e is JsonException or FormatException or KeyNotFoundException or InvalidOperationException) { }
                                                                                         
        string Norm(string? v) => (v ?? "").Replace('-', '+').Replace('_', '/').TrimEnd('=');
        if (Norm(challenge) != Norm(s.Challenge)) throw ApiException.BadRequest(0, "This passkey request is not valid. Try again.");
        if (await DiscordDmCodes.CheckAsync(db, HttpContext, me.Id, Purpose, code, now) is { } err) throw ApiException.BadRequest(0, err.Message);

        Sessions.TryRemove(req.SessionId, out _);
        await Ensure(db);
        if ((await List(me.Id)).Count >= MaxKeys) throw ApiException.BadRequest(1, "You have added the most passkeys allowed.");
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO passkey_credentials (\"Id\", \"UserId\", \"Nickname\") VALUES ({id}, {me.Id}, {nick})");
        return new { };
    }

    public record DeleteBody(List<string>? CredentialIDs, int? PasskeyCount);
    public record RenameBody(string? CredentialID, string? NewNickname);

    [HttpPost("/_h/auth/v1/passkey/DeleteCredentialBatch")]
    public async Task<object> Delete(DeleteBody req)
    {
        var me = HttpContext.RequireUser();
        await Ensure(db);
        foreach (var id in req.CredentialIDs ?? [])
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM passkey_credentials WHERE \"Id\" = {id} AND \"UserId\" = {me.Id}");
        return new { };
    }

    [HttpPost("/_h/auth/v1/passkey/RenameCredential")]
    public async Task<object> Rename(RenameBody req)
    {
        var me = HttpContext.RequireUser();
        var nick = (req.NewNickname ?? "").Trim();
        if (nick.Length is 0 or > 50) throw ApiException.BadRequest(3, "Name your passkey with 1 to 50 characters.");
        await Ensure(db);
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE passkey_credentials SET \"Nickname\" = {nick} WHERE \"Id\" = {req.CredentialID} AND \"UserId\" = {me.Id}");
        return new { };
    }
}
