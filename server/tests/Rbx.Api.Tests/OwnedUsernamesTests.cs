using Rbx.Api.Controllers;
using Rbx.Api.Infrastructure;
using Xunit;

namespace Rbx.Api.Tests;

// Reviewer tests for owned usernames (BRIEF §7). DB/trigger behaviour needs staging; these cover the pure rules.
public class OwnedUsernamesTests
{
    [Theory]
    [InlineData("Bob", true)] [InlineData("bob_1", true)] [InlineData("A1234567890123456789", true)]
    [InlineData("Bob\n", false)]   // .NET `$` would accept this lookalike; ValidUsername must not
    [InlineData(" Bob", false)] [InlineData("Bob ", false)] [InlineData("Bo", false)] [InlineData("A12345678901234567890", false)]
    [InlineData("_Bob", false)] [InlineData("Bob_", false)] [InlineData("B_o_b", false)]
    [InlineData("Bób", false)] [InlineData("Воb", false)] [InlineData("Bob​", false)] [InlineData("Ｂob", false)]
    public void ValidUsername_RejectsLookalikes(string name, bool ok) => Assert.Equal(ok, AuthController.ValidUsername(name));

    [Theory]
    [InlineData(0, 1)] [InlineData(4999, 1)] [InlineData(5000, 2)] [InlineData(9999, 2)] [InlineData(10000, 3)] [InlineData(20000, 4)] [InlineData(1_000_000, 4)]
    public void Limits(long cents, int max) => Assert.Equal(max, DonorPerks.For(cents).MaxUsernames);
}
