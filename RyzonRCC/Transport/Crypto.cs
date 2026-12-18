using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;

namespace RyzonRCC.Transport;

             
                                                                                              
                                                                                                                      
              
public static class Crypto
{
                                                                                                                          
    public static readonly byte[] LocalPk0 = Convert.FromHexString("cbb18f911d92b55cd18b8d70689de62608a0fa4017c859b247d467e213882e61");
    public static readonly byte[] LocalSk0 = Convert.FromHexString("e3446c5205a51db9031f36a2598d905a35b730dd5cfc484c86131281a8467143");
    public static readonly byte[] LocalPk1 = Convert.FromHexString("d371cb6e107ccfc3aae7eee47b4b6d8b665c59436e2f83417bfabe29a1c6463d");
    public static readonly byte[] LocalSk1 = Convert.FromHexString("3cdbcc1431b62dce8ce6f3db77d74fe5f75e49ba176de217f71e31312a2c454e");

    static readonly BigInteger P = (BigInteger.One << 255) - 19;
    static readonly BigInteger A24 = 121665;
    static readonly byte[] BasePoint = BuildBasePoint();

    static byte[] BuildBasePoint()
    {
        var b = new byte[32];
        b[0] = 9;
        return b;
    }

    static BigInteger ModP(BigInteger x)
    {
        var r = x % P;
        return r.Sign < 0 ? r + P : r;
    }

    public static byte[] X25519(ReadOnlySpan<byte> scalar, ReadOnlySpan<byte> u)
    {
        Span<byte> k = stackalloc byte[32];
        scalar.CopyTo(k);
        k[0] &= 248;
        k[31] &= 127;
        k[31] |= 64;

        Span<byte> uBuf = stackalloc byte[32];
        u.CopyTo(uBuf);
        uBuf[31] &= 127;

        var x1 = new BigInteger(uBuf, isUnsigned: true, isBigEndian: false);
        var x2 = BigInteger.One;
        var z2 = BigInteger.Zero;
        var x3 = x1;
        var z3 = BigInteger.One;
        int swap = 0;

        for (int t = 254; t >= 0; t--)
        {
            int kt = (k[t >> 3] >> (t & 7)) & 1;
            swap ^= kt;
            if (swap != 0) { (x2, x3) = (x3, x2); (z2, z3) = (z3, z2); }
            swap = kt;

            var a = ModP(x2 + z2);
            var b = ModP(x2 - z2);
            var aa = ModP(a * a);
            var bb = ModP(b * b);
            var e = ModP(aa - bb);
            var c = ModP(x3 + z3);
            var d = ModP(x3 - z3);
            var da = ModP(d * a);
            var cb = ModP(c * b);
            var dac = ModP(da + cb);
            var das = ModP(da - cb);
            x3 = ModP(dac * dac);
            z3 = ModP(x1 * ModP(das * das));
            x2 = ModP(aa * bb);
            z2 = ModP(e * ModP(aa + A24 * e));
        }

        if (swap != 0) { (x2, x3) = (x3, x2); (z2, z3) = (z3, z2); }
        var res = ModP(x2 * BigInteger.ModPow(z2, P - 2, P));
        var outBytes = new byte[32];
        res.TryWriteBytes(outBytes, out _, isUnsigned: true, isBigEndian: false);
        return outBytes;
    }

    public static byte[] X25519Public(ReadOnlySpan<byte> scalar) => X25519(scalar, BasePoint);

    public static (byte[] Sk, byte[] Pk) GenerateKeyPair()
    {
        var sk = RandomNumberGenerator.GetBytes(32);
        return (sk, X25519Public(sk));
    }

                                                     
    static readonly ulong[] Blake2bIV =
    [
        0x6a09e667f3bcc908UL, 0xbb67ae8584caa73bUL, 0x3c6ef372fe94f82bUL, 0xa54ff53a5f1d36f1UL,
        0x510e527fade682d1UL, 0x9b05688c2b3e6c1fUL, 0x1f83d9abfb41bd6bUL, 0x5be0cd19137e2179UL
    ];

    static readonly byte[,] Sigma =
    {
        { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15 },
        { 14, 10, 4, 8, 9, 15, 13, 6, 1, 12, 0, 2, 11, 7, 5, 3 },
        { 11, 8, 12, 0, 5, 2, 15, 13, 10, 14, 3, 6, 7, 1, 9, 4 },
        { 7, 9, 3, 1, 13, 12, 11, 14, 2, 6, 5, 10, 4, 0, 15, 8 },
        { 9, 0, 5, 7, 2, 4, 10, 15, 14, 1, 11, 12, 6, 8, 3, 13 },
        { 2, 12, 6, 10, 0, 11, 8, 3, 4, 13, 7, 5, 15, 14, 1, 9 },
        { 12, 5, 1, 15, 14, 13, 4, 10, 0, 7, 6, 3, 9, 2, 8, 11 },
        { 13, 11, 7, 14, 12, 1, 3, 9, 5, 0, 15, 4, 8, 6, 2, 10 },
        { 6, 15, 14, 9, 11, 3, 0, 8, 12, 2, 13, 7, 1, 4, 10, 5 },
        { 10, 2, 8, 4, 7, 6, 1, 5, 15, 11, 9, 14, 3, 12, 13, 0 },
        { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15 },
        { 14, 10, 4, 8, 9, 15, 13, 6, 1, 12, 0, 2, 11, 7, 5, 3 }
    };

