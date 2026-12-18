using System.Text.RegularExpressions;
using Rbx.Api.Controllers;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;







public static partial class ProfileBackgrounds
{
    public const int AssetType = 92;
    
    const long ImageIds = 8_000_000_000_000_000;
    public static long ImageAssetId(long backgroundId) => ImageIds + backgroundId;
    public static bool IsImageAsset(long id) => id > ImageIds && id < 9_000_000_000_000_000;

    public static string ImageContentType(string path)
    {
        Span<byte> header = stackalloc byte[12];
        using var file = File.OpenRead(path);
        if (file.ReadAtLeast(header, header.Length, false) < header.Length) return "application/octet-stream";
        if (header[..4].SequenceEqual(new byte[] { 0x89, 0x50, 0x4e, 0x47 })) return "image/png";
        if (header[0] == 0xff && header[1] == 0xd8) return "image/jpeg";
        if (header[..4].SequenceEqual("RIFF"u8) && header[8..].SequenceEqual("WEBP"u8)) return "image/webp";
        if (header[..4].SequenceEqual("GIF8"u8)) return "image/gif";
        return "application/octet-stream";
    }

    const int MaxImage = 12 * 1024 * 1024;

    // The Roblox engine (the phone app's native profile and avatar editor draw the background themselves) decodes PNG and
    // JPEG only, so a GIF background never shows there. For the engine an animated background is its first frame as a PNG,
    // made once and kept beside the picture; browsers still get the animation.
    public static bool IsEngine(HttpRequest request)
    {
        var agent = request.Headers.UserAgent.ToString();
        return (agent.Contains("RobloxApp/", StringComparison.OrdinalIgnoreCase) || agent.StartsWith("Roblox/", StringComparison.OrdinalIgnoreCase))
            && !request.Headers.ContainsKey("Sec-Fetch-Mode") && !request.Headers.ContainsKey("Referer");
    }

    static readonly SemaphoreSlim Still = new(1, 1);

    static bool IsGif(string path)
    {
        Span<byte> header = stackalloc byte[6];
        using var file = File.OpenRead(path);
        return file.ReadAtLeast(header, header.Length, false) == header.Length && (header.SequenceEqual("GIF87a"u8) || header.SequenceEqual("GIF89a"u8));
    }

