using System.Security.Cryptography;

namespace Rbx.Api.Infrastructure;

// State shared by the API and a single local Studio adapter through its control transport.
internal sealed class StudioJobControl(Guid jobId, long placeId, int maxPlayers)
{
    readonly byte[] _key = RandomNumberGenerator.GetBytes(32);
    readonly object _gate = new();
    readonly HashSet<long> _admitted = [];
    bool _simulationStarted;
    bool _stopping;

    internal string AdapterToken => Convert.ToHexString(_key);

    bool Authenticate(string? token)
    {
        if (token is not { Length: 64 }) return false;
        try { return CryptographicOperations.FixedTimeEquals(_key, Convert.FromHexString(token)); }
        catch (FormatException) { return false; }
    }

    internal bool ReportSimulationStarted(string? token, long loadedPlaceId)
    {
        lock (_gate)
        {
            if (!Authenticate(token) || _stopping || loadedPlaceId != placeId) return false;
            _simulationStarted = true;
            return true;
        }
    }

    internal bool Admit(string? token, long userId, string? ticket)
    {
        lock (_gate)
        {
            if (!Authenticate(token) || !_simulationStarted || _stopping || _admitted.Count >= maxPlayers || _admitted.Contains(userId))
                return false;
            if (!JoinTickets.Redeem(jobId, userId, ticket)) return false;
            return _admitted.Add(userId);
        }
    }

    internal bool Remove(string? token, long userId)
    {
        lock (_gate) return Authenticate(token) && _admitted.Remove(userId);
    }

    internal (bool Ready, bool Stopping, long[] Players) Status()
    {
        lock (_gate) return (_simulationStarted && !_stopping, _stopping, _admitted.ToArray());
    }

    internal void RequestShutdown()
    {
        lock (_gate) _stopping = true;
    }
}