    public static byte[] Blake2b512(ReadOnlySpan<byte> data) => Blake2b(data, 64);

    public static byte[] Blake2b(ReadOnlySpan<byte> data, int outLen)
    {
        Span<ulong> h = stackalloc ulong[8];
        Blake2bIV.CopyTo(h);
        h[0] ^= 0x01010000UL ^ (ulong)outLen;                                              

        Span<byte> block = stackalloc byte[128];
        ulong t = 0;
        int offset = 0;
        while (data.Length - offset > 128)
        {
            t += 128;
            Compress(h, data.Slice(offset, 128), t, last: false);
            offset += 128;
        }
        int rem = data.Length - offset;
        block.Clear();
        data.Slice(offset, rem).CopyTo(block);
        t += (ulong)rem;
        Compress(h, block, t, last: true);

        var full = new byte[64];
        for (int i = 0; i < 8; i++) BinaryPrimitives.WriteUInt64LittleEndian(full.AsSpan(i * 8, 8), h[i]);
        return outLen == 64 ? full : full[..outLen];
    }

    static void Compress(Span<ulong> h, ReadOnlySpan<byte> block, ulong t, bool last)
    {
        Span<ulong> v = stackalloc ulong[16];
        Span<ulong> m = stackalloc ulong[16];
        for (int i = 0; i < 8; i++) { v[i] = h[i]; v[i + 8] = Blake2bIV[i]; }
        v[12] ^= t;
        if (last) v[14] = ~v[14];
        for (int i = 0; i < 16; i++) m[i] = BinaryPrimitives.ReadUInt64LittleEndian(block.Slice(i * 8, 8));

        for (int r = 0; r < 12; r++)
        {
            G(v, 0, 4, 8, 12, m[Sigma[r, 0]], m[Sigma[r, 1]]);
            G(v, 1, 5, 9, 13, m[Sigma[r, 2]], m[Sigma[r, 3]]);
            G(v, 2, 6, 10, 14, m[Sigma[r, 4]], m[Sigma[r, 5]]);
            G(v, 3, 7, 11, 15, m[Sigma[r, 6]], m[Sigma[r, 7]]);
            G(v, 0, 5, 10, 15, m[Sigma[r, 8]], m[Sigma[r, 9]]);
            G(v, 1, 6, 11, 12, m[Sigma[r, 10]], m[Sigma[r, 11]]);
            G(v, 2, 7, 8, 13, m[Sigma[r, 12]], m[Sigma[r, 13]]);
            G(v, 3, 4, 9, 14, m[Sigma[r, 14]], m[Sigma[r, 15]]);
        }
        for (int i = 0; i < 8; i++) h[i] ^= v[i] ^ v[i + 8];
    }

