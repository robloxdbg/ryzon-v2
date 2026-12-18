namespace Rbx.Api.Infrastructure;

// A return URL that came from a request, kept only if it is a path on this site.
//
// "//evil.example" and "/\evil.example" leave the site, and browsers drop tabs and newlines from a URL before reading
// it, so "/<tab>/evil.example" becomes "//evil.example" too: any control character or space, and any backslash, is
// refused along with a second leading slash.
public static class SafeRedirect
{
    public static string? Local(string? url)
    {
        if (string.IsNullOrEmpty(url) || url[0] != '/') return null;
        foreach (var c in url) if (c <= ' ' || c == '\\' || c == '\x7f') return null;
        return url.Length > 1 && url[1] == '/' ? null : url;
    }
}