    public static async Task<string> EngineFile(string path)
    {
        if (!IsGif(path)) return path;
        var folder = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(path)!)!, "asset-stills");
        var still = Path.Combine(folder, Path.GetFileName(path) + ".png");
        if (File.Exists(still) && File.GetLastWriteTimeUtc(still) >= File.GetLastWriteTimeUtc(path)) return still;
        if (new FileInfo(path).Length > MaxImage) return path;
        await Still.WaitAsync();
        try
        {
            if (File.Exists(still) && File.GetLastWriteTimeUtc(still) >= File.GetLastWriteTimeUtc(path)) return still;
            var options = new SixLabors.ImageSharp.Formats.DecoderOptions
            {
                Configuration = new SixLabors.ImageSharp.Configuration(new SixLabors.ImageSharp.Formats.Gif.GifConfigurationModule()), MaxFrames = 1,
            };
            var info = await SixLabors.ImageSharp.Image.IdentifyAsync(options, path);
            if (info.Width is < 1 or > 4096 || info.Height is < 1 or > 4096) return path;
            using var image = await SixLabors.ImageSharp.Image.LoadAsync<SixLabors.ImageSharp.PixelFormats.Rgba32>(options, path);
            Directory.CreateDirectory(folder);
            var temp = still + ".tmp";
            await using (var output = File.Create(temp))
                await image.SaveAsync(output, new SixLabors.ImageSharp.Formats.Png.PngEncoder());
            File.Move(temp, still, true);
            return still;
        }
        catch (Exception e) when (e is SixLabors.ImageSharp.ImageFormatException or IOException or NotSupportedException or UnauthorizedAccessException) { return path; }
        finally { Still.Release(); }
    }

    [GeneratedRegex(@"<string name=""Name"">ImageId</string>\s*<int(?:64)? name=""Value"">(\d+)</int")]
    private static partial Regex ImageId();

    public static async Task StoreAsync(HttpClient http, CreatorStore store, CatalogItem item, Func<long, Task<byte[]?>>? resolveOriginal = null)
    {
        var source = item.SourceAssetId ?? throw new InvalidOperationException("This item was not copied from Roblox.");
        var picture = (resolveOriginal is null ? null : await resolveOriginal(source)) ?? await FromAsset(http, source)
            ?? throw new InvalidOperationException($"Original image unavailable for background {source}.");
        var image = ImageAssetId(item.Id);
        var model = Model(item.Id);
        Directory.CreateDirectory(Path.GetDirectoryName(CreatorUploadController.FileOf(store, image))!);
        await File.WriteAllBytesAsync(CreatorUploadController.FileOf(store, image), picture);
        await File.WriteAllTextAsync(CreatorUploadController.FileOf(store, item.Id), model);
    }

    
    // The folder model a background item's file holds: it points at the background's picture.
    public static string Model(long itemId) => $"""
        <roblox version="4"><Item class="Folder" referent="RBX0"><Properties><string name="Name">AvatarBackground</string></Properties>
        <Item class="IntValue" referent="RBX1"><Properties><string name="Name">ImageId</string><int64 name="Value">{ImageAssetId(itemId)}</int64></Properties></Item></Item></roblox>
        """;

    // Whether bytes are a picture a creator may publish as a background: PNG, JPEG, WebP or GIF (animated GIF, APNG and
    // animated WebP play behind the avatar).
    public static string? PictureKind(byte[] b) =>
        b.Length < 12 ? null
        : b[0] == 0x89 && b[1] == 'P' && b[2] == 'N' && b[3] == 'G' ? "png"
        : b[0] == 0xff && b[1] == 0xd8 && b[2] == 0xff ? "jpg"
        : b[0] == 'G' && b[1] == 'I' && b[2] == 'F' && b[3] == '8' ? "gif"
        : b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P' ? "webp"
        : null;

    static async Task<byte[]?> FromAsset(HttpClient http, long id)
    {
        var model = await Asset(http, id);
        if (model is null) return null;
        var match = ImageId().Match(System.Text.Encoding.UTF8.GetString(model));
        if (!match.Success || !long.TryParse(match.Groups[1].Value, out var image)) return null;
        var bytes = await Asset(http, image);
        return bytes is not null && IsPicture(bytes) ? bytes : null;
    }

    static async Task<byte[]?> Asset(HttpClient http, long id)
    {
        try
        {
            using var answer = System.Text.Json.JsonDocument.Parse(await http.GetStringAsync($"https://assetdelivery.roblox.com/v2/assetId/{id}"));
            return answer.RootElement.TryGetProperty("locations", out var l) && l.GetArrayLength() > 0
                ? await Download(http, l[0].GetProperty("location").GetString()) : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { return null; }
    }

    static async Task<byte[]?> Download(HttpClient http, string? location)
    {
        if (!Uri.TryCreate(location, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps || !url.Host.EndsWith(".rbxcdn.com")) return null;
        var bytes = await http.GetByteArrayAsync(url);
        if (bytes.Length > 2 && bytes[0] == 0x1f && bytes[1] == 0x8b)
        {
            using var unpacked = new MemoryStream();
            using (var gzip = new System.IO.Compression.GZipStream(new MemoryStream(bytes), System.IO.Compression.CompressionMode.Decompress))
            {
                var buffer = new byte[81920]; int read;
                while ((read = await gzip.ReadAsync(buffer)) > 0) { unpacked.Write(buffer, 0, read); if (unpacked.Length > MaxImage) return null; }
            }
            bytes = unpacked.ToArray();
        }
        return bytes.Length <= MaxImage ? bytes : null;
    }

    static bool IsPicture(byte[] b) => b.Length > 8 && (b[0] == 0x89 && b[1] == 'P' || b[0] == 0xff && b[1] == 0xd8 || b[0] == 'R' && b[1] == 'I');
}
