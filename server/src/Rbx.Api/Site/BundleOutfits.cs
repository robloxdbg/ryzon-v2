using Rbx.Api.Data;
using System.Text.Json;

namespace Rbx.Api.Site;







public static class BundleOutfits
{
    public sealed record Definition(string AvatarType, string[]? BodyColor3s,
        double? Height, double? Width, double? Head, double? Depth, double? Proportion, double? BodyType);

    static readonly Dictionary<string, Definition> ByName = Load();

    static Dictionary<string, Definition> Load()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Site", "bundle-outfits.json");
        if (!File.Exists(path)) return [];
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var map = new Dictionary<string, Definition>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in doc.RootElement.EnumerateObject())
        {
            var v = p.Value;
            var colors = v.TryGetProperty("bodyColor3s", out var c) ? c.EnumerateArray().Select(x => x.GetString() ?? "").ToArray() : null;
            map[p.Name] = new Definition(v.TryGetProperty("avatarType", out var t) ? t.GetString() ?? "R15" : "R15", colors,
                Num(v, "height"), Num(v, "width"), Num(v, "head"), Num(v, "depth"), Num(v, "proportion"), Num(v, "bodyType"));
        }
        return map;
    }

    static double? Num(JsonElement v, string name)
    {
        if (!v.TryGetProperty("scale", out var s) || !s.TryGetProperty(name, out var x)) return null;
        return x.TryGetDouble(out var d) ? d : null;
    }

    public static void ApplyDefaultOutfit(UserOutfit outfit, JsonElement data)
    {
        if (data.TryGetProperty("playerAvatarType", out var type) && type.GetString() is "R6" or "R15") outfit.AvatarType = type.GetString()!;
        if (data.TryGetProperty("scale", out var scale) || data.TryGetProperty("scales", out scale)) {
            double Read(string key, double current) => scale.TryGetProperty(key, out var value) && value.TryGetDouble(out var n) && double.IsFinite(n) ? Math.Clamp(n, 0, 2) : current;
            outfit.Height = Read("height", outfit.Height); outfit.Width = Read("width", outfit.Width); outfit.Head = Read("head", outfit.Head); outfit.Depth = Read("depth", outfit.Depth);
            outfit.BodyType = Read("bodyType", outfit.BodyType); outfit.Proportion = Read("proportion", outfit.Proportion);
        }
        var names = new[] { "head", "torso", "rightArm", "leftArm", "rightLeg", "leftLeg" };
        if (data.TryGetProperty("bodyColors", out var colors))
            outfit.BodyColorIds = names.Select((name, index) => colors.TryGetProperty(name + "ColorId", out var value) && value.TryGetInt32(out var id) ? id : outfit.BodyColorIds[index]).ToArray();
        if (data.TryGetProperty("bodyColor3s", out var rgb)) {
            var values = names.Select(name => rgb.TryGetProperty(name + "Color3", out var value) ? value.GetString()?.TrimStart('#') : null).ToArray();
            if (values.All(v => v is { Length: 6 } && v.All(Uri.IsHexDigit))) outfit.BodyColor3s = values.Select(v => v!).ToArray();
        }
        else if (data.TryGetProperty("bodyColors", out _)) outfit.BodyColor3s = null;
    }

    public static Definition? Find(string name) => ByName.GetValueOrDefault(name);
}
