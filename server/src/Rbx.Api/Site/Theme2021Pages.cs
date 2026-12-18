using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Site;

// Pages with no 2021 original to run: written here with Roblox's own 2021 classes, inside the frame of the error page.
public static partial class Theme2021
{
    // posts JSON, repeating once with the token the site hands back
    const string PostScript = """
        <script>window.rzPost=function(u,b){function s(t){var h={'content-type':'application/json'};if(t)h['x-csrf-token']=t;return fetch(u,{method:'POST',headers:h,body:JSON.stringify(b)})}
        return s().then(function(r){var t=r.headers.get('x-csrf-token');return r.status===403&&t?s(t):r}).then(function(r){return r.json()})};
        window.rzError=function(d){return (d&&d.errors&&d.errors[0]&&d.errors[0].message)||(d&&d.message)||'Something went wrong.'};</script>
        """;

    static string Section(string title, string inner) =>
        $"<div class=\"section\" style=\"max-width:970px;margin:0 auto\"><div class=\"container-header\"><h1>{E(title)}</h1></div><div class=\"section-content\">{inner}</div></div>";

    static string Line(string link, string name, string note) =>
        $"<li class=\"list-item\" style=\"padding:8px 0\"><a class=\"text-name font-header-2\" href=\"{link}\">{E(name)}</a> <span class=\"text-description\">{E(note)}</span></li>";

    static string Rows(IEnumerable<string> rows, string empty) =>
        string.Concat(rows) is { Length: > 0 } all ? $"<ul class=\"vlist\">{all}</ul>" : $"<p class=\"text-description\">{E(empty)}</p>";

    // Gift card and promo redemption, drawn from screenshots of Roblox's 2021 pages (neither was ever archived).
    const string RedeemStyle = """
        <style>.rz-redeem{display:flex;gap:64px;align-items:flex-start;flex-wrap:wrap;padding-top:8px}.rz-redeem h1{width:100%;margin:0 0 -40px;padding:0}
        .rz-redeem .rz-left{width:440px;max-width:100%}.rz-redeem .rz-right{flex:1;min-width:260px}.rz-redeem h3{font-size:18px;margin:0 0 16px;padding:0}
        .rz-redeem .rz-terms{margin:14px 0 24px;font-size:14px;line-height:1.45;opacity:.8}.rz-redeem .rz-terms a,.rz-redeem .rz-link{font-weight:700;opacity:1;text-decoration:none;color:inherit}
        .rz-redeem .rz-link{display:block;margin-bottom:10px}.rz-redeem button{width:100%;height:40px}.rz-redeem .rz-credit{margin:28px 0 16px}
        .rz-redeem #rz-result{min-height:20px;margin:8px 0 0;text-align:center}
        .rz-promo{display:flex;gap:28px;flex-wrap:wrap}.rz-promo .rz-about{width:420px;max-width:100%;border-right:1px solid rgba(127,127,127,.4);padding-right:24px}
        .rz-promo .rz-about h4{margin:14px 0 6px;padding:0}.rz-promo .rz-about p{margin:0}.rz-promo .rz-entry{padding-top:18px}.rz-promo .rz-row2{display:flex;gap:8px;margin-top:6px}
        .rz-promo input{width:230px}</style>
        """;

    // says what happened to a code, for both pages
    const string RedeemScript = """
        <script>(function(){var i=document.getElementById('rz-code'),b=document.getElementById('rz-redeem'),o=document.getElementById('rz-result');
        function ready(){b.disabled=!i.value.trim()}i.addEventListener('input',ready);ready();
        function send(){if(b.disabled)return;b.disabled=true;o.textContent='';rzPost('/_h/billing/v1/promocodes/redeem',{code:i.value}).then(function(d){var e=d.errors&&d.errors[0];
        o.className=e?'text-error':'text-success';o.textContent=e?(e.code===10?'This code has already been redeemed.':e.code===170?'This item is sold out.':'Invalid code, please try again.')
        :'You have successfully redeemed your code'+(d.itemName?': '+d.itemName:'')+(d.grantedRobux?' (+'+d.grantedRobux+' Robux)':'')+'.';if(!e)i.value=''})
        .catch(function(){o.className='text-error';o.textContent='Something went wrong.'}).then(ready)}
        b.addEventListener('click',send);i.addEventListener('keydown',function(k){if(k.key==='Enter')send()})})();</script>
        """;

