using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;






[ApiController]
public class ProfilePageController(AppDb db, SiteShell shell) : ControllerBase
{
    record Templates(string Main, string Card, string Slide, string FavSection, string FavCard, string Head, string Scripts, string PageTemplates, string Base, string LegacyPage);
    static Templates? _t;

    Templates Load()
    {
        if (_t is not null) return _t;
        var dir = Path.Combine(shell.Root, "profile");
        string R(string f) => System.IO.File.ReadAllText(Path.Combine(dir, f));
        return _t = new Templates(R("main.tpl.html"), R("game-card.tpl"), R("game-slide.tpl"), R("fav-section.tpl"), R("fav-card.tpl"),
            R("head.tpl.html"), R("scripts.tpl.html"), R("templates.tpl.html"), R("base.tpl.html"), R("legacy-page.tpl.html"));
    }

    static string H(object? v) => WebUtility.HtmlEncode(Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "");
    static string B(bool v) => v ? "true" : "false";

    
    public static string Abbrev(long n) => n >= 1_000_000 ? $"{n / 1_000_000}M+" : n >= 1_000 ? $"{n / 1_000}K+" : n.ToString();

    static string Fill(string tpl, IReadOnlyDictionary<string, string> values)
    {
        var sb = new StringBuilder(tpl);
        foreach (var (k, v) in values) sb.Replace($"[[RBX:{k}]]", v);
        return sb.ToString();
    }

    [HttpGet("/users/{id:long}/profile")]
    public async Task<IActionResult> Profile(long id)
    {
        var me = HttpContext.RequireUser();
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id);
        if (user is null) return NotFound();
        var t = Load();
        var self = me.Id == id;
        var (a, b) = me.Id < id ? (me.Id, id) : (id, me.Id);
        var areFriends = !self && await db.Friendships.AnyAsync(f => f.UserA == a && f.UserB == b);
        var incoming = !self && await db.FriendRequests.AnyAsync(r => r.FromUserId == id && r.ToUserId == me.Id);
        var outgoing = !self && await db.FriendRequests.AnyAsync(r => r.FromUserId == me.Id && r.ToUserId == id);
        var isFollowing = !self && await db.Follows.AnyAsync(f => f.FollowerId == me.Id && f.FolloweeId == id);

