using Microsoft.AspNetCore.Mvc;
using Rbx.Api.Infrastructure;
using Rbx.Api.Site;

namespace Rbx.Api.Controllers;


[ApiController]
public class PagesController(SiteShell shell, Rbx.Api.Data.AppDb db) : ControllerBase
{
    [HttpGet("/home")]
    public async Task<IActionResult> Home()
    {
        
        if (HttpContext.CurrentUserOrNull() is not { } me) return Redirect("/login?ReturnUrl=%2Fhome");
        return Content(shell.For(me, await shell.AccountAsync(db, me.Id)), "text/html; charset=utf-8");
    }

    
    
    
    
    [HttpGet("/_site/{page:regex(^[[a-z0-9-]]+$)}/{file:regex(^[[a-z0-9.-]]+\\.css$)}")]
    public IActionResult SiteCss(string page, string file)
    {
        var path = Path.Combine(shell.Root, page, file);
        if (file.Contains("..") || !System.IO.File.Exists(path)) return NotFound();
        Response.Headers.CacheControl = "no-cache";
        return PhysicalFile(path, "text/css; charset=utf-8");
    }

    [HttpGet("/home/original")]
    public IActionResult HomeOriginal()
    {
        HttpContext.RequireUser();
        return PhysicalFile(Path.Combine(shell.Root, "home", "index.html"), "text/html; charset=utf-8");
    }

    [HttpGet("/pages/{**path}")]
    public IActionResult Pages(string path)
    {
        var root = Path.GetFullPath(shell.Root);
        var full = Path.GetFullPath(Path.Combine(root, path));
        if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !System.IO.File.Exists(full)) return NotFound();
        var type = new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider().TryGetContentType(full, out var ct) ? ct : "application/octet-stream";
        Response.Headers["Cache-Control"] = "public, max-age=86400";
        return PhysicalFile(full, type, enableRangeProcessing: true);
    }
}
