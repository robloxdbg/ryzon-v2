using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

             
                                                                                                                                        
                                                                                                                   
              
[ApiController]
public partial class UgcController(AppDb db, IConfiguration config, IHttpClientFactory http, CreatorStore store) : ControllerBase
{
    const long MaxFile = 5 * 1024 * 1024;

                                                                    
    internal static readonly Dictionary<string, int> TypeIds = new()
    {
        ["Hat"] = 8, ["HairAccessory"] = 41, ["FaceAccessory"] = 42, ["NeckAccessory"] = 43, ["ShoulderAccessory"] = 44,
        ["FrontAccessory"] = 45, ["BackAccessory"] = 46, ["WaistAccessory"] = 47, ["TShirtAccessory"] = 64, ["ShirtAccessory"] = 65,
        ["PantsAccessory"] = 66, ["JacketAccessory"] = 67, ["SweaterAccessory"] = 68, ["ShortsAccessory"] = 69, ["DressSkirtAccessory"] = 72,
        ["EyebrowAccessory"] = 76, ["EyelashAccessory"] = 77,
    };

    internal static string UgcDir(IConfiguration config) =>
        Path.Combine(Path.GetFullPath(config["Uploads:Dir"] ?? Path.Combine(AppContext.BaseDirectory, "uploads")), "ugc");

                                                                                                                                 
    internal const long SubmissionFee = 20;

                                                                                                         
    async Task Charge(long userId, string what)
    {
        // One conditional UPDATE, so two submissions sent at once can't both pass the balance check on one fee.
        var paid = await db.Users.Where(x => x.Id == userId && x.Robux >= SubmissionFee).ExecuteUpdateAsync(s => s.SetProperty(x => x.Robux, x => x.Robux - SubmissionFee));
        if (paid == 0)
        {
            var have = await db.Users.Where(x => x.Id == userId).Select(x => x.Robux).FirstAsync();
            throw ApiException.Conflict(11, $"Submitting UGC costs {SubmissionFee} Robux. You have {have}.");
        }
        db.Transactions.Add(new Transaction { UserId = userId, Kind = TransactionKind.Purchase, Description = "UGC submission fee: " + what, Amount = -SubmissionFee });
    }

    // $20+ donors and staff skip the review queue (every upload check above still ran); inside the caller's transaction.
    async Task AutoApprove(UgcSubmission sub)
    {
        if (await EzImport.AutoApproval.EligibleAsync(db, sub.UserId)) await EzImport.AutoApproval.ApproveUgcAsync(db, store, config, sub, null);
    }

    async Task<User> Whitelisted()
    {
        var me = HttpContext.RequireUser();
        var u = await db.Users.AsNoTracking().FirstAsync(x => x.Id == me.Id);
        if (!CreatorHubApiController.IsUgcWhitelisted(u)) throw ApiException.Forbidden(10, "You are not approved to upload UGC.");
        return u;
    }

    [HttpGet("/_h/create-api/ugc/status")]
    public async Task<object> Status()
    {
        var me = HttpContext.RequireUser();
        var u = await db.Users.AsNoTracking().FirstAsync(x => x.Id == me.Id);
        var mine = await db.UgcSubmissions.AsNoTracking().Where(s => s.UserId == me.Id).OrderByDescending(s => s.Id).Take(50).ToListAsync();
        return new
        {
            whitelisted = CreatorHubApiController.IsUgcWhitelisted(u),
            types = TypeIds.Keys, fee = SubmissionFee, robux = u.Robux,
            submissions = mine.Select(s => new { id = s.Id, name = s.Name, method = s.Method, assetType = TypeIds.FirstOrDefault(t => t.Value == s.AssetTypeId).Key, status = s.Status.ToString(), reason = s.Reason, createdAt = s.CreatedAt, itemId = s.CatalogItemId }),
        };
    }

    public class FetchRequest { public string Link { get; set; } = ""; public string? Name { get; set; } public string? Description { get; set; } }

    [GeneratedRegex(@"(?:catalog|library|bundles)/(\d+)|[?&]id=(\d+)|^\s*(\d+)\s*$")]
    private static partial Regex ItemId();

