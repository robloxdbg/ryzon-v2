using System.Collections.Concurrent;

namespace Rbx.Api.Infrastructure;

// A size cap for the caches that anonymous requests fill (the CDN proxy, the Creator Hub assets, Roblox assets).
// Each distinct URL those proxies are asked for is stored for good, so without a cap anyone could fill the disk by
// asking for many of them. Past the cap, responses are still served, just not stored.
public static class DiskBudget
{
    static readonly ConcurrentDictionary<string, long[]> Used = new();

    // Caches:<name>MaxMB in configuration, else the default.
    public static long Cap(IConfiguration cfg, string name, long defaultMb) => (cfg.GetValue<long?>($"Caches:{name}MaxMB") ?? defaultMb) * 1024 * 1024;

    // Reserves room for bytes more in dir; false when that would go over cap.
    public static bool TryReserve(string dir, long bytes, long cap)
    {
        var cell = Used.GetOrAdd(Path.GetFullPath(dir), Measure);
        if (Interlocked.Add(ref cell[0], bytes) <= cap) return true;
        Interlocked.Add(ref cell[0], -bytes);
        return false;
    }

    static long[] Measure(string dir)
    {
        long total = 0;
        try
        {
            if (Directory.Exists(dir))
                foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories))
                    try { total += f.Length; } catch (IOException) { }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return [total];
    }
}
