using System.Buffers.Binary;
using System.Text;

namespace RyzonRCC.Protocol;

             
                                                                                
              
public ref struct NetReader
{
    readonly ReadOnlySpan<byte> _buf;
    int _pos;

    public NetReader(ReadOnlySpan<byte> buf, int offset = 0)
    {
        _buf = buf;
        _pos = offset;
    }

    public int Pos => _pos;
    public int Remaining => _buf.Length - _pos;

    public byte ReadU8() => _buf[_pos++];
    public bool ReadBool() => _buf[_pos++] != 0;

    public ushort ReadU16LE()
    {
        var v = BinaryPrimitives.ReadUInt16LittleEndian(_buf.Slice(_pos, 2));
        _pos += 2;
        return v;
    }

    public uint ReadU32LE()
    {
        var v = BinaryPrimitives.ReadUInt32LittleEndian(_buf.Slice(_pos, 4));
        _pos += 4;
        return v;
    }

    public ulong ReadU64LE()
    {
        var v = BinaryPrimitives.ReadUInt64LittleEndian(_buf.Slice(_pos, 8));
        _pos += 8;
        return v;
    }

    public float ReadF32LE()
    {
        var v = BinaryPrimitives.ReadSingleLittleEndian(_buf.Slice(_pos, 4));
        _pos += 4;
        return v;
    }

    public double ReadF64LE()
    {
        var v = BinaryPrimitives.ReadDoubleLittleEndian(_buf.Slice(_pos, 8));
        _pos += 8;
        return v;
    }

    public ReadOnlySpan<byte> ReadBytes(int count)
    {
        var s = _buf.Slice(_pos, count);
        _pos += count;
        return s;
    }

    public ulong ReadVarInt()
    {
        ulong result = 0;
        int shift = 0;
        while (shift < 64)
        {
            byte b = _buf[_pos++];
            result |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0) break;
            shift += 7;
        }
        return result;
    }

    public int ReadZigZag32()
    {
        uint u = (uint)ReadVarInt();
        return (int)((u >> 1) ^ (uint)-(int)(u & 1));
    }

    public long ReadZigZag64()
    {
        ulong u = ReadVarInt();
        return (long)((u >> 1) ^ (ulong)-(long)(u & 1));
    }

                                                                                                                    
    public string ReadStringLatin1()
    {
        int len = (int)ReadVarInt();
        if (len == 0) return "";
        var s = Encoding.Latin1.GetString(_buf.Slice(_pos, len));
        _pos += len;
        return s;
    }

    public string ReadString()
    {
        int len = (int)ReadVarInt();
        if (len == 0) return "";
        var s = Encoding.UTF8.GetString(_buf.Slice(_pos, len));
        _pos += len;
        return s;
    }

    public (byte Scope, uint Id) ReadRef()
    {
        byte scope = _buf[_pos++];
        if (scope == 0) return (0, 0);
        return (scope, ReadU32LE());
    }

    public object? ReadTypedValue(byte propType)
    {
        switch (propType)
        {
            case 0:       
                return null;
            case PropType.Bool:
                return ReadBool();
            case PropType.Int:
                return ReadZigZag32();
            case PropType.Int64:
                return ReadZigZag64();
            case PropType.DateTime:
                return (long)BinaryPrimitives.ReadUInt64LittleEndian(ReadBytes(8));
            case PropType.Float:
                return ReadF32LE();
            case PropType.Double:
                return ReadF64LE();
            case PropType.Enum:
                return (int)ReadVarInt();
            case PropType.String:
            case PropType.BinaryString:
            case PropType.ContentId:
                return ReadString();
            case PropType.CachedName:
            {
                byte b = ReadU8();
                if ((b & 0x80) != 0) return $"<dict:{b & 0x7F}>";
                var s = Encoding.UTF8.GetString(_buf.Slice(_pos, b));
                _pos += b;
                return s;
            }
            case PropType.Ref:
                return ReadRef();
            case PropType.Color3uint8:
                return new World.Color3u8Val(ReadU8(), ReadU8(), ReadU8());
            case PropType.Vector2:
                return new World.Vec2Val(ReadF32LE(), ReadF32LE());
            case PropType.Vector3:
                return new World.Vec3Val(ReadF32LE(), ReadF32LE(), ReadF32LE());
            case PropType.Color3:
                return new World.Color3Val(ReadF32LE(), ReadF32LE(), ReadF32LE());
            case PropType.UDim:
                return new World.UDimVal(ReadF32LE(), (int)ReadU32LE());
            case PropType.UDim2:
                return new World.UDim2Val(ReadF32LE(), (int)ReadU32LE(), ReadF32LE(), (int)ReadU32LE());
            case PropType.BrickColor:
                return (int)ReadU16LE();
            case PropType.NumberRange:
                return new World.NumberRangeVal(ReadF32LE(), ReadF32LE());
            case PropType.Rect2D:
                return new World.Rect2DVal(ReadF32LE(), ReadF32LE(), ReadF32LE(), ReadF32LE());
            case PropType.CFrame:
                return ReadCFrame();
            case PropType.NetworkOwnerV3:
                return ReadU8();
            case PropType.ProtectedString:
            case PropType.ProtectedStringBytecode:
                return ReadBytes(16).ToArray();
            case PropType.Content:
            {
                byte kind = ReadU8();
                return kind == 1 ? ReadString() : "";
            }
            case PropType.Tuple:
            case PropType.ValueArray:
                return ReadTuple();
            case PropType.ValueTable:
            case PropType.ValueMap:
            {
                                                                                                                     
                int count = (int)ReadVarInt();
                if (count > 100_000) throw new InvalidDataException("table too large");
                var t = new Dictionary<object, object?>(count);
                for (int i = 0; i < count; i++)
                {
                    string key = ReadString();
                    t[key] = ReadVariant(ReadU8());
                }
                return t;
            }
            case PropType.Buffer:
            {
                byte flag = ReadU8();
                if (flag != 0) throw new NotSupportedException($"buffer with flag {flag} (compressed?) is not read yet");
                int length = (int)ReadVarInt();
                if (length < 0 || length > 4_000_000) throw new InvalidDataException("buffer too large");
                return new World.BufferVal(ReadBytes(length).ToArray());
            }
            default:
                throw new NotSupportedException($"Unsupported read propType {propType}");
        }
    }

    public World.CFrameVal ReadCFrame()
    {
        float x = ReadF32LE(), y = ReadF32LE(), z = ReadF32LE();
        byte orient = ReadU8();
        if (orient != 0)
        {
            int c0 = (orient - 1) / 6, c1 = (orient - 1) % 6;
            var a = Axis(c0); var b = Axis(c1);
            var c = (a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
            return new World.CFrameVal(x, y, z, a.X, b.X, c.Item1, a.Y, b.Y, c.Item2, a.Z, b.Z, c.Item3);
        }
        uint lo = ReadU16LE();
        uint hi = ReadU32LE();
        int maxIdx = (int)(hi >> 30);
        static float Comp(uint raw)
        {
            int v = (int)(raw & 0x7FFF);
            if (v >= 0x4000) v -= 0x8000;
            return v / (16383.0f / 0.7071067811865475f);
        }
        float s0 = Comp(lo), s1 = Comp(hi >> 15), s2 = Comp(hi);
        Span<float> q = stackalloc float[4];
        int i0 = maxIdx == 0 ? 1 : 0;
        int i1 = maxIdx <= 1 ? 2 : 1;
        int i2 = maxIdx <= 2 ? 3 : 2;
        q[i0] = s0; q[i1] = s1; q[i2] = s2;
        q[maxIdx] = MathF.Sqrt(MathF.Max(0f, 1f - s0 * s0 - s1 * s1 - s2 * s2));
        float qx = q[0], qy = q[1], qz = q[2], qw = q[3];
        return new World.CFrameVal(x, y, z,
            1 - 2 * (qy * qy + qz * qz), 2 * (qx * qy - qz * qw), 2 * (qx * qz + qy * qw),
            2 * (qx * qy + qz * qw), 1 - 2 * (qx * qx + qz * qz), 2 * (qy * qz - qx * qw),
            2 * (qx * qz - qy * qw), 2 * (qy * qz + qx * qw), 1 - 2 * (qx * qx + qy * qy));
    }

    static (float X, float Y, float Z) Axis(int n) => n switch
    {
        0 => (1, 0, 0), 1 => (0, 1, 0), 2 => (0, 0, 1),
        3 => (-1, 0, 0), 4 => (0, -1, 0), _ => (0, 0, -1),
    };

    public object?[] ReadTuple()
    {
        int count = (int)ReadVarInt();
        if (count > 100_000) throw new InvalidDataException("tuple too large");
        var items = new object?[count];
        for (int i = 0; i < count; i++)
        {
            byte t = ReadU8();
            items[i] = ReadVariant(t);
        }
        return items;
    }

                                                                                                                        
    object? ReadVariant(byte type)
    {
                                                                                               
        if (type == PropType.Enum) return new World.ServerLuau.EnumWire(ReadU16LE(), (int)ReadVarInt());
                                                                                   
        if (type == PropType.BrickColor) return new World.ServerLuau.BrickColorVal(ReadU16LE());
        return ReadTypedValue(type);
    }
}
