using System.Collections.Concurrent;
using System.Net;

namespace Rbx.Api.Infrastructure;

/// <summary>
/// Joins the website has just handed out, keyed by player and game server port. Clients that no longer carry a ticket the game
/// server can read (0.742) are admitted if the player asked to join this very server in the last ten minutes, from the same IPv4
/// address when both addresses are IPv4. A join is used up by the first connection that claims it.
/// </summary>
public static class PendingJoins
{
    static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    static readonly ConcurrentDictionary<(long UserId, int Port), (string? Ip, DateTime Expires)> Live = new();

    public static void Add(long userId, int port, string? ip)
    {
        var now = DateTime.UtcNow;
        foreach (var (key, value) in Live) if (value.Expires < now) Live.TryRemove(key, out _);
        Live[(userId, port)] = (ip, now + Lifetime);
    }

    // A new server takes over a port: joins handed out for the old one must not open it.
    public static void Forget(int port)
    {
        foreach (var key in Live.Keys) if (key.Port == port) Live.TryRemove(key, out _);
    }

    public static bool Has(long userId, int port) => Live.TryGetValue((userId, port), out var found) && found.Expires >= DateTime.UtcNow;

    public static bool Take(long userId, int port, string? ip)
    {
        if (!Live.TryGetValue((userId, port), out var found) || found.Expires < DateTime.UtcNow) return false;
        if (IPAddress.TryParse(found.Ip, out var asked) && IPAddress.TryParse(ip, out var connected)
            && asked.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
            && connected.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !asked.Equals(connected)) return false;
        return Live.TryRemove((userId, port), out _);
    }
}
