using System.Text.Json;
using Rbx.Api.Site.AdminPanel;
using Xunit;

namespace Rbx.Api.Tests;

// The admin Catalog page's pure logic: fixed Roblox host, which copy op an item needs, and reading Roblox's cards.
public class RobloxCatalogTests
{
    static RobloxCard Card(string json) => RobloxCatalog.Card(JsonDocument.Parse(json).RootElement)!;

    [Fact]
    public void SearchTextCannotChangeTheRequest()
    {
        var url = RobloxCatalog.SearchUrl(new("a&cursor=x#@evil.com/", "t&x=1", Sales: "limitedu", CreatorName: "b&c", CreatorType: "x&y=1"));
        Assert.Equal("catalog.roblox.com", new Uri(url).Host);
        Assert.Contains("keyword=a%26cursor%3Dx%23%40evil.com%2F", url);
        Assert.Contains("taxonomy=t%26x%3D1", url);
        Assert.Contains("salesTypeFilter=2", url);
        Assert.EndsWith("creatorType=User", url);
    }

    [Theory]
    [InlineData("asset", 8, "asset-copy")]
    [InlineData("asset", 18, "asset-copy")]   // classic face
    [InlineData("asset", 61, "asset-copy")]   // emote
    [InlineData("asset", 92, "background-copy")]
    [InlineData("asset", 88, null)]           // makeup
    [InlineData("bundle", 2, "bundle-copy")]
    [InlineData("bundle", 99, null)]
    public void PicksTheExistingCopyOp(string kind, int type, string? op) => Assert.Equal(op, RobloxCatalog.OpFor(kind, type).Op);

    [Fact]
    public void ReadsPricesAndLimiteds()
    {
        var helm = Card("""{"id":1365767,"itemType":"Asset","assetType":8,"name":"Valkyrie Helm","price":0,"lowestPrice":287656,"unitsAvailableForConsumption":0,"itemRestrictions":["Limited"],"totalQuantity":12523}""");
        Assert.Equal(("limited", 287656L, true, 12523L), (helm.Limited, helm.Price, helm.Resale, helm.Stock));
        var fresh = Card("""{"id":1,"itemType":"Asset","assetType":8,"name":"x","price":95,"lowestPrice":95,"unitsAvailableForConsumption":5,"itemRestrictions":["Collectible"],"totalQuantity":10}""");
        Assert.Equal((95L, false), (fresh.Price, fresh.Resale));
        Assert.Null(Card("""{"id":1,"itemType":"Asset","assetType":8,"name":"x","price":5,"priceStatus":"Off Sale"}""").Price);
        Assert.Equal(0, Card("""{"id":239,"itemType":"Bundle","bundleType":1,"name":"Woman","price":0,"priceStatus":"Free"}""").Price);
        Assert.True(RobloxCatalog.Wanted(helm, new(null, null, Sales: "limited"))); Assert.False(RobloxCatalog.Wanted(helm, new(null, null, Sales: "limitedu"))); Assert.True(RobloxCatalog.Wanted(helm, new(null, null, Sales: "limiteds")));
        Assert.False(RobloxCatalog.Wanted(helm with { ByRoblox = true }, new(null, null, MadeBy: "community")));
    }

    [Fact]
    public void FrontPageShowsEveryoneAndGoesOn()
    {
        var front = new RobloxCatalogQuery(null, null);
        Assert.Contains("taxonomy=", RobloxCatalog.SearchUrl(front)); Assert.DoesNotContain("category=", RobloxCatalog.SearchUrl(front));
        Assert.Equal("front:", RobloxCatalog.Next(front, null));
        Assert.Contains("minPrice=1&cursor=abc", RobloxCatalog.SearchUrl(front with { Cursor = "front:abc" }));
        Assert.Null(RobloxCatalog.Next(front with { Cursor = "front:abc" }, null));
        Assert.Null(RobloxCatalog.Next(front with { Keyword = "hat" }, null));
    }

    [Theory]
    [InlineData("from Roblox bundle 192 (5 items, 3 newly copied)", 192L)]
    [InlineData("from Roblox asset 192", null)]
    public void ReadsTheBundleIdFromTheAuditEntry(string details, long? id) => Assert.Equal(id, RobloxCatalog.BundleOf(details));
}
