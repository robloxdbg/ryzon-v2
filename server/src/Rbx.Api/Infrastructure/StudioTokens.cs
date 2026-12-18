using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Rbx.Api.Infrastructure;

// Studio's sign-in tokens. Studio signs in through the browser (OAuth with PKCE, Site/StudioLoginController.cs) and then
// sends "Authorization: Bearer <access token>" on its calls. The access token is an ES256 JWT whose "sid" claim is a
// session token, so a bearer call is the same session a cookie would be: signing out of it, a password reset or a ban
// end it like any other. The signing key is kept under Uploads:Dir so tokens outlive a restart.
public static class StudioTokens
{
    public const string KeyId = "ryzon-studio-2";
    static ECDsa? key;
    static readonly object Gate = new();

    public static ECDsa Key(IConfiguration cfg)
    {
        if (key is not null) return key;
        lock (Gate)
        {
            if (key is not null) return key;
            var dir = Path.GetFullPath(cfg["Uploads:Dir"] ?? Path.Combine(AppContext.BaseDirectory, "uploads"));
            var file = Path.Combine(dir, "studio-oauth-key.pem");
            var k = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            try
            {
                if (File.Exists(file)) k.ImportFromPem(File.ReadAllText(file));
                else
                {
                    Directory.CreateDirectory(dir);
                    File.WriteAllText(file, k.ExportECPrivateKeyPem());
                    if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }
            }
            catch (Exception) { }
            return key = k;
        }
    }

    public static string Sign(IConfiguration cfg, Dictionary<string, object?> claims)
    {
        var head = B64(JsonSerializer.SerializeToUtf8Bytes(new { alg = "ES256", kid = KeyId, typ = "JWT" }));
        var body = B64(JsonSerializer.SerializeToUtf8Bytes(claims));
        var sig = Key(cfg).SignData(Encoding.ASCII.GetBytes($"{head}.{body}"), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return $"{head}.{body}.{B64(sig)}";
    }

    // The session token an access token carries, if its signature and expiry hold.
    public static string? Session(IConfiguration cfg, string? jwt)
    {
        if (string.IsNullOrEmpty(jwt) || jwt.Length > 4096) return null;
        var parts = jwt.Split('.');
        if (parts.Length != 3) return null;
        try
        {
            var sig = FromB64(parts[2]);
            if (sig.Length != 64 || !Key(cfg).VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), sig, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
                return null;
            using var doc = JsonDocument.Parse(FromB64(parts[1]));
            var root = doc.RootElement;
            if (!root.TryGetProperty("exp", out var exp) || exp.GetInt64() < DateTimeOffset.UtcNow.ToUnixTimeSeconds()) return null;
            return root.TryGetProperty("sid", out var sid) && sid.ValueKind == JsonValueKind.String ? sid.GetString() : null;
        }
        catch (Exception) { return null; }
    }

    public static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    static byte[] FromB64(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s + new string('=', (4 - s.Length % 4) % 4));
    }
}