    [HttpPost("/_h/create-api/ugc/fetch")]
    public async Task<object> Fetch([FromBody] FetchRequest body)
    {
        var u = await Whitelisted();
        var m = ItemId().Match(body.Link ?? "");
        _ = long.TryParse(m.Groups.Cast<System.Text.RegularExpressions.Group>().Skip(1).FirstOrDefault(g => g.Success)?.Value, out var id);
        if (id <= 0) throw ApiException.BadRequest(1, "Enter a Roblox item link or id.");
        if (await db.UgcSubmissions.AnyAsync(s => s.SourceAssetId == id && s.Status != ReviewStatus.Rejected)) throw ApiException.Conflict(2, "That item was already submitted.");
        if (await db.CatalogItems.AnyAsync(i => i.SourceAssetId == id)) throw ApiException.Conflict(3, "That item is already on the site.");
        JsonElement d;
        try
        {
            var client = http.CreateClient("roblox-api"); client.Timeout = TimeSpan.FromSeconds(20); client.MaxResponseContentBufferSize = 4 * 1024 * 1024;
            using var res = await client.GetAsync($"https://economy.roblox.com/v2/assets/{id}/details");
            if (!res.IsSuccessStatusCode) throw ApiException.NotFound("Roblox has no item with that id.");
            d = JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement.Clone();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { throw ApiException.BadRequest(4, "Could not reach Roblox. Try again in a moment."); }
        var creator = d.TryGetProperty("Creator", out var c) ? c : default;
        var creatorId = creator.ValueKind == JsonValueKind.Object && creator.TryGetProperty("Id", out var ci) ? ci.GetInt64() : 0;
        if (creatorId <= 1 || creatorId == 1) throw ApiException.BadRequest(5, "Items made by Roblox cannot be submitted.");
        var typeId = d.TryGetProperty("AssetTypeId", out var t) ? t.GetInt32() : 0;
        if (!TypeIds.ContainsValue(typeId)) throw ApiException.BadRequest(6, "Only avatar accessories can be submitted.");
        var name = (string.IsNullOrWhiteSpace(body.Name) ? d.GetProperty("Name").GetString() : body.Name)!.Trim();
        var sub = new UgcSubmission
        {
            UserId = u.Id, Method = "Link", SourceAssetId = id, AssetTypeId = typeId, Name = name[..Math.Min(60, name.Length)],
            Description = (body.Description ?? (d.TryGetProperty("Description", out var ds) ? ds.GetString() : "") ?? "").Trim(),
            TemplateJson = JsonSerializer.Serialize(new { assetIds = new[] { id }, creator = creatorId }),
        };
        await using var tx = await db.Database.BeginTransactionAsync();
        // Re-checked under a per-id lock so two submissions of one Roblox item sent at once cannot both pass.
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext('ugc-src'), hashtext({id.ToString()}))");
        if (await db.UgcSubmissions.AnyAsync(s => s.SourceAssetId == id && s.Status != ReviewStatus.Rejected)) throw ApiException.Conflict(2, "That item was already submitted.");
        await Charge(u.Id, sub.Name);
        db.UgcSubmissions.Add(sub);
        await db.SaveChangesAsync();
        await AutoApprove(sub);
        await tx.CommitAsync();
        return new { id = sub.Id, status = sub.Status.ToString(), itemId = sub.CatalogItemId };
    }

    [GeneratedRegex(@"(?:rbxassetid://|asset/\?id=|assetId=)([0-9]{4,18})(?![0-9])")]
    private static partial Regex AssetRef();

    [HttpPost("/_h/create-api/ugc/upload")]
    [RequestSizeLimit(MaxFile + 65536)]
    public async Task<object> Upload([FromForm] IFormFile file, [FromForm] string name, [FromForm] string? description, [FromForm] string assetType)
    {
        var u = await Whitelisted();
        if (!TypeIds.TryGetValue(assetType ?? "", out var typeId)) throw ApiException.BadRequest(6, "Choose an accessory type.");
        name = (name ?? "").Trim();
        if (name.Length is < 1 or > 60) throw ApiException.BadRequest(2, "The name must be 1-60 characters.");
        if (file is null || file.Length == 0 || file.Length > MaxFile) throw ApiException.BadRequest(7, "Upload a .rbxm file up to 5 MB.");
        if (!file.FileName.EndsWith(".rbxm", StringComparison.OrdinalIgnoreCase)) throw ApiException.BadRequest(8, "The file must be a .rbxm.");
        byte[] bytes;
        using (var ms = new MemoryStream()) { await file.CopyToAsync(ms); bytes = ms.ToArray(); }
                                                                                         
        var header = System.Text.Encoding.ASCII.GetString(bytes, 0, Math.Min(8, bytes.Length));
        if (header != "<roblox!" || bytes.Length < 32) throw ApiException.BadRequest(9, "That is not a valid .rbxm model.");
        var text = System.Text.Encoding.Latin1.GetString(bytes);
        var ids = AssetRef().Matches(text).Select(x => long.Parse(x.Groups[1].Value)).Distinct().Take(20).ToArray();
        var dir = UgcDir(config); Directory.CreateDirectory(dir);
        var stored = Guid.NewGuid().ToString("N") + ".rbxm";
        await System.IO.File.WriteAllBytesAsync(Path.Combine(dir, stored), bytes);
        var sub = new UgcSubmission
        {
            UserId = u.Id, Method = "File", AssetTypeId = typeId, Name = name, Description = (description ?? "").Trim(), FileName = stored,
            TemplateJson = JsonSerializer.Serialize(new { assetIds = ids, size = bytes.Length }),
        };
        await using var tx = await db.Database.BeginTransactionAsync();
        await Charge(u.Id, sub.Name);
        db.UgcSubmissions.Add(sub);
        await db.SaveChangesAsync();
        await AutoApprove(sub);
        await tx.CommitAsync();
        return new { id = sub.Id, status = sub.Status.ToString(), itemId = sub.CatalogItemId };
    }
}
