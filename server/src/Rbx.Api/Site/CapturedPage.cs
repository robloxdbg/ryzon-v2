using System.Collections.Concurrent;

namespace Rbx.Api.Site;





public static class CapturedPage
{
    record Templates(string Main, string Head, string Scripts, string PageTemplates, string LegacyPage);
    static readonly ConcurrentDictionary<string, Templates> Cache = new();

    public static string Compose(SiteShell shell, string shellHtml, string name, string internalPageName, string title,
        Func<string, string>? fillMain = null)
    {
        var t = Cache.GetOrAdd(name, n =>
        {
            string R(string f) => SiteRewrite.Html(File.ReadAllText(Path.Combine(shell.Root, n, f)));
            return new Templates(R("main.tpl.html"), R("head.tpl.html"), R("scripts.tpl.html"), R("templates.tpl.html"), R("legacy-page.tpl.html"));
        });
        var main = System.Text.RegularExpressions.Regex.Replace(t.Main, @"\[\[RBX:AD[A-Z]*\]\]", "");
        if (fillMain is not null) main = fillMain(main);
        var legacy = string.IsNullOrWhiteSpace(t.LegacyPage) ? null : t.LegacyPage;
        var html = SiteShell.WithMain(shellHtml, main, internalPageName, t.Head, t.Scripts, t.PageTemplates, legacyPage: legacy);
        return html.Replace("<title>Home - Roblox</title>", $"<title>{System.Net.WebUtility.HtmlEncode(title)}</title>");
    }
}
