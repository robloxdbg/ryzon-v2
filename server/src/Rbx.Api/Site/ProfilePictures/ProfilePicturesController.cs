using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site.ProfilePictures;

[ApiController]
public class ProfilePicturesController(AppDb db, IConfiguration cfg) : ControllerBase
{
    const long BodyLimit = ProfilePictureImages.GifMaxBytes + 1024 * 1024;   // the file plus the form's other fields
    const int AttemptsPerHour = 30;
    static readonly System.Collections.Concurrent.ConcurrentDictionary<long, (DateTime Since, int Count)> Attempts = new();
    // decoding is memory-heavy: one GIF and two still images at a time, at most QueueLimit more waiting for each
    static readonly SemaphoreSlim GifWork = new(1), StaticWork = new(2);
    sealed class Waiters { public int Waiting; }
    static readonly Waiters GifQueue = new(), StaticQueue = new();
    const int QueueLimit = 3;

    string Dir => ProfilePictures.Dir(cfg);

    public record Mine(long Id, string File, string Kind, DateTime CreatedAt);

    async Task<Mine?> ActiveOf(long userId) => await db.Database.SqlQuery<Mine>(
        $"""SELECT "Id", "File", "Kind", "CreatedAt" FROM profile_pictures WHERE "UserId" = {userId} AND "Status" = 'active'""").FirstOrDefaultAsync();

    // The editor's state: what the user may upload and what is set now.
    [HttpGet("/_h/ryzon/profile-picture")]
    public async Task<object> Get()
    {
        var me = HttpContext.RequireUser();
        var perks = await Donors.PerksAsync(db, me.Id);
        var cur = await ActiveOf(me.Id);
        return new
        {
            eligible = perks.CustomPfp, gif = perks.GifPfp,
            limits = new { staticBytes = ProfilePictureImages.StaticMaxBytes, gifBytes = ProfilePictureImages.GifMaxBytes, size = ProfilePictureImages.StaticSize, gifPixels = ProfilePictureImages.MaxGifPixels, gifFrames = ProfilePictureImages.MaxFrames, maxSide = ProfilePictureImages.MaxSide, gifMaxSide = ProfilePictureImages.MaxGifSide },
            current = cur is null ? null : new { id = cur.Id, kind = cur.Kind, url = ProfilePictures.Url(cur.File, cur.Kind == "gif"), createdAt = cur.CreatedAt, shown = perks.CustomPfp },
        };
    }

