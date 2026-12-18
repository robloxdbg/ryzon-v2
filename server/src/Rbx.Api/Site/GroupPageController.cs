using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;





[ApiController]
public class GroupPageController(AppDb db, SiteShell shell) : ControllerBase
{
    record Templates(string Main, string Head, string Scripts, string PageTemplates, string LegacyPage);
    static Templates? _t;

    Templates Load()
    {
        if (_t is not null) return _t;
        string R(string f) => SiteRewrite.Html(System.IO.File.ReadAllText(Path.Combine(shell.Root, "group", f)));
        return _t = new Templates(R("main.tpl.html"), R("head.tpl.html"), R("scripts.tpl.html"), R("templates.tpl.html"), R("legacy-page.tpl.html"));
    }

    
    
    const string NoRightAd = "<style data-source=\"rbx-revival: right ad slot hidden\">#container-main > .content{max-width:970px}</style>";

    
    [HttpGet("/groups/create")]
    public async Task<IActionResult> Create([FromServices] Microsoft.Extensions.Options.IOptions<Rbx.Api.Controllers.GroupOptions> opt)
    {
        if (HttpContext.CurrentUserOrNull() is not { } me) return Redirect("/login?ReturnUrl=%2Fgroups%2Fcreate");
        string R(string f) => System.IO.File.ReadAllText(Path.Combine(shell.Root, "group-create", f));
        var main = R("main.tpl.html").Replace("[[RBX:FEE]]", opt.Value.CreateCostRobux.ToString("N0", System.Globalization.CultureInfo.InvariantCulture));
        var html = SiteShell.WithMain(shell.For(me, await shell.AccountAsync(db, me.Id)), main, "CreateGroup", R("head.tpl.html"), R("scripts.tpl.html"), null);
        html = html.Replace("<title>Home - Roblox</title>", "<title>Create Group - Roblox</title>");
        return Content(html, "text/html; charset=utf-8");
    }

    [HttpGet("/groups/{id:long}")]
    [HttpGet("/groups/{id:long}/{slug}")]
    [HttpGet("/communities/{id:long}")]          
    [HttpGet("/communities/{id:long}/{slug}")]
    public async Task<IActionResult> Group(long id, string? slug)
    {
        if (HttpContext.CurrentUserOrNull() is not { } me) return Redirect("/login?ReturnUrl=" + Uri.EscapeDataString(Request.Path));
        var name = await db.Groups.AsNoTracking().Where(g => g.Id == id).Select(g => g.Name).FirstOrDefaultAsync();
        if (name is null) return NotFound();
        var canonical = GamePageController.Slug(name);
        var prefix = Request.Path.StartsWithSegments("/communities") ? "communities" : "groups";
        if (slug != canonical) return Redirect($"/{prefix}/{id}/{canonical}{Request.QueryString}");
        var t = Load();
        var html = SiteShell.WithMain(shell.For(me, await shell.AccountAsync(db, me.Id)), t.Main.Replace("[[RBX:ADRIGHT]]", NoRightAd),
            "GroupDetails", t.Head, t.Scripts, t.PageTemplates, legacyPage: t.LegacyPage);
        html = html.Replace("<title>Home - Roblox</title>", $"<title>{System.Net.WebUtility.HtmlEncode(name)} - Roblox</title>");
        return Content(html, "text/html; charset=utf-8");
    }
}
