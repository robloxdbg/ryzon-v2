using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Ryzon.Bootstrapper;

/// <summary>Rebrands the installed client: Roblox text in the localisation tables and the Roblox logo images.</summary>
public static class Branding
{
    const string Flag = ".ryzon-branded-v3";
    const string StockBundle = "47dd1637c9e588eaf0d5330df1fc4cf8380236af87efee519cf1e10c2124f935";
    const string PatchedBundle = "1827d0ea8d438d68611d37e74ca51a0d6e004cda3a5c68b8a127c54e699b24a6";
    const string PatchedChecksum = "f83ee08868d56ce57de2e870c658976430b48a9649c923d0bc8cd9272241f9dc37209811f7c6c260994cfca81744022862bb7c2e7ba015dc182c1ac86802137e";

    static readonly (string File, string Stock, string Ryzon)[] IconFonts =
    [
        ("BuilderIcons-Filled.ttf", "f0c2f6d3617f86a401569c6a0021050c53beb3f5c43b252b7fb6090ee0744a9f", "8fde46014b64bc377eb1b348a10c706097d53924e81d98052ace9cae036ca5e0"),
        ("BuilderIcons-Regular.ttf", "99de7afc8a06b5f585a75358f253073198d7549d47ea8c07d19264847d58f896", "0536fe264f29dc0af14ab8b46349c104d5b28c36d5443f7bf9134f4d117d92d3"),
    ];

    // Logo files (relative to the version folder). Wide images get the wordmark, squarer ones the mark.
    static readonly string[] Logos =
    [
        @"content\textures\loading\robloxlogo.png", @"content\textures\loading\robloxTilt.png", @"content\textures\loading\robloxTiltRed.png",
        @"content\textures\ui\RobloxNameIcon.png",
        @"content\textures\ui\ScreenshotHud\RobloxLogo.png", @"content\textures\ui\ScreenshotHud\RobloxLogo@2x.png", @"content\textures\ui\ScreenshotHud\RobloxLogo@3x.png",
        @"content\textures\ui\TopBar\coloredlogo.png", @"content\textures\ui\TopBar\coloredlogo@2x.png", @"content\textures\ui\TopBar\coloredlogo@3x.png",
        @"PlatformContent\pc\textures\ui\Shell\Icons\PlatformLogo.png", @"PlatformContent\pc\textures\ui\Shell\Icons\PlatformLogo@2x.png", @"PlatformContent\pc\textures\ui\Shell\Icons\PlatformLogo@3x.png",
        @"ExtraContent\textures\ui\InGameMenu\roblox_logo.png",
        @"ExtraContent\textures\ui\LuaApp\ExternalSite\roblox.png", @"ExtraContent\textures\ui\LuaApp\ExternalSite\roblox@2x.png", @"ExtraContent\textures\ui\LuaApp\ExternalSite\roblox@3x.png",
        @"ExtraContent\textures\ui\LuaApp\graphic\Auth\logo_white_1x.png",
    ];

    /// <summary>Idempotent; must run on the UI thread (it renders bitmaps).</summary>
    public static void Apply(bool force = false)
    {
        var root = Installer.VersionDir;
        var flag = Path.Combine(root, Flag);
        if (!force && File.Exists(flag)) return;
        try { Text(root); } catch { }
        try { Images(root); } catch { }
        try { Fonts(root); } catch (Exception e) { Patcher.Log("branding fonts: " + e.Message); }
        bool bundled;
        try { bundled = Bundle(root); } catch (Exception e) { bundled = false; Patcher.Log("branding bundle: " + e.Message); }
        if (!bundled) return;
        try { File.WriteAllText(flag, "1"); } catch { }
    }

    static void Text(string root)
    {
        foreach (var f in new[] { "CoreScriptLocalization.csv", "CoreScriptLocalizationTrimmed.csv" })
        {
            var path = Path.Combine(root, "ExtraContent", "translations", f);
            if (!File.Exists(path)) continue;
            var raw = File.ReadAllText(path, new UTF8Encoding(false));
            File.WriteAllText(path, RewriteCsv(raw), new UTF8Encoding(false));
        }
    }

    static string Swap(string s) => s.Replace("Roblox", "Ryzon").Replace("ROBLOX", "RYZON").Replace("罗布乐思", "Ryzon").Replace("羅布樂思", "Ryzon");