    // multipart: file + x, y, size (the crop square in the source image's pixels, after EXIF rotation). Every check that
    // needs no body runs before the body is read; attempts (not only successes) are limited per user.
    [HttpPost("/_h/ryzon/profile-picture")]
    [RequestSizeLimit(BodyLimit)]
    [RequestFormLimits(MultipartBodyLengthLimit = BodyLimit)]
    public async Task<object> Upload()
    {
        var me = HttpContext.RequireUser();
        var perks = await Donors.PerksAsync(db, me.Id);
        if (!perks.CustomPfp) throw ApiException.Forbidden(1, "Custom profile pictures are a donator perk ($10 or more).");
        if (Request.ContentLength > BodyLimit) throw ApiException.BadRequest(4, "The file is too large (25 MB at most for GIFs, 8 MB for JPG and PNG).");
        var now = DateTime.UtcNow;
        var a = Attempts.AddOrUpdate(me.Id, _ => (now, 1), (_, v) => now - v.Since > TimeSpan.FromHours(1) ? (now, 1) : (v.Since, v.Count + 1));
        if (Attempts.Count > 50_000) Attempts.Clear();
        if (a.Count > AttemptsPerHour) throw new ApiException(429, 8, "You've tried to change your profile picture too often. Try again in an hour.");

        if (!Request.HasFormContentType) throw ApiException.BadRequest(9, "Choose an image to upload.");
        var form = await Request.ReadFormAsync(HttpContext.RequestAborted);
        var file = form.Files.GetFile("file");
        if (file is null || file.Length == 0) throw ApiException.BadRequest(9, "Choose an image to upload.");
        if (file.Length > ProfilePictureImages.GifMaxBytes) throw ApiException.BadRequest(4, "The file is too large (25 MB at most for GIFs, 8 MB for JPG and PNG).");
        static double Num(string? s) => double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : double.NaN;
        double x = Num(form["x"]), y = Num(form["y"]), size = Num(form["size"]);

        byte[] bytes;
        using (var ms = new MemoryStream((int)file.Length)) { await file.CopyToAsync(ms); bytes = ms.ToArray(); }
        // GIFs decode every frame into memory (up to ~500 MB), so one at a time; a short queue, then "busy".
        var gifJob = ProfilePictureImages.Sniff(bytes) == ProfilePictureImages.Format.Gif;
        var (gate, queue) = gifJob ? (GifWork, GifQueue) : (StaticWork, StaticQueue);
        var busy = new ApiException(503, 10, "Ryzon is busy processing other pictures. Try again in a moment.");
        bool got = false;
        try { got = Interlocked.Increment(ref queue.Waiting) <= QueueLimit && await gate.WaitAsync(TimeSpan.FromSeconds(20), HttpContext.RequestAborted); }
        finally { Interlocked.Decrement(ref queue.Waiting); }
        if (!got) throw busy;
        ProfilePictureImages.Result r;
        try { r = await Task.Run(() => ProfilePictureImages.Process(bytes, perks.CustomPfp, perks.GifPfp, x, y, size)); }
        finally { gate.Release(); }

        var name = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var original = $"originals/{name}.{ProfilePictureImages.Extension(r.Source)}";
        var files = new List<string> { SafeFiles.Under(Dir, original)!, SafeFiles.Under(Dir, name + ".png")! };
        if (r.Gif) files.Add(SafeFiles.Under(Dir, name + ".gif")!);
        var kind = r.Gif ? "gif" : "static";
        try
        {
            Directory.CreateDirectory(Path.Combine(Dir, "originals"));
            await System.IO.File.WriteAllBytesAsync(files[0], bytes);
            await System.IO.File.WriteAllBytesAsync(files[1], r.Still);
            if (r.Gif) await System.IO.File.WriteAllBytesAsync(files[2], r.Main);
            await using var tx = await db.Database.BeginTransactionAsync();
            // one active picture per user: serialize this user's uploads (the partial unique index is the backstop)
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(7300, {(int)me.Id})");
            await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE profile_pictures SET "Status" = 'replaced' WHERE "UserId" = {me.Id} AND "Status" = 'active'""");
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO profile_pictures ("UserId", "File", "OriginalFile", "Kind", "Bytes", "OriginalBytes")
                VALUES ({me.Id}, {name}, {original}, {kind}, {(long)r.Main.Length}, {(long)bytes.Length})
                """);
            await tx.CommitAsync();
        }
        catch
        {
            foreach (var f in files) try { System.IO.File.Delete(f); } catch (IOException) { }
            throw;
        }
        ProfilePictures.Forget(me.Id);
        return new { kind, url = ProfilePictures.Url(name, r.Gif), still = ProfilePictures.Url(name, false), frames = r.Frames };
    }

    // Back to the rendered avatar headshot.
    [HttpDelete("/_h/ryzon/profile-picture")]
    public async Task<object> Clear()
    {
        var me = HttpContext.RequireUser();
        var n = await db.Database.ExecuteSqlInterpolatedAsync(
            $"""UPDATE profile_pictures SET "Status" = 'cleared', "RemovedAt" = now(), "RemovedBy" = {me.Id} WHERE "UserId" = {me.Id} AND "Status" = 'active'""");
        ProfilePictures.Forget(me.Id);
        return new { cleared = n > 0 };
    }

    [HttpGet("/profile-pictures/{file:regex(^[[0-9a-f]]{{32}}\\.(png|gif)$)}")]
    public async Task<IActionResult> Image(string file)
    {
        var gif = file.EndsWith(".gif", StringComparison.Ordinal);
        var hex = file[..32];
        var kind = await db.Database.SqlQuery<string>(
            $"""SELECT "Kind" AS "Value" FROM profile_pictures WHERE "File" = {hex} AND "Status" <> 'removed'""").FirstOrDefaultAsync();
        return kind is null || gif && kind != "gif" ? NotFound() : Send(file, gif ? "image/gif" : "image/png", immutable: true);
    }

    IActionResult Send(string relative, string type, bool immutable)
    {
        var path = SafeFiles.Under(Dir, relative);
        if (path is null || !System.IO.File.Exists(path)) return NotFound();
        Response.Headers.CacheControl = immutable ? "public, max-age=31536000, immutable" : "private, no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
        Response.Headers.ContentDisposition = "inline";
        return PhysicalFile(path, type);
    }

    // ---- Admin: moderation (role moderators; admins always pass) ----

    public record AdminRow(long Id, long UserId, string Username, string File, string OriginalFile, string Kind, string Status, long Bytes, long OriginalBytes,
        DateTime CreatedAt, DateTime? RemovedAt, long? RemovedBy, string? RemovedReason);

    const int PageSize = 48;

    [HttpGet("/__admin/api/pfp")]
    public async Task<object> List([FromQuery] string? status, [FromQuery] string? kind, [FromQuery] long? userId, [FromQuery] int page = 0)
    {
        await StaffGate.RequireAsync(HttpContext, db, "moderators");
        status = status is "active" or "replaced" or "cleared" or "removed" ? status : "";
        kind = kind is "static" or "gif" ? kind : "";
        page = Math.Clamp(page, 0, 10_000);
        var uid = userId ?? 0;
        var rows = await db.Database.SqlQuery<AdminRow>($"""
            SELECT p."Id", p."UserId", u."Username", p."File", p."OriginalFile", p."Kind", p."Status", p."Bytes", p."OriginalBytes",
                   p."CreatedAt", p."RemovedAt", p."RemovedBy", p."RemovedReason"
            FROM profile_pictures p JOIN users u ON u."Id" = p."UserId"
            WHERE ({status} = '' OR p."Status" = {status}) AND ({kind} = '' OR p."Kind" = {kind}) AND ({uid} = 0 OR p."UserId" = {uid})
            ORDER BY p."Id" DESC LIMIT {PageSize + 1} OFFSET {page * PageSize}
            """).ToListAsync();
        return new
        {
            data = rows.Take(PageSize).Select(p => new
            {
                id = p.Id, userId = p.UserId, username = p.Username, kind = p.Kind, status = p.Status, bytes = p.Bytes, originalBytes = p.OriginalBytes,
                createdAt = p.CreatedAt, removedAt = p.RemovedAt, removedBy = p.RemovedBy, removedReason = p.RemovedReason,
                image = $"/__admin/api/pfp/{p.Id}/image", original = $"/__admin/api/pfp/{p.Id}/original",
            }),
            page, hasMore = rows.Count > PageSize,
        };
    }

    // Moderators see every picture, removed ones included, through this staff-only route (the public one 404s them).
    [HttpGet("/__admin/api/pfp/{id:long}/{which:regex(^(image|original)$)}")]
    public async Task<IActionResult> AdminFile(long id, string which)
    {
        await StaffGate.RequireAsync(HttpContext, db, "moderators");
        var p = await db.Database.SqlQuery<Mine>($"""SELECT "Id", "File", "Kind", "CreatedAt" FROM profile_pictures WHERE "Id" = {id}""").FirstOrDefaultAsync();
        if (p is null) return NotFound();
        if (which == "image") return Send(ProfilePictures.Url(p.File, p.Kind == "gif")["/profile-pictures/".Length..], p.Kind == "gif" ? "image/gif" : "image/png", immutable: false);
        var orig = await db.Database.SqlQuery<string>($"""SELECT "OriginalFile" AS "Value" FROM profile_pictures WHERE "Id" = {id}""").SingleAsync();
        var fmt = orig.EndsWith(".gif") ? ProfilePictureImages.Format.Gif : orig.EndsWith(".png") ? ProfilePictureImages.Format.Png : ProfilePictureImages.Format.Jpeg;
        return Send(orig, ProfilePictureImages.ContentType(fmt), immutable: false);
    }

    [HttpPost("/__admin/api/pfp/{id:long}/remove")]
    public async Task<object> Remove(long id, [FromBody] JsonElement body)
    {
        var staff = await StaffGate.RequireAsync(HttpContext, db, "moderators");
        var reason = body.ValueKind == JsonValueKind.Object && body.TryGetProperty("reason", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString()!.Trim() : "";
        if (reason.Length is < 3 or > 500) throw ApiException.BadRequest(1, "Give a reason (3–500 characters).");
        await using var tx = await db.Database.BeginTransactionAsync();
        var owner = await db.Database.SqlQuery<long>($"""
            UPDATE profile_pictures SET "Status" = 'removed', "RemovedAt" = now(), "RemovedBy" = {staff.Id}, "RemovedReason" = {reason}
            WHERE "Id" = {id} AND "Status" <> 'removed' RETURNING "UserId" AS "Value"
            """).ToListAsync();
        if (owner.Count == 0) throw ApiException.Conflict(2, "That picture doesn't exist or was already removed.");
        MessagesController.Send(db, owner[0], "Your profile picture was removed",
            $"A moderator removed a profile picture you uploaded because it breaks the rules.\n\nReason: {reason}\n\nYour profile shows your avatar again. You can upload a different picture from Profile › Edit Profile.");
        await StaffGate.AuditAsync(db, staff.Id, "pfp-remove", "ProfilePicture", id, $"user {owner[0]}: {reason}");
        await tx.CommitAsync();
        ProfilePictures.Forget(owner[0]);
        return new { id, userId = owner[0], status = "removed" };
    }
}