    static string RedeemCodes() => RedeemStyle
        + "<div class=\"rz-redeem\"><h1>Redeem Roblox Codes</h1><div class=\"rz-left\"><h3 style=\"margin-top:40px\">Enter a virtual item or gift card code below.</h3>"
        + "<input id=\"rz-code\" class=\"form-control input-field\" placeholder=\"CODE\" maxlength=\"40\" autocomplete=\"off\"/>"
        + "<p class=\"rz-terms\">By redeeming your code, you agree to our <a href=\"/info/terms\">Terms of Use</a> and our <a href=\"/info/privacy\">Privacy Policy</a>.</p>"
        + "<button id=\"rz-redeem\" type=\"button\" class=\"btn-primary-md\">Redeem</button><p id=\"rz-result\" role=\"status\"></p>"
        + "<h3 class=\"rz-credit\">Available Credit: $0.00</h3><button type=\"button\" class=\"btn-control-md\" disabled>Convert To Robux</button></div>"
        + "<div class=\"rz-right\"><h3 style=\"margin-top:40px\">Additional Information</h3><a class=\"rz-link\" href=\"/info/help\">How to Redeem Virtual Item Codes</a>"
        + "<a class=\"rz-link\" href=\"/info/help\">How to Redeem Gift Cards</a><p style=\"margin:28px 0 8px\">Got a promo code from an event or giveaway?</p>"
        + "<a class=\"rz-link\" href=\"/promocodes\">Redeem it here.</a></div></div>" + PostScript + RedeemScript;

    static string RedeemPromotions() => RedeemStyle
        + "<h1>Redeem Roblox Promotions</h1><div class=\"rz-promo\"><div class=\"rz-about\"><h4>How do I get a Roblox promotional code?</h4>"
        + "<p>Promo codes are handed out at events and giveaways. A working code adds a virtual item to your account.</p>"
        + "<h4>How do I use my promotional code?</h4><p>Type it into the box on this page and the item is added to your account. Codes can expire, so use yours soon.</p></div>"
        + "<div class=\"rz-entry\"><label class=\"text-label\">Enter Your Code:</label><div class=\"rz-row2\"><input id=\"rz-code\" class=\"form-control input-field\" maxlength=\"40\" autocomplete=\"off\"/>"
        + "<button id=\"rz-redeem\" type=\"button\" class=\"btn-growth-md\">Redeem</button></div><p id=\"rz-result\" role=\"status\"></p></div></div>" + PostScript + RedeemScript;

