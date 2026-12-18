using System.Text;
using Rbx.Api.Site;
using Rbx.Api.Site.Security;
using Xunit;

namespace Rbx.Api.Tests;

public class SecurityTests
{
    static readonly byte[] Key = Encoding.ASCII.GetBytes("12345678901234567890");

    [Fact]
    public void Totp_Rfc6238Vectors() => Totp.SelfTest();

    [Fact]
    public void Totp_WindowAndMalformedInput()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1111111109);
        var step = Totp.StepAt(now);
        Assert.Equal(step, Totp.Match(Key, Totp.Code(Key, step), now));
        Assert.Equal(step - 1, Totp.Match(Key, Totp.Code(Key, step - 1), now));
        Assert.Equal(step + 1, Totp.Match(Key, Totp.Code(Key, step + 1), now));
        Assert.Null(Totp.Match(Key, Totp.Code(Key, step - 2), now));
        Assert.Null(Totp.Match(Key, Totp.Code(Key, step + 2), now));
        foreach (var bad in new[] { null, "", "12345", "1234567", "abcdef", "12 34 5" }) Assert.Null(Totp.Match(Key, bad, now));
        Assert.Equal(step, Totp.Match(Key, Totp.Code(Key, step)[..3] + " " + Totp.Code(Key, step)[3..], now));
    }

    [Fact]
    public void Totp_UriIsGoogleAuthenticatorFormat()
    {
        var uri = Totp.Uri("Ryzon", "some_user", Key);
        Assert.Equal("otpauth://totp/Ryzon:some_user?secret=GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ&issuer=Ryzon&algorithm=SHA1&digits=6&period=30", uri);
    }

    [Fact]
    public void Qr_EncodesOtpauthUriAndRejectsOverflow()
    {
        var m = QrSvg.Encode(Totp.Uri("Ryzon", "abcdefghijklmnopqrst", new byte[20]));
        var n = m.GetLength(0);
        Assert.True(n >= 21 && (n - 17) % 4 == 0);
        // Finder pattern corners and the always-dark module.
        Assert.True(m[0, 0] && m[0, 6] && m[6, 0] && m[6, 6] && !m[1, 1] && m[2, 2]);
        Assert.True(m[n - 8, 8]);
        Assert.StartsWith("data:image/svg+xml;base64,", QrSvg.DataUri("hello"));
        Assert.Throws<ArgumentException>(() => QrSvg.Encode(new string('x', 181)));
    }

    [Fact]
    public void ChallengeMetadata_ParsesTokenAndRememberDevice()
    {
        var raw = Convert.ToBase64String(Encoding.UTF8.GetBytes("""{"verificationToken":"abc","challengeId":"id1","rememberDevice":true}"""));
        var m = TwoStepChallenges.ParseMetadata(raw)!;
        Assert.Equal(("abc", "id1", true), (m.Token, m.ChallengeId, m.RememberDevice));
        Assert.False(TwoStepChallenges.ParseMetadata("""{"verificationToken":"abc"}""")!.RememberDevice);
        Assert.Null(TwoStepChallenges.ParseMetadata("%%%"));
    }

    [Theory]
    [InlineData("a@b.co", true)]
    [InlineData(" a@b.co ", true)]
    [InlineData("a@b", false)]
    [InlineData("A <a@b.co>", false)]
    [InlineData("a@b.co\r\nBcc: x@y.z", false)]
    [InlineData("", false)]
    public void Email_Validation(string input, bool ok) => Assert.Equal(ok, EmailVerification.Valid(input) is not null);

    [Fact]
    public void DeviceLabel_FromUserAgent()
    {
        Assert.Equal("Chrome on Windows", SecurityStore.Label("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36"));
        Assert.Equal("Safari on iOS", SecurityStore.Label("Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 Version/17.0 Mobile/15E148 Safari/604.1"));
        Assert.Equal("Edge on Windows", SecurityStore.Label("Mozilla/5.0 (Windows NT 10.0) Chrome/120.0 Safari/537.36 Edg/120.0"));
    }
}
