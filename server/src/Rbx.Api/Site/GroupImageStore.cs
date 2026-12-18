using System.Buffers.Binary;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace Rbx.Api.Site;






public class GroupImageStore(IConfiguration cfg)
{
    public const long MaxBytes = 5 * 1024 * 1024;
    const int MaxPerDay = 50;
    
    public static readonly (int W, int H)[] CoverSizes = [(720, 228), (1440, 456)];

    public string Dir => Path.Combine(cfg["Uploads:Dir"] ?? Path.Combine(AppContext.BaseDirectory, "uploads"), "group-images");

    public record Probe(string Extension, string ContentType, int Width, int Height);

    
    public static Probe? Inspect(ReadOnlySpan<byte> b)
    {
        
        if (b.Length >= 24 && b[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }) && b.Slice(12, 4).SequenceEqual("IHDR"u8))
        {
            var w = BinaryPrimitives.ReadInt32BigEndian(b.Slice(16, 4)); var h = BinaryPrimitives.ReadInt32BigEndian(b.Slice(20, 4));
            return w > 0 && h > 0 ? new Probe(".png", "image/png", w, h) : null;
        }
        
        if (b.Length >= 4 && b[0] == 0xFF && b[1] == 0xD8)
        {
            var i = 2;
            while (i + 9 < b.Length)
            {
                if (b[i] != 0xFF) return null;
                var marker = b[i + 1];
                if (marker == 0xD8 || marker is >= 0xD0 and <= 0xD7 || marker == 0x01) { i += 2; continue; }
                var len = BinaryPrimitives.ReadUInt16BigEndian(b.Slice(i + 2, 2));
                if (marker is >= 0xC0 and <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
                {
                    var h = BinaryPrimitives.ReadUInt16BigEndian(b.Slice(i + 5, 2)); var w = BinaryPrimitives.ReadUInt16BigEndian(b.Slice(i + 7, 2));
                    return w > 0 && h > 0 ? new Probe(".jpg", "image/jpeg", w, h) : null;
                }
                if (len < 2) return null;
                i += 2 + len;
            }
        }
        return null;
    }

    
    // Error codes are the ones Roblox's create/configure pages switch on: 15 icon invalid, 22 icon too large, 46 cover invalid.
    public static async Task<(byte[] Bytes, Probe Probe)> ReadAsync(IFormFile file, GroupImageKind kind)
    {
        var emblem = kind == GroupImageKind.Emblem;
        var label = emblem ? "Emblem" : "Cover photo";
        if (file.Length == 0 || file.Length > MaxBytes) throw ApiException.BadRequest(emblem ? 22 : 46, $"{label} must be an image of at most 5 MB.");
        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        await Decoding.WaitAsync();
        try { return Check(ms.ToArray(), kind); }
        finally { Decoding.Release(); }
    }

    public static (byte[] Bytes, Probe Probe) Check(byte[] bytes, GroupImageKind kind)
    {
        var emblem = kind == GroupImageKind.Emblem;
        const string label = "Emblem";
        var probe = Inspect(bytes) ?? throw ApiException.BadRequest(emblem ? 15 : 46, $"{(emblem ? "Emblem" : "Cover photo")} must be a PNG or JPEG image.");
        if (emblem) return Keep(bytes, probe, 22, label);
        return CoverSizes.Contains((probe.Width, probe.Height)) ? (bytes, probe) : FitCover(bytes, probe);
    }

    const long MaxPixels = 40_000_000;   // decompression-bomb guard before decoding (RGBA = 4 bytes/pixel), and for visitors' browsers
    // A 40-megapixel picture takes 160 MB while it is decoded, so only two are at a time.
    public static readonly SemaphoreSlim Decoding = new(2);

