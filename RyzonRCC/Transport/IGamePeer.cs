using System.Net;

namespace RyzonRCC.Transport;

// One connected game client, whatever carries its packets: RakNet over UDP (the desktop player) or RbxTransport
// channels over a WebSocket (the web client, see RnaPeer).
public interface IGamePeer : IDisposable
{
    IPEndPoint EndPoint { get; }
    bool Disconnected { get; }
    Task SendReliableOrderedAsync(ReadOnlyMemory<byte> payload, byte channel = 0);
    Task SendUnreliableAsync(ReadOnlyMemory<byte> payload);
    Task TickRetransmitAsync();
    void Trace(string dir, ReadOnlySpan<byte> p);
}
