using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Rbx.Api.Site.Value;

// Item comparison and the value-change log.
public partial class ValueController
{
    const int MaxCompare = 6;

    [HttpGet(P + "/compare")]
    public IActionResult Compare([FromQuery] string? ids)
    {
        if (ValueStore.Current is not { } s) return Warming();
        var picked = (ids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => long.TryParse(x, out var v) ? v : 0).Where(s.ById.ContainsKey).Distinct().Take(MaxCompare).Select(x => s.ById[x]).ToList();
        var idList = string.Join(",", picked.Select(i => i.ItemId));
        var sb = new StringBuilder("<h1>Compare items</h1>");
        if (picked.Count < MaxCompare)
            sb.Append("<div class=\"pick\" data-compare data-api=\"").Append(B).Append("/api/items\" data-ids=\"").Append(idList).Append("\"><input type=\"search\" placeholder=\"Add an item to compare\" aria-label=\"Add an item to compare\" autocomplete=\"off\"><ul class=\"suggest\" role=\"listbox\" hidden></ul></div>")
              .Append("<noscript><p class=\"note\">Adding items needs JavaScript; you can also open <code>").Append(B).Append("/compare?ids=1,2,3</code>.</p></noscript>");
        if (picked.Count == 0) { Empty(sb, "Pick up to " + MaxCompare + " limiteds to see them side by side."); return Page("Compare items", "compare", sb.ToString(), s); }
        sb.Append("<div class=\"card scroll\"><table class=\"compare\"><thead><tr><th></th>");
        foreach (var i in picked)
            sb.Append("<th>").Append(ItemCell(i)).Append(" <a class=\"muted\" href=\"").Append(B).Append("/compare?ids=").Append(string.Join(",", picked.Where(x => x != i).Select(x => x.ItemId))).Append("\" aria-label=\"Remove ").Append(H(i.Name)).Append("\">✕</a></th>");
        sb.Append("</tr></thead><tbody>");
        void Row(string label, Func<ValueItem, string> cell)
        {
            sb.Append("<tr><th>").Append(label).Append("</th>");
            foreach (var i in picked) sb.Append("<td>").Append(cell(i)).Append("</td>");
            sb.Append("</tr>");
        }
        Row("Value", ValueText);
        Row("RAP", Rap);
        Row("Demand", i => DemandPill(i.Demand));
        Row("Trend", i => TrendPill(i.Trend));
        Row("Recent price change", i => Change(i.ChangePct));
        Row("Best price", i => i.BestPrice is null ? "<span class=\"muted\">No sellers</span>" : R(i.BestPrice));
        Row("Listings", i => N(i.Listings));
        Row("Copies", i => N(i.Copies));
        Row("Owners", i => N(i.Owners));
        Row("Hoarded copies", i => N(i.HoardedCopies));
        Row("Stock left", i => i.TotalQuantity is { } t ? $"{N(i.RemainingQuantity ?? 0)} of {N(t)}" : "—");
        Row("Original price", i => R(i.OriginalPrice));
        Row("Sales 7d / 30d / all", i => $"{N(i.Sales7d)} / {N(i.Sales30d)} / {N(i.SalesTotal)}");
        Row("Trades (30d)", i => N(i.Trades30d));
        Row("Favorites", i => N(i.Favorites));
        Row("Type", i => H(TypeName(i.AssetTypeId)) + (i.Limited == 2 ? " · Limited U" : " · Limited"));
        sb.Append("</tbody></table></div>");
        return Page("Compare items", "compare", sb.ToString(), s);
    }

    internal sealed class ChangeRow
    {
        public long ItemId { get; set; } public DateTime Day { get; set; }
        public long? Value { get; set; } public long? PrevValue { get; set; } public short? Demand { get; set; } public short? PrevDemand { get; set; } public short? Trend { get; set; } public short? PrevTrend { get; set; }
    }

    // Each day's final value/demand/trend against the previous recorded day, for the last 30 days.
    Task<List<ChangeRow>> ChangesAsync() => Cached("changes", () =>
    {
        var since = DateTime.UtcNow.Date.AddDays(-31);
        return db.Database.SqlQuery<ChangeRow>($"""
            SELECT "ItemId", "Day", "Value", "PrevValue", "Demand", "PrevDemand", "Trend", "PrevTrend" FROM (
                SELECT "ItemId", "Day", "Value", "Demand", "Trend", lag("Day") OVER w AS "PrevDay",
                       lag("Value") OVER w AS "PrevValue", lag("Demand") OVER w AS "PrevDemand", lag("Trend") OVER w AS "PrevTrend"
                FROM value_item_daily WHERE "Day" >= {since} AND "Rap" IS NOT NULL WINDOW w AS (PARTITION BY "ItemId" ORDER BY "Day")) x
            WHERE "PrevDay" IS NOT NULL AND ("Value" IS DISTINCT FROM "PrevValue" OR "Demand" IS DISTINCT FROM "PrevDemand" OR "Trend" IS DISTINCT FROM "PrevTrend")
            ORDER BY "Day" DESC, "ItemId" LIMIT 500
            """).ToListAsync();
    });

    [HttpGet(P + "/changes")]
    public async Task<IActionResult> Changes()
    {
        if (ValueStore.Current is not { } s) return Warming();
        var rows = (await ChangesAsync()).Where(c => s.ById.ContainsKey(c.ItemId)).ToList();
        var sb = new StringBuilder("<h1>Value changes</h1><p class=\"muted\">Days on which an item's value, demand or trend changed, over the last 30 days. Each day is compared with the previous day Ryzon Value recorded.</p>");
        if (rows.Count == 0) Empty(sb, "No value, demand or trend has changed in the last 30 days (history starts when Ryzon Value first ran).");
        else
        {
            sb.Append("<div class=\"card scroll\"><table><thead><tr><th>Day</th><th>Item</th><th class=\"n\">Value</th><th>Demand</th><th>Trend</th></tr></thead><tbody>");
            foreach (var c in rows)
            {
                var i = s.ById[c.ItemId];
                string Was<T>(T? before, T? now, Func<T?, string> show) where T : struct =>
                    Equals(before, now) ? show(now) : show(before) + " → " + show(now);
                var delta = c.Value is { } v && c.PrevValue is { } pv && pv > 0 && v != pv ? " " + Change((int)Math.Round((v - pv) * 100.0 / pv)) : "";
                sb.Append("<tr><td>").Append(c.Day.ToString("MMM d", Inv)).Append("</td><td>").Append(ItemCell(i)).Append("</td><td class=\"n\">")
                  .Append(Was(c.PrevValue, c.Value, x => R(x))).Append(delta).Append("</td><td>").Append(Was(c.PrevDemand, c.Demand, DemandPill))
                  .Append("</td><td>").Append(Was(c.PrevTrend, c.Trend, TrendPill)).Append("</td></tr>");
            }
            sb.Append("</tbody></table></div>");
        }
        return Page("Value changes", "changes", sb.ToString(), s);
    }

    [HttpGet(P + "/api/changes")]
    public async Task<IActionResult> ApiChanges()
    {
        if (ValueStore.Current is not { } s) return WarmingJson();
        var rows = await ChangesAsync();
        return Json(s, new { updated = s.BuiltAt, changes = rows.Select(c => new { itemId = c.ItemId, day = c.Day.ToString("yyyy-MM-dd", Inv), c.Value, c.PrevValue, c.Demand, c.PrevDemand, c.Trend, c.PrevTrend }) });
    }
}
