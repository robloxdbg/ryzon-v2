using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using RyzonRCC.Transport;

namespace RyzonRCC;

             
                                                                                                  
                                                                                                   
                                                                                                       
              
public sealed class Relay(UdpClient listener, IPEndPoint upstream, string logDir)
{
    readonly ConcurrentDictionary<IPEndPoint, Link> _links = new();
    readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    readonly StreamWriter _capture = new(Path.Combine(logDir, $"capture-{DateTime.Now:yyyyMMdd-HHmmss}.jsonl")) { AutoFlush = true };
    readonly object _gate = new();

    sealed class Link
    {
        public required UdpClient UpstreamSock;
        public required IPEndPoint ClientEp;
        public ulong ServerGuid;
                                                  
        public byte[]? ClientPub;
        public byte[]? ClientHsTx;
        public byte[]? ClientPlainReq2;
        public SessionCrypto? DownstreamCrypto;
                                                  
        public byte[]? MitmSk, MitmPk;
        public byte[]? StudioHsRx;
        public SessionCrypto? UpstreamCrypto;
        public byte EncMode = 2;
        public ushort Mtu = 1200;
        public ulong ClientTime;
        public ulong ClientGuid;
        public readonly Reassembler C2S = new();
        public readonly Reassembler S2C = new();
    }

    sealed class Reassembler
    {
        readonly Dictionary<ushort, byte[]?[]> _splits = new();
        readonly Dictionary<ushort, int> _counts = new();

        public List<byte[]> FeedDatagram(ReadOnlySpan<byte> plain)
        {
            var outMsgs = new List<byte[]>();
            if (plain.Length < 4 || (plain[0] & 0x80) == 0 || (plain[0] & 0x60) != 0) return outMsgs;
            int pos = 4;
            while (pos + 3 <= plain.Length)
            {
                byte fh = plain[pos++];
                int rel = (fh >> 5) & 7;
                bool isSplit = (fh & 0x10) != 0;
                int bitLen = BinaryPrimitives.ReadUInt16BigEndian(plain.Slice(pos, 2)); pos += 2;
                int byteLen = (bitLen + 7) >> 3;
                if (rel is 2 or 3 or 4 or 6 or 7) { if (pos + 3 > plain.Length) break; pos += 3; }
                if (rel is 1 or 4) { if (pos + 3 > plain.Length) break; pos += 3; }
                if (rel is 1 or 3 or 4 or 7) { if (pos + 4 > plain.Length) break; pos += 4; }
                int splitCount = 0, splitIdx = 0; ushort splitId = 0;
                if (isSplit)
                {
                    if (pos + 10 > plain.Length) break;
                    splitCount = (int)BinaryPrimitives.ReadUInt32BigEndian(plain.Slice(pos, 4));
                    splitId = BinaryPrimitives.ReadUInt16BigEndian(plain.Slice(pos + 4, 2));
                    splitIdx = (int)BinaryPrimitives.ReadUInt32BigEndian(plain.Slice(pos + 6, 4));
                    pos += 10;
                }
                if (pos + byteLen > plain.Length) break;
                var body = plain.Slice(pos, byteLen).ToArray();
                pos += byteLen;
                if (!isSplit) { outMsgs.Add(body); continue; }
                if (splitCount <= 0 || splitCount > 8192 || splitIdx < 0 || splitIdx >= splitCount) continue;
                if (!_splits.TryGetValue(splitId, out var arr)) { _splits[splitId] = arr = new byte[splitCount][]; _counts[splitId] = 0; }
                if (arr[splitIdx] is null) { arr[splitIdx] = body; _counts[splitId]++; }
                if (_counts[splitId] == arr.Length)
                {
                    _splits.Remove(splitId); _counts.Remove(splitId);
                    var full = new byte[arr.Sum(x => x!.Length)];
                    int o = 0;
                    foreach (var p in arr) { p!.CopyTo(full, o); o += p.Length; }
                    outMsgs.Add(full);
                }
            }
            return outMsgs;
        }
    }