    static void G(Span<ulong> v, int a, int b, int c, int d, ulong x, ulong y)
    {
        v[a] += v[b] + x; v[d] = BitOperations.RotateRight(v[d] ^ v[a], 32);
        v[c] += v[d];     v[b] = BitOperations.RotateRight(v[b] ^ v[c], 24);
        v[a] += v[b] + y; v[d] = BitOperations.RotateRight(v[d] ^ v[a], 16);
        v[c] += v[d];     v[b] = BitOperations.RotateRight(v[b] ^ v[c], 63);
    }

                                                                                                                                   
    public static (byte[] ServerRx, byte[] ServerTx) ServerSessionKeys(ReadOnlySpan<byte> serverPk, ReadOnlySpan<byte> serverSk, ReadOnlySpan<byte> clientPk)
    {
        var q = X25519(serverSk, clientPk);
        Span<byte> buf = stackalloc byte[96];
        q.CopyTo(buf);
        clientPk.CopyTo(buf[32..]);
        serverPk.CopyTo(buf[64..]);
        var h = Blake2b512(buf);
                                                                                 
        return (h[32..64], h[0..32]);
    }

                                                                                                                                   
    public static (byte[] ClientRx, byte[] ClientTx) ClientSessionKeys(ReadOnlySpan<byte> clientPk, ReadOnlySpan<byte> clientSk, ReadOnlySpan<byte> serverPk)
    {
        var q = X25519(clientSk, serverPk);
        Span<byte> buf = stackalloc byte[96];
        q.CopyTo(buf);
        clientPk.CopyTo(buf[32..]);
        serverPk.CopyTo(buf[64..]);
        var h = Blake2b512(buf);
                                                                                 
        return (h[0..32], h[32..64]);
    }

                                                                                                                   
    public static byte[]? HandshakeDecrypt(ReadOnlySpan<byte> key, ReadOnlySpan<byte> aad, ReadOnlySpan<byte> ct, ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> tag)
    {
        var pt = new byte[ct.Length];
        try
        {
            using var chacha = new ChaCha20Poly1305(key);
            chacha.Decrypt(nonce, ct, tag, pt, aad);
            return pt;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

                                                                                                          
    public static byte[] HandshakeEncrypt(ReadOnlySpan<byte> key, ReadOnlySpan<byte> aad, ReadOnlySpan<byte> plaintext, ulong counter)
    {
        var result = new byte[aad.Length + plaintext.Length + 28];
        aad.CopyTo(result);
        var ct = result.AsSpan(aad.Length, plaintext.Length);
        var nonce = result.AsSpan(aad.Length + plaintext.Length, 12);
        var tag = result.AsSpan(aad.Length + plaintext.Length + 12, 16);

                                                               
        "UniqueNumber"u8.CopyTo(nonce);
        ulong lo = BinaryPrimitives.ReadUInt64LittleEndian(nonce[..8]) + counter;
        BinaryPrimitives.WriteUInt64LittleEndian(nonce[..8], lo);

        using var chacha = new ChaCha20Poly1305(key);
        chacha.Encrypt(nonce, plaintext, ct, tag, aad);
        return result;
    }
}

                                                                                                                          
public sealed class SessionCrypto : IDisposable
{
    readonly bool _useAesGcm;
    readonly AesGcm? _rxAes, _txAes;
    readonly ChaCha20Poly1305? _rxCha, _txCha;
                                                                                                         
    ulong _txNonce = 0x754e657571696e55UL;
    ulong _rxNonce = 0x754e657571696e55UL;

    public SessionCrypto(byte[] serverRx, byte[] serverTx, bool useAesGcm)
    {
        _useAesGcm = useAesGcm;
        if (useAesGcm)
        {
            _rxAes = new AesGcm(serverRx, 16);
            _txAes = new AesGcm(serverTx, 16);
        }
        else
        {
            _rxCha = new ChaCha20Poly1305(serverRx);
            _txCha = new ChaCha20Poly1305(serverTx);
        }
    }

    public byte[] Encrypt(ReadOnlySpan<byte> plaintext)
    {
        var outBuf = new byte[plaintext.Length + 18];
        ulong n = _txNonce++;
        Span<byte> nonce = stackalloc byte[12];
        BinaryPrimitives.WriteUInt64LittleEndian(nonce[..8], n);
        "mbeR"u8.CopyTo(nonce[8..]);

        var ct = outBuf.AsSpan(0, plaintext.Length);
        var tag = outBuf.AsSpan(plaintext.Length + 2, 16);
        BinaryPrimitives.WriteUInt16LittleEndian(outBuf.AsSpan(plaintext.Length, 2), (ushort)n);

        if (_useAesGcm) _txAes!.Encrypt(nonce, plaintext, ct, tag);
        else _txCha!.Encrypt(nonce, plaintext, ct, tag);
        return outBuf;
    }

    public byte[]? Decrypt(ReadOnlySpan<byte> packet)
    {
        if (packet.Length < 18) return null;
        int ptLen = packet.Length - 18;
        ushort lo16 = BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(ptLen, 2));
        var ct = packet.Slice(0, ptLen);
        var tag = packet.Slice(ptLen + 2, 16);

                                                                                    
        ulong cur = _rxNonce;
        ulong cand = (cur & ~0xFFFFUL) | lo16;
        ulong nextCur = cand;
        if (cand >= cur)
        {
            if (cand - cur > 0x8000UL) { cand -= 0x10000UL; nextCur = cur; }
        }
        else
        {
            if (cur - cand <= 0x8000UL) { nextCur = cur; }
            else { cand += 0x10000UL; nextCur = cand; }
        }

        Span<byte> nonce = stackalloc byte[12];
        BinaryPrimitives.WriteUInt64LittleEndian(nonce[..8], cand);
        "mbeR"u8.CopyTo(nonce[8..]);

        var pt = new byte[ptLen];
        try
        {
            if (_useAesGcm) _rxAes!.Decrypt(nonce, ct, tag, pt);
            else _rxCha!.Decrypt(nonce, ct, tag, pt);
            _rxNonce = nextCur;
            return pt;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        _rxAes?.Dispose();
        _txAes?.Dispose();
        _rxCha?.Dispose();
        _txCha?.Dispose();
    }
}