    static async Task<(string Title, string Body)?> PlainPage(HttpContext ctx, AppDb db, long me, string path)
    {
        path = path.TrimEnd('/');
        Match m;
        if (path == "/redeem") return ("Redeem", RedeemCodes());
        // Tools of this site that Roblox had no 2021 page for keep working, inside the 2021 frame.
        if (path is "/groups/configure" or "/communities/configure")
        {
            if (!long.TryParse(ctx.Request.Query["id"], out var groupId)) return null;
            var owns = await db.Groups.AnyAsync(g => g.Id == groupId && g.OwnerId == me)
                || await db.GroupMembers.AnyAsync(g => g.GroupId == groupId && g.UserId == me && g.Role.CanManageMembers);
            return owns ? ("Configure Group", ConfigureBody(groupId)) : null;
        }
        if (path is "/my/avatar/adjust" or "/my/avatar/profile-picture" or "/gift-robux")
        {
            var title = path switch { "/gift-robux" => "Gift Robux", "/my/avatar/adjust" => "Adjust Accessories", "/my/avatar/profile-picture" => "Profile Picture", _ => "Page" };
            var query = ctx.Request.QueryString.Value is { Length: > 0 } q ? q + "&rz=raw" : "?rz=raw";
            return (title, Framed(path + query));
        }
        if ((m = BadgePath().Match(path)).Success && long.TryParse(m.Groups[1].Value, out var badgeId))
            return await BadgeSection(ctx, db, badgeId);
        if (path == "/promocodes") return ("Promo Codes", RedeemPromotions());
        if (path is "/messages/compose" or "/my/messages/compose")
        {
            if (!long.TryParse(ctx.Request.Query["recipientId"], out var to)) return null;
            var name = await db.Users.AsNoTracking().Where(u => u.Id == to).Select(u => u.Username).SingleOrDefaultAsync();
            if (name is null) return null;
            return ("New Message", Section("New Message", $"<p style=\"margin-bottom:12px\">To: <a class=\"text-name\" href=\"/users/{to}/profile\">{E(name)}</a></p>"
                + "<div class=\"form-group\"><input id=\"rz-subject\" class=\"form-control input-field\" maxlength=\"256\" placeholder=\"Subject\"/></div>"
                + "<div class=\"form-group\"><textarea id=\"rz-body\" class=\"form-control input-field\" rows=\"8\" maxlength=\"5000\" placeholder=\"Write your message...\"></textarea></div>"
                + "<button id=\"rz-send\" type=\"button\" class=\"btn-primary-md\">Send</button> <span id=\"rz-result\" class=\"text-error\" role=\"status\"></span>") + PostScript
                + "<script>document.getElementById('rz-send').onclick=function(){var b=this;b.disabled=true;rzPost('/_h/privatemessages/v1/messages/send',{recipientId:" + to
                + ",subject:document.getElementById('rz-subject').value,body:document.getElementById('rz-body').value}).then(function(d){if(d.success)location.href='/my/messages#!/sent';"
                + "else{document.getElementById('rz-result').textContent=rzError(d);b.disabled=false}})}</script>");
        }
        if (path == "/groups/create")
        {
            var cost = ctx.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<Rbx.Api.Controllers.GroupOptions>>().Value.CreateCostRobux;
            return ("Create a Group", Section("Create a Group",
                "<div class=\"form-group\"><label class=\"text-label\">Name</label><input id=\"rz-name\" class=\"form-control input-field\" maxlength=\"50\" placeholder=\"Name your group\"/></div>"
                + "<div class=\"form-group\"><label class=\"text-label\">Description</label><textarea id=\"rz-desc\" class=\"form-control input-field\" rows=\"6\" maxlength=\"1000\"></textarea></div>"
                + "<div class=\"form-group\"><label><input id=\"rz-public\" type=\"checkbox\" checked/> Anyone can join</label></div>"
                + $"<button id=\"rz-create\" type=\"button\" class=\"btn-growth-md\">Create for {cost:N0} Robux</button> <span id=\"rz-result\" class=\"text-error\" role=\"status\"></span>") + PostScript
                + "<script>document.getElementById('rz-create').onclick=function(){var b=this;b.disabled=true;rzPost('/_h/groups/v1/groups/create',{name:document.getElementById('rz-name').value,"
                + "description:document.getElementById('rz-desc').value,publicGroup:document.getElementById('rz-public').checked}).then(function(d){if(d.id)location.href='/groups/'+d.id+'/group';"
                + "else{document.getElementById('rz-result').textContent=rzError(d);b.disabled=false}})}</script>");
        }
        if ((m = FavoritesPath().Match(path)).Success && long.TryParse(m.Groups[1].Value, out var owner))
        {
            var name = await db.Users.AsNoTracking().Where(u => u.Id == owner).Select(u => u.Username).SingleOrDefaultAsync();
            if (name is null) return null;
            var games = await db.ExperienceFavorites.AsNoTracking().Where(f => f.UserId == owner).OrderByDescending(f => f.CreatedAt).Take(50)
                .Join(db.Experiences.Where(e => e.IsPublic), f => f.ExperienceId, e => e.Id, (f, e) => new { e.RootPlaceId, e.Name }).ToListAsync();
            var items = await db.ItemFavorites.AsNoTracking().Where(f => f.UserId == owner).OrderByDescending(f => f.CreatedAt).Take(50)
                .Join(db.CatalogItems, f => f.CatalogItemId, i => i.Id, (f, i) => new { i.Id, i.Name }).ToListAsync();
            var hidden = (await LandingAssetsController.HeldFromAsync(ctx, db, items.Select(i => i.Id).ToList())).Concat(await DropGate.HiddenIdsAsync(db)).ToHashSet();
            items.RemoveAll(i => hidden.Contains(i.Id));
            return ("Favorites", Section($"{name}'s Favorite Games", Rows(games.Select(g => Line($"/games/{g.RootPlaceId}", g.Name, "")), "No favorite games."))
                + Section("Favorite Items", Rows(items.Select(i => Line($"/catalog/{i.Id}/item", i.Name, "")), "No favorite items.")));
        }
        if (path is "/develop" or "/develop/games") return ("Create", await DevelopBody(ctx, db, me));
        if ((m = InfoPath().Match(path)).Success)
        {
            var title = m.Groups[1].Value switch { "about-us" => "About Us", "terms" or "terms-of-service" => "Terms of Use", "privacy" => "Privacy Policy",
                "help" => "Help", "jobs" => "Jobs", "parents" => "Parents", "blog" => "Blog", _ => "Accessibility" };
            return (title, Section(title, "<p class=\"text-description\">Nothing has been published here yet.</p>"));
        }
        if (path.StartsWith("/abusereport", StringComparison.OrdinalIgnoreCase))
            return ("Report Abuse", Section("Report Abuse", "<p>Reporting is not set up on this site yet, so nothing can be sent from here.</p><p style=\"margin-top:12px\"><a href=\"#\" class=\"btn-control-md\" onclick=\"history.back();return false\">Back</a></p>"));
        return null;
    }

