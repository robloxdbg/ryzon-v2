using System.Text.Json;

namespace Rbx.Api.Site;


public static class JsonIds
{
    public static long? Id(JsonElement x) => x.ValueKind switch
    {
        JsonValueKind.Number when x.TryGetInt64(out var n) => n,
        JsonValueKind.String when long.TryParse(x.GetString(), out var s) => s,
        _ => null,
    };

    
    public static List<long> Ids(JsonElement root, string prop, int max)
    {
        if (root.ValueKind != JsonValueKind.Object) return [];
        var a = root.EnumerateObject().FirstOrDefault(p => p.Name.Equals(prop, StringComparison.OrdinalIgnoreCase)).Value;
        return a.ValueKind == JsonValueKind.Array
            ? a.EnumerateArray().Select(Id).Where(x => x is not null).Select(x => x!.Value).Distinct().Take(max).ToList() : [];
    }
}
