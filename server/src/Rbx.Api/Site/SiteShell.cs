using System.Net;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;






public class SiteShell(IConfiguration cfg)
{
    // The shell comes from the build (pages/home/index.html, copied in by Rbx.Api.csproj) so every deploy updates it;
    // Pages:Root is only a fallback for builds that lack the copy.
    readonly Lazy<string> _home = new(() =>
    {
        var bundled = Path.Combine(AppContext.BaseDirectory, "Site", "shell", "home.html");
        var path = File.Exists(bundled) ? bundled : Path.Combine(cfg["Pages:Root"] ?? Path.Combine(AppContext.BaseDirectory, "pages"), "home", "index.html");
        return SiteRewrite.Html(File.ReadAllText(path));
    });

    public string Root => cfg["Pages:Root"] ?? Path.Combine(AppContext.BaseDirectory, "pages");

    
    public record Account(DateTime Created, bool HasVerifiedBadge, bool IsPremium);

    public async Task<Account> AccountAsync(Data.AppDb db, long userId)
    {
        var u = await db.Users.AsNoTracking().Where(x => x.Id == userId).Select(x => new { x.CreatedAt, x.HasVerifiedBadge }).SingleAsync();
        var premium = await db.PremiumMemberships.AnyAsync(p => p.UserId == userId && p.ExpiresAt > DateTime.UtcNow);
        return new Account(u.CreatedAt, u.HasVerifiedBadge, premium);
    }

    public string For(CurrentUser me, Account account)
    {
        static string B(bool v) => v ? "true" : "false";
        
        var html = _home.Value
            .Replace("data-isunder13=\"false\"", $"data-isunder13=\"{B(me.IsUnder13)}\"")
            .Replace("data-created=\"02/21/2020 20:39:49\"", $"data-created=\"{account.Created.ToUniversalTime().ToString("MM/dd/yyyy HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)}\"")
            .Replace("data-ispremiumuser=\"false\"", $"data-ispremiumuser=\"{B(account.IsPremium)}\"")
            .Replace("data-hasverifiedbadge=\"false\"", $"data-hasverifiedbadge=\"{B(account.HasVerifiedBadge)}\"")
            .Replace("1469678480", me.Id.ToString())
            .Replace("xiaomi8tcool", WebUtility.HtmlEncode(me.Username))
            .Replace("Zachy", WebUtility.HtmlEncode(me.DisplayName));
        return html;
    }

    
    
    
    
    
    
    
    public static string WithMain(string shell, string main, string pageName, string extraHead, string extraScripts, string? pageTemplates, string headStart = "", string? legacyPage = null)
    {
        if (legacyPage is not null)
        {
            var m = System.Text.RegularExpressions.Regex.Match(shell, @"<script[^>]*data-bundlename='page'[^>]*>\s*</script>");
            if (m.Success) shell = shell[..m.Index] + legacyPage + shell[(m.Index + m.Length)..];
        }
        var a = shell.IndexOf("<main", StringComparison.Ordinal);
        var b = shell.IndexOf("</main>", a, StringComparison.Ordinal) + "</main>".Length;
        var html = shell[..a] + main + shell[b..];
        if (pageTemplates is not null)
        {
            var ti = html.IndexOf("<div ng-modules=\"pageTemplateApp\">", StringComparison.Ordinal);
            var te = html.IndexOf("</div>", html.IndexOf("</script>", ti, StringComparison.Ordinal), StringComparison.Ordinal) + "</div>".Length;
            html = html[..ti] + pageTemplates + html[te..];
        }
        html = html.Replace("data-internal-page-name=\"Home\"", $"data-internal-page-name=\"{pageName}\"");
        html = html.Replace("</head>", extraHead + "</head>");
        if (headStart.Length > 0)
        {   
            var h = html.IndexOf("<head", StringComparison.Ordinal); h = html.IndexOf('>', h) + 1;
            html = html[..h] + headStart + html[h..];
        }
        
        
        var hs = html.IndexOf("data-bundlename=\"AvatarShopHomepageRecommendations\"", StringComparison.Ordinal);
        var he = html.IndexOf("data-bundlename=\"DynamicLocalizationResourceScript_Feature.GamePage\"", StringComparison.Ordinal);
        if (hs > 0 && he > hs)
        {
            hs = html.LastIndexOf("<link", hs, StringComparison.Ordinal);
            he = html.IndexOf("</script>", he, StringComparison.Ordinal) + "</script>".Length;
            return html[..hs] + extraScripts + html[he..];
        }
        var end = html.LastIndexOf("</body>", StringComparison.Ordinal);
        return html[..end] + extraScripts + html[end..];
    }
}
