using Rbx.Api.Data;
using Rbx.Api.Infrastructure;
using Rbx.Api.Site;
using Xunit;

namespace Rbx.Api.Tests;

public class FoundationTests
{
    static HashSet<string> Roles(string settings) => StaffGate.RolesOf(new User { Settings = settings });

    [Fact]
    public void RolesOf_MissingOrCorruptFailsClosed()
    {
        Assert.Empty(Roles("{}"));
        Assert.Empty(Roles(""));
        Assert.Equal(["admins"], Roles("""{"toolboxRoles":["admins"]}"""));
        Assert.Equal(["economy"], Roles("""{"toolboxRoles":["economy","nope"]}"""));
        Assert.Empty(Roles("""{"toolboxRoles":[1]}"""));
        Assert.Empty(Roles("""{"toolboxRoles":["economy",null]}"""));
        Assert.Empty(Roles("""{"toolboxRoles":"admins"}"""));
        Assert.Empty(Roles("{not json"));
    }

    [Theory]
    [InlineData(0, false, false, 1)]
    [InlineData(999, false, false, 1)]
    [InlineData(1000, true, false, 1)]
    [InlineData(2000, true, true, 1)]
    [InlineData(5000, true, true, 2)]
    [InlineData(10000, true, true, 3)]
    [InlineData(20000, true, true, 4)]
    public void DonorPerks_Thresholds(long cents, bool ten, bool twenty, int names)
    {
        var p = DonorPerks.For(cents);
        Assert.Equal((ten, ten, twenty, twenty, twenty, names), (p.CustomPfp, p.Colors, p.GifPfp, p.Fonts, p.AutoApprove, p.MaxUsernames));
    }

    [Theory]
    [InlineData("settings", true)] [InlineData("_all", true)] [InlineData("profile-edit", true)]
    [InlineData("..", false)] [InlineData("Settings", false)] [InlineData("a/b", false)] [InlineData("", false)]
    public void AddonPageName(string page, bool ok) => Assert.Equal(ok, PageAddons.PageName().IsMatch(page));

    [Theory]
    [InlineData("security-totp.js", true)] [InlineData("style.min.css", true)] [InlineData("icon.svg", true)]
    [InlineData(".hidden.js", false)] [InlineData("a..js", false)] [InlineData("x.html", false)] [InlineData("x.js\n", false)] [InlineData("../x.js", false)]
    public void AddonFileName(string file, bool ok) => Assert.Equal(ok, PageAddons.FileName().IsMatch(file));
}
