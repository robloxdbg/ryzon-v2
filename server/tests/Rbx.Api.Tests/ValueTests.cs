using Rbx.Api.Site.Value;
using Xunit;

namespace Rbx.Api.Tests;

// Ryzon Value model (reviewer tests): no invented numbers, median resists outliers, tiers match the About page.
public class ValueTests
{
    static readonly DateTime Now = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
    static ValueSale S(long p, int daysAgo) => new(1, p, Now.AddDays(-daysAgo));

    [Fact] public void SelfCheck_Passes() => ValueModel.SelfCheck();

    [Fact]
    public void Value_NoSalesIsUnknown_NotZero()
    {
        Assert.Equal((null, ValueModel.SourceNone), ValueModel.Value([], 0, 0));
        Assert.Equal((null, ValueModel.SourceNone), ValueModel.Value([], 500, 0));   // RAP without any resale is not a value
    }

    [Fact]
    public void Value_UsesNewestWindowOnly()
    {
        var newestFirst = Enumerable.Repeat(100L, ValueModel.SaleWindow).Concat(Enumerable.Repeat(9_999L, 50)).ToList();
        Assert.Equal((100, ValueModel.SourceSales), ValueModel.Value(newestFirst, 1, 70));
    }

    [Fact]
    public void Value_TwoOutliersOfThreeWin_DocumentedLimit()
    {
        // With MinSales = 3 a median of 3 is set by any 2 sales: the reason wash-trade filtering matters.
        Assert.Equal((10_000, ValueModel.SourceSales), ValueModel.Value([10_000, 10_000, 100], 100, 3));
    }

    [Theory]
    [InlineData(0, 10, 0, 0, null)]      // never resold: no rating
    [InlineData(0, 10, 0, 1, 0)]         // Terrible
    [InlineData(1, 1000, 0, 1, 1)]       // Low
    [InlineData(4, 1000, 0, 4, 2)]       // Normal by count
    [InlineData(10, 1000, 0, 10, 3)]     // High by count
    [InlineData(10, 40, 0, 10, 4)]       // Amazing
    [InlineData(10, 40, 20, 10, 3)]      // half listed: one step down
    [InlineData(0, 10, 10, 3, 0)]        // Terrible never goes below 0
    [InlineData(5, 0, 0, 5, null)]       // no copies: no rating
    public void Demand_Tiers(int sales30, int copies, int listings, int total, int? expected)
        => Assert.Equal(expected, (int?)ValueModel.Demand(sales30, copies, listings, total));

    [Fact]
    public void Trend_Lowering_And_Unstable()
    {
        Assert.Equal((short?)0, ValueModel.Trend([S(80, 1), S(80, 2), S(100, 20), S(100, 30)], Now).Trend);
        Assert.Equal((short?)1, ValueModel.Trend([S(50, 1), S(200, 2), S(50, 3), S(200, 4), S(100, 20), S(100, 30)], Now).Trend);
        Assert.Equal((null, null), ValueModel.Trend([S(100, 1), S(100, 2), S(100, 20)], Now));
    }
}
