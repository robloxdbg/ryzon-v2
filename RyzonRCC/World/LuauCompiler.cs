using System.Buffers.Binary;
using System.Diagnostics;
using System.Numerics;
using RyzonRCC.Transport;
using ZstdSharp;

namespace RyzonRCC.World;

             
                                                                                                    
                                                                                                               
              
public static class LuauCompiler
{
    static readonly Lazy<string?> Exe = new(FindExe);
    static readonly string CacheDir = Path.Combine(Path.GetTempPath(), "RyzonRCC-bytecode", "luau-0.742");

    public static bool Available => Exe.Value is not null;

                                                                                                                                                   
    public static void PrewarmBatch(IEnumerable<byte[]> sources)
    {
        if (Exe.Value is not { } exe) return;
        Directory.CreateDirectory(CacheDir);

        var pending = new List<(string Hash, string InPath, string LuacPath, string OutPath)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var src in sources)
        {
            var hash = Convert.ToHexString(Crypto.Blake2b(src, 16));
            if (!seen.Add(hash)) continue;
            var outPath = Path.Combine(CacheDir, hash + ".rsb1v7");
            if (File.Exists(outPath)) continue;
            var inPath = Path.Combine(CacheDir, hash + ".lua");
            var luacPath = Path.Combine(CacheDir, hash + ".luac");
            File.WriteAllBytes(inPath, src);
            pending.Add((hash, inPath, luacPath, outPath));
        }
        if (pending.Count == 0) return;

                                                                                                 
        foreach (var batch in pending.Chunk(100))
        {
            var psi = new ProcessStartInfo(exe) { RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (var item in batch)
            {
                psi.ArgumentList.Add(item.InPath);
                psi.ArgumentList.Add(item.LuacPath);
            }
            using var p = Process.Start(psi)!;
            var err = p.StandardError.ReadToEnd();
            p.WaitForExit();
            if (p.ExitCode != 0 && !string.IsNullOrWhiteSpace(err))
                Log.Warn($"LuauCompiler: batch warnings/errors: {err.Trim()}");
        }

        int ok = 0;
        foreach (var item in pending)
        {
            try { File.Delete(item.InPath); } catch { }
            if (!File.Exists(item.LuacPath)) continue;
            var luaucOut = File.ReadAllBytes(item.LuacPath);
            try { File.Delete(item.LuacPath); } catch { }
            if (luaucOut.Length <= 8) continue;
            File.WriteAllBytes(item.OutPath, WrapRsb1(luaucOut.AsSpan(8)));
            ok++;
        }
        Log.Info($"LuauCompiler: batch-compiled and signed {ok}/{pending.Count} scripts in one pass");
    }

                                                                                                                                                               
    public static byte[]? Compile(string name, byte[] source)
    {
        if (Exe.Value is not { } exe) return null;
        Directory.CreateDirectory(CacheDir);
        var hash = Convert.ToHexString(Crypto.Blake2b(source, 16));
        var outPath = Path.Combine(CacheDir, hash + ".rsb1v7");
        if (File.Exists(outPath)) return File.ReadAllBytes(outPath);

        var inPath = Path.Combine(CacheDir, hash + ".lua");
        var luacPath = Path.Combine(CacheDir, hash + ".luac");
        File.WriteAllBytes(inPath, source);
        var psi = new ProcessStartInfo(exe) { RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        psi.ArgumentList.Add(inPath);
        psi.ArgumentList.Add(luacPath);
        using var p = Process.Start(psi)!;
        var err = p.StandardError.ReadToEnd();
        p.WaitForExit();
        File.Delete(inPath);
        if (p.ExitCode != 0 || !File.Exists(luacPath))
        {
            Log.Warn($"LuauCompiler: {name} did not compile: {err.Trim()}");
            return null;
        }

        var luaucOut = File.ReadAllBytes(luacPath);
        File.Delete(luacPath);
        if (luaucOut.Length <= 8)
        {
            Log.Warn($"LuauCompiler: {name} produced empty bytecode");
            return null;
        }

                                                                                                    
        var result = WrapRsb1(luaucOut.AsSpan(8));
        File.WriteAllBytes(outPath, result);
        return result;
    }

    public static byte[] WrapRsb1(ReadOnlySpan<byte> signedBytecode)
    {
        using var comp = new Compressor(3);
        var compressed = comp.Wrap(signedBytecode);

        var buf = new byte[8 + compressed.Length];
        buf[0] = (byte)'R';
        buf[1] = (byte)'S';
        buf[2] = (byte)'B';
        buf[3] = (byte)'1';
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(4, 4), (uint)signedBytecode.Length);
        compressed.CopyTo(buf.AsSpan(8));

        uint h32 = XxHash32(buf, seed: 42);
        Span<byte> h = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(h, h32);
        for (int i = 0; i < buf.Length; i++)
            buf[i] ^= unchecked((byte)(h[i & 3] + i * 41));

        return buf;
    }

    static uint XxHash32(ReadOnlySpan<byte> data, uint seed)
    {
        const uint P1 = 2654435761u;
        const uint P2 = 2246822519u;
        const uint P3 = 3266489917u;
        const uint P4 = 668265263u;
        const uint P5 = 374761393u;

        int len = data.Length;
        int i = 0;
        uint h32;

        if (len >= 16)
        {
            uint v1 = seed + P1 + P2;
            uint v2 = seed + P2;
            uint v3 = seed;
            uint v4 = seed - P1;

            int limit = len - 16;
            while (i <= limit)
            {
                v1 = BitOperations.RotateLeft(v1 + BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(i, 4)) * P2, 13) * P1; i += 4;
                v2 = BitOperations.RotateLeft(v2 + BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(i, 4)) * P2, 13) * P1; i += 4;
                v3 = BitOperations.RotateLeft(v3 + BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(i, 4)) * P2, 13) * P1; i += 4;
                v4 = BitOperations.RotateLeft(v4 + BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(i, 4)) * P2, 13) * P1; i += 4;
            }

            h32 = BitOperations.RotateLeft(v1, 1) + BitOperations.RotateLeft(v2, 7) +
                  BitOperations.RotateLeft(v3, 12) + BitOperations.RotateLeft(v4, 18);
        }
        else
        {
            h32 = seed + P5;
        }

        h32 += (uint)len;

        while (i + 4 <= len)
        {
            h32 = BitOperations.RotateLeft(h32 + BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(i, 4)) * P3, 17) * P4;
            i += 4;
        }

        while (i < len)
        {
            h32 = BitOperations.RotateLeft(h32 + data[i] * P5, 11) * P1;
            i++;
        }

        h32 ^= h32 >> 15;
        h32 *= P2;
        h32 ^= h32 >> 13;
        h32 *= P3;
        h32 ^= h32 >> 16;
        return h32;
    }

    static string? FindExe()
    {
        var name = OperatingSystem.IsWindows() ? "ryzon-luauc.exe" : "ryzon-luauc";
        string[] candidates =
        [
            Path.Combine(AppContext.BaseDirectory, "tools", "luauc", name),
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "tools", "luauc", name),
            Path.Combine(Directory.GetCurrentDirectory(), "tools", "luauc", name),
        ];
        foreach (var c in candidates)
        {
            var full = Path.GetFullPath(c);
            if (File.Exists(full)) return full;
        }
        Log.Warn("LuauCompiler: tools/luauc/ryzon-luauc.exe not found (run tools\\luauc\\build.cmd); scripts are sent as source and the player will not run them");
        return null;
    }
}
