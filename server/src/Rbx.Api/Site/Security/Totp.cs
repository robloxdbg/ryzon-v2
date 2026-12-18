using System.Security.Cryptography;
using System.Text;

namespace Rbx.Api.Site.Security;

// RFC 6238 TOTP as Google Authenticator does it: HMAC-SHA1, 6 digits, 30-second steps, Base32 secret.
public static class Totp
{
    public const int Digits = 6, Step = 30;

    public static long StepAt(DateTimeOffset t) => t.ToUnixTimeSeconds() / Step;

    public static string Code(byte[] key, long step, int digits = Digits, HashAlgorithmName? alg = null)
    {
        Span<byte> counter = stackalloc byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(counter, step);
        var h = (alg ?? HashAlgorithmName.SHA1).Name switch
        {
            "SHA256" => HMACSHA256.HashData(key, counter),
            "SHA512" => HMACSHA512.HashData(key, counter),
            _ => HMACSHA1.HashData(key, counter),
        };
        var o = h[^1] & 0x0f;
        var bin = ((h[o] & 0x7f) << 24) | (h[o + 1] << 16) | (h[o + 2] << 8) | h[o + 3];
        return (bin % (int)Math.Pow(10, digits)).ToString().PadLeft(digits, '0');
    }

    // The step the code matches within ±1 step of now (clock drift), or null. Constant-time compare per candidate.
    public static long? Match(byte[] key, string? code, DateTimeOffset now)
    {
        code = (code ?? "").Replace(" ", "");
        if (code.Length != Digits || !code.All(char.IsAsciiDigit)) return null;
        var s = StepAt(now);
        long? hit = null;
        for (var d = -1; d <= 1; d++)
            if (CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Code(key, s + d)), Encoding.ASCII.GetBytes(code))) hit ??= s + d;
        return hit;
    }

    const string B32 = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static string Base32(byte[] data)
    {
        var sb = new StringBuilder();
        int buffer = 0, bits = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b; bits += 8;
            while (bits >= 5) { sb.Append(B32[(buffer >> (bits - 5)) & 31]); bits -= 5; }
        }
        if (bits > 0) sb.Append(B32[(buffer << (5 - bits)) & 31]);
        return sb.ToString();
    }

    public static string Uri(string issuer, string account, byte[] key) =>
        $"otpauth://totp/{System.Uri.EscapeDataString(issuer)}:{System.Uri.EscapeDataString(account)}?secret={Base32(key)}&issuer={System.Uri.EscapeDataString(issuer)}&algorithm=SHA1&digits={Digits}&period={Step}";

    // RFC 6238 appendix B vectors (8 digits) plus a Base32 check; throws if anything is off. Called from tests and at startup.
    public static void SelfTest()
    {
        var k1 = Encoding.ASCII.GetBytes("12345678901234567890");
        var k256 = Encoding.ASCII.GetBytes("12345678901234567890123456789012");
        var k512 = Encoding.ASCII.GetBytes("1234567890123456789012345678901234567890123456789012345678901234");
        (long t, string sha1, string sha256, string sha512)[] v =
        [
            (59, "94287082", "46119246", "90693936"), (1111111109, "07081804", "68084774", "25091201"),
            (1111111111, "14050471", "67062674", "99943326"), (1234567890, "89005924", "91819424", "93441116"),
            (2000000000, "69279037", "90698825", "38618901"), (20000000000, "65353130", "77737706", "47863826"),
        ];
        foreach (var (t, a, b, c) in v)
        {
            var step = t / Step;
            if (Code(k1, step, 8) != a || Code(k256, step, 8, HashAlgorithmName.SHA256) != b || Code(k512, step, 8, HashAlgorithmName.SHA512) != c)
                throw new InvalidOperationException($"TOTP self-test failed at T={t}");
        }
        if (Base32(Encoding.ASCII.GetBytes("foobar")) != "MZXW6YTBOI") throw new InvalidOperationException("Base32 self-test failed");
        var now = DateTimeOffset.FromUnixTimeSeconds(59);
        if (Match(k1, "287082", now) != 1 || Match(k1, "287082", now.AddSeconds(30)) != 1 || Match(k1, "287082", now.AddSeconds(90)) is not null)
            throw new InvalidOperationException("TOTP window self-test failed");
    }
}
