using Microsoft.AspNetCore.Mvc;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;






[ApiController]
public class ChartsPageController(AppDb db, SiteShell shell) : ControllerBase
{
    [HttpGet("/discover")]
    public IActionResult Discover() => Redirect("/charts" + Request.QueryString);

    [HttpGet("/charts")]
    public async Task<IActionResult> Charts()
    {
        if (HttpContext.CurrentUserOrNull() is not { } me) return Redirect("/login?ReturnUrl=%2Fcharts");
        return Content(CapturedPage.Compose(shell, shell.For(me, await shell.AccountAsync(db, me.Id)), "charts", "Games", "Charts - Roblox"), "text/html; charset=utf-8");
    }
}