    // A picture served as uploaded: not too many pixels, and without a phone photo's EXIF (it holds the place it was taken).
    public static (byte[], Probe) Keep(byte[] bytes, Probe probe, int code, string label)
    {
        if ((long)probe.Width * probe.Height > MaxPixels) throw ApiException.BadRequest(code, $"{label} has too many pixels. Use an image of at most 8000x5000.");
        if (probe.Extension != ".jpg" || bytes.AsSpan().IndexOf("Exif\0\0"u8) < 0) return (bytes, probe);
        try
        {
            using var img = Image.Load<Rgba32>(new DecoderOptions { Configuration = new Configuration(new JpegConfigurationModule()), MaxFrames = 1 }, bytes);
            img.Mutate(c => c.AutoOrient());
            using var ms = new MemoryStream();
            img.SaveAsJpeg(ms, new JpegEncoder { Quality = 90, SkipMetadata = true });
            return (ms.ToArray(), probe with { Width = img.Width, Height = img.Height });
        }
        catch (Exception e) when (e is not ApiException)
        {
            throw ApiException.BadRequest(code, $"{label} isn't a valid image or is damaged. Upload a PNG or JPEG.");
        }
    }

    // The page asks for 720x228 or 1440x456 but people upload whatever they have: centre-crop to that shape and scale to 1440x456.
    static (byte[], Probe) FitCover(byte[] bytes, Probe probe)
    {
        if ((long)probe.Width * probe.Height > MaxPixels) throw ApiException.BadRequest(46, "Cover photo has too many pixels. Use an image of at most 8000x5000.");
        var (outW, outH) = CoverSizes[1];
        var png = probe.Extension == ".png";
        try
        {
            var opts = new DecoderOptions { Configuration = new Configuration(png ? new PngConfigurationModule() : new JpegConfigurationModule()), MaxFrames = 1 };
            using var img = Image.Load<Rgba32>(opts, bytes);
            img.Mutate(c => c.AutoOrient());
            int w = img.Width, h = img.Height;
            var (cw, ch) = (long)w * outH > (long)h * outW ? (Math.Max(1, (int)((long)h * outW / outH)), h) : (w, Math.Max(1, (int)((long)w * outH / outW)));
            img.Mutate(c => c.Crop(new Rectangle((w - cw) / 2, (h - ch) / 2, cw, ch)).Resize(outW, outH));
            using var ms = new MemoryStream();
            if (png) img.SaveAsPng(ms, new PngEncoder { SkipMetadata = true });
            else img.SaveAsJpeg(ms, new JpegEncoder { Quality = 90, SkipMetadata = true });
            return (ms.ToArray(), probe with { Width = outW, Height = outH });
        }
        catch (Exception e) when (e is not ApiException)
        {
            throw ApiException.BadRequest(46, "Cover photo isn't a valid image or is damaged. Upload a PNG or JPEG.");
        }
    }

    // Runs without a database: dotnet run a tiny harness, or call from a debugger. Throws on the first failure.
    public static void SelfCheck()
    {
        static void Ok(bool c, string what) { if (!c) throw new InvalidOperationException("GroupImageStore self-check failed: " + what); }
        static byte[] Make(int w, int h, bool png)
        {
            using var img = new Image<Rgba32>(w, h, new Rgba32(40, 160, 90));
            using var ms = new MemoryStream();
            if (png) img.SaveAsPng(ms); else img.SaveAsJpeg(ms);
            return ms.ToArray();
        }
        static int Code(Action a) { try { a(); return -1; } catch (ApiException e) { return e.Code; } }
        foreach (var png in new[] { true, false })
        {
            var exact = Make(720, 228, png);
            Ok(Check(exact, GroupImageKind.Cover).Bytes == exact, "exact cover size kept as uploaded");
            foreach (var (w, h) in new[] { (1024, 768), (3000, 400), (100, 2000), (1, 1) })
            {
                var (bytes, p) = Check(Make(w, h, png), GroupImageKind.Cover);
                var again = Inspect(bytes);
                Ok(p.Width == 1440 && p.Height == 456 && again is not null && again.Width == 1440 && again.Height == 456 && again.Extension == (png ? ".png" : ".jpg"), $"cover {w}x{h} png={png} fitted to 1440x456");
            }
            Ok(Check(Make(1024, 768, png), GroupImageKind.Emblem).Probe.Width == 1024, "emblem kept as uploaded");
        }
        Ok(Code(() => Check("GIF89a\x01\x00\x01\x00"u8.ToArray(), GroupImageKind.Emblem)) == 15, "gif emblem rejected with 15");
        Ok(Code(() => Check("RIFF....WEBPVP8 "u8.ToArray(), GroupImageKind.Cover)) == 46, "webp cover rejected with 46");
        var broken = Make(2000, 1000, true)[..200];   // valid header, truncated pixels
        Ok(Code(() => Check(broken, GroupImageKind.Cover)) == 46, "truncated cover rejected with 46");
    }

    
    public async Task<GroupImage> StoreAsync(AppDb db, long groupId, long userId, GroupImageKind kind, byte[] bytes, Probe probe)
    {
        // Every upload is kept for review, so without a limit one person could fill the disk.
        // shortcut: uploads sent together can pass it by a few, lock per uploader if that ever matters.
        var since = DateTime.UtcNow.AddDays(-1);
        if (await db.GroupImages.CountAsync(i => i.UploadedByUserId == userId && i.CreatedAt > since) >= MaxPerDay)
            throw ApiException.Conflict(kind == GroupImageKind.Emblem ? 22 : 46, "You have reached today's picture upload limit.");
        Directory.CreateDirectory(Dir);
        var name = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant() + probe.Extension;
        await File.WriteAllBytesAsync(Path.Combine(Dir, name), bytes);
        var img = new GroupImage { GroupId = groupId, Kind = kind, FileName = name, ContentType = probe.ContentType, Width = probe.Width, Height = probe.Height, UploadedByUserId = userId, Status = ReviewStatus.Pending };
        db.GroupImages.Add(img);
        return img;
    }

    
                                                                                                        
