using System.Buffers.Binary;
using System.Numerics;
using RyzonRCC.World;

namespace RyzonRCC.Protocol;

             
                                                                                            
              
public sealed class PhysicsAssemblyState
{
    public uint RootPartId { get; set; }
    public Vector3 Position { get; set; }
    public Quaternion Rotation { get; set; } = Quaternion.Identity;
    public Vector3 LinearVelocity { get; set; }
    public Vector3 AngularVelocity { get; set; }
                                                                                                                               
    public byte StateByte { get; set; } = 0x28;
                                                                                                     
    public byte[]? HistoryBytes { get; set; }
}

             
                                                          
              
public sealed class PhysicsPacket
{
    public ulong TimestampMs { get; set; }
    public ulong Sequence { get; set; }
    public List<PhysicsAssemblyState> Assemblies { get; } = new();
}

             
                                                
              
public readonly record struct PhysicsTouchPair(uint PartAId, uint PartBId, byte Flags);

             
                                                       
                                                                      
                                                                                                                      
                               
                                                                                                               
              
public static class PhysicsCodec
{
    public const byte IdTimestamp = 0x1b;
    public const byte IdPhysics = 0x85;
    public const byte IdPhysicsTouches = 0x86;

    const float InvSqrt2 = 0.7071067811865475f;
    const float QuatScale = 16383.0f / InvSqrt2;
    const float QuatInvScale = InvSqrt2 / 16383.0f;

                                                                                           
                                                                                                              
    static readonly byte[] OrientTable =
    [
        0, 1, 2, 4, 5, 6, 8, 9, 11, 12, 13, 15, 16, 19, 20, 22, 23, 24, 26, 27, 29, 30, 31, 33, 34
    ];

    static readonly Vector3[] NormalAxes =
    [
        new(1, 0, 0),                  
        new(0, 1, 0),                
        new(0, 0, 1),                 
        new(-1, 0, 0),                
        new(0, -1, 0),                  
        new(0, 0, -1),                 
    ];

    static readonly Quaternion[] OrientQuats = BuildOrientQuats();
    static readonly byte[] SixZeros = new byte[6];

    static Quaternion[] BuildOrientQuats()
    {
        var arr = new Quaternion[OrientTable.Length];
        arr[0] = Quaternion.Identity;
        for (int i = 1; i < OrientTable.Length; i++)
        {
            int code = OrientTable[i];
            var c0 = NormalAxes[code / 6];
            var c1 = NormalAxes[code % 6];
            var c2 = Vector3.Cross(c0, c1);
            arr[i] = MatrixToQuaternion(
                c0.X, c1.X, c2.X,
                c0.Y, c1.Y, c2.Y,
                c0.Z, c1.Z, c2.Z);
        }
        return arr;
    }

                 
                                                                                
                                                                              
                  
