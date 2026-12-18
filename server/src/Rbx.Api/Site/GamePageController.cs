using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;






[ApiController]
public partial class GamePageController(AppDb db, SiteShell shell) : ControllerBase
{
    record Templates(string Main, string Head, string Scripts, string PageTemplates, string LegacyPage);
    static Templates? _t;

    Templates Load()
    {
        if (_t is not null) return _t;
        string R(string f) => SiteRewrite.Html(System.IO.File.ReadAllText(Path.Combine(shell.Root, "game", f)));
        return _t = new Templates(R("main.tpl.html"), R("head.tpl.html"), R("scripts.tpl.html"), R("templates.tpl.html"), R("legacy-page.tpl.html"));
    }

    [GeneratedRegex("[^a-zA-Z0-9]+")] private static partial Regex NonAlnum();

    
    public static string Slug(string name)
    {
        var s = NonAlnum().Replace(name.Replace("'", ""), "-").Trim('-');
        return s.Length == 0 ? "unnamed" : s;
    }

    const string NoRightAd = "<style data-source=\"rbx-revival: right ad slot hidden\">#container-main > .content{max-width:970px}</style>";

    static readonly System.Text.Json.JsonSerializerOptions Pascal = new() { PropertyNamingPolicy = null }; 

    static string H(object? v) => WebUtility.HtmlEncode(Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "");

    [HttpGet("/games/{placeId:long}")]
    [HttpGet("/games/{placeId:long}/{slug}")]
    public async Task<IActionResult> Game(long placeId, string? slug)
    {
        if (HttpContext.CurrentUserOrNull() is not { } me) return Redirect("/login?ReturnUrl=" + Uri.EscapeDataString(Request.Path));
        var g = await db.Experiences.AsNoTracking().FirstOrDefaultAsync(e => e.RootPlaceId == placeId);
        if (g is null || (!g.IsPublic && !(g.CreatorType == CreatorType.User && g.CreatorTargetId == me.Id))) return NotFound();
        var canonical = Slug(g.Name);
        if (slug != canonical) return Redirect($"/games/{placeId}/{canonical}");

        string creatorUrl, creatorLabel;
        if (g.CreatorType == CreatorType.Group)
        {
            var name = await db.Groups.AsNoTracking().Where(x => x.Id == g.CreatorTargetId).Select(x => x.Name).FirstOrDefaultAsync() ?? "";
            (creatorUrl, creatorLabel) = ($"/communities/{g.CreatorTargetId}/{Slug(name)}", name); 
        }
        else
        {
            var name = await db.Users.AsNoTracking().Where(x => x.Id == g.CreatorTargetId).Select(x => x.Username).FirstOrDefaultAsync() ?? "";
            (creatorUrl, creatorLabel) = ($"/users/{g.CreatorTargetId}/profile/", "@" + name);
        }
        var robux = await db.Users.AsNoTracking().Where(u => u.Id == me.Id).Select(u => u.Robux).FirstAsync();
        var creatorVerified = g.CreatorType == CreatorType.User && await db.Users.AnyAsync(u => u.Id == g.CreatorTargetId && u.HasVerifiedBadge);
        var favorited = await db.ExperienceFavorites.AnyAsync(f => f.UserId == me.Id && f.ExperienceId == g.Id);

        var t = Load();
        var main = t.Main
            .Replace("[[RBX:NAME]]", H(g.Name)).Replace("[[RBX:PLACEID]]", H(g.RootPlaceId)).Replace("[[RBX:UNIVERSEID]]", H(g.Id))
            .Replace("[[RBX:SLUG]]", H(canonical)).Replace("[[RBX:RETURNURL]]", Uri.EscapeDataString($"/games/{g.RootPlaceId}/{canonical}"))
            .Replace("[[RBX:CREATORURL]]", H(creatorUrl)).Replace("[[RBX:CREATORID]]", H(g.CreatorTargetId)).Replace("[[RBX:VERIFIEDHIDDEN]]", creatorVerified ? "" : "hidden").Replace("[[RBX:CREATORLABEL]]", H(creatorLabel))
            
            
            
            .Replace("[[RBX:ADTOP]]", "").Replace("[[RBX:ADRIGHT]]", NoRightAd)
            .Replace("[[RBX:PAGEID]]", Guid.NewGuid().ToString()).Replace("[[RBX:VIEWERID]]", H(me.Id)).Replace("[[RBX:FAVORITED]]", favorited ? "favorited" : "").Replace("[[RBX:ROBUX]]", H(robux));
        var html = SiteShell.WithMain(shell.For(me, await shell.AccountAsync(db, me.Id)), main, "GameDetail", t.Head, t.Scripts, t.PageTemplates, legacyPage: t.LegacyPage);
        html = html.Replace("<title>Home - Roblox</title>", $"<title>{H(g.Name)} - Roblox</title>");
        return Content(html, "text/html; charset=utf-8");
    }

    

