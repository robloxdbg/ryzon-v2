using System.Text.Json;
using System.Text.Json.Nodes;

namespace Rbx.Api.Site;


public class PlatformConfig
{
    public IReadOnlyDictionary<string, JsonObject> Behaviors { get; }
    public IReadOnlyDictionary<string, JsonObject> Experiments { get; }
    
    public IReadOnlyList<string> ChatBlockedTerms { get; }
    
    public IReadOnlyList<long> SponsoredExperienceIds { get; }

    public sealed record CuratedGame(long Id, string? Badge);
    // The home page's curated row: its title, the line under it, and the games with their tile badges.
    public (string Title, string Description, IReadOnlyList<CuratedGame> Games) Curated { get; }

    public PlatformConfig(IConfiguration cfg)
    {
        var path = cfg["Platform:ConfigFile"] ?? Path.Combine(AppContext.BaseDirectory, "platform.json");
        var root = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path))?.AsObject() : null;
        Behaviors = Section(root, "behaviors");
        Experiments = Section(root, "experiments");
        SponsoredExperienceIds = root?["home"]?["sponsoredExperienceIds"] is JsonArray sp
            ? sp.Select(x => x?.GetValue<long>() ?? 0).Where(x => x > 0).Distinct().ToList() : [];
        var curated = root?["home"]?["curated"] as JsonObject;
        Curated = (curated?["title"]?.GetValue<string>() is { Length: > 0 } t ? t : "Standout Games", curated?["description"]?.GetValue<string>() ?? "",
            curated?["items"] is JsonArray items
                ? items.OfType<JsonObject>().Select(i => new CuratedGame(i["id"]?.GetValue<long>() ?? 0, i["badge"]?.GetValue<string>() is { Length: > 0 } b ? b : null))
                    .Where(i => i.Id > 0).DistinctBy(i => i.Id).ToList() : []);
        ChatBlockedTerms = root?["chat"]?["blockedTerms"] is JsonArray a
            ? a.Select(x => x?.GetValue<string>()?.Trim().ToLowerInvariant()).Where(x => !string.IsNullOrEmpty(x)).Select(x => x!).ToList() : [];
    }

    static Dictionary<string, JsonObject> Section(JsonObject? root, string name) =>
        root?[name] is JsonObject o ? o.Where(kv => kv.Value is JsonObject).ToDictionary(kv => kv.Key, kv => (JsonObject)kv.Value!.DeepClone()) : [];

    
    public JsonObject Layer(string name) => Experiments.TryGetValue(name, out var o) ? (JsonObject)o.DeepClone() : [];
}
