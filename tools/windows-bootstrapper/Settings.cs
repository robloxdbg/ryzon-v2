using System.IO;
using System.Text.Json;

namespace Ryzon.Bootstrapper;

public sealed class Settings
{
    // The client's server (ryzonx.xyz) and overlay settings are fixed by RyzonLauncher.exe, so there is nothing to choose here yet.

    // RYZON_ROOT moves the whole install elsewhere (used to test installs without touching the real one).
    public static string Dir => Environment.GetEnvironmentVariable("RYZON_ROOT") is { Length: > 0 } root ? root
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ryzon");
    static string FilePath => Path.Combine(Dir, "bootstrapper.json");

    public static Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new(); } catch { return new(); }
    }

    public void Save()
    {
        try { Directory.CreateDirectory(Dir); File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true })); } catch { }
    }
}
