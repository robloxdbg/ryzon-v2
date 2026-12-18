using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

                                                                                                         
                                                                                                          
                                                                                                            
public partial class GameMediaStore(IConfiguration cfg)
{
    public const int MaxItems = 10;
    public const long AssetBase = 8_100_000_000_000_000;
    const long AssetEnd = 8_200_000_000_000_000;

    public string Dir => Path.Combine(cfg["Uploads:Dir"] ?? Path.Combine(AppContext.BaseDirectory, "uploads"), "game-media");

    public static string? ImageUrl(GameMedia m) => m.Kind switch
    {
        GameMediaKind.Image or GameMediaKind.Icon => "/game-media/" + m.FileName,
        GameMediaKind.YouTubeVideo => $"https://i.ytimg.com/vi/{m.VideoId}/hqdefault.jpg",
        _ => null,
    };

    public static long AssetId(GameMedia m) => AssetBase + m.Id;

    public static Task<List<GameMedia>> ForAsync(AppDb db, long experienceId) =>
        db.GameMedia.AsNoTracking().Where(m => m.ExperienceId == experienceId && m.Kind != GameMediaKind.Icon).OrderBy(m => m.Position).ThenBy(m => m.Id).ToListAsync();

    public static async Task<Dictionary<long, List<GameMedia>>> ForAsync(AppDb db, IEnumerable<long> experienceIds)
    {
        var ids = experienceIds.Distinct().ToList();
        if (ids.Count == 0) return [];
        var rows = (await db.GameMedia.AsNoTracking().Where(m => ids.Contains(m.ExperienceId) && m.Kind != GameMediaKind.Icon).OrderBy(m => m.Position).ThenBy(m => m.Id).ToListAsync())
            .ToLookup(r => r.ExperienceId);
        return ids.ToDictionary(id => id, id => rows[id].ToList());
    }

                                                                                
    public static async Task<Dictionary<long, string>> AssetThumbnailsAsync(AppDb db, IEnumerable<long> assetIds)
    {
        var ids = assetIds.Where(id => id > AssetBase && id < AssetEnd).Select(id => id - AssetBase).Distinct().ToList();
        if (ids.Count == 0) return [];
        var rows = await db.GameMedia.AsNoTracking().Where(m => ids.Contains(m.Id)).ToListAsync();
        return rows.ToDictionary(AssetId, m => ImageUrl(m)!);
    }

                                                                                                                  
    public static string? YouTubeId(string? input)
    {
        var s = (input ?? "").Trim();
        if (BareId().IsMatch(s)) return s;
        if (!Uri.TryCreate(s.Contains("://") ? s : "https://" + s, UriKind.Absolute, out var uri)) return null;
        var host = uri.Host.ToLowerInvariant();
        if (host.StartsWith("www.")) host = host[4..];
        if (host.StartsWith("m.")) host = host[2..];
        string? id = null;
        if (host == "youtu.be") id = uri.AbsolutePath.Trim('/').Split('/')[0];
        else if (host is "youtube.com" or "music.youtube.com" or "youtube-nocookie.com")
        {
            var parts = uri.AbsolutePath.Trim('/').Split('/');
            if (parts[0] == "watch")
                id = System.Web.HttpUtility.ParseQueryString(uri.Query)["v"];
            else if (parts.Length >= 2 && parts[0] is "embed" or "shorts" or "live" or "v")
                id = parts[1];
        }
        return id is not null && BareId().IsMatch(id) ? id : null;
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{11}$")]
    private static partial Regex BareId();

    public async Task<GameMedia> StoreImageAsync(AppDb db, long experienceId, long userId, IFormFile file, string? title)
    {
        if (file.Length == 0 || file.Length > GroupImageStore.MaxBytes) throw ApiException.BadRequest(41, "Thumbnails must be an image of at most 5 MB.");
        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        return await StoreImageAsync(db, experienceId, userId, ms.ToArray(), title);
    }

    /// <summary>Checks and re-encodes an image the way uploads are, writes it into the media folder and returns its file name
    /// (served at /game-media/&lt;name&gt;). Also used for game pass and developer product icons.</summary>
    public async Task<(string Name, string ContentType)> SaveImageAsync(byte[] bytes, string label)
    {
        if (bytes.Length == 0 || bytes.Length > GroupImageStore.MaxBytes) throw ApiException.BadRequest(41, $"{label} must be an image of at most 5 MB.");
        var probe = GroupImageStore.Inspect(bytes) ?? throw ApiException.BadRequest(42, $"{label} must be a PNG or JPEG image.");
        await GroupImageStore.Decoding.WaitAsync();
        try { (bytes, probe) = GroupImageStore.Keep(bytes, probe, 42, label); }
        finally { GroupImageStore.Decoding.Release(); }
        Directory.CreateDirectory(Dir);
        var name = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant() + probe.Extension;
        await File.WriteAllBytesAsync(Path.Combine(Dir, name), bytes);
        return (name, probe.ContentType);
    }

    public void DeleteFile(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Contains('/') || name.Contains('\\') || name.Contains("..")) return;
        try { File.Delete(Path.Combine(Dir, name)); } catch (IOException) { }
    }

