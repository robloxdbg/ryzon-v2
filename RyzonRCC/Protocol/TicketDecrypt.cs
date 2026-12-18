using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RyzonRCC.Protocol;

public sealed record JoinInfo(long UserId, string UserName, string DisplayName, int AccountAge, long CharacterAppearanceId, string? ClientTicket = null, IReadOnlyList<(string Field, string Value)>? Candidates = null);

             
                                                                              
                                                                                     
              
public static class TicketDecrypt
{
    static readonly byte[] Key = BuildKey();

    static byte[] BuildKey()
    {
        var k = new byte[16];
        for (int i = 0; i < 16; i++) k[i] = (byte)((i * 7) ^ 0xFE);
        return k;
    }

    
    
    
    static readonly System.Text.RegularExpressions.Regex Hex40 = new("[0-9a-fA-F]{40}");

    static void AddCandidates(List<(string Field, string Value)> into, string field, string s)
    {
        void Add(string value) { value = value.ToLowerInvariant(); if (into.Count < 24 && !into.Any(c => c.Value == value)) into.Add((field, value)); }
        foreach (System.Text.RegularExpressions.Match m in Hex40.Matches(s)) Add(m.Value);
        try
        {
            var b64 = s.Replace('-', '+').Replace('_', '/');
            b64 = b64.PadRight((b64.Length + 3) / 4 * 4, '=');
            var bytes = Convert.FromBase64String(b64);
            if (bytes.Length == 20) Add(Convert.ToHexString(bytes));
            foreach (System.Text.RegularExpressions.Match m in Hex40.Matches(System.Text.Encoding.ASCII.GetString(bytes))) Add(m.Value);
            foreach (System.Text.RegularExpressions.Match m in Hex40.Matches(Convert.ToHexString(bytes))) Add(m.Value);
        }
        catch (FormatException) { }
    }

    
    static string Shape(string s)
    {
        var kind = s.Length == 0 ? "empty" : s.All(Uri.IsHexDigit) ? "hex" : s.All(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '/' or '=' or '-' or '_') ? "base64ish" : "text";
        return $"{s.Length}/{kind}";
    }

    public static JoinInfo? ParsePacket90(ReadOnlySpan<byte> msg)
    {
        if (msg.Length < 33 || msg[0] != 0x90) return null;
        // Over RbxTransport (the web client) the packet is not encrypted: the client's flags, then the join JSON.
        if (msg.IndexOf("\"UserId\":"u8) >= 0)
        {
            Exception? plainError = null;
            for (int i = msg.IndexOf("{\""u8); i >= 0; )
            {
                if (TryParseJson(msg[i..], ref plainError) is { } plain) return plain;
                int next = msg[(i + 1)..].IndexOf("{\""u8);
                i = next < 0 ? -1 : i + 1 + next;
            }
        }
        var body = msg[1..];
        if ((body.Length & 15) != 0) return null;

                                                                                          
        var dec = new byte[body.Length];
        using (var aes = Aes.Create())
        {
            aes.Key = Key;
            aes.Mode = CipherMode.ECB;
            aes.Padding = PaddingMode.None;
            using var xform = aes.CreateDecryptor();
            xform.TransformBlock(body.ToArray(), 0, body.Length, dec, 0);
        }

        var pt = new byte[body.Length];
        ReadOnlySpan<byte> nextCt = stackalloc byte[16];
        for (int off = body.Length - 16; off >= 0; off -= 16)
        {
            for (int j = 0; j < 16; j++)
                pt[off + j] = (byte)(dec[off + j] ^ nextCt[j]);
            nextCt = body.Slice(off, 16);
        }

        int padLen = pt[5] & 0xF;
        int start = 6 + padLen;
        if (start >= pt.Length) return null;

                                                                                                             
                                                                                                               
                                                         
        var payload = pt.AsSpan(start);
        Exception? lastError = null;
        for (int i = payload.IndexOf((byte)'{'); i >= 0; )
        {
            var info = TryParseJson(payload[i..], ref lastError);
            if (info is not null) return info;
            int next = payload[(i + 1)..].IndexOf((byte)'{');
            i = next < 0 ? -1 : i + 1 + next;
        }
        Log.Warn($"Ticket JSON parse error: {lastError?.GetType().Name ?? "no JSON object found"}");
        return null;
    }

    static JoinInfo? TryParseJson(ReadOnlySpan<byte> json, ref Exception? lastError)
    {
        try
        {
            var reader = new Utf8JsonReader(json, new JsonReaderOptions { AllowTrailingCommas = true });
            using var doc = JsonDocument.ParseValue(ref reader);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("UserId", out _)) return null;
            long userId = root.TryGetProperty("UserId", out var u) ? u.GetInt64() : 1;
            string userName = root.TryGetProperty("UserName", out var un) ? (un.GetString() ?? $"Player{userId}") : $"Player{userId}";
            string displayName = root.TryGetProperty("DisplayName", out var dn) ? (dn.GetString() ?? userName) : userName;
            int age = root.TryGetProperty("AccountAge", out var ag) ? ag.GetInt32() : 1;
            long charAppId = root.TryGetProperty("CharacterAppearanceId", out var ca) ? ca.GetInt64() : userId;
            var ticket = root.TryGetProperty("ClientTicket", out var ct) && ct.ValueKind == JsonValueKind.String ? ct.GetString()
                : root.TryGetProperty("ClientJoinData", out var cj) && cj.ValueKind == JsonValueKind.String ? cj.GetString() : null; 
            if (ticket is null) Log.Warn("Join JSON has no ClientTicket; fields: " + string.Join(", ", root.EnumerateObject().Select(p => p.Name + ":" + p.Value.ValueKind + (p.Value.ValueKind == JsonValueKind.String ? "(" + p.Value.GetString()!.Length + ")" : ""))));
            var candidates = new List<(string Field, string Value)>();
            var shapes = new List<string>();
            foreach (var p in root.EnumerateObject())
                if (p.Value.ValueKind == JsonValueKind.String && p.Value.GetString() is { Length: >= 8 and <= 4096 } s)
                {
                    AddCandidates(candidates, p.Name.Length > 12 ? p.Name[..12] : p.Name, s);
                    if (p.Name.StartsWith("rbx", StringComparison.Ordinal) || s.Length >= 40) shapes.Add($"{(p.Name.Length > 12 ? p.Name[..12] : p.Name)}={Shape(s)}");
                }
            Log.Info("Join JSON long strings: " + string.Join(", ", shapes) + "; ticket candidates: " + candidates.Count);
            return new JoinInfo(userId, userName, displayName, age, charAppId, ticket, candidates);
        }
        catch (Exception ex)
        {
            lastError = ex;
            return null;
        }
    }
}
