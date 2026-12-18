namespace Rbx.Api.Infrastructure;

             
                                                                                                            
                                                                                                                
                                                                                                            
              
public static class RyzonRcc
{
    public const string ExeName = "RyzonRCCService.exe";
    static readonly string BuildDir = Path.Combine("bin", "Release", "net8.0");

                                                                                   
    public static string? Root(IConfiguration config)
    {
        var configured = config["Rcc:Root"];
        if (!string.IsNullOrWhiteSpace(configured))
            return IsProject(configured) ? Path.GetFullPath(configured) : null;
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, "RyzonRCC");
                if (IsProject(candidate)) return candidate;
            }
        }
        return null;
    }

                                                                                                         
    public static string? Executable(IConfiguration config)
    {
        var root = Root(config);
        if (root is null) return null;
        var exe = Path.Combine(root, BuildDir, ExeName);
                                                                                                                 
        return File.Exists(exe) && File.Exists(Path.ChangeExtension(exe, ".dll")) ? exe : null;
    }

                                                                                                                     
    public static string? PublicKeyFile(IConfiguration config)
    {
        var root = Root(config);
        var file = root is null ? null : Path.Combine(root, "keys", "server.pub");
        return file is not null && File.Exists(file) ? file : null;
    }

                                                                   
    public static string Describe(IConfiguration config) =>
        Root(config) is { } root ? Path.Combine(root, BuildDir, ExeName)
        : string.IsNullOrWhiteSpace(config["Rcc:Root"]) ? "RyzonRCC (no RyzonRCC folder above the API)"
        : $"{config["Rcc:Root"]} (Rcc:Root is not a RyzonRCC project folder)";

    static bool IsProject(string dir) => File.Exists(Path.Combine(dir, "RyzonRCC.csproj"));
}