    public static PhysicsPacket? DecodePhysicsPacket(ReadOnlySpan<byte> msg, bool isServerToClient = false)
    {
        if (msg.Length < 19 || msg[0] != IdTimestamp || msg[17] != IdPhysics)
            return null;

        var pkt = new PhysicsPacket
        {
            TimestampMs = BinaryPrimitives.ReadUInt64LittleEndian(msg.Slice(1, 8)),
            Sequence = BinaryPrimitives.ReadUInt64LittleEndian(msg.Slice(9, 8)),
        };

        int pos = 18;
        while (pos < msg.Length)
        {
            byte scope = msg[pos++];
            if (scope == 0)
                break;                       

            if (pos + 8 > msg.Length)
                return null;

            uint rootId = BinaryPrimitives.ReadUInt32LittleEndian(msg.Slice(pos, 4));
            pos += 4;

            byte flags0 = msg[pos++];                                       
            byte flags1 = msg[pos++];                                   
            byte stateByte = msg[pos++];
            byte histLen = msg[pos++];
            if (pos + histLen > msg.Length)
                return null;

            byte[]? hist = histLen > 0 ? msg.Slice(pos, histLen).ToArray() : null;
            pos += histLen;

            if (isServerToClient)
            {
                if (pos + 5 > msg.Length)
                    return null;
                pos += 5;                            
            }

            if (!TryReadRepPV(msg, ref pos, out var p, out var rot, out var lv, out var av))
                return null;

                                                         
            if (pos >= msg.Length)
                return null;
            byte trailingCount = msg[pos++];

            if (IsFinite(p) && IsFinite(rot) && IsFinite(lv) && IsFinite(av))
            {
                pkt.Assemblies.Add(new PhysicsAssemblyState
                {
                    RootPartId = rootId,
                    Position = p,
                    Rotation = Quaternion.Normalize(rot),
                    LinearVelocity = lv,
                    AngularVelocity = av,
                    StateByte = stateByte,
                    HistoryBytes = hist,
                });
            }

                                                                                                       
                                                                                         
            if (trailingCount != 0 || flags0 != 0 || flags1 != 1)
                break;
        }

        return pkt;
    }

                 
                                                                                                            
                  
    public static byte[] EncodeServerPhysicsPacket(ulong timestampMs, ulong sequence, IReadOnlyList<PhysicsAssemblyState> assemblies)
    {
        var w = new NetWriter(24 + assemblies.Count * 48);
        w.WriteU8(IdTimestamp);
        w.WriteU64LE(timestampMs);
        w.WriteU64LE(sequence);
        w.WriteU8(IdPhysics);

        for (int i = 0; i < assemblies.Count; i++)
        {
            var a = assemblies[i];
            if (a.RootPartId == 0) continue;

            w.WriteRef(a.RootPartId);
            w.WriteU8(0x00);          
            w.WriteU8(0x01);          
            w.WriteU8(a.StateByte);
            var hist = a.HistoryBytes ?? SixZeros;
            w.WriteU8((byte)hist.Length);
            if (hist.Length > 0) w.WriteBytes(hist);

                                                                                                  
            w.WriteU8(0x01);
            w.WriteU32LE(0);

            WriteRepPV(w, a.Position, a.Rotation, a.LinearVelocity, a.AngularVelocity);

            w.WriteU8(0x00);                                   
        }

        w.WriteU8(0x00);                       
        return w.ToArray();
    }

                 
                                                                                              
                  
    public static List<PhysicsTouchPair> DecodeTouchesPacket(ReadOnlySpan<byte> msg)
    {
        var result = new List<PhysicsTouchPair>();
        if (msg.Length < 2 || msg[0] != IdPhysicsTouches)
            return result;

        int pos = 1;
        while (pos < msg.Length)
        {
            byte scopeA = msg[pos++];
            if (scopeA == 0) break;
            if (pos + 4 > msg.Length) break;
            uint idA = BinaryPrimitives.ReadUInt32LittleEndian(msg.Slice(pos, 4));
            pos += 4;

            if (pos >= msg.Length) break;
            byte scopeB = msg[pos++];
            if (scopeB == 0) break;
            if (pos + 5 > msg.Length) break;
            uint idB = BinaryPrimitives.ReadUInt32LittleEndian(msg.Slice(pos, 4));
            pos += 4;

            byte flags = msg[pos++];
            result.Add(new PhysicsTouchPair(idA, idB, flags));
        }

        return result;
    }

                 
                                                   
                  
    public static byte[] EncodeTouchesPacket(IReadOnlyList<PhysicsTouchPair> pairs)
    {
        var w = new NetWriter(2 + pairs.Count * 11);
        w.WriteU8(IdPhysicsTouches);
        foreach (var pair in pairs)
        {
            if (pair.PartAId == 0 || pair.PartBId == 0) continue;
            w.WriteRef(pair.PartAId);
            w.WriteRef(pair.PartBId);
            w.WriteU8(pair.Flags);
        }
        w.WriteU8(0x00);
        return w.ToArray();
    }

                 
                                                                                  
                  
    public static byte[]? BuildNetworkOwnerPacket(NetSchema schema, string className, uint partId, byte ownerPeerId)
    {
        if (partId == 0) return null;
        if (!schema.TryGet(className, out var cls) && !schema.TryGet("Part", out cls))
            return null;
        if (!cls.PropByName.TryGetValue("NetworkOwnerV3", out var prop))
            return null;

        var w = new NetWriter(16);
        w.WriteU8(0x83);
        w.WriteU8(0x03);
        w.WriteRef(partId);
        w.WriteU16LE(prop.GlobalIndex);
        w.WriteU8(ownerPeerId);
        w.WriteU8(0x00);
        return w.ToArray();
    }

                 
                                                                                                              
                  
    public static byte[]? BuildCFramePropertyPacket(NetSchema schema, string className, uint partId, CFrameVal cf)
    {
        if (partId == 0) return null;
        if (!schema.TryGet(className, out var cls) && !schema.TryGet("Part", out cls))
            return null;
        if (!cls.PropByName.TryGetValue("CFrame", out var prop))
            return null;

        var w = new NetWriter(32);
        w.WriteU8(0x83);
        w.WriteU8(0x03);
        w.WriteRef(partId);
        w.WriteU16LE(prop.GlobalIndex);
        w.WriteCFrame(cf.X, cf.Y, cf.Z, cf.R00, cf.R01, cf.R02, cf.R10, cf.R11, cf.R12, cf.R20, cf.R21, cf.R22);
        w.WriteU8(0x00);
        return w.ToArray();
    }

