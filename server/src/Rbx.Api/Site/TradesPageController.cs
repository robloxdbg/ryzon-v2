using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;







[ApiController]
public class TradesPageController(AppDb db, SiteShell shell) : ControllerBase
{
    static readonly Lazy<string> Script = new(() => System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Site", "trades.js")).Replace("</script", "<\\/script"));

    [HttpGet("/trades")]
    [HttpGet("/trade")]
    [HttpGet("/my/money.aspx")]
    public Task<IActionResult> List() => Page();

    [HttpGet("/trades/{tradeId:long}/counter")]
    public Task<IActionResult> Counter(long tradeId) => Page();

    [HttpGet("/users/{userId:long}/trade")]
    public async Task<IActionResult> NewTrade(long userId) =>
        await db.Users.AnyAsync(u => u.Id == userId) ? await Page() : NotFound();

    async Task<IActionResult> Page()
    {
        if (HttpContext.CurrentUserOrNull() is not { } me) return Redirect("/login?ReturnUrl=" + Uri.EscapeDataString(Request.Path + Request.QueryString));
        var html = CapturedPage.Compose(shell, shell.For(me, await shell.AccountAsync(db, me.Id)), "trades", "Trades", "Trades - Roblox",
            main => main.Replace("[[RBX:ME]]", me.Id.ToString()).Replace("[[RBX:TRADESCRIPT]]", "<script>" + Script.Value + "</script>"));
        return Content(html, "text/html; charset=utf-8");
    }
}
