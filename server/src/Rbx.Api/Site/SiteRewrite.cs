using System.Text;
using System.Text.RegularExpressions;

namespace Rbx.Api.Site;





public static partial class SiteRewrite
{
    // Roblox Help Center articles ("How to trade", appeals, gift cards...) describe Roblox, not Ryzon. They all go to
    // /help/..., which sends people to the Ryzon Discord (DiscordController.Help). Runs before ApiHost, which keeps
    // help.roblox.com as an external site.
    [GeneratedRegex(@"(?:https?:)?\\?/\\?/(?:en\.)?help\.roblox\.com(?![a-z0-9.-])(?:\\?/hc(?![a-z0-9-]))?(?:\\?/)?", RegexOptions.IgnoreCase)]
    private static partial Regex HelpCenter();

    [GeneratedRegex(@"(?:https?:)?(?<s>\\?/\\?/)(?:(?<h>[a-z0-9-]+)\.)?roblox\.com(?![a-z0-9.-])", RegexOptions.IgnoreCase)]
    private static partial Regex ApiHost();

    [GeneratedRegex(@"(?:https?:)?(?<s>\\?/\\?/)(?<h>js|css|static|images)\.rbxcdn\.com", RegexOptions.IgnoreCase)]
    private static partial Regex CdnHost();

    [GeneratedRegex(@"(?:https?:)?(?<s>\\?/\\?/)(?<h>www-assets|cms-media)\.roblox\.com", RegexOptions.IgnoreCase)]
    private static partial Regex RobloxStaticHost();

    
    [GeneratedRegex(@"(?<q>[""'])https?://(?<h>[a-z0-9-]+)\.\k<q>\.concat\((?<v>[A-Za-z_$][\w$]*(?:\(\))?(?:\.[A-Za-z_$][\w$]*)*)(?=[,)])", RegexOptions.IgnoreCase)]
    private static partial Regex ConcatHost();

    
    
    [GeneratedRegex(@"(?<q>[""'])https?://(?<h>[a-z0-9-]+)\.\k<q>\+(?<v>\([A-Za-z_$][\w$]*=[A-Za-z_$][\w$.]*\)|[A-Za-z_$][\w$.]*)", RegexOptions.IgnoreCase)]
    private static partial Regex PlusHost();

    
    [GeneratedRegex(@"(?:https?:)?(?<s>\\?/\\?/)apis\.rbxcdn\.com", RegexOptions.IgnoreCase)]
    private static partial Regex ApisCdnHost();

    [GeneratedRegex(@"new URL\((""""\.concat\(this\.baseUrl,""/e\.png""\))\)")]
    private static partial Regex EventStreamUrl();

    [GeneratedRegex(@"(\b(?:eF|em\(eF)|\b[A-Za-z$]{1,3})\(new URL\(e\)\)")]
    private static partial Regex CoreLibNewUrl();

    [GeneratedRegex(@"if\(!(?<a>[A-Za-z$]{1,3})\.some\(function\((?<t>[A-Za-z$]{1,3})\)\{return \k<t>\.startsWith\(""\.""\)\?(?<u>[A-Za-z$]{1,3})\.hostname")]
    private static partial Regex CoreLibAllowlist();

    [GeneratedRegex(@"!(?<f>[A-Za-z$]{1,3})\((?<r>[A-Za-z$]{1,3}),(?<u>[A-Za-z$]{1,3})\.protocol\)\)return (?<y>[A-Za-z$]{1,3})\(\{code:""ForbiddenScheme""")]
    private static partial Regex CoreLibScheme();

    [GeneratedRegex(@"(?<pre>\{key:""withPath"",value:function\((?<e>[A-Za-z$]{1,3})\)\{var (?<n>[A-Za-z$]{1,3})=[A-Za-z$]{1,3}\(this\.url\);return )\k<n>\.pathname=\k<e>,")]
    private static partial Regex CoreLibWithPath();

                                                                                                                        
                                                                                                                                          