    // Create: what this person (or one of their groups) has made, by kind, with the usual 2021 menu on the left.
    static async Task<string> DevelopBody(HttpContext ctx, AppDb db, long me)
    {
        var groups = await db.GroupMembers.AsNoTracking().Where(g => g.UserId == me).Join(db.Groups, g => g.GroupId, g => g.Id, (g, grp) => new { grp.Id, grp.Name }).OrderBy(g => g.Name).Take(50).ToListAsync();
        var groupId = long.TryParse(ctx.Request.Query["Group"], out var gid) && groups.Any(g => g.Id == gid) ? gid : 0;
        var kinds = new (string Key, string Label, int Type)[] { ("experiences", "Experiences", 0), ("badges", "Badges", 0), ("shirts", "Shirts", 11), ("tshirts", "T-Shirts", 2), ("pants", "Pants", 12),
            ("models", "Models", 10), ("decals", "Decals", 13), ("audio", "Audio", 3) };
        var kind = kinds.FirstOrDefault(k => k.Key == ctx.Request.Query["View"].ToString().ToLowerInvariant());
        if (kind.Key is null) kind = kinds[0];
        var creatorType = groupId == 0 ? CreatorType.User : CreatorType.Group;
        var creator = groupId == 0 ? me : groupId;
        var owner = groupId == 0 ? "" : $"&Group={groupId}";
        var rows = new List<string>();
        static string Row(string link, string kindOfPicture, long pictureId, string name, string note) =>
            $"<li style=\"display:flex;gap:14px;align-items:center;padding:10px 0;border-bottom:1px solid rgba(127,127,127,.25)\"><a href=\"{link}\"><img data-rz-{kindOfPicture}=\"{pictureId}\" alt=\"\" width=70 height=70 style=\"border-radius:6px;background:rgba(127,127,127,.25)\"></a>"
            + $"<div style=\"flex:1;min-width:0\"><a class=\"text-name font-header-2\" href=\"{link}\">{E(name)}</a><div class=\"text-description\">{E(note)}</div></div></li>";
        if (kind.Key == "experiences")
        {
            var games = await db.Experiences.AsNoTracking().Where(e => e.CreatorType == creatorType && e.CreatorTargetId == creator).OrderByDescending(e => e.UpdatedAt).Take(100).ToListAsync();
            rows.AddRange(games.Select(g => Row($"/games/{g.RootPlaceId}", "game", g.Id, g.Name, $"{(g.IsPublic ? "Public" : "Private")} · {g.Visits:N0} visits · updated {g.UpdatedAt.ToString("M/d/yyyy", System.Globalization.CultureInfo.InvariantCulture)}")));
        }
        else if (kind.Key == "badges")
        {
            var universes = await db.Experiences.AsNoTracking().Where(e => e.CreatorType == creatorType && e.CreatorTargetId == creator).Select(e => e.Id).ToListAsync();
            var badges = await db.Badges.AsNoTracking().Where(b => universes.Contains(b.UniverseId)).OrderByDescending(b => b.UpdatedAt).Take(100).ToListAsync();
            rows.AddRange(badges.Select(b => Row($"/badges/{b.Id}", "badge", b.Id, b.Name, $"{(b.IsEnabled ? "Enabled" : "Disabled")} · updated {b.UpdatedAt.ToString("M/d/yyyy", System.Globalization.CultureInfo.InvariantCulture)}")));
        }
        else
        {
            var items = await db.CatalogItems.AsNoTracking().Where(i => i.CreatorType == creatorType && i.CreatorTargetId == creator && i.AssetTypeId == kind.Type && i.TakenDownAt == null)
                .OrderByDescending(i => i.UpdatedAt).Take(100).ToListAsync();
            rows.AddRange(items.Select(i => Row($"/catalog/{i.Id}/item", "asset", i.Id, i.Name, (i.IsForSale && i.PriceRobux is { } price ? $"On sale for {price:N0} Robux" : "Off sale") + $" · updated {i.UpdatedAt.ToString("M/d/yyyy", System.Globalization.CultureInfo.InvariantCulture)}")));
        }
        var menu = string.Concat(kinds.Select(k => $"<li><a href=\"/develop?View={k.Key}{owner}\" style=\"display:block;padding:9px 14px;{(k.Key == kind.Key ? "font-weight:700;background:rgba(127,127,127,.2);" : "")}border-radius:4px\">{k.Label}</a></li>"));
        var tabs = $"<a href=\"/develop?View={kind.Key}\" class=\"btn-control-md\" style=\"{(groupId == 0 ? "font-weight:700;" : "")}\">My Creations</a> "
            + (groups.Count == 0 ? "" : "<select id=\"rz-group\" class=\"input-field\" style=\"height:34px;margin-left:8px\"><option value=\"0\">Group Creations</option>"
                + string.Concat(groups.Select(g => $"<option value=\"{g.Id}\"{(g.Id == groupId ? " selected" : "")}>{E(g.Name)}</option>")) + "</select>");
        return "<div class=\"section\" style=\"max-width:970px;margin:0 auto\"><div class=\"container-header\"><h1>Create</h1></div><div class=\"section-content\">"
            + $"<div style=\"margin-bottom:14px\">{tabs}</div><div style=\"display:flex;gap:18px;align-items:flex-start\"><ul style=\"width:190px;flex:none;list-style:none;margin:0;padding:0\">{menu}</ul>"
            + $"<div style=\"flex:1;min-width:0\"><div style=\"display:flex;justify-content:space-between;align-items:center;margin-bottom:6px\"><h2 style=\"margin:0\">{(groupId == 0 ? "My" : "Group")} {kind.Label}</h2>"
            + (kind.Key == "experiences" || kind.Type is 11 or 2 or 12 ? "<a class=\"btn-primary-md\" href=\"/creator-hub\">Create</a>" : "") + "</div>"
            + (rows.Count == 0 ? $"<p class=\"text-description\" style=\"padding:14px 0\">Nothing here yet.</p>" : $"<ul style=\"list-style:none;margin:0;padding:0\">{string.Concat(rows)}</ul>")
            + "</div></div></div></div>"
            + "<script>(function(){var g=document.getElementById('rz-group');if(g)g.onchange=function(){location.href='/develop?View='+encodeURIComponent('" + kind.Key + "')+(g.value!=='0'?'&Group='+g.value:'')};"
            + "function fill(attr,url){var im=[].slice.call(document.querySelectorAll('img['+attr+']'));if(!im.length)return;fetch(url+im.map(function(i){return i.getAttribute(attr)}).join(',')+'&size=150x150&format=png').then(function(r){return r.json()}).then(function(j){(j.data||[]).forEach(function(d){im.forEach(function(i){if(i.getAttribute(attr)==d.targetId&&d.imageUrl)i.src=d.imageUrl})})}).catch(function(){})}"
            + "fill('data-rz-game','/_h/thumbnails/v1/games/icons?universeIds=');fill('data-rz-asset','/_h/thumbnails/v1/assets?assetIds=');fill('data-rz-badge','/_h/thumbnails/v1/badges/icons?badgeIds=')})()</script>";
    }

