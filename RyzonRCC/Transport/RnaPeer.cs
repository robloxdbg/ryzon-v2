using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;

namespace RyzonRCC.Transport;

// The web client (0.750+) speaks RbxTransport over WebTransport: unidirectional streams, one per (application, channel),
// each starting with a channel header, then length-framed messages; plus datagrams. The site's /wt-relay carries those
// streams and datagrams over a WebSocket to this port (same number as the UDP game port, TCP), one frame each:
//   [kind u8][stream u32 BE][bytes]   kind 1 = client opened a stream, 2 = stream data, 3 = stream finished, 4 = datagram,
//                                     5 = server opens a stream, 6 = close (u32 code + UTF-8 reason), 7 = stream reset.
// Channel header: [n u8 = 6][version u8 = 1][application u8][channel id u32 BE]; channel id "ctrl" is the application's
// control channel. Message: [u32 BE: 0x80000000 | length][bytes]; the top bit marks the last piece of a message.
// Application 4 is replication: its messages are the same packets RakNet carries (0x90 join, 0x8A ticket, 0x83 ...).
public sealed class RnaPeer : IGamePeer
{
    public const byte Replication = 4;
    const byte KOpen = 1, KData = 2, KFin = 3, KDatagram = 4, KServerOpen = 5, KClose = 6, KReset = 7;
    static readonly uint Ctrl = BinaryPrimitives.ReadUInt32BigEndian("ctrl"u8);

    readonly WebSocket _ws;
    // Frames go out through one queue per player, written by its own task: a send never waits on the network. The physics
    // loop, chat and the script thread send to every player in turn, so before this one slow connection (a phone, weak wifi,
    // a throttled tab) held them all, and everyone saw everyone else stand still ("ghost walking") and missed chats.
    readonly System.Threading.Channels.Channel<byte[]> _out =
        System.Threading.Channels.Channel.CreateUnbounded<byte[]>(new System.Threading.Channels.UnboundedChannelOptions { SingleReader = true });
    long _queued;
    int _dropped;
    public long QueuedKB => Interlocked.Read(ref _queued) / 1024;
    // Physics and pongs are skipped for a player with this much waiting (the next tick replaces them); a player this far
    // behind on everything is disconnected rather than buffered without end.
    const long DropUnreliableAbove = 256 * 1024;
    const long GiveUpAbove = 64L * 1024 * 1024;
    readonly Dictionary<uint, Incoming> _incoming = new();
    readonly Dictionary<(byte App, uint Channel), uint> _outgoing = new();
    readonly Dictionary<byte, byte> _wireApp = new();
    readonly object _gate = new();
    uint _nextStream = 3;
    int _datagramsLogged;

    // RbxTransport channel the server's replication packets go out on (the one the client sends its own on).
    static readonly bool Dump = Environment.GetEnvironmentVariable("RYZON_RNA_DUMP") == "1";
    static readonly object DumpGate = new();
    static readonly bool Debug = Environment.GetEnvironmentVariable("RYZON_RNA_DEBUG") == "1";
    const uint SendChannel = 1;

    public IPEndPoint EndPoint { get; }
    public bool Disconnected { get; private set; }

    sealed class Incoming
    {
        public byte[]? Header;
        public byte App;
        public uint Channel;
        public readonly MemoryStream Buffer = new();
        public readonly MemoryStream Message = new();
    }

    RnaPeer(WebSocket ws, IPEndPoint endPoint)
    {
        _ws = ws;
        EndPoint = endPoint;
        _ = Task.Run(WriteLoopAsync);
    }

    async Task WriteLoopAsync()
    {
        try
        {
            await foreach (var f in _out.Reader.ReadAllAsync())
            {
                try { await _ws.SendAsync(f, WebSocketMessageType.Binary, true, CancellationToken.None); }
                catch (Exception e) when (e is IOException or WebSocketException or ObjectDisposedException or OperationCanceledException) { Disconnected = true; break; }
                finally { Interlocked.Add(ref _queued, -f.Length); }
            }
        }
        finally { _out.Writer.TryComplete(); }
    }