    public async Task<GameMedia> StoreImageAsync(AppDb db, long experienceId, long userId, byte[] bytes, string? title)
    {
        var (name, type) = await SaveImageAsync(bytes, "The thumbnail");
        var m = new GameMedia
        {
            ExperienceId = experienceId, Kind = GameMediaKind.Image, FileName = name, ContentType = type,
            Title = Clip(title), UploadedByUserId = userId,
        };
        try { return await AddAsync(db, m); }
        catch { DeleteFile(m); throw; } // a refused upload must not stay on the disk
    }

    public async Task<GameMedia> AddVideoAsync(AppDb db, long experienceId, long userId, string? url, string? title)
    {
        var id = YouTubeId(url) ?? throw ApiException.BadRequest(43, "That is not a YouTube video link.");
        if (await db.GameMedia.AnyAsync(m => m.ExperienceId == experienceId && m.VideoId == id))
            throw ApiException.Conflict(44, "That video is already in the gallery.");
        return await AddAsync(db, new GameMedia
        {
            ExperienceId = experienceId, Kind = GameMediaKind.YouTubeVideo, VideoId = id, Title = Clip(title), UploadedByUserId = userId,
        });
    }

    // Experience id -> the uploaded icon's address, for those that have one.
    public static async Task<Dictionary<long, string>> IconsAsync(AppDb db, IEnumerable<long> experienceIds)
    {
        var ids = experienceIds.Distinct().ToList();
        if (ids.Count == 0) return [];
        var rows = await db.GameMedia.AsNoTracking().Where(m => ids.Contains(m.ExperienceId) && m.Kind == GameMediaKind.Icon).OrderBy(m => m.Id).ToListAsync();
        return rows.GroupBy(m => m.ExperienceId).ToDictionary(g => g.Key, g => ImageUrl(g.Last())!);
    }

    // The same for place ids (a game's icon is also asked for by its root place).
    public static async Task<Dictionary<long, string>> PlaceIconsAsync(AppDb db, IEnumerable<long> placeIds)
    {
        var ids = placeIds.Distinct().ToList();
        if (ids.Count == 0) return [];
        var games = await db.Experiences.AsNoTracking().Where(e => ids.Contains(e.RootPlaceId)).Select(e => new { e.Id, e.RootPlaceId }).ToListAsync();
        var icons = await IconsAsync(db, games.Select(g => g.Id));
        return games.Where(g => icons.ContainsKey(g.Id)).ToDictionary(g => g.RootPlaceId, g => icons[g.Id]);
    }

    public async Task SetIconAsync(AppDb db, long experienceId, long userId, IFormFile file)
    {
        if (file.Length == 0 || file.Length > GroupImageStore.MaxBytes) throw ApiException.BadRequest(41, "The icon must be an image of at most 5 MB.");
        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        await SetIconAsync(db, experienceId, userId, ms.ToArray());
    }

    public async Task SetIconAsync(AppDb db, long experienceId, long userId, byte[] bytes)
    {
        var (name, type) = await SaveImageAsync(bytes, "The icon");
        var old = await db.GameMedia.Where(m => m.ExperienceId == experienceId && m.Kind == GameMediaKind.Icon).ToListAsync();
        db.GameMedia.RemoveRange(old);
        db.GameMedia.Add(new GameMedia { ExperienceId = experienceId, Kind = GameMediaKind.Icon, FileName = name, ContentType = type, UploadedByUserId = userId });
        await db.SaveChangesAsync();
        foreach (var m in old) DeleteFile(m);
    }

    public async Task ClearIconAsync(AppDb db, long experienceId)
    {
        var old = await db.GameMedia.Where(m => m.ExperienceId == experienceId && m.Kind == GameMediaKind.Icon).ToListAsync();
        db.GameMedia.RemoveRange(old);
        await db.SaveChangesAsync();
        foreach (var m in old) DeleteFile(m);
    }

    static string Clip(string? s) { s = (s ?? "").Trim(); return s.Length > 100 ? s[..100] : s; }

    static async Task<GameMedia> AddAsync(AppDb db, GameMedia m)
    {
        // One at a time per experience, so thumbnails sent together cannot pass the limit.
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext('game-media'), hashtext({m.ExperienceId.ToString()}))");
        var existing = await db.GameMedia.Where(x => x.ExperienceId == m.ExperienceId && x.Kind != GameMediaKind.Icon).Select(x => (int?)x.Position).ToListAsync();
        if (existing.Count >= MaxItems) throw ApiException.Conflict(45, $"An experience can have at most {MaxItems} thumbnails.");
        m.Position = (existing.Max() ?? -1) + 1;
        db.GameMedia.Add(m);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return m;
    }

    public void DeleteFile(GameMedia m)
    {
        if (m.FileName is null) return;
        try { File.Delete(Path.Combine(Dir, m.FileName)); } catch (IOException) { }
    }
}