    static async Task<string> SettingsBody(HttpContext ctx, AppDb db, long me)
    {
        var premium = await ctx.RequestServices.GetRequiredService<Rbx.Api.Premium.PremiumService>().IsActiveAsync(me, DateTime.UtcNow);
        return "<style>#rz-ext .rz-cols{display:flex;gap:16px;align-items:flex-start}#rz-ext .rz-menu{width:190px;flex:none;margin:0}#rz-ext .rz-panel{flex:1;min-width:0}"
            + "#rz-ext .rz-row{display:flex;justify-content:space-between;align-items:center;gap:16px;padding:9px 0}#rz-ext .rz-row p{margin:2px 0 0}@media(max-width:640px){#rz-ext .rz-row{flex-direction:column;align-items:stretch;gap:6px}#rz-ext .rz-control,#rz-ext .rz-row select,#rz-ext .rz-row input{width:100%!important}}"
            + "#rz-ext .rz-control{display:flex;flex-wrap:wrap;gap:8px;justify-content:flex-end;align-items:center;max-width:62%}#rz-ext .rz-control .input-field{width:220px}"
            + "#rz-ext .rz-control textarea.input-field{width:420px;height:auto}#rz-ext select.rz-select{width:280px;height:34px}</style>"
            + $"<div id=\"rz-settings\" style=\"display:none\" data-user=\"{me}\" data-themes=\"{string.Join(",", AppThemes.Names)}\" data-premium=\"{(premium ? "true" : "false")}\"></div>"
            + $"<script src=\"/brand/settings2021.js?v={SiteRewrite.Stamp}\"></script>";
    }

