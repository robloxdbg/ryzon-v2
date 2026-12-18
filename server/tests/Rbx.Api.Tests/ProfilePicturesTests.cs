using System.Text;
using Rbx.Api.Infrastructure;
using Rbx.Api.Site.ProfilePictures;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Gif;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace Rbx.Api.Tests;

// Reviewer tests for Site/ProfilePictures/ProfilePictureImages (pure: bytes in, bytes out).
public class ProfilePicturesTests
{
    static readonly Rgba32 Clear = new(0, 0, 0, 0), White = new(255, 255, 255), Red = new(255, 0, 0), Green = new(0, 200, 0), Blue = new(0, 0, 255);

    static ApiException Fails(byte[] b, bool pfp, bool gif, double x = 0, double y = 0, double size = 100) =>
        Assert.Throws<ApiException>(() => ProfilePictureImages.Process(b, pfp, gif, x, y, size));

    static byte[] Png(int w, int h)
    {
        using var img = new Image<Rgba32>(w, h, Red);
        using var ms = new MemoryStream(); img.SaveAsPng(ms); return ms.ToArray();
    }

    // 200x100 canvas: left 50 px transparent, white elsewhere, a 20x20 marker at x=100+20k per frame; delays 7/50/233 cs; loops forever.
    static readonly Rgba32[] Markers = [Red, Green, Blue];
    static readonly int[] Delays = [7, 50, 233];
    static byte[] AnimatedGif()
    {
        using var img = new Image<Rgba32>(200, 100);
        img.Metadata.GetGifMetadata().RepeatCount = 0;
        for (var k = 0; k < 3; k++)
        {
            using var f = new Image<Rgba32>(200, 100);
            f.ProcessPixelRows(a => { for (var y = 0; y < 100; y++) { var row = a.GetRowSpan(y); for (var x = 0; x < 200; x++) row[x] = x < 50 ? Clear : x >= 100 + 20 * k && x < 120 + 20 * k && y >= 40 && y < 60 ? Markers[k] : White; } });
            var added = img.Frames.AddFrame(f.Frames.RootFrame);
            var m = added.Metadata.GetGifMetadata(); m.FrameDelay = Delays[k]; m.DisposalMethod = GifDisposalMethod.RestoreToBackground;
        }
        img.Frames.RemoveFrame(0);
        img.Metadata.GetGifMetadata().Comments.Add("<html><script>alert(document.domain)</script></html>");
        using var ms = new MemoryStream(); img.SaveAsGif(ms); return ms.ToArray();
    }

    // A GIF whose header claims a w x h screen, with `frames` 1x1 frames (tiny file, huge decoded size).
    static byte[] SparseGif(int w, int h, int frames)
    {
        var b = new List<byte>(Encoding.ASCII.GetBytes("GIF89a")) { (byte)w, (byte)(w >> 8), (byte)h, (byte)(h >> 8), 0x80, 0, 0, 0, 0, 0, 255, 255, 255 };
        for (var i = 0; i < frames; i++)
            b.AddRange(new byte[] { 0x21, 0xF9, 4, 4, 2, 0, 0, 0, 0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0, 2, 2, 0x4C, 0x01, 0 });
        b.Add(0x3B);
        return b.ToArray();
    }

    [Fact]
    public void Tiers_AreEnforced()
    {
        Assert.Equal((403, 1), Code(Fails(Png(200, 200), pfp: false, gif: false)));
        Assert.Equal((403, 2), Code(Fails(AnimatedGif(), pfp: true, gif: false)));
        Assert.False(ProfilePictureImages.Process(Png(200, 200), true, false, 0, 0, 200).Gif);
    }

    [Fact]
    public void NonImages_AndBadFiles_AreRejected()
    {
        foreach (var b in new[]
        {
            Encoding.ASCII.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>"),
            Convert.FromBase64String("UklGRhoAAABXRUJQVlA4TA0AAAAvAAAAEAcQERGIiP4HAA=="),   // WebP
            Encoding.ASCII.GetBytes("<html><script>alert(1)</script></html>"),
        })
            Assert.Equal((400, 3), Code(Fails(b, true, true)));
        Assert.Equal(400, Fails([], true, true).Status);
        var png = Png(300, 300);
        Assert.Equal((400, 3), Code(Fails(png[..(png.Length / 2)], true, true)));
    }