    public static IPEndPoint? Configured()
    {
        var file = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "relay.txt");
        if (!File.Exists(file)) return null;
        var text = File.ReadAllText(file).Trim();
        var colon = text.LastIndexOf(':');
        return colon > 0 && IPAddress.TryParse(text[..colon], out var ip) && int.TryParse(text[(colon + 1)..], out var port) ? new IPEndPoint(ip, port) : null;
    }

    void Record(string kind, string dir, IPEndPoint client, byte[] data)
    {
        var line = JsonSerializer.Serialize(new { t = _clock.Elapsed.TotalMilliseconds, kind, dir, client = client.ToString(), id = data.Length > 0 ? data[0] : -1, len = data.Length, hex = Convert.ToHexString(data) });
        lock (_gate) _capture.WriteLine(line);
    }

    public async Task RunAsync(CancellationToken stop)
    {
        Log.Info($"MITM decrypting relay mode: forwarding to {upstream}");
        while (!stop.IsCancellationRequested)
        {
            UdpReceiveResult got;
            try { got = await listener.ReceiveAsync(stop); }
            catch (OperationCanceledException) { break; }
            catch (SocketException) { continue; }
            var client = got.RemoteEndPoint;
            var buf = got.Buffer;
            var link = _links.GetOrAdd(client, c =>
            {
                var u = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
                u.Client.IOControl(-1744830452, [0], null);
                var l = new Link { UpstreamSock = u, ClientEp = c };
                _ = Task.Run(() => PumpBackAsync(l, stop));
                Log.Info($"relay: new client {c} via local port {((IPEndPoint)u.Client.LocalEndPoint!).Port}");
                return l;
            });

            if (Offline.HasMagic(buf) && buf[0] == Offline.OpenRequest1)
            {
                Record("offline", "c2s", client, buf);
                await link.UpstreamSock.SendAsync(buf, upstream, stop);
                continue;
            }
            if (Offline.HasMagic(buf) && buf[0] == Offline.OpenRequest2)
            {
                await HandleClientReq2Async(link, buf, stop);
                continue;
            }
            if (link.DownstreamCrypto is not null && link.UpstreamCrypto is not null)
            {
                var plain = link.DownstreamCrypto.Decrypt(buf);
                if (plain is null) { Log.Warn($"relay c2s decrypt fail len={buf.Length}"); continue; }
                Record("dgram", "c2s", client, plain);
                foreach (var msg in link.C2S.FeedDatagram(plain))
                {
                    Record("app", "c2s", client, msg);
                    Log.Info($"[MITM c2s] id=0x{msg[0]:x2} ({msg[0]}) len={msg.Length}");
                }
                plain = RewriteConnRequestPassword(plain);
                await link.UpstreamSock.SendAsync(link.UpstreamCrypto.Encrypt(plain), upstream, stop);
            }
        }
    }

    static byte[] RewriteConnRequestPassword(byte[] plain)
    {
        if (plain.Length < 4 || (plain[0] & 0x80) == 0 || (plain[0] & 0x60) != 0) return plain;
        int pos = 4;
        while (pos + 3 <= plain.Length)
        {
            byte fh = plain[pos];
            int rel = (fh >> 5) & 7;
            bool isSplit = (fh & 0x10) != 0;
            int bitLenOff = pos + 1;
            int bitLen = BinaryPrimitives.ReadUInt16BigEndian(plain.AsSpan(bitLenOff, 2));
            int byteLen = (bitLen + 7) >> 3;
            int hdrEnd = pos + 3;
            if (rel is 2 or 3 or 4 or 6 or 7) hdrEnd += 3;
            if (rel is 1 or 4) hdrEnd += 3;
            if (rel is 1 or 3 or 4 or 7) hdrEnd += 4;
            if (isSplit) hdrEnd += 10;
            if (hdrEnd + byteLen > plain.Length) break;
            if (!isSplit && byteLen == 24 && plain[hdrEnd] == 0x09 &&
                plain[hdrEnd + 18] == 0x37 && plain[hdrEnd + 19] == 0x4F &&
                plain[hdrEnd + 20] == 0x5E && plain[hdrEnd + 21] == 0x11)
            {
                                                                                         
                var outBuf = new byte[plain.Length - 4];
                Buffer.BlockCopy(plain, 0, outBuf, 0, hdrEnd + 18);
                BinaryPrimitives.WriteUInt16BigEndian(outBuf.AsSpan(bitLenOff, 2), (ushort)(20 * 8));
                outBuf[hdrEnd + 18] = 0x5E;
                outBuf[hdrEnd + 19] = 0x11;
                Buffer.BlockCopy(plain, hdrEnd + 24, outBuf, hdrEnd + 20, plain.Length - (hdrEnd + 24));
                Log.Info("[MITM] Rewrote ID_CONNECTION_REQUEST password (6B -> Studio 2B 5E11)");
                return outBuf;
            }
            pos = hdrEnd + byteLen;
        }
        return plain;
    }

    async Task HandleClientReq2Async(Link link, byte[] buf, CancellationToken stop)
    {
        byte aadLen = buf[18];
        ushort ctLen = BinaryPrimitives.ReadUInt16BigEndian(buf.AsSpan(19, 2));
        var cpub = buf.AsSpan(23, 32).ToArray();
        var (hsRx, hsTx) = Crypto.ServerSessionKeys(Crypto.LocalPk1, Crypto.LocalSk1, cpub);
        var pt = Crypto.HandshakeDecrypt(hsRx, buf.AsSpan(0, aadLen), buf.AsSpan(aadLen, ctLen), buf.AsSpan(aadLen + ctLen, 12), buf.AsSpan(aadLen + ctLen + 12, 16));
        if (pt is null) { Log.Warn("relay: failed to decrypt client Req2"); return; }

        link.ClientPub = cpub;
        link.ClientHsTx = hsTx;
        link.ClientPlainReq2 = pt;
        link.ClientTime = BinaryPrimitives.ReadUInt64BigEndian(pt.AsSpan(0, 8));
        link.ClientGuid = BinaryPrimitives.ReadUInt64BigEndian(pt.AsSpan(8, 8));
        link.Mtu = BinaryPrimitives.ReadUInt16BigEndian(pt.AsSpan(16, 2));
        link.EncMode = pt[18];
        Record("req2_plain", "c2s", link.ClientEp, pt);

                                                                                                    
        var (mSk, mPk) = Crypto.GenerateKeyPair();
        link.MitmSk = mSk; link.MitmPk = mPk;
        var (stRx, stTx) = Crypto.ClientSessionKeys(mPk, mSk, Crypto.LocalPk1);
        link.StudioHsRx = stRx;

        var aad = new byte[aadLen];
        buf.AsSpan(0, aadLen).CopyTo(aad);
        mPk.CopyTo(aad, 23);
        var outPt = (byte[])pt.Clone();
        Offline.WriteSystemAddress(outPt.AsSpan(19, 7), upstream);

        var enc = Crypto.HandshakeEncrypt(stTx, aad, outPt, 0);
        var padded = new byte[buf.Length];
        enc.CopyTo(padded, 0);
        await link.UpstreamSock.SendAsync(padded, upstream, stop);
    }

    async Task PumpBackAsync(Link link, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            UdpReceiveResult got;
            try { got = await link.UpstreamSock.ReceiveAsync(stop); }
            catch (OperationCanceledException) { break; }
            catch (SocketException) { continue; }
            var buf = got.Buffer;

            if (Offline.HasMagic(buf) && buf[0] == Offline.OpenReply1)
            {
                if (buf.Length >= 25) link.ServerGuid = BinaryPrimitives.ReadUInt64BigEndian(buf.AsSpan(17, 8));
                Record("offline", "s2c", link.ClientEp, buf);
                await listener.SendAsync(buf, link.ClientEp, stop);
                continue;
            }
            if (Offline.HasMagic(buf) && buf[0] == Offline.OpenReply2 && link.StudioHsRx is not null && link.ClientPub is not null && link.ClientHsTx is not null)
            {
                byte aadLen = buf[18];
                int ctLen = buf.Length - aadLen - 28;
                var pt = Crypto.HandshakeDecrypt(link.StudioHsRx, buf.AsSpan(0, aadLen), buf.AsSpan(aadLen, ctLen), buf.AsSpan(buf.Length - 28, 12), buf.AsSpan(buf.Length - 16, 16));
                if (pt is null) { Log.Warn("relay: failed to decrypt Studio Reply2"); continue; }
                Record("rep2_plain", "s2c", link.ClientEp, pt);
                var studioEphPk = pt.AsSpan(0, 32).ToArray();
                byte encMode = pt[50];
                bool useAes = encMode == 2;
                                                                                                 
                var (upRx, upTx) = Crypto.ClientSessionKeys(link.MitmPk!, link.MitmSk!, studioEphPk);
                link.UpstreamCrypto = new SessionCrypto(upRx, upTx, useAes);

                                                                        
                var (srvEphSk, srvEphPk) = Crypto.GenerateKeyPair();
                var (dnRx, dnTx) = Crypto.ServerSessionKeys(srvEphPk, srvEphSk, link.ClientPub);
                link.DownstreamCrypto = new SessionCrypto(dnRx, dnTx, useAes);

                var replyPt = (byte[])pt.Clone();
                srvEphPk.CopyTo(replyPt, 0);
                Offline.WriteSystemAddress(replyPt.AsSpan(51, 7), link.ClientEp);
                var replyBuf = Crypto.HandshakeEncrypt(link.ClientHsTx, buf.AsSpan(0, aadLen), replyPt, 0);
                Log.Info($"[MITM] Handshake bridged! enc={encMode} mtu={link.Mtu}");
                await listener.SendAsync(replyBuf, link.ClientEp, stop);
                continue;
            }
            if (link.UpstreamCrypto is not null && link.DownstreamCrypto is not null)
            {
                var plain = link.UpstreamCrypto.Decrypt(buf);
                if (plain is null) { Log.Warn($"relay s2c decrypt fail len={buf.Length}"); continue; }
                Record("dgram", "s2c", link.ClientEp, plain);
                foreach (var msg in link.S2C.FeedDatagram(plain))
                {
                    Record("app", "s2c", link.ClientEp, msg);
                    Log.Info($"[MITM s2c] id=0x{msg[0]:x2} ({msg[0]}) len={msg.Length}");
                }
                await listener.SendAsync(link.DownstreamCrypto.Encrypt(plain), link.ClientEp, stop);
            }
        }
    }
}