    static string ConfigureBody(long group) =>
        "<style>#rz-configure .rz-cols{display:flex;gap:16px;align-items:flex-start}#rz-configure .rz-menu{width:190px;flex:none;margin:0}#rz-configure .rz-panel{flex:1;min-width:0}"
        + "#rz-configure .rz-gap{margin-top:10px}#rz-configure .rz-back{margin-bottom:6px}#rz-configure .rz-row{padding:8px 0}#rz-configure .rz-member{display:flex;justify-content:space-between;align-items:center}"
        + "#rz-configure .rz-rolerow{display:flex;gap:8px;align-items:center}#rz-configure .rz-rolerow .input-field{width:220px}#rz-configure .rz-rolerow .rz-rank{width:80px}#rz-configure select{width:200px;height:28px}"
        + "#rz-configure input[type=file]{display:inline-block}</style>"
        + $"<div id=\"rz-configure\" data-group=\"{group}\"></div><script src=\"/brand/configure2021.js?v={SiteRewrite.Stamp}\"></script>";

    // The current page, with its own header, menu and footer put away.
    static string Framed(string source) =>
        $"<iframe id=\"rz-frame\" sandbox=\"allow-scripts allow-same-origin allow-forms allow-popups allow-modals allow-downloads\" src=\"{E(source)}\" style=\"width:100%;border:0;height:calc(100vh - 90px);min-height:640px;border-radius:8px\"></iframe>"
        + "<script>document.getElementById('rz-frame').addEventListener('load',function(){var d=this.contentDocument;if(!d)return;var s=d.createElement('style');"
        + "s.textContent='#header,#navigation-container,.left-nav,.rbx-left-col,#footer-container,.container-footer,#chat-container,.search-overlay{display:none!important}"
        + "#container-main,.container-main,#wrap,#wrap main,#content{margin-left:0!important;margin-right:0!important;padding-top:0!important;padding-left:0!important;margin-top:0!important}';d.head.appendChild(s)})</script>";