    [Fact]
    public void Bombs_AreRejectedFromTheHeader()
    {
        // PNG header claiming 50000x50000 RGBA (10 GB decoded) with a CRC-correct IHDR
        var ihdr = new byte[] { 0x49, 0x48, 0x44, 0x52, 0, 0, 0xC3, 0x50, 0, 0, 0xC3, 0x50, 8, 6, 0, 0, 0 };
        var crc = ~ihdr.Aggregate(~0u, (c, x) => { c ^= x; for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; return c; });
        var bomb = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13 }.Concat(ihdr)
            .Concat(new[] { (byte)(crc >> 24), (byte)(crc >> 16), (byte)(crc >> 8), (byte)crc }).ToArray();
        Assert.Equal((400, 5), Code(Fails(bomb, true, true)));
        Assert.Equal((400, 5), Code(Fails(SparseGif(65535, 65535, 1), true, true)));
        // 2000x2000 screen x 40 frames = 160 M pixels composited, from a ~1 KB file
        Assert.Equal((400, 6), Code(Fails(SparseGif(2000, 2000, 40), true, true)));
        Assert.Equal((400, 6), Code(Fails(SparseGif(10, 10, ProfilePictureImages.MaxFrames), true, true)));
    }

    [Fact]
    public void Gif_SameCropOnEveryFrame_KeepsTimingLoopAndTransparency_DropsComments()
    {
        // crop x 25..125, y 0..100 of the 200x100 source
        var r = ProfilePictureImages.Process(AnimatedGif(), true, true, 25, 0, 100);
        Assert.True(r.Gif);
        Assert.DoesNotContain("<script", Encoding.Latin1.GetString(r.Main));
        using var o = Image.Load<Rgba32>(r.Main);
        Assert.Equal(3, o.Frames.Count);
        Assert.Equal(0, o.Metadata.GetGifMetadata().RepeatCount);
        Assert.Contains("NETSCAPE2.0", Encoding.Latin1.GetString(r.Main));
        var px = o.Width / 100.0;
        Rgba32 At(int f, int sx, int sy) => o.Frames[f][(int)((sx - 25 + 0.5) * px), (int)((sy + 0.5) * px)];
        for (var k = 0; k < 3; k++)
        {
            Assert.Equal(Delays[k], o.Frames[k].Metadata.GetGifMetadata().FrameDelay);
            Assert.True(At(k, 30, 50).A < 128, $"frame {k}: transparent strip lost");
            Assert.Equal(White, At(k, 90, 10));
            if (100 + 20 * k + 10 < 125) Assert.Equal(Markers[k], At(k, 100 + 20 * k + 10, 50));
            if (k > 0 && 100 + 20 * (k - 1) + 5 < 125) Assert.Equal(White, At(k, 100 + 20 * (k - 1) + 5, 50));   // previous frame's marker is gone
        }
        using var still = Image.Load<Rgba32>(r.Still);   // the app/Studio picture is a PNG of frame 1
        Assert.Equal(PngSig, r.Still[..8]);
    }

    static readonly byte[] PngSig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    [Fact]
    public void Static_CropIsExact_AndOutOfRangeCropIsClamped()
    {
        using var src = new Image<Rgba32>(400, 200);
        src.ProcessPixelRows(a => { for (var y = 0; y < 200; y++) { var row = a.GetRowSpan(y); for (var x = 0; x < 400; x++) row[x] = x < 300 ? Red : Blue; } });
        using var ms = new MemoryStream(); src.SaveAsJpeg(ms);
        var r = ProfilePictureImages.Process(ms.ToArray(), true, false, 200, 0, 200);   // x 200..400: half red, half blue
        using var o = Image.Load<Rgba32>(r.Main);
        Assert.Equal(PngSig, r.Main[..8]);
        Assert.True(o[o.Width / 4, o.Height / 2].R > 200 && o[o.Width / 4, o.Height / 2].B < 60);
        Assert.True(o[o.Width * 3 / 4, o.Height / 2].B > 200 && o[o.Width * 3 / 4, o.Height / 2].R < 60);
        ProfilePictureImages.Process(ms.ToArray(), true, false, -500, 9999, 1e9);   // clamped, not an exception
        Assert.Equal(400, Fails(ms.ToArray(), true, false, double.NaN, 0, 100).Status);
    }

    static (int, int) Code(ApiException e) => (e.Status, e.Code);
}