    public static string LatePatches(string s)
    {
        s = CoreLibDowncastUrl().Replace(s, "(0,${n}.downcast)(new URL(${r},window.location.href))");
        s = CoreLibAllowlistArrow().Replace(s, "if(${u}.hostname!==window.location.hostname&&!${a}.some(${t}=>${t}.startsWith(\".\")?${u}.hostname");
        // Item/bundle pages don't load the 7.9 MB 3D viewer up front (Live2026Controller.Lazy3d); the thumbnail falls back to its stand-in.
        s = s.Replace("v=window.RobloxThumbnail3d,y=window.CoreUtilities", "v=window.RobloxThumbnail3d||window.RzLazy3d,y=window.CoreUtilities")
             .Replace("var e=nz.RobloxThumbnail3d,t=null==e?void 0:e.AnimatedThumbnail", "var e=nz.RobloxThumbnail3d||window.RzLazy3d,t=null==e?void 0:e.AnimatedThumbnail");
        s = s.Replace("New on Roblox", "New on Ryzon").Replace("Roblox Plus", "Ryzon Plus");
        s = s.Replace("Redeem Roblox", "Redeem Ryzon").Replace("Roblox Gift Card", "Ryzon Gift Card").Replace("Roblox Card", "Ryzon Card")
             .Replace("Roblox cards", "Ryzon cards").Replace("Roblox Codes", "Ryzon Codes");
        s = s.Replace(" Roblox Corporation. Roblox, the Roblox logo and Powering Imagination are among our registered and unregistered trademarks in the U.S. and other countries.",
                      " Ryzon. Not affiliated with, endorsed by or connected to Roblox Corporation.");
        s = s.Replace(" Roblox Corporation. All rights reserved.", " Ryzon. Not affiliated with Roblox Corporation.");
        return s;
    }

    [GeneratedRegex(@"\(0,(?<n>[A-Za-z$]{1,3})\.downcast\)\(new URL\((?<r>[A-Za-z$]{1,3})\)\)")]
    private static partial Regex CoreLibDowncastUrl();

    [GeneratedRegex(@"if\(!(?<a>[A-Za-z$]{1,3})\.some\((?<t>[A-Za-z$]{1,3})=>\k<t>\.startsWith\(""\.""\)\?(?<u>[A-Za-z$]{1,3})\.hostname")]
    private static partial Regex CoreLibAllowlistArrow();

    [GeneratedRegex(@"(?:https?:)?//[a-z0-9]+\.ingest(?:\.[a-z]+)?\.sentry\.io", RegexOptions.IgnoreCase)]
    private static partial Regex Sentry();

    
    [GeneratedRegex(@"""https://[0-9a-f]{16,}@(?:[a-z0-9]+\.ingest(?:\.[a-z]+)?\.sentry\.io|sentry[a-z0-9.-]*\.(?:rbxinfra|rbx)\.com)/\d+""", RegexOptions.IgnoreCase)]
    private static partial Regex SentryDsn();

    [GeneratedRegex(@"(?:https?:)?//c\.ns1p\.net", RegexOptions.IgnoreCase)]
    private static partial Regex Ns1p();

    
    