    // Accepts WebSocket connections on the game port (TCP) and runs each as a peer until it closes.
    public static async Task ListenAsync(IPAddress bind, int port, Func<RnaPeer, Task> onPeer, CancellationToken stop)
    {
        var listener = new TcpListener(bind, port);
        try { listener.Start(); }
        catch (SocketException e) { Log.Warn($"web client socket on tcp {bind}:{port} unavailable: {e.Message}"); return; }
        Log.Info($"web client socket on tcp {bind}:{port}");
        using var stopping = stop.Register(listener.Stop);
        while (!stop.IsCancellationRequested)
        {
            TcpClient tcp;
            try { tcp = await listener.AcceptTcpClientAsync(stop); }
            catch (Exception) when (stop.IsCancellationRequested) { break; }
            catch (SocketException) { continue; }
            _ = Task.Run(async () =>
            {
                using (tcp)
                {
                    try
                    {
                        tcp.NoDelay = true;
                        var stream = tcp.GetStream();
                        var (ok, forwardedFor) = await HandshakeAsync(stream, stop);
                        if (!ok) return;
                        var remote = (IPEndPoint)tcp.Client.RemoteEndPoint!;
                        var ep = IPAddress.TryParse(forwardedFor, out var real) ? new IPEndPoint(real, remote.Port) : remote;
                        using var ws = WebSocket.CreateFromStream(stream, new WebSocketCreationOptions { IsServer = true, KeepAliveInterval = TimeSpan.FromSeconds(15) });
                        // The engine speaks first in binary frames; the voice page (Site/webclient/voice.js) opens with a text frame.
                        var (type, first) = await ReadMessageAsync(ws, stop);
                        if (first is null) return;
                        if (type == WebSocketMessageType.Text)
                        {
                            await Protocol.Voice.ServeWebAsync(ws, Encoding.UTF8.GetString(first), port, ep, stop);
                            return;
                        }
                        var peer = new RnaPeer(ws, ep) { _first = first };
                        await onPeer(peer);
                    }
                    catch (Exception e) when (e is IOException or WebSocketException or SocketException or OperationCanceledException) { }
                    catch (Exception e) { Log.Warn($"web client connection error: {e}"); }
                }
            });
        }
    }

    static async Task<(WebSocketMessageType Type, byte[]? Bytes)> ReadMessageAsync(WebSocket ws, CancellationToken stop)
    {
        var buffer = new byte[64 * 1024];
        var message = new MemoryStream();
        while (true)
        {
            var r = await ws.ReceiveAsync(buffer, stop);
            if (r.MessageType == WebSocketMessageType.Close) return (r.MessageType, null);
            message.Write(buffer, 0, r.Count);
            if (message.Length > 1024 * 1024) return (r.MessageType, null);
            if (r.EndOfMessage) return (r.MessageType, message.ToArray());
        }
    }

    byte[]? _first;

    // Minimal HTTP/1.1 upgrade. Returns the client address the site's relay vouches for (X-Ryzon-Client), if any.
    static async Task<(bool Ok, string? ForwardedFor)> HandshakeAsync(NetworkStream stream, CancellationToken stop)
    {
        var head = new MemoryStream();
        var one = new byte[1];
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (head.Length < 8192)
        {
            if (await stream.ReadAsync(one, timeout.Token) == 0) return (false, null);
            head.WriteByte(one[0]);
            var b = head.GetBuffer();
            var n = (int)head.Length;
            if (n >= 4 && b[n - 4] == '\r' && b[n - 3] == '\n' && b[n - 2] == '\r' && b[n - 1] == '\n') break;
        }
        var lines = Encoding.ASCII.GetString(head.ToArray()).Split("\r\n");
        var headers = lines.Skip(1).Select(l => l.Split(':', 2)).Where(p => p.Length == 2)
            .GroupBy(p => p[0].Trim().ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First()[1].Trim());
        if (!headers.TryGetValue("sec-websocket-key", out var key) || !lines[0].StartsWith("GET ", StringComparison.Ordinal))
        {
            await stream.WriteAsync("HTTP/1.1 400 Bad Request\r\nContent-Length: 0\r\n\r\n"u8.ToArray(), stop);
            return (false, null);
        }
        var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n"), stop);
        return (true, headers.GetValueOrDefault("x-ryzon-client"));
    }

    // Reads frames until the connection ends; replication messages go to onAppPacket.
    public async Task RunAsync(Func<byte[], Task> onAppPacket, CancellationToken stop)
    {
        var buffer = new byte[64 * 1024];
        var frame = new MemoryStream();
        try
        {
            if (Interlocked.Exchange(ref _first, null) is { Length: >= 5 } f0)
                await OnFrameAsync(f0[0], BinaryPrimitives.ReadUInt32BigEndian(f0.AsSpan(1, 4)), f0.AsMemory(5), onAppPacket);
            while (!stop.IsCancellationRequested && _ws.State == WebSocketState.Open)
            {
                var r = await _ws.ReceiveAsync(buffer, stop);
                if (r.MessageType == WebSocketMessageType.Close) break;
                frame.Write(buffer, 0, r.Count);
                if (frame.Length > 128 * 1024 * 1024) break;
                if (!r.EndOfMessage) continue;
                var f = frame.ToArray();
                frame.SetLength(0);
                if (f.Length < 5) continue;
                if (Debug) Log.Info($"[{EndPoint}] rna << kind={f[0]} s={BinaryPrimitives.ReadUInt32BigEndian(f.AsSpan(1, 4))} len={f.Length - 5} {Convert.ToHexString(f.AsSpan(5, Math.Min(f.Length - 5, 12)))}");
                await OnFrameAsync(f[0], BinaryPrimitives.ReadUInt32BigEndian(f.AsSpan(1, 4)), f.AsMemory(5), onAppPacket);
            }
        }
        catch (Exception e) when (e is IOException or WebSocketException or OperationCanceledException or ObjectDisposedException) { }
        finally
        {
            Disconnected = true;
        }
    }

