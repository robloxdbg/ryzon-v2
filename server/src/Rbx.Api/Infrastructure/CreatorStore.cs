using System.Text.Json;

namespace Rbx.Api.Infrastructure;

public class PlaceVersion { public int Number { get; set; } public long Bytes { get; set; } public long UserId { get; set; } public DateTime Created { get; set; } = DateTime.UtcNow; }
public class Product
{
    public long Id { get; set; } public string Name { get; set; } = ""; public string Description { get; set; } = "";
    public long Price { get; set; } public bool ForSale { get; set; } public DateTime Created { get; set; } = DateTime.UtcNow;
    /// <summary>The Roblox pass / product this was copied from (re-importing updates it instead of adding a second one).</summary>
    public long? SourceId { get; set; }
    /// <summary>The icon's image asset id; images copied from Roblox are approved on import (they already passed Roblox's review).</summary>
    public long? IconAssetId { get; set; } public bool IconApproved { get; set; }
    /// <summary>The icon picture in the game media folder (served at /game-media/&lt;file&gt;), uploaded or copied from Roblox.</summary>
    public string? IconFile { get; set; }
}
public class Ban { public long UserId { get; set; } public string Reason { get; set; } = ""; public DateTime Created { get; set; } = DateTime.UtcNow; public DateTime? Expires { get; set; } }
public class Activity { public long UserId { get; set; } public string Action { get; set; } = ""; public DateTime At { get; set; } = DateTime.UtcNow; }
public class SocialEntry { public string Title { get; set; } = ""; public string Url { get; set; } = ""; }

public class SubPlace { public long PlaceId { get; set; } public string Name { get; set; } = ""; public int Published { get; set; } public List<PlaceVersion> Versions { get; set; } = []; }
public class PrivateServer
{
    public long Id { get; set; } public long UniverseId { get; set; } public long PlaceId { get; set; } public long OwnerId { get; set; }
    public string Name { get; set; } = ""; public bool Active { get; set; } = true; public bool FriendsAllowed { get; set; }
    public List<long> Users { get; set; } = []; public Guid AccessCode { get; set; } = Guid.NewGuid(); public string LinkCode { get; set; } = "";
    public DateTime Created { get; set; } = DateTime.UtcNow;
}
public class SharedData { public long NextPrivateId { get; set; } = 1; public List<PrivateServer> PrivateServers { get; set; } = []; public Dictionary<long, long> SubPlaces { get; set; } = []; }


public class ExperienceData
{
    
    public int Published { get; set; }
    public List<PlaceVersion> Versions { get; set; } = [];
    public List<Product> GamePasses { get; set; } = [];
    public List<Product> DeveloperProducts { get; set; } = [];
    public List<Ban> Bans { get; set; } = [];
    public List<Activity> Activity { get; set; } = [];
    public List<SocialEntry> SocialLinks { get; set; } = [];
    public List<SubPlace> Places { get; set; } = [];
    
    public bool PrivateServers { get; set; }

    /// <summary>The Roblox place this experience copies (Fetch game assets): asset requests for this game ask Roblox as that place,
    /// which is what lets a copylocked game's own assets be downloaded.</summary>
    public long? RobloxPlaceId { get; set; }

    // What the home page's game tiles show besides the name, rating and players (HomeFeed): the promo line under the
    // tile ("• Update 5 out now"), the hover video, the maturity label, and the tags.
    public string? PromotionalText { get; set; }
    public long PreviewVideoAssetId { get; set; }
    public string ContentMaturity { get; set; } = "Minimal";
    public List<string> Tags { get; set; } = [];

    public bool IsBanned(long userId) => Bans.Any(b => b.UserId == userId && (b.Expires is null || b.Expires > DateTime.UtcNow));
}


public class CreatorStore(IConfiguration config)
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    readonly object _gate = new();

    public string Root => Path.GetFullPath(config["Uploads:Dir"] ?? Path.Combine(AppContext.BaseDirectory, "uploads"));
    string DataFile(long universeId) => Path.Combine(Root, "creator", universeId + ".json");
    public string PlaceFile(long universeId, int version) => Path.Combine(Root, "places", universeId.ToString(), $"v{version}.rbxlx");

    public string PlaceFile(long universeId, long subPlaceId, int version) => Path.Combine(Root, "places", universeId.ToString(), subPlaceId.ToString(), $"v{version}.rbxlx");

    string SharedFile => Path.Combine(Root, "creator", "shared.json");

    
    public SharedData Shared()
    {
        lock (_gate) return File.Exists(SharedFile) ? JsonSerializer.Deserialize<SharedData>(File.ReadAllText(SharedFile)) ?? new() : new();
    }

    public SharedData ChangeShared(Action<SharedData> change)
    {
        lock (_gate)
        {
            var data = Shared();
            change(data);
            Directory.CreateDirectory(Path.GetDirectoryName(SharedFile)!);
            File.WriteAllText(SharedFile + ".tmp", JsonSerializer.Serialize(data, Json));
            File.Move(SharedFile + ".tmp", SharedFile, true);
            return data;
        }
    }

    public ExperienceData Read(long universeId)
    {
        lock (_gate)
        {
            var path = DataFile(universeId);
            return File.Exists(path) ? JsonSerializer.Deserialize<ExperienceData>(File.ReadAllText(path)) ?? new() : new();
        }
    }

    
    public ExperienceData Change(long universeId, long userId, string? action, Action<ExperienceData> change)
    {
        lock (_gate)
        {
            var data = Read(universeId);
            change(data);
            if (action is not null)
            {
                data.Activity.Insert(0, new Activity { UserId = userId, Action = action });
                if (data.Activity.Count > 500) data.Activity.RemoveRange(500, data.Activity.Count - 500);
            }
            var path = DataFile(universeId);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(data, Json));
            File.Move(path + ".tmp", path, true);
            return data;
        }
    }
}
