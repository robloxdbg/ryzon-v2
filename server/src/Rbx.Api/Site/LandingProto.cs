using System.Text.Json.Nodes;
using Google.Protobuf;
using Google.Protobuf.Reflection;

namespace Rbx.Api.Site;








public static class LandingProto
{
    static readonly Lazy<MessageDescriptor> Response = new(() =>
    {
        var set = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Site", "landing-proto.desc"));
        
        var files = new List<ByteString>(); var input = new CodedInputStream(set);
        uint tag;
        while ((tag = input.ReadTag()) != 0) { if (tag >> 3 == 1) files.Add(input.ReadBytes()); else input.SkipLastField(); }
        var fds = FileDescriptor.BuildFromByteStrings(files);
        return fds.SelectMany(f => f.MessageTypes).First(m => m.FullName == "roblox.apppageplatform.preauthlanding.v1beta1.PreAuthLandingPageResponse");
    });

    public static byte[] EncodeResponse(JsonObject page) => Message(Response.Value, page);

    static byte[] Message(MessageDescriptor d, JsonNode? json)
    {
        switch (d.FullName)
        {
            case "google.protobuf.Struct": return Struct(json as JsonObject);
            case "google.protobuf.Value": return Value(json);
            case "google.protobuf.ListValue": return List(json as JsonArray);
            case "google.protobuf.Timestamp": return Timestamp(json);
        }
        using var ms = new MemoryStream(); var o = new CodedOutputStream(ms);
        if (json is JsonObject obj)
            foreach (var (name, val) in obj)
            {
                if (val is null) continue;
                var f = d.Fields.InDeclarationOrder().FirstOrDefault(x => x.JsonName == name || x.Name == name);
                if (f is null) continue;
                if (f.IsMap)
                {
                    var entry = f.MessageType; var k = entry.FindFieldByNumber(1); var v = entry.FindFieldByNumber(2);
                    foreach (var (key, mv) in val.AsObject())
                    {
                        using var es = new MemoryStream(); var eo = new CodedOutputStream(es);
                        Field(eo, k, JsonValue.Create(key)); if (mv is not null) Field(eo, v, mv); eo.Flush();
                        o.WriteTag(f.FieldNumber, WireFormat.WireType.LengthDelimited); o.WriteBytes(ByteString.CopyFrom(es.ToArray()));
                    }
                }
                else if (f.IsRepeated) foreach (var item in val.AsArray()) { if (item is not null) Field(o, f, item); }
                else Field(o, f, val);
            }
        o.Flush(); return ms.ToArray();
    }

