using System.Collections.Concurrent;
using System.Numerics;
using System.Security.Cryptography;

namespace Rbx.Api.Infrastructure;

public static class EngineJoinKeys
{
    static readonly BigInteger Prime = BigInteger.Pow(2, 255) - 19;
    static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(120);
    static readonly ConcurrentDictionary<string, List<(long UserId, string Secret, DateTime Issued)>> Issued = new();

    public static string Issue(string jobId, long userId)
    {
        var secret = RandomNumberGenerator.GetBytes(32);
        var basepoint = new byte[32];
        basepoint[0] = 9;
        var publicKey = Multiply(secret, basepoint);
        var now = DateTime.UtcNow;
        var list = Issued.GetOrAdd(jobId.ToLowerInvariant(), _ => []);
        lock (list)
        {
            list.RemoveAll(c => now - c.Issued > Lifetime);
            list.Add((userId, Convert.ToBase64String(secret), now));
        }
        foreach (var (job, claims) in Issued)
            lock (claims)
                if (claims.All(c => now - c.Issued > Lifetime)) Issued.TryRemove(job, out _);
        return Convert.ToBase64String(publicKey);
    }

    public static IReadOnlyList<object> Claims(string jobId)
    {
        if (!Issued.TryGetValue(jobId.ToLowerInvariant(), out var list)) return [];
        var now = DateTime.UtcNow;
        lock (list)
            return list.Where(c => now - c.Issued <= Lifetime)
                .Select(c => (object)new { userId = c.UserId, secret = c.Secret, issued = new DateTimeOffset(c.Issued).ToUnixTimeSeconds() })
                .ToList();
    }

    static BigInteger Mod(BigInteger value) => (value % Prime + Prime) % Prime;

    static byte[] Multiply(byte[] scalar, byte[] point)
    {
        var k = (byte[])scalar.Clone();
        k[0] &= 248;
        k[31] = (byte)(k[31] & 127 | 64);
        var u = (byte[])point.Clone();
        u[31] &= 127;
        var n = new BigInteger(k, isUnsigned: true);
        var x1 = new BigInteger(u, isUnsigned: true);
        BigInteger x2 = 1, z2 = 0, x3 = x1, z3 = 1;
        var swap = 0;
        for (var t = 254; t >= 0; t--)
        {
            var bit = (int)(n >> t & 1);
            swap ^= bit;
            if (swap == 1) { (x2, x3) = (x3, x2); (z2, z3) = (z3, z2); }
            swap = bit;
            var a = Mod(x2 + z2);
            var aa = a * a % Prime;
            var b = Mod(x2 - z2);
            var bb = b * b % Prime;
            var e = Mod(aa - bb);
            var c = Mod(x3 + z3);
            var d = Mod(x3 - z3);
            var da = d * a % Prime;
            var cb = c * b % Prime;
            x3 = BigInteger.Pow(Mod(da + cb), 2) % Prime;
            z3 = x1 * BigInteger.Pow(Mod(da - cb), 2) % Prime;
            x2 = aa * bb % Prime;
            z2 = e * Mod(aa + 121665 * e) % Prime;
        }
        if (swap == 1) { (x2, x3) = (x3, x2); (z2, z3) = (z3, z2); }
        var result = x2 * BigInteger.ModPow(z2, Prime - 2, Prime) % Prime;
        var bytes = result.ToByteArray(isUnsigned: true);
        var output = new byte[32];
        Array.Copy(bytes, output, Math.Min(32, bytes.Length));
        return output;
    }
}
