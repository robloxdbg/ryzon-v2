using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;




















[ApiController]
public class ExploreApiController(AppDb db, SiteShell shell) : ControllerBase
{
    const int PageSize = 30, SortsPerPage = 6;
    static JsonArray? _catalogue;

    JsonArray Catalogue() => _catalogue ??=
        JsonNode.Parse(System.IO.File.ReadAllText(Path.Combine(shell.Root, "charts", "sorts.json")))!["sorts"]!.AsArray();

    record Row(long Id, long RootPlaceId, string Name, string Description, long Visits, int Up, int Down, DateTime Created, string? Genre);

    async Task<List<Row>> All() => await db.Experiences.AsNoTracking().Where(e => e.IsPublic)
        .Select(e => new Row(e.Id, e.RootPlaceId, e.Name, e.Description, e.Visits,
            db.ExperienceVotes.Count(v => v.ExperienceId == e.Id && v.Up), db.ExperienceVotes.Count(v => v.ExperienceId == e.Id && !v.Up),
            e.CreatedAt, e.Genre)).ToListAsync();

    static string? GenreOf(string sortId)
    {
        const string prefix = "Genre_V1_Trending_in_";
        if (!sortId.StartsWith(prefix)) return null;
        var key = sortId[prefix.Length..].Replace("_V4", "").Replace("_And_", " & ").Replace('_', ' ');
        return Genres.All.FirstOrDefault(g => string.Equals(g, key, StringComparison.OrdinalIgnoreCase));
    }

    
    async Task<List<Row>> Fill(string sortId, List<Row> all)
    {
        var now = DateTime.UtcNow;
        List<Row> ByPlays(Dictionary<long, int> n) =>
            all.Where(r => n.GetValueOrDefault(r.Id) > 0).OrderByDescending(r => n[r.Id]).ThenByDescending(r => r.Visits).ThenBy(r => r.Id).ToList();
        switch (sortId)
        {
            case "Most_engaging_V4":
                return all.OrderByDescending(r => r.Visits).ThenBy(r => r.Id).ToList();
            case "Up_And_Coming_V4":
                return all.Where(r => r.Created >= now.AddDays(-30)).OrderByDescending(r => r.Visits).ThenBy(r => r.Id).ToList();
            case "Top_Rated_V5":
                return all.Where(r => r.Up + r.Down > 0).OrderByDescending(r => (double)r.Up / (r.Up + r.Down)).ThenByDescending(r => r.Up).ThenBy(r => r.Id).ToList();
            case "Top_Trending_V4":
            {
                var since = now.AddDays(-14);
                return ByPlays(await db.ExperiencePlays.Where(p => p.LastPlayedAt >= since).GroupBy(p => p.ExperienceId)
                    .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N));
            }
            case "Top_Revisited_Existing_Users_V4":
                return []; 
        }
        if (GenreOf(sortId) is { } genre)
            return all.Where(r => r.Genre == genre).OrderByDescending(r => r.Visits).ThenBy(r => r.Id).ToList();
        return []; 
    }

    static List<object> Games(List<Row> rows, Func<long, long, int> playing) => rows.Select(r => (object)new
    {
        universeId = r.Id, rootPlaceId = r.RootPlaceId, name = r.Name, totalUpVotes = r.Up, totalDownVotes = r.Down,
        playerCount = playing(r.Id, r.RootPlaceId),
        isSponsored = false, nativeAdData = "", minimumAge = 0, ageRecommendationDisplayName = "",
    }).ToList(); 

    static int Offset(string? token) => int.TryParse(token, out var n) && n > 0 ? n : 0;

    
    async Task<JsonObject?> Body(JsonObject meta, List<Row> all, int offset)
    {
        var o = meta.DeepClone().AsObject();
        if ((string?)o["contentType"] == "Filters") return o; 
        var playing = Occupancy.For(HttpContext);
        // Experiences with people in them come first (stable, so the sort's own order breaks ties), as on Roblox.
        var rows = (await Fill((string)o["sortId"]!, all)).OrderByDescending(r => playing(r.Id, r.RootPlaceId)).ToList();
        if (rows.Count == 0) return null;
        o["games"] = JsonSerializer.SerializeToNode(Games(rows.Skip(offset).Take(PageSize).ToList(), playing));
        o["nextPageToken"] = offset + PageSize < rows.Count ? (offset + PageSize).ToString() : "";
        return o;
    }

    [HttpGet("/_h/apis/explore-api/v1/get-sorts")]
    public async Task<IActionResult> GetSorts([FromQuery] string? sortsPageToken)
    {
        var all = await All();
        var visible = new List<JsonObject>();
        foreach (var m in Catalogue()) if (await Body(m!.AsObject(), all, 0) is { } b) visible.Add(b);
        var start = Offset(sortsPageToken);
        var page = new JsonArray(visible.Skip(start).Take(SortsPerPage).Select(x => (JsonNode)x).ToArray());
        var next = start + SortsPerPage < visible.Count ? (start + SortsPerPage).ToString() : "";
        return Content(new JsonObject { ["sorts"] = page, ["nextSortsPageToken"] = next }.ToJsonString(), "application/json");
    }

    [HttpGet("/_h/apis/explore-api/v1/get-sort-content")]
    public async Task<IActionResult> GetSortContent([FromQuery] string? sortId, [FromQuery] string? pageToken)
    {
        var meta = Catalogue().FirstOrDefault(m => (string?)m!["sortId"] == sortId)?.AsObject();
        if (meta is null || await Body(meta, await All(), Offset(pageToken)) is not { } b)
            return NotFound(new { errors = new[] { new { code = 0, message = "Sort not found." } } });
        return Content(b.ToJsonString(), "application/json");
    }
}
