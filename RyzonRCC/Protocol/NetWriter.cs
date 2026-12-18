using System.Buffers.Binary;
using System.Text;
using ZstdSharp;

namespace RyzonRCC.Protocol;

             
                                                                                
              
public sealed class NetWriter
{
    readonly MemoryStream _ms;

    public NetWriter(int capacity = 256) => _ms = new MemoryStream(capacity);

    public int Length => (int)_ms.Length;
    public byte[] ToArray() => _ms.ToArray();

    public void WriteU8(byte v) => _ms.WriteByte(v);
    public void WriteBool(bool v) => _ms.WriteByte(v ? (byte)1 : (byte)0);

    public void WriteU16LE(ushort v)
    {
        Span<byte> b = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(b, v);
        _ms.Write(b);
    }

    public void WriteU32LE(uint v)
    {
        Span<byte> b = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(b, v);
        _ms.Write(b);
    }

    public void WriteU64LE(ulong v)
    {
        Span<byte> b = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(b, v);
        _ms.Write(b);
    }

    public void WriteF32LE(float v)
    {
        Span<byte> b = stackalloc byte[4];
        BinaryPrimitives.WriteSingleLittleEndian(b, v);
        _ms.Write(b);
    }

    public void WriteF64LE(double v)
    {
        Span<byte> b = stackalloc byte[8];
        BinaryPrimitives.WriteDoubleLittleEndian(b, v);
        _ms.Write(b);
    }

    public void WriteBytes(ReadOnlySpan<byte> bytes) => _ms.Write(bytes);

    public void WriteVarInt(ulong v)
    {
        while (v >= 0x80)
        {
            _ms.WriteByte((byte)((v & 0x7F) | 0x80));
            v >>= 7;
        }
        _ms.WriteByte((byte)v);
    }

    public void WriteZigZag32(int v) => WriteVarInt((uint)((v << 1) ^ (v >> 31)));
    public void WriteZigZag64(long v) => WriteVarInt((ulong)((v << 1) ^ (v >> 63)));

    public void WriteString(string s)
    {
        var bytes = Encoding.UTF8.GetBytes(s);
        WriteVarInt((ulong)bytes.Length);
        _ms.Write(bytes);
    }

                                                                                                                      
    public void WriteCachedName(string s)
    {
        var bytes = Encoding.UTF8.GetBytes(s);
        int len = Math.Min(bytes.Length, 127);
        _ms.WriteByte((byte)len);
        _ms.Write(bytes, 0, len);
    }

                                                                                                    
    public void WriteContentId(string uri) => WriteString(uri);

                                                                                                       
    public void WriteContent(string uri)
    {
        if (string.IsNullOrEmpty(uri))
        {
            WriteU8(0);
        }
        else
        {
            WriteU8(1);
            WriteString(uri);
        }
    }

                                                                                                                      
    public void WriteRef(uint id)
    {
        if (id == 0)
        {
            WriteU8(0);
        }
        else
        {
            WriteU8(1);
            WriteU32LE(id);
        }
    }

    public void WriteVector2(float x, float y) { WriteF32LE(x); WriteF32LE(y); }
    public void WriteVector3(float x, float y, float z) { WriteF32LE(x); WriteF32LE(y); WriteF32LE(z); }
                                                                                                         
                                                                                                 
    public void WriteUDim(float scale, int offset) { WriteF32LE(scale); WriteU32LE(unchecked((uint)offset)); }
    public void WriteUDim2(float xs, int xo, float ys, int yo) { WriteUDim(xs, xo); WriteUDim(ys, yo); }
    public void WriteNumberRange(float min, float max) { WriteF32LE(min); WriteF32LE(max); }
    public void WriteRect2D(float minX, float minY, float maxX, float maxY) { WriteF32LE(minX); WriteF32LE(minY); WriteF32LE(maxX); WriteF32LE(maxY); }
    public void WriteColor3(float r, float g, float b) { WriteF32LE(r); WriteF32LE(g); WriteF32LE(b); }
    public void WriteColor3uint8(byte r, byte g, byte b) { WriteU8(r); WriteU8(g); WriteU8(b); }

                                                                                                                                                        
    public void WriteCFrame(float x, float y, float z,
        float r00, float r01, float r02,
        float r10, float r11, float r12,
        float r20, float r21, float r22)
    {
        WriteF32LE(x);
        WriteF32LE(y);
        WriteF32LE(z);

                                                                                                              
        int c0 = MatchAxis(r00, r10, r20);
        int c1 = MatchAxis(r01, r11, r21);
        if (c0 >= 0 && c1 >= 0 && (c0 % 3) != (c1 % 3))
        {
                                                                  
            int orientId = c0 * 6 + c1 + 1;
            WriteU8((byte)orientId);
            return;
        }

                                                                                              
                                                               
        WriteU8(0);
        MatrixToQuaternion(r00, r01, r02, r10, r11, r12, r20, r21, r22, out float qx, out float qy, out float qz, out float qw);
        Span<float> q = stackalloc float[4] { qx, qy, qz, qw };

        int maxIdx = 0;
        float maxAbs = MathF.Abs(q[0]);
        for (int i = 1; i < 4; i++)
        {
            float a = MathF.Abs(q[i]);
            if (a > maxAbs) { maxAbs = a; maxIdx = i; }
        }
        if (q[maxIdx] < 0)
        {
            for (int i = 0; i < 4; i++) q[i] = -q[i];
        }

                                                                           
        int i0 = maxIdx == 0 ? 1 : 0;
        int i1 = maxIdx <= 1 ? 2 : 1;
        int i2 = maxIdx <= 2 ? 3 : 2;

        const float InvSqrt2 = 0.7071067811865475f;
        const float Scale = 16383.0f / InvSqrt2;
        int s0 = Math.Clamp((int)MathF.Round(q[i0] * Scale), -16383, 16383) & 0x7FFF;
        int s1 = Math.Clamp((int)MathF.Round(q[i1] * Scale), -16383, 16383) & 0x7FFF;
        int s2 = Math.Clamp((int)MathF.Round(q[i2] * Scale), -16383, 16383) & 0x7FFF;

        WriteU16LE((ushort)s0);
        WriteU32LE(((uint)maxIdx << 30) | ((uint)s1 << 15) | (uint)s2);
    }