    public static bool TryReadRepPV(
        ReadOnlySpan<byte> buf,
        ref int pos,
        out Vector3 position,
        out Quaternion rotation,
        out Vector3 linearVelocity,
        out Vector3 angularVelocity)
    {
        position = Vector3.Zero;
        rotation = Quaternion.Identity;
        linearVelocity = Vector3.Zero;
        angularVelocity = Vector3.Zero;

        if (pos >= buf.Length) return false;
        byte flags = buf[pos++];

        if ((flags & 0x80) == 0)
        {
            if (!TryReadCompressedTranslation(buf, ref pos, out position))
                return false;
        }

        int orient = flags & 0x1F;
        if (orient == 0)
        {
            if (!TryReadQuat6(buf, ref pos, out rotation))
                return false;
        }
        else if (orient < OrientQuats.Length)
        {
            rotation = OrientQuats[orient];
        }
        else if (orient == 0x1F)
        {
                                                               
            if (pos + 36 > buf.Length) return false;
            float r00 = BinaryPrimitives.ReadSingleLittleEndian(buf.Slice(pos, 4)); pos += 4;
            float r01 = BinaryPrimitives.ReadSingleLittleEndian(buf.Slice(pos, 4)); pos += 4;
            float r02 = BinaryPrimitives.ReadSingleLittleEndian(buf.Slice(pos, 4)); pos += 4;
            float r10 = BinaryPrimitives.ReadSingleLittleEndian(buf.Slice(pos, 4)); pos += 4;
            float r11 = BinaryPrimitives.ReadSingleLittleEndian(buf.Slice(pos, 4)); pos += 4;
            float r12 = BinaryPrimitives.ReadSingleLittleEndian(buf.Slice(pos, 4)); pos += 4;
            float r20 = BinaryPrimitives.ReadSingleLittleEndian(buf.Slice(pos, 4)); pos += 4;
            float r21 = BinaryPrimitives.ReadSingleLittleEndian(buf.Slice(pos, 4)); pos += 4;
            float r22 = BinaryPrimitives.ReadSingleLittleEndian(buf.Slice(pos, 4)); pos += 4;
            rotation = MatrixToQuaternion(r00, r01, r02, r10, r11, r12, r20, r21, r22);
        }
        else
        {
            rotation = Quaternion.Identity;
        }

        if ((flags & 0x40) == 0)
        {
            if (!TryReadCompressedVelocity(buf, ref pos, out linearVelocity))
                return false;
        }

        if ((flags & 0x20) == 0)
        {
            if (!TryReadCompressedVelocity(buf, ref pos, out angularVelocity))
                return false;
        }

        return true;
    }

    public static void WriteRepPV(
        NetWriter w,
        Vector3 position,
        Quaternion rotation,
        Vector3 linearVelocity,
        Vector3 angularVelocity)
    {
        bool zeroPos = position.LengthSquared() < 1e-10f;
        bool zeroLin = linearVelocity.LengthSquared() < 1e-8f;
        bool zeroAng = angularVelocity.LengthSquared() < 1e-8f;

        QuaternionToMatrix(rotation,
            out float r00, out float r01, out float r02,
            out float r10, out float r11, out float r12,
            out float r20, out float r21, out float r22);

        int orient = MatchAxisOrientIndex(r00, r01, r02, r10, r11, r12, r20, r21, r22);
        byte flags = (byte)((zeroPos ? 0x80 : 0) | (zeroLin ? 0x40 : 0) | (zeroAng ? 0x20 : 0) | (orient & 0x1F));
        w.WriteU8(flags);

        if (!zeroPos)
            WriteCompressedTranslation(w, position);

        if (orient == 0)
            WriteQuat6(w, rotation);

        if (!zeroLin)
            WriteCompressedVelocity(w, linearVelocity);

        if (!zeroAng)
            WriteCompressedVelocity(w, angularVelocity);
    }

