using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;





[ApiController]
public class CatalogPageController(AppDb db, SiteShell shell) : ControllerBase
{
    [HttpGet("/catalog")]
    public async Task<IActionResult> Catalog()
    {
        if (HttpContext.CurrentUserOrNull() is not { } me) return Redirect("/login?ReturnUrl=%2Fcatalog");
        return Content(CapturedPage.Compose(shell, shell.For(me, await shell.AccountAsync(db, me.Id)), "catalog", "Catalog", "Catalog - Roblox"), "text/html; charset=utf-8");
    }

    [HttpGet("/catalog/{id:long}")]
    [HttpGet("/catalog/{id:long}/{slug}")]
    public Task<IActionResult> Asset(long id, string? slug) => Item(id, slug, ItemType.Asset, "catalog");

    [HttpGet("/bundles/{id:long}")]
    [HttpGet("/bundles/{id:long}/{slug}")]
    public Task<IActionResult> Bundle(long id, string? slug) => Item(id, slug, ItemType.Bundle, "bundles");

    async Task<IActionResult> Item(long id, string? slug, ItemType type, string prefix)
    {
        if (HttpContext.CurrentUserOrNull() is not { } me) return Redirect("/login?ReturnUrl=" + Uri.EscapeDataString(Request.Path));
        var name = await Rbx.Api.Site.DropGate.HiddenForAsync(db, HttpContext, id) ? null : await db.CatalogItems.AsNoTracking().Where(i => i.Id == id && i.ItemType == type).Select(i => i.Name).FirstOrDefaultAsync();
        if (name is null) return NotFound();
        var canonical = GamePageController.Slug(name);
        if (slug != canonical) return Redirect($"/{prefix}/{id}/{canonical}{Request.QueryString}");
        return Content(CapturedPage.Compose(shell, shell.For(me, await shell.AccountAsync(db, me.Id)), "item", "CatalogItem", $"{name} - Roblox"), "text/html; charset=utf-8");
    }
}
