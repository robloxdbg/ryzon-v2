namespace Rbx.Api.Catalog;





public static class Collectibles
{
    public static bool IsCollectible(Data.CatalogItem i) => i.Limited != Data.LimitedKind.None || i.TotalQuantity is not null;

    public static string IdFor(long itemId) => $"00000000-0000-4000-8000-{itemId:x12}";

    public static long? ItemIdFor(string? collectibleItemId)
    {
        if (string.IsNullOrWhiteSpace(collectibleItemId)) return null;
        var hex = collectibleItemId.Replace("-", "");
        return hex.Length == 32 && long.TryParse(hex[20..], System.Globalization.NumberStyles.HexNumber, null, out var id) ? id : null;
    }
}
