using Rbx.Api.Site;
using Xunit;

namespace Rbx.Api.Tests;

// Discord drop announcements: snowflake -> ms and the bot HMAC must match discord-bot/bot.py exactly
// (expected values computed with the bot's own Python functions).
public class DropAnnouncementsTests
{
    [Fact]
    public void Snowflake_ToUnixMs()
    {
        Assert.Equal(1796821084860, DropAnnouncements.SnowflakeMs(1580206904511037581));
        Assert.Equal(1420070400000, DropAnnouncements.SnowflakeMs(0));
        Assert.Equal(1420070400001, DropAnnouncements.SnowflakeMs(1UL << 22));   // ms precision, low 22 bits ignored
        Assert.Equal(1420070400001, DropAnnouncements.SnowflakeMs((1UL << 22) | 0x3FFFFF));
    }

    const string Secret = "kkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkk";
    const string Body = "{\"a\":1}";
    const string Path = "/v1/discord/bot/drops/announced";
    const string PySig = "30ea3a5f841d44261f6f4a15c6a23b53b58531deed06e5b5b7c485f70e18a8e1";

    [Fact]
    public void Hmac_MatchesBot()
    {
        Assert.Equal(PySig, DropAnnouncements.Signature(Secret, "1765800000000", "POST", Path, Body));
        Assert.True(DropAnnouncements.SignatureValid(Secret, "1765800000000", "POST", Path, Body, PySig));
        Assert.True(DropAnnouncements.SignatureValid(Secret, "1765800000000", "POST", Path, Body, PySig.ToUpperInvariant()));
    }

    [Theory]
    [InlineData("1765800000001", "POST", Path, Body)]                       // different timestamp (replay with new clock)
    [InlineData("1765800000000", "GET", Path, Body)]                        // different method
    [InlineData("1765800000000", "POST", "/v1/discord/bot/drops/outbox", Body)]
    [InlineData("1765800000000", "POST", Path, "{\"a\":2}")]                // tampered body
    public void Hmac_RejectsTampering(string ts, string method, string path, string body) =>
        Assert.False(DropAnnouncements.SignatureValid(Secret, ts, method, path, body, PySig));

    [Fact]
    public void Hmac_RejectsMissingOrShort()
    {
        Assert.False(DropAnnouncements.SignatureValid(Secret, "1765800000000", "POST", Path, Body, null));
        Assert.False(DropAnnouncements.SignatureValid(Secret, "1765800000000", "POST", Path, Body, PySig[..63]));
        Assert.False(DropAnnouncements.SignatureValid(Secret.Replace('k', 'j'), "1765800000000", "POST", Path, Body, PySig));
    }

    static DropAnnouncements.BotReport R(bool isBot, params string[] roles) => new("1", "1", "1", "", 0, 0, "42", isBot, roles);

    [Fact]
    public void Author_BotOrStaffRoleOnly()
    {
        Assert.True(DropAnnouncements.AuthorAllowed(R(true), null));                 // the bot itself, roles unset
        Assert.False(DropAnnouncements.AuthorAllowed(R(false, "7"), null));          // unset list = bot only
        Assert.False(DropAnnouncements.AuthorAllowed(R(false, "7"), ""));
        Assert.True(DropAnnouncements.AuthorAllowed(R(false, "5", "7"), "7, 9"));
        Assert.False(DropAnnouncements.AuthorAllowed(R(false, "8"), "7,9"));
        Assert.False(DropAnnouncements.AuthorAllowed(R(false), "7"));
    }
}
