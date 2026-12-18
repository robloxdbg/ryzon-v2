using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site.ProfilePictures;

// Donator profile pictures. A user has at most one "active" row; its picture replaces the rendered avatar headshot
// wherever a headshot is asked for (AvatarController.Avatar2d, PlatformController.ThumbnailBatch, HeadshotAsync callers).
// Statuses: active, replaced (a newer upload), cleared (the user went back to the avatar), removed (a moderator).
//
// Perk lapse policy: the row stays active but is shown only while the donor perk holds (checked on every lookup through
// Donors.PerksAsync). A refund that drops the total under $10 hides it; under $20 a GIF shows as its still PNG. If the
// perk comes back, the picture shows again. Worst-case delay after a refund: Ttl here + Donors' 30 s cache.
//
// Files: Uploads:Dir/profile-pictures/<hex>.png (static, or a GIF's first frame) and <hex>.gif, plus the original upload
// under originals/ for moderation. URLs are unique per upload, so immutable caching is safe; removed ones 404.
public static class ProfilePictures
{
    public const string Schema = """
        CREATE TABLE IF NOT EXISTS profile_pictures (
            "Id" bigserial PRIMARY KEY,
            "UserId" bigint NOT NULL REFERENCES users ("Id"),
            "File" text NOT NULL,
            "OriginalFile" text NOT NULL,
            "Kind" text NOT NULL CHECK ("Kind" IN ('static', 'gif')),
            "Status" text NOT NULL DEFAULT 'active' CHECK ("Status" IN ('active', 'replaced', 'cleared', 'removed')),
            "Bytes" bigint NOT NULL DEFAULT 0,
            "OriginalBytes" bigint NOT NULL DEFAULT 0,
            "CreatedAt" timestamp with time zone NOT NULL DEFAULT now(),
            "RemovedAt" timestamp with time zone NULL,
            "RemovedBy" bigint NULL,
            "RemovedReason" text NULL
        );
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_profile_pictures_active" ON profile_pictures ("UserId") WHERE "Status" = 'active';
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_profile_pictures_File" ON profile_pictures ("File");
        CREATE INDEX IF NOT EXISTS "IX_profile_pictures_Status_Id" ON profile_pictures ("Status", "Id" DESC);
        CREATE INDEX IF NOT EXISTS "IX_profile_pictures_UserId_CreatedAt" ON profile_pictures ("UserId", "CreatedAt" DESC);
        """;

    public static string Dir(IConfiguration cfg) => Path.Combine(cfg["Uploads:Dir"] ?? Path.Combine(AppContext.BaseDirectory, "uploads"), "profile-pictures");

    public record Active(long UserId, string File, string Kind);

    static readonly TimeSpan Ttl = TimeSpan.FromSeconds(60);
    static readonly ConcurrentDictionary<long, (DateTime At, string? File, bool Gif)> Cache = new();

    public static void Forget(long userId) => Cache.TryRemove(userId, out _);

    public static string Url(string file, bool gif) => $"/profile-pictures/{file}.{(gif ? "gif" : "png")}";

    /// <summary>The custom headshot URL of each user who has one that is currently shown. <paramref name="still"/>: always
    /// the PNG (the game client and Studio can't show GIFs).</summary>
    public static async Task<Dictionary<long, string>> HeadshotsAsync(AppDb db, IEnumerable<long> userIds, bool still)
    {
        var ids = userIds.Distinct().ToArray();
        if (ids.Length == 0) return [];
        var now = DateTime.UtcNow;
        var missing = ids.Where(id => !(Cache.TryGetValue(id, out var c) && now - c.At < Ttl)).ToArray();
        if (missing.Length > 0)
        {
            List<Active> rows;
            try
            {
                rows = await db.Database.SqlQuery<Active>($"""SELECT "UserId", "File", "Kind" FROM profile_pictures WHERE "Status" = 'active' AND "UserId" = ANY({missing})""").ToListAsync();
            }
            // shortcut: before the schema exists every headshot keeps rendering; remove once StartupSchema has run everywhere
            catch (Npgsql.PostgresException e) when (e.SqlState == "42P01") { return []; }
            if (Cache.Count > 100_000) Cache.Clear();
            var found = rows.ToDictionary(r => r.UserId);
            foreach (var id in missing) Cache[id] = found.TryGetValue(id, out var r) ? (now, r.File, r.Kind == "gif") : (now, null, false);
        }
        var result = new Dictionary<long, string>();
        foreach (var id in ids)
        {
            if (!Cache.TryGetValue(id, out var c) || c.File is null) continue;
            var perks = await Donors.PerksAsync(db, id);
            if (perks.CustomPfp) result[id] = Url(c.File, c.Gif && perks.GifPfp && !still);
        }
        return result;
    }

    public static async Task<string?> HeadshotAsync(AppDb db, long userId, bool still = false) =>
        (await HeadshotsAsync(db, [userId], still)).GetValueOrDefault(userId);
}
