using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Rbx.Api.Site;

// Load-time fixes for the captured 2026 pages (Live2026Controller.Load / Serve), found measuring /catalog/1222, where
// the item image and Buy waited on a thumbnail timer, the window load event and ~6 MB of chrome JS, not on data.
static partial class PageSpeed
{
    // Every thumbnail on a page waited a full second: Thumbnails builds its batch requester with processBatchWaitTime 1000
    // whenever the page has thumbnail-meta-data (it always does), and queueItem waits that long before the first request.
    // 16 ms still batches what one render queues. Retries keep their own cooldown (1 s and up), so this only cuts the wait.
    const string FastThumbnails = "<script>(function(){try{var p=Roblox[\"core-scripts\"].util.batchRequest.default.prototype,c=p.createRequestProcessor;"
        + "p.createRequestProcessor=function(e,t,n){if(n&&n.processBatchWaitTime>50)n=Object.assign({},n,{processBatchWaitTime:16});return c.call(this,e,t,n)}}catch(e){}})()</script>";

    public static string AllPages(string html) => CoreUtilitiesTag().Replace(html, m => m.Value + FastThumbnails, 1);

    // The page's first POST (items/details on an item page) was a 403 round trip to learn the token; Roblox's
    // XsrfProtection and CoreUtilities read it from this meta, as on Roblox.
    public static string Csrf(string html, string token) =>
        CsrfMeta().Replace(html, "<meta name=\"csrf-token\" data-token=\"" + WebUtility.HtmlEncode(token) + "\"", 1);

    // Bundles an item or bundle page does not need for its image, name, price and Buy. They run once those are on screen
    // (or on the first click/key, or after 2.5 s), in their original order, instead of before DOMContentLoaded.
    // Not here, because the item needs them while rendering: RobloxBadges (ItemDetailsInfo's verified badge), ItemList
    // and SponsoredCatalogItems (they mount at DOM ready and would never show). Purchases never send a challenge, and
    // Challenge is loaded well before anyone can click Buy anyway.
    static readonly HashSet<string> Later =
    [
        "Challenge", "EmailVerifyCodeModal", "VerificationUpsell", "AccountSwitcher", "SearchLandingPage", "UserProfiles",
        "Navigation", "Footer", "CookieBannerV3", "SendrNotificationStream", "ReactChat", "IdVerification", "AccessManagementUpsell",
        "GameLaunch", "LatencyMeasurement", "UserAgreementsChecker", "AccessManagementUpsellV2", "AccountSecurityPrompt",
        "GlobalPrivacyControlChecker", "SystemFeedback",
    ];

    public static string ItemFirst(string html)
    {
        var moved = new List<string[]>();
        html = BundleScript().Replace(html, m =>
        {
            if (!Later.Contains(m.Groups[1].Value) || SrcAttr().Match(m.Value) is not { Success: true } src) return m.Value;
            moved.Add([m.Groups[1].Value, WebUtility.HtmlDecode(src.Groups[1].Value)]);
            return "";
        });
        // ItemDetailsInfo (name, price, Buy) mounts on window load, which waits for every image and late script on the
        // page; DOMContentLoaded is all it needs (it retries each frame until its container exists).
        html = InfoScript().Replace(html, m => "<script>window.addEventListener=function(t,f,o){return EventTarget.prototype.addEventListener.call(this,t===\"load\"&&document.readyState===\"loading\"&&document.currentScript&&document.currentScript.getAttribute(\"data-bundlename\")===\"ItemDetailsInfo\"?\"DOMContentLoaded\":t,f,o)}</script>"
            + m.Value + "<script>delete window.addEventListener</script>", 1);
        if (moved.Count == 0) return html;
        var loader = "<script>(function(){var L=" + JsonSerializer.Serialize(moved) + ",go=0;"
            + "function run(){if(go)return;go=1;mo.disconnect();L.forEach(function(x){var s=document.createElement('script');s.async=false;s.src=x[1];s.setAttribute('data-bundlename',x[0]);document.body.appendChild(s)})}"
            + "var mo=new MutationObserver(function(){if(document.querySelector('.item-details-name-row h1')&&document.querySelector('#item-thumbnail-container-frontend img,#item-thumbnail-container-frontend canvas'))setTimeout(run,0)});"
            + "mo.observe(document.documentElement,{childList:true,subtree:true});setTimeout(run,2500);"
            + "addEventListener('pointerdown',run,{once:true,capture:true});addEventListener('keydown',run,{once:true,capture:true})})()</script>";
        var end = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        return end < 0 ? html + loader : html.Insert(end, loader);
    }

    [GeneratedRegex(@"<script\b[^>]*\bdata-bundlename=[""']CoreUtilities[""'][^>]*></script>")]
    private static partial Regex CoreUtilitiesTag();

    [GeneratedRegex(@"<script\b[^>]*\bdata-bundlename=[""']ItemDetailsInfo[""'][^>]*></script>")]
    private static partial Regex InfoScript();

    [GeneratedRegex(@"<script\b[^>]*\bdata-bundlename=[""']([A-Za-z0-9]+)[""'][^>]*></script>")]
    private static partial Regex BundleScript();

    [GeneratedRegex(@"\bsrc=[""']([^""']+)[""']")]
    private static partial Regex SrcAttr();

    [GeneratedRegex(@"<meta name=""csrf-token"" data-token=""[^""]*""")]
    private static partial Regex CsrfMeta();
}
