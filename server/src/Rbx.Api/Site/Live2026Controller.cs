using System.Collections.Concurrent;
using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;








[ApiController]
public partial class Live2026Controller(AppDb db, SiteShell shell, IConfiguration cfg) : ControllerBase
{
    string Root => cfg["Captures2026:Root"] ?? Path.Combine(Directory.GetParent(shell.Root)!.FullName, "reference", "captures", "2026-live");
    static readonly ConcurrentDictionary<string, (string Html, string Title)> Cache = new();

    static readonly Lazy<string> AffiliationDependencies = new(() =>
    {
        using var stream = typeof(Live2026Controller).Assembly.GetManifestResourceStream("Rbx.Api.Site.AffiliationDependencies");
        return stream is null ? "" : new StreamReader(stream).ReadToEnd();
    });

    (string Html, string Title) Load(string name) => Cache.GetOrAdd(name, n =>
    {
        var html = SiteRewrite.Html(System.IO.File.ReadAllText(Path.Combine(Root, n, "page.html")));
        
        html = html.Replace("<meta name=\"show-unchecked-badge\" data-show=\"True\" />", "<meta name=\"show-unchecked-badge\" data-show=\"False\" />");
        html = html.Replace("</body>", "<link rel=\"stylesheet\" href=\"/brand/economy.css?v=" + SiteRewrite.Stamp + "\"><script src=\"/brand/economy.js?v=" + SiteRewrite.Stamp + "\" defer></script>" + "<script src=\"/brand/discord.js?v=" + SiteRewrite.Stamp + "\" defer></script>" + "<link rel=\"stylesheet\" href=\"/brand/collectibles.css?v=" + SiteRewrite.Stamp + "\"><script src=\"/brand/collectibles.js?v=" + SiteRewrite.Stamp + "\" defer></script></body>");
        if (n is "item" or "bundle" or "home" or "charts" or "catalog") html = Lazy3d(html);
        html = PageSpeed.AllPages(html);
        html = HeadTag().Replace(html, m => m.Value + BuyGuardTag, 1);
        if (n is "item" or "bundle") html = PageSpeed.ItemFirst(html);
        var man = JsonNode.Parse(System.IO.File.ReadAllText(Path.Combine(Root, "manifest.json")))!;
        var title = man[n]?["title"]?.GetValue<string>() ?? "Ryzon";
        return (html, title.Replace("Roblox", "Ryzon"));
    });

    
    // The 3D viewer bundle (7.9 MB, a third of an item page's JS) loads only when a 3D view is first shown: its <script> is
    // dropped and RzLazy3d stands in for window.RobloxThumbnail3d in ItemDetailsThumbnail (SiteRewrite.LatePatches).
    static string Lazy3d(string html)
    {
        var m = Thumbnails3dTag().Match(html);
        if (!m.Success) return html;
        var stub = "<script>window.RzLazy3d=(function(){var p;function load(){return p||(p=new Promise(function(res,rej){if(window.RobloxThumbnail3d)return res();var s=document.createElement('script');s.src='"
            + m.Groups[1].Value + "';s.onload=res;s.onerror=rej;document.head.appendChild(s)}))}"
            + "function wrap(k){return function(props){var R=window.React,st=R.useState(!!window.RobloxThumbnail3d);R.useEffect(function(){if(!st[0])load().then(function(){st[1](true)})},[]);"
            + "return st[0]?R.createElement(window.RobloxThumbnail3d[k],props):R.createElement('span',{className:props.loadingClass||'thumbnail-loading shimmer'})}}"
            + "return{Thumbnail3d:wrap('Thumbnail3d'),AnimatedThumbnail:wrap('AnimatedThumbnail')}})()</script>";
        // First thing in <head>, so it exists before any bundle reads it.
        return HeadTag().Replace(html.Remove(m.Index, m.Length), h => h.Value + stub, 1);
    }

    [GeneratedRegex(@"<script[^>]*data-bundlename=""Thumbnails3d""[^>]*src=""([^""]+)""[^>]*></script>")]
    private static partial Regex Thumbnails3dTag();

    // Admins only: copies the sidebar's Trade item into an "Admin" item linking the Toolbox. The nav is React-drawn
    // (and loads late on item pages), so it is re-added whenever it is missing.
    const string AdminNavLink = """<script data-ryzon-admin-nav>(function(){function add(){if(document.querySelector('[data-ryzon-admin]'))return;var t=document.querySelector('li>a[href$="/trades"]');if(!t)return;var li=t.parentNode.cloneNode(true);li.setAttribute('data-ryzon-admin','');var a=li.firstChild;a.href='https://admin.ryzon.wtf/';var ic=li.querySelector('.icon');if(ic)ic.className=ic.className.replace(/icon-regular-\S+/,'icon-regular-shield-check');var s=a.querySelectorAll('span');if(s.length)s[s.length-1].textContent='Admin';t.parentNode.parentNode.appendChild(li)}new MutationObserver(add).observe(document.documentElement,{childList:true,subtree:true});add()})()</script>""";

    // Not deferred: it must run before anything on the page can buy (Site/BuyGuard.cs).
    internal static string BuyGuardTag => "<script src=\"/brand/buyguard.js?v=" + SiteRewrite.Stamp + "\"></script>";

    Task<IActionResult> PageNotFound() => Serve("notfound", status: 404);

    // A private experience name (and title/meta) is shown only to those who may see it: the owner, a community member who
    // can manage it (PlacePermissions.CanManage), and staff. Anyone else gets the same 404 as a missing experience.
    async Task<bool> CanSeeExperience(Experience g)
    {
        if (g.IsPublic) return true;
        if (HttpContext.CurrentUserOrNull() is not { } me) return false;
        if (g.CreatorType == CreatorType.User && g.CreatorTargetId == me.Id) return true;
        if (await db.Users.AsNoTracking().AnyAsync(u => u.Id == me.Id && u.IsAdmin)) return true;
        return await PlacePermissions.CanManage(db, g, me.Id);
    }

    record Subject(string? Id = null, string? Name = null, long? UserId = null, string? UserName = null, string? DisplayName = null, long? UniverseId = null);

    static string Slug(string s) => Regex.Replace(Regex.Replace(s, @"[^A-Za-z0-9 ]", ""), @"\s+", "-").Trim('-') is { Length: > 0 } x ? x : "unnamed";

