using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace Rbx.Api.Site;

// Page add-ons: every *.css / *.js in Site/brand/addons/<page>/ (and addons/_all/) is linked before </body> of that page,
// so features extend a page by dropping files in their own folder. Files only change with a deploy (which also changes
// SiteRewrite.Stamp), so each page's tag list is built once per process.
public static partial class PageAddons
{
    public static string Root => Path.Combine(AppContext.BaseDirectory, "Site", "brand", "addons");
    static readonly ConcurrentDictionary<string, string> Tags = new();

    [GeneratedRegex(@"^(?:_all|[a-z0-9]+(?:-[a-z0-9]+)*)$")]
    public static partial Regex PageName();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_-]*(?:\.[A-Za-z0-9_-]+)*\.(css|js|svg|png|webp|woff2)\z")]
    public static partial Regex FileName();

    public static string Inject(string html, string page)
    {
        var tags = Tags.GetOrAdd(page, p => Build("_all") + (p == "_all" ? "" : Build(p)));
        if (tags.Length == 0) return html;
        var i = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        return i < 0 ? html + tags : html.Insert(i, tags);
    }

    static string Build(string page)
    {
        var dir = PageName().IsMatch(page) ? Path.Combine(Root, page) : null;
        if (dir is null || !Directory.Exists(dir)) return "";
        var files = Directory.EnumerateFiles(dir).Select(Path.GetFileName).Where(f => f is not null && FileName().IsMatch(f)).Order(StringComparer.Ordinal).ToList();
        string Url(string f) => $"/brand/addons/{page}/{f}?v={SiteRewrite.Stamp}";
        return string.Concat(files.Where(f => f!.EndsWith(".css")).Select(f => $"<link rel=\"stylesheet\" href=\"{Url(f!)}\">"))
             + string.Concat(files.Where(f => f!.EndsWith(".js")).Select(f => $"<script src=\"{Url(f!)}\" defer></script>"));
    }
}