    async Task OnFrameAsync(byte kind, uint id, ReadOnlyMemory<byte> body, Func<byte[], Task> onAppPacket)
    {
        switch (kind)
        {
            case KOpen:
                lock (_gate) _incoming[id] = new Incoming();
                return;
            case KFin:
            case KReset:
                lock (_gate) _incoming.Remove(id);
                return;
            case KClose:
                Log.Info($"[{EndPoint}] web client closed the session (code {(body.Length >= 4 ? BinaryPrimitives.ReadUInt32BigEndian(body.Span) : 0)})");
                Disconnected = true;
                return;
            case KDatagram:
            {
                // [wire id][u16 sequence][packet]; the wire id was announced on the application's control channel.
                if (body.Length < 4) return;
                byte wireApp;
                lock (_gate) if (!_wireApp.TryGetValue(body.Span[0], out wireApp)) wireApp = 0xFF;
                if (wireApp == Replication) { await DeliverAsync(body[3..].ToArray(), onAppPacket); return; }
                if (_datagramsLogged++ < 3 && wireApp != 6) Log.Info($"[{EndPoint}] <- rna datagram (app {wireApp}) {Convert.ToHexString(body.Span[..Math.Min(body.Length, 32)])}");
                return;
            }
            case KData:
                break;
            default:
                return;
        }
        Incoming? s;
        lock (_gate) _incoming.TryGetValue(id, out s);
        if (s is null) return;
        s.Buffer.Write(body.Span);
        var data = s.Buffer.GetBuffer().AsMemory(0, (int)s.Buffer.Length);
        int pos = 0;
        if (s.Header is null)
        {
            if (data.Length < 1 || data.Length < 1 + data.Span[0]) return;
            int n = data.Span[0];
            s.Header = data[..(1 + n)].ToArray();
            if (n >= 6)
            {
                s.App = s.Header[2];
                s.Channel = BinaryPrimitives.ReadUInt32BigEndian(s.Header.AsSpan(3, 4));
            }
            pos = 1 + n;
            await OpenStreamAsync(s.App, s.Channel, s.Header);
            if (s.Channel == Ctrl) await SendMessageAsync(s.App, Ctrl, new byte[] { 0, 0 });
        }
        while (data.Length - pos >= 4)
        {
            uint word = BinaryPrimitives.ReadUInt32BigEndian(data.Span.Slice(pos, 4));
            int len = (int)(word & 0x7FFFFFFF);
            if (data.Length - pos - 4 < len) break;
            s.Message.Write(data.Span.Slice(pos + 4, len));
            pos += 4 + len;
            if ((word & 0x80000000) == 0) continue;
            var msg = s.Message.ToArray();
            s.Message.SetLength(0);
            if (s.App == Replication && s.Channel != Ctrl) await DeliverAsync(msg, onAppPacket);
            else if (s.Channel == Ctrl && msg.Length >= 10 && msg[0] == 2)
            {
                // OpenUnreliableChannel: [2][application][channel id u32 BE][wire id u32 BE]
                lock (_gate) _wireApp[(byte)BinaryPrimitives.ReadUInt32BigEndian(msg.AsSpan(6, 4))] = msg[1];
            }
            else if (s.Channel == Ctrl && msg.Length > 0 && msg[0] != 0)
                Log.Info($"[{EndPoint}] <- rna ctrl app={s.App} {Convert.ToHexString(msg.AsSpan(0, Math.Min(msg.Length, 32)))}");
        }
        var rest = data[pos..].ToArray();
        s.Buffer.SetLength(0);
        s.Buffer.Write(rest);
    }

