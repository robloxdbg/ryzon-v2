using System.Reflection;
using System.Text;

namespace RyzonRCC.World.ServerLuau;

// Roblox 0.742's class tree and each class's own events, from Studio's Full-API-Dump.json (version-9b554450a0fc4e65),
// kept in ApiClasses.tsv. IsA walks the superclass chain; the prelude gets the same data to answer event members.
static class ApiClasses
{
    public static readonly Dictionary<string, string> Superclass = new(StringComparer.Ordinal);
    public static readonly Dictionary<string, string[]> Events = new(StringComparer.Ordinal);
    public static readonly Dictionary<string, List<(string Item, int Value)>> Enums = new(StringComparer.Ordinal);
    // Each class's own functions and callbacks (ApiFunctions.tsv), so a child named like a method another class has
    // is still reachable with a dot, as in Roblox.
    public static readonly Dictionary<string, string[]> Functions = new(StringComparer.Ordinal);
    // 0.742's service classes (ApiServices.tsv): game:GetService gives any of them, as on Roblox.
    public static readonly HashSet<string> Services = new(StringComparer.Ordinal);

    static ApiClasses()
    {
        foreach (var line in Lines("RyzonRCC.ApiEnums.tsv"))
        {
            var f = line.Split('	');
            Enums[f[0]] = f.Length > 1 && f[1].Length > 0
                ? f[1].Split(',').Select(p => p.Split('=')).Select(p => (p[0], int.Parse(p[1]))).ToList()
                : [];
        }
        foreach (var line in Lines("RyzonRCC.ApiServices.tsv")) Services.Add(line.Trim());
        foreach (var line in Lines("RyzonRCC.ApiFunctions.tsv"))
        {
            var f = line.Split('\t');
            Functions[f[0]] = f.Length > 1 && f[1].Length > 0 ? f[1].Split(',') : [];
        }
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("RyzonRCC.ApiClasses.tsv")
            ?? throw new FileNotFoundException("embedded ApiClasses.tsv missing");
        using var r = new StreamReader(s);
        while (r.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#') continue;
            var f = line.Split('\t');
            Superclass[f[0]] = f[1];
            Events[f[0]] = f.Length > 2 && f[2].Length > 0 ? f[2].Split(',') : [];
        }
    }

    static IEnumerable<string> Lines(string resource)
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)
            ?? throw new FileNotFoundException("embedded " + resource + " missing");
        using var r = new StreamReader(s);
        while (r.ReadLine() is { } line)
            if (line.Length > 0 && line[0] != '#') yield return line;
    }

    public static bool Known(string cls) => Superclass.ContainsKey(cls);

    public static bool IsA(string cls, string ancestor)
    {
        for (string? c = cls; c is not null && c != "<<<ROOT>>>"; c = Superclass.GetValueOrDefault(c))
            if (c == ancestor) return true;
        return false;
    }

    // local API_CLASSES = { Class = { "Superclass", "Event", ... }, ... } for the prelude.
    public static string LuauTable()
    {
        var sb = new StringBuilder("local API_CLASSES = { ");
        foreach (var (cls, super) in Superclass)
        {
            sb.Append("\t[\"").Append(cls).Append("\"] = { \"").Append(super).Append('"');
            foreach (var e in Events[cls]) sb.Append(", \"").Append(e).Append('"');
            sb.Append(" }, ");
        }
        sb.Append("} local API_ENUMS = { ");
        foreach (var (name, items) in Enums)
        {
            sb.Append("[\"").Append(name).Append("\"] = { ");
            foreach (var (item, value) in items) sb.Append("[\"").Append(item).Append("\"] = ").Append(value).Append(", ");
            sb.Append("}, ");
        }
        sb.Append("} local API_FUNCS = { ");
        foreach (var (cls, names) in Functions)
        {
            sb.Append("[\"").Append(cls).Append("\"] = { ");
            foreach (var n in names) sb.Append("[\"").Append(n).Append("\"] = true, ");
            sb.Append("}, ");
        }
        return sb.Append("} ").ToString(); // one line, so the prelude keeps its own line numbers
    }
}