    async Task<IActionResult> Serve(string name, Subject? subject = null, Func<string, Task<string>>? edit = null, int? status = null)
    {
        if (HttpContext.CurrentUserOrNull() is not { } me) return Redirect("/");
        var (html, title) = Load(name);
        string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        var acc = await shell.AccountAsync(db, me.Id);
        
        html = Regex.Replace(html, @"<meta name=""user-data""[^>]*?/>", m => m.Value
            .Replace("[[RBX:USERID]]", me.Id.ToString()).Replace("[[RBX:USERNAME]]", E(me.Username)).Replace("[[RBX:DISPLAYNAME]]", E(me.DisplayName))
            .Replace("data-isunder13=\"false\"", $"data-isunder13=\"{(me.IsUnder13 ? "true" : "false")}\"")
            .Replace("data-ispremiumuser=\"false\"", $"data-ispremiumuser=\"{(acc.IsPremium ? "true" : "false")}\"")
            .Replace("data-membership=\"\"", acc.IsPremium ? "data-membership=\"blackbird\"" : "data-membership=\"\"") 
            .Replace("data-hasverifiedbadge=\"false\"", $"data-hasverifiedbadge=\"{(acc.HasVerifiedBadge ? "true" : "false")}\"")
            .Let(v => Regex.Replace(v, @"data-created=""[^""]*""", $"data-created=\"{acc.Created.ToUniversalTime().ToString("MM/dd/yyyy HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)}\"")), RegexOptions.Singleline);
        html = PageSpeed.Csrf(html, me.Csrf);
        
        var uid = subject?.UserId ?? me.Id; var uname = subject?.UserName ?? me.Username; var dname = subject?.DisplayName ?? me.DisplayName;
        string Fill(string s) => s.Replace("[[RBX:USERID]]", uid.ToString()).Replace("[[RBX:USERNAME]]", E(uname)).Replace("[[RBX:DISPLAYNAME]]", E(dname))
            .Replace("[[RBX:PAGEID]]", E(subject?.Id)).Replace("[[RBX:UNIVERSEID]]", subject?.UniverseId?.ToString() ?? "").Replace("[[RBX:PAGESLUG]]", E(Slug(subject?.Name ?? ""))).Replace("[[RBX:PAGENAME]]", E(subject?.Name));
        html = html.Replace("[[RBX:TITLE]]", Fill(title));
                                                                                                                         
        var row = await db.Users.AsNoTracking().Where(x => x.Id == me.Id).Select(x => new { x.Settings, x.IsAdmin, x.Robux }).SingleAsync();
        // ItemPurchase reads the buyer's balance from #ItemPurchaseAjaxData; the capture says 0, which made every purchase "You need more Robux".
        html = Regex.Replace(html, @"data-user-balance-robux=""[^""]*""", $"data-user-balance-robux=\"{row.Robux}\"");
        var settings = row.Settings;
        html = WebsiteYear.Apply(html, WebsiteYear.Resolve(HttpContext, settings));
        if (row.IsAdmin) html = html.Replace("</body>", AdminNavLink + "</body>");
        if (acc.IsPremium)
        {
            var chosen = string.IsNullOrWhiteSpace(settings) ? null : System.Text.Json.Nodes.JsonNode.Parse(settings)?["accountTheme"]?.GetValue<string>();
            if (chosen is not (null or "Default") && AppThemes.IsKnown(chosen))
                html = Regex.Replace(html, "(<body[^>]*class=\")", "$1theme-" + AppThemes.Key(chosen) + " ", RegexOptions.None, TimeSpan.FromSeconds(1));
        }
        if (edit is not null) html = await edit(html);
        html = PageAddons.Inject(html, name);
        if (status is not null) Response.StatusCode = status.Value;
        var page = Fill(html);
        var etag = "\"" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(page)))[..32] + "\"";
        Response.Headers.ETag = etag;
        Response.Headers.CacheControl = "private, no-cache";
        if (Request.Headers.IfNoneMatch.ToString() == etag) return StatusCode(StatusCodes.Status304NotModified);
        return Content(page, "text/html; charset=utf-8");
    }

    
    [HttpGet("/", Order = -1)]
    public IActionResult Landing([FromQuery] string? mode, [FromQuery] string? discord)
    {
        // Signed in, "/" is home, except for a new sign-up started from Add Account's Create A New Account.
        if (HttpContext.CurrentUserOrNull() is not null && mode != "signup" && discord != "verified")
        {
            Response.Headers.CacheControl = "no-store"; // depends on the session
            return Redirect("/home");
        }
        var html = AuthPage.Html(cfg);
        Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        return Content(html, "text/html; charset=utf-8");
    }

    
    static readonly Dictionary<string, string> LandingGenres = new()
    {
        ["sports-racing"] = "Sports & Racing", ["simulation"] = "Simulation", ["puzzle"] = "Puzzle", ["adventure"] = "Adventure", ["shooter"] = "Shooter",
        ["rpg"] = "RPG", ["platformer"] = "Obby & Platformer", ["survival"] = "Survival", ["roleplay-social"] = "Roleplay & Avatar Sim",
        ["party-casual"] = "Party & Casual", ["strategy"] = "Strategy", ["action"] = "Action",
    };

    
    
    
    
    async Task<string> LandingGames(string html)
    {
        var m = LandingJson().Match(html);
        if (!m.Success) return html;
        var page = await LandingPage(JsonNode.Parse(m.Groups[2].Value)!.AsObject(), null);
        
        var json = page.ToJsonString().Replace("</", "<\\/");
        return html[..m.Groups[2].Index] + json + html[(m.Groups[2].Index + m.Groups[2].Length)..];
    }

    [GeneratedRegex(@"(<script id=""landing-page-api-response"" type=""application/json"">)(.*?)(</script>)", RegexOptions.Singleline)]
    private static partial Regex LandingJson();

    
    
    
    
    [HttpGet("/_h/apis/landing-page-api/pre-auth-landing")]
    public async Task<IActionResult> LandingApi([FromQuery] string? selectedOptions)
    {
        var m = LandingJson().Match(Load("landing").Html);
        if (!m.Success) return NotFound();
        var page = await LandingPage(JsonNode.Parse(m.Groups[2].Value)!.AsObject(), selectedOptions);
        return File(LandingProto.EncodeResponse(page), "application/x-protobuf");
    }

    async Task<JsonObject> LandingPage(JsonObject page, string? option)
    {
        var games = await db.Experiences.AsNoTracking().Where(e => e.IsPublic).OrderByDescending(e => e.Visits).ThenBy(e => e.Id).Take(60)
            .Select(e => new { e.Id, e.Name, e.RootPlaceId, e.Genre }).ToListAsync();
        var ids = games.Select(g => g.Id).ToList();
        var votes = await db.ExperienceVotes.AsNoTracking().Where(v => ids.Contains(v.ExperienceId)).GroupBy(v => v.ExperienceId)
            .Select(g => new { g.Key, Up = g.Count(v => v.Up), Down = g.Count(v => !v.Up) }).ToDictionaryAsync(x => x.Key);
        JsonArray Items(IEnumerable<long> pick) => new(pick.Select(id => (JsonNode)new JsonObject
        {
            ["universeId"] = id.ToString(), ["isSponsored"] = false, ["robloxComponent"] = "", ["nativeAdData"] = "", ["isContentLocked"] = false,
            ["title"] = games.First(g => g.Id == id).Name, ["subtitle"] = "", ["imageAssetId"] = "", ["videoAssetId"] = "", ["badgeText"] = "",
            ["creatorKey"] = "", ["gameItems"] = new JsonArray(), ["gameItemsCompact"] = new JsonArray(),
        }).ToArray());
        var feed = page["pageEntries"]?.AsArray().Select(e => e?["inputData"]?["verticalFeed"]).FirstOrDefault(f => f is not null);
        var skip = 0;
        if (feed?["entryMap"] is JsonObject map)
            foreach (var (key, entry) in map)
            {
                if (entry?["inputData"]?["experienceCarousel"] is JsonObject car)
                {   
                    var n = car["universeItems"]?.AsArray().Count ?? 6;
                    var pick = games.Skip(skip).Take(n).ToList(); if (pick.Count == 0) pick = games.Take(n).ToList();
                    skip += pick.Count; car["universeItems"] = Items(pick.Select(g => g.Id));
                }
                if (entry?["inputData"]?["optionSelectorCarousel"] is JsonObject sel && sel["experienceCarousel"] is JsonObject gc)
                {
                    if (option is not null && LandingGenres.ContainsKey(option) && sel["options"] is JsonArray opts)
                    {
                        sel["selectedOption"] = option;
                        foreach (var o in opts) if (o is JsonObject oo) oo["isSelected"] = oo["id"]?.GetValue<string>() == option;
                    }
                    var genre = LandingGenres.GetValueOrDefault(sel["selectedOption"]?.GetValue<string>() ?? "");
                    var n = gc["universeItems"]?.AsArray().Count ?? 4;
                    gc["universeItems"] = Items(games.Where(g => g.Genre == genre).Take(n).Select(g => g.Id));
                }
            }
        
        var hyd = new JsonObject();
        if (page["hydrationData"] is JsonObject old) foreach (var k in old.Select(x => x.Key).ToList()) hyd[k] = new JsonObject();
        var uni = new JsonObject();
        foreach (var g in games)
        {
            var v = votes.GetValueOrDefault(g.Id);
            uni[g.Id.ToString()] = new JsonObject
            {
                ["id"] = g.Id.ToString(), ["name"] = g.Name, ["description"] = "", ["rootPlaceId"] = g.RootPlaceId.ToString(), ["playerCount"] = "0",
                ["totalUpVotes"] = (v?.Up ?? 0).ToString(), ["totalDownVotes"] = (v?.Down ?? 0).ToString(), ["canonicalUrlPath"] = "",
                ["gameMinimumAge"] = 0, ["gameAgeDisplayName"] = "Maturity: Minimal", ["contentMaturity"] = "minimal", ["tags"] = new JsonArray(),
            };
        }
        hyd["universe"] = uni; page["hydrationData"] = hyd;
        return page;
    }

    // The phone apps' challenge web view. On a rblx-challenge-* response (two-step at sign-in) the Lua app opens
    // www.<domain>/challenge/cdn/hybrid?challenge-type=...&generic-challenge-id=...&challenge-metadata-json=... and waits
    // for Roblox's ChallengeHybridView bundle to report back through the app's hybrid bridge; the app then calls
    // challenge/v1/continue and retries the request. Roblox's own page (anonymous capture "challenge-hybrid"), with only
    // the site's usual rewrite: none of the signed-in page additions.
    static string? challengeHybrid;
    [HttpGet("/challenge/cdn/hybrid", Order = -1)]
    public IActionResult ChallengeHybrid()
    {
        var html = challengeHybrid ??= SiteRewrite.Html(System.IO.File.ReadAllText(Path.Combine(Root, "challenge-hybrid", "page.html")));
        Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        return Content(html, "text/html; charset=utf-8");
    }

    // Some app builds open it on the static CDN host, which is an API-style host here (/_h/static/...) where the page's
    // /cdn bundles don't resolve: send it to the same page on www.
    [HttpGet("/_h/static/challenge/cdn/hybrid", Order = -1)]
    public IActionResult ChallengeHybridStatic()
    {
        var host = Request.Host.Host;
        var www = host.StartsWith("static.", StringComparison.OrdinalIgnoreCase) ? "www." + host["static.".Length..] : host;
        return Redirect($"https://{www}/challenge/cdn/hybrid{Request.QueryString}");
    }

    [HttpGet("/login", Order = -1)] [HttpGet("/newlogin", Order = -1)]
    public async Task<IActionResult> Login([FromQuery] string? embed, [FromQuery] string? returnUrl)
    {
        if (OnClientDomain) return StudioSignIn(returnUrl);
        // During maintenance "/" is the offline page, so the sign-in form is served here for staff. Signed in, this is the
        // account switcher's Add Account: signing in again adds the account to the browser (SessionCookies). Like Roblox's
        // signed-in /login, it is the site's own page, nav and sidebar included, with Roblox's own login page (ReactLogin,
        // rebranded) in its content as an iframe of /login?embed=1. The main sign-in and sign-up page stays AuthPage.
        var signedIn = HttpContext.CurrentUserOrNull() is not null;
        if (!signedIn && !HttpContext.RequestServices.GetRequiredService<MaintenanceMode>().Current.Enabled) return Redirect("/");
        Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        if (!signedIn) return Content(AuthPage.Html(cfg), "text/html; charset=utf-8");
        if (embed == "1")
        {
            if (Request.Headers["Sec-Fetch-Dest"] is { Count: > 0 } dest && dest != "iframe") return Redirect("/login");
            var (login, _) = Load("login-roblox");
            // The page's own frame-buster (top.location = self.location) would pull the whole window into the frame.
            login = Unframe(login);
            // Signed in, ReactLogin is Roblox's Add account form (its heading, and the sign-in is added beside this one).
            var me = HttpContext.CurrentUserOrNull()!;
            string E(string? s) => WebUtility.HtmlEncode(s ?? "");
            var userData = $"<meta name=\"user-data\" data-userid=\"{me.Id}\" data-name=\"{E(me.Username)}\" data-displayName=\"{E(me.DisplayName)}\" data-isunder13=\"false\" data-ispremiumuser=\"false\" data-membership=\"\" data-hasverifiedbadge=\"false\"/>";
            login = Regex.Replace(login, "<head[^>]*>", m => m.Value + userData, RegexOptions.None, TimeSpan.FromSeconds(1));
            return Content(login.Replace("</head>", EmbeddedLoginCss + "</head>"), "text/html; charset=utf-8");
        }
        var src = "/login?embed=1" + (string.IsNullOrEmpty(returnUrl) ? "" : "&returnUrl=" + Uri.EscapeDataString(returnUrl));
        // Roblox's Add account page fills everything below the top bar with the login page and its background.
        var frame = "<iframe id=\"rz-add-account\" title=\"Add account\" src=\"" + WebUtility.HtmlEncode(src) + "\" style=\"position:fixed;left:0;right:0;bottom:0;top:40px;width:100vw;height:calc(100% - 40px);border:0;background:#000;z-index:0\"></iframe>"
            + "<style>#content>:not(#rz-add-account):not(script){display:none!important}#footer-container,footer{display:none!important}</style>"
            // Once the login page moves on (signed in), the whole window follows it.
            + "<script>(function(){var f=document.getElementById('rz-add-account');"
            + "function fit(){var h=document.getElementById('header')||document.querySelector('.rbx-header');if(h){var b=h.getBoundingClientRect().bottom;if(b>0){f.style.top=b+'px';f.style.height=(innerHeight-b)+'px';}}}"
            + "fit();addEventListener('resize',fit);setTimeout(fit,500);"
            + "f.addEventListener('load',function(){var w=f.contentWindow;try{if(!/^\\/(login|newlogin|login\\/forgot-password(-or-username)?)\\/?$/i.test(w.location.pathname)){location.replace(w.location.href);return;}}catch(e){}fit();});})();</script>";
        return await Serve("notfound", edit: html => Task.FromResult(Regex.Replace(html, "<title>[^<]*</title>", "<title>Log in to Ryzon</title>")
            .Replace("<div class=\"content\" id=\"content\">", "<div class=\"content\" id=\"content\">" + frame)));
    }

    bool OnClientDomain => ClientDomainMiddleware.MatchesHost(Request.Host.Host, cfg["Site:ClientDomain"]);

    // Studio's sign-in on the game domain (Site:ClientDomain). Signed out, Studio's authorize request
    // (StudioLoginController) lands on www.<client domain>/login?returnUrl=/oauth/v1/authorize?..., as Roblox's lands on
    // www.roblox.com/login. Its root page stays the game-server text (ClientDomainMiddleware), so this page lives here.
    // It is Roblox's login page as Studio's web view receives it (capture login-studio: the in-app variant Roblox serves
    // to the RobloxStudio user agent, no site chrome), rebranded like every captured page. It only signs in: any other
    // returnUrl is a 404, sign-up and account recovery are hidden and are 404 on this domain anyway (AuthController,
    // Forgot), and the accounts are the main site's (same API, same database, same sessions).
    IActionResult StudioSignIn(string? returnUrl)
    {
        if (!IsStudioAuthorize(returnUrl)) return NotFound();
        Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        if (HttpContext.CurrentUserOrNull() is not null) return Redirect(returnUrl!);
        var (html, title) = Load("login-studio");
        html = html.Replace("[[RBX:TITLE]]", WebUtility.HtmlEncode(title));
        StudioSignInPass.Issue(HttpContext);
        return Content(html.Replace("</head>", EmbeddedLoginCss + StudioSignInOnly + "</head>"), "text/html; charset=utf-8");
    }

    // Only Studio's own authorize request, as a path on this host: no other site, page or scheme.
    static bool IsStudioAuthorize(string? url) =>
        url is not null && url.StartsWith("/oauth/v1/authorize?", StringComparison.Ordinal)
        && !url.Contains("//", StringComparison.Ordinal) && !url.Contains('\\') && url.All(c => c > ' ' && c < 127);

    // Sign-up, account recovery and every other link out of the form are removed; the form signs in and nothing else.
    const string StudioSignInOnly = "<style>.rz-studio-hidden{display:none!important}</style>"
        + "<script>(function(){function only(){document.querySelectorAll('a,button').forEach(function(e){"
        + "var h=(e.getAttribute('href')||'').toLowerCase(),t=(e.textContent||'').trim().toLowerCase();"
        + "if(/signup|createaccount|forgot|recover|account-recovery/.test(h)||/^sign ?up|^create (an )?account|forgot/.test(t)||(e.tagName==='A'&&h&&!/^#|^javascript:/.test(h)))"
        + "{var row=e.closest('p,li')||e;row.classList.add('rz-studio-hidden');}});"
        + "document.querySelectorAll('p,span,div').forEach(function(e){if(!e.children.length&&/^don.t have an account/i.test((e.textContent||'').trim()))(e.closest('p,li')||e).classList.add('rz-studio-hidden');});}"
        + "document.addEventListener('DOMContentLoaded',function(){only();new MutationObserver(only).observe(document.body,{childList:true,subtree:true});});})();</script>";

    // Roblox pages break out of frames (top.location = self.location); Add Account shows them in its own.
    static string Unframe(string html) => Regex.Replace(html, @"if \(top\.location != self\.location\) \{\s*top\.location = self\.location\.href;\s*\}", "");

    // Roblox's login page inside the Add Account frame: its own header, sidebar, footer and banners are left out (the
    // page around it has them), and it sits on the page's background.
    // Roblox's login page inside the Add Account frame: its own header, sidebar, footer and banners are left out (the
    // page around it has them). It stays dark on its background, as on Roblox. Ryzon has no cross-device, Google or Apple
    // sign-in, so those buttons and the "login with" divider above them are left out.
    const string EmbeddedLoginCss = "<style>#header,#navigation-container,#left-navigation-container,#footer-container,#cookie-banner-wrapper,"
        + "#top-app-banner,.rbx-header,.rbx-left-col,footer{display:none!important}"
        + "html,body{overflow-y:auto!important;scrollbar-gutter:auto!important}body{margin:0!important}#downloadInstallerIFrame{display:none!important}#container-main,#wrap{padding:0!important;margin:0!important;min-height:0!important}#container-main>.content{padding:0!important;max-width:none!important}"
        + "#cross-device-login-button,#otp-login-button,.rz-unused{display:none!important}</style>"
        + "<script>(function(){function trim(){document.querySelectorAll('button').forEach(function(b){var t=(b.textContent||'').trim();"
        + "if(t==='Other sign-in options'||t==='Another Logged In Device'||t==='Use Another Device'||t==='Log In With Another Device')b.classList.add('rz-unused');});"
        + "document.querySelectorAll('.divider-text').forEach(function(d){var row=d.closest('[class*=divider]')||d.parentElement;if(row&&row.parentElement){var c=row.parentElement.querySelectorAll('button:not(.rz-unused)');row.classList.toggle('rz-unused',!c.length||![].some.call(c,function(x){return x.offsetParent;}));}});}"
        + "document.addEventListener('DOMContentLoaded',function(){trim();new MutationObserver(trim).observe(document.body,{childList:true,subtree:true});});})();</script>";

    string DomainFor()
    {
        var host = Request.Host.Host;
        var domains = (cfg["Site:Domains"] ?? cfg["Site:Domain"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var d in domains)
            if (host.Equals(d, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase)) return d;
        return cfg["Site:Domain"] ?? "";
    }

    [HttpGet("/develop", Order = -1)]
    [HttpGet("/develop/{**path}", Order = -1)]
    public IActionResult Develop()
    {
        var d = DomainFor();
        return Redirect(CreatorHubController.HasCreateHost(HttpContext.RequestServices.GetRequiredService<IConfiguration>(), d) ? $"https://create.{d}/" : "/creator-hub");
    }

    [HttpGet("/_404", Order = -1)]
    public async Task<IActionResult> NotFoundPage([FromQuery] string? path)
    {
        var original = HttpContext.Features.Get<Microsoft.AspNetCore.Diagnostics.IStatusCodeReExecuteFeature>()?.OriginalStatusCode;
        if (original is not null && original != 404) return StatusCode(original.Value);
        if (path is not null && NotPagePath().IsMatch(path)) return NotFound();
        return await Serve("notfound", status: 404);
    }

    [GeneratedRegex(@"^/(?:_h|api|__admin|cdn|js|css|thumbs|images|fonts)(?:/|$)", RegexOptions.IgnoreCase)]
    private static partial Regex NotPagePath();

    [HttpGet("/signup", Order = -1)] [HttpGet("/CreateAccount", Order = -1)]
    public IActionResult Signup() => Redirect("/?mode=signup");

    
    [HttpGet("/account/signupredir", Order = -1)]
    public IActionResult SignupRedirect() => Redirect("/?mode=signup");

    
    static string SafeReturnUrl(string? url) => url is { Length: > 1 } && Infrastructure.SafeRedirect.Local(url) is { } safe ? safe : "/home";

    
    [HttpGet("/premium", Order = -1)]
    public IActionResult PremiumRedirect() => Redirect("/plus");

    
    [HttpGet("/not-approved", Order = -1)]
    [AllowModeratedAccount]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> NotApproved([FromServices] TimeProvider clock)
    {
        var me = HttpContext.CurrentUserOrNull();
        if (me is null) return Redirect("/login?ReturnUrl=%2Fnot-approved");
        return await AccountModeration.Pending(db, me.Id, clock.GetUtcNow().UtcDateTime).AnyAsync()
            ? await Serve("home", edit: AddModerationDialog)
            : Redirect("/home");
    }

    static string ModerationAssets(string html, Regex pattern) =>
        string.Join("\n", pattern.Matches(html).Select(match => match.Value));

    Task<string> AddModerationDialog(string html)
    {
                                                                                          
                                                                                     
        var capture = Load("not-approved").Html;
        var styles = ModerationAssets(capture, ModerationStyles());
        var scripts = ModerationAssets(capture, ModerationScripts());
        return Task.FromResult(html
            .Replace("</head>", styles + "\n</head>")
            .Replace("</main>", "<div id=\"not-approved-page-web-app\" class=\"not-approved-page-web-app-root\"></div>\n</main>")
            .Replace("</body>", scripts + "\n</body>"));
    }

    [GeneratedRegex("""<link\b(?=[^>]*\bdata-bundlename="(?:AccountLock|AccountReactivation|LocaleRestriction|ScreentimeLimit|NotApprovedPageApp)")[^>]*>""")]
    private static partial Regex ModerationStyles();

    [GeneratedRegex("""<script\b(?=[^>]*\bdata-bundlename="(?:AccountLock|AccountReactivation|LocaleRestriction|ScreentimeLimit|NotApprovedPageApp|DynamicLocalizationResourceScript_Feature\.(?:AccountLock|AccountReactivation|LocaleRestriction|Screentime|PlatformRestriction|Landing|Moderation))")[^>]*></script>""")]
    private static partial Regex ModerationScripts();

    [HttpGet("/home", Order = -1)] public Task<IActionResult> Home() => Serve("home");
    [HttpGet("/charts", Order = -1)]
    public Task<IActionResult> Charts() => Serve("charts");
    
    [HttpGet("/games", Order = -1)] public IActionResult Games() => Redirect("/charts" + Request.QueryString);
    [HttpGet("/discover", Order = -1)]
    public Task<IActionResult> Discover() => Request.Query.ContainsKey("Keyword") ? Serve("games-search") : Task.FromResult<IActionResult>(Redirect("/charts"));
    [HttpGet("/catalog", Order = -1)] [HttpGet("/marketplace", Order = -1)]
    public Task<IActionResult> Catalog() => Serve("catalog");
    [HttpGet("/users/friends", Order = -1)] [HttpGet("/users/{id:long}/friends", Order = -1)]
    public Task<IActionResult> Friends() => Serve("friends");
    [HttpGet("/my/avatar", Order = -1)] [HttpGet("/my/character.aspx", Order = -1)]
    public Task<IActionResult> Avatar() => Serve("avatar");
    [HttpGet("/trades", Order = -1)] [HttpGet("/trade", Order = -1)] [HttpGet("/trades/{tradeId:long}/counter", Order = -1)]
    public Task<IActionResult> Trades() => Serve("trades");
    [HttpGet("/search/communities", Order = -1)]
    public Task<IActionResult> Communities() => Serve("communities");

    [HttpGet("/communities", Order = -1)] [HttpGet("/my/communities", Order = -1)] [HttpGet("/my/groups", Order = -1)]
    public async Task<IActionResult> MyCommunities()
    {
        var me = HttpContext.CurrentUserOrNull();
        if (me == null) return Redirect("/login");
        var primary = await db.Users.Where(u => u.Id == me.Id).Select(u => u.PrimaryGroupId).SingleAsync();
        var group = await db.GroupMembers.Where(m => m.UserId == me.Id)
            .Join(db.Groups, m => m.GroupId, g => g.Id, (m,g) => new { g.Id, g.Name, m.JoinedAt })
            .OrderByDescending(g => g.Id == primary).ThenBy(g => g.JoinedAt).ThenBy(g => g.Id).FirstOrDefaultAsync();
        return group == null ? await Serve("communities") : Redirect($"/communities/{group.Id}/{Slug(group.Name)}");
    }
    [HttpGet("/communities/create", Order = -1)] [HttpGet("/groups/create", Order = -1)]
    public Task<IActionResult> CommunityCreate() => Serve("community-create");
    [HttpGet("/search/users", Order = -1)]
    public Task<IActionResult> UsersSearch()
    {
                                                                                   
        if (Request.Query.ContainsKey("keyword") && !Request.Query.Keys.Contains("keyword", StringComparer.Ordinal))
        {
            var query = QueryString.Create(Request.Query.Select(kv => new KeyValuePair<string, Microsoft.Extensions.Primitives.StringValues>(
                kv.Key.Equals("keyword", StringComparison.OrdinalIgnoreCase) ? "keyword" : kv.Key, kv.Value)));
            return Task.FromResult<IActionResult>(Redirect("/search/users" + query));
        }
        return Serve("users-search");
    }
    [HttpGet("/transactions", Order = -1)] public Task<IActionResult> Transactions() => Serve("transactions");
    
    
    
    [HttpGet("/my/account", Order = -1)]
    public Task<IActionResult> Settings([FromServices] IConfiguration config)
    {
        var domain = DomainFor();
        var own = $"'self' https://{domain} https://*.{domain}";
        Response.Headers.ContentSecurityPolicy = $"script-src {own} 'unsafe-inline' 'unsafe-eval' blob:; frame-src {own}";
        return Serve("settings", edit: html => Task.FromResult(html.Replace("</body>",
            $"<link rel=\"stylesheet\" href=\"/brand/era.css?v={SiteRewrite.Stamp}\"><script src=\"/brand/era.js?v={SiteRewrite.Stamp}\" defer></script></body>")));
    }
    // Roblox's own Edit Profile page (EditUserProfile bundle)
    [HttpGet("/users/profile/edit", Order = -1)]
    public async Task<IActionResult> ProfileEdit() => HttpContext.CurrentUserOrNull() is null
        ? Redirect("/login?ReturnUrl=%2Fusers%2Fprofile%2Fedit") : await Serve("profile-edit");
    [HttpGet("/my/messages", Order = -1)]
    public Task<IActionResult> Messages() => Serve("messages", edit: html => Task.FromResult(html.Replace("</body>",
        "<script>" + ComposeScript.Value + "</script></body>")));
    static readonly Lazy<string> ComposeScript = new(() => System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Site", "messages-compose.js")).Replace("</script", "<\\/script"));
    
    Task<string> StoreEdit(string html)
    {
        if (!cfg.GetValue("Store:Rewrite", true)) return Task.FromResult(html);
        var page = RyzonStorePage.Rewrite(html, true, $"https://{Request.Host}");
        if (!page.Contains("/brand/daily.js"))
            page = page.Replace("</body>", "<script src=\"/brand/daily.js?v=" + SiteRewrite.Stamp + "\" defer></script>\n</body>");
        return Task.FromResult(page);
    }
    [HttpGet("/upgrades/robux", Order = -1)] [HttpGet("/robux", Order = -1)] [HttpGet("/upgrades/robux.aspx", Order = -1)]
    public Task<IActionResult> Robux() => Serve("robux", edit: StoreEdit);
    // Roblox's own Gift Robux page (GiftingProducts bundle); GiftingController sends the Robux from the sender's balance.
    [HttpGet("/gift-robux", Order = -1)] public Task<IActionResult> GiftRobux() => Serve("gift-robux");
    [HttpGet("/plus", Order = -1)] [HttpGet("/premium/membership", Order = -1)]
    public async Task<IActionResult> Premium()
    {
        // Boost Plus members see their own plan's name in the page heading (ChromeTrim.PlanName).
        var me = HttpContext.CurrentUserOrNull();
        var boost = me is not null && await db.PremiumMemberships.AnyAsync(p => p.UserId == me.Id && p.Tier == 2000 && p.ExpiresAt > DateTime.UtcNow);
        return await Serve("premium", edit: boost ? html => Task.FromResult(html.Replace("</head>", "<script>window.__rzPlanName=\"Boost Plus\"</script></head>")) : null);
    }
    [HttpGet("/redeem", Order = -1)] public Task<IActionResult> Redeem() => Serve("redeem");
                                                                                          
    [HttpGet("/giftcards", Order = -1)] public Task<IActionResult> GiftCards() => Serve("giftcards", edit: html => Task.FromResult(
        Regex.Replace(html, "<section[^>]*data-module-name=\"enjoy-up-to-25-more-robux\".*?</section>", "", RegexOptions.Singleline)));
    [HttpGet("/download", Order = -1)] public Task<IActionResult> Download() => Serve("download");
    // Roblox's account recovery page; AccountRecoveryController recovers through the linked Discord.
    [HttpGet("/login/forgot-password-or-username", Order = -1)] [HttpGet("/login/forgot-password", Order = -1)]
    public IActionResult Forgot()
    {
        // The game domain only signs Studio in; account recovery stays on the main site.
        if (OnClientDomain) return NotFound();
        // Signed in, it is only reached from Add Account's frame (recovering another account), and shown there like the login.
        var framed = Request.Headers["Sec-Fetch-Dest"] == "iframe";
        if (HttpContext.CurrentUserOrNull() is not null && !framed) return Redirect("/home");
        var (html, title) = Load("forgot");
        Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        html = html.Replace("[[RBX:TITLE]]", WebUtility.HtmlEncode(title));
        if (framed) html = Unframe(html).Replace("</head>", EmbeddedLoginCss + "</head>");
        return Content(html, "text/html; charset=utf-8");
    }

    
    async Task<IActionResult> UserPage(string page, long id)
    {
        var u = await db.Users.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Id, x.Username, x.DisplayName }).FirstOrDefaultAsync();
        return u is null ? await PageNotFound() : await Serve(page, new Subject(u.Id.ToString(), u.Username, u.Id, u.Username, u.DisplayName));
    }
    [HttpGet("/users/{id:long}/profile", Order = -1)] public Task<IActionResult> Profile(long id) => UserPage("profile", id);

    // A short address (the nav's /users/profile and /users/inventory, a Discord drop's /catalog/{id}) is served at once
    // instead of redirected, one round trip less; the address bar gets the canonical path before any bundle reads it.
    Task<IActionResult> ServeAt(string canonical, string name, Subject subject) => Serve(name, subject, edit: html => Task.FromResult(
        HeadTag().Replace(html, m => m.Value + "<script>try{history.replaceState(history.state,'','" + canonical + "'+location.search+location.hash)}catch(e){}</script>", 1)));

    [GeneratedRegex(@"<head\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex HeadTag();

    Task<IActionResult> OwnPage(string page)
    {
        var me = HttpContext.CurrentUserOrNull();
        return me is null
            ? Task.FromResult<IActionResult>(Redirect("/login?ReturnUrl=" + Uri.EscapeDataString($"/users/{page}")))
            : ServeAt($"/users/{me.Id}/{page}", page, new Subject(me.Id.ToString(), me.Username, me.Id, me.Username, me.DisplayName));
    }

    [HttpGet("/users/profile", Order = -1)] public Task<IActionResult> OwnProfile() => OwnPage("profile");
    [HttpGet("/users/{id:long}/inventory", Order = -1)] public Task<IActionResult> Inventory(long id) => UserPage("inventory", id);
    [HttpGet("/users/inventory", Order = -1)] public Task<IActionResult> OwnInventory() => OwnPage("inventory");
    [HttpGet("/users/{id:long}/favorites", Order = -1)] public Task<IActionResult> Favorites(long id) => UserPage("favorites", id);
    [HttpGet("/users/{id:long}/trade", Order = -1)]
    public async Task<IActionResult> NewTrade(long id) => await db.Users.AnyAsync(u => u.Id == id) ? await Serve("trades") : await PageNotFound();

    [HttpGet("/catalog/{id:long}", Order = -1)] [HttpGet("/catalog/{id:long}/{slug}", Order = -1)]
    public async Task<IActionResult> Item(long id, string? slug)
    {
        var name = await db.CatalogItems.Where(i => i.Id == id).Select(i => i.Name).FirstOrDefaultAsync();
        // A protected drop (before announcement / during its visibility delay) looks nonexistent without its key.
        if (name is null || await DropGate.HiddenForAsync(db, HttpContext, id)) return await PageNotFound();
        var canonical = Slug(name);
        if (slug is null) return await ServeAt($"/catalog/{id}/{canonical}", "item", new Subject(id.ToString(), name));
        if (!string.Equals(slug, canonical, StringComparison.OrdinalIgnoreCase)) return Redirect($"/catalog/{id}/{canonical}");
        return await Serve("item", new Subject(id.ToString(), name));
    }

    // Private drop link /catalog/{id}/{slug}/{KEY}. A wrong/revoked key is indistinguishable from a missing page. The page
    // adds X-Drop-Key to its own same-origin requests so the item's APIs and the purchase see the key (DropGate).
    [HttpGet("/catalog/{id:long}/{slug}/{key}", Order = -1)]
    public async Task<IActionResult> KeyedItem(long id, string slug, string key)
    {
        var name = await db.CatalogItems.Where(i => i.Id == id).Select(i => i.Name).FirstOrDefaultAsync();
        var d = name is null ? null : await Drops.LiveForItemAsync(db, id);
        var valid = d is not null && await Drops.KeyMatchesAsync(db, d, key);
        DropTelemetry.RecordAccess(HttpContext, d?.Id, id, HttpContext.CurrentUserOrNull()?.Id, Request.Path, valid);
        if (!valid) return d is null && name is not null && !await DropGate.HiddenForAsync(db, HttpContext, id) ? Redirect($"/catalog/{id}/{Slug(name)}") : await PageNotFound();
        Response.Headers.CacheControl = "no-store";
        Response.Headers["Referrer-Policy"] = "no-referrer";   // the key must not leak to other sites via Referer
        return await Serve("item", new Subject(id.ToString(), name!), edit: html => Task.FromResult(HeadTag().Replace(html, m => m.Value + DropKeyScript(key), 1)));
    }

    // key is [A-Za-z0-9]{10} (checked by KeyMatchesAsync), so it is safe inside a JS string literal.
    static string DropKeyScript(string key) => "<script>(function(k){var h='" + DropGate.KeyHeader + "',o=location.origin,f=window.fetch;"
        + "function same(u){try{return new URL(u,location.href).origin===o}catch(e){return false}}"
        + "window.fetch=function(i,p){try{if(same(i&&i.url||i)){if(typeof Request!=='undefined'&&i instanceof Request){i=new Request(i);i.headers.set(h,k)}else{p=Object.assign({},p);var H=new Headers(p.headers||{});H.set(h,k);p.headers=H}}}catch(e){}return f.call(this,i,p)};"
        + "var X=XMLHttpRequest.prototype,op=X.open,sd=X.send;X.open=function(m,u){this.__dk=same(u);return op.apply(this,arguments)};"
        + "X.send=function(){if(this.__dk)try{this.setRequestHeader(h,k)}catch(e){}return sd.apply(this,arguments)}})('" + key + "')</script>";

    [HttpGet("/bundles/{id:long}", Order = -1)] [HttpGet("/bundles/{id:long}/{slug}", Order = -1)]
    public async Task<IActionResult> Bundle(long id, string? slug)
    {
        var name = await db.CatalogItems.Where(i => i.Id == id && i.ItemType == ItemType.Bundle).Select(i => i.Name).FirstOrDefaultAsync();
        if (name is null || await DropGate.HiddenForAsync(db, HttpContext, id)) return await PageNotFound();
        var canonical = Slug(name);
        if (slug is null) return await ServeAt($"/bundles/{id}/{canonical}", "bundle", new Subject(id.ToString(), name));
        if (!string.Equals(slug, canonical, StringComparison.OrdinalIgnoreCase)) return Redirect($"/bundles/{id}/{canonical}");
        return await Serve("bundle", new Subject(id.ToString(), name));
    }

    [HttpGet("/badges/{id:long}", Order = -1)] [HttpGet("/badges/{id:long}/{slug}", Order = -1)]
    public async Task<IActionResult> BadgePage(long id, string? slug, [FromServices] AvatarRender render)
    {
        var b = await db.Badges.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (b is null) return await PageNotFound();
        if (slug is null) return Redirect($"/badges/{id}/{Slug(b.Name)}");
        var g = await db.Experiences.AsNoTracking().FirstAsync(e => e.Id == b.UniverseId);
        if (!await CanSeeExperience(g)) return await PageNotFound();
        var creator = g.CreatorType == CreatorType.User
            ? (Name: await db.Users.Where(u => u.Id == g.CreatorTargetId).Select(u => u.Username).FirstOrDefaultAsync() ?? "", Url: $"/users/{g.CreatorTargetId}/profile/")
            : (Name: await db.Groups.Where(x => x.Id == g.CreatorTargetId).Select(x => x.Name).FirstOrDefaultAsync() ?? "", Url: $"/communities/{g.CreatorTargetId}/{Slug(g.Name)}");
        var icon = b.IconImageAssetId is { } a ? await render.ImageUrl(a) : null;
        string E(string v) => WebUtility.HtmlEncode(v);
        
        var game = $"/games/{g.RootPlaceId}/{Slug(g.Name)}";
        return await Serve("badge", new Subject(id.ToString(), b.Name), edit: html => Task.FromResult(BadgeHtml().Replace(html, m =>
            m.Groups["desc"].Success ? m.Groups["desc"].Value + E(b.Description).Replace("\n", "&#xA;") + "</p>"
            : m.Groups["thumb"].Success ? $"<img class='' src='{E(icon ?? "")}' alt=''/>"
            : m.Groups["game"].Success ? $"href={game}>{E(g.Name)}</a>"
            : m.Groups["gamelink"].Success ? $"<a href=\"{game}\">"
            : m.Groups["gameimg"].Success ? $"<img alt=\"{E(g.Name)}\" src=\"{E(icon ?? "")}\" />" 
            : m.Groups["creator"].Success ? $"By <a href='{E(creator.Url)}' class='text-name'>{E(creator.Name)}</a>"
            : $"data-current-time=\"{DateTime.UtcNow.ToString("M/d/yyyy HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)}\"")));
    }

    
    // A game pass's page (/game-pass/{id}/{slug}, linked from the Store tab's cards). Roblox draws badges and passes with the same
    // item page, so this is the badge capture with the pass's data, its price and the Buy button (or Owned). The button is
    // Roblox's PurchaseButton with the pass id as data-product-id; ItemPurchase buys it through game-passes/v1/game-passes/{id}/purchase.
    [HttpGet("/game-pass/{id:long}", Order = -1)] [HttpGet("/game-pass/{id:long}/{slug}", Order = -1)]
    public async Task<IActionResult> GamePassPage(long id, string? slug, [FromServices] CreatorStore store)
    {
        var pass = GameProducts.Pass(store, id);
        var g = pass is null ? null : await db.Experiences.AsNoTracking().FirstOrDefaultAsync(e => e.Id == GameProducts.UniverseOf(id));
        if (pass is null || g is null || !await CanSeeExperience(g)) return await PageNotFound();
        if (slug is null || !string.Equals(slug, Slug(pass.Name), StringComparison.OrdinalIgnoreCase)) return Redirect($"/game-pass/{id}/{Slug(pass.Name)}");
        var creator = g.CreatorType == CreatorType.User
            ? (Name: await db.Users.Where(u => u.Id == g.CreatorTargetId).Select(u => u.Username).FirstOrDefaultAsync() ?? "", Url: $"/users/{g.CreatorTargetId}/profile/")
            : (Name: await db.Groups.Where(x => x.Id == g.CreatorTargetId).Select(x => x.Name).FirstOrDefaultAsync() ?? "", Url: $"/communities/{g.CreatorTargetId}/{Slug(g.Name)}");
        var sellerId = g.CreatorType == CreatorType.User ? g.CreatorTargetId : 0;
        var me = HttpContext.CurrentUserOrNull();
        var owned = me is not null && (await GameProducts.OwnedPassesAsync(db, me.Id, [id])).Contains(id);
        var balance = me is null ? 0 : await db.Users.Where(u => u.Id == me.Id).Select(u => u.Robux).FirstOrDefaultAsync();
        var icon = pass.IconFile is { } f ? "/game-media/" + f : DefaultGameIconPath;
        var gameIcon = (await GameMediaStore.IconsAsync(db, [g.Id])).GetValueOrDefault(g.Id) ?? DefaultGameIconPath;
        string E(string v) => WebUtility.HtmlEncode(v);
        var game = $"/games/{g.RootPlaceId}/{Slug(g.Name)}";
        var buyable = pass.ForSale && !owned;
        var priceBox = $"""
                <div class="price-container">
                    <div class="price-container-text">
                        <div class="item-first-line">
                            <div class="text-label field-label price-label">Price</div>
                            <div class="price-info">
                                <div class="icon-text-wrapper clearfix icon-robux-price-container">
                                    <span class="icon-robux-16x16 wait-for-i18n-format-render"></span>
                                    <span class="text-robux-lg wait-for-i18n-format-render">{(pass.ForSale ? pass.Price.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) : "Off Sale")}</span>
                                </div>
                            </div>
                        </div>
                    </div>
                    <div class="action-button">
                        {(owned ? "<div class=\"label-checkmark\"><span class=\"icon-checkmark-white-bold\"></span></div><span class=\"text-label\">Item Owned</span>"
                          : $"<button type=\"button\" class=\"btn-fixed-width-lg btn-growth-lg PurchaseButton rbx-gear-passes-purchase\"{(buyable ? "" : " disabled")} data-button-action=\"buy\" data-expected-price=\"{pass.Price}\" data-bc-requirement=\"\" data-product-id=\"{id}\" data-item-id=\"{id}\" data-item-name=\"{E(pass.Name)}\" data-asset-type=\"Game Pass\" data-expected-seller-id=\"{sellerId}\" data-seller-name=\"{E(creator.Name)}\" data-expected-currency=\"1\" data-discount-information=\"\">Buy</button>")}
                    </div>
                </div>

""";
        return await Serve("badge", new Subject(id.ToString(), pass.Name), edit: html =>
        {
            html = BadgeHtml().Replace(html, m =>
                m.Groups["desc"].Success ? m.Groups["desc"].Value + E(pass.Description).Replace("\n", "&#xA;") + "</p>"
                : m.Groups["thumb"].Success ? $"<img class='' src='{E(icon)}' alt=''/>"
                : m.Groups["game"].Success ? $"href={game}>{E(g.Name)}</a>"
                : m.Groups["gamelink"].Success ? $"<a href=\"{game}\">"
                : m.Groups["gameimg"].Success ? $"<img alt=\"{E(g.Name)}\" src=\"{E(gameIcon)}\" />"
                : m.Groups["creator"].Success ? $"By <a href='{E(creator.Url)}' class='text-name'>{E(creator.Name)}</a>"
                : $"data-current-time=\"{DateTime.UtcNow.ToString("M/d/yyyy HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)}\"");
            html = html.Replace("marketplace-disabled", "")
                .Replace("data-item-type=\"Badge\"", "data-item-type=\"GamePass\"").Replace("data-asset-type=\"Badge\"", "data-asset-type=\"Game Pass\"")
                .Replace("data-asset-type-id=\"21\"", "data-asset-type-id=\"34\"")
                .Replace("data-is-purchase-enabled=\"false\"", $"data-is-purchase-enabled=\"{(buyable ? "true" : "false")}\"")
                .Replace("data-product-id=\"\"", $"data-product-id=\"{id}\"")
                .Replace("data-expected-price=\"0\"", $"data-expected-price=\"{pass.Price}\"")
                .Replace("data-seller-name=\"\"", $"data-seller-name=\"{E(creator.Name)}\"")
                .Replace("data-expected-seller-id=\"\"", $"data-expected-seller-id=\"{sellerId}\"")
                .Replace("data-asset-granted=\"False\"", $"data-asset-granted=\"{(owned ? "True" : "False")}\"")
                .Replace("Earn this Badge in:", "Use this Pass in:")
                .Replace(">Badge</span>", ">Pass</span>");
            // The price box goes first in the right-hand column (item-details), as on Roblox's item pages.
            var at = html.IndexOf("<div id=\"item-details\"", StringComparison.Ordinal);
            if (at > 0) { var end = html.IndexOf('>', at) + 1; html = html.Insert(end, priceBox); }
            // ItemPurchase reads the buyer and their balance from #ItemPurchaseAjaxData (the game page has it, the badge capture doesn't).
            var ajax = $"""
<div id="ItemPurchaseAjaxData"
     data-has-currency-service-error="False"
     data-currency-service-error-message=""
     data-authenticateduser-isnull="{(me is null ? "True" : "False")}"
     data-user-balance-robux="{balance}"
     data-user-bc="0"
     data-continueshopping-url="{E(game)}"
     data-imageurl="{E(icon)}"
     data-alerturl="/cdn/images/b7353602bbf9b927d572d5887f97d452.svg"
     data-inSufficentFundsurl="/cdn/images/b80339ddf867ccfe6ab23a2c263d8000.png"
     data-is-bc-only-requirement-enabled="False"
     data-is-plugins-purchasing-enabled="True"
     data-is-modal-footer-centered-enabled="True">

</div>
""";
            var container = html.IndexOf("<div id=\"item-container\"", StringComparison.Ordinal);
            if (container > 0) html = html.Insert(container, ajax);
            // The game page's legacy script (ItemPurchaseForDialog) hands a pass's Buy click to the purchase flow; the badge capture
            // doesn't load it, so the same hand-off is done here from the button's data attributes.
            html = html.Replace("</body>", GamePassBuyScript + "</body>");
            return Task.FromResult(html);
        });
    }

    const string DefaultGameIconPath = "/thumbs/default/game-icon.png";

    const string GamePassBuyScript = """
<script>document.addEventListener('click',function(e){var b=e.target.closest&&e.target.closest('.PurchaseButton[data-asset-type="Game Pass"]');
if(!b||b.disabled||!window.RobloxItemPurchase||!RobloxItemPurchase.startGamepassPurchaseFlow)return;e.preventDefault();
var d=document.getElementById('ItemPurchaseAjaxData');
RobloxItemPurchase.startGamepassPurchaseFlow({productId:b.getAttribute('data-product-id'),assetName:b.getAttribute('data-item-name')||'',
sellerName:b.getAttribute('data-seller-name')||'',expectedSellerId:b.getAttribute('data-expected-seller-id'),
expectedPrice:parseInt(b.getAttribute('data-expected-price'),10),imageUrl:d?d.getAttribute('data-imageurl'):'',iconAssetId:b.getAttribute('data-item-id')});});</script>
""";

    [GeneratedRegex(@"(?<desc><p\s+(?:id=""item-details-description""\s+)?class=""[^""]*description-content[^""]*"">)[^<]*</p>|(?<thumb><img\s+class=''\s+src='https://tr\.rbxcdn\.com/[^']*'/>)|(?<game>href=[^>\s]*/games/\d+>[^<]*</a>)|(?<gamelink><a href=""[^""]*/games/\d+"">)|(?<gameimg><img alt=""[^""]*"" src=""https://tr\.rbxcdn\.com/[^""]*"" />)|(?<creator>By <a href='[^']*/users/\d+/profile/' class='text-name'>[^<]*</a>)|(?<time>data-current-time=""[^""]*"")")]
    private static partial Regex BadgeHtml();

    [HttpGet("/games/{placeId:long}", Order = -1)] [HttpGet("/games/{placeId:long}/{slug}", Order = -1)]
    public async Task<IActionResult> Game(long placeId, string? slug)
    {
        var g = await db.Experiences.AsNoTracking().FirstOrDefaultAsync(e => e.RootPlaceId == placeId);
        if (g is null)
        {   
            var owning = HttpContext.RequestServices.GetRequiredService<CreatorStore>().Shared().SubPlaces.GetValueOrDefault(placeId);
            var start = await db.Experiences.AsNoTracking().Where(e => e.Id == owning).Select(e => (long?)e.RootPlaceId).FirstOrDefaultAsync();
            return start is null ? await PageNotFound() : Redirect($"/games/{start}");
        }
        if (!await CanSeeExperience(g)) return await PageNotFound();
        if (slug is null) return Redirect($"/games/{placeId}/{Slug(g.Name)}");
        var user = g.CreatorType == CreatorType.User
            ? await db.Users.Where(u => u.Id == g.CreatorTargetId).Select(u => new { u.Username, u.HasVerifiedBadge }).FirstOrDefaultAsync() : null;
        var name = g.CreatorType == CreatorType.User ? user?.Username ?? ""
            : await db.Groups.Where(x => x.Id == g.CreatorTargetId).Select(x => x.Name).FirstOrDefaultAsync() ?? "";
        var url = g.CreatorType == CreatorType.User ? $"/users/{g.CreatorTargetId}/profile/" : $"/communities/{g.CreatorTargetId}/{Slug(name)}";
        string E(string v) => WebUtility.HtmlEncode(v);
        
        return await Serve("game", new Subject(placeId.ToString(), g.Name, UniverseId: g.Id), edit: html => Task.FromResult(GameCreatorHtml().Replace(html, m =>
            m.Groups["link"].Success ? $"<a class='text-name text-overflow' href='{E(url)}'>{E(name)}</a>"
            : m.Groups["badge"].Success ? (user?.HasVerifiedBadge == true ? m.Value : "game-creator")
            
            : m.Groups["tick"].Success ? (user?.HasVerifiedBadge == true ? m.Value.Replace("verified-badge-icon hidden", "verified-badge-icon").Replace("data-creatorid='1'", $"data-creatorid='{g.CreatorTargetId}'") : "")
            : m.Groups["id"].Success ? $"data-creatorid='{g.CreatorTargetId}'"
            : m.Groups["seller"].Success ? $"data-seller-name=\"{E(name)}\""
            : $"data-seller-id=\"{g.CreatorTargetId}\"")));
    }

    
    [GeneratedRegex(@"(?<tick><span class='verified-badge-icon hidden' data-size='Subheader'[^>]*experience-creator[^>]*></span>)|(?<link><a class='text-name text-overflow' href='/users/\d+/profile/'>[^<]*</a>)|(?<badge>game-creator with-verified-badge)|(?<id>data-creatorid='\d+')|(?<seller>data-seller-name=""[^""]*"")|(?<sellerid>data-seller-id=""\d+"")")]
    private static partial Regex GameCreatorHtml();

    [HttpGet("/communities/configure", Order = -1)]
    [HttpGet("/groups/configure", Order = -1)]
    public async Task<IActionResult> ConfigureCommunity([FromQuery] long id)
    {
        var viewer = HttpContext.CurrentUserOrNull();
        if (viewer is null) return Redirect("/login?ReturnUrl=" + Uri.EscapeDataString(Request.Path + Request.QueryString));
        var group = await db.Groups.AsNoTracking().FirstOrDefaultAsync(g => g.Id == id);
        if (group is null) return await PageNotFound();
        if (viewer.Id != group.OwnerId && !await db.GroupMembers.AnyAsync(m => m.GroupId == id && m.UserId == viewer.Id && m.Role.CanManageMembers))
            return await PageNotFound();
        return await Serve("community-configure", new Subject(id.ToString(), group.Name));
    }

    [HttpGet("/communities/{id:long}", Order = -1)] [HttpGet("/communities/{id:long}/{slug}", Order = -1)] [HttpGet("/groups/{id:long}/{slug?}", Order = -1)]
    public async Task<IActionResult> Community(long id, string? slug)
    {
        var name = await db.Groups.Where(g => g.Id == id).Select(g => g.Name).FirstOrDefaultAsync();
        if (name is null) return await PageNotFound();
        return slug is null || Request.Path.StartsWithSegments("/groups")
            ? Redirect($"/communities/{id}/{Slug(name)}" + Request.QueryString)
            : await Serve("community", new Subject(id.ToString(), name));
    }
}

static class LetExt { public static T Let<T>(this T v, Func<T, T> f) => f(v); }