    // Connected pings (RakNet's 0x00 and Roblox's 0x51-0x53) are answered here, as RakNetPeer does; the rest go to the game.
    async Task DeliverAsync(byte[] msg, Func<byte[], Task> onAppPacket)
    {
        byte id = msg[0];
        if (id is RakNetPeer.IdConnectedPing or 0x51 or 0x52 or 0x53)
        {
            if (msg.Length < 9) return;
            var pong = new byte[Math.Max(25, msg.Length)];
            pong[0] = id == RakNetPeer.IdConnectedPing ? RakNetPeer.IdConnectedPong : (byte)(id + 3);
            msg.AsSpan(1, 8).CopyTo(pong.AsSpan(1, 8));
            BinaryPrimitives.WriteUInt64BigEndian(pong.AsSpan(9, 8), (ulong)Environment.TickCount64);
            BinaryPrimitives.WriteUInt64BigEndian(pong.AsSpan(17, 8), (ulong)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1000UL);
            await SendUnreliableAsync(pong);
            return;
        }
        await onAppPacket(msg);
        if (id == RakNetPeer.IdDisconnectionNotification) Disconnected = true;
    }

    // The server's own stream for (app, channel), opened with the same channel header the client used.
    Task<uint> OpenStreamAsync(byte app, uint channel, byte[]? header = null)
    {
        // Queued under the lock, so no other sender's data for this stream can get ahead of its opening frames.
        lock (_gate)
        {
            if (_outgoing.TryGetValue((app, channel), out var have)) return Task.FromResult(have);
            uint id = _nextStream;
            _nextStream += 4;
            _outgoing[(app, channel)] = id;
            header ??= [6, 1, app, (byte)(channel >> 24), (byte)(channel >> 16), (byte)(channel >> 8), (byte)channel];
            SendFrameAsync(KServerOpen, id, ReadOnlyMemory<byte>.Empty);
            SendFrameAsync(KData, id, header);
            return Task.FromResult(id);
        }
    }

    async Task SendMessageAsync(byte app, uint channel, ReadOnlyMemory<byte> payload, bool droppable = false)
    {
        var id = await OpenStreamAsync(app, channel);
        // Whole messages only, so a skipped one leaves the stream intact.
        if (droppable && Interlocked.Read(ref _queued) > DropUnreliableAbove)
        {
            if (_dropped++ % 500 == 0) Log.Info($"[{EndPoint}] web client is behind ({Interlocked.Read(ref _queued) / 1024} KB waiting): skipping physics updates ({_dropped} so far)");
            return;
        }
        var buf = new byte[4 + payload.Length];
        BinaryPrimitives.WriteUInt32BigEndian(buf, 0x80000000u | (uint)payload.Length);
        payload.Span.CopyTo(buf.AsSpan(4));
        await SendFrameAsync(KData, id, buf);
    }

    Task SendFrameAsync(byte kind, uint id, ReadOnlyMemory<byte> body)
    {
        if (Disconnected) return Task.CompletedTask;
        var f = new byte[5 + body.Length];
        f[0] = kind;
        BinaryPrimitives.WriteUInt32BigEndian(f.AsSpan(1, 4), id);
        body.Span.CopyTo(f.AsSpan(5));
        if (Interlocked.Add(ref _queued, f.Length) > GiveUpAbove)
        {
            Log.Warn($"[{EndPoint}] web client stopped reading ({Interlocked.Read(ref _queued) / (1024 * 1024)} MB waiting): disconnecting it");
            Disconnected = true;
            try { _ws.Abort(); } catch { }
            return Task.CompletedTask;
        }
        if (!_out.Writer.TryWrite(f)) Interlocked.Add(ref _queued, -f.Length);
        return Task.CompletedTask;
    }

    public async Task SendReliableOrderedAsync(ReadOnlyMemory<byte> payload, byte channel = 0)
    {
        Trace("->", payload.Span);
        if (Dump) lock (DumpGate) File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "rna-sent.txt"), Convert.ToHexString(payload.Span) + Environment.NewLine);
        await SendMessageAsync(Replication, SendChannel, payload);
    }

    // Physics and other unreliable packets ride the reliable channel (the WebSocket is ordered and reliable anyway), but are
    // skipped while the player's queue is backed up.
    public Task SendUnreliableAsync(ReadOnlyMemory<byte> payload) => SendMessageAsync(Replication, SendChannel, payload, droppable: true);

    public Task TickRetransmitAsync() => Task.CompletedTask;

    readonly Queue<string> _trace = new();
    public void Trace(string dir, ReadOnlySpan<byte> p)
    {
        var line = $"{DateTime.Now:HH:mm:ss.fff} {dir} {p.Length}B {Convert.ToHexString(p[..Math.Min(p.Length, dir == "->" ? 2048 : 40)])}";
        lock (_trace) { _trace.Enqueue(line); while (_trace.Count > 160) _trace.Dequeue(); }
    }

    public void Dispose()
    {
        Disconnected = true;
        try { _ws.Abort(); } catch { }
        _out.Writer.TryComplete();
    }
}
