using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

             
                                                                                                                               
                                                                                                                             
                                                                                                                           
                                   
              
public static class LoginCodes
{
    public sealed class Entry
    {
        public required string Code { get; init; }
        public required string PrivateKey { get; init; }
        public required DateTime Expires { get; init; }
        public string Status = "Created";
        public long? UserId;
        public string? AccountName;
        public string? Session;   // the approving session's token hash
    }

    static readonly ConcurrentDictionary<string, Entry> Codes = new(StringComparer.OrdinalIgnoreCase);
    const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";               

    public static Entry Create(DateTime now)
    {
        foreach (var (k, v) in Codes) if (v.Expires < now) Codes.TryRemove(k, out _);
        while (true)
        {
            var code = new string(Enumerable.Range(0, 6).Select(_ => Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)]).ToArray());
            var e = new Entry { Code = code, PrivateKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(), Expires = now.AddMinutes(5) };
            if (Codes.TryAdd(code, e)) return e;
        }
    }

    public static Entry? Find(string? code, DateTime now)
    {
        if (string.IsNullOrWhiteSpace(code) || !Codes.TryGetValue(code.Trim(), out var e)) return null;
        if (e.Expires < now && e.Status is not ("Validated" or "Cancelled")) e.Status = "Expired";
        return e;
    }

                                                                                                                                 
    public static (long UserId, string? Session)? Redeem(string? code, string? privateKey, DateTime now)
    {
        var e = Find(code, now);
        if (e is null || e.Status != "Validated" || e.UserId is null || e.Expires < now
            || !CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(e.PrivateKey), System.Text.Encoding.UTF8.GetBytes(privateKey ?? "")))
            return null;
        return Codes.TryRemove(e.Code, out _) ? (e.UserId.Value, e.Session) : null;
    }
}

[ApiController]
public class ClientAuthController(AppDb db, TimeProvider clock, IConfiguration cfg) : ControllerBase
{
    DateTime Now => clock.GetUtcNow().UtcDateTime;

                                                                                                                                          
    [HttpGet("/_h/auth/v1/client-assertion")]
    public object ClientAssertion() => new { clientAssertion = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) };

    public record CodeRequest(string? Code, string? PrivateKey);

    [HttpPost("/_h/apis/auth-token-service/v1/login/create")]
    public object Create()
    {
        var e = LoginCodes.Create(Now);
        return new { code = e.Code, status = e.Status, imagePath = "", expirationTime = e.Expires, privateKey = e.PrivateKey };
    }

    [HttpPost("/_h/apis/auth-token-service/v1/login/status")]
    public object Status(CodeRequest req)
    {
        var e = LoginCodes.Find(req.Code, Now);
        if (e is null || e.PrivateKey != req.PrivateKey) throw ApiException.BadRequest(1, "Code is invalid.");
        return new { status = e.Status, accountName = e.AccountName, accountPictureUrl = (string?)null, expirationTime = e.Expires };
    }

    [HttpPost("/_h/apis/auth-token-service/v1/login/cancel")]
    public object Cancel(CodeRequest req)
    {
        if (LoginCodes.Find(req.Code, Now) is { } e && (e.PrivateKey == req.PrivateKey || HttpContext.CurrentUserOrNull()?.Id is { } id && e.UserId == id))
            e.Status = "Cancelled";
        return new { };
    }

                                                                                                                             
    [HttpPost("/_h/apis/auth-token-service/v1/login/entercode")]
    public async Task<object> EnterCode(CodeRequest req)
    {
        var me = HttpContext.RequireUser();
        var e = LoginCodes.Find(req.Code, Now);
        if (e is null || e.Status is not ("Created" or "UserLinked")) throw ApiException.BadRequest(1, "Code is invalid.");
        var name = (await db.Users.FindAsync(me.Id))?.Username;
        e.UserId = me.Id; e.AccountName = name; e.Status = "UserLinked";
        return new { status = e.Status, deviceInfo = "Ryzon", location = (string?)null, mapImagePath = (string?)null, expirationTime = e.Expires };
    }

    [HttpPost("/_h/apis/auth-token-service/v1/login/validateCode")]
    public object ValidateCode(CodeRequest req)
    {
        var me = HttpContext.RequireUser();
        var e = LoginCodes.Find(req.Code, Now);
        if (e is null || e.UserId != me.Id || e.Status != "UserLinked") throw ApiException.BadRequest(1, "Code is invalid.");
        e.Session = me.TokenHash; e.Status = "Validated";
        return new { };
    }
}