    public void WriteIdentityCFrame(float x, float y, float z)
    {
        WriteF32LE(x);
        WriteF32LE(y);
        WriteF32LE(z);
        WriteU8(2);                                          
    }

    public void WriteZstdBlock(ReadOnlySpan<byte> uncompressed, int level = 3)
    {
        using var comp = new Compressor(level);
        var compressed = comp.Wrap(uncompressed);
        WriteU32LE((uint)compressed.Length);
        WriteU32LE((uint)uncompressed.Length);
        WriteBytes(compressed);
    }

    static int MatchAxis(float x, float y, float z)
    {
        const float eps = 1e-3f;
        if (MathF.Abs(x - 1) < eps && MathF.Abs(y) < eps && MathF.Abs(z) < eps) return 0;              
        if (MathF.Abs(x) < eps && MathF.Abs(y - 1) < eps && MathF.Abs(z) < eps) return 1;            
        if (MathF.Abs(x) < eps && MathF.Abs(y) < eps && MathF.Abs(z - 1) < eps) return 2;             
        if (MathF.Abs(x + 1) < eps && MathF.Abs(y) < eps && MathF.Abs(z) < eps) return 3;             
        if (MathF.Abs(x) < eps && MathF.Abs(y + 1) < eps && MathF.Abs(z) < eps) return 4;               
        if (MathF.Abs(x) < eps && MathF.Abs(y) < eps && MathF.Abs(z + 1) < eps) return 5;              
        return -1;
    }

    static void MatrixToQuaternion(
        float m00, float m01, float m02,
        float m10, float m11, float m12,
        float m20, float m21, float m22,
        out float x, out float y, out float z, out float w)
    {
        float tr = m00 + m11 + m22;
        if (tr > 0f)
        {
            float s = MathF.Sqrt(tr + 1f) * 2f;
            w = 0.25f * s;
            x = (m21 - m12) / s;
            y = (m02 - m20) / s;
            z = (m10 - m01) / s;
        }
        else if (m00 > m11 && m00 > m22)
        {
            float s = MathF.Sqrt(MathF.Max(1e-12f, 1f + m00 - m11 - m22)) * 2f;
            w = (m21 - m12) / s;
            x = 0.25f * s;
            y = (m01 + m10) / s;
            z = (m02 + m20) / s;
        }
        else if (m11 > m22)
        {
            float s = MathF.Sqrt(MathF.Max(1e-12f, 1f + m11 - m00 - m22)) * 2f;
            w = (m02 - m20) / s;
            x = (m01 + m10) / s;
            y = 0.25f * s;
            z = (m12 + m21) / s;
        }
        else
        {
            float s = MathF.Sqrt(MathF.Max(1e-12f, 1f + m22 - m00 - m11)) * 2f;
            w = (m10 - m01) / s;
            x = (m02 + m20) / s;
            y = (m12 + m21) / s;
            z = 0.25f * s;
        }
        float invLen = 1f / MathF.Sqrt(MathF.Max(1e-12f, x * x + y * y + z * z + w * w));
        x *= invLen; y *= invLen; z *= invLen; w *= invLen;
    }
}
