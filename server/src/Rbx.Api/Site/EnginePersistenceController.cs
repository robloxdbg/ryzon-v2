using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

[ApiController]
public class EnginePersistenceController(AppDb db, CreatorStore store, EngineHost engine, EngineDataStores stores) : ControllerBase
{
    async Task<long?> Universe(long placeId)
    {
        if (!engine.Authorized(Request)) return null;
        var owning = store.Shared().SubPlaces.GetValueOrDefault(placeId);
        var universe = owning != 0 ? owning
            : await db.Experiences.AsNoTracking().Where(e => e.RootPlaceId == placeId).Select(e => (long?)e.Id).FirstOrDefaultAsync();
        return universe is long id && await stores.Imported(id) ? id : null;
    }

    static int Kind(string? type) => type == "sorted" ? EngineDataStores.Ordered : EngineDataStores.Standard;

    IActionResult Refused() => engine.Authorized(Request) ? EngineJson.Of(new { error = "This game's data stores are not on the engine." }, StatusCodes.Status409Conflict) : NotFound();

    [HttpPost("/persistence/getV2")]
    public async Task<IActionResult> Get([FromQuery] long placeId, [FromQuery] string? type, [FromQuery] string? scope)
    {
        if (await Universe(placeId) is not long universe) return Refused();
        var form = (Request.HasFormContentType ? await Request.ReadFormAsync() : Microsoft.AspNetCore.Http.FormCollection.Empty);
        var data = new List<object>();
        for (var i = 0; i < 100 && form.ContainsKey($"qkeys[{i}].target"); i++)
        {
            var key = form[$"qkeys[{i}].target"].ToString();
            var name = form[$"qkeys[{i}].key"].ToString();
            var keyScope = form[$"qkeys[{i}].scope"].ToString() is { Length: > 0 } s ? s : scope ?? "global";
            if (await stores.Get(universe, Kind(type), name, keyScope, key) is { } value)
                data.Add(new { Key = name, Scope = keyScope, Target = key, Value = value });
        }
        return EngineJson.Of(new { data });
    }

    [HttpPost("/persistence/set")]
    [RequestFormLimits(ValueLengthLimit = 16 * 1024 * 1024)]
    [RequestSizeLimit(64 * 1024 * 1024)]
    public async Task<IActionResult> Set([FromQuery] long placeId, [FromQuery] string key, [FromQuery] string? type, [FromQuery] string? scope, [FromQuery] string target)
    {
        if (await Universe(placeId) is not long universe) return Refused();
        var form = (Request.HasFormContentType ? await Request.ReadFormAsync() : Microsoft.AspNetCore.Http.FormCollection.Empty);
        var value = form["value"].ToString();
        await stores.Set(universe, Kind(type), key, scope ?? "global", target, value);
        return EngineJson.Of(new { data = value });
    }

    [HttpPost("/persistence/increment")]
    public async Task<IActionResult> Increment([FromQuery] long placeId, [FromQuery] string key, [FromQuery] string? type, [FromQuery] string? scope,
        [FromQuery] string target, [FromQuery] long value)
    {
        if (await Universe(placeId) is not long universe) return Refused();
        if (await stores.Increment(universe, Kind(type), key, scope ?? "global", target, value) is not long result)
            return EngineJson.Of(new { error = "The value stored in the key is not an integer." }, StatusCodes.Status400BadRequest);
        return EngineJson.Of(new { data = result });
    }

    [HttpPost("/persistence/remove")]
    public async Task<IActionResult> Remove([FromQuery] long placeId, [FromQuery] string key, [FromQuery] string? type, [FromQuery] string? scope, [FromQuery] string target)
    {
        if (await Universe(placeId) is not long universe) return Refused();
        return EngineJson.Of(new { data = await stores.Remove(universe, Kind(type), key, scope ?? "global", target) });
    }

    [HttpPost("/persistence/getSortedValues")]
    public async Task<IActionResult> Sorted([FromQuery] long placeId, [FromQuery] string key, [FromQuery] string? scope, [FromQuery] int pageSize = 50,
        [FromQuery] bool ascending = false, [FromQuery] string? inclusiveMinValue = null, [FromQuery] string? inclusiveMaxValue = null)
    {
        if (await Universe(placeId) is not long universe) return Refused();
        static double? Bound(string? text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : null;
        var rows = await stores.Sorted(universe, key, scope ?? "global", pageSize, ascending, Bound(inclusiveMinValue), Bound(inclusiveMaxValue));
        return EngineJson.Of(new
        {
            data = new
            {
                Entries = rows.Select(r => new { Target = r.Key, Value = r.Value }),
                ExclusiveStartKey = (string?)null,
            },
        });
    }
}