    /// <summary>Replaces brand names in every cell except the first column (the localisation key).</summary>
    static string RewriteCsv(string text)
    {
        var sb = new StringBuilder(text.Length);
        var cell = new StringBuilder();
        bool quoted = false; int column = 0;
        void Flush() { var c = cell.ToString(); sb.Append(column == 0 ? c : Swap(c)); cell.Clear(); }
        for (int i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (quoted) { cell.Append(ch); if (ch == '"') { if (i + 1 < text.Length && text[i + 1] == '"') cell.Append(text[++i]); else quoted = false; } continue; }
            if (ch == '"') { quoted = true; cell.Append(ch); }
            else if (ch == ',') { Flush(); sb.Append(','); column++; }
            else if (ch == '\n') { Flush(); sb.Append('\n'); column = 0; }
            else cell.Append(ch);
        }
        Flush();
        return sb.ToString();
    }

    static (int w, int h)? PngSize(string path)
    {
        using var s = File.OpenRead(path); var b = new byte[24];
        if (s.Read(b, 0, 24) < 24 || b[1] != 'P' || b[2] != 'N') return null;
        return ((b[16] << 24) | (b[17] << 16) | (b[18] << 8) | b[19], (b[20] << 24) | (b[21] << 16) | (b[22] << 8) | b[23]);
    }

    static void Images(string root)
    {
        var word = Load("Assets/wordmark.png"); var mark = Load("Assets/mark.png");
        foreach (var rel in Logos)
        {
            var path = Path.Combine(root, rel);
            if (!File.Exists(path) || PngSize(path) is not { } sz || sz.w < 8 || sz.h < 8) continue;
            var src = (double)sz.w / sz.h > 1.8 ? word : mark;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                double pad = 0.08, bw = sz.w * (1 - 2 * pad), bh = sz.h * (1 - 2 * pad);
                double scale = Math.Min(bw / src.PixelWidth, bh / src.PixelHeight);
                double dw = src.PixelWidth * scale, dh = src.PixelHeight * scale;
                RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.HighQuality);
                dc.DrawImage(src, new Rect((sz.w - dw) / 2, (sz.h - dh) / 2, dw, dh));
            }
            var rtb = new RenderTargetBitmap(sz.w, sz.h, 96, 96, PixelFormats.Pbgra32); rtb.Render(dv);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(rtb));
            using var o = File.Create(path); enc.Save(o);
        }
    }

    static string Sha256(string path)
    {
        using var s = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();
    }

    static void Replace(string path, byte[] data)
    {
        var tmp = path + ".new";
        File.WriteAllBytes(tmp, data);
        File.Move(tmp, path, true);
    }

    static bool Bundle(string root)
    {
        var dir = Path.Combine(root, "ExtraContent", "models", "InExperience");
        var file = Path.Combine(dir, "InExperience.rbxm");
        var sum = Path.Combine(dir, "InExperience_checksum");
        if (!File.Exists(file)) return true;
        var have = Sha256(file);
        if (have == PatchedBundle)
        {
            if (!File.Exists(sum) || File.ReadAllText(sum).Trim() != PatchedChecksum) Replace(sum, Encoding.ASCII.GetBytes(PatchedChecksum));
            return true;
        }
        if (have != StockBundle) { Patcher.Log("branding bundle: unknown build " + have + ", left as is"); return true; }
        byte[] data;
        using (var res = typeof(Branding).Assembly.GetManifestResourceStream("InExperience.rbxm"))
        {
            if (res is null) return true;
            data = new byte[res.Length];
            res.ReadExactly(data);
        }
        if (Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant() != PatchedBundle) { Patcher.Log("branding bundle: embedded copy is damaged"); return true; }
        var stock = file + ".stock";
        var oldSum = File.Exists(sum) ? File.ReadAllBytes(sum) : null;
        File.Copy(file, stock, true);
        try
        {
            Replace(file, data);
            Replace(sum, Encoding.ASCII.GetBytes(PatchedChecksum));
        }
        catch
        {
            try { File.Copy(stock, file, true); if (oldSum is not null) File.WriteAllBytes(sum, oldSum); } catch { }
            try { File.Delete(stock); } catch { }
            throw;
        }
        try { File.Delete(stock); } catch { }
        Patcher.Log("branding bundle: Unlimited FPS and translation rows patched in");
        return true;
    }

    static void Fonts(string root)
    {
        var dir = Path.Combine(root, "ExtraContent", "LuaPackages", "Packages", "_Index", "BuilderIcons", "BuilderIcons", "Font");
        foreach (var (name, stock, ryzon) in IconFonts)
        {
            var path = Path.Combine(dir, name);
            if (!File.Exists(path) || Sha256(path) != stock) continue;
            using var res = typeof(Branding).Assembly.GetManifestResourceStream(name);
            if (res is null) continue;
            var data = new byte[res.Length];
            res.ReadExactly(data);
            if (Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant() != ryzon) continue;
            Replace(path, data);
        }
    }

    static BitmapSource Load(string pack)
    {
        var b = new BitmapImage(new Uri("pack://application:,,,/" + pack)); b.Freeze(); return b;
    }
}