    static async Task<(string, string)?> BadgeSection(HttpContext ctx, AppDb db, long id)
    {
        var badge = await db.Badges.AsNoTracking().FirstOrDefaultAsync(b => b.Id == id);
        if (badge is null || (await Rbx.Api.Infrastructure.PlacePermissions.HiddenAsync(ctx, db, [badge.UniverseId])).Count > 0) return null;
        var game = await db.Experiences.AsNoTracking().Where(e => e.Id == badge.UniverseId).Select(e => new { e.RootPlaceId, e.Name }).SingleOrDefaultAsync();
        var won = await db.UserBadges.CountAsync(u => u.BadgeId == id);
        var since = DateTime.UtcNow.AddDays(-1);
        var recent = await db.UserBadges.CountAsync(u => u.BadgeId == id && u.AwardedAt >= since);
        return (badge.Name, Section(badge.Name, "<div style=\"display:flex;gap:24px;flex-wrap:wrap\">"
            + $"<img src=\"{PlainPicture}\" alt=\"\" style=\"width:230px;height:230px\"/><div style=\"flex:1;min-width:260px\">"
            + (game is null ? "" : $"<p><span class=\"text-label\">By </span><a class=\"text-name\" href=\"/games/{game.RootPlaceId}\">{E(game.Name)}</a></p>")
            + $"<p style=\"margin:14px 0\">{E(badge.Description)}</p>"
            + $"<p><span class=\"text-label\">Won Yesterday</span> {recent:N0}</p><p><span class=\"text-label\">Won Ever</span> {won:N0}</p>"
            + $"<p><span class=\"text-label\">Updated</span> {badge.UpdatedAt.ToString("M/d/yyyy", System.Globalization.CultureInfo.InvariantCulture)}</p></div></div>"));
    }

    // Old 2021 addresses that belong to a page under another name.
    static string? Moved(HttpContext ctx, string path)
    {
        var trimmed = path.TrimEnd('/');
        var keyword = Uri.EscapeDataString(ctx.Request.Query["Keyword"].ToString() is { Length: > 0 } k ? k : ctx.Request.Query["keyword"].ToString());
        if (trimmed == "/games/refer" && long.TryParse(ctx.Request.Query["PlaceId"], out var place)) return $"/games/{place}";
        if (trimmed is "/catalog/browse.aspx" or "/develop/library") return "/catalog?Keyword=" + keyword;
        if (trimmed == "/gamecards/redeem") return "/redeem";
        if (trimmed == "/developer") return "/develop";
        if (TradeCounterPath().IsMatch(trimmed)) return "/trades";
        if (trimmed == "/upgrades/robux.aspx") return "/upgrades/robux";
        if (trimmed == "/plus") return "/premium/membership";
        if (trimmed == "/my/character.aspx") return "/my/avatar";
        if (trimmed == "/communities/create") return "/groups/create";
        if (trimmed == "/search/communities") return "/search/groups?keyword=" + keyword;
        if (trimmed == "/newlogin") return "/develop/games";
        if (trimmed.StartsWith("/help", StringComparison.Ordinal)) return "/info/help";
        return null;
    }

    [GeneratedRegex(@"^/badges/(\d+)(/[^/]*)?$")] private static partial Regex BadgePath();
    [GeneratedRegex(@"^/trades/\d+/counter$")] private static partial Regex TradeCounterPath();
    [GeneratedRegex(@"^/users/(\d+)/favorites$")] private static partial Regex FavoritesPath();
    [GeneratedRegex(@"^/info/(about-us|terms|terms-of-service|privacy|help|jobs|parents|blog|accessibility)$")] private static partial Regex InfoPath();
    [GeneratedRegex(@"^/users/\d+/friends$")] private static partial Regex OtherFriendsPath();
}