    static void Field(CodedOutputStream o, FieldDescriptor f, JsonNode v)
    {
        int n = f.FieldNumber;
        
        string Num() => v.ToJsonString().Trim('"');
        long I() => long.Parse(Num(), System.Globalization.CultureInfo.InvariantCulture);
        ulong U() => ulong.Parse(Num(), System.Globalization.CultureInfo.InvariantCulture);
        double D() => Num() switch { "NaN" => double.NaN, "Infinity" => double.PositiveInfinity, "-Infinity" => double.NegativeInfinity, var x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture) };
        switch (f.FieldType)
        {
            case FieldType.String: o.WriteTag(n, WireFormat.WireType.LengthDelimited); o.WriteString(v.GetValue<string>()); break;
            case FieldType.Bytes: o.WriteTag(n, WireFormat.WireType.LengthDelimited); o.WriteBytes(ByteString.FromBase64(v.GetValue<string>())); break;
            case FieldType.Bool: o.WriteTag(n, WireFormat.WireType.Varint); o.WriteBool(v.GetValue<bool>()); break;
            case FieldType.Int32: o.WriteTag(n, WireFormat.WireType.Varint); o.WriteInt32((int)I()); break;
            case FieldType.Int64: o.WriteTag(n, WireFormat.WireType.Varint); o.WriteInt64(I()); break;
            case FieldType.SInt32: o.WriteTag(n, WireFormat.WireType.Varint); o.WriteSInt32((int)I()); break;
            case FieldType.SInt64: o.WriteTag(n, WireFormat.WireType.Varint); o.WriteSInt64(I()); break;
            case FieldType.UInt32: o.WriteTag(n, WireFormat.WireType.Varint); o.WriteUInt32((uint)U()); break;
            case FieldType.UInt64: o.WriteTag(n, WireFormat.WireType.Varint); o.WriteUInt64(U()); break;
            case FieldType.Fixed32: o.WriteTag(n, WireFormat.WireType.Fixed32); o.WriteFixed32((uint)U()); break;
            case FieldType.Fixed64: o.WriteTag(n, WireFormat.WireType.Fixed64); o.WriteFixed64(U()); break;
            case FieldType.SFixed32: o.WriteTag(n, WireFormat.WireType.Fixed32); o.WriteSFixed32((int)I()); break;
            case FieldType.SFixed64: o.WriteTag(n, WireFormat.WireType.Fixed64); o.WriteSFixed64(I()); break;
            case FieldType.Float: o.WriteTag(n, WireFormat.WireType.Fixed32); o.WriteFloat((float)D()); break;
            case FieldType.Double: o.WriteTag(n, WireFormat.WireType.Fixed64); o.WriteDouble(D()); break;
            case FieldType.Enum:
                int e = v is JsonValue ev && ev.TryGetValue<string>(out var name) ? f.EnumType.FindValueByName(name)?.Number ?? 0 : (int)I();
                o.WriteTag(n, WireFormat.WireType.Varint); o.WriteEnum(e); break;
            case FieldType.Message: case FieldType.Group:
                o.WriteTag(n, WireFormat.WireType.LengthDelimited); o.WriteBytes(ByteString.CopyFrom(Message(f.MessageType, v))); break;
        }
    }

    
    static byte[] Struct(JsonObject? obj)
    {
        using var ms = new MemoryStream(); var o = new CodedOutputStream(ms);
        foreach (var (k, v) in obj ?? [])
        {
            using var es = new MemoryStream(); var eo = new CodedOutputStream(es);
            eo.WriteTag(1, WireFormat.WireType.LengthDelimited); eo.WriteString(k);
            eo.WriteTag(2, WireFormat.WireType.LengthDelimited); eo.WriteBytes(ByteString.CopyFrom(Value(v))); eo.Flush();
            o.WriteTag(1, WireFormat.WireType.LengthDelimited); o.WriteBytes(ByteString.CopyFrom(es.ToArray()));
        }
        o.Flush(); return ms.ToArray();
    }
    
    static byte[] Value(JsonNode? v)
    {
        using var ms = new MemoryStream(); var o = new CodedOutputStream(ms);
        switch (v)
        {
            case null: o.WriteTag(1, WireFormat.WireType.Varint); o.WriteEnum(0); break;
            case JsonObject obj: o.WriteTag(5, WireFormat.WireType.LengthDelimited); o.WriteBytes(ByteString.CopyFrom(Struct(obj))); break;
            case JsonArray arr: o.WriteTag(6, WireFormat.WireType.LengthDelimited); o.WriteBytes(ByteString.CopyFrom(List(arr))); break;
            case JsonValue jv when jv.TryGetValue<string>(out var s): o.WriteTag(3, WireFormat.WireType.LengthDelimited); o.WriteString(s); break;
            case JsonValue jv when jv.TryGetValue<bool>(out var b): o.WriteTag(4, WireFormat.WireType.Varint); o.WriteBool(b); break;
            default: o.WriteTag(2, WireFormat.WireType.Fixed64); o.WriteDouble(double.Parse(v.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture)); break;
        }
        o.Flush(); return ms.ToArray();
    }
    static byte[] List(JsonArray? arr)
    {
        using var ms = new MemoryStream(); var o = new CodedOutputStream(ms);
        foreach (var v in arr ?? []) { o.WriteTag(1, WireFormat.WireType.LengthDelimited); o.WriteBytes(ByteString.CopyFrom(Value(v))); }
        o.Flush(); return ms.ToArray();
    }
    static byte[] Timestamp(JsonNode? v)
    {
        var t = DateTimeOffset.Parse(v!.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture);
        using var ms = new MemoryStream(); var o = new CodedOutputStream(ms);
        o.WriteTag(1, WireFormat.WireType.Varint); o.WriteInt64(t.ToUnixTimeSeconds());
        var nanos = (int)(t.UtcTicks % TimeSpan.TicksPerSecond * 100); if (nanos != 0) { o.WriteTag(2, WireFormat.WireType.Varint); o.WriteInt32(nanos); }
        o.Flush(); return ms.ToArray();
    }
}
