namespace Rbx.Api.Infrastructure;

// Resolves a path that came from a request (a {**path} route value) under a fixed directory.
//
// Path.Combine(root, "/etc/passwd") is "/etc/passwd": a rooted second argument replaces the root, so a check for ".."
// alone lets "//opt/ryzon/api.env" read any file. Every handler that turns request input into a file path goes through
// Under, which refuses rooted paths, empty, "." and ".." segments, backslashes, colons and NULs, and then checks that the
// full path is still inside root.
public static class SafeFiles
{
    public static string? Under(string root, string? relative)
    {
        if (string.IsNullOrEmpty(relative) || Path.IsPathRooted(relative)) return null;
        if (relative.IndexOfAny(['\\', ':', '\0']) >= 0) return null;
        foreach (var seg in relative.Split('/'))
            if (seg is "" or "." or "..") return null;
        var full = Path.GetFullPath(Path.Combine(root, relative));
        var top = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return full.StartsWith(top, StringComparison.Ordinal) ? full : null;
    }
}
