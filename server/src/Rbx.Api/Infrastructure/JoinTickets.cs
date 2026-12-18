using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace Rbx.Api.Infrastructure;





public static class JoinTickets
{
    static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    static readonly ConcurrentDictionary<string, (long UserId, Guid JobId, DateTime Expires)> Live = new();

    public static string Issue(long userId, Guid jobId)
    {
        var now = DateTime.UtcNow;
        foreach (var (key, value) in Live) if (value.Expires < now) Live.TryRemove(key, out _);
        
        var ticket = Convert.ToHexString(RandomNumberGenerator.GetBytes(20)).ToLowerInvariant();
        Live[SessionService.Hash(ticket)] = (userId, jobId, now + Lifetime);
        return ticket;
    }

    
    
    public static bool Valid(long userId, string? ticket) =>
        ticket is { Length: 40 } && Live.TryGetValue(SessionService.Hash(ticket), out var found)
        && found.UserId == userId && found.Expires >= DateTime.UtcNow;

    internal static bool Redeem(Guid jobId, long userId, string? ticket)
    {
        if (ticket is not { Length: 40 }) return false;
        var key = SessionService.Hash(ticket);
        return Live.TryGetValue(key, out var found)
            && found.JobId == jobId && found.UserId == userId && found.Expires >= DateTime.UtcNow
            && Live.TryRemove(new KeyValuePair<string, (long UserId, Guid JobId, DateTime Expires)>(key, found));
    }
}
