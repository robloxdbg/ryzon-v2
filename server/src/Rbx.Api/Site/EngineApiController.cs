using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

[ApiController]
public class EngineApiController(AppDb db, IConfiguration config, GameJobs jobs, CreatorStore store, EngineHost engine, CreatorScope scope,
    ILogger<EngineApiController> log) : ControllerBase
{
    bool FromEngine => engine.Authorized(Request);

    Guid? GameIdHeader => Guid.TryParse(Request.Headers["Roblox-Game-Id"].ToString(), out var id) ? id : null;

    [HttpPost("/_h/gameinstances.api/v2/CreateOrUpdate")]
    [HttpPost("/_h/gameinstances.api/v1/CreateOrUpdate")]
    [HttpPost("/_h/games.api/v2.0/Refresh")]
    [HttpPost("/_h/games.api/v1.0/Refresh")]
    public IActionResult Beat([FromQuery] Guid gameId, [FromQuery] long placeId, [FromQuery] int port)
    {
        if (!FromEngine) return NotFound();
        jobs.EngineBeat(gameId, placeId, port);
        return Ok();
    }

    [HttpPost("/_h/gameinstances.api/v2/Close")]
    [HttpPost("/_h/gameinstances.api/v1/Close")]
    public IActionResult Closed([FromQuery] Guid gameId)
    {
        if (!FromEngine) return NotFound();
        jobs.EngineClosed(gameId);
        return Ok();
    }

    [HttpGet("/_h/assetgame/Game/ServerPlayers.ashx")]
    public async Task<IActionResult> ServerPlayers([FromQuery] Guid jobId, [FromQuery] string? userIds)
    {
        if (!FromEngine) return NotFound();
        var ids = (userIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => long.TryParse(x, out var v) ? v : 0).Where(x => x > 0).Distinct().Take(700).ToArray();
        if (jobs.EnginePlayers(jobId, ids) is { } seen)
            await RecordPlay(seen.PlaceId, seen.Joined, seen.Stayed, seen.Since);
        return Ok();
    }

    [HttpPost("/_h/api/presence/register-game-presence")]
    public async Task<IActionResult> Present([FromQuery] long visitorId, [FromQuery] Guid gameId)
    {
        if (!FromEngine) return NotFound();
        if (visitorId > 0 && jobs.EngineJoined(gameId, visitorId) is long placeId)
            await RecordPlay(placeId, [visitorId], [], TimeSpan.Zero);
        return Ok();
    }

    [HttpPost("/_h/api/presence/register-absence")]
    public IActionResult Absent([FromQuery] long visitorId)
    {
        if (!FromEngine) return NotFound();
        if (GameIdHeader is { } gameId) jobs.EngineLeft(gameId, visitorId);
        return Ok();
    }

    async Task<Experience?> GameOfPlace(long placeId)
    {
        var owning = store.Shared().SubPlaces.GetValueOrDefault(placeId);
        return await db.Experiences.FirstOrDefaultAsync(e => owning == 0 ? e.RootPlaceId == placeId : e.Id == owning);
    }

    async Task RecordPlay(long placeId, long[] joined, long[] stayed, TimeSpan since)
    {
        if (joined.Length == 0 && stayed.Length == 0) return;
        if (await GameOfPlace(placeId) is not { } game) return;
        var ids = joined.Concat(stayed).ToList();
        var real = await db.Users.Where(u => ids.Contains(u.Id)).Select(u => u.Id).ToListAsync();
        var plays = await db.ExperiencePlays.Where(p => p.ExperienceId == game.Id && real.Contains(p.UserId)).ToDictionaryAsync(p => p.UserId);
        foreach (var id in real)
        {
            if (!plays.TryGetValue(id, out var play)) db.ExperiencePlays.Add(play = new ExperiencePlay { UserId = id, ExperienceId = game.Id });
            play.LastPlayedAt = DateTime.UtcNow;
            if (stayed.Contains(id)) play.SecondsPlayed += (long)since.TotalSeconds;
            else game.Visits++;
        }
        await db.SaveChangesAsync();
    }

    [HttpGet("/_h/api/users/{userId:long}/canmanage/{placeId:long}")]
    public async Task<IActionResult> CanManage(long userId, long placeId)
    {
        if (!FromEngine) return NotFound();
        var game = await GameOfPlace(placeId);
        // Only the game's owner and its editors: the player list shows this as the place owner icon, so staff (who get
        // the admin icon instead) must not count here.
        var can = game is not null && await scope.CanManage(userId, game.CreatorType, game.CreatorTargetId, CreatorScope.Experiences);
        return EngineJson.Of(new { Success = true, CanManage = can });
    }

    [HttpGet("/_h/api/users/{userId:long}/voice")]
    public async Task<IActionResult> Voice(long userId)
    {
        if (!FromEngine) return NotFound();
        var user = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => new { u.IsUnder13, u.Settings }).FirstOrDefaultAsync();
        return Ok(new { enabled = user is not null && VoicePermissions.Enabled(user.IsUnder13, user.Settings, config.GetValue("Voice:NativeEnabled", false)) });
    }

    [HttpGet("/_h/api/v1.1/game-start-info")]
    public IActionResult GameStartInfo() => FromEngine ? Ok(new { }) : NotFound();

    [HttpGet("/_h/assetgame/Game/ChatAttest.ashx")]
    public IActionResult ChatAttest() => FromEngine ? Content("{\"m\":{},\"t\":{}}", "application/json") : NotFound();

    [HttpPost("/moderation/v2/filtertext")]
    [HttpPost("/moderation/filtertext")]
    public async Task<IActionResult> FilterText()
    {
        if (!FromEngine) return NotFound();
        var form = (Request.HasFormContentType ? await Request.ReadFormAsync() : Microsoft.AspNetCore.Http.FormCollection.Empty);
        var filtered = ChatFilter.Apply(form["text"].ToString());
        return EngineJson.Of(new { success = true, data = new { white = filtered, black = filtered, AgeUnder13 = filtered, Age13OrOver = filtered } });
    }

    [HttpGet("/ownership/hasasset")]
    public async Task<IActionResult> HasAsset([FromQuery] long userId, [FromQuery] long assetId)
    {
        if (!FromEngine) return NotFound();
        var owned = await db.UserAssets.AnyAsync(a => a.UserId == userId && a.CatalogItemId == assetId);
        return Content(owned ? "true" : "false", "application/json");
    }

    [HttpPost("/_h/badges/v1/users/{userId:long}/badges/{badgeId:long}/award-badge")]
    public async Task<IActionResult> AwardBadge(long userId, long badgeId, [FromQuery] long placeId)
    {
        if (!FromEngine) return NotFound();
        var game = await GameOfPlace(placeId);
        var badge = await db.Badges.FirstOrDefaultAsync(b => b.Id == badgeId);
        if (game is null || badge is null || badge.UniverseId != game.Id) return BadRequest(new { errors = new[] { new { code = 1, message = $"The badgeId {badgeId} is invalid" } } });
        if (!badge.IsEnabled) return BadRequest(new { errors = new[] { new { code = 2, message = "This badge is disabled." } } });
        if (!await db.Users.AnyAsync(u => u.Id == userId)) return BadRequest(new { errors = new[] { new { code = 3, message = "Unknown user." } } });
        if (!await db.UserBadges.AnyAsync(b => b.UserId == userId && b.BadgeId == badgeId))
        {
            db.UserBadges.Add(new UserBadge { UserId = userId, BadgeId = badgeId });
            await db.SaveChangesAsync();
        }
        return Ok(new { });
    }

    [HttpPost("/reservedservers/create")]
    [HttpPost("/reservedservers/grantaccess")]
    [HttpPost("/reservedservers/locate")]
    public IActionResult ReservedServers() => FromEngine ? StatusCode(501) : NotFound();

    [HttpGet("/engine/v1/joins")]
    public IActionResult Joins([FromQuery] string? jobId) =>
        !engine.Authorized(Request) ? Unauthorized() : Ok(string.IsNullOrEmpty(jobId) ? [] : EngineJoinKeys.Claims(jobId));

    [HttpGet("/engine/v1/place")]
    public async Task<IActionResult> Place([FromQuery] long universeId, [FromQuery] long placeId, [FromQuery] int version)
    {
        if (!FromEngine) return NotFound();
        var data = store.Read(universeId);
        var root = db.Experiences.AsNoTracking().Where(e => e.Id == universeId).Select(e => (long?)e.RootPlaceId).FirstOrDefault();
        if (root is null || version <= 0) return NotFound();
        var file = placeId == root ? store.PlaceFile(universeId, version)
            : data.Places.Any(p => p.PlaceId == placeId) ? store.PlaceFile(universeId, placeId, version) : null;
        if (file is null || !System.IO.File.Exists(file))
        {
            log.LogWarning("the engine asked for place {Place} v{Version} of universe {Universe}, which does not exist", placeId, version, universeId);
            return NotFound();
        }
        return PhysicalFile(await GameAddons.PlaceForAsync(file, db, config, log) ?? file, "application/octet-stream", enableRangeProcessing: false);
    }
}
