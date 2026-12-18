using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;






[ApiController]
public class FriendsPageController(AppDb db, SiteShell shell) : ControllerBase
{
    
    [HttpGet("/users/friends")]
    public Task<IActionResult> Mine() => Page(null);

    [HttpGet("/users/{id:long}/friends")]
    public Task<IActionResult> Friends(long id) => Page(id);

    async Task<IActionResult> Page(long? id)
    {
        if (HttpContext.CurrentUserOrNull() is not { } me) return Redirect("/login?ReturnUrl=" + Uri.EscapeDataString(Request.Path));
        if (id is { } uid && !await db.Users.AnyAsync(u => u.Id == uid)) return NotFound();
        var html = CapturedPage.Compose(shell, shell.For(me, await shell.AccountAsync(db, me.Id)), "friends", "Friends", "Friends - Roblox");
        return Content(html, "text/html; charset=utf-8");
    }
}
