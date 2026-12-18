using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

/// <summary>The app's Charts tab (<c>charts-api</c>): the charts built from this site's public experiences.</summary>
[ApiController]
public class ChartsApiController(AppDb db) : ControllerBase
{
    async Task<(List<HomeFeed.Game> Popular, List<HomeFeed.Game> Newest)> Games()
    {
        var playing = Occupancy.For(HttpContext);
        async Task<List<HomeFeed.Game>> Load(IQueryable<Experience> q)
        {
            var rows = await q.Select(e => new
            {
                e.Id, e.RootPlaceId, e.Name, e.Description, e.CreatorType, e.CreatorTargetId, e.Genre, e.MaxPlayers, e.CreatedAt, e.UpdatedAt, e.Visits,
                Up = db.ExperienceVotes.Count(v => v.ExperienceId == e.Id && v.Up), Down = db.ExperienceVotes.Count(v => v.ExperienceId == e.Id && !v.Up),
                Favorites = db.ExperienceFavorites.Count(f => f.ExperienceId == e.Id),
            }).ToListAsync();
            // Like Roblox, experiences people are in right now lead every chart; the chart's own order breaks ties.
            return rows.Select(e => new HomeFeed.Game(e.Id, e.RootPlaceId, e.Name, e.Description ?? "", e.CreatorType == CreatorType.Group ? "Group" : "User", e.CreatorTargetId,
                playing(e.Id, e.RootPlaceId), e.Up, e.Down, e.Genre, e.MaxPlayers, e.CreatedAt, e.UpdatedAt, e.Favorites, e.Visits, "Minimal", null, 0, Array.Empty<string>(), false)).OrderByDescending(g => g.Players).Take(60).ToList();
        }
        var open = db.Experiences.AsNoTracking().Where(e => e.IsPublic);
        var popular = await Load(open.OrderByDescending(e => e.Visits).ThenBy(e => e.Id));
        var newest = await Load(open.OrderByDescending(e => e.CreatedAt).ThenBy(e => e.Id));
        return (popular, newest);
    }

    static IReadOnlyList<HomeFeed.Game> Pick(string sortId, List<HomeFeed.Game> popular, List<HomeFeed.Game> newest) =>
        sortId is "up-and-coming" ? newest : popular;

    // Phones (iOS 2.742, FFlagSduiChartsPostBody) send the same request as a POST with a protobuf body; the answer is the same.
    [HttpGet("/_h/apis/charts-api/v1/charts-page")]
    [HttpPost("/_h/apis/charts-api/v1/charts-page")]
    public async Task<IActionResult> Page()
    {
        var (popular, newest) = await Games();
        var all = popular.Concat(newest).GroupBy(g => g.Id).Select(g => g.First()).ToList();
        return File(ChartsFeed.Page(all, id => Pick(id, popular, newest)), "application/x-protobuf");
    }

    [HttpGet("/_h/apis/charts-api/v1/charts-sort-detail")]
    [HttpPost("/_h/apis/charts-api/v1/charts-sort-detail")]
    public async Task<IActionResult> Detail([FromQuery] string? sortId)
    {
        if (string.IsNullOrEmpty(sortId) && HttpMethods.IsPost(Request.Method)) sortId = await PostedSortId();
        var sorts = ChartsFeed.Sorts();
        var id = string.IsNullOrEmpty(sortId) ? sorts[0].Id : sortId;
        var title = sorts.FirstOrDefault(s => s.Id == id).Title ?? id;
        var (popular, newest) = await Games();
        return File(ChartsFeed.Detail(id, title, Pick(id, popular, newest)), "application/x-protobuf");
    }

    // The POST body is a protobuf message whose field 1 is the sort id (field 5 is the session id).
    async Task<string?> PostedSortId()
    {
        using var ms = new MemoryStream();
        await Request.Body.CopyToAsync(ms, HttpContext.RequestAborted);
        if (ms.Length is 0 or > 65536) return null;
        try
        {
            var s = new Google.Protobuf.CodedInputStream(ms.ToArray()); uint tag;
            while ((tag = s.ReadTag()) != 0)
            {
                if (tag == ((1 << 3) | 2)) return s.ReadString();
                s.SkipLastField();
            }
        }
        catch (Google.Protobuf.InvalidProtocolBufferException) { }
        return null;
    }

    // What each chart is called and its "about this chart" text (Roblox's own list, Site/charts-sorts-metadata.json).
    static readonly Lazy<string> SortsMetadata = new(() => System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Site", "charts-sorts-metadata.json")));

    [HttpGet("/_h/apis/charts-api/v1/get-sorts-metadata")]
    public ContentResult Metadata() => Content(SortsMetadata.Value, "application/json");
}
