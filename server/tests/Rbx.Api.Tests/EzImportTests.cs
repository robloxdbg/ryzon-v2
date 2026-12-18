using System.Text.Json;
using Rbx.Api.Site.EzImport;
using Xunit;

namespace Rbx.Api.Tests;

// Reviewer tests for EZ Imports' pure logic: link parsing (no arbitrary hosts), metadata mapping, sale rules.
public class EzImportTests
{
    [Theory]
    [InlineData("https://www.roblox.com/catalog/1028594/Dominus", "asset", 1028594L)]
    [InlineData("roblox.com/catalog/1028594", "asset", 1028594L)]
    [InlineData("https://web.roblox.com/catalog/55?ref=x#y", "asset", 55L)]
    [InlineData("https://www.roblox.com/library/77", "asset", 77L)]
    [InlineData("https://www.roblox.com/bundles/192/Rthro", "bundle", 192L)]
    [InlineData("HTTPS://WWW.ROBLOX.COM/CATALOG/9", "asset", 9L)]
    [InlineData("  123  ", "asset", 123L)]
    [InlineData("https://www.roblox.com/de/catalog/1028594/Dominus", "asset", 1028594L)] // locale prefix
    [InlineData("https://www.roblox.com/es/bundles/192", "bundle", 192L)]
    public void Parse_Accepts(string text, string kind, long id) => Assert.Equal((kind, id), EzImports.Parse(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("junk")]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("https://evil.com/catalog/123")]
    [InlineData("https://evilroblox.com/catalog/123")]
    [InlineData("https://roblox.com.evil.com/catalog/123")]
    [InlineData("https://www.roblox.com@evil.com/catalog/123")]
    [InlineData("http://169.254.169.254/catalog/1")]
    [InlineData("https://www.roblox.com/games/123")]
    [InlineData("https://www.roblox.com/catalog/99999999999999999999")]
    public void Parse_Rejects(string? text) => Assert.Null(EzImports.Parse(text));

    static JsonElement J(string s) => JsonDocument.Parse(s).RootElement.Clone();
    static readonly JobOptions Default = new(null, "offsale", null);

    [Fact]
    public void Limited_ImportsAtStockZeroOffSale_EvenIfAdminForcesSale()
    {
        var p = EzImports.DescribeAsset(1, J("""{"AssetTypeId":8,"Name":"Dominus","IsForSale":false,"IsLimitedUnique":true,"PriceInRobux":null}"""));
        Assert.Equal("limitedu", p.Limited);
        Assert.Equal((false, (long?)null, (int?)0), Sel(EzImports.Sale(p, new JobOptions(new(null, null, 500, true), "original", null))));
    }

    [Fact]
    public void OffsaleStaysOffsale_UnlessAdminChooses()
    {
        var p = EzImports.DescribeAsset(2, J("""{"AssetTypeId":11,"Name":"Shirt","IsForSale":false,"PriceInRobux":5}"""));
        Assert.False(EzImports.Sale(p, new JobOptions(null, "original", null)).ForSale);
        Assert.False(EzImports.Sale(p, new JobOptions(null, "price", 10)).ForSale);
        Assert.Equal((true, (long?)5, (int?)null), Sel(EzImports.Sale(p, new JobOptions(new(null, null, null, true), "offsale", null))));
    }

    [Fact]
    public void MissingMetadata_IsUnknownNotInvented()
    {
        var p = EzImports.DescribeAsset(3, J("""{"AssetTypeId":8}"""));
        Assert.Null(p.Name); Assert.Null(p.OriginalPrice); Assert.Null(p.OnSale); Assert.Null(p.CreatorId);
        Assert.False(EzImports.Sale(p, new JobOptions(null, "original", null)).ForSale);
        Assert.Throws<ImportError>(() => EzImports.Sale(p, new JobOptions(new(null, null, null, true), "offsale", null)));
        Assert.False(EzImports.DescribeAsset(4, J("""{"Name":"x"}""")).Supported);
        Assert.False(EzImports.DescribeAsset(5, J("""{"AssetTypeId":9}""")).Supported); // place
    }

    [Fact]
    public void OnSale_FollowsBatchDefault()
    {
        var p = EzImports.DescribeAsset(6, J("""{"AssetTypeId":12,"IsForSale":true,"PriceInRobux":25}"""));
        Assert.False(EzImports.Sale(p, Default).ForSale);
        Assert.Equal((true, (long?)25, (int?)null), Sel(EzImports.Sale(p, new JobOptions(null, "original", null))));
        Assert.Equal((true, (long?)7, (int?)null), Sel(EzImports.Sale(p, new JobOptions(null, "price", 7))));
    }

    [Fact]
    public void AdminChoosesLimitedQuantityAndPrice()
    {
        var face = EzImports.DescribeAsset(7, J("""{"AssetTypeId":18,"Name":"Face","IsForSale":false}"""));
        JobOptions With(Overrides o, string mode = "offsale", long? price = null) => new(o, mode, price);
        Assert.Equal((true, (long?)250, (int?)100), Sel(EzImports.Sale(face, With(new(null, null, 250, null, "limitedu", 100)))));
        Assert.Equal((false, (long?)null, (int?)100), Sel(EzImports.Sale(face, With(new(null, null, null, false, "limited", 100)))));
        Assert.Equal((false, (long?)null, (int?)0), Sel(EzImports.Sale(face, With(new(null, null, null, null, "limited"), "all", 10))));
        Assert.Throws<ImportError>(() => EzImports.Sale(face, With(new(null, null, null, null, "limited", 5))));
        Assert.Equal((true, (long?)30, (int?)null), Sel(EzImports.Sale(face, With(new(null, null, 30, null)))));
        Assert.Equal((true, (long?)10, (int?)null), Sel(EzImports.Sale(face, new JobOptions(null, "all", 10))));
        Assert.False(EzImports.Sale(face, With(new(null, null, 30, false), "all", 10)).ForSale);
        var hat = EzImports.DescribeAsset(8, J("""{"AssetTypeId":8,"IsForSale":false,"IsLimitedUnique":true}"""));
        Assert.Equal((true, (long?)40, (int?)null), Sel(EzImports.Sale(hat, With(new(null, null, 40, null, "none")))));
    }

    static (bool, long?, int?) Sel((bool ForSale, long? Price, int? Stock, string Note) s) => (s.ForSale, s.Price, s.Stock);
}
