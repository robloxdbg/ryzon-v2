using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site.AdminPanel;

// Asset Mods (Site/admin/modules/asset-mods.js): the pending-UGC queue and its decision history. Decisions go through the
// Toolbox's POST /__admin/api/ugc/{id} (AdminController.UgcDecide), which also sends the uploader's bell notification (Notify).
[ApiController]
public class AssetModsController(AppDb db) : ControllerBase
{
    public static readonly string[] Roles = ["creator_relations", "assetmods"];

    // Link/File submissions pay UgcController.SubmissionFee (refunded on reject); clothing/background uploads are free.
    static long Fee(UgcSubmission s) => s.Method == "Clothing" ? 0 : UgcController.SubmissionFee;

    static string TypeName(UgcSubmission r) => r.Method == "Clothing" ? AvatarController.TypeNames.GetValueOrDefault(r.AssetTypeId, "Clothing")
        : UgcController.TypeIds.FirstOrDefault(t => t.Value == r.AssetTypeId).Key ?? "Accessory";

    [HttpGet("/__admin/api/asset-mods/queue")]
    public async Task<object> Queue()
    {
        await StaffGate.RequireAsync(HttpContext, db, Roles);
        var rows = await db.UgcSubmissions.AsNoTracking().Where(x => x.Status == ReviewStatus.Pending).OrderBy(x => x.Id).Take(100).ToListAsync();
        var ids = rows.Select(r => r.UserId).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Username);
        return new
        {
            total = await db.UgcSubmissions.CountAsync(x => x.Status == ReviewStatus.Pending),
            data = rows.Select(r => new
            {
                r.Id, r.Method, r.Name, r.Description, r.SourceAssetId, r.CatalogItemId, r.CreatedAt, fee = Fee(r), type = TypeName(r),
                uploaderId = r.UserId, uploader = names.GetValueOrDefault(r.UserId, ""), hasFile = r.FileName != null,
                template = System.Text.Json.JsonDocument.Parse(r.TemplateJson).RootElement,
            }),
        };
    }

    // The rendered item picture of a held clothing/background upload (Link/File items only exist after approval).
    [HttpGet("/__admin/api/asset-mods/{id:long}/render")]
    public async Task<object> Render(long id, [FromServices] AvatarRender render)
    {
        await StaffGate.RequireAsync(HttpContext, db, Roles);
        var sub = await db.UgcSubmissions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) ?? throw ApiException.NotFound("Unknown submission.");
        var item = sub.CatalogItemId is { } c ? await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == c) : null;
        return new { url = item is null ? null : (await Stock.PicturesAsync(render, Request, [item]))[item.Id] };
    }

    [HttpGet("/__admin/api/asset-mods/history")]
    public async Task<object> History()
    {
        await StaffGate.RequireAsync(HttpContext, db, Roles);
        var rows = await db.UgcSubmissions.AsNoTracking().Where(x => x.Status != ReviewStatus.Pending && x.ReviewedByUserId != null)
            .OrderByDescending(x => x.ReviewedAt).ThenByDescending(x => x.Id).Take(100).ToListAsync();
        var ids = rows.SelectMany(r => new[] { r.UserId, r.ReviewedByUserId!.Value }).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Username);
        return new
        {
            data = rows.Select(r => new
            {
                r.Id, r.Name, type = TypeName(r), approved = r.Status == ReviewStatus.Approved, r.Reason, r.ReviewedAt, r.CatalogItemId, fee = Fee(r),
                uploaderId = r.UserId, uploader = names.GetValueOrDefault(r.UserId, ""), reviewerId = r.ReviewedByUserId, reviewer = names.GetValueOrDefault(r.ReviewedByUserId!.Value, ""),
            }),
        };
    }

    // Bell notification to the uploader for a manual decision; saved with the caller's SaveChanges.
    public static void Notify(Notifications.NotificationService notes, UgcSubmission sub, bool approved)
    {
        var text = approved ? $"Your upload \"{sub.Name}\" was approved and is now live."
            : $"Your upload \"{sub.Name}\" was rejected. Reason: {(string.IsNullOrWhiteSpace(sub.Reason) ? "not given" : sub.Reason.Trim().TrimEnd('.'))}."
              + (Fee(sub) > 0 ? $" Your {Fee(sub)} Robux fee was refunded." : "");
        notes.Add(sub.UserId, NotificationCategory.UgcReviewed, catalogItemId: approved ? sub.CatalogItemId : null, amount: approved ? 1 : 0, detail: text.Length > 400 ? text[..400] : text);
    }
}