    public static bool TryReadCompressedTranslation(ReadOnlySpan<byte> buf, ref int pos, out Vector3 v)
    {
        v = Vector3.Zero;
        if (pos >= buf.Length) return false;
        byte hdr = buf[pos++];
        int exp = hdr >> 3;
        int sx = (hdr >> 2) & 1;
        int sy = (hdr >> 1) & 1;
        int sz = hdr & 1;
        float scale = MathF.ScaleB(1f, exp);

        if (exp <= 4)
        {
            if (pos + 4 > buf.Length) return false;
            uint w = BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(pos, 4));
            pos += 4;
            int ix = SignExtend((int)((w >> 20) | ((uint)sx << 10)), 11);
            int iy = SignExtend((int)(((w >> 10) & 0x3FFu) | ((uint)sy << 10)), 11);
            int iz = SignExtend((int)((w & 0x3FFu) | ((uint)sz << 10)), 11);
            v = new Vector3(ix / 1023f * scale, iy / 1023f * scale, iz / 1023f * scale);
            return true;
        }
        if (exp <= 10)
        {
            if (pos + 6 > buf.Length) return false;
            ushort ux = BinaryPrimitives.ReadUInt16LittleEndian(buf.Slice(pos, 2)); pos += 2;
            ushort uy = BinaryPrimitives.ReadUInt16LittleEndian(buf.Slice(pos, 2)); pos += 2;
            ushort uz = BinaryPrimitives.ReadUInt16LittleEndian(buf.Slice(pos, 2)); pos += 2;
            int ix = SignExtend(ux | (sx << 16), 17);
            int iy = SignExtend(uy | (sy << 16), 17);
            int iz = SignExtend(uz | (sz << 16), 17);
            v = new Vector3(ix / 65535f * scale, iy / 65535f * scale, iz / 65535f * scale);
            return true;
        }
        else
        {
            if (pos + 8 > buf.Length) return false;
            uint w0 = BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(pos, 4)); pos += 4;
            uint w1 = BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(pos, 4)); pos += 4;
            int ix = SignExtend((int)((w0 >> 11) | ((uint)sx << 21)), 22);
            int iy = SignExtend((int)((w1 >> 21) | ((uint)sy << 21)), 22) | (int)((w0 & 0x7FFu) << 10);
            int iz = SignExtend((int)((w1 & 0x1FFFFFu) | ((uint)sz << 21)), 22);
            v = new Vector3(ix / 2097151f * scale, iy / 2097151f * scale, iz / 2097151f * scale);
            return true;
        }
    }

    public static void WriteCompressedTranslation(NetWriter w, Vector3 v)
    {
        float maxAbs = MathF.Max(MathF.Abs(v.X), MathF.Max(MathF.Abs(v.Y), MathF.Abs(v.Z)));
        int exp = maxAbs <= 1f ? 0 : Math.Clamp((int)MathF.Ceiling(MathF.Log2(maxAbs)), 0, 31);
        float scale = MathF.ScaleB(1f, exp);

        if (exp <= 4)
        {
            int ix = Math.Clamp((int)MathF.Round(v.X / scale * 1023f), -1023, 1023);
            int iy = Math.Clamp((int)MathF.Round(v.Y / scale * 1023f), -1023, 1023);
            int iz = Math.Clamp((int)MathF.Round(v.Z / scale * 1023f), -1023, 1023);
            byte hdr = (byte)((exp << 3) | (((ix >> 10) & 1) << 2) | (((iy >> 10) & 1) << 1) | ((iz >> 10) & 1));
            uint packed = ((uint)(ix & 0x3FF) << 20) | ((uint)(iy & 0x3FF) << 10) | (uint)(iz & 0x3FF);
            w.WriteU8(hdr);
            w.WriteU32LE(packed);
        }
        else if (exp <= 10)
        {
            int ix = Math.Clamp((int)MathF.Round(v.X / scale * 65535f), -65535, 65535);
            int iy = Math.Clamp((int)MathF.Round(v.Y / scale * 65535f), -65535, 65535);
            int iz = Math.Clamp((int)MathF.Round(v.Z / scale * 65535f), -65535, 65535);
            byte hdr = (byte)((exp << 3) | (((ix >> 16) & 1) << 2) | (((iy >> 16) & 1) << 1) | ((iz >> 16) & 1));
            w.WriteU8(hdr);
            w.WriteU16LE((ushort)(ix & 0xFFFF));
            w.WriteU16LE((ushort)(iy & 0xFFFF));
            w.WriteU16LE((ushort)(iz & 0xFFFF));
        }
        else
        {
            int ix = Math.Clamp((int)MathF.Round(v.X / scale * 2097151f), -2097151, 2097151);
            int iy = Math.Clamp((int)MathF.Round(v.Y / scale * 2097151f), -2097151, 2097151);
            int iz = Math.Clamp((int)MathF.Round(v.Z / scale * 2097151f), -2097151, 2097151);
            byte hdr = (byte)((exp << 3) | (((ix >> 21) & 1) << 2) | (((iy >> 21) & 1) << 1) | ((iz >> 21) & 1));
            uint w0 = ((uint)(ix & 0x1FFFFF) << 11) | (uint)((iy >> 10) & 0x7FF);
            uint w1 = ((uint)(iy & 0x3FF) << 21) | (uint)(iz & 0x1FFFFF);
            w.WriteU8(hdr);
            w.WriteU32LE(w0);
            w.WriteU32LE(w1);
        }
    }

    public static bool TryReadCompressedVelocity(ReadOnlySpan<byte> buf, ref int pos, out Vector3 v)
    {
        v = Vector3.Zero;
        if (pos >= buf.Length) return false;
        byte hdr = buf[pos++];
        if (hdr == 0) return true;

        if (pos + 4 > buf.Length) return false;
        uint w = BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(pos, 4));
        pos += 4;

        int exp = (hdr >> 4) - 1;
        float scale = MathF.ScaleB(1f, exp);

        int ix = (int)w >> 20;
        int iy = (int)(w << 12) >> 20;
        int iz = ((int)(w << 24) | ((hdr & 0xF) << 20)) >> 20;

        v = new Vector3(ix / 2047f * scale, iy / 2047f * scale, iz / 2047f * scale);
        return true;
    }

    public static void WriteCompressedVelocity(NetWriter w, Vector3 v)
    {
        float maxAbs = MathF.Max(MathF.Abs(v.X), MathF.Max(MathF.Abs(v.Y), MathF.Abs(v.Z)));
        if (maxAbs < 1e-4f)
        {
            w.WriteU8(0);
            return;
        }

        int nibble = maxAbs <= 1f ? 1 : Math.Clamp((int)MathF.Ceiling(MathF.Log2(maxAbs)) + 1, 1, 15);
        float scale = MathF.ScaleB(1f, nibble - 1);

        int ix = Math.Clamp((int)MathF.Round(v.X / scale * 2047f), -2047, 2047);
        int iy = Math.Clamp((int)MathF.Round(v.Y / scale * 2047f), -2047, 2047);
        int iz = Math.Clamp((int)MathF.Round(v.Z / scale * 2047f), -2047, 2047);

        byte hdr = (byte)((nibble << 4) | (iz & 0xF));
        uint packed = ((uint)(ix & 0xFFF) << 20) | ((uint)(iy & 0xFFF) << 8) | (uint)((iz >> 4) & 0xFF);
        w.WriteU8(hdr);
        w.WriteU32LE(packed);
    }

    static bool TryReadQuat6(ReadOnlySpan<byte> buf, ref int pos, out Quaternion q)
    {
        q = Quaternion.Identity;
        if (pos + 6 > buf.Length) return false;
        ushort s0 = BinaryPrimitives.ReadUInt16LittleEndian(buf.Slice(pos, 2)); pos += 2;
        uint w = BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(pos, 4)); pos += 4;

        int maxIdx = (int)((w >> 30) & 3);
        int s1 = (int)((w >> 15) & 0x7FFF);
        int s2 = (int)(w & 0x7FFF);

        float v0 = SignExtend(s0 & 0x7FFF, 15) * QuatInvScale;
        float v1 = SignExtend(s1, 15) * QuatInvScale;
        float v2 = SignExtend(s2, 15) * QuatInvScale;
        float missing = MathF.Sqrt(MathF.Max(0f, 1f - (v0 * v0 + v1 * v1 + v2 * v2)));

        Span<float> c = stackalloc float[4];
        int i0 = maxIdx == 0 ? 1 : 0;
        int i1 = maxIdx <= 1 ? 2 : 1;
        int i2 = maxIdx <= 2 ? 3 : 2;
        c[i0] = v0;
        c[i1] = v1;
        c[i2] = v2;
        c[maxIdx] = missing;

        q = new Quaternion(c[0], c[1], c[2], c[3]);
        return true;
    }

    static void WriteQuat6(NetWriter w, Quaternion q)
    {
        q = Quaternion.Normalize(q);
        Span<float> c = stackalloc float[4] { q.X, q.Y, q.Z, q.W };

        int maxIdx = 0;
        float maxAbs = MathF.Abs(c[0]);
        for (int i = 1; i < 4; i++)
        {
            float a = MathF.Abs(c[i]);
            if (a > maxAbs) { maxAbs = a; maxIdx = i; }
        }
        if (c[maxIdx] < 0f)
        {
            for (int i = 0; i < 4; i++) c[i] = -c[i];
        }

        int i0 = maxIdx == 0 ? 1 : 0;
        int i1 = maxIdx <= 1 ? 2 : 1;
        int i2 = maxIdx <= 2 ? 3 : 2;

        int s0 = Math.Clamp((int)MathF.Round(c[i0] * QuatScale), -16383, 16383) & 0x7FFF;
        int s1 = Math.Clamp((int)MathF.Round(c[i1] * QuatScale), -16383, 16383) & 0x7FFF;
        int s2 = Math.Clamp((int)MathF.Round(c[i2] * QuatScale), -16383, 16383) & 0x7FFF;

        w.WriteU16LE((ushort)s0);
        w.WriteU32LE(((uint)maxIdx << 30) | ((uint)s1 << 15) | (uint)s2);
    }

    static int MatchAxisOrientIndex(
        float r00, float r01, float r02,
        float r10, float r11, float r12,
        float r20, float r21, float r22)
    {
        int c0 = MatchAxis(r00, r10, r20);
        int c1 = MatchAxis(r01, r11, r21);
        if (c0 < 0 || c1 < 0 || (c0 % 3) == (c1 % 3)) return 0;

        byte code = (byte)(c0 * 6 + c1);
        for (int i = 1; i < OrientTable.Length; i++)
        {
            if (OrientTable[i] == code) return i;
        }
        return 0;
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

    public static CFrameVal ToCFrame(Vector3 pos, Quaternion rot)
    {
        QuaternionToMatrix(rot,
            out float r00, out float r01, out float r02,
            out float r10, out float r11, out float r12,
            out float r20, out float r21, out float r22);
        return new CFrameVal(pos.X, pos.Y, pos.Z, r00, r01, r02, r10, r11, r12, r20, r21, r22);
    }

    public static (Vector3 Pos, Quaternion Rot) FromCFrame(CFrameVal cf)
    {
        var pos = new Vector3(cf.X, cf.Y, cf.Z);
        var rot = MatrixToQuaternion(cf.R00, cf.R01, cf.R02, cf.R10, cf.R11, cf.R12, cf.R20, cf.R21, cf.R22);
        return (pos, rot);
    }

    public static Quaternion MatrixToQuaternion(
        float m00, float m01, float m02,
        float m10, float m11, float m12,
        float m20, float m21, float m22)
    {
        float x, y, z, w;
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
        return new Quaternion(x * invLen, y * invLen, z * invLen, w * invLen);
    }

    public static void QuaternionToMatrix(Quaternion q,
        out float r00, out float r01, out float r02,
        out float r10, out float r11, out float r12,
        out float r20, out float r21, out float r22)
    {
        q = Quaternion.Normalize(q);
        float xx = q.X * q.X, yy = q.Y * q.Y, zz = q.Z * q.Z;
        float xy = q.X * q.Y, xz = q.X * q.Z, yz = q.Y * q.Z;
        float wx = q.W * q.X, wy = q.W * q.Y, wz = q.W * q.Z;

        r00 = 1f - 2f * (yy + zz); r01 = 2f * (xy - wz);      r02 = 2f * (xz + wy);
        r10 = 2f * (xy + wz);      r11 = 1f - 2f * (xx + zz); r12 = 2f * (yz - wx);
        r20 = 2f * (xz - wy);      r21 = 2f * (yz + wx);      r22 = 1f - 2f * (xx + yy);
    }

    static int SignExtend(int value, int bits)
    {
        int shift = 32 - bits;
        return (value << shift) >> shift;
    }

    static bool IsFinite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
    static bool IsFinite(Quaternion q) => float.IsFinite(q.X) && float.IsFinite(q.Y) && float.IsFinite(q.Z) && float.IsFinite(q.W);
}