    static string _voting = "";
    string VotingTemplate() => _voting.Length > 0 ? _voting : _voting = System.IO.File.ReadAllText(Path.Combine(shell.Root, "game", "votingservice.tpl.html"));

    
    
    public static string VoteText(long n) =>
        n >= 1_000_000 ? $"{n / 1_000_000}M+" : n >= 10_000 ? $"{n / 1_000}K+" : n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);

    async Task<(Experience Game, int Up, int Down, bool? Mine)> VoteState(long placeId, long viewer)
    {
        var g = await db.Experiences.AsNoTracking().FirstOrDefaultAsync(e => e.RootPlaceId == placeId);
        if (g is null || !await PlacePermissions.CanSee(HttpContext, db, g)) throw ApiException.NotFound("The place does not exist.");
        var up = await db.ExperienceVotes.CountAsync(v => v.ExperienceId == g.Id && v.Up);
        var down = await db.ExperienceVotes.CountAsync(v => v.ExperienceId == g.Id && !v.Up);
        var mine = await db.ExperienceVotes.Where(v => v.ExperienceId == g.Id && v.UserId == viewer).Select(v => (bool?)v.Up).FirstOrDefaultAsync();
        return (g, up, down, mine);
    }

    
    [HttpGet("/games/votingservice/{placeId:long}")]
    public async Task<IActionResult> VotingService(long placeId)
    {
        var me = HttpContext.RequireUser();
        var (_, up, down, mine) = await VoteState(placeId, me.Id);
        var html = VotingTemplate().Replace("[[RBX:PLACEID]]", H(placeId)).Replace("[[RBX:UPTEXT]]", H(VoteText(up))).Replace("[[RBX:DOWNTEXT]]", H(VoteText(down)))
            .Replace("[[RBX:UP]]", H(up)).Replace("[[RBX:DOWN]]", H(down))
            .Replace("[[RBX:HASVOTED]]", mine is null ? "" : "has-voted")
            .Replace("[[RBX:UPSELECTED]]", mine == true ? "selected" : "").Replace("[[RBX:DOWNSELECTED]]", mine == false ? "selected" : "");
        return Content(html, "text/html; charset=utf-8");
    }

    
    
    
    
    
    [HttpPost("/voting/vote")]
    public async Task<IActionResult> Vote([FromQuery] long assetId, [FromQuery] string? vote)
    {
        var me = HttpContext.RequireUser();
        var (g, _, _, _) = await VoteState(assetId, me.Id);
        bool? want = vote switch { "true" => true, "false" => false, _ => null };
        if (!await db.ExperiencePlays.AnyAsync(p => p.UserId == me.Id && p.ExperienceId == g.Id))
            return new JsonResult(new { Success = false, ModalType = "PlayGame", Model = (object?)null }, Pascal);
        var row = await db.ExperienceVotes.FirstOrDefaultAsync(v => v.ExperienceId == g.Id && v.UserId == me.Id);
        if (want is null) { if (row is not null) db.ExperienceVotes.Remove(row); }
        else if (row is null) db.ExperienceVotes.Add(new ExperienceVote { ExperienceId = g.Id, UserId = me.Id, Up = want.Value });
        else row.Up = want.Value;
        await db.SaveChangesAsync();
        var (_, up, down, mine) = await VoteState(assetId, me.Id);
        return new JsonResult(new { Success = true, ModalType = (string?)null, Model = new { UpVotes = up, DownVotes = down, UserVote = mine } }, Pascal);
    }

    
    
    // /games/getgamepassesinnerpartial (the Store tab's pass cards) is GamePurchasesController.PassCards.

    [HttpPost("/favorite/toggle")]
    public async Task<object> ToggleFavorite([FromForm(Name = "assetID")] long assetId)
    {
        var me = HttpContext.RequireUser();
        var (g, _, _, _) = await VoteState(assetId, me.Id);
        var row = await db.ExperienceFavorites.FindAsync(me.Id, g.Id);
        if (row is null) db.ExperienceFavorites.Add(new ExperienceFavorite { UserId = me.Id, ExperienceId = g.Id });
        else db.ExperienceFavorites.Remove(row);
        await db.SaveChangesAsync();
        return new { success = true };
    }
}
