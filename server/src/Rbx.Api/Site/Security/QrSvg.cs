using System.Text;

namespace Rbx.Api.Site.Security;

// A small QR encoder (byte mode, error correction M, versions 1-9 = up to 182 bytes) drawing an SVG, for the
// authenticator setup's otpauth:// link, so no outside QR service ever sees the secret. Follows ISO/IEC 18004 the
// way Project Nayuki's reference encoder does.
public static class QrSvg
{
    static readonly int[] EccPerBlock = [0, 10, 16, 26, 18, 24, 16, 18, 22, 22];
    static readonly int[] Blocks = [0, 1, 1, 1, 2, 2, 4, 4, 4, 5];

    public static string DataUri(string text) => "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(Svg(Encode(text))));

    public static string Svg(bool[,] m)
    {
        int n = m.GetLength(0), q = 4;
        var sb = new StringBuilder($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {n + 2 * q} {n + 2 * q}\" shape-rendering=\"crispEdges\"><rect width=\"100%\" height=\"100%\" fill=\"#fff\"/><path fill=\"#000\" d=\"");
        for (var y = 0; y < n; y++) for (var x = 0; x < n; x++) if (m[y, x]) sb.Append($"M{x + q},{y + q}h1v1h-1z");
        return sb.Append("\"/></svg>").ToString();
    }

    static int RawModules(int v)
    {
        var r = (16 * v + 128) * v + 64;
        if (v >= 2) { var a = v / 7 + 2; r -= (25 * a - 10) * a - 55; if (v >= 7) r -= 36; }
        return r;
    }

    static int DataCodewords(int v) => RawModules(v) / 8 - EccPerBlock[v] * Blocks[v];