        var hasSocial = await db.UserSocialLinks.AnyAsync(l => l.UserId == id);
        var v = new Dictionary<string, string>
        {
            
            ["PROFILEUSERID"] = id.ToString(),
            ["FRIENDSCOUNT"] = (await db.Friendships.CountAsync(f => f.UserA == id || f.UserB == id)).ToString(),
            ["FOLLOWERSCOUNT"] = (await db.Follows.CountAsync(f => f.FolloweeId == id)).ToString(),
            ["FOLLOWINGSCOUNT"] = (await db.Follows.CountAsync(f => f.FollowerId == id)).ToString(),
            ["AREFRIENDS"] = B(areFriends),
            ["FRIENDURL"] = $"/users/{id}/friends#!/friends",
            ["INCOMINGFRIENDREQUESTPENDING"] = B(incoming),
            ["MAYSENDFRIENDINVITATION"] = B(!self && !areFriends && !incoming && !outgoing),
            ["FRIENDREQUESTPENDING"] = B(outgoing),
            ["MAYFOLLOW"] = B(!self && !isFollowing),
            ["ISFOLLOWING"] = B(isFollowing),
            ["CANMESSAGE"] = B(!self),
            ["MESSAGESDISABLED"] = "false",
            ["MESSAGEURL"] = $"/messages/compose?recipientId={id}",
            ["CANBEFOLLOWED"] = "false",          
            ["CANTRADE"] = "false",               
            ["ISBLOCKBUTTONVISIBLE"] = "false",   
            ["GETFOLLOWSCRIPT"] = "",
            ["ISMOREBTNVISIBLE"] = B(!self),
            ["ISVIEWEEBLOCKED"] = "false",
            ["MAYIMPERSONATE"] = "false",
            ["MAYUPDATESTATUS"] = "false",
            ["UPDATESTATUSURL"] = "",
            ["STATUSTEXT"] = H(user.Status),
            ["STATUSDATE"] = "1/1/0001 12:00:00 AM", 
            ["EDITSTATUSMAXLENGTH"] = "254",
            ["ISCHATDISABLEDBYPRIVACYSETTING"] = "false",
            ["ANGULARPRESENCESTATUSENABLED"] = "false",
            
            ["HEADERDATAJSON"] = JsonSerializer.Serialize(new { profileusername = user.Username, previoususernames = "" }).Replace("</", "<\\/"),
            ["DISPLAYNAME"] = H(user.DisplayName),
            ["USERNAME"] = H(user.Username),
            ["VERIFIEDHIDDEN"] = user.HasVerifiedBadge ? "" : "hidden",
            ["USERID"] = id.ToString(),
            ["VIEWERID"] = me.Id.ToString(),
            ["PREMIUMICON"] = await db.PremiumMemberships.AnyAsync(p => p.UserId == id && p.ExpiresAt > DateTime.UtcNow)
                ? "<span class=\"icon-premium-medium\"></span>" : "",
            
            ["SOCIALLINKS"] = hasSocial ? $"<social-link-icon-list target-type=\"user\" target-id=\"{id}\"></social-link-icon-list>" : "",
            ["SOCIALMODULE"] = hasSocial ? ", socialLinksJumbotron" : "",
            
            
            ["FRIENDSCAROUSEL"] = "<div id=\"friends-carousel-container\"></div>",
            
            ["DESCRIPTION"] = string.IsNullOrWhiteSpace(user.About) ? ""
                : $"<div class=\"profile-about-content\"><pre id=\"profile-about-text\" class=\"text profile-about-content-text linkify\" ng-non-bindable>{H(user.About)}</pre></div>",
        };

        
        var games = await db.Experiences.AsNoTracking()
            .Where(e => e.CreatorType == CreatorType.User && e.CreatorTargetId == id && e.IsPublic)
            .OrderByDescending(e => e.Visits).ThenBy(e => e.Id)
            .Select(e => new
            {
                e.Id, e.RootPlaceId, e.Name, e.Description, e.Visits,
                Up = db.ExperienceVotes.Count(x => x.ExperienceId == e.Id && x.Up),
                Down = db.ExperienceVotes.Count(x => x.ExperienceId == e.Id && !x.Up),
            }).Take(50).ToListAsync();
        var thumb = H("{\"Final\":false,\"Url\":null,\"RetryUrl\":null,\"UserId\":0,\"EndpointType\":\"Avatar\"}"); 
        var cards = new StringBuilder(); var slides = new StringBuilder();
        for (var i = 0; i < games.Count; i++)
        {
            var g = games[i];
            var votes = g.Up + g.Down;
            var gv = new Dictionary<string, string>
            {
                ["INDEX"] = i.ToString(), ["POSITION"] = (i + 1).ToString(), ["PLACEID"] = g.RootPlaceId.ToString(),
                ["NAME"] = H(g.Name), ["DESCRIPTION"] = H(g.Description), ["PLAYING"] = "0", ["VISITS"] = Abbrev(g.Visits),
                ["VOTEPCT"] = votes == 0 ? "" : $"{Math.Round(100.0 * g.Up / votes)}%",
                ["VOTEHIDDEN"] = votes == 0 ? "hidden" : "", ["NOVOTEHIDDEN"] = votes == 0 ? "" : "hidden",
                ["ACTIVE"] = i == 0 ? "active" : "", ["THUMBJSON"] = thumb,
            };
            cards.Append(Fill(t.Card, gv)).Append('\n');
            slides.Append(Fill(t.Slide, gv)).Append('\n');
        }
        v["GAMECARDS"] = cards.ToString(); v["GAMESLIDES"] = slides.ToString(); v["GAMECOUNT"] = games.Count.ToString();

        
        var favs = await db.ExperienceFavorites.AsNoTracking().Where(f => f.UserId == id)
            .Join(db.Experiences.Where(e => e.IsPublic), f => f.ExperienceId, e => e.Id, (f, e) => new
            {
                f.CreatedAt, e.Id, e.RootPlaceId, e.Name,
                Up = db.ExperienceVotes.Count(x => x.ExperienceId == e.Id && x.Up),
                Down = db.ExperienceVotes.Count(x => x.ExperienceId == e.Id && !x.Up),
            }).OrderByDescending(x => x.CreatedAt).Take(6).ToListAsync();
        var favCards = new StringBuilder();
        foreach (var g in favs)
        {
            var votes = g.Up + g.Down;
            favCards.Append(Fill(t.FavCard, new Dictionary<string, string>
            {
                ["PLACEID"] = g.RootPlaceId.ToString(), ["NAME"] = H(g.Name), ["PLAYING"] = "0", ["THUMBJSON"] = thumb,
                ["VOTEPCT"] = votes == 0 ? "" : $"{Math.Round(100.0 * g.Up / votes)}%",
                ["VOTEHIDDEN"] = votes == 0 ? "hidden" : "", ["NOVOTEHIDDEN"] = votes == 0 ? "" : "hidden",
            })).Append('\n');
        }
        v["FAVSECTION"] = favs.Count == 0 ? "" : Fill(t.FavSection, new Dictionary<string, string> { ["FAVCARDS"] = favCards.ToString(), ["USERID"] = id.ToString() });

        var main = Fill(t.Main, v);
        var html = SiteShell.WithMain(shell.For(me, await shell.AccountAsync(db, me.Id)), SiteRewrite.Html(main), "Profile", SiteRewrite.Html(t.Head), SiteRewrite.Html(t.Scripts), SiteRewrite.Html(t.PageTemplates), SiteRewrite.Html(t.Base),
            legacyPage: string.IsNullOrWhiteSpace(t.LegacyPage) ? null : SiteRewrite.Html(t.LegacyPage));
        return Content(html, "text/html; charset=utf-8");
    }
}
