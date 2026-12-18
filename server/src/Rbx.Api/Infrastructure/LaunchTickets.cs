using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace Rbx.Api.Infrastructure;





public static class LaunchTickets
{
    static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
    static readonly ConcurrentDictionary<string, (long UserId, string Session, DateTime Expires)> Live = new();

    public static string Issue(CurrentUser user, DateTime now)
    {
        foreach (var (key, value) in Live) if (value.Expires < now) Live.TryRemove(key, out _);
        var ticket = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        Live[SessionService.Hash(ticket)] = (user.Id, user.TokenHash, now + Lifetime);
        return ticket;
    }

    
    public static (long UserId, string Session)? Redeem(string? ticket, DateTime now) =>
        !string.IsNullOrEmpty(ticket) && ticket.Length <= 200 && Live.TryRemove(SessionService.Hash(ticket), out var found) && found.Expires >= now
            ? (found.UserId, found.Session) : null;
}
