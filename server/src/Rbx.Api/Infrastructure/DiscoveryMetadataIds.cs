using System.Globalization;
using System.Text.Json;

namespace Rbx.Api.Infrastructure;

public static class DiscoveryMetadataIds
{
    const int Limit = 100;

    public static async Task<IReadOnlyList<long>> ReadAsync(HttpRequest request)
    {
        var ids = new HashSet<long>();
        void Take(string? text)
        {
            if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
                throw ApiException.BadRequest(1, "Universe IDs must be positive integers.");
            ids.Add(id);
            if (ids.Count > Limit) throw ApiException.BadRequest(1, "At most 100 universe IDs may be requested.");
        }
        void TakeValue(JsonElement value)
        {
            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number)) Take(number.ToString(CultureInfo.InvariantCulture));
            else if (value.ValueKind == JsonValueKind.String) Take(value.GetString());
            else throw ApiException.BadRequest(1, "Universe IDs must be positive integers.");
        }
        void Walk(JsonElement value)
        {
            if (value.ValueKind == JsonValueKind.Array) { foreach (var item in value.EnumerateArray()) Walk(item); return; }
            if (value.ValueKind != JsonValueKind.Object) return;
            var game = !value.TryGetProperty("contentType", out var type)
                || type.ValueKind == JsonValueKind.String && type.GetString() == "Game";
            foreach (var property in value.EnumerateObject())
            {
                if (game && (property.Name is "contentId" or "universeId")) TakeValue(property.Value);
                else if (property.Name == "universeIds")
                {
                    if (property.Value.ValueKind != JsonValueKind.Array) throw ApiException.BadRequest(1, "universeIds must be an array.");
                    foreach (var item in property.Value.EnumerateArray()) TakeValue(item);
                }
                else Walk(property.Value);
            }
        }
        foreach (var values in request.Query["universeIds"])
            foreach (var value in (values ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) Take(value);
        if (HttpMethods.IsPost(request.Method))
        {
            try
            {
                using var document = await JsonDocument.ParseAsync(request.Body, new JsonDocumentOptions { MaxDepth = 32 }, request.HttpContext.RequestAborted);
                if (document.RootElement.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array))
                    throw ApiException.BadRequest(1, "A metadata request must be an object or array.");
                Walk(document.RootElement);
            }
            catch (JsonException) { throw ApiException.BadRequest(1, "The metadata request is not valid JSON."); }
        }
        return ids.ToArray();
    }
}
