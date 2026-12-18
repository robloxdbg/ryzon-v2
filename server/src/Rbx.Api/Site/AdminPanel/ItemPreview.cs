using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site.AdminPanel;

// Item previews for the UGC review queues (window.RzPreview in Site/admin/admin.js): the Roblox 2D thumbnail of a
// link-sourced submission, and the 3D model the renderer makes for it (the same data the item page's 3D button uses).
// Staff-only; ids are numeric and 3D files are 32-hex render hashes, so nothing here can be pointed at another host.
[ApiController]
public partial class ItemPreviewController(AppDb db, IHttpClientFactory http, AvatarRender render) : ControllerBase
{
    // shortcut: in-process cache cleared wholesale at 300 entries, move to IMemoryCache if previews get heavy use.
    static readonly ConcurrentDictionary<string, (DateTime At, byte[] Body)> Thumbs = new();

    [HttpGet("/__admin/api/preview/roblox/{assetId:long}")]
    public async Task<IActionResult> Roblox(long assetId, [FromQuery] string? size)
    {
        await StaffGate.RequireAsync(HttpContext, db, AssetModsController.Roles);
        if (assetId <= 0) return NotFound();
        var sz = size == "150x150" ? size : "420x420";
        var key = assetId + "/" + sz;
        if (!Thumbs.TryGetValue(key, out var hit) || hit.At < DateTime.UtcNow.AddMinutes(-10))
        {
            try
            {
                var url = (await EzImport.RobloxImport.JsonAsync(http, $"https://thumbnails.roblox.com/v1/assets?assetIds={assetId}&size={sz}&format=Png&isCircular=false"))
                    .GetProperty("data")[0].GetProperty("imageUrl").GetString();
                if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps || u.Host != "tr.rbxcdn.com") return NotFound();
                var c = http.CreateClient("roblox-public"); c.Timeout = TimeSpan.FromSeconds(20); c.MaxResponseContentBufferSize = 4 * 1024 * 1024;
                hit = (DateTime.UtcNow, await c.GetByteArrayAsync(u));
            }
            catch (Exception e) when (e is EzImport.ImportError or HttpRequestException or TaskCanceledException or KeyNotFoundException or IndexOutOfRangeException or InvalidOperationException)
            {
                return NotFound();
            }
            if (Thumbs.Count > 300) Thumbs.Clear();
            Thumbs[key] = hit;
        }
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "private, max-age=600";
        return File(hit.Body, RobloxAssetFetch.MimeOf(hit.Body));
    }

    // The 3D model hash of a submission: link uploads by their Roblox id, clothing by its held item. Null when there is none
    // (.rbxm files have no item to render until approval).
    [HttpGet("/__admin/api/preview/ugc/{id:long}/3d")]
    public async Task<object> Ugc3d(long id)
    {
        await StaffGate.RequireAsync(HttpContext, db, AssetModsController.Roles);
        var sub = await db.UgcSubmissions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) ?? throw ApiException.NotFound("Unknown submission.");
        var item = sub.CatalogItemId is { } c ? await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == c)
            : sub.SourceAssetId is { } s ? new CatalogItem { SourceAssetId = s, AssetTypeId = sub.AssetTypeId } : null;
        var url = item is null ? null : await render.Item3dUrl(item);
        return new { hash = url?[(url.LastIndexOf('/') + 1)..] };
    }

    // A 3D manifest, .obj, .mtl or texture from the renderer (the admin host can't reach the main site's /thumbs/3d).
    [HttpGet("/__admin/api/preview/3d/{hash}")]
    public async Task<IActionResult> File3d(string hash)
    {
        await StaffGate.RequireAsync(HttpContext, db, AssetModsController.Roles);
        if (!Hash().IsMatch(hash)) return NotFound();
        var f = await render.File(hash);
        if (f is null) return NotFound();
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "private, max-age=86400";
        return File(f.Value.Body, f.Value.Type.StartsWith("image/") ? f.Value.Type : "application/octet-stream");
    }

    [GeneratedRegex("^[0-9a-f]{32}$")] private static partial Regex Hash();
}
