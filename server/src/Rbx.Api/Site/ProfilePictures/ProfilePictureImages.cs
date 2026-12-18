using Rbx.Api.Infrastructure;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Gif;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace Rbx.Api.Site.ProfilePictures;

// Turns an uploaded file plus the editor's crop square (source pixels) into the stored picture. Pure: bytes in, bytes out,
// so the checks run without a database (ProfilePictureSelfCheck). The format is decided by the file's magic bytes and then
// decoded by a decoder for that one format only; the output is always re-encoded without metadata, so nothing of the
// upload but its pixels survives.
public static class ProfilePictureImages
{
    public const long StaticMaxBytes = 8L * 1024 * 1024, GifMaxBytes = 25L * 1024 * 1024;
    public const int StaticSize = 420, GifSize = 256;          // GIFs are smaller: every frame is held in memory
    public const int MaxSide = 8000, MaxGifSide = 2000, MaxFrames = 500;
    public const long MaxStaticPixels = 20_000_000, MaxGifPixels = 125_000_000;   // decompression-bomb guard: decoded RGBA is 4 bytes/pixel, so a GIF peaks near 500 MB + output

    public enum Format { Png, Jpeg, Gif }

    public record Result(bool Gif, byte[] Main, byte[] Still, Format Source, int Frames);

    public static Format? Sniff(ReadOnlySpan<byte> b) =>
        b.Length >= 8 && b[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }) ? Format.Png
        : b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF ? Format.Jpeg
        : b.Length >= 6 && (b[..6].SequenceEqual("GIF87a"u8) || b[..6].SequenceEqual("GIF89a"u8)) ? Format.Gif
        : null;

    public static string Extension(Format f) => f switch { Format.Png => "png", Format.Jpeg => "jpg", _ => "gif" };
    public static string ContentType(Format f) => f switch { Format.Png => "image/png", Format.Jpeg => "image/jpeg", _ => "image/gif" };

    static DecoderOptions Options(Format f) => new()
    {
        Configuration = new Configuration(f switch
        {
            Format.Png => new PngConfigurationModule(),
            Format.Jpeg => new JpegConfigurationModule(),
            _ => (IImageFormatConfigurationModule)new GifConfigurationModule(),
        }),
        MaxFrames = f == Format.Gif ? (uint)MaxFrames : 1u,
    };

    // Eligibility first (the cheapest check), then size, real format, dimensions, frames, crop.
    // customPfp/gifPfp: DonorPerks.CustomPfp/GifPfp (plain bools so the self-check compiles this file alone)
    public static Result Process(byte[] bytes, bool customPfp, bool gifPfp, double x, double y, double size)
    {
        if (!customPfp) throw ApiException.Forbidden(1, "Custom profile pictures are a donator perk ($10 or more).");
        if (bytes.Length == 0) throw ApiException.BadRequest(9, "Choose an image to upload.");
        var format = Sniff(bytes) ?? throw ApiException.BadRequest(3, "Upload a JPG, PNG or GIF image.");
        var gif = format == Format.Gif;
        if (gif && !gifPfp) throw ApiException.Forbidden(2, "Animated GIF profile pictures are a donator perk ($20 or more). JPG and PNG are available to you.");
        if (bytes.Length > (gif ? GifMaxBytes : StaticMaxBytes))
            throw ApiException.BadRequest(4, gif ? "GIFs can be at most 25 MB." : "JPG and PNG images can be at most 8 MB.");
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(size) || size < 1)
            throw ApiException.BadRequest(7, "The crop area is invalid.");

        var opts = Options(format);
        ImageInfo info;
        try { info = Image.Identify(opts, bytes); }
        catch (Exception) { throw Unreadable(); }
        var frames = gif ? Math.Max(1, info.FrameMetadataCollection.Count) : 1;
        if (info.Width < 1 || info.Height < 1 || info.Width > (gif ? MaxGifSide : MaxSide) || info.Height > (gif ? MaxGifSide : MaxSide))
            throw ApiException.BadRequest(5, $"The image is too large. The maximum is {(gif ? MaxGifSide : MaxSide)}×{(gif ? MaxGifSide : MaxSide)} pixels.");
        if (frames >= MaxFrames || (long)info.Width * info.Height * frames > (gif ? MaxGifPixels : MaxStaticPixels))
            throw ApiException.BadRequest(6, gif
                ? $"This GIF is {info.Width}×{info.Height} with {frames} frames. GIFs can have at most {MaxGifPixels / 1_000_000} million pixels across all frames (for example 1000×1000 with 125 frames) and fewer than {MaxFrames} frames. Try a shorter or smaller GIF."
                : $"The image can have at most {MaxStaticPixels / 1_000_000} million pixels.");

        Image<Rgba32> img;
        try { img = Image.Load<Rgba32>(opts, bytes); }
        catch (Exception) { throw Unreadable(); }
        using (img)
        {
            if (!gif) img.Mutate(c => c.AutoOrient());      // browsers show JPEGs EXIF-rotated, and the crop was made on that view
            var s = (int)Math.Clamp(Math.Round(size), 1, Math.Min(img.Width, img.Height));
            var rect = new Rectangle((int)Math.Clamp(Math.Round(x), 0, img.Width - s), (int)Math.Clamp(Math.Round(y), 0, img.Height - s), s, s);
            if (!gif)
            {
                img.Mutate(c => c.Crop(rect).Resize(StaticSize, StaticSize));
                var png = Png(img);
                return new Result(false, png, png, format, 1);
            }

            // Frame by frame, so only the source and the (small) output are in memory at once. Decoded GIF frames are full
            // canvases, so each output frame clears the previous one (RestoreToBackground) to keep transparency right.
            using var output = new Image<Rgba32>(GifSize, GifSize);
            output.Metadata.GetGifMetadata().RepeatCount = img.Metadata.GetGifMetadata().RepeatCount;
            for (var i = 0; i < img.Frames.Count; i++)
            {
                using var one = img.Frames.CloneFrame(i);
                one.Mutate(c => c.Crop(rect).Resize(GifSize, GifSize));
                var added = output.Frames.AddFrame(one.Frames.RootFrame);
                var meta = added.Metadata.GetGifMetadata();
                meta.FrameDelay = img.Frames[i].Metadata.GetGifMetadata().FrameDelay;
                meta.DisposalMethod = GifDisposalMethod.RestoreToBackground;
            }
            output.Frames.RemoveFrame(0);   // the blank frame the constructor made
            using var gifOut = new MemoryStream();
            // SkipMetadata would also drop the NETSCAPE loop block; the output is a fresh image, so it has no comments/XMP anyway
            output.Metadata.GetGifMetadata().Comments.Clear();
            output.SaveAsGif(gifOut, new GifEncoder { ColorTableMode = GifColorTableMode.Local });
            using var still = output.Frames.CloneFrame(0);
            return new Result(true, gifOut.ToArray(), Png(still), format, output.Frames.Count);
        }
    }

    static byte[] Png(Image img)
    {
        using var ms = new MemoryStream();
        img.SaveAsPng(ms, new PngEncoder { SkipMetadata = true });
        return ms.ToArray();
    }

    static ApiException Unreadable() => ApiException.BadRequest(3, "That file isn't a valid image or is damaged. Upload a JPG, PNG or GIF.");
}
