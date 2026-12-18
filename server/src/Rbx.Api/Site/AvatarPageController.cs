using Microsoft.AspNetCore.Mvc;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;






[ApiController]
public class AvatarPageController(AppDb db, SiteShell shell) : ControllerBase
{
    [HttpGet("/my/avatar")]
    [HttpGet("/my/character.aspx")]
    public async Task<IActionResult> Page()
    {
        if (HttpContext.CurrentUserOrNull() is not { } me) return Redirect("/login?ReturnUrl=" + Uri.EscapeDataString("/my/avatar"));
        var html = CapturedPage.Compose(shell, shell.For(me, await shell.AccountAsync(db, me.Id)), "avatar", "Avatar", "Avatar - Roblox");
        return Content(html, "text/html; charset=utf-8");
    }
}
