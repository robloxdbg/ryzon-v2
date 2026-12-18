using System.Net;
using System.Globalization;
using System.Text.Json;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;
using Rbx.Api.Catalog;
using Rbx.Api.Controllers;

namespace Rbx.Api.Site;







[ApiController]
public partial class AdminController(AppDb db, SessionService sessions, IPasswordHasher<User> hasher, IHttpClientFactory http, IConfiguration cfg, ILogger<AdminController> log,
    Rbx.Api.Infrastructure.CreatorStore store, AvatarRender avatarRender) : ControllerBase
{
    
    static string AdminDir => Path.Combine(AppContext.BaseDirectory, "Site", "admin");

    // Strict names only: the shell, its panel modules (Site/admin/modules/*.js) and the Builder Sans faces it uses.
    static readonly System.Text.RegularExpressions.Regex ModuleName = new(@"^[a-z0-9][a-z0-9-]{0,39}\.js$");
    static readonly System.Text.RegularExpressions.Regex FontName = new(@"^BuilderSans-(Regular|Medium|SemiBold|Bold)\.woff2$");

    [HttpGet("/__admin/static/{file}")]
    [HttpGet("/__admin/static/{dir:regex(^(modules|fonts|three)$)}/{file}")]
    public IActionResult Static(string file, string? dir)
    {
        string path, type;
        if (dir is null && file is ("admin.css" or "admin.js")) (path, type) = (Path.Combine(AdminDir, file), file.EndsWith(".css") ? "text/css" : "text/javascript");
        else if (dir is null && file == "mark.png") (path, type) = (Path.Combine(AppContext.BaseDirectory, "Site", "brand", "mark.png"), "image/png"); // the site's logo mark (2026 theme nav)
        else if (dir == "modules" && ModuleName.IsMatch(file)) (path, type) = (Path.Combine(AdminDir, "modules", file), "text/javascript");
        // three.js and its OBJ/MTL loaders from the avatar studio, for the review queues' 3D item preview (RzPreview).
        else if (dir == "three" && file is ("three.module.min.js" or "OBJLoader.js" or "MTLLoader.js")) (path, type) = (Path.Combine(AppContext.BaseDirectory, "Site", "avatar-studio", file), "text/javascript");
        else if (dir == "fonts" && FontName.IsMatch(file)) (path, type) = (Path.Combine(AppContext.BaseDirectory, "Site", "brand", "fonts", file), "font/woff2");
        else return NotFound();
        if (!System.IO.File.Exists(path)) return NotFound();
        Response.Headers.CacheControl = dir is "fonts" or "three" ? "public, max-age=604800" : "no-cache";
        return PhysicalFile(path, type);
    }

    // The panel modules the shell loads (every Site/admin/modules/*.js with a valid name), versioned by write time.
    [HttpGet("/__admin/api/modules")]
    public async Task<object> Modules()
    {
        await Admin();
        var dir = new DirectoryInfo(Path.Combine(AdminDir, "modules"));
        FileInfo[] files = dir.Exists ? dir.GetFiles("*.js") : [];
        return new { data = files.Where(f => ModuleName.IsMatch(f.Name)).OrderBy(f => f.Name, StringComparer.Ordinal).Select(f => new { name = f.Name, v = f.LastWriteTimeUtc.Ticks.ToString("x") }) };
    }

    
    [HttpGet("/__admin")]
    [HttpGet("/__admin/{**path}")]
    public IActionResult Shell(string? path)
    {
        if (path is not null && (path.StartsWith("api/") || path.StartsWith("static/"))) return NotFound();
        Response.Headers.CacheControl = "no-store";
        Response.Headers["X-Frame-Options"] = "DENY";
        return PhysicalFile(Path.Combine(AdminDir, "index.html"), "text/html; charset=utf-8");
    }

    
                                                                                                                                 
                                                                                                                                
                                                                                                               
    public static readonly string[] AllRoles = StaffGate.AllRoles;

    static readonly Dictionary<string, string[]> OpRoles = new()
    {
        ["user-lookup"] = ["account_integrity"],
        ["moderate-user"] = ["moderators"],
        ["lift-moderation"] = ["moderators"],
        ["moderation-history"] = ["moderators", "account_integrity"],
        ["rename-user"] = ["moderators"],
        ["reset-password"] = ["account_integrity"],
        ["ugc-whitelist"] = ["creator_relations"],
        ["verified-badge"] = ["creator_relations"],
        ["verified-badge-color"] = ["creator_relations"],
        ["maintenance-mode"] = [],
        ["grant-robux"] = ["economy"],
        ["plus-membership"] = ["economy"],
        ["create-redeem-codes"] = ["economy"],
        ["redeem-codes"] = ["economy"],
        ["redeem-code-users"] = ["economy"],
        ["delete-redeem-code"] = ["economy"],
        ["transactions"] = ["economy", "account_integrity"],
        ["asset-copy"] = ["marketplace"],
        ["face-upload"] = ["marketplace"],
        ["ugc-upload"] = ["marketplace"],
        ["background-copy"] = ["marketplace"],
        ["bundle-copy"] = ["marketplace"],
        ["item-lookup"] = ["marketplace", "moderators"],
        ["item-sale"] = ["marketplace"],
        ["asset-takedown"] = ["moderators"],
        ["asset-restore"] = ["moderators"],
        ["collectible-audit"] = ["economy", "marketplace"],
        ["user-assets"] = ["account_integrity"],
        ["grant-item"] = ["marketplace"],
        ["revoke-item"] = ["marketplace"],
        ["asset-transfer"] = ["economy"],
        ["universe-status"] = ["moderators"],
        ["create-badge"] = [],
        ["award-badge"] = [],
        ["badge-scrub"] = ["moderators"],
        ["send-message"] = ["comms"],
        ["user-messages"] = ["account_integrity"],
        ["group-lookup"] = ["account_integrity"],
        ["toolbox-access"] = [],
        ["audit-log"] = [],
    };

    public static HashSet<string> RolesOf(User u) => StaffGate.RolesOf(u);

    static bool Allowed(HashSet<string> have, params string[] need) => StaffGate.Allowed(have, need);

    Task<User> Admin(params string[] roles) => StaffGate.RequireAsync(HttpContext, db, roles);

    public record LoginRequest(string Username, string Password, string? Code = null);

    [HttpPost("/__admin/api/login")]
    public async Task<object> Login(LoginRequest req, [FromServices] LoginLimiter limiter)
    {
        var u = await db.Users.FirstOrDefaultAsync(x => x.Username == req.Username);
        var account = u?.Username ?? req.Username; var client = Security.SecurityStore.Ip(HttpContext);
        if (!limiter.TakeClient(client) || !limiter.Take(account)) throw new ApiException(429, 2, "Too many attempts. Try again later.");
        if (u is null || hasher.VerifyHashedPassword(u, u.PasswordHash, req.Password ?? "") == PasswordVerificationResult.Failed || !u.IsAdmin)
        {
            if (u is not null) await Security.SecurityStore.LogAsync(db, HttpContext, u.Id, "login-failed", "safety-toolbox");
            throw ApiException.Forbidden(1, "Incorrect username or password, or this account has no Toolbox access.");
        }
        limiter.Reset(account);
        limiter.RefundClient(client);
        // Staff two-step is mandatory: 20 = no authenticator yet, 21 = enter (or re-enter) the code. A recovery code also works.
        if (!await Security.SecurityStore.TotpEnabledAsync(db, u.Id))
            throw ApiException.Forbidden(20, "Turn on an authenticator app (Settings › Security on the main site) before using the Safety Toolbox.");
        if (string.IsNullOrWhiteSpace(req.Code)) throw ApiException.Forbidden(21, "Enter the code from your authenticator app.");
        if (!await Security.SecurityStore.CheckTotpAsync(db, cfg, HttpContext, u.Id, req.Code, Security.SecurityStore.SignIn) && !await Security.SecurityStore.UseRecoveryAsync(db, cfg, HttpContext, u.Id, req.Code, Security.SecurityStore.SignIn))
            throw ApiException.Forbidden(21, "That code is not right. Enter the current code from your authenticator app.");
        var (token, s) = await sessions.CreateAsync(u.Id);
        await Security.SecurityStore.StampSessionAsync(db, HttpContext, s.TokenHash, twoStep: true);
        await Security.SecurityStore.LogAsync(db, HttpContext, u.Id, "login", "safety-toolbox");
        // Its own cookie name: the main site's .domain rbx_session (maybe without two-step) must not shadow it here.
        Response.Cookies.Append(SessionService.AdminCookieName, token, new CookieOptions
        {
            HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/", Expires = s.ExpiresAt, Secure = cfg.GetValue("Cookies:Secure", true),
        });
        Response.Headers["x-csrf-token"] = s.Csrf;
        await Audit(u.Id, "sign-in", "User", u.Id, "");
        return new { id = u.Id, name = u.Username };
    }

    [AllowModeratedAccount]
    [HttpPost("/__admin/api/logout")]
    public async Task<object> Logout()
    {
        if (HttpContext.CurrentUserOrNull() is { } u) await sessions.EndAsync(u.TokenHash);
        else Response.Cookies.Delete(SessionService.CookieName);
        Response.Cookies.Delete(SessionService.AdminCookieName);
        return new { };
    }

    [HttpGet("/__admin/api/me")]
    public async Task<object> Me()
    {
        var u = await Admin();
        return new { id = u.Id, name = u.Username, displayName = u.DisplayName, roles = RolesOf(u), csrf = HttpContext.CurrentUserOrNull()!.Csrf, headshot = "/api/headshot" };
    }

    
    [HttpGet("/__admin/api/headshot")]
    public async Task<IActionResult> Headshot([FromServices] AvatarRender render)
    {
        var me = await Admin();
        var url = await Rbx.Api.Site.ProfilePictures.ProfilePictures.HeadshotAsync(db, me.Id) ?? await render.Avatar2dUrl(db, me.Id, "AvatarHeadshot", 150);
        var f = url is null ? null : await render.File(url[(url.LastIndexOf('/') + 1)..]);
        if (f is null) return NotFound();
        Response.Headers.CacheControl = "private, max-age=300";
        return File(f.Value.Body, f.Value.Type);
    }

    
    [HttpGet("/__admin/api/overview")]
    public async Task<object> Overview()
    {
        var me = await Admin();
        // The audit log is for admins (OpRoles "audit-log"); other departments see only their own entries here.
        var allStaff = RolesOf(me).Contains("admins");
        var day = DateTime.UtcNow.AddDays(-1);
        return new
        {
            users = await db.Users.CountAsync(), newUsers = await db.Users.CountAsync(u => u.CreatedAt >= day),
            items = await db.CatalogItems.CountAsync(i => i.ItemType == ItemType.Asset), bundles = await db.CatalogItems.CountAsync(i => i.ItemType == ItemType.Bundle),
            takenDown = await db.CatalogItems.CountAsync(i => i.TakenDownAt != null), experiences = await db.Experiences.CountAsync(), groups = await db.Groups.CountAsync(),
            maintenance = HttpContext.RequestServices.GetRequiredService<MaintenanceMode>().Current.Enabled,
            pendingReviews = await db.GroupImages.CountAsync(g => g.Status == ReviewStatus.Pending) + await db.UgcSubmissions.CountAsync(x => x.Status == ReviewStatus.Pending),
            activeModerations = await db.ModerationActions.CountAsync(m => m.Kind != ModerationKind.Warning && (m.EndsAt == null || m.EndsAt > DateTime.UtcNow)),
            recent = await db.AdminAudit.AsNoTracking().Where(a => allStaff || a.AdminUserId == me.Id).OrderByDescending(a => a.Id).Take(15)
                .Join(db.Users, a => a.AdminUserId, u => u.Id, (a, u) => new { a.Id, admin = u.Username, a.Action, a.TargetType, a.TargetId, Details = IpDisplay.MaskText(a.Details), a.CreatedAt }).ToListAsync(),
        };
    }

    
                                                                                                                    

    [HttpGet("/__admin/api/ugc")]
    public async Task<object> UgcQueue()
    {
        await Admin(AdminPanel.AssetModsController.Roles);
        var rows = await db.UgcSubmissions.AsNoTracking().Where(x => x.Status == ReviewStatus.Pending).OrderBy(x => x.Id).Take(50).ToListAsync();
        var ids = rows.Select(r => r.UserId).Distinct().ToList();
        var names = await db.Users.Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Username);
        return new
        {
            data = rows.Select(r => new
            {
                r.Id, r.Method, r.Name, r.Description, r.SourceAssetId, r.CreatedAt, uploaderId = r.UserId, uploader = names.GetValueOrDefault(r.UserId, ""),
                assetType = r.Method == "Clothing" ? Rbx.Api.Site.AvatarController.TypeNames.GetValueOrDefault(r.AssetTypeId, "Clothing") : UgcController.TypeIds.FirstOrDefault(t => t.Value == r.AssetTypeId).Key,
                template = System.Text.Json.JsonDocument.Parse(r.TemplateJson).RootElement,
            }),
        };
    }

                                                                                                                                  
    [HttpGet("/__admin/api/ugc/{id:long}/asset/{assetId:long}")]
    public async Task<IActionResult> UgcAsset(long id, long assetId, [FromServices] Rbx.Api.Site.RobloxAssetFetch fetch, [FromServices] CreatorStore store)
    {
        await Admin(AdminPanel.AssetModsController.Roles);
        // User-uploaded bytes: never let them run as a page on the admin host.
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentSecurityPolicy = "sandbox; default-src 'none'";
        var sub = await db.UgcSubmissions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (sub is null || System.Text.Json.Nodes.JsonNode.Parse(sub.TemplateJson)?["assetIds"] is not System.Text.Json.Nodes.JsonArray ids
            || !ids.Any(x => x?.ToString() == assetId.ToString())) return NotFound();
        if (sub.Method == "Clothing")
        {
            var local = CreatorUploadController.FileOf(store, assetId);
            return System.IO.File.Exists(local) ? PhysicalFile(local, ProfileBackgrounds.IsImageAsset(assetId) ? ProfileBackgrounds.ImageContentType(local) : "image/png") : NotFound();
        }
        var bytes = await fetch.Get(assetId);
        return bytes is null ? NotFound() : File(bytes, Rbx.Api.Site.RobloxAssetFetch.MimeOf(bytes));
    }

    [HttpGet("/__admin/api/ugc/{id:long}/file")]
    public async Task<IActionResult> UgcFile(long id)
    {
        await Admin(AdminPanel.AssetModsController.Roles);
        var sub = await db.UgcSubmissions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (sub?.FileName is not { } f) return NotFound();
        return PhysicalFile(Path.Combine(UgcController.UgcDir(cfg), f), "application/octet-stream", sub.Name + ".rbxm");
    }

    [HttpPost("/__admin/api/ugc/{id:long}")]
    public async Task<object> UgcDecide(long id, [FromBody] JsonElement body, [FromServices] Notifications.NotificationService notes)
    {
        var me = await Admin(AdminPanel.AssetModsController.Roles);
        // The row lock holds until the decision is saved, so two reviewers (or a double click) can't both decide and refund.
        await using var tx = await db.Database.BeginTransactionAsync();
        var sub = await db.UgcSubmissions.FromSqlInterpolated($"""SELECT * FROM ugc_submissions WHERE "Id" = {id} AND "Status" = {(int)ReviewStatus.Pending} FOR UPDATE""").FirstOrDefaultAsync()
            ?? throw ApiException.BadRequest(2, "Submission not found or already reviewed.");
        if (sub.UserId == me.Id && !RolesOf(me).Contains("admins")) throw ApiException.Forbidden(3, "You can't review your own upload.");
        var approve = body.TryGetProperty("decision", out var d) && d.GetString() == "approve";
        // Asset Mods: a rejection always tells the uploader why (sent in their bell notification).
        if (!approve && (!body.TryGetProperty("reason", out var why) || string.IsNullOrWhiteSpace(why.GetString()))) throw ApiException.BadRequest(1, "Give a reason for the rejection.");
        sub.ReviewedAt = DateTime.UtcNow; sub.ReviewedByUserId = me.Id;
        if (sub.Method == "Clothing")
        {
                                                                                                                                                   
            var held = await db.CatalogItems.FirstOrDefaultAsync(i => i.Id == sub.CatalogItemId);
            if (held is not null)
            {
                if (approve)
                {
                    held.TakenDownAt = null; held.TakedownReason = "";
                    if (!await db.UserAssets.AnyAsync(a => a.UserId == sub.UserId && a.CatalogItemId == held.Id))
                        db.UserAssets.Add(new UserAsset { UserId = sub.UserId, CatalogItemId = held.Id, Acquisition = AcquisitionKind.CreatorCopy });
                }
                else held.TakedownReason = body.TryGetProperty("reason", out var cr) ? cr.GetString() ?? "Rejected" : "Rejected";
            }
            sub.Status = approve ? ReviewStatus.Approved : ReviewStatus.Rejected;
            if (!approve) sub.Reason = held?.TakedownReason ?? "";
            AdminPanel.AssetModsController.Notify(notes, sub, approve);
            await db.SaveChangesAsync();
            await Audit(me.Id, approve ? "ugc-approve" : "ugc-reject", "UgcSubmission", sub.Id, sub.Name);
            await tx.CommitAsync();
            return new { ok = true };
        }
        if (approve)
        {
            // Shared with auto-approval: stores an uploaded .rbxm as the item's content and grants the creator copy.
            try { await Rbx.Api.Site.EzImport.AutoApproval.ApproveUgcAsync(db, store, cfg, sub, me.Id); }
            catch (Exception e) when (e is IOException or InvalidOperationException) { log.LogWarning(e, "approving submission {Id}", id); throw ApiException.BadRequest(4, "The submission could not be approved (its file could not be read or stored)."); }
        }
        else
        {
            sub.Status = ReviewStatus.Rejected; sub.Reason = body.TryGetProperty("reason", out var r) ? r.GetString() ?? "" : "";
                                                                          
            if (await db.Users.Where(x => x.Id == sub.UserId).ExecuteUpdateAsync(s => s.SetProperty(x => x.Robux, x => x.Robux + UgcController.SubmissionFee)) > 0)
            {
                db.Transactions.Add(new Transaction { UserId = sub.UserId, Kind = TransactionKind.Adjustment, Description = "UGC submission fee refunded: " + sub.Name, Amount = UgcController.SubmissionFee });
            }
        }
        AdminPanel.AssetModsController.Notify(notes, sub, approve);
        await db.SaveChangesAsync();
        await Audit(me.Id, approve ? "ugc-approve" : "ugc-reject", "UgcSubmission", sub.Id, sub.Name);
        await tx.CommitAsync();
        return new { ok = true };
    }

    [HttpGet("/__admin/api/tickets")]
    public async Task<object> Tickets()
    {
        await Admin("moderators");
        var rows = await db.GroupImages.AsNoTracking().Where(g => g.Status == ReviewStatus.Pending).OrderBy(g => g.Id).Take(50)
            .Join(db.Groups, i => i.GroupId, g => g.Id, (i, g) => new { i.Id, i.GroupId, group = g.Name, kind = i.Kind.ToString(), i.Width, i.Height, i.UploadedByUserId, i.CreatedAt })
            .ToListAsync();
        var uploaders = rows.Select(r => r.UploadedByUserId).Distinct().ToList();
        var names = await db.Users.Where(u => uploaders.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Username);
        return new { data = rows.Select(r => new { r.Id, r.GroupId, r.group, r.kind, r.Width, r.Height, uploader = names.GetValueOrDefault(r.UploadedByUserId, ""), uploaderId = r.UploadedByUserId, r.CreatedAt }) };
    }

    
    [HttpGet("/__admin/api/tickets/{id:long}/image")]
    public async Task<IActionResult> TicketImage(long id, [FromServices] GroupImageStore store)
    {
        await Admin("moderators");
        var img = await db.GroupImages.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        var f = img is null ? null : Path.Combine(store.Dir, img.FileName);
        if (f is null || !System.IO.File.Exists(f)) return NotFound();
        Response.Headers.CacheControl = "no-store";
        return PhysicalFile(f, img!.ContentType);
    }

    public record TicketDecision(string Decision, string[]? Labels);

    [HttpPost("/__admin/api/tickets/{id:long}")]
    public async Task<object> Decide(long id, TicketDecision req)
    {
        var me = await Admin("moderators");
        if (req.Decision is not ("approve" or "reject")) throw ApiException.BadRequest(1, "Decision must be approve or reject.");
        if (!RolesOf(me).Contains("admins") && await db.GroupImages.AnyAsync(g => g.Id == id && g.UploadedByUserId == me.Id)) throw ApiException.Forbidden(3, "You can't review your own upload.");
        if (!await OperatorCommands.ReviewGroupImageAsync(db, id, req.Decision == "approve")) throw ApiException.BadRequest(2, "This ticket was already handled.");
        await Audit(me.Id, "asset-review", "GroupImage", id, req.Decision + (req.Labels is { Length: > 0 } l ? ": " + string.Join(", ", l.Take(30)) : ""));
        return new { ok = true };
    }

    
    [HttpGet("/__admin/api/history")]
    public async Task<object> History([FromQuery] string op)
    {
        var me = await Admin();
        return new
        {
            data = await db.AdminAudit.AsNoTracking().Where(a => a.AdminUserId == me.Id && a.Action == op).OrderByDescending(a => a.Id).Take(100)
                .Select(a => new { a.Id, a.TargetType, a.TargetId, Details = IpDisplay.MaskText(a.Details), a.CreatedAt }).ToListAsync(),
        };
    }

    [HttpPost("/__admin/api/ops/{op}")]
    public async Task<object> Run(string op, [FromBody] JsonElement body)
    {
        var me = await Admin();
        var f = new Form(body);
        try
        {
            if (!Allowed(RolesOf(me), OpRoles.GetValueOrDefault(op, [])) ) throw new OpError("Your department is not allowed to use this tool.");
            return op switch
            {
                "user-lookup" => await UserLookup(f),
                "moderate-user" => await ModerateUser(me, f),
                "lift-moderation" => await LiftModeration(me, f),
                "moderation-history" => await ModerationHistory(f),
                "rename-user" => await RenameUser(me, f),
                "reset-password" => await ResetPassword(me, f),
                "verified-badge" => await VerifiedBadge(me, f),
                "verified-badge-color" => await VerifiedBadgeColor(me, f),
                "maintenance-mode" => await Maintenance(me, f),
                "grant-robux" => await GrantRobux(me, f),
                "transactions" => await Transactions(f),
                "plus-membership" => await PlusMembership(me, f),
                "create-redeem-codes" => await CreateRedeemCodes(me, f),
                "redeem-codes" => await RedeemCodeList(f),
                "redeem-code-users" => await RedeemCodeUsers(f),
                "delete-redeem-code" => await DeleteRedeemCode(me, f),
                "asset-copy" => await AssetCopy(me, f),
                "face-upload" => await FaceUpload(me, f),
                "ugc-upload" => await UgcUpload(me, f),
                "background-copy" => await BackgroundCopy(me, f),
                "bundle-copy" => await BundleCopy(me, f),
                "user-assets" => await UserAssets(f),
                "grant-item" => await GrantItem(me, f),
                "revoke-item" => await RevokeItem(me, f),
                "asset-transfer" => await AssetTransfer(me, f),
                "collectible-audit" => await CollectibleAudit(f),
                "item-lookup" => await ItemLookup(f),
                "asset-takedown" => await Takedown(me, f, true),
                "asset-restore" => await Takedown(me, f, false),
                "item-sale" => await ItemSale(me, f),
                "universe-status" => await UniverseStatus(me, f),
                "create-badge" => await CreateBadge(me, f),
                "award-badge" => await AwardBadge(me, f),
                "badge-scrub" => await BadgeScrub(me, f),
                "send-message" => await SendMessage(me, f),
                "user-messages" => await UserMessages(f),
                "group-lookup" => await GroupLookup(f),
                "toolbox-access" => await ToolboxAccess(me, f),
                "ugc-whitelist" => await UgcWhitelist(me, f),
                "audit-log" => await AuditLog(f),
                _ => throw ApiException.NotFound("Unknown operation."),
            };
        }
        catch (OpError e) { return Result.Fail(e.Message); }
        // Two changes to the same rows at once (a revoke and a trade): the database stops one of them.
        catch (Exception e) when (ResaleController.Raced(e)) { return Result.Fail("Someone changed the same thing at that moment. Check it and try again."); }
    }

    sealed class OpError(string m) : Exception(m);

    
    sealed class Form(JsonElement b)
    {
        public string? S(string k) => b.ValueKind == JsonValueKind.Object && b.TryGetProperty(k, out var v) ? v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() is { Length: > 0 } x ? x : null : v.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False ? v.ToString() : null : null;
        public string? Raw(string k) => b.ValueKind == JsonValueKind.Object && b.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } x ? x : null;
        public string Req(string k, string label) => S(k) ?? throw new OpError(label + " is required.");
        public long? L(string k) => S(k) is { } x ? long.TryParse(x, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : throw new OpError($"{k} must be a number.") : null;
        public long ReqL(string k, string label) => L(k) ?? throw new OpError(label + " is required.");
        public List<long> Ids(string k) => (S(k) ?? "").Split([',', ' ', '\n', '\r', '\t', ';'], StringSplitOptions.RemoveEmptyEntries)
            .Select(x => long.TryParse(x, out var v) ? v : throw new OpError($"'{x}' is not a valid id.")).Distinct().Take(500).ToList();
        public List<long> ReqIds(string k, string label) => Ids(k) is { Count: > 0 } l ? l : throw new OpError(label + " is required.");
        public DateTime? D(string k) => S(k) is { } x ? DateTime.TryParse(x, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d) ? d : throw new OpError($"{k} is not a valid date.") : null;
    }

    sealed record Result(string status, string message, string[] columns, IEnumerable<object?[]> rows)
    {
        public static Result Ok(string message, string[]? columns = null, IEnumerable<object?[]>? rows = null) => new("success", message, columns ?? [], rows ?? []);
        public static Result Fail(string message) => new("error", message, [], []);
    }

    Task Audit(long admin, string action, string type, long id, string details) => StaffGate.AuditAsync(db, admin, action, type, id, details);

    async Task<List<User>> UsersOrFail(List<long> ids)
    {
        var users = await db.Users.Where(u => ids.Contains(u.Id)).ToListAsync();
        var missing = ids.Except(users.Select(u => u.Id)).ToList();
        if (missing.Count > 0) throw new OpError("Unknown user id(s): " + string.Join(", ", missing));
        return users;
    }

    static void NotOnStaff(User me, IEnumerable<User> targets)
    {
        if (!targets.All(u => StaffGate.MayActOn(me, u))) throw new OpError("Only administrators can do this to a staff account.");
    }

    static string When(DateTime? d) => d is null ? "" : d.Value.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);

    
    async Task<object> UserLookup(Form f)
    {
        var q = f.Req("query", "Search"); var by = f.S("by") ?? "username";
        IQueryable<User> users = db.Users.AsNoTracking();
        users = by switch
        {
            "id" => long.TryParse(q, out var id) ? users.Where(u => u.Id == id) : throw new OpError("User ID must be a number."),
            "displayName" => users.Where(u => EF.Functions.ILike(u.DisplayName, q.Replace("%", "") + "%")),
            _ => users.Where(u => EF.Functions.ILike(u.Username, q.Replace("%", "") + "%")),
        };
        var list = await users.OrderBy(u => u.Id).Take(100).ToListAsync();
        var ids = list.Select(u => u.Id).ToList(); var now = DateTime.UtcNow;
        var mod = await db.ModerationActions.Where(m => ids.Contains(m.UserId) && m.Kind != ModerationKind.Warning && (m.EndsAt == null || m.EndsAt > now))
            .GroupBy(m => m.UserId).Select(g => new { g.Key, K = g.Max(m => m.Kind) }).ToDictionaryAsync(x => x.Key, x => x.K);
        return Result.Ok($"{list.Count} user(s) found.", ["userid", "username", "display_name", "robux", "created", "last_online", "verified", "toolbox", "status"],
            list.Select(u => new object?[] { u.Id, u.Username, u.DisplayName, u.Robux, When(u.CreatedAt), When(u.LastOnlineAt), u.HasVerifiedBadge, u.IsAdmin,
                mod.TryGetValue(u.Id, out var k) ? k == ModerationKind.Terminate ? "Terminated" : "Banned" : "Ok" }));
    }

    async Task<object> ModerateUser(User me, Form f)
    {
        var ids = f.ReqIds("userIds", "User IDs"); var users = await UsersOrFail(ids);
        if (!Enum.TryParse<ModerationKind>(f.S("kind") ?? "", out var kind) || !Enum.IsDefined(kind)) throw new OpError("Choose an action.");
        var reason = f.Req("reason", "Reason"); var days = f.L("days");
        var now = DateTime.UtcNow;
        if (kind == ModerationKind.Ban && (days is null or < 1 || days > (DateTime.MaxValue - now).Days))
            throw new OpError("Enter a valid ban length in days (1 or more).");
        if (ids.Contains(me.Id)) throw new OpError("You cannot moderate your own account.");
        NotOnStaff(me, users);
        await using var transaction = await db.Database.BeginTransactionAsync();
        foreach (var u in users)
        {
            db.ModerationActions.Add(new ModerationAction { UserId = u.Id, Kind = kind, Reason = reason, Note = f.S("note") ?? "", OffensiveItem = f.S("offensiveItem") ?? "",
                CreatedAt = now, EndsAt = kind == ModerationKind.Ban ? now.AddDays(days!.Value) : null });
        }
        await db.SaveChangesAsync();
        foreach (var u in users) await Audit(me.Id, "moderate-user", "User", u.Id, $"{kind}{(days is { } d && kind == ModerationKind.Ban ? $" {d}d" : "")}: {reason}");
        await transaction.CommitAsync();
        Infrastructure.SessionCache.Clear();
        return Result.Ok($"{kind} applied to {users.Count} account(s).", ["userid", "username", "action"], users.Select(u => new object?[] { u.Id, u.Username, kind.ToString() }));
    }

    async Task<object> LiftModeration(User me, Form f)
    {
        var ids = f.ReqIds("userIds", "User IDs"); var users = await UsersOrFail(ids); var now = DateTime.UtcNow;
        NotOnStaff(me, users);
        var n = await db.ModerationActions.Where(m => ids.Contains(m.UserId) && m.Kind != ModerationKind.Warning && (m.EndsAt == null || m.EndsAt > now))
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.EndsAt, now).SetProperty(m => m.Acknowledged, true));
        Infrastructure.SessionCache.Clear();
        foreach (var u in users) await Audit(me.Id, "lift-moderation", "User", u.Id, f.S("reason") ?? "");
        return Result.Ok($"Lifted {n} active moderation action(s).", ["userid", "username"], users.Select(u => new object?[] { u.Id, u.Username }));
    }

    async Task<object> ModerationHistory(Form f)
    {
        var id = f.ReqL("userId", "User ID");
        var rows = await db.ModerationActions.AsNoTracking().Where(m => m.UserId == id).OrderByDescending(m => m.Id).ToListAsync();
        return Result.Ok($"{rows.Count} moderation action(s).", ["id", "action", "reason", "note", "created", "ends", "acknowledged"],
            rows.Select(m => new object?[] { m.Id, m.Kind.ToString(), m.Reason, m.Note, When(m.CreatedAt), m.Kind == ModerationKind.Warning ? "" : m.EndsAt is null ? "Never" : When(m.EndsAt), m.Acknowledged }));
    }

    async Task<object> RenameUser(User me, Form f)
    {
        var u = (await UsersOrFail([f.ReqL("userId", "User ID")]))[0];
        NotOnStaff(me, [u]);
        await using var tx = await db.Database.BeginTransactionAsync();
        // A paid change or switch at the same moment must not leave its name behind.
        await OwnedUsernames.LockUserAsync(db, u.Id);
        await db.Entry(u).ReloadAsync();
        var name = f.S("username"); var display = f.S("displayName");
        if (name is null && display is null) throw new OpError("Enter a new username or display name.");
        var before = $"{u.Username} / {u.DisplayName}"; var oldName = u.Username;
        if (name is not null)
        {
            // Staff may hand out short names (down to one character); players changing their own name still need 3-20.
            if (!System.Text.RegularExpressions.Regex.IsMatch(name, @"^[A-Za-z0-9]+(_[A-Za-z0-9]+)?\z") || name.Length is < 1 or > 20) throw new OpError("Usernames are 1-20 letters/digits with at most one underscore.");
            if (await OwnedUsernames.TakenAsync(db, name, u.Id)) throw new OpError("That username is taken (or owned by another account).");
            u.Username = name;
        }
        if (display is not null) { display = display.Trim(); if (display.Length is < 1 or > 20) throw new OpError("Display names are 1-20 characters."); u.DisplayName = display; }
        await db.SaveChangesAsync();
        if (name is not null) await OwnedUsernames.ReleaseIfOverLimitAsync(db, u.Id, oldName);
        await Audit(me.Id, "rename-user", "User", u.Id, $"{before} -> {u.Username} / {u.DisplayName}");
        await tx.CommitAsync();
        SessionCache.Clear(); // CurrentUser carries the username
        return Result.Ok("Account renamed.", ["userid", "username", "display_name"], [[u.Id, u.Username, u.DisplayName]]);
    }

    async Task<object> Maintenance(User me, Form f)
    {
        var mm = HttpContext.RequestServices.GetRequiredService<MaintenanceMode>();
        var mode = f.S("mode") ?? "status";
        if (mode is "on" or "off" && mm.Current.Enabled != (mode == "on"))
        {
            mm.Set(mode == "on", me.Id);
            await Audit(me.Id, "maintenance-mode", "System", 0, mode == "on" ? "enabled" : "disabled");
        }
        var c = mm.Current;
        var by = c.By is { } id ? await db.Users.Where(u => u.Id == id).Select(u => u.Username).FirstOrDefaultAsync() : null;
        return Result.Ok(c.Enabled ? "Maintenance mode is ON. Visitors see the offline page; Toolbox staff can still use the site." : "Maintenance mode is OFF. The site is open to everyone.",
            ["state", "since", "enabled_by"], [[c.Enabled ? "on" : "off", c.Since is { } t ? When(t) : "", by ?? ""]]);
    }

    async Task<object> VerifiedBadge(User me, Form f)
    {
        var grant = (f.S("mode") ?? "grant") == "grant";
        var uids = f.Ids("userIds"); var gids = f.Ids("groupIds");
        if (uids.Count + gids.Count == 0) throw new OpError("Enter user IDs or group IDs.");
        await UsersOrFail(uids);
        var groups = await db.Groups.Where(g => gids.Contains(g.Id)).Select(g => g.Id).ToListAsync();
        if (groups.Count != gids.Count) throw new OpError("Unknown group id(s): " + string.Join(", ", gids.Except(groups)));
        await db.Users.Where(u => uids.Contains(u.Id)).ExecuteUpdateAsync(s => s.SetProperty(u => u.HasVerifiedBadge, grant));
        await db.Groups.Where(g => gids.Contains(g.Id)).ExecuteUpdateAsync(s => s.SetProperty(g => g.HasVerifiedBadge, grant));
        var reason = f.S("reason") ?? "";
        foreach (var u in uids) await Audit(me.Id, "verified-badge", "User", u, (grant ? "grant" : "revoke") + " " + reason);
        foreach (var g in gids) await Audit(me.Id, "verified-badge", "Group", g, (grant ? "grant" : "revoke") + " " + reason);
        return Result.Ok($"Verified badge {(grant ? "granted to" : "revoked from")} {uids.Count} user(s) and {gids.Count} group(s).", ["type", "id"],
            uids.Select(u => new object?[] { "User", u }).Concat(gids.Select(g => new object?[] { "Group", g })));
    }

    
    // A coloured badge shown next to the user's name on the site and in games; the verified badge is separate and unchanged.
    async Task<object> VerifiedBadgeColor(User me, Form f)
    {
        var uids = f.ReqIds("userIds", "User IDs");
        await UsersOrFail(uids);
        var color = f.S("color") ?? "pink";
        if (color != "default" && !BadgeColors.Palette.ContainsKey(color)) throw new OpError("Unknown colour.");
        foreach (var u in uids) await BadgeColors.SetAsync(db, u, color == "default" ? null : color.ToLowerInvariant());
        foreach (var u in uids) await Audit(me.Id, "verified-badge-color", "User", u, color);
        return Result.Ok(color == "default" ? $"Badge colour reset for {uids.Count} user(s)." : $"{uids.Count} user(s) now have the {color} badge.",
            ["userid", "color"], uids.Select(u => new object?[] { u, color }));
    }

    async Task<object> GrantRobux(User me, Form f)
    {
        var ids = f.ReqIds("userIds", "User IDs"); var users = await UsersOrFail(ids);
        var amount = f.ReqL("amount", "Amount"); if (amount == 0 || Math.Abs(amount) > 100_000_000) throw new OpError("Amount must be non-zero and at most 100,000,000.");
        var reason = f.Req("reason", "Reason");
        await using var t = await db.Database.BeginTransactionAsync();
        foreach (var u in users)
        {
            var n = await db.Users.Where(x => x.Id == u.Id && x.Robux + amount >= 0).ExecuteUpdateAsync(s => s.SetProperty(x => x.Robux, x => x.Robux + amount));
            if (n == 0) throw new OpError($"{u.Username} would go below 0 Robux.");
            db.Transactions.Add(new Transaction { UserId = u.Id, Kind = TransactionKind.Adjustment, Description = "Roblox admin: " + reason, Amount = amount });
        }
        await db.SaveChangesAsync(); await t.CommitAsync();
        foreach (var u in users) await Audit(me.Id, "grant-robux", "User", u.Id, $"{amount:+#;-#} R$: {reason}");
        var after = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Robux);
        return Result.Ok($"Adjusted {users.Count} balance(s) by {amount:N0} R$.", ["userid", "username", "balance"], users.Select(u => new object?[] { u.Id, u.Username, after[u.Id] }));
    }

    static string NewCode()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var b = System.Security.Cryptography.RandomNumberGenerator.GetBytes(16);
        return new string(b.Select(x => alphabet[x % alphabet.Length]).ToArray());
    }
    static string Dashed(string c) => string.Join("-", Enumerable.Range(0, c.Length / 4).Select(i => c.Substring(i * 4, 4)));

    async Task<object> CreateRedeemCodes(User me, Form f)
    {
        var type = f.S("type") ?? "robux";
        long robux = 0; CatalogItem? item = null;
        if (type == "robux")
        {
            robux = f.ReqL("robux", "Robux amount");
            if (robux is < 1 or > 100_000_000) throw new OpError("Robux must be between 1 and 100,000,000.");
        }
        else
        {
            var iid = f.ReqL("itemId", "Item ID");
            item = await db.CatalogItems.FirstOrDefaultAsync(i => i.Id == iid) ?? throw new OpError("Unknown item id.");
        }
        var quantity = (int)(f.L("quantity") ?? 1); if (quantity is < 1 or > 1_000_000) throw new OpError("Quantity (how many players can redeem) must be at least 1.");
        var days = f.L("expiresInDays"); DateTime? expires = days is > 0 ? DateTime.UtcNow.AddDays(days.Value) : null;
        var note = f.S("note") ?? "";
        var requirement = f.S("requirement") is { } rq and not "everyone" ? rq : null;
        if (requirement is not (null or "verified" or "staff") && !Donors.Tiers.Any(t => requirement == "donor:" + t.Cents)) throw new OpError("Unknown redemption requirement.");
        var mode = f.S("mode") ?? "named";
        var made = new List<RedeemCode>();
        if (mode == "named")
        {
            var name = RedeemController.Normalize(f.Req("name", "Code name"));
            if (name.Length is < 4 or > 32) throw new OpError("The code name needs 4 to 32 letters or digits (for example ryzonrobux).");
            if (await db.RedeemCodes.AnyAsync(x => x.Code == name)) throw new OpError("A code with that name already exists.");
            made.Add(new RedeemCode { Code = name, Robux = robux, CatalogItemId = item?.Id, MaxUses = quantity, ExpiresAt = expires, Note = note, CreatedBy = me.Id, Requirement = requirement });
        }
        else
        {
            var count = (int)(f.L("count") ?? 1); if (count is < 1 or > 200) throw new OpError("Number of random codes must be 1 to 200.");
            for (var n = 0; n < count; n++)
            {
                var code = NewCode();
                if (await db.RedeemCodes.AnyAsync(x => x.Code == code) || made.Any(m => m.Code == code)) { n--; continue; }
                made.Add(new RedeemCode { Code = code, Robux = robux, CatalogItemId = item?.Id, MaxUses = quantity, ExpiresAt = expires, Note = note, CreatedBy = me.Id, Requirement = requirement });
            }
        }
        await using var tx = await db.Database.BeginTransactionAsync();
        if (item is not null) { await Stock.LockAsync(db, item.Id); await db.Entry(item).ReloadAsync(); }   // the stock setting as it is now, not as first read
        db.RedeemCodes.AddRange(made);
        // A stocked prize needs units for the codes to hand out (redeem takes one per use), so reserve them now.
        var reserved = item is { TotalQuantity: not null } ? made.Count * quantity : 0;
        if (reserved > 0) await db.CatalogItems.Where(x => x.Id == item!.Id).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.TotalQuantity, x => x.TotalQuantity + reserved).SetProperty(x => x.RemainingQuantity, x => (x.RemainingQuantity ?? 0) + reserved));
        await db.SaveChangesAsync();
        await Audit(me.Id, "create-redeem-codes", "RedeemCode", made[0].Id, $"{made.Count} code(s): {(item is null ? robux + " R$" : "item " + item.Id + " " + item.Name)}, {quantity} redemption(s) each, {RedeemController.Label(requirement)}. {note}");
        await tx.CommitAsync();
        return Result.Ok($"Created {made.Count} code(s), {quantity} redemption(s) each.", ["code", "reward", "redemptions", "who can redeem", "expires"],
            made.Select(m => new object?[] { mode == "named" ? m.Code : Dashed(m.Code), item?.Name ?? $"{m.Robux:N0} R$", m.MaxUses, RedeemController.Label(m.Requirement), m.ExpiresAt?.ToString("u") }));
    }

    async Task<object> RedeemCodeList(Form f)
    {
        var q = db.RedeemCodes.AsNoTracking().AsQueryable();
        if (f.S("search") is { } s) { var n = RedeemController.Normalize(s); q = q.Where(c => c.Code.Contains(n) || c.Note.Contains(s)); }
        var rows = await q.OrderByDescending(c => c.Id).Take(200).ToListAsync();
        var items = rows.Where(r => r.CatalogItemId != null).Select(r => r.CatalogItemId!.Value).Distinct().ToList();
        var names = await db.CatalogItems.AsNoTracking().Where(i => items.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Name);
        return Result.Ok($"{rows.Count} code(s).", ["code", "robux", "item", "used", "who can redeem", "expires", "note"],
            rows.Select(r => new object?[] { r.Code, r.Robux, r.CatalogItemId is { } id ? names.GetValueOrDefault(id, "#" + id) : null, $"{r.Uses}/{r.MaxUses}", RedeemController.Label(r.Requirement), r.ExpiresAt?.ToString("u"), r.Note }));
    }

    // Who redeemed one code, first to last.
    async Task<object> RedeemCodeUsers(Form f)
    {
        var code = RedeemController.Normalize(f.Req("code", "Code"));
        var rc = await db.RedeemCodes.AsNoTracking().FirstOrDefaultAsync(c => c.Code == code) ?? throw new OpError("Unknown code.");
        var rows = await db.RedeemCodeUses.AsNoTracking().Where(u => u.CodeId == rc.Id).OrderBy(u => u.At).ThenBy(u => u.UserId)
            .Join(db.Users, u => u.UserId, x => x.Id, (u, x) => new { u.At, x.Id }).Take(5000).ToListAsync();
        return Result.Ok($"{rc.Code}: redeemed {rc.Uses} of {rc.MaxUses} time(s), first to last{(rows.Count < rc.Uses ? $" (showing {rows.Count})" : "")}.", ["order", "user_id", "redeemed at (UTC)"],
            rows.Select((r, i) => new object?[] { i + 1, r.Id, r.At.ToString("yyyy-MM-dd HH:mm:ss.fff") }));
    }

    async Task<object> DeleteRedeemCode(User me, Form f)
    {
        var code = RedeemController.Normalize(f.Req("code", "Code"));
        var rc = await db.RedeemCodes.FirstOrDefaultAsync(c => c.Code == code) ?? throw new OpError("Unknown code.");
        await using var tx = await db.Database.BeginTransactionAsync();
        db.RedeemCodes.Remove(rc); await db.RedeemCodeUses.Where(u => u.CodeId == rc.Id).ExecuteDeleteAsync(); await db.SaveChangesAsync();
        await Audit(me.Id, "delete-redeem-code", "RedeemCode", rc.Id, code);
        await tx.CommitAsync();
        return Result.Ok("Code deleted.");
    }

    async Task<object> PlusMembership(User me, Form f)
    {
        var users = await UsersOrFail(f.ReqIds("userIds", "User IDs")); var grant = (f.S("mode") ?? "grant") == "grant";
        var svc = HttpContext.RequestServices.GetRequiredService<Rbx.Api.Premium.PremiumService>();
        foreach (var u in users)
        {
            if (grant) await svc.GrantAsync(u.Id, SubscriptionsController.PlusTier, DateTime.UtcNow);
            else await db.PremiumMemberships.Where(p => p.UserId == u.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.ExpiresAt, DateTime.UtcNow).SetProperty(p => p.RenewalEnabled, false));
            await Audit(me.Id, "plus-membership", "User", u.Id, grant ? "granted" : "ended");
        }
        var rows = await db.PremiumMemberships.AsNoTracking().Where(p => users.Select(u => u.Id).Contains(p.UserId)).ToListAsync();
        return Result.Ok($"Roblox Plus {(grant ? "started for" : "ended for")} {users.Count} account(s).", ["userid", "active", "expires", "renews"],
            users.Select(u => { var m = rows.FirstOrDefault(r => r.UserId == u.Id); return new object?[] { u.Id, m is not null && m.ExpiresAt > DateTime.UtcNow, When(m?.ExpiresAt), m?.RenewalEnabled ?? false }; }));
    }

    async Task<object> Transactions(Form f)
    {
        var uid = f.L("userId"); var gid = f.L("groupId");
        if (uid is null && gid is null) throw new OpError("Enter a user ID or a group ID.");
        var q = db.Transactions.AsNoTracking().AsQueryable();
        if (uid is { } u) q = q.Where(t => t.UserId == u);
        if (gid is { } g) q = q.Where(t => t.CounterpartyGroupId == g);
        if (f.L("otherPartyId") is { } o) q = q.Where(t => t.CounterpartyUserId == o || t.CounterpartyGroupId == o);
        if (f.S("kind") is { } k && k != "any") q = Enum.TryParse<TransactionKind>(k, out var kind) ? q.Where(t => t.Kind == kind) : throw new OpError("Unknown transaction type.");
        if (f.D("start") is { } s) q = q.Where(t => t.CreatedAt >= s);
        if (f.D("end") is { } e) q = q.Where(t => t.CreatedAt < e.AddDays(1));
        if (f.L("min") is { } mn) q = q.Where(t => Math.Abs(t.Amount) >= mn);
        if (f.L("max") is { } mx) q = q.Where(t => Math.Abs(t.Amount) <= mx);
        if (f.S("assetName") is { } an) q = q.Where(t => EF.Functions.ILike(t.Description, "%" + an.Replace("%", "") + "%"));
        var rows = await q.OrderByDescending(t => t.Id).Take(500).ToListAsync();
        return Result.Ok($"{rows.Count} transaction(s).", ["id", "date", "member", "type", "description", "amount", "other_party"],
            rows.Select(t => new object?[] { t.Id, When(t.CreatedAt), t.UserId, t.Kind.ToString(), t.Description, t.Amount, t.CounterpartyUserId is { } cu ? $"User {cu}" : t.CounterpartyGroupId is { } cg ? $"Group {cg}" : "" }));
    }

    
    
    // Shared with EZ Imports (Site/EzImport/RobloxImport.cs); its errors become OpErrors for the op dispatcher.
    async Task<JsonElement> RobloxJson(string url)
    {
        try { return await Rbx.Api.Site.EzImport.RobloxImport.JsonAsync(http, url); }
        catch (Rbx.Api.Site.EzImport.ImportError e) { throw new OpError(e.Message); }
    }

    async Task<CatalogItem> CopyOne(long robloxId, string? name, string? description, long? price, string limited, int? quantity, long creatorUserId)
    {
        var d = await RobloxJson($"https://economy.roblox.com/v2/assets/{robloxId}/details");
        CatalogItem item;
        try { item = Rbx.Api.Site.EzImport.RobloxImport.NewAsset(d, robloxId, name, description, price, limited, quantity, creatorUserId); }
        catch (Rbx.Api.Site.EzImport.ImportError e) { throw new OpError(e.Message); }
        var type = item.AssetTypeId;
        db.CatalogItems.Add(item); await db.SaveChangesAsync();
        
        if (type == ProfileBackgrounds.AssetType)
            try { await StoreBackground(item); }
            catch { db.CatalogItems.Remove(item); await db.SaveChangesAsync(); throw; }
        await CreatorOwnership.GrantCreatorCopiesAsync(db, [item]);
        return item;
    }

    async Task StoreBackground(CatalogItem item)
    {
        var c = http.CreateClient("roblox-public"); c.Timeout = TimeSpan.FromSeconds(30); c.MaxResponseContentBufferSize = 12 * 1024 * 1024;
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0");
        try { await ProfileBackgrounds.StoreAsync(c, store, item, avatarRender.BackgroundImage); }
        catch (Exception e) when (e is InvalidOperationException or HttpRequestException) { throw new OpError(e.Message); }
    }

    
    
    async Task<object> BackgroundCopy(User me, Form f)
    {
        var ids = f.Ids("robloxAssetIds");
        if (f.L("robloxUserId") is { } robloxUser)
        {
            var worn = (await RobloxJson($"https://avatar.roblox.com/v1/users/{robloxUser}/avatar")).GetProperty("assets").EnumerateArray()
                .Where(a => a.GetProperty("assetType").GetProperty("id").GetInt32() == ProfileBackgrounds.AssetType).Select(a => a.GetProperty("id").GetInt64()).ToList();
            if (worn.Count == 0 && ids.Count == 0) return Result.Fail($"Roblox does not list a profile background for user {robloxUser}. Enter the background's asset ID instead.");
            ids = [.. ids, .. worn.Except(ids)];
        }
        if (ids.Count == 0) return Result.Fail("Enter a background asset ID or a Roblox user ID.");
        var creator = f.L("creatorUserId") ?? 1; await UsersOrFail([creator]);
        var equip = f.L("equipUserId"); if (equip is { } target) await UsersOrFail([target]);
        var price = f.L("price"); if (price is < 0) throw new OpError("Price can't be negative.");
        var timer = SaleTimer(f);
        var done = new List<CatalogItem>(); var errors = new List<string>();
        foreach (var id in ids.Take(50))
        {
            try
            {
                var item = await db.CatalogItems.FirstOrDefaultAsync(i => i.SourceAssetId == id && i.ItemType == ItemType.Asset);
                if (item is null)
                {
                    item = await CopyOne(id, ids.Count == 1 ? f.S("name") : null, ids.Count == 1 ? f.S("description") : null, price, "none", null, creator);
                    if (timer?.At is { } offAt) { item.OffSaleAt = offAt; await db.SaveChangesAsync(); }
                }
                else if (item.AssetTypeId != ProfileBackgrounds.AssetType) throw new OpError("That asset is not a profile background.");
                else await StoreBackground(item);
                if (item.AssetTypeId != ProfileBackgrounds.AssetType) throw new OpError("That asset is not a profile background.");
                done.Add(item);
            }
            catch (OpError e) { errors.Add($"{id}: {e.Message}"); }
            catch (Exception e) { log.LogWarning(e, "background copy {Id}", id); errors.Add($"{id}: {e.Message}"); }
        }
        if (done.Count == 0) return Result.Fail("Nothing was copied. " + string.Join("; ", errors));
        if (equip is { } user)
        {
            var first = done[0];
            if (!await db.UserAssets.AnyAsync(a => a.UserId == user && a.CatalogItemId == first.Id))
                db.UserAssets.Add(new UserAsset { UserId = user, CatalogItemId = first.Id, Acquisition = AcquisitionKind.Grant });
            var old = await db.UserWornItems.Where(w => w.UserId == user && db.CatalogItems.Any(i => i.Id == w.CatalogItemId && i.AssetTypeId == ProfileBackgrounds.AssetType)).ToListAsync();
            db.UserWornItems.RemoveRange(old.Where(w => w.CatalogItemId != first.Id));
            if (old.All(w => w.CatalogItemId != first.Id)) db.UserWornItems.Add(new UserWornItem { UserId = user, CatalogItemId = first.Id });
            await db.SaveChangesAsync();
        }
        foreach (var i in done) await Audit(me.Id, "background-copy", "CatalogItem", i.Id, $"from Roblox asset {i.SourceAssetId}" + (equip is { } u && i == done[0] ? $", worn by user {u}" : ""));
        return Result.Ok($"Copied {done.Count} background(s){(equip is { } shown ? $"; user {shown} now shows {done[0].Name}" : "")}.{(errors.Count > 0 ? " Skipped: " + string.Join("; ", errors) : "")}",
            ["item_id", "name", "source_asset", "link"], done.Select(i => new object?[] { i.Id, i.Name, i.SourceAssetId, $"/catalog/{i.Id}" }));
    }

    async Task<object> AssetCopy(User me, Form f)
    {
        var ids = f.ReqIds("robloxAssetIds", "Roblox asset IDs");
        var creator = f.L("creatorUserId") ?? 1; await UsersOrFail([creator]);
        var price = f.L("price"); if (price is < 0) throw new OpError("Price can't be negative.");
        var timer = SaleTimer(f);
        var made = new List<CatalogItem>(); var errors = new List<string>();
        foreach (var id in ids)
        {
            if (await db.CatalogItems.AnyAsync(i => i.SourceAssetId == id && i.ItemType == ItemType.Asset) && f.S("allowDuplicate") != "true") { errors.Add($"{id}: already copied"); continue; }
            try { made.Add(await CopyOne(id, ids.Count == 1 ? f.S("name") : null, ids.Count == 1 ? f.S("description") : null, price, f.S("limited") ?? "none", (int?)f.L("quantity"), creator)); }
            catch (OpError e) { errors.Add($"{id}: {e.Message}"); }
            catch (Exception e) { log.LogWarning(e, "asset copy {Id}", id); errors.Add($"{id}: {e.Message}"); }
        }
        if (timer?.At is { } offAt && made.Count > 0) { foreach (var i in made) i.OffSaleAt = offAt; await db.SaveChangesAsync(); }
        foreach (var i in made) await Audit(me.Id, "asset-copy", "CatalogItem", i.Id, $"from Roblox asset {i.SourceAssetId}");
        if (made.Count == 0) return Result.Fail("Nothing was copied. " + string.Join("; ", errors));
        return Result.Ok($"Copied {made.Count} asset(s).{(errors.Count > 0 ? " Skipped: " + string.Join("; ", errors) : "")}", ["item_id", "name", "asset_type", "price", "source_asset", "link"],
            made.Select(i => new object?[] { i.Id, i.Name, Taxonomy.AssetTypes.GetValueOrDefault(i.AssetTypeId, i.AssetTypeId.ToString()), i.PriceRobux?.ToString() ?? "Off sale", i.SourceAssetId, $"/catalog/{i.Id}" }));
    }

    // A classic face from a PNG: the picture is an Image item and the face (asset type 18) is a Decal named "face" showing it,
    // the shape of Roblox's own classic faces, so the catalog's item page, avatars and game servers treat it like one.
    async Task<object> FaceUpload(User me, Form f)
    {
        var name = f.Req("name", "Name"); if (name.Length > 50) throw new OpError("Names are limited to 50 characters.");
        var description = f.S("description") ?? "";
        var price = f.L("price"); if (price is < 0) throw new OpError("Price can't be negative.");
        var creator = f.L("creatorUserId") ?? 1; await UsersOrFail([creator]);
        byte[] png;
        try { png = Convert.FromBase64String(f.Req("file", "PNG file")); } catch (FormatException) { throw new OpError("The file could not be read."); }
        if (png.Length < 24 || png[1] != (byte)'P' || png[2] != (byte)'N' || png[3] != (byte)'G') throw new OpError("Upload a PNG image.");
        if (png.Length > 4 * 1024 * 1024) throw new OpError("Faces are limited to 4 MB.");
        int w = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)), h = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20));
        if (w is < 1 or > 1024 || h is < 1 or > 1024) throw new OpError("Faces are limited to 1024 × 1024 pixels.");
        var (limited, quantity) = LimitedChoice(f);
        var timer = SaleTimer(f);

        var now = DateTime.UtcNow;
        var picture = new CatalogItem { ItemType = ItemType.Asset, AssetTypeId = 1, Name = name, Description = "", CreatorType = CreatorType.User, CreatorTargetId = creator, Source = RowSource.Operator, CreatedAt = now };
        db.CatalogItems.Add(picture); await db.SaveChangesAsync();
        picture.SourceAssetId = picture.Id;
        var face = new CatalogItem
        {
            ItemType = ItemType.Asset, AssetTypeId = 18, Name = name, Description = description, CreatorType = CreatorType.User, CreatorTargetId = creator,
            IsForSale = price is not null, PriceRobux = price, Source = RowSource.Operator, CreatedAt = now,
            Limited = limited, TotalQuantity = quantity, RemainingQuantity = quantity, OffSaleAt = timer?.At,
        };
        db.CatalogItems.Add(face); await db.SaveChangesAsync();
        face.SourceAssetId = face.Id; await db.SaveChangesAsync();
        await CreatorUploadController.SaveAsset(store, cfg, picture.Id, png);
        await CreatorUploadController.SaveAsset(store, cfg, face.Id, System.Text.Encoding.UTF8.GetBytes(
            "<roblox version=\"4\"><Item class=\"Decal\" referent=\"RBX0\"><Properties><string name=\"Name\">face</string>" +
            $"<Content name=\"Texture\"><url>rbxassetid://{picture.Id}</url></Content><token name=\"Face\">5</token></Properties></Item></roblox>"));
        await CreatorOwnership.GrantCreatorCopiesAsync(db, [face]);
        await Audit(me.Id, "face-upload", "CatalogItem", face.Id, $"classic face from a {w}x{h} PNG, image {picture.Id}" + (price is null ? ", off sale" : $", {price} R$")
            + (limited == LimitedKind.None ? "" : $", {limited}" + (quantity is { } q ? $" x{q}" : "")));
        var kind = limited switch { LimitedKind.LimitedUnique => "Limited U", LimitedKind.Limited => "Limited", _ => "Not limited" };
        return Result.Ok($"Created the face {face.Name}" + (limited == LimitedKind.None ? "." : $" ({kind}{(quantity is { } n ? $", stock {n}" : "")})."),
            ["item_id", "name", "image_id", "price", "limited", "link"],
            [[face.Id, face.Name, picture.Id, price?.ToString() ?? "Off sale", kind, $"/catalog/{face.Id}"]]);
    }

    // Limited like Asset Copy: Limited U needs a stock; a plain Limited may have one or only a sale timer.
    static (LimitedKind Limited, int? Quantity) LimitedChoice(Form f)
    {
        var limited = (f.S("limited") ?? "none") switch { "limited" => LimitedKind.Limited, "limitedu" => LimitedKind.LimitedUnique, "none" => LimitedKind.None, _ => throw new OpError("Unknown limited setting.") };
        var quantity = limited == LimitedKind.None ? null : f.L("quantity");
        if (limited == LimitedKind.LimitedUnique && quantity is null) throw new OpError("A Limited U item needs a stock quantity.");
        if (quantity is < 1 or > 1_000_000) throw new OpError("Stock must be 1 to 1,000,000.");
        return (limited, (int?)quantity);
    }

    // An accessory from your own .rbxm or .rbxmx, posted straight to the catalog (no review queue, no fee). Size and type checks as in UgcController.Upload.
    async Task<object> UgcUpload(User me, Form f)
    {
        var name = f.Req("name", "Name"); if (name.Length > 50) throw new OpError("Names are limited to 50 characters.");
        var description = f.S("description") ?? ""; if (description.Length > 1000) throw new OpError("Descriptions are limited to 1000 characters.");
        if (!UgcController.TypeIds.TryGetValue(f.S("assetType") ?? "", out var type)) throw new OpError("Choose an item type.");
        var price = f.L("price"); if (price is < 0 or > 1_000_000_000) throw new OpError("Price must be 0 to 1,000,000,000.");
        var creator = f.L("creatorUserId") ?? EzImport.EzImports.OfficialUserId(cfg); await UsersOrFail([creator]);
        byte[] model;
        try { model = Convert.FromBase64String(f.Req("file", "Model file")); } catch (FormatException) { throw new OpError("The file could not be read."); }
        if (model.Length > 5 * 1024 * 1024) throw new OpError("Models are limited to 5 MB.");
        if (model.Length < 32 || !(model.AsSpan(0, 8).SequenceEqual("<roblox!"u8) || model.AsSpan(0, 8).SequenceEqual("<roblox "u8)))
            throw new OpError("That is not a valid model. In Studio: right-click the accessory, Save to File, type .rbxm or .rbxmx.");
        var (limited, quantity) = LimitedChoice(f);
        var timer = SaleTimer(f);

        var item = new CatalogItem
        {
            ItemType = ItemType.Asset, AssetTypeId = type, Name = name, Description = description, CreatorType = CreatorType.User, CreatorTargetId = creator,
            IsForSale = price is not null, PriceRobux = price, Source = RowSource.Operator, CreatedAt = DateTime.UtcNow,
            Limited = limited, TotalQuantity = quantity, RemainingQuantity = quantity, OffSaleAt = timer?.At, RecentAveragePrice = limited == LimitedKind.None ? 0 : price ?? 0,
        };
        await using var tx = await db.Database.BeginTransactionAsync(); // a failed file write leaves no item behind
        db.CatalogItems.Add(item); await db.SaveChangesAsync();
        item.SourceAssetId = item.Id; await db.SaveChangesAsync();
        await CreatorUploadController.SaveAsset(store, cfg, item.Id, model);
        await CreatorOwnership.GrantCreatorCopiesAsync(db, [item]);
        await Audit(me.Id, "ugc-upload", "CatalogItem", item.Id, $"{f.S("assetType")} from a {model.Length}-byte model" + (price is null ? ", off sale" : $", {price} R$")
            + (limited == LimitedKind.None ? "" : $", {limited}" + (quantity is { } q ? $" x{q}" : "")));
        await tx.CommitAsync();
        return Result.Ok($"Created {item.Name}.", ["item_id", "name", "type", "price", "limited", "link"],
            [[item.Id, item.Name, f.S("assetType"), price?.ToString() ?? "Off sale", limited == LimitedKind.None ? "Not limited" : $"{limited}{(quantity is { } n ? $", stock {n}" : "")}", $"/catalog/{item.Id}"]]);
    }

    async Task<object> BundleCopy(User me, Form f)
    {
        var rid = f.ReqL("robloxBundleId", "Roblox bundle ID");
        var price = f.L("price"); if (price is < 0) throw new OpError("Price can't be negative.");
        var creator = f.L("creatorUserId"); if (creator is { } owner) await UsersOrFail([owner]);
        var timer = SaleTimer(f);
        if (f.S("allowDuplicate") != "true" && (await AdminPanel.RobloxCatalog.CopiedBundlesAsync(db)).TryGetValue(rid, out var have))
            throw new OpError($"Bundle {rid} is already copied: item {have}.");
        (CatalogItem b, int parts, int copied) r;
        try { r = await Rbx.Api.Site.EzImport.RobloxImport.ImportBundleAsync(db, http, log, rid, f.S("name"), price, creator ?? me.Id, creator ?? 1, onCreated: async made =>
        {
            if (f.S("description") is { } text) made.Description = text.Length > 1000 ? text[..1000] : text;
            made.OffSaleAt = timer?.At;
            await db.SaveChangesAsync();
        }); }
        catch (Rbx.Api.Site.EzImport.ImportError e) { throw new OpError(e.Message); }
        var (b, parts, copied) = r; var type = b.BundleType ?? 1;
        await Audit(me.Id, "bundle-copy", "CatalogItem", b.Id, $"from Roblox bundle {rid} ({parts} items, {copied} newly copied)");
        return Result.Ok($"Created bundle {b.Name} with {parts} item(s) ({copied} newly copied).", ["bundle_id", "name", "type", "price", "items", "link"],
            [[b.Id, b.Name, BundlesController.TypeNames[type], price?.ToString() ?? "Off sale", parts, $"/bundles/{b.Id}"]]);
    }

    async Task<object> UserAssets(Form f)
    {
        var uid = f.ReqL("userId", "User ID"); await UsersOrFail([uid]);
        var rows = await db.UserAssets.AsNoTracking().Where(a => a.UserId == uid).Include(a => a.Item).OrderByDescending(a => a.Id).Take(1000).ToListAsync();
        return Result.Ok($"{rows.Count} item(s).", ["user_asset_id", "item_id", "name", "type", "serial", "acquired_by", "resale_price"],
            rows.Select(a => new object?[] { a.Id, a.CatalogItemId, a.Item.Name, a.Item.ItemType == ItemType.Bundle ? "Bundle" : Taxonomy.AssetTypes.GetValueOrDefault(a.Item.AssetTypeId, ""), a.SerialNumber, a.Acquisition.ToString(), a.ResalePrice }));
    }

    async Task<object> GrantItem(User me, Form f)
    {
        var ids = f.ReqIds("userIds", "User IDs"); var users = await UsersOrFail(ids);
        var itemId = f.ReqL("itemId", "Item ID");
        // Grants of a stocked item consume stock like a purchase (same lock, same decrement), all-or-nothing.
        await using var t = await db.Database.BeginTransactionAsync();
        await Stock.LockAsync(db, itemId);
        var it = await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == itemId) ?? throw new OpError("Unknown item id.");
        var limited = it.Limited != LimitedKind.None || it.TotalQuantity is not null; var granted = new List<User>();
        foreach (var u in users)
        {
            if (!limited && await db.UserAssets.AnyAsync(a => a.UserId == u.Id && a.CatalogItemId == it.Id)) continue;
            int? serial = null;
            if (it.TotalQuantity is { } total)
                serial = await Stock.TakeAsync(db, it.Id) ?? throw new OpError($"No copies left (stock {total}). Restock it first; nothing was granted.");
            else if (it.Limited == LimitedKind.LimitedUnique)
                serial = (await db.UserAssets.Where(a => a.CatalogItemId == it.Id).MaxAsync(a => a.SerialNumber) ?? 0) + 1;
            db.UserAssets.Add(new UserAsset { UserId = u.Id, CatalogItemId = it.Id, Acquisition = AcquisitionKind.Grant, SerialNumber = serial, Collectible = limited });
            await db.SaveChangesAsync(); granted.Add(u);
        }
        foreach (var u in granted) await Audit(me.Id, "grant-item", "User", u.Id, $"item {it.Id} {it.Name}");
        await t.CommitAsync();
        return Result.Ok($"Granted {it.Name} to {granted.Count} user(s){(granted.Count < users.Count ? $" ({users.Count - granted.Count} already owned it)" : "")}.", ["userid", "username"], granted.Select(u => new object?[] { u.Id, u.Username }));
    }

    async Task<object> RevokeItem(User me, Form f)
    {
        var ids = f.ReqIds("userAssetIds", "User asset IDs");
        var rows = await db.UserAssets.AsNoTracking().Where(a => ids.Contains(a.Id)).Include(a => a.Item).ToListAsync();
        if (rows.Count == 0) throw new OpError("No matching copies.");
        await using var tx = await db.Database.BeginTransactionAsync();
        // Held until the commit, so no new offer can name these copies; offers that already do are closed as a whole, or the
        // other player could still accept one and get nothing for their side.
        await db.Database.ExecuteSqlInterpolatedAsync($"""SELECT 1 FROM user_assets WHERE "Id" = ANY({ids}) ORDER BY "Id" FOR UPDATE""");
        await db.Trades.Where(t => t.Status == TradeStatus.Open && t.Items.Any(i => ids.Contains(i.UserAssetId)))
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, TradeStatus.RejectedDueToError).SetProperty(t => t.UpdatedAt, DateTime.UtcNow));
        var inTrade = await db.TradeItems.Where(t => ids.Contains(t.UserAssetId)).Select(t => t.UserAssetId).Distinct().ToListAsync();
        await db.UserWornItems.Where(w => rows.Select(r => r.UserId).Contains(w.UserId) && rows.Select(r => r.CatalogItemId).Contains(w.CatalogItemId)).ExecuteDeleteAsync();
        if (inTrade.Count > 0) await db.TradeItems.Where(t => inTrade.Contains(t.UserAssetId)).ExecuteDeleteAsync();
        // Only from the owner just read: a copy sold or traded meanwhile belongs to someone else.
        foreach (var r in rows)
            if (await db.UserAssets.Where(a => a.Id == r.Id && a.UserId == r.UserId).ExecuteDeleteAsync() == 0) throw new OpError($"Copy {r.Id} changed hands. Nothing was revoked; look it up again.");
        foreach (var r in rows) await Audit(me.Id, "revoke-item", "User", r.UserId, $"user asset {r.Id} ({r.Item.Name})");
        await tx.CommitAsync();
        return Result.Ok($"Revoked {rows.Count} copy(ies).", ["user_asset_id", "owner", "item"], rows.Select(r => new object?[] { r.Id, r.UserId, r.Item.Name }));
    }

    async Task<object> AssetTransfer(User me, Form f)
    {
        var copy = await db.UserAssets.AsNoTracking().Include(a => a.Item).FirstOrDefaultAsync(a => a.Id == f.ReqL("userAssetId", "User asset ID")) ?? throw new OpError("Unknown user asset id.");
        var to = (await UsersOrFail([f.ReqL("toUserId", "Recipient user ID")]))[0];
        if (copy.UserId == to.Id) throw new OpError("That user already holds this copy.");
        if (!copy.Collectible && await db.UserAssets.AnyAsync(a => a.UserId == to.Id && a.CatalogItemId == copy.CatalogItemId)) throw new OpError("The recipient already owns this item.");
        var from = copy.UserId;
        await using var tx = await db.Database.BeginTransactionAsync();
        if (await db.UserAssets.Where(a => a.Id == copy.Id && a.UserId == from).ExecuteUpdateAsync(s => s.SetProperty(a => a.UserId, to.Id).SetProperty(a => a.ResalePrice, (long?)null)) == 0)
            throw new OpError("This copy changed hands. Look it up again.");
        await db.UserWornItems.Where(w => w.UserId == from && w.CatalogItemId == copy.CatalogItemId).ExecuteDeleteAsync();
        await Audit(me.Id, "asset-transfer", "UserAsset", copy.Id, $"{copy.Item.Name}: user {from} -> user {to.Id}");
        await tx.CommitAsync();
        return Result.Ok($"Transferred {copy.Item.Name} to {to.Username}.", ["user_asset_id", "item", "from", "to"], [[copy.Id, copy.Item.Name, from, to.Id]]);
    }

    async Task<object> CollectibleAudit(Form f)
    {
        var id = f.ReqL("itemId", "Item ID");
        var it = await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id) ?? throw new OpError("Unknown item id.");
        var rows = await db.UserAssets.AsNoTracking().Where(a => a.CatalogItemId == id).OrderBy(a => a.SerialNumber).ThenBy(a => a.Id)
            .Join(db.Users, a => a.UserId, u => u.Id, (a, u) => new { a.Id, a.SerialNumber, u.Username, a.UserId, a.Acquisition, a.ResalePrice, a.Collectible }).Take(5000).ToListAsync();
        return Result.Ok($"{it.Name}: {rows.Count} cop(ies), RAP {it.RecentAveragePrice:N0}, stock {(it.TotalQuantity is { } q ? $"{it.RemainingQuantity}/{q}" : "unlimited")}.",
            ["user_asset_id", "serial", "owner_id", "owner", "acquired_by", "collectible", "for_resale_at"], rows.Select(r => new object?[] { r.Id, r.SerialNumber, r.UserId, r.Username, r.Acquisition.ToString(), r.Collectible, r.ResalePrice }));
    }

    async Task<object> ItemLookup(Form f)
    {
        var q = f.Req("query", "Item ID or name");
        var items = long.TryParse(q, out var id) ? db.CatalogItems.AsNoTracking().Where(i => i.Id == id || i.SourceAssetId == id) : db.CatalogItems.AsNoTracking().Where(i => EF.Functions.ILike(i.Name, "%" + q.Replace("%", "") + "%"));
        var rows = await items.OrderBy(i => i.Id).Take(200).ToListAsync();
        return Result.Ok($"{rows.Count} item(s).", ["item_id", "kind", "name", "type", "price", "status", "source_asset", "creator"],
            rows.Select(i => new object?[] { i.Id, i.ItemType.ToString(), i.Name, i.ItemType == ItemType.Bundle ? BundlesController.TypeNames.GetValueOrDefault(i.BundleType ?? 1, "") : Taxonomy.AssetTypes.GetValueOrDefault(i.AssetTypeId, ""),
                i.IsForSale ? i.PriceRobux : null, i.TakenDownAt is null ? i.IsForSale ? "On sale" : "Off sale" : "Taken down: " + i.TakedownReason, i.SourceAssetId, $"{i.CreatorType} {i.CreatorTargetId}" }));
    }

    async Task<object> Takedown(User me, Form f, bool down)
    {
        var ids = f.ReqIds("itemIds", "Item IDs"); var reason = down ? f.Req("reason", "Reason") : f.S("reason") ?? "";
        var items = await db.CatalogItems.Where(i => ids.Contains(i.Id)).ToListAsync();
        if (items.Count != ids.Count) throw new OpError("Unknown item id(s): " + string.Join(", ", ids.Except(items.Select(i => i.Id))));
        if (!down)
        {
            // Publishing an upload is the reviewers' decision, and nobody but an admin undoes a takedown of their own item.
            var uploads = await db.UgcSubmissions.AsNoTracking().Where(s => s.CatalogItemId != null && ids.Contains(s.CatalogItemId.Value)).Select(s => new { s.UserId, s.Status }).ToListAsync();
            if (uploads.Any(s => s.Status == ReviewStatus.Pending)) throw new OpError("An upload in this list is still waiting for review. Decide on it in Asset Mods.");
            if (!RolesOf(me).Contains("admins"))
            {
                if (uploads.Any(s => s.Status == ReviewStatus.Rejected)) throw new OpError("An upload in this list was rejected in review. Only administrators can restore it.");
                var myGroups = await db.Groups.Where(g => g.OwnerId == me.Id).Select(g => g.Id).ToListAsync();
                if (uploads.Any(s => s.UserId == me.Id) || items.Any(i => i.CreatorType == CreatorType.User ? i.CreatorTargetId == me.Id : myGroups.Contains(i.CreatorTargetId)))
                    throw new OpError("You can't restore your own item.");
            }
        }
        foreach (var i in items) { i.TakenDownAt = down ? DateTime.UtcNow : null; i.TakedownReason = down ? reason : ""; i.UpdatedAt = DateTime.UtcNow; }
        await db.SaveChangesAsync();
        if (down) await db.UserWornItems.Where(w => ids.Contains(w.CatalogItemId)).ExecuteDeleteAsync(); 
        foreach (var i in items) await Audit(me.Id, down ? "asset-takedown" : "asset-restore", "CatalogItem", i.Id, reason);
        return Result.Ok($"{(down ? "Took down" : "Restored")} {items.Count} item(s).", ["item_id", "name"], items.Select(i => new object?[] { i.Id, i.Name }));
    }

    async Task<object> ItemSale(User me, Form f)
    {
        var itemId = f.ReqL("itemId", "Item ID");
        // Same lock as purchases, so stock is recomputed from a copy count no buyer can change underneath us.
        await using var t = await db.Database.BeginTransactionAsync();
        await Stock.LockAsync(db, itemId);
        var it = await db.CatalogItems.FirstOrDefaultAsync(i => i.Id == itemId) ?? throw new OpError("Unknown item id.");
        var price = f.L("price"); if (price is < 0 or > 1_000_000_000) throw new OpError("Price must be between 0 and 1,000,000,000.");
        it.IsForSale = price is not null; it.PriceRobux = price; it.UpdatedAt = DateTime.UtcNow;
        if (f.S("name") is { } n) it.Name = n; if (f.S("description") is { } d) it.Description = d;
        var kind = f.S("limited") ?? "keep"; var limitNote = "";
        if (kind != "keep")
        {
            // Creator copies stay untradeable and outside the stock (owner decision).
            var copies = await db.UserAssets.Where(a => a.CatalogItemId == it.Id && a.Acquisition != AcquisitionKind.CreatorCopy).OrderBy(a => a.AcquiredAt).ThenBy(a => a.Id).ToListAsync();
            if (kind == "none")
            {
                it.Limited = LimitedKind.None; it.TotalQuantity = it.RemainingQuantity = null;
                foreach (var a in copies.Where(a => a.UserId != TermedCopies.HolderId)) { a.Collectible = false; a.SerialNumber = null; a.ResalePrice = null; }   // termed copies stay as they are
                limitNote = $" Not limited any more ({copies.Count} cop(ies) are normal items now).";
            }
            else if (kind is "limited" or "limitedu")
            {
                // Either kind can be sold from a stock count (Roblox shows that as a Collectible with "Quantity left" and
                // serials); a plain Limited may also have no stock and only a sale timer.
                var q = (int?)f.L("quantity");
                if (q is < 1) throw new OpError("Stock must be at least 1 (leave it empty for no stock limit).");
                if (kind == "limitedu" && q is null) throw new OpError("A Limited U item needs a stock quantity.");
                if (q < copies.Count) throw new OpError($"Stock can't be below the {copies.Count} copies already owned.");
                it.Limited = kind == "limitedu" ? LimitedKind.LimitedUnique : LimitedKind.Limited;
                it.TotalQuantity = q; it.RemainingQuantity = q - copies.Count;
                // A new limited starts its RAP at its price; resales move it from there.
                if (it.RecentAveragePrice == 0) it.RecentAveragePrice = it.PriceRobux ?? 0;
                if (q is null) foreach (var a in copies) { a.Collectible = true; a.SerialNumber = null; }
                else
                {
                    var used = copies.Where(a => a.SerialNumber is { } s && s >= 1 && s <= q).Select(a => a.SerialNumber!.Value).ToHashSet(); var next = 1;
                    foreach (var a in copies)
                    {
                        a.Collectible = true;
                        if (a.SerialNumber is { } sn && sn >= 1 && sn <= q) continue;
                        while (used.Contains(next)) next++;
                        a.SerialNumber = next; used.Add(next);
                    }
                }
                limitNote = $" Now {(kind == "limitedu" ? "Limited U" : "Limited")}, {(q is null ? $"no stock limit ({copies.Count} cop(ies))" : $"{it.RemainingQuantity}/{q} left")}.";
            }
            else throw new OpError("Unknown limited setting.");
        }
        if (SaleTimer(f) is { } timer) { it.OffSaleAt = timer.At; limitNote += timer.At is { } at ? $" Goes off sale {When(at)}." : " Sale timer removed."; }
        if (it.IsForSale && it.RemainingQuantity == 0) { Stock.Settle(it); limitNote += " It is sold out, so it stays off sale until restocked (Stock tool)."; }
        await db.SaveChangesAsync();
        await Audit(me.Id, "item-sale", "CatalogItem", it.Id, (price is null ? "off sale" : $"price {price}, {(it.IsForSale ? "on sale" : "off sale (sold out)")}") + (kind != "keep" ? $", limited={kind}" : "") + (it.OffSaleAt is { } off ? $", off sale at {When(off)}" : ""));
        await t.CommitAsync();
        return Result.Ok($"{it.Name} is {(!it.IsForSale ? "off sale" : $"on sale for {price:N0} R$")}.{limitNote}", ["item_id", "name", "price", "limited"], [[it.Id, it.Name, price, it.Limited.ToString()]]);
    }

    
    readonly record struct Timer(DateTime? At);

    // "offsaleHours": empty leaves the sale timer alone, 0 removes it, otherwise the item goes off sale that many hours from now.
    static Timer? SaleTimer(Form f)
    {
        if (f.S("offsaleHours") is not { } s) return null;
        if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var h) || h < 0 || h > 24 * 366 * 5) throw new OpError("Sale timer must be a number of hours (0 removes it).");
        return new Timer(h == 0 ? null : DateTime.UtcNow.AddHours(h));
    }

    async Task<object> UniverseStatus(User me, Form f)
    {
        var id = f.L("universeId"); var q = f.S("query");
        if (id is { } uid && f.S("set") is { } set && set != "none")
        {
            var e = await db.Experiences.FirstOrDefaultAsync(x => x.Id == uid) ?? throw new OpError("Unknown universe id.");
            e.IsPublic = set == "public"; e.UpdatedAt = DateTime.UtcNow; await db.SaveChangesAsync();
            await Audit(me.Id, "universe-status", "Universe", uid, set);
        }
        var games = db.Experiences.AsNoTracking();
        if (id is { } i2) games = games.Where(e => e.Id == i2); else if (q is not null) games = games.Where(e => EF.Functions.ILike(e.Name, "%" + q.Replace("%", "") + "%"));
        var rows = await games.OrderBy(e => e.Id).Take(200).ToListAsync();
        return Result.Ok($"{rows.Count} experience(s).", ["universe_id", "root_place", "name", "creator", "status", "visits", "genre"],
            rows.Select(e => new object?[] { e.Id, e.RootPlaceId, e.Name, $"{e.CreatorType} {e.CreatorTargetId}", e.IsPublic ? "Public" : "Private", e.Visits, e.Genre }));
    }

    async Task<object> CreateBadge(User me, Form f)
    {
        var uid = f.ReqL("universeId", "Universe ID");
        if (!await db.Experiences.AnyAsync(e => e.Id == uid)) throw new OpError("Unknown universe id.");
        var b = new Badge { UniverseId = uid, Name = f.Req("name", "Name"), Description = f.S("description") ?? "", IconImageAssetId = f.L("iconImageAssetId") };
        db.Badges.Add(b); await db.SaveChangesAsync();
        await Audit(me.Id, "create-badge", "Badge", b.Id, b.Name);
        return Result.Ok($"Created badge {b.Name}.", ["badge_id", "name", "universe", "link"], [[b.Id, b.Name, uid, $"/badges/{b.Id}"]]);
    }

    async Task<object> AwardBadge(User me, Form f)
    {
        var bid = f.ReqL("badgeId", "Badge ID"); var users = await UsersOrFail(f.ReqIds("userIds", "User IDs"));
        var done = new List<User>();
        foreach (var u in users) if (await BadgesController.AwardAsync(db, u.Id, bid)) done.Add(u);
        foreach (var u in done) await Audit(me.Id, "award-badge", "User", u.Id, $"badge {bid}");
        return Result.Ok($"Awarded to {done.Count} of {users.Count} user(s).", ["userid", "username"], done.Select(u => new object?[] { u.Id, u.Username }));
    }

    async Task<object> BadgeScrub(User me, Form f)
    {
        var b = await db.Badges.FirstOrDefaultAsync(x => x.Id == f.ReqL("badgeId", "Badge ID")) ?? throw new OpError("Unknown badge id.");
        var before = $"{b.Name} | {b.Description} | {(b.IsEnabled ? "enabled" : "disabled")}";
        if (f.S("scrub") == "true") { b.Name = "[ Content Deleted ]"; b.Description = "[ Content Deleted ]"; b.IconImageAssetId = null; }
        if (f.S("name") is { } n) b.Name = n; if (f.S("description") is { } d) b.Description = d;
        if (f.S("enabled") is "enable" or "disable") b.IsEnabled = f.S("enabled") == "enable";
        b.UpdatedAt = DateTime.UtcNow; await db.SaveChangesAsync();
        await Audit(me.Id, "badge-scrub", "Badge", b.Id, before);
        return Result.Ok("Badge updated.", ["badge_id", "name", "description", "enabled"], [[b.Id, b.Name, b.Description, b.IsEnabled]]);
    }

    
    async Task<object> SendMessage(User me, Form f)
    {
        var all = f.S("audience") == "all";
        // Same queue, limits, dedup and audit as the Messages module (Site/AdminMessaging).
        var ids = all ? [] : (await UsersOrFail(f.ReqIds("userIds", "User IDs"))).Select(u => u.Id).ToArray();
        var subject = f.Req("subject", "Subject").Trim(); var body = f.Req("body", "Message").Trim();
        if (subject.Length > AdminMessaging.AdminBroadcasts.MaxSubject || body.Length > AdminMessaging.AdminBroadcasts.MaxBody)
            throw new OpError($"Subject max {AdminMessaging.AdminBroadcasts.MaxSubject} and message max {AdminMessaging.AdminBroadcasts.MaxBody} characters.");
        if (ids.Length > AdminMessaging.AdminBroadcasts.MaxRecipients) throw new OpError($"At most {AdminMessaging.AdminBroadcasts.MaxRecipients} user IDs; use audience all.");
        var q = await AdminMessaging.AdminBroadcasts.EnqueueAsync(db, me.Id, all, ids, subject, body);
        return Result.Ok(q.Duplicate ? $"Already queued as broadcast {q.Id} ({q.Total} user(s))." : $"Queued \"{subject}\" for {q.Total} user(s) (broadcast {q.Id}).");
    }

    async Task<object> UserMessages(Form f)
    {
        var uid = f.ReqL("userId", "User ID");
        var rows = await db.SystemMessages.AsNoTracking().Where(m => m.UserId == uid).OrderByDescending(m => m.Id).Take(500).ToListAsync();
        return Result.Ok($"{rows.Count} message(s).", ["id", "sent", "subject", "body", "read", "archived"], rows.Select(m => new object?[] { m.Id, When(m.CreatedAt), m.Subject, m.Body, m.IsRead, m.IsArchived }));
    }

    
    async Task<object> GroupLookup(Form f)
    {
        var q = f.Req("query", "Group ID or name");
        var groups = long.TryParse(q, out var id) ? db.Groups.AsNoTracking().Where(g => g.Id == id) : db.Groups.AsNoTracking().Where(g => EF.Functions.ILike(g.Name, "%" + q.Replace("%", "") + "%"));
        var rows = await groups.OrderBy(g => g.Id).Take(100).Select(g => new { g.Id, g.Name, g.OwnerId, g.Funds, g.HasVerifiedBadge, g.CreatedAt, Members = db.GroupMembers.Count(m => m.GroupId == g.Id) }).ToListAsync();
        return Result.Ok($"{rows.Count} group(s).", ["group_id", "name", "owner_id", "members", "funds", "verified", "created"],
            rows.Select(g => new object?[] { g.Id, g.Name, g.OwnerId, g.Members, g.Funds, g.HasVerifiedBadge, When(g.CreatedAt) }));
    }

    
    async Task<object> UgcWhitelist(User me, Form f)
    {
        var grant = (f.S("mode") ?? "grant") == "grant";
        var users = await UsersOrFail(f.Ids("userIds"));
        if (users.Count == 0) throw new OpError("Enter user IDs.");
        foreach (var u in users)
        {
            await UserSettingsStore.UpdateAsync(db, u.Id, s => s["ugcWhitelisted"] = grant);
            await Audit(me.Id, "ugc-whitelist", "User", u.Id, grant ? "granted" : "revoked");
        }
        return Result.Ok($"UGC upload access {(grant ? "granted to" : "removed from")} {users.Count} user(s).", ["userid", "username", "ugc"], users.Select(u => new object?[] { u.Id, u.Username, grant }));
    }

    async Task<object> ToolboxAccess(User me, Form f)
    {
        var u = (await UsersOrFail([f.ReqL("userId", "User ID")]))[0]; var grant = (f.S("mode") ?? "grant") == "grant";
        if (!grant && u.Id == me.Id) throw new OpError("You cannot remove your own access.");
        List<string> roles = [];
        await using var tx = await db.Database.BeginTransactionAsync();
        if (grant)
        {
            roles = new[] { f.S("department"), f.S("department2") }.Where(r => r is not null).Select(r => r!).Distinct().ToList();
            if (roles.Count == 0) throw new OpError("Choose a department.");                                       
            if (roles.Any(r => !AllRoles.Contains(r))) throw new OpError("Unknown department.");
            if (u.Id == me.Id && !roles.Contains("admins")) throw new OpError("You cannot take the admin role from yourself.");
            // Under the row lock: the account's own settings writes must not put back (or drop) its departments.
            await UserSettingsStore.UpdateAsync(db, u.Id, s =>
            {
                s["toolboxRoles"] = new System.Text.Json.Nodes.JsonArray(roles.Select(r => (System.Text.Json.Nodes.JsonNode)r).ToArray());
                s.Remove("assetModViaDiscord");   // granted by hand now: the Discord role sync must not take it away
            });
        }
        await db.Users.Where(x => x.Id == u.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsAdmin, grant));
        if (!grant) await db.Sessions.Where(s => s.UserId == u.Id).ExecuteDeleteAsync();
        await Audit(me.Id, "toolbox-access", "User", u.Id, grant ? "granted " + string.Join(", ", roles) : "revoked");
        await tx.CommitAsync();
        Infrastructure.SessionCache.Clear();
        return Result.Ok($"Toolbox access {(grant ? "granted to" : "removed from")} {u.Username}.", ["userid", "username", "toolbox", "roles"], [[u.Id, u.Username, grant, string.Join(", ", roles)]]);
    }

    async Task<object> ResetPassword(User me, Form f)
    {
        var u = (await UsersOrFail([f.ReqL("userId", "User ID")]))[0];
        if (u.Id == me.Id) throw new OpError("Change your own password in Settings on the main site.");
        NotOnStaff(me, [u]);
        var generate = (f.S("mode") ?? "generate") == "generate";
        string pw;
        if (generate) pw = RandomNumberGenerator.GetString("abcdefghijkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789", 14);
        else
        {
            pw = f.Raw("password") ?? throw new OpError("New password is required.");   // Raw: S() trims, the password must stay as typed
            // Same rules as AccountController.ChangePassword.
            if (pw.Length is < 8 or > 200 || string.Equals(pw, u.Username, StringComparison.OrdinalIgnoreCase)) throw new OpError("Password is too simple (8-200 characters, not the username).");
        }
        u.PasswordHash = hasher.HashPassword(u, pw);
        await db.SaveChangesAsync();
        await db.Sessions.Where(s => s.UserId == u.Id).ExecuteDeleteAsync();
        Infrastructure.SessionCache.Clear();
        await Site.Security.SecurityStore.LogAsync(db, HttpContext, u.Id, "password-reset-by-staff");
        await Site.Security.SecurityStore.RevokeAllDevicesAsync(db, HttpContext, u.Id, "password-reset-by-staff");
        await Audit(me.Id, "reset-password", "User", u.Id, generate ? "generated temporary password" : "set by staff");
        return generate
            ? Result.Ok($"Password of {u.Username} reset; signed out everywhere. Temporary password (shown once): {pw}", ["userid", "username", "temporary password"], [[u.Id, u.Username, pw]])
            : Result.Ok($"Password of {u.Username} set; signed out everywhere.", ["userid", "username"], [[u.Id, u.Username]]);
    }

    async Task<object> AuditLog(Form f)
    {
        var q = db.AdminAudit.AsNoTracking().AsQueryable();
        if (f.L("adminUserId") is { } a) q = q.Where(x => x.AdminUserId == a);
        if (f.S("targetType") is { } t && t != "any") q = q.Where(x => x.TargetType == t);
        if (f.L("targetId") is { } id) q = q.Where(x => x.TargetId == id);
        if (f.S("action") is { } act) q = q.Where(x => x.Action == act);
        var rows = await q.OrderByDescending(x => x.Id).Take(500).Join(db.Users, x => x.AdminUserId, u => u.Id, (x, u) => new { x, u.Username }).ToListAsync();
        return Result.Ok($"{rows.Count} entr(ies).", ["id", "time", "agent", "operation", "target", "details"],
            rows.Select(r => new object?[] { r.x.Id, When(r.x.CreatedAt), r.Username, r.x.Action, $"{r.x.TargetType} {r.x.TargetId}", IpDisplay.MaskText(r.x.Details) }));
    }


}