    public const long EmblemAssetBase = 6_000_000_000_000_000;
    const long CoverAssetBase = 7_000_000_000_000_000;
    const long CoverAssetEnd = 8_000_000_000_000_000;

    public static Task<long?> CoverAssetIdAsync(AppDb db, long groupId) =>
        db.GroupImages.AsNoTracking().Where(i => i.GroupId == groupId && i.Kind == GroupImageKind.Cover && i.Status == ReviewStatus.Approved)
            .OrderByDescending(i => i.ReviewedAt).ThenByDescending(i => i.Id)
            .Select(i => (long?)(i.Id + CoverAssetBase)).FirstOrDefaultAsync();

    public static async Task<Dictionary<long, string>> CoverThumbnailsAsync(AppDb db, IEnumerable<long> assetIds)
    {
        var requested = assetIds.Where(id => id > EmblemAssetBase && id < CoverAssetEnd).Distinct().ToList();
        var coverIds = requested.Where(id => id > CoverAssetBase).Select(id => id - CoverAssetBase).ToList();
        var emblemIds = requested.Where(id => id < CoverAssetBase).Select(id => id - EmblemAssetBase).ToList();
        if (requested.Count == 0) return [];
        var rows = await db.GroupImages.AsNoTracking().Where(i => i.Status == ReviewStatus.Approved
            && (i.Kind == GroupImageKind.Cover && coverIds.Contains(i.Id) || i.Kind == GroupImageKind.Emblem && emblemIds.Contains(i.Id)))
            .Select(i => new { i.Id, i.Kind, i.FileName }).ToListAsync();
        return rows.ToDictionary(i => i.Id + (i.Kind == GroupImageKind.Cover ? CoverAssetBase : EmblemAssetBase), i => "/group-images/" + i.FileName);
    }

    public static async Task<Dictionary<long, (string? Url, bool Pending)>> CurrentAsync(AppDb db, GroupImageKind kind, IEnumerable<long> groupIds)
    {
        var ids = groupIds.Distinct().ToList();
        if (ids.Count == 0) return [];
        var rows = await db.GroupImages.AsNoTracking().Where(x => ids.Contains(x.GroupId) && x.Kind == kind && x.Status != ReviewStatus.Rejected)
            .Select(x => new { x.GroupId, x.FileName, x.Status, x.ReviewedAt, x.Id }).ToListAsync();
        return ids.ToDictionary(id => id, id =>
        {
            var approved = rows.Where(r => r.GroupId == id && r.Status == ReviewStatus.Approved).OrderByDescending(r => r.ReviewedAt).ThenByDescending(r => r.Id).FirstOrDefault();
            return approved is not null ? ("/group-images/" + approved.FileName, false) : ((string?)null, rows.Any(r => r.GroupId == id));
        });
    }
}
