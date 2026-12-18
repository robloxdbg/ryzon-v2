using System.Buffers.Binary;
using System.Net;

namespace RyzonRCC.Transport;

             
                                                                                
                                                                                            
                                                                                   
                                                                                                                                                  
                                                                                                                              
              
public static class Offline
{
    public const byte OpenRequest1 = 0x7B, OpenReply1 = 0x7E, OpenRequest2 = 0x78, OpenReply2 = 0x7D;

    public static readonly byte[] Magic = [0x00, 0xff, 0xff, 0x00, 0xfe, 0xfe, 0xfe, 0xfe, 0xfd, 0xfd, 0xfd, 0xfd, 0x12, 0x34, 0x56, 0x78];

    public static bool HasMagic(ReadOnlySpan<byte> d) => d.Length >= 17 && d.Slice(1, 16).SequenceEqual(Magic);

    public static byte[] Reply1(ulong serverGuid, int requestLength)
    {
        var mtu = (ushort)Math.Min(requestLength + 40, 1500);
        var w = new byte[28];
        w[0] = OpenReply1;
        Magic.CopyTo(w, 1);
        BinaryPrimitives.WriteUInt64BigEndian(w.AsSpan(17, 8), serverGuid);
        w[25] = 0;
        BinaryPrimitives.WriteUInt16BigEndian(w.AsSpan(26, 2), mtu);
        return w;
    }

    public sealed record HandshakeResult(
        byte[] Reply2Packet,
        SessionCrypto Crypto,
        ulong ClientGuid,
        ulong ClientTime,
        ushort Mtu,
        byte EncryptionMode);

    public static HandshakeResult? HandleRequest2(
        ReadOnlySpan<byte> d,
        IPEndPoint clientEndPoint,
        ulong serverGuid,
        byte[]? serverSk,
        byte[]? serverPk)
    {
        if (d.Length < 107 || d[0] != OpenRequest2 || !HasMagic(d)) return null;
        byte kxVer = d[17];
        byte aadLen = d[18];
        ushort ctLen = BinaryPrimitives.ReadUInt16BigEndian(d.Slice(19, 2));
        ushort keyVer = BinaryPrimitives.ReadUInt16BigEndian(d.Slice(21, 2));
        if (aadLen < 55 || aadLen + ctLen + 28 > d.Length) return null;

        var clientPub = d.Slice(23, 32);
        var aad = d[..aadLen];
        var ct = d.Slice(aadLen, ctLen);
        var nonce = d.Slice(aadLen + ctLen, 12);
        var tag = d.Slice(aadLen + ctLen + 12, 16);

                                                                                                                                  
        var candidates = new List<(byte[] Pk, byte[] Sk)>();
        if (keyVer == 0)
        {
            candidates.Add((Crypto.LocalPk1, Crypto.LocalSk1));
            candidates.Add((Crypto.LocalPk0, Crypto.LocalSk0));
        }
        if (serverPk is not null && serverSk is not null)
        {
            candidates.Add((serverPk, serverSk));
        }
        if (keyVer != 0)
        {
            candidates.Add((Crypto.LocalPk1, Crypto.LocalSk1));
            candidates.Add((Crypto.LocalPk0, Crypto.LocalSk0));
        }

        byte[]? pt = null;
        byte[]? hsTx = null;
        foreach (var (pk, sk) in candidates)
        {
            var (rx, tx) = Crypto.ServerSessionKeys(pk, sk, clientPub);
            pt = Crypto.HandshakeDecrypt(rx, aad, ct, nonce, tag);
            if (pt is not null) { hsTx = tx; break; }
        }
        if (pt is null || hsTx is null || pt.Length < 26)
        {
            Log.Warn($"RbxOpenRequest2 decrypt failed (kxVer={kxVer}, keyVer={keyVer}, aadLen={aadLen}, ctLen={ctLen})");
            return null;
        }

        ulong clientTime = BinaryPrimitives.ReadUInt64BigEndian(pt.AsSpan(0, 8));
        ulong clientGuid = BinaryPrimitives.ReadUInt64BigEndian(pt.AsSpan(8, 8));
        ushort mtu = BinaryPrimitives.ReadUInt16BigEndian(pt.AsSpan(16, 2));
        byte encMode = pt[18];                                          
        bool useAesGcm = encMode == 2;

                                                                               
        var (ephSk, ephPk) = Crypto.GenerateKeyPair();
        var (dataRx, dataTx) = Crypto.ServerSessionKeys(ephPk, ephSk, clientPub);
        var sessionCrypto = new SessionCrypto(dataRx, dataTx, useAesGcm);

                                                                                                        
        Span<byte> replyAad = stackalloc byte[21];
        replyAad[0] = OpenReply2;
        Magic.CopyTo(replyAad[1..]);
        replyAad[17] = 0;                     
        replyAad[18] = 21;            
        BinaryPrimitives.WriteUInt16BigEndian(replyAad.Slice(19, 2), 58);

        Span<byte> replyPt = stackalloc byte[58 + 28];
        replyPt.Clear();
        ephPk.CopyTo(replyPt[..32]);
        BinaryPrimitives.WriteUInt64BigEndian(replyPt.Slice(32, 8), clientTime);
        BinaryPrimitives.WriteUInt64BigEndian(replyPt.Slice(40, 8), serverGuid);
        BinaryPrimitives.WriteUInt16BigEndian(replyPt.Slice(48, 2), mtu);
        replyPt[50] = encMode;
        WriteSystemAddress(replyPt.Slice(51, 7), clientEndPoint);

        var replyPacket = Crypto.HandshakeEncrypt(hsTx, replyAad, replyPt, counter: 0);
        return new HandshakeResult(replyPacket, sessionCrypto, clientGuid, clientTime, mtu, encMode);
    }

    public static void WriteSystemAddress(Span<byte> dst, IPEndPoint ep)
    {
        dst[0] = 4;        
        var ip = ep.Address.MapToIPv4().GetAddressBytes();
        dst[1] = (byte)~ip[0];
        dst[2] = (byte)~ip[1];
        dst[3] = (byte)~ip[2];
        dst[4] = (byte)~ip[3];
        BinaryPrimitives.WriteUInt16BigEndian(dst.Slice(5, 2), (ushort)ep.Port);
    }
}