    [GeneratedRegex(@"""https://t""\.concat\(\([A-Za-z_$][\w$]*%8\)\.toString\(\),""\.rbxcdn\.com/""\)")]
    private static partial Regex Thumbnails3dHost();

    
                                                                                                                                 
    [GeneratedRegex(@"""https://""\.concat\(([A-Za-z_$][\w$]*),""\.""\)\.concat\(Roblox\.EnvironmentUrls\.domain\)")]
    private static partial Regex RuntimeServiceHost();

    [GeneratedRegex(@"<script\b[^>]*\bsrc=""[^""]*px-cloud\.net[^""]*""[^>]*>\s*</script>", RegexOptions.IgnoreCase)]
    private static partial Regex BotSensor();

    // Roblox's third-party beacons: the NS1 RUM loader (it assembles its host from fragments, so the host rule can't catch it)
    // and the Google Tag Manager loader for Roblox's GA property. The inline gtag() stub stays; without the loader it sends nothing.
    [GeneratedRegex(@"<script\b[^>]*>(?:(?!</script>).)*__nspid(?:(?!</script>).)*</script>|<script\b[^>]*\bsrc=['""][^'""]*googletagmanager\.com/[^'""]*['""][^>]*>\s*</script>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Beacons();

    [GeneratedRegex(@"(?:https?:)?//cdn\.foundation\.roblox\.com/current/fonts/(?:[a-z0-9-]+/)?", RegexOptions.IgnoreCase)]
    private static partial Regex FontHost();

    [GeneratedRegex(@"return""https://create\.""\.concat\([\w$]+\.includes\([\w$]+\)\?""roblox\.com"":[\w$]+,""/""\)")]
    private static partial Regex CreateLink();


    static readonly string[] DeferredCss = { "SearchLandingPage", "ItemPurchaseUpsell", "ItemPurchase", "Challenge", "CaptchaCore",
        "EmailVerifyCodeModal", "VerificationUpsell", "AccountSwitcher", "IdVerification", "AccessManagementUpsellV2",
        "AccessManagementUpsell", "GameLaunch", "SendrNotificationStream", "UserAgreementsChecker", "PromptsOrchestrator",
        "AccountSecurityPrompt", "HomePageUpsellCard", "CookieBannerV3" };

    static string DeferCss(string html) => Regex.Replace(html, "<link\\b[^>]*>", m =>
    {
        var tag = m.Value;
        if (!tag.Contains("stylesheet", StringComparison.OrdinalIgnoreCase)) return tag;
        if (tag.Contains("media=", StringComparison.OrdinalIgnoreCase)) return tag;
        var href = Regex.Match(tag, "href=\"([^\"]+)\"").Groups[1].Value;
        if (!DeferredCss.Any(n => href.Contains("-" + n + ".css", StringComparison.Ordinal))) return tag;
        var selfClosing = tag.EndsWith("/>", StringComparison.Ordinal);
        var head = tag[..^2].TrimEnd();
        return head + " media=\"print\" onload=\"this.media='all'\"" + (selfClosing ? "/>" : ">");
    });

    public static string Text(string s)
    {
        s = HelpCenter().Replace(s, "/help/");
                                                                                
                                                                                 
        s = s.Replace("data:image/svg+xml;base64,PHN2ZyB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciIHdpZHRoPSI1NiIgaGVpZ2h0PSI1NiIgZmlsbD0ibm9uZSIgdmlld0JveD0iMCAwIDU2IDU2Ij48cGF0aCBmaWxsPSIjMzkzYjNkIiBkPSJNMTEuNjc2IDAgMCA0NC4xNjYgNDMuNTc3IDU2bDExLjY3Ni00NC4xNjZ6bTIwLjQwOSAzNS44MjctMTIuMTc3LTMuMzA4IDMuMjY0LTEyLjM0MiAxMi4xODIgMy4zMDh6Ii8+PC9zdmc+", "/brand/system-mark-black.png");
        s = s.Replace("data:image/svg+xml;base64,PHN2ZyB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciIHdpZHRoPSI1NiIgaGVpZ2h0PSI1NiIgZmlsbD0ibm9uZSIgdmlld0JveD0iMCAwIDU2IDU2Ij48cGF0aCBmaWxsPSIjZmZmIiBkPSJNMTEuNjc2IDAgMCA0NC4xNjYgNDMuNTc3IDU2bDExLjY3Ni00NC4xNjZ6bTIwLjQwOSAzNS44MjctMTIuMTc3LTMuMzA4IDMuMjY0LTEyLjM0MiAxMi4xODIgMy4zMDh6Ii8+PC9zdmc+", "/brand/system-mark-white.png");
        s = s.Replace("I=_>0?\"Plus \".concat(String(_)):\"Roblox Plus\"", "I=_===2000?\"Boost Plus\":\"Ryzon Plus\"");
        s = s.Replace("p=a>0?E6:E5", "p=a===2000?[E5[0],E6[1]]:[E6[1]]");
        s = s.Replace("L=A?p(\"Action.TryItForFree\"):p(\"Action.PricePerMonth\",{price:k,periodType:Sr(a.periodType)})", "L=\"Claim monthly reward\"");
        s = s.Replace("New on Roblox", "New on Ryzon");
        s = BotSensor().Replace(s, "");
        s = Beacons().Replace(s, "");
        s = FontHost().Replace(s, "/brand/fonts/");
                                                                                                                         
        s = s.Replace(" Roblox Corporation. Roblox, the Roblox logo and Powering Imagination are among our registered and unregistered trademarks in the U.S. and other countries.",
                      " Ryzon. Not affiliated with, endorsed by or connected to Roblox Corporation.");
        s = s.Replace(" Roblox Corporation. All rights reserved.", " Ryzon. Not affiliated with Roblox Corporation.");
        s = s.Replace("Roblox Plus", "Ryzon Plus");
        s = s.Replace("Redeem Roblox", "Redeem Ryzon").Replace("Roblox Gift Card", "Ryzon Gift Card").Replace("Roblox Card", "Ryzon Card")
             .Replace("Roblox cards", "Ryzon cards").Replace("Roblox Codes", "Ryzon Codes");
        s = CreateLink().Replace(s, "return\"/creator-hub\""); 
        s = RuntimeServiceHost().Replace(s, "\"/_h/\".concat($1)");
                                                                                             
        s = s.Replace("i=new URL(r);return\"POST\"!==n.method&&\"PATCH\"!==n.method", "i=new URL(r,location.href);return\"POST\"!==n.method&&\"PATCH\"!==n.method");
        
        s = s.Replace("\"roblox-player\"", "\"ryzonx-player\"");
        s = Ns1p().Replace(s, "/_h/ns1p"); 
        s = SentryDsn().Replace(s, "\"\""); 
        
        
        s = s.Replace("shouldShowUpsell:!c,isOutOfTrades", "shouldShowUpsell:!1,isOutOfTrades");
        s = Sentry().Replace(s, "/_h/sentry");
        s = ConcatHost().Replace(s, m => $"{m.Groups["q"].Value}{HostPath(m.Groups["h"].Value)}{m.Groups["q"].Value}.concat(\"\"");
        s = PlusHost().Replace(s, m => $"{m.Groups["q"].Value}{HostPath(m.Groups["h"].Value)}{m.Groups["q"].Value}+(({m.Groups["v"].Value}),\"\")");
        
        s = s.Replace("location.protocol+\"//\"+window.location.hostname", "location.protocol+\"//\"+window.location.host");
        s = s.Replace(".concat(window.location.protocol,\"//\").concat(window.location.hostname)", ".concat(window.location.protocol,\"//\").concat(window.location.host)");
        
        s = s.Replace(":\"People You May Know\"", ":\"People You Should Add\"");
        
        
        
        s = Thumbnails3dHost().Replace(s, "\"/thumbs/3d/\"");
        
        s = EventStreamUrl().Replace(s, "new URL($1,window.location.href)");
        
        
        s = CoreLibNewUrl().Replace(s, "$1(new URL(e,window.location.href))");
        
        
        s = s.Replace("{key:\"new\",value:function(e,n){return e.port=\"\",new t(e,n)}",
                      "{key:\"new\",value:function(e,n){return e.hostname!==window.location.hostname&&(e.port=\"\"),new t(e,n)}");
        s = CoreLibWithPath().Replace(s, m => $"{m.Groups["pre"].Value}{m.Groups["n"].Value}.pathname=((/^\\/_h\\/[^/]+/.exec({m.Groups["n"].Value}.pathname)||[\"\"])[0])+{m.Groups["e"].Value},");
        s = CoreLibScheme().Replace(s, "!(${u}.protocol===window.location.protocol||${f}(${r},${u}.protocol)))return ${y}({code:\"ForbiddenScheme\"");
        s = LatePatches(s);
        s = CoreLibAllowlist().Replace(s, "if(${u}.hostname!==window.location.hostname&&!${a}.some(function(${t}){return ${t}.startsWith(\".\")?${u}.hostname");
        s = ApisCdnHost().Replace(s, m => Prefix(m, "/_h/apis"));
        s = CdnHost().Replace(s, m => Prefix(m, "/cdn/" + m.Groups["h"].Value.ToLowerInvariant()));
        s = RobloxStaticHost().Replace(s, m => Prefix(m, "/cdn/" + m.Groups["h"].Value.ToLowerInvariant())); 
        
        
        return ApiHost().Replace(s, m =>
        {
            if (!m.Groups["h"].Success || m.Groups["h"].Value.Equals("www", StringComparison.OrdinalIgnoreCase)) return "";
            var h = m.Groups["h"].Value.ToLowerInvariant();
            return ExternalSites.Contains(h) ? m.Value : Prefix(m, "/_h/" + h); 
        });
    }

    
    
    
    
    // The ?v= on /cdn and /brand references, which lets browsers and Cloudflare keep those files for good. It names the
    // build (the assembly and the /brand files shipped with it), not the start time, so a restart keeps every cache warm
    // and only a deploy that changes something sends users new URLs.
    public static readonly string Stamp = BuildStamp();

    static string BuildStamp()
    {
        using var sha = System.Security.Cryptography.SHA256.Create();
        void Add(string text) { var b = System.Text.Encoding.UTF8.GetBytes(text + "\n"); sha.TransformBlock(b, 0, b.Length, null, 0); }
        Add(typeof(SiteRewrite).Assembly.ManifestModule.ModuleVersionId.ToString());
        var brand = Path.Combine(AppContext.BaseDirectory, "Site", "brand");
        if (Directory.Exists(brand))
            foreach (var f in Directory.EnumerateFiles(brand, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                using var stream = File.OpenRead(f);
                Add(Path.GetRelativePath(brand, f) + "|" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)));
            }
        sha.TransformFinalBlock([], 0, 0);
        return Convert.ToHexString(sha.Hash!)[..12].ToLowerInvariant();
    }
    [GeneratedRegex(@"([""'(]/brand/[A-Za-z0-9_.-]+\.(?:css|js|png|svg|webp|jpg))(?=[""')])")]
    public static partial Regex BrandReference();
    [GeneratedRegex(@"([""']/cdn/(?:js|css)/[^""'?#]+)(?:\?v=[^""']*)?(?=[""'])")]
    private static partial Regex CdnReference();

    
    [GeneratedRegex(@"(?<=<title>)[^<]*(?=</title>)", RegexOptions.IgnoreCase)]
    private static partial Regex TitleTag();

    [GeneratedRegex(@"href=""[^""]*\.ico""", RegexOptions.IgnoreCase)]
    private static partial Regex IconHref();

    [GeneratedRegex(@"(<link\b[^>]*rel=""apple-touch-icon""[^>]*href="")[^""]*(""|$)", RegexOptions.IgnoreCase)]
    private static partial Regex AppleIcon();

    [GeneratedRegex(@"<meta\b[^>]*show-unchecked-badge[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex UncheckedBadge();

    static string NoUncheckedBadge(string html) => UncheckedBadge().Replace(html,
        m => Regex.Replace(m.Value, @"data-show=([""'])True\1", "data-show=$1False$1", RegexOptions.IgnoreCase));

    // Roblox's seasonal event config (Plus Days etc.): the Navigation bundle turns data-purple into a sidebar banner
    // that links to a Roblox experience. Ryzon runs no such events, so the whole tag goes.
    [GeneratedRegex(@"<meta\s+name=""event-data""[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex EventData();

    // Set at startup to CdnController.Version: the ?v= of a /cdn file (h, path), or null to use Stamp.
    public static Func<string, string, string?>? CdnVersion;

    // Every /cdn/js and /cdn/css reference gets ?v=: the file's own version when known, so a deploy that doesn't change
    // a bundle keeps its URL (and every browser's and Cloudflare's copy), else the build stamp.
    public static string VersionCdnReferences(string html, Func<string, string, string?>? version) => CdnReference().Replace(html, m =>
    {
        var reference = m.Groups[1].Value; // a quote, then /cdn/<h>/<path>
        var rest = reference[6..];
        var slash = rest.IndexOf('/');
        var (h, path) = (rest[..slash], rest[(slash + 1)..]);
        // Ryzon's patched chat bundle, referenced directly rather than through /cdn's redirect (one round trip less).
        if (h == "js" && path == "edb18e0e9db6584e6f19ac8e9aafde8d9ee449143717dbb22477e0bbea22e992-ReactChat.js")
            return reference[0] + "/brand/ReactChat.ryzon.js?v=" + Stamp;
        return reference + "?v=" + (version?.Invoke(h, path) ?? Stamp);
    });

    public static string Html(string s)
    {
        s = NoUncheckedBadge(EventData().Replace(VersionCdnReferences(Text(s), CdnVersion), ""));
        // Roblox's pages opt every Play link into the unified desktop app (GameLaunch adds LaunchExp:InApp / PreferInApp),
        // which makes the 0.742 player open its desktop app shell and join from inside it instead of going straight into
        // the game. Ryzon has no in-app join, so launch the game directly.
        s = s.Replace("data-is-duar-auto-opt-in-enabled=\"true\"", "data-is-duar-auto-opt-in-enabled=\"false\"")
             .Replace("data-is-duar-opt-out-disabled=\"true\"", "data-is-duar-opt-out-disabled=\"false\"");
        s = Retitle(s);
        s = Rebrand(s);
        s = IconHref().Replace(s, "href=\"/brand/favicon.png\"");
        s = AppleIcon().Replace(s, "$1/brand/app-icon.png$2");
        // /brand files the captured pages name without a version get the build stamp too, so they are cached for good.
        s = BrandReference().Replace(s, "$1?v=" + Stamp);
        if (s.Contains("</head>") && !s.Contains("/brand/brand.css"))
            s = s.Replace("</head>", "<link rel=\"stylesheet\" href=\"/brand/brand.css?v=" + Stamp + "\"></head>");
        if (!s.Contains("ryzon-firstpaint"))
        {
            s = Regex.Replace(s, "(<head[^>]*>)", "$1<style id=\"ryzon-firstpaint\">html{visibility:hidden}</style><noscript><style>html{visibility:visible!important}</style></noscript>", RegexOptions.IgnoreCase);
            if (!s.Contains("ryzon-firstpaint")) s = "<style id=\"ryzon-firstpaint\">html{visibility:hidden}</style>" + s;
        }
        // Roblox's Theme bundle (first in <body>) sets the light/dark classes from the cookie; once it has run the page can
        // paint as it parses (header, background), instead of staying blank until DOMContentLoaded (~1 s of bundles).
        // Pages without it (the 2021 captures) keep the DOMContentLoaded reveal in RebrandScript.
        if (!s.Contains("data-ryzon-paint"))
            s = ThemeBundle().Replace(s, m => m.Value + "<script data-ryzon-paint>document.getElementById(\"ryzon-firstpaint\")?.remove()</script>", 1);
        // Roblox's HSTS beacon: fetched through the proxy from roblox.com (~1 s), holds back the load event and does nothing here.
        s = Hsts().Replace(s, "");
        if (s.Contains("</body>") && !s.Contains("data-ryzon-brand"))
            s = s.Replace("</body>", RebrandScript + "</body>");
        if (!s.Contains("data-ryzon-verified"))
            s = NavigationBundle().Replace(s, m => VerifiedScript + m.Value, 1);
        return DeferCss(s);
    }

    [GeneratedRegex(@"<script\b[^>]*data-bundlename=""Navigation""[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex NavigationBundle();

    [GeneratedRegex(@"<script\b[^>]*data-bundlename=""Theme""[^>]*>\s*</script>", RegexOptions.IgnoreCase)]
    private static partial Regex ThemeBundle();

    [GeneratedRegex(@"<script\b[^>]*/js/hsts\.js[^>]*>\s*</script>", RegexOptions.IgnoreCase)]
    private static partial Regex Hsts();

    // The top bar's and the sidebar's user (Navigation's DC and MN) show the verified badge from user.hasVerifiedBadge
    // unless another bundle registers useHasVerifiedBadge, which none of ours does; but core-scripts' authenticatedUser()
    // has no such field, so the badge never showed. Navigation keeps a reference to window.Roblox["core-scripts"].meta.user
    // from when it loads (its exports are read-only getters), so this swaps in a copy whose authenticatedUser() adds the
    // flag from the page's user-data meta tag. It must run after HeaderScripts and before Navigation.
    const string VerifiedScript = """
<script data-ryzon-verified>
(function(){try{
  var cs=window.Roblox&&window.Roblox["core-scripts"],u=cs&&cs.meta&&cs.meta.user;if(!u||u.__ryzon)return;
  var m=document.querySelector('meta[name="user-data"]');if(!m||m.getAttribute("data-hasverifiedbadge")!=="true")return;
  var w={__ryzon:true},last,copy;
  Object.keys(u).forEach(function(k){if(k!=="authenticatedUser")Object.defineProperty(w,k,{enumerable:true,get:function(){return u[k]}})});
  w.authenticatedUser=function(){var r=u.authenticatedUser.apply(this,arguments);if(!r||typeof r!=="object")return r;
    if(r!==last){last=r;copy=Object.assign({},r,{hasVerifiedBadge:true,isVerified:true})}return copy};
  cs.meta.user=w;
}catch(e){}})();
</script>
""";

    // Chrome and Edge prerender a page link the pointer rests on (200 ms) or presses, bundles and API calls included, so the
    // click shows it at once. Only pages whose loading changes nothing; other browsers ignore the rules.
    const string PrerenderRules = """
<script type="speculationrules">{"prerender":[{"where":{"href_matches":["/home","/catalog","/catalog/*","/bundles/*","/users/*/profile","/users/*/inventory","/users/*/favorites","/users/*/friends","/users/profile","/users/inventory","/users/friends","/trades","/charts","/games/*","/communities/*"]},"eagerness":"moderate"}]}</script>
""";

    const string RebrandScript = """
<script data-ryzon-brand>
(function(){
  // Keep our own disclaimers ("connected to Roblox Corporation") and anything users wrote: names, descriptions, chat.
  var r=function(t){return String(t).replace(/\b(?:to|with|of|from) Roblox Corporation|Roblox Corporation/g,function(m){return m.indexOf('Roblox')===0?'Ryzon':m}).replace(/Roblox(?! Corporation)/g,'Ryzon').replace(/ROBLOX/g,'RYZON')};
  var KEEP='[data-ryzon-keep],.ryzon-gate,[class*="game-card-name"],[class*="game-tile"],[class*="game-card"],[class*="item-card"],[class*="game-name"],[class*="item-card-name"],[class*="item-name"],[class*="text-name"],[class*="display-name"],[class*="user-name"],[class*="username"],[class*="profile-name"],[class*="description"],[class*="group-name"],[class*="chat"],[class*="message"],[class*="game-title"],[class*="place-name"],.game-details-page-container h1,.item-details-name-row h1,.profile-header-names,.text-overflow.font-header-2,input,textarea';
  // Titles are "<user content> - Roblox": only the site suffix is ours.
  var rt=function(t){t=String(t);var i=Math.max(t.lastIndexOf(' - '),t.lastIndexOf(' | '));return i<0?r(t):t.slice(0,i)+r(t.slice(i))};
  var keep=function(e){try{return !!(e&&e.closest&&e.closest(KEEP))}catch(x){return false}};
  try{
    var d=Object.getOwnPropertyDescriptor(Document.prototype,'title');
    if(d&&d.set&&d.get)Object.defineProperty(document,'title',{configurable:true,
      get:function(){return d.get.call(document)},
      set:function(v){d.set.call(document,rt(v))}});
  }catch(e){}
  function txt(){
    if(document.title){var nt=rt(document.title);if(nt!==document.title)document.title=nt;}
    if(!document.body)return;
    var w=document.createTreeWalker(document.body,NodeFilter.SHOW_TEXT),n;
    while(n=w.nextNode()){
      var p=n.parentNode&&n.parentNode.nodeName;
      if(p==='SCRIPT'||p==='STYLE'||p==='TEXTAREA'||keep(n.parentNode))continue;
      if(n.nodeValue&&/Roblox|ROBLOX/.test(n.nodeValue))n.nodeValue=r(n.nodeValue);
    }
    ['title','aria-label','alt','placeholder'].forEach(function(a){
      document.querySelectorAll('['+a+'*="Roblox"]').forEach(function(e){if(!keep(e))e.setAttribute(a,r(e.getAttribute(a)))});
    });
  }
  function watchTitle(){
    var t=document.querySelector('title');
    if(!t)return setTimeout(watchTitle,100);
    new MutationObserver(function(){
      var nt=rt(t.textContent);if(nt!==t.textContent)t.textContent=nt;
    }).observe(t,{childList:true,characterData:true,subtree:true});
  }
  function reveal(){
    var g=document.getElementById('ryzon-firstpaint');
    if(g)g.remove();
    document.documentElement.style.visibility='visible';
  }
  function run(){try{txt()}catch(e){}reveal()}
  if(document.readyState==='loading')document.addEventListener('DOMContentLoaded',run);else run();
  setTimeout(reveal,3000);
  watchTitle();
  setTimeout(txt,800);setTimeout(txt,2500);setTimeout(txt,6000);
  // Text rendered later (settings tabs, dialogs, menus) is renamed as it appears: only the changed nodes are walked.
  function fixNode(n){
    if(n.nodeType===3){var p=n.parentNode;if(!p||p.nodeName==='SCRIPT'||p.nodeName==='STYLE'||p.nodeName==='TEXTAREA'||keep(p))return;
      if(n.nodeValue&&/Roblox|ROBLOX/.test(n.nodeValue))n.nodeValue=r(n.nodeValue);return;}
    if(n.nodeType!==1||n.nodeName==='SCRIPT'||n.nodeName==='STYLE'||keep(n))return;
    var w=document.createTreeWalker(n,NodeFilter.SHOW_TEXT),t;
    while(t=w.nextNode())fixNode(t);
    ['title','aria-label','alt','placeholder'].forEach(function(a){
      if(n.getAttribute&&/Roblox/.test(n.getAttribute(a)||''))n.setAttribute(a,r(n.getAttribute(a)));
      if(n.querySelectorAll)n.querySelectorAll('['+a+'*="Roblox"]').forEach(function(e){if(!keep(e))e.setAttribute(a,r(e.getAttribute(a)))});
    });
  }
  var queued=[],timer=0;
  function flush(){timer=0;var q=queued;queued=[];for(var i=0;i<q.length;i++){try{if(q[i].isConnected)fixNode(q[i])}catch(e){}}}
  function startObserver(){
    if(!document.body)return setTimeout(startObserver,100);
    new MutationObserver(function(ms){
      for(var i=0;i<ms.length;i++){var m=ms[i];
        if(m.type==='characterData')queued.push(m.target);
        else for(var j=0;j<m.addedNodes.length;j++)queued.push(m.addedNodes[j]);}
      if(queued.length&&!timer)timer=setTimeout(flush,0);
    }).observe(document.body,{childList:true,subtree:true,characterData:true});
  }
  startObserver();
})();
</script>
""";

    
    static string Retitle(string html)
    {
        var start = html.IndexOf("<title>", StringComparison.OrdinalIgnoreCase);
        if (start < 0) return html;
        var end = html.IndexOf("</title>", start, StringComparison.OrdinalIgnoreCase);
        if (end < 0) return html;
        var from = start + 7;
        var text = html[from..end];
        var cut = Math.Max(text.LastIndexOf(" - ", StringComparison.Ordinal), text.LastIndexOf(" | ", StringComparison.Ordinal));
        var renamed = cut < 0 ? text.Replace("Roblox", "Ryzon") : string.Concat(text.AsSpan(0, cut), text[cut..].Replace("Roblox", "Ryzon"));
        return renamed == text ? html : string.Concat(html.AsSpan(0, from), renamed, html.AsSpan(end));
    }

    [GeneratedRegex(@"<(script|style)\b[^>]*>.*?</\1>|<[^>]*>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex MarkupOrText();

    static string Rebrand(string html)
    {
        var sb = new StringBuilder(html.Length);
        var pos = 0;
        foreach (Match m in MarkupOrText().Matches(html))
        {
            sb.Append(RebrandText(html[pos..m.Index]));
            sb.Append(m.Value.StartsWith("<meta", StringComparison.OrdinalIgnoreCase) ? RebrandText(m.Value) : m.Value);
            pos = m.Index + m.Length;
        }
        sb.Append(RebrandText(html[pos..]));
        return sb.ToString();
    }

    // Disclaimers we write ("connected to Roblox Corporation") must keep the real name.
    static string RebrandText(string text) => Disclaimer().Replace(text, m => m.Groups[1].Success ? m.Value : "Ryzon")
        .Replace("ROBLOX", "RYZON");

    [GeneratedRegex(@"(?<=\b(to|with|of|from) )Roblox Corporation|Roblox(?: Corporation)?")]
    private static partial Regex Disclaimer();

    static string HostPath(string host) => host.Equals("www", StringComparison.OrdinalIgnoreCase) ? "" : "/_h/" + host.ToLowerInvariant();
    
    // Part of the CDN proxy's disk-cache key: bump it whenever a rule here changes what Text() produces, or bundles that were
    // already cached keep the old rewrite.
    public const string RulesVersion = "2026-12-07b";

    static readonly HashSet<string> ExternalSites = ["blog", "en.help", "help", "corp", "devforum", "about", "careers", "investor"];

    static string Prefix(Match m, string path) => m.Groups["s"].Value.Contains('\\') ? path.Replace("/", "\\/") : path;

    public static bool IsText(string? contentType) =>
        contentType is not null && (contentType.Contains("javascript") || contentType.Contains("css") || contentType.Contains("json") || contentType.Contains("html"));
}