    public static bool[,] Encode(string text)
    {
        var data = Encoding.UTF8.GetBytes(text);
        var ver = 1;
        while (ver <= 9 && 4 + 8 + data.Length * 8 > DataCodewords(ver) * 8) ver++;
        if (ver > 9) throw new ArgumentException("Text too long for the QR encoder.");

        var bits = new List<bool>();
        void Put(int val, int len) { for (var i = len - 1; i >= 0; i--) bits.Add(((val >> i) & 1) != 0); }
        Put(4, 4); Put(data.Length, 8);
        foreach (var b in data) Put(b, 8);
        var cap = DataCodewords(ver) * 8;
        Put(0, Math.Min(4, cap - bits.Count));
        Put(0, (8 - bits.Count % 8) % 8);
        for (var pad = 0xEC; bits.Count < cap; pad ^= 0xEC ^ 0x11) Put(pad, 8);
        var cw = new byte[bits.Count / 8];
        for (var i = 0; i < bits.Count; i++) if (bits[i]) cw[i >> 3] |= (byte)(1 << (7 - (i & 7)));

        var all = Interleave(cw, ver);
        var size = ver * 4 + 17;
        var mod = new bool[size, size]; var fn = new bool[size, size];
        void Set(int x, int y, bool dark) { mod[y, x] = dark; fn[y, x] = true; }

        for (var i = 0; i < size; i++) { Set(6, i, i % 2 == 0); Set(i, 6, i % 2 == 0); }
        foreach (var (cx, cy) in new[] { (3, 3), (size - 4, 3), (3, size - 4) })
            for (var dy = -4; dy <= 4; dy++) for (var dx = -4; dx <= 4; dx++)
            {
                int x = cx + dx, y = cy + dy, d = Math.Max(Math.Abs(dx), Math.Abs(dy));
                if (x >= 0 && x < size && y >= 0 && y < size) Set(x, y, d != 2 && d != 4);
            }
        var align = AlignPositions(ver, size);
        for (var i = 0; i < align.Count; i++) for (var j = 0; j < align.Count; j++)
        {
            if ((i == 0 && j == 0) || (i == 0 && j == align.Count - 1) || (i == align.Count - 1 && j == 0)) continue;
            for (var dy = -2; dy <= 2; dy++) for (var dx = -2; dx <= 2; dx++) Set(align[i] + dx, align[j] + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
        }
        Format(0, size, Set);
        if (ver >= 7)
        {
            var rem = ver;
            for (var i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
            var vb = ver << 12 | rem;
            for (var i = 0; i < 18; i++) { var bit = ((vb >> i) & 1) != 0; int a = size - 11 + i % 3, b = i / 3; Set(a, b, bit); Set(b, a, bit); }
        }

        var k = 0;
        for (var right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (var vert = 0; vert < size; vert++) for (var j = 0; j < 2; j++)
            {
                int x = right - j; var up = ((right + 1) & 2) == 0; int y = up ? size - 1 - vert : vert;
                if (!fn[y, x] && k < all.Length * 8) { mod[y, x] = ((all[k >> 3] >> (7 - (k & 7))) & 1) != 0; k++; }
            }
        }

        // Pick the mask with the lowest penalty (runs, 2x2 blocks, finder-like patterns, dark balance).
        bool[,]? best = null; var bestScore = int.MaxValue;
        for (var mask = 0; mask < 8; mask++)
        {
            var t = (bool[,])mod.Clone();
            for (var y = 0; y < size; y++) for (var x = 0; x < size; x++)
                if (!fn[y, x] && Invert(mask, x, y)) t[y, x] = !t[y, x];
            Format(mask, size, (x, y, d) => t[y, x] = d);
            var score = Penalty(t, size);
            if (score < bestScore) { bestScore = score; best = t; }
        }
        return best!;
    }

    static bool Invert(int mask, int x, int y) => mask switch
    {
        0 => (x + y) % 2 == 0, 1 => y % 2 == 0, 2 => x % 3 == 0, 3 => (x + y) % 3 == 0,
        4 => (x / 3 + y / 2) % 2 == 0, 5 => x * y % 2 + x * y % 3 == 0, 6 => (x * y % 2 + x * y % 3) % 2 == 0,
        _ => ((x + y) % 2 + x * y % 3) % 2 == 0,
    };

    static void Format(int mask, int size, Action<int, int, bool> set)
    {
        var data = 0 << 3 | mask; // error correction M = 00
        var rem = data;
        for (var i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
        var bits = (data << 10 | rem) ^ 0x5412;
        bool B(int i) => ((bits >> i) & 1) != 0;
        for (var i = 0; i <= 5; i++) set(8, i, B(i));
        set(8, 7, B(6)); set(8, 8, B(7)); set(7, 8, B(8));
        for (var i = 9; i < 15; i++) set(14 - i, 8, B(i));
        for (var i = 0; i < 8; i++) set(size - 1 - i, 8, B(i));
        for (var i = 8; i < 15; i++) set(8, size - 15 + i, B(i));
        set(8, size - 8, true);
    }

    static List<int> AlignPositions(int ver, int size)
    {
        if (ver == 1) return [];
        var n = ver / 7 + 2;
        var step = (ver * 8 + n * 3 + 5) / (n * 4 - 4) * 2;
        var r = new List<int> { 6 };
        for (var pos = size - 7; r.Count < n; pos -= step) r.Insert(1, pos);
        return r;
    }

    static byte[] Interleave(byte[] data, int ver)
    {
        int nb = Blocks[ver], ecc = EccPerBlock[ver], raw = RawModules(ver) / 8, shortCount = nb - raw % nb, shortLen = raw / nb;
        var div = Divisor(ecc);
        var blocks = new List<byte[]>();
        for (int i = 0, k = 0; i < nb; i++)
        {
            var len = shortLen - ecc + (i < shortCount ? 0 : 1);
            var dat = data[k..(k + len)]; k += len;
            var rem = Remainder(dat, div);
            var blk = new byte[shortLen + 1];
            dat.CopyTo(blk, 0);
            rem.CopyTo(blk, shortLen + 1 - ecc);
            blocks.Add(blk);
        }
        var result = new List<byte>();
        for (var i = 0; i < blocks[0].Length; i++)
            for (var j = 0; j < blocks.Count; j++)
                if (i != shortLen - ecc || j >= shortCount) result.Add(blocks[j][i]);
        return [.. result];
    }

    static byte Mul(int x, int y)
    {
        var z = 0;
        for (var i = 7; i >= 0; i--) { z = (z << 1) ^ ((z >> 7) * 0x11D); z ^= ((y >> i) & 1) * x; }
        return (byte)z;
    }

    static byte[] Divisor(int degree)
    {
        var r = new byte[degree]; r[degree - 1] = 1;
        var root = 1;
        for (var i = 0; i < degree; i++)
        {
            for (var j = 0; j < r.Length; j++) { r[j] = Mul(r[j], root); if (j + 1 < r.Length) r[j] ^= r[j + 1]; }
            root = Mul(root, 2);
        }
        return r;
    }

    static byte[] Remainder(byte[] data, byte[] div)
    {
        var r = new byte[div.Length];
        foreach (var b in data)
        {
            var f = b ^ r[0];
            Array.Copy(r, 1, r, 0, r.Length - 1); r[^1] = 0;
            for (var i = 0; i < r.Length; i++) r[i] ^= Mul(div[i], f);
        }
        return r;
    }

    static int Penalty(bool[,] m, int n)
    {
        var p = 0; var dark = 0;
        for (var a = 0; a < 2; a++)
            for (var i = 0; i < n; i++)
            {
                var run = 0; bool? last = null;
                for (var j = 0; j < n; j++)
                {
                    var c = a == 0 ? m[i, j] : m[j, i];
                    if (c == last) { run++; if (run == 5) p += 3; else if (run > 5) p++; }
                    else { run = 1; last = c; }
                    if (j + 10 < n + 1 && j <= n - 7)
                    {
                        bool At(int o) => a == 0 ? m[i, j + o] : m[j + o, i];
                        if (At(0) && !At(1) && At(2) && At(3) && At(4) && !At(5) && At(6)) p += 40;
                    }
                }
            }
        for (var y = 0; y < n; y++) for (var x = 0; x < n; x++)
        {
            if (m[y, x]) dark++;
            if (x < n - 1 && y < n - 1 && m[y, x] == m[y, x + 1] && m[y, x] == m[y + 1, x] && m[y, x] == m[y + 1, x + 1]) p += 3;
        }
        p += Math.Abs(dark * 20 - n * n * 10) / (n * n) * 10;
        return p;
    }
}
