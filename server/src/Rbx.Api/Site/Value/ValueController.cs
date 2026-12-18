using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site.Value;

// Ryzon Value pages and JSON API. Served on value.<domain> (Program.cs maps it to /_h/value) and at /value on any host.
// Everything is drawn from ValueStore.Current (rebuilt by ValueWorker); the only per-request queries are one item's
// recent sales and daily history and one player's copies, each cached for a minute.
[ApiController]
[AllowModeratedAccount]
public partial class ValueController(AppDb db, AvatarRender render) : ControllerBase
{
    const string P = "/_h/value";
    const int PageSize = 100;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    bool OnValueHost => Request.Host.Host.StartsWith("value.", StringComparison.OrdinalIgnoreCase);
    string B => OnValueHost ? "" : "/value";                                         // base for links on this host
    string Main => OnValueHost ? "https://" + Request.Host.Host["value.".Length..] : ""; // the main Ryzon site

    // ---------- pages ----------

    [HttpGet(P)]
    public IActionResult Home()
    {
        if (ValueStore.Current is not { } s) return Warming();
        var m = s.Market;
        var sb = new StringBuilder();
        sb.Append("<section class=\"hero\"><h1>Ryzon Value</h1><p>Values, RAP, demand and trends for every Ryzon limited, computed from real marketplace sales. <a href=\"").Append(B).Append("/about\">How values work</a></p>")
          .Append("<form class=\"search\" action=\"").Append(B).Append("/items\"><input name=\"q\" placeholder=\"Search limiteds\" aria-label=\"Search limiteds\"><button>Search</button></form></section>");
        sb.Append("<section class=\"tiles\">");
        Tile(sb, "Limiteds", N(m.Items));
        Tile(sb, "Copies", N(m.Copies));
        Tile(sb, "Market value", R(m.ValueCap));
        Tile(sb, "Market RAP", R(m.RapCap));
        Tile(sb, "Sales (24h)", N(m.Sales24h), m.Sales24h > 0 ? R(m.Volume24h) + " volume" : null);
        Tile(sb, "Sales (7d)", N(m.Sales7d), m.Sales7d > 0 ? R(m.Volume7d) + " volume" : null);
        Tile(sb, "Trades (24h)", N(m.Trades24h), N(m.TradesTotal) + " all time");
        Tile(sb, "Listings", N(m.Listings));
        sb.Append("</section>");

        sb.Append("<div class=\"grid2\">");
        Cards(sb, "Top movers", B + "/items?sort=change", s.Items.Where(i => i.ChangePct is not null).OrderByDescending(i => Math.Abs(i.ChangePct!.Value)).ThenByDescending(i => i.Worth).Take(8),
            i => Change(i.ChangePct), "No item has enough recent sales to show a trend yet.");
        Cards(sb, "Most valuable", B + "/items?sort=value", s.Items.Where(i => i.Worth > 0).OrderByDescending(i => i.Worth).Take(8), i => R(i.Worth), "No limited has a value yet.");
        Cards(sb, "Most sold (7 days)", B + "/items?sort=sales", s.Items.Where(i => i.Sales7d > 0).OrderByDescending(i => i.Sales7d).ThenByDescending(i => i.Worth).Take(8), i => N(i.Sales7d) + " sold", "No resales in the last 7 days.");
        Cards(sb, "Most traded (30 days)", B + "/items?sort=trades", s.Items.Where(i => i.Trades30d > 0).OrderByDescending(i => i.Trades30d).ThenByDescending(i => i.Worth).Take(8), i => N(i.Trades30d) + " traded", "No completed trades in the last 30 days.");
        sb.Append("</div>");

        sb.Append("<section class=\"card\"><h2>Recent sales</h2>");
        if (s.RecentSales.Count == 0) Empty(sb, "No resales have been recorded yet.");
        else
        {
            sb.Append("<div class=\"scroll\"><table><thead><tr><th>Item</th><th class=\"n\">Price</th><th class=\"n\">RAP</th><th class=\"n\">When</th></tr></thead><tbody>");
            foreach (var x in s.RecentSales.Take(20))
            {
                var i = s.ById[x.ItemId];
                sb.Append("<tr><td>").Append(ItemCell(i)).Append("</td><td class=\"n\">").Append(R(x.Price)).Append("</td><td class=\"n\">").Append(Rap(i)).Append("</td><td class=\"n\">").Append(Ago(x.At)).Append("</td></tr>");
            }
            sb.Append("</tbody></table></div>");
        }
        sb.Append("</section>");
        return Page("Market overview", "home", sb.ToString(), s);
    }

    [HttpGet(P + "/items")]
    public IActionResult Items([FromQuery] string? q, [FromQuery] int? type, [FromQuery] string? demand, [FromQuery] string? trend, [FromQuery] int? kind,
        [FromQuery] long? min, [FromQuery] long? max, [FromQuery] string? sort, [FromQuery] string? dir, [FromQuery] int page = 1)
    {
        if (ValueStore.Current is not { } s) return Warming();
        IEnumerable<ValueItem> rows = s.Items;
        q = q?.Trim();
        if (!string.IsNullOrEmpty(q)) rows = rows.Where(i => i.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || i.ItemId.ToString(Inv) == q);
        if (type is { } t) rows = rows.Where(i => i.AssetTypeId == t);
        if (kind is 1 or 2) rows = rows.Where(i => i.Limited == kind);
        rows = TierFilter(rows, demand, i => i.Demand);
        rows = TierFilter(rows, trend, i => i.Trend);
        if (min is { } lo) rows = rows.Where(i => i.Worth >= lo);
        if (max is { } hi) rows = rows.Where(i => i.Worth <= hi);
        sort = Sorts.ContainsKey(sort ?? "") ? sort! : "value";
        var asc = dir == "asc" || (dir is null && sort == "name");
        var list = Sort(rows, sort, asc).ToList();
        var pages = Math.Max(1, (list.Count + PageSize - 1) / PageSize);
        page = Math.Clamp(page, 1, pages);

        var sb = new StringBuilder();
        sb.Append("<h1>Item list</h1><form class=\"filters\" method=\"get\" data-auto>")
          .Append("<input name=\"q\" value=\"").Append(H(q)).Append("\" placeholder=\"Name or ID\" aria-label=\"Search\">")
          .Append(Select("type", "All types", s.Items.Select(i => i.AssetTypeId).Distinct().OrderBy(TypeName).Select(id => (id.ToString(Inv), TypeName(id))), type?.ToString(Inv)))
          .Append(Select("kind", "Limited & Limited U", [("1", "Limited"), ("2", "Limited U")], kind?.ToString(Inv)))
          .Append(Select("demand", "Any demand", ValueModel.DemandNames.Select((n, k) => (k.ToString(Inv), n)).Reverse().Append(("none", "Not enough data")), demand))
          .Append(Select("trend", "Any trend", ValueModel.TrendNames.Select((n, k) => (k.ToString(Inv), n)).Append(("none", "Not enough data")), trend))
          .Append("<input name=\"min\" type=\"number\" min=\"0\" value=\"").Append(min?.ToString(Inv)).Append("\" placeholder=\"Min value\" aria-label=\"Minimum value\">")
          .Append("<input name=\"max\" type=\"number\" min=\"0\" value=\"").Append(max?.ToString(Inv)).Append("\" placeholder=\"Max value\" aria-label=\"Maximum value\">")
          .Append("<input type=\"hidden\" name=\"sort\" value=\"").Append(sort).Append("\"><input type=\"hidden\" name=\"dir\" value=\"").Append(asc ? "asc" : "desc").Append("\">")
          .Append("<button>Apply</button><a class=\"btn ghost\" href=\"").Append(B).Append("/items\">Reset</a></form>");
        sb.Append("<p class=\"muted\">").Append(N(list.Count)).Append(list.Count == 1 ? " item" : " items").Append(pages > 1 ? $" · page {page} of {pages}" : "").Append("</p>");
        if (list.Count == 0) Empty(sb, s.Items.Count == 0 ? "There are no limiteds on Ryzon yet." : "No items match these filters.");
        else
        {
            string Th(string key, string label, bool num = true)
            {
                var nextAsc = sort == key ? !asc : key == "name";
                var mark = sort == key ? (asc ? " ▲" : " ▼") : "";
                return $"<th class=\"{(num ? "n" : "")}\"><a href=\"{H(Query(("sort", key), ("dir", nextAsc ? "asc" : "desc"), ("page", null)))}\">{label}{mark}</a></th>";
            }
            sb.Append("<div class=\"scroll\"><table class=\"items\"><thead><tr>").Append(Th("name", "Item", false)).Append(Th("value", "Value")).Append(Th("rap", "RAP"))
              .Append(Th("demand", "Demand", false)).Append(Th("trend", "Trend", false)).Append(Th("best", "Best price")).Append(Th("copies", "Copies"))
              .Append(Th("owners", "Owners")).Append(Th("sales", "Sales 30d")).Append("</tr></thead><tbody>");
            foreach (var i in list.Skip((page - 1) * PageSize).Take(PageSize))
                sb.Append("<tr><td>").Append(ItemCell(i)).Append("</td><td class=\"n\">").Append(ValueText(i)).Append("</td><td class=\"n\">").Append(Rap(i))
                  .Append("</td><td>").Append(DemandPill(i.Demand)).Append("</td><td>").Append(TrendPill(i.Trend)).Append("</td><td class=\"n\">").Append(i.BestPrice is null ? "<span class=\"muted\">No sellers</span>" : R(i.BestPrice))
                  .Append("</td><td class=\"n\">").Append(N(i.Copies)).Append("</td><td class=\"n\">").Append(N(i.Owners)).Append("</td><td class=\"n\">").Append(N(i.Sales30d)).Append("</td></tr>");
            sb.Append("</tbody></table></div>");
            Pager(sb, page, pages);
        }
        return Page("Item list", "items", sb.ToString(), s);
    }

    [HttpGet(P + "/item/{id:long}")]
    public async Task<IActionResult> Item(long id)
    {
        if (ValueStore.Current is not { } s) return Warming();
        if (!s.ById.TryGetValue(id, out var i)) return Page("Item not found", "items", "<h1>Item not found</h1><p>This is not a Ryzon limited, or it is no longer listed. <a href=\"" + B + "/items\">Browse the item list</a></p>", s, 404);
        var (daily, sales) = await ItemDataAsync(id);
        var holders = s.Holders.GetValueOrDefault(id) ?? [];
        var sb = new StringBuilder();
        sb.Append("<section class=\"item-head\"><img class=\"thumb big\" src=\"").Append(B).Append("/img/item/").Append(id).Append("\" alt=\"\"><div><h1>").Append(H(i.Name)).Append("</h1><p class=\"badges\">")
          .Append("<span class=\"badge\">").Append(i.Limited == 2 ? "Limited U" : "Limited").Append("</span><span class=\"badge\">").Append(H(TypeName(i.AssetTypeId))).Append("</span>");
        if (i.Projected) sb.Append("<span class=\"badge warn\" title=\"Staff flagged this RAP as inflated by unusual sales\">Projected</span>");
        if (i.ValueSource == ValueModel.SourceStaff) sb.Append("<span class=\"badge\" title=\"Set by Ryzon staff\">Staff value</span>");
        sb.Append("</p><p><a class=\"btn\" href=\"").Append(Main).Append("/catalog/").Append(id).Append("\">View on Ryzon</a></p></div></section>");
        if (i.Note.Length > 0) sb.Append("<p class=\"note\"><strong>Staff note:</strong> ").Append(H(i.Note)).Append("</p>");

        sb.Append("<section class=\"tiles\">");
        Tile(sb, "Value", ValueText(i), SourceLabel(i.ValueSource));
        Tile(sb, "RAP", Rap(i), "Recent average price");
        Tile(sb, "Demand", DemandPill(i.Demand));
        Tile(sb, "Trend", TrendPill(i.Trend), i.ChangePct is null ? null : Change(i.ChangePct) + " vs. earlier sales");
        Tile(sb, "Best price", i.BestPrice is null ? "<span class=\"muted\">No sellers</span>" : R(i.BestPrice), N(i.Listings) + (i.Listings == 1 ? " listing" : " listings"));
        Tile(sb, "Original price", R(i.OriginalPrice));
        Tile(sb, "Copies", N(i.Copies), i.TotalQuantity is { } tq ? $"{N(i.RemainingQuantity ?? 0)} of {N(tq)} left in stock" : null);
        Tile(sb, "Owners", N(i.Owners), i.HoardedCopies > 0 ? N(i.HoardedCopies) + " copies hoarded" : null);
        Tile(sb, "Sales", N(i.Sales30d) + " <small>30d</small>", $"{N(i.Sales7d)} in 7d · {N(i.SalesTotal)} all time");
        Tile(sb, "Last sale", i.LastSaleAt is { } ls ? Ago(ls) : "—");
        Tile(sb, "Trades (30d)", N(i.Trades30d));
        Tile(sb, "Favorites", N(i.Favorites));
        sb.Append("</section>");

        sb.Append("<section class=\"card\"><h2>Price history</h2>");
        var avg = daily.Where(d => d.AvgPrice is not null).Select(d => (d.Day, (long)d.AvgPrice!)).ToList();
        var raps = daily.Where(d => d.Rap is not null).Select(d => (d.Day, (long)d.Rap!)).ToList();
        var vals = daily.Where(d => d.Value is not null).Select(d => (d.Day, (long)d.Value!)).ToList();
        if (avg.Count + raps.Count + vals.Count < 2) Empty(sb, "Not enough history yet. The chart fills in as the item sells and as Ryzon Value records daily RAP and value.");
        else sb.Append(Chart.Lines([("Avg. sale price", "c1", avg), ("RAP", "c2", raps), ("Value", "c3", vals)]));
        sb.Append("</section><section class=\"card\"><h2>Daily sales</h2>");
        var volume = daily.Where(d => d.Sales > 0).Select(d => (d.Day, (long)d.Sales)).ToList();
        if (volume.Count == 0) Empty(sb, "This item has no recorded resales.");
        else sb.Append(Chart.Bars(volume, "sales"));
        sb.Append("</section>");

        sb.Append("<div class=\"grid2\"><section class=\"card\"><h2>Recent sales</h2>");
        if (sales.Count == 0) Empty(sb, "No resales yet.");
        else
        {
            sb.Append("<div class=\"scroll short\"><table><thead><tr><th class=\"n\">Price</th><th class=\"n\">When</th></tr></thead><tbody>");
            foreach (var x in sales) sb.Append("<tr><td class=\"n\">").Append(R(x.Price)).Append("</td><td class=\"n\" title=\"").Append(x.At.ToString("u", Inv)).Append("\">").Append(Ago(x.At)).Append("</td></tr>");
            sb.Append("</tbody></table></div>");
        }
        sb.Append("</section><section class=\"card\"><h2>Owners</h2>");
        if (holders.Length == 0) Empty(sb, "Nobody owns a copy yet.");
        else
        {
            var hidden = 0;
            sb.Append("<div class=\"scroll short\"><table><thead><tr><th>Player</th><th class=\"n\">Copies</th></tr></thead><tbody>");
            foreach (var h in holders)
            {
                if (s.Players.GetValueOrDefault(h.UserId) is not { Public: true } pl) { hidden += h.Copies; continue; }
                sb.Append("<tr><td>").Append(PlayerCell(pl)).Append(h.Copies >= ValueModel.HoardCopies ? " <span class=\"badge\">Hoarder</span>" : "").Append("</td><td class=\"n\">").Append(N(h.Copies)).Append("</td></tr>");
            }
            if (hidden > 0) sb.Append("<tr><td class=\"muted\">Private inventories</td><td class=\"n\">").Append(N(hidden)).Append("</td></tr>");
            sb.Append("</tbody></table></div>");
        }
        sb.Append("</section></div>");

        // Every copy by serial (Rolimons' "all copies"): owner when their inventory is public, and its listing price.
        var serials = await ItemCopiesAsync(id);
        sb.Append("<section class=\"card\"><h2>All copies <a class=\"more\" href=\"").Append(B).Append("/compare?ids=").Append(id).Append("\">Compare with other items</a></h2>");
        if (serials.Count == 0) Empty(sb, "No copies exist yet.");
        else
        {
            sb.Append("<div class=\"scroll short\"><table><thead><tr><th class=\"n\">Serial</th><th>Owner</th><th class=\"n\">Listed at</th></tr></thead><tbody>");
            foreach (var c in serials)
            {
                var owner = s.Players.GetValueOrDefault(c.UserId) is { Public: true } pl ? PlayerCell(pl)
                    : c.UserId == TermedCopies.HolderId ? "<span class=\"muted\">Termed</span>" : "<span class=\"muted\">Private inventory</span>";
                sb.Append("<tr><td class=\"n\">").Append(c.SerialNumber is { } sn ? "#" + N(sn) : "—").Append("</td><td>").Append(owner).Append("</td><td class=\"n\">").Append(c.ResalePrice is null ? "—" : R(c.ResalePrice)).Append("</td></tr>");
            }
            sb.Append("</tbody></table></div>");
            if (serials.Count >= CopyLimit) sb.Append("<p class=\"muted\">Showing the first ").Append(N(CopyLimit)).Append(" serials.</p>");
        }
        sb.Append("</section>");
        return Page(i.Name, "items", sb.ToString(), s);
    }

    [HttpGet(P + "/players")]
    public async Task<IActionResult> Players([FromQuery] string? q, [FromQuery] int page = 1)
    {
        if (ValueStore.Current is not { } s) return Warming();
        q = q?.Trim();
        IEnumerable<ValuePlayer> rows = s.Leaderboard;
        if (!string.IsNullOrEmpty(q))
        {
            if (s.Players.Values.FirstOrDefault(p => p.Name.Equals(q, StringComparison.OrdinalIgnoreCase)) is { } exact) return Redirect($"{B}/player/{exact.UserId}");
            rows = rows.Where(p => p.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || p.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase));
            if (!rows.Any() && q.Length <= 50)
            {
                var id = await db.Users.AsNoTracking().Where(u => u.Username == q).Select(u => (long?)u.Id).FirstOrDefaultAsync();
                if (id is not null) return Redirect($"{B}/player/{id}");
            }
        }
        var list = rows.ToList();
        var pages = Math.Max(1, (list.Count + PageSize - 1) / PageSize);
        page = Math.Clamp(page, 1, pages);
        var sb = new StringBuilder("<h1>Players</h1><form class=\"filters\" method=\"get\"><input name=\"q\" value=\"").Append(H(q)).Append("\" placeholder=\"Username\" aria-label=\"Username\"><button>Find player</button></form>");
        if (list.Count == 0) Empty(sb, string.IsNullOrEmpty(q) ? "No public inventory holds a valued limited yet." : "No player by that name owns limiteds (or their inventory is private).");
        else
        {
            sb.Append("<div class=\"scroll\"><table><thead><tr><th class=\"n\">Rank</th><th>Player</th><th class=\"n\">Value</th><th class=\"n\">RAP</th><th class=\"n\">Limiteds</th></tr></thead><tbody>");
            foreach (var p in list.Skip((page - 1) * PageSize).Take(PageSize))
                sb.Append("<tr><td class=\"n\">#").Append(N(p.Rank ?? 0)).Append("</td><td>").Append(PlayerCell(p)).Append("</td><td class=\"n\">").Append(R(p.Value)).Append("</td><td class=\"n\">").Append(R(p.Rap)).Append("</td><td class=\"n\">").Append(N(p.Copies)).Append("</td></tr>");
            sb.Append("</tbody></table></div>");
            Pager(sb, page, pages);
        }
        sb.Append("<p class=\"muted\">Only inventories everyone can see are ranked.</p>");
        return Page("Players", "players", sb.ToString(), s);
    }

    [HttpGet(P + "/player/{id:long}")]
    public async Task<IActionResult> Player(long id)
    {
        if (ValueStore.Current is not { } s) return Warming();
        var p = s.Players.GetValueOrDefault(id);
        var user = p is null ? await db.Users.AsNoTracking().Where(u => u.Id == id).Select(u => new { u.Username, u.DisplayName }).FirstOrDefaultAsync() : null;
        if (p is null && user is null) return Page("Player not found", "players", "<h1>Player not found</h1><p><a href=\"" + B + "/players\">Back to players</a></p>", s, 404);
        var name = p?.Name ?? user!.Username;
        var display = p?.DisplayName ?? user!.DisplayName;
        var sb = new StringBuilder("<section class=\"item-head\"><img class=\"thumb big round\" src=\"").Append(B).Append("/img/user/").Append(id).Append("\" alt=\"\"><div><h1>").Append(H(display)).Append("</h1><p class=\"muted\">@").Append(H(name))
            .Append("</p><p><a class=\"btn\" href=\"").Append(Main).Append("/users/").Append(id).Append("/profile\">Profile on Ryzon</a></p></div></section>");
        if (p is null) Empty(sb, "This player doesn't own any limiteds.");
        else if (!p.Public) Empty(sb, "This player's inventory is private.");
        else
        {
            sb.Append("<section class=\"tiles\">");
            Tile(sb, "Value", R(p.Value));
            Tile(sb, "RAP", R(p.Rap));
            Tile(sb, "Rank", p.Rank is { } r ? "#" + N(r) : "—", "of " + N(s.Leaderboard.Count) + " ranked");
            Tile(sb, "Limiteds", N(p.Copies), N(p.UniqueItems) + " unique");
            sb.Append("</section>");
            var history = await PlayerHistoryAsync(id);
            if (history.Count >= 2) sb.Append("<section class=\"card\"><h2>Inventory value history</h2>")
                .Append(Chart.Lines([("Value", "c3", history.Select(h => (h.Day, h.Value)).ToList()), ("RAP", "c2", history.Select(h => (h.Day, h.Rap)).ToList())])).Append("</section>");
            sb.Append("<section class=\"card\"><h2>Inventory</h2>");
            var copies = (await CopiesAsync(id)).Where(c => s.ById.ContainsKey(c.CatalogItemId)).OrderByDescending(c => s.ById[c.CatalogItemId].Worth).ThenBy(c => c.SerialNumber).ToList();
            if (copies.Count == 0) Empty(sb, "No limiteds right now.");
            else
            {
                sb.Append("<div class=\"scroll\"><table><thead><tr><th>Item</th><th class=\"n\">Serial</th><th class=\"n\">Value</th><th class=\"n\">RAP</th><th>Demand</th><th class=\"n\">Listed at</th></tr></thead><tbody>");
                foreach (var c in copies)
                {
                    var i = s.ById[c.CatalogItemId];
                    sb.Append("<tr><td>").Append(ItemCell(i)).Append("</td><td class=\"n\">").Append(c.SerialNumber is { } sn ? "#" + N(sn) : "—").Append("</td><td class=\"n\">").Append(ValueText(i))
                      .Append("</td><td class=\"n\">").Append(Rap(i)).Append("</td><td>").Append(DemandPill(i.Demand)).Append("</td><td class=\"n\">").Append(c.ResalePrice is null ? "—" : R(c.ResalePrice)).Append("</td></tr>");
                }
                sb.Append("</tbody></table></div>");
            }
            sb.Append("</section>");
        }
        return Page(display, "players", sb.ToString(), s);
    }

    [HttpGet(P + "/trade")]
    public IActionResult Trade()
    {
        if (ValueStore.Current is not { } s) return Warming();
        var sb = new StringBuilder();
        sb.Append("<h1>Trade calculator</h1><p class=\"muted\">Add the items and Robux on each side. Items count at their value (RAP when there's no value yet). Robux counts at ")
          .Append((int)Math.Round((1 - Rbx.Api.Controllers.TradesController.RobuxFee) * 100)).Append("%, what the other side receives after Ryzon's trade fee.</p>")
          .Append("<div class=\"calc\" data-calc data-api=\"").Append(B).Append("/api/items\" data-base=\"").Append(B).Append("\" data-fee=\"").Append(Rbx.Api.Controllers.TradesController.RobuxFee.ToString(Inv)).Append("\" data-max=\"").Append(Rbx.Api.Controllers.TradesController.MaxItemsPerSide).Append("\" data-robux-pct=\"").Append(Rbx.Api.Controllers.TradesController.MaxRobuxPercent.ToString(Inv)).Append("\">");
        foreach (var (side, title) in new[] { ("give", "You give"), ("get", "You get") })
            sb.Append("<section class=\"card side\" data-side=\"").Append(side).Append("\"><h2>").Append(title).Append("</h2>")
              .Append("<div class=\"pick\"><input type=\"search\" placeholder=\"Add an item\" aria-label=\"Add an item to ").Append(title.ToLowerInvariant()).Append("\" autocomplete=\"off\"><ul class=\"suggest\" role=\"listbox\" hidden></ul></div>")
              .Append("<ul class=\"chosen\"></ul><label class=\"robux\">Robux <input type=\"number\" min=\"0\" step=\"1\" value=\"0\" inputmode=\"numeric\"></label>")
              .Append("<dl class=\"sum\"><dt>Value</dt><dd data-v>0</dd><dt>RAP</dt><dd data-r>0</dd></dl></section>");
        sb.Append("<section class=\"card verdict\" aria-live=\"polite\"><h2>Result</h2><p data-verdict class=\"muted\">Add items to compare.</p></section></div>")
          .Append("<noscript><p class=\"note\">The calculator needs JavaScript.</p></noscript>");
        return Page("Trade calculator", "trade", sb.ToString(), s);
    }

    [HttpGet(P + "/deals")]
    public IActionResult Deals([FromQuery] int minPct = 5)
    {
        if (ValueStore.Current is not { } s) return Warming();
        minPct = Math.Clamp(minPct, 1, 95);
        var deals = DealsOf(s, minPct).ToList();
        var sb = new StringBuilder("<h1>Deals</h1><p class=\"muted\">Limiteds whose cheapest listing is below their value. Listings as of ").Append(Ago(s.BuiltAt)).Append("; buy on Ryzon, where the live price is checked.</p>")
            .Append("<form class=\"filters\" method=\"get\" data-auto>").Append(Select("minPct", null, new[] { 5, 10, 20, 30, 50 }.Select(v => (v.ToString(Inv), $"At least {v}% off")), minPct.ToString(Inv))).Append("<button>Apply</button></form>");
        if (deals.Count == 0) Empty(sb, "No listing is priced that far below its item's value right now.");
        else
        {
            sb.Append("<div class=\"scroll\"><table><thead><tr><th>Item</th><th class=\"n\">Deal</th><th class=\"n\">Best price</th><th class=\"n\">Value</th><th class=\"n\">RAP</th><th>Demand</th><th></th></tr></thead><tbody>");
            foreach (var (i, pct) in deals.Take(200))
                sb.Append("<tr><td>").Append(ItemCell(i)).Append("</td><td class=\"n good\">").Append(pct).Append("% off</td><td class=\"n\">").Append(R(i.BestPrice)).Append("</td><td class=\"n\">").Append(ValueText(i))
                  .Append("</td><td class=\"n\">").Append(Rap(i)).Append("</td><td>").Append(DemandPill(i.Demand)).Append("</td><td><a class=\"btn small\" href=\"").Append(Main).Append("/catalog/").Append(i.ItemId).Append("\">Buy</a></td></tr>");
            sb.Append("</tbody></table></div>");
        }
        return Page("Deals", "deals", sb.ToString(), s);
    }

    [HttpGet(P + "/about")]
    public IActionResult About()
    {
        var s = ValueStore.Current;
        var sb = new StringBuilder("<h1>How values work</h1><div class=\"card prose\">");
        sb.Append($"""
            <p>Every number on Ryzon Value comes from Ryzon's own marketplace: resales, listings, copies in inventories and completed trades. Nothing is estimated from outside data. The numbers are recomputed every few minutes. When there isn't enough data, the site shows <strong>—</strong> instead of a guess.</p>
            <h2>Value</h2><p>The median price of the item's newest {ValueModel.SaleWindow} resales in the last {ValueModel.WindowDays} days, when there are at least {ValueModel.MinSales}. A median ignores a few unusually high or low sales. Only the newest sale between any two accounts counts (either direction), so a copy passed back and forth between two accounts counts as one sale. With fewer sales, the value is the item's RAP (labelled "From RAP") if it has ever resold. Ryzon staff can set a value by hand; those are labelled "Set by staff".</p>
            <h2>RAP</h2><p>Recent average price, kept by Ryzon itself: each resale moves it 10% of the way toward the sale price.</p>
            <h2>Demand</h2><p>From the number of resales in the last 30 days compared with the number of copies: <em>Amazing</em> (a quarter of the copies or more sold, and at least 10 sales), <em>High</em> (a tenth or more, or 10+ sales), <em>Normal</em> (3% or more, or 4+ sales), <em>Low</em> (any sales), <em>Terrible</em> (no sales in 30 days). If half the copies or more are listed for sale, demand drops one step. Items that have never resold have no demand rating.</p>
            <h2>Trend</h2><p>The median sale price of the last 14 days against the 14–60 days before (at least 2 sales in each): <em>Raising</em> above +10%, <em>Lowering</em> below −10%, otherwise <em>Stable</em>. If the last 30 days' prices are scattered more than 35% around their median, the trend is <em>Unstable</em>.</p>
            <h2>Other numbers</h2><ul><li><strong>Best price</strong>: the cheapest copy listed for resale right now.</li><li><strong>Copies</strong>: copies in inventories. <strong>Owners</strong>: accounts holding at least one.</li><li><strong>Hoarded</strong>: copies held by accounts with {ValueModel.HoardCopies} or more.</li><li><strong>Player value</strong>: the sum of the player's copies at their value (RAP when there is none). Private inventories are not ranked or shown.</li><li><strong>Projected</strong>: staff have flagged the RAP as pushed up by unusual sales.</li><li><strong>Deals</strong>: listings priced below the item's value.</li></ul>
            <h2>API</h2><p>The same data is available as JSON: <code>{B}/api/items</code>, <code>{B}/api/item/&lt;id&gt;</code>, <code>{B}/api/player/&lt;id&gt;</code>, <code>{B}/api/players</code>, <code>{B}/api/deals</code>, <code>{B}/api/market</code>. Responses are cached for a minute.</p>
            """);
        sb.Append("</div>");
        return s is null ? Warming() : Page("How values work", "about", sb.ToString(), s);
    }

    // ---------- JSON API ----------

    [HttpGet(P + "/api/items")]
    public IActionResult ApiItems()
    {
        if (ValueStore.Current is not { } s) return WarmingJson();
        return Json(s, new
        {
            updated = s.BuiltAt,
            fields = new[] { "name", "assetTypeId", "limited", "rap", "value", "valueSource", "demand", "trend", "changePct", "bestPrice", "listings", "copies", "owners", "sales30d" },
            items = s.Items.ToDictionary(i => i.ItemId.ToString(Inv), i => new object?[] { i.Name, i.AssetTypeId, i.Limited, i.Rap, i.Value, SourceKey(i.ValueSource), i.Demand, i.Trend, i.ChangePct, i.BestPrice, i.Listings, i.Copies, i.Owners, i.Sales30d }),
        });
    }

    [HttpGet(P + "/api/item/{id:long}")]
    public async Task<IActionResult> ApiItem(long id)
    {
        if (ValueStore.Current is not { } s) return WarmingJson();
        if (!s.ById.TryGetValue(id, out var i)) return NotFound(new { errors = new[] { new { code = 1, message = "Not a Ryzon limited." } } });
        var (daily, sales) = await ItemDataAsync(id);
        var owners = (s.Holders.GetValueOrDefault(id) ?? []).Where(h => s.Players.GetValueOrDefault(h.UserId)?.Public == true).Take(100)
            .Select(h => new { userId = h.UserId, name = s.Players[h.UserId].Name, copies = h.Copies });
        return Json(s, new
        {
            updated = s.BuiltAt,
            item = ItemJson(i),
            history = daily.Select(d => new { day = d.Day.ToString("yyyy-MM-dd", Inv), d.Rap, d.Value, d.BestPrice, d.Sales, d.AvgPrice }),
            recentSales = sales.Select(x => new { price = x.Price, at = x.At }),
            owners,
        });
    }

    [HttpGet(P + "/api/players")]
    public IActionResult ApiPlayers()
    {
        if (ValueStore.Current is not { } s) return WarmingJson();
        return Json(s, new { updated = s.BuiltAt, players = s.Leaderboard.Take(1000).Select(p => new { rank = p.Rank, userId = p.UserId, name = p.Name, displayName = p.DisplayName, value = p.Value, rap = p.Rap, copies = p.Copies, uniqueItems = p.UniqueItems }) });
    }

    [HttpGet(P + "/api/player/{id:long}")]
    public async Task<IActionResult> ApiPlayer(long id)
    {
        if (ValueStore.Current is not { } s) return WarmingJson();
        if (s.Players.GetValueOrDefault(id) is not { } p) return NotFound(new { errors = new[] { new { code = 1, message = "This player owns no limiteds." } } });
        if (!p.Public) return Json(s, new { updated = s.BuiltAt, userId = id, name = p.Name, isPrivate = true });
        var copies = (await CopiesAsync(id)).Where(c => s.ById.ContainsKey(c.CatalogItemId));
        var history = await PlayerHistoryAsync(id);
        return Json(s, new
        {
            updated = s.BuiltAt, userId = id, name = p.Name, displayName = p.DisplayName, isPrivate = false, rank = p.Rank, value = p.Value, rap = p.Rap, copies = p.Copies, uniqueItems = p.UniqueItems,
            inventory = copies.Select(c => new { itemId = c.CatalogItemId, serial = c.SerialNumber, listedPrice = c.ResalePrice, value = s.ById[c.CatalogItemId].Value, rap = s.ById[c.CatalogItemId].Rap }),
            history = history.Select(h => new { day = h.Day.ToString("yyyy-MM-dd", Inv), value = h.Value, rap = h.Rap }),
        });
    }

    [HttpGet(P + "/api/deals")]
    public IActionResult ApiDeals()
    {
        if (ValueStore.Current is not { } s) return WarmingJson();
        return Json(s, new { updated = s.BuiltAt, deals = DealsOf(s, 1).Take(500).Select(d => new { itemId = d.Item.ItemId, name = d.Item.Name, bestPrice = d.Item.BestPrice, value = d.Item.Value, rap = d.Item.Rap, pctOff = d.Pct }) });
    }

    [HttpGet(P + "/api/market")]
    public IActionResult ApiMarket()
    {
        if (ValueStore.Current is not { } s) return WarmingJson();
        return Json(s, new
        {
            updated = s.BuiltAt, market = s.Market,
            movers = s.Items.Where(i => i.ChangePct is not null).OrderByDescending(i => Math.Abs(i.ChangePct!.Value)).Take(20).Select(ItemJson),
            recentSales = s.RecentSales.Select(x => new { itemId = x.ItemId, price = x.Price, at = x.At }),
        });
    }

    // ---------- images and static files ----------

    static readonly ConcurrentDictionary<string, (DateTime Until, string? Url)> Images = new();

    // Item pictures and headshots come from the site's renderer; this answers with a redirect to the rendered file on the
    // main site (same origin locally), remembered for 10 minutes. Only Value's own items and holders are rendered.
    [HttpGet(P + "/img/{kind:regex(^(item|user)$)}/{id:long}")]
    public async Task<IActionResult> Image(string kind, long id)
    {
        var s = ValueStore.Current;
        if (s is null || (kind == "item" ? !s.ById.ContainsKey(id) : !s.Players.ContainsKey(id))) return Missing();
        var key = kind + id;
        if (!Images.TryGetValue(key, out var hit) || hit.Until < DateTime.UtcNow)
        {
            string? url;
            if (kind == "item") url = await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id) is { } ci ? await render.Item2dUrl(ci, 150) : null;
            else url = await render.Avatar2dUrl(db, id, "AvatarHeadshot", 150);
            if (Images.Count > 20_000) Images.Clear();
            Images[key] = hit = (DateTime.UtcNow.AddMinutes(url is null ? 1 : 10), url);
        }
        if (hit.Url is null || !PlatformController.IsImagePath(hit.Url)) return Missing();
        Response.Headers.CacheControl = "public, max-age=600";
        return Redirect(Main + hit.Url);
    }

    static readonly string AppDir = Path.Combine(AppContext.BaseDirectory, "Site", "value-app");
    static readonly string BrandDir = Path.Combine(AppContext.BaseDirectory, "Site", "brand");
    static readonly Dictionary<string, (string Dir, string Type)> Statics = new()
    {
        ["value.css"] = (AppDir, "text/css; charset=utf-8"), ["value.js"] = (AppDir, "text/javascript; charset=utf-8"),
        ["mark.png"] = (BrandDir, "image/png"), ["favicon.png"] = (BrandDir, "image/png"),
        ["BuilderSans-Regular.woff2"] = (Path.Combine(BrandDir, "fonts"), "font/woff2"), ["BuilderSans-SemiBold.woff2"] = (Path.Combine(BrandDir, "fonts"), "font/woff2"),
        ["BuilderSans-Bold.woff2"] = (Path.Combine(BrandDir, "fonts"), "font/woff2"),
    };

    // Changes whenever a file above changes, so ?v= URLs can be cached for good.
    static readonly string Version = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("|", Statics.Select(f =>
        System.IO.File.Exists(Path.Combine(f.Value.Dir, f.Key)) ? f.Key + new FileInfo(Path.Combine(f.Value.Dir, f.Key)).LastWriteTimeUtc.Ticks : f.Key)))))[..12].ToLowerInvariant();

    [HttpGet(P + "/static/{name}")]
    public IActionResult Static(string name)
    {
        if (!Statics.TryGetValue(name, out var f)) return Missing();
        var path = Path.Combine(f.Dir, name);
        if (!System.IO.File.Exists(path)) return Missing();
        Response.Headers.CacheControl = Request.Query["v"] == Version ? "public, max-age=31536000, immutable" : "no-cache";
        Response.Headers.XContentTypeOptions = "nosniff";
        var info = new FileInfo(path);
        return PhysicalFile(path, f.Type, info.LastWriteTimeUtc, new Microsoft.Net.Http.Headers.EntityTagHeaderValue("\"" + info.LastWriteTimeUtc.Ticks.ToString("x") + "-" + info.Length.ToString("x") + "\""));
    }

    // A bare 404 for pictures and files, not the site's HTML error page (UseStatusCodePagesWithReExecute).
    IActionResult Missing() { Response.Headers.CacheControl = "public, max-age=60"; return new ContentResult { Content = "", ContentType = "text/plain", StatusCode = 404 }; }

    // ---------- data ----------

    internal sealed class DailyRow { public DateTime Day { get; set; } public long? Rap { get; set; } public long? Value { get; set; } public long? BestPrice { get; set; } public int Sales { get; set; } public long? AvgPrice { get; set; } }
    internal sealed class SaleRow { public long Price { get; set; } public DateTime At { get; set; } }
    internal sealed class CopyRow { public long CatalogItemId { get; set; } public int? SerialNumber { get; set; } public long? ResalePrice { get; set; } }

    static readonly ConcurrentDictionary<string, (DateTime Until, object Data)> Cache = new();

    static async Task<T> Cached<T>(string key, Func<Task<T>> load) where T : class
    {
        if (Cache.TryGetValue(key, out var hit) && hit.Until > DateTime.UtcNow) return (T)hit.Data;
        var data = await load();
        if (Cache.Count > 5_000) Cache.Clear();
        Cache[key] = (DateTime.UtcNow.AddSeconds(60), data);
        return data;
    }

    internal sealed record ItemData(List<DailyRow> Daily, List<SaleRow> Sales);

    Task<ItemData> ItemDataAsync(long id) => Cached("item" + id, async () =>
    {
        var daily = await db.Database.SqlQuery<DailyRow>($"""
            SELECT "Day", "Rap", "Value", "BestPrice", "Sales", "AvgPrice" FROM value_item_daily WHERE "ItemId" = {id} ORDER BY "Day" DESC LIMIT 365
            """).ToListAsync();
        daily.Reverse();
        var sales = await db.Database.SqlQuery<SaleRow>($"""
            SELECT "Price", "CreatedAt" AS "At" FROM resale_sales WHERE "CatalogItemId" = {id} ORDER BY "CreatedAt" DESC LIMIT 50
            """).ToListAsync();
        return new ItemData(daily, sales);
    });

    internal sealed class SerialRow { public long UserId { get; set; } public int? SerialNumber { get; set; } public long? ResalePrice { get; set; } }
    internal sealed class PlayerDayRow { public DateTime Day { get; set; } public long Value { get; set; } public long Rap { get; set; } }
    const int CopyLimit = 1000;

    Task<List<SerialRow>> ItemCopiesAsync(long id) => Cached("serials" + id, () => db.Database.SqlQuery<SerialRow>($"""
        SELECT "UserId", "SerialNumber", "ResalePrice" FROM user_assets WHERE "CatalogItemId" = {id} AND "Collectible" ORDER BY "SerialNumber" NULLS LAST, "Id" LIMIT {CopyLimit}
        """).ToListAsync());

    Task<List<PlayerDayRow>> PlayerHistoryAsync(long userId) => Cached("phist" + userId, async () =>
    {
        var rows = await db.Database.SqlQuery<PlayerDayRow>($"""
            SELECT "Day", "Value", "Rap" FROM value_player_daily WHERE "UserId" = {userId} ORDER BY "Day" DESC LIMIT 365
            """).ToListAsync();
        rows.Reverse();
        return rows;
    });

    Task<List<CopyRow>> CopiesAsync(long userId) => Cached("copies" + userId, () => db.Database.SqlQuery<CopyRow>($"""
        SELECT "CatalogItemId", "SerialNumber", "ResalePrice" FROM user_assets WHERE "UserId" = {userId} AND "Collectible"
        """).ToListAsync());

    static IEnumerable<(ValueItem Item, int Pct)> DealsOf(ValueSnapshot s, int minPct) => s.Items
        .Where(i => i.Value is > 0 && i.BestPrice is not null && i.BestPrice < i.Value)
        .Select(i => (Item: i, Pct: (int)Math.Floor((i.Value!.Value - i.BestPrice!.Value) * 100.0 / i.Value.Value)))
        .Where(d => d.Pct >= minPct).OrderByDescending(d => d.Pct).ThenByDescending(d => d.Item.Value);

    static object ItemJson(ValueItem i) => new
    {
        id = i.ItemId, name = i.Name, assetTypeId = i.AssetTypeId, limited = i.Limited == 2 ? "LimitedU" : "Limited", rap = i.Rap, value = i.Value, valueSource = SourceKey(i.ValueSource),
        demand = i.Demand is { } d ? ValueModel.DemandNames[d] : null, trend = i.Trend is { } t ? ValueModel.TrendNames[t] : null, changePct = i.ChangePct,
        bestPrice = i.BestPrice, listings = i.Listings, copies = i.Copies, owners = i.Owners, hoardedCopies = i.HoardedCopies,
        totalQuantity = i.TotalQuantity, remainingQuantity = i.RemainingQuantity, originalPrice = i.OriginalPrice,
        sales7d = i.Sales7d, sales30d = i.Sales30d, salesTotal = i.SalesTotal, lastSaleAt = i.LastSaleAt, trades30d = i.Trades30d, favorites = i.Favorites, projected = i.Projected, note = i.Note,
    };

    static string? SourceKey(short s) => s switch { ValueModel.SourceSales => "sales", ValueModel.SourceRap => "rap", ValueModel.SourceStaff => "staff", _ => null };
    static string? SourceLabel(short s) => s switch { ValueModel.SourceSales => "Median of recent sales", ValueModel.SourceRap => "From RAP (few recent sales)", ValueModel.SourceStaff => "Set by staff", _ => "Not enough sales yet" };

    static readonly Dictionary<string, Func<ValueItem, double?>> Sorts = new()
    {
        ["name"] = _ => null, ["value"] = i => i.Value ?? (i.Rap > 0 ? i.Rap : null), ["rap"] = i => i.Rap, ["demand"] = i => i.Demand, ["trend"] = i => i.Trend,
        ["best"] = i => i.BestPrice, ["copies"] = i => i.Copies, ["owners"] = i => i.Owners, ["sales"] = i => i.Sales30d,
        ["change"] = i => i.ChangePct is { } c ? Math.Abs(c) : null, ["trades"] = i => i.Trades30d, ["new"] = i => i.CreatedAt.Ticks,
    };

    static IEnumerable<ValueItem> Sort(IEnumerable<ValueItem> rows, string sort, bool asc)
    {
        if (sort == "name") return asc ? rows.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase) : rows.OrderByDescending(i => i.Name, StringComparer.OrdinalIgnoreCase);
        var key = Sorts[sort];
        var known = rows.OrderBy(i => key(i) is null); // items without the number always go last
        return (asc ? known.ThenBy(key) : known.ThenByDescending(key)).ThenBy(i => i.ItemId);
    }

    static IEnumerable<ValueItem> TierFilter(IEnumerable<ValueItem> rows, string? pick, Func<ValueItem, short?> tier) =>
        pick == "none" ? rows.Where(i => tier(i) is null)
        : short.TryParse(pick, NumberStyles.None, Inv, out var t) ? rows.Where(i => tier(i) == t)
        : rows;

    // ---------- HTML ----------

    IActionResult Page(string title, string nav, string body, ValueSnapshot? s, int status = 200)
    {
        var v = Version;
        var sb = new StringBuilder(body.Length + 4096);
        sb.Append("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">")
          .Append("<title>").Append(H(title)).Append(" · Ryzon Value</title><meta name=\"description\" content=\"Values, RAP, demand and trends for Ryzon limiteds.\">")
          .Append("<link rel=\"icon\" href=\"").Append(B).Append("/static/favicon.png?v=").Append(v).Append("\">")
          .Append("<link rel=\"preload\" as=\"font\" type=\"font/woff2\" crossorigin href=\"").Append(B).Append("/static/BuilderSans-Regular.woff2?v=").Append(v).Append("\">")
          .Append("<link rel=\"stylesheet\" href=\"").Append(B).Append("/static/value.css?v=").Append(v).Append("\">")
          .Append("<script>try{var t=localStorage.getItem('rzv-theme');if(t)document.documentElement.dataset.theme=t}catch(e){}</script>")
          .Append("<script src=\"").Append(B).Append("/static/value.js?v=").Append(v).Append("\" defer></script></head><body data-base=\"").Append(B).Append("\">")
          .Append("<header class=\"top\"><a class=\"brand\" href=\"").Append(B).Append("/\"><img src=\"").Append(B).Append("/static/mark.png?v=").Append(v).Append("\" alt=\"\" width=\"28\" height=\"28\"><span>Ryzon <b>Value</b></span></a><nav>");
        foreach (var (key, href, label) in new[] { ("home", "/", "Market"), ("items", "/items", "Items"), ("changes", "/changes", "Changes"), ("compare", "/compare", "Compare"), ("deals", "/deals", "Deals"), ("trade", "/trade", "Trade calculator"), ("players", "/players", "Players"), ("about", "/about", "How it works") })
            sb.Append("<a href=\"").Append(B).Append(href).Append('"').Append(key == nav ? " aria-current=\"page\"" : "").Append('>').Append(label).Append("</a>");
        sb.Append("</nav><button class=\"theme\" type=\"button\" data-theme-toggle aria-label=\"Switch light or dark\" title=\"Light / dark\"></button></header><main>")
          .Append(body).Append("</main><footer><span>Ryzon Value: computed from Ryzon marketplace data").Append(s is null ? "" : ", updated " + Ago(s.BuiltAt)).Append(".</span> <a href=\"").Append(Main == "" ? "/" : Main).Append("\">Back to Ryzon</a></footer></body></html>");
        Response.Headers.CacheControl = status == 200 ? "public, max-age=30" : "no-cache";
        return new ContentResult { Content = sb.ToString(), ContentType = "text/html; charset=utf-8", StatusCode = status };
    }

    IActionResult Warming()
    {
        Response.Headers.RetryAfter = "30";
        var r = Page("Starting up", "", "<h1>Crunching the numbers</h1><p>Ryzon Value is computing the market for the first time. Refresh in a minute.</p>", null, 503);
        Response.Headers.CacheControl = "no-store";
        return r;
    }

    IActionResult WarmingJson()
    {
        Response.Headers.RetryAfter = "30";
        Response.Headers.CacheControl = "no-store";
        return StatusCode(503, new { errors = new[] { new { code = 2, message = "Ryzon Value is still computing; try again shortly." } } });
    }

    IActionResult Json(ValueSnapshot s, object body)
    {
        Response.Headers.CacheControl = "public, max-age=60";
        Response.Headers.LastModified = s.BuiltAt.ToString("R", Inv);
        Response.Headers.AccessControlAllowOrigin = "*";
        return Ok(body);
    }

    string Query(params (string Key, string? Value)[] set)
    {
        var q = Request.Query.Where(kv => !set.Any(x => x.Key == kv.Key)).Select(kv => (kv.Key, (string?)kv.Value.ToString()))
            .Concat(set).Where(kv => !string.IsNullOrEmpty(kv.Item2));
        return "?" + string.Join("&", q.Select(kv => Uri.EscapeDataString(kv.Item1) + "=" + Uri.EscapeDataString(kv.Item2!)));
    }

    void Pager(StringBuilder sb, int page, int pages)
    {
        if (pages <= 1) return;
        sb.Append("<nav class=\"pager\" aria-label=\"Pages\">");
        if (page > 1) sb.Append("<a class=\"btn ghost\" href=\"").Append(H(Query(("page", (page - 1).ToString(Inv))))).Append("\">Previous</a>");
        sb.Append("<span>Page ").Append(page).Append(" of ").Append(pages).Append("</span>");
        if (page < pages) sb.Append("<a class=\"btn ghost\" href=\"").Append(H(Query(("page", (page + 1).ToString(Inv))))).Append("\">Next</a>");
        sb.Append("</nav>");
    }

    static string Select(string name, string? any, IEnumerable<(string Value, string Label)> options, string? current)
    {
        var sb = new StringBuilder("<select name=\"").Append(name).Append("\" aria-label=\"").Append(H(any ?? name)).Append("\">");
        if (any is not null) sb.Append("<option value=\"\">").Append(H(any)).Append("</option>");
        foreach (var (v, l) in options) sb.Append("<option value=\"").Append(H(v)).Append('"').Append(v == current ? " selected" : "").Append('>').Append(H(l)).Append("</option>");
        return sb.Append("</select>").ToString();
    }

    void Cards(StringBuilder sb, string title, string more, IEnumerable<ValueItem> items, Func<ValueItem, string> stat, string empty)
    {
        sb.Append("<section class=\"card\"><h2>").Append(title).Append(" <a class=\"more\" href=\"").Append(more).Append("\">See all</a></h2>");
        var any = false;
        foreach (var i in items)
        {
            if (!any) sb.Append("<ul class=\"rows\">");
            any = true;
            sb.Append("<li>").Append(ItemCell(i)).Append("<span class=\"stat\">").Append(stat(i)).Append("</span></li>");
        }
        if (any) sb.Append("</ul>"); else Empty(sb, empty);
        sb.Append("</section>");
    }

    static void Tile(StringBuilder sb, string label, string value, string? sub = null) =>
        sb.Append("<div class=\"tile\"><span class=\"label\">").Append(label).Append("</span><span class=\"value\">").Append(value).Append("</span>")
          .Append(sub is null ? "" : "<span class=\"sub\">" + sub + "</span>").Append("</div>");

    static void Empty(StringBuilder sb, string text) => sb.Append("<p class=\"empty\">").Append(H(text)).Append("</p>");

    string ItemCell(ValueItem i) => $"<a class=\"it\" href=\"{B}/item/{i.ItemId}\"><img class=\"thumb\" loading=\"lazy\" src=\"{B}/img/item/{i.ItemId}\" alt=\"\" width=\"40\" height=\"40\"><span>{H(i.Name)}</span></a>";
    string PlayerCell(ValuePlayer p) => $"<a class=\"it\" href=\"{B}/player/{p.UserId}\"><img class=\"thumb round\" loading=\"lazy\" src=\"{B}/img/user/{p.UserId}\" alt=\"\" width=\"40\" height=\"40\"><span>{H(p.DisplayName)} <small class=\"muted\">@{H(p.Name)}</small></span></a>";

    static string ValueText(ValueItem i) => i.Value is null ? "—" : R(i.Value) + (i.ValueSource == ValueModel.SourceRap ? "<sup title=\"From RAP: fewer than 3 recent sales\">*</sup>" : "");
    static string Rap(ValueItem i) => i.Rap == 0 && i.SalesTotal == 0 ? "—" : R(i.Rap);
    static string DemandPill(short? d) => d is { } x ? $"<span class=\"pill d{x}\">{ValueModel.DemandNames[x]}</span>" : "<span class=\"muted\">—</span>";
    static string TrendPill(short? t) => t is { } x ? $"<span class=\"pill t{x}\">{new[] { "↘", "↕", "→", "↗" }[x]} {ValueModel.TrendNames[x]}</span>" : "<span class=\"muted\">—</span>";
    static string Change(int? c) => c is not { } x ? "—" : $"<span class=\"{(x > 0 ? "good" : x < 0 ? "bad" : "")}\">{(x > 0 ? "+" : "")}{x}%</span>";

    static string H(string? s) => WebUtility.HtmlEncode(s ?? "");
    static string N(long v) => v.ToString("N0", Inv);
    static string R(long? v) => v is { } x ? "<span class=\"rbx\">" + x.ToString("N0", Inv) + "</span>" : "—";

    static string Ago(DateTime at)
    {
        var d = DateTime.UtcNow - at;
        return d.TotalSeconds < 60 ? "just now" : d.TotalMinutes < 60 ? $"{(int)d.TotalMinutes}m ago" : d.TotalHours < 24 ? $"{(int)d.TotalHours}h ago"
            : d.TotalDays < 60 ? $"{(int)d.TotalDays}d ago" : at.ToString("MMM d, yyyy", Inv);
    }

    static string TypeName(int id) => id switch
    {
        2 => "T-Shirt", 8 => "Hat", 11 => "Shirt", 12 => "Pants", 17 => "Head", 18 => "Face", 19 => "Gear", 41 => "Hair", 42 => "Face accessory", 43 => "Neck", 44 => "Shoulder",
        45 => "Front", 46 => "Back", 47 => "Waist", 64 => "T-Shirt accessory", 65 => "Shirt accessory", 66 => "Pants accessory", 67 => "Jacket", 68 => "Sweater", 69 => "Shorts",
        70 => "Left shoe", 71 => "Right shoe", 72 => "Dress skirt", 76 => "Eyebrow", 77 => "Eyelash", 79 => "Dynamic head", 0 => "Bundle", _ => "Other",
    };
}

// Inline SVG charts drawn on the server: no chart library, no script.
static class Chart
{
    const int W = 760, Hgt = 240, L = 64, Rm = 12, T = 12, Bm = 28;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string Lines(IEnumerable<(string Name, string Css, List<(DateTime X, long Y)> Points)> series)
    {
        var all = series.Where(s => s.Points.Count > 0).ToList();
        var pts = all.SelectMany(s => s.Points).ToList();
        var (x0, x1) = (pts.Min(p => p.X), pts.Max(p => p.X));
        if (x1 == x0) x1 = x0.AddDays(1);
        var (y0, y1) = (0L, Math.Max(1, pts.Max(p => p.Y)));
        y1 = Nice(y1);
        var sb = Frame(y0, y1, x0, x1);
        foreach (var s in all)
        {
            var path = string.Join(" ", s.Points.Select(p => string.Create(Inv, $"{X(p.X, x0, x1):0.#},{Y(p.Y, y1):0.#}")));
            sb.Append("<polyline class=\"").Append(s.Css).Append("\" points=\"").Append(path).Append("\"/>");
            if (s.Points.Count <= 120)
                foreach (var p in s.Points)
                    sb.Append("<circle class=\"").Append(s.Css).Append("\" r=\"3\" cx=\"").Append(X(p.X, x0, x1).ToString("0.#", Inv)).Append("\" cy=\"").Append(Y(p.Y, y1).ToString("0.#", Inv))
                      .Append("\"><title>").Append(s.Name).Append(' ').Append(p.X.ToString("MMM d, yyyy", Inv)).Append(": ").Append(p.Y.ToString("N0", Inv)).Append("</title></circle>");
        }
        sb.Append("</svg><p class=\"legend\">");
        foreach (var s in all) sb.Append("<span class=\"").Append(s.Css).Append("\">").Append(s.Name).Append("</span>");
        return sb.Append("</p></div>").ToString();
    }

    public static string Bars(List<(DateTime X, long Y)> points, string unit)
    {
        var x1 = points.Max(p => p.X).AddDays(1);
        var x0 = new[] { points.Min(p => p.X), x1.AddDays(-14) }.Min(); // at least 2 weeks wide, else 1 day's bar fills the chart
        var y1 = Nice(Math.Max(1, points.Max(p => p.Y)));
        var sb = Frame(0, y1, x0, x1);
        var w = Math.Max(1.5, (W - L - Rm) / Math.Max(1, (x1 - x0).TotalDays) - 1);
        foreach (var p in points)
            sb.Append("<rect class=\"bar\" x=\"").Append(X(p.X, x0, x1).ToString("0.#", Inv)).Append("\" y=\"").Append(Y(p.Y, y1).ToString("0.#", Inv)).Append("\" width=\"").Append(w.ToString("0.#", Inv))
              .Append("\" height=\"").Append((Hgt - Bm - Y(p.Y, y1)).ToString("0.#", Inv)).Append("\"><title>").Append(p.X.ToString("MMM d, yyyy", Inv)).Append(": ").Append(p.Y.ToString("N0", Inv)).Append(' ').Append(unit).Append("</title></rect>");
        return sb.Append("</svg></div>").ToString();
    }

    static StringBuilder Frame(long y0, long y1, DateTime x0, DateTime x1)
    {
        var sb = new StringBuilder("<div class=\"chart\"><svg viewBox=\"0 0 ").Append(W).Append(' ').Append(Hgt).Append("\" role=\"img\" preserveAspectRatio=\"none\">");
        for (var k = 0; k <= 4; k++)
        {
            var v = y0 + (y1 - y0) * k / 4;
            var y = Y(v, y1).ToString("0.#", Inv);
            sb.Append("<line class=\"grid\" x1=\"").Append(L).Append("\" x2=\"").Append(W - Rm).Append("\" y1=\"").Append(y).Append("\" y2=\"").Append(y).Append("\"/>")
              .Append("<text class=\"axis\" x=\"").Append(L - 6).Append("\" y=\"").Append(y).Append("\" text-anchor=\"end\" dominant-baseline=\"middle\">").Append(Short(v)).Append("</text>");
        }
        sb.Append("<text class=\"axis\" x=\"").Append(L).Append("\" y=\"").Append(Hgt - 8).Append("\">").Append(x0.ToString("MMM d, yyyy", Inv)).Append("</text>")
          .Append("<text class=\"axis\" x=\"").Append(W - Rm).Append("\" y=\"").Append(Hgt - 8).Append("\" text-anchor=\"end\">").Append(x1.ToString("MMM d, yyyy", Inv)).Append("</text>");
        return sb;
    }

    static double X(DateTime x, DateTime x0, DateTime x1) => L + (x - x0).TotalSeconds / (x1 - x0).TotalSeconds * (W - L - Rm);
    static double Y(long y, long y1) => T + (1 - y / (double)y1) * (Hgt - T - Bm);
    static long Nice(long v) { var p = (long)Math.Pow(10, Math.Floor(Math.Log10(v))); foreach (var m in new[] { 1, 2, 2.5, 5, 10 }) if (m * p >= v) return (long)(m * p); return v; }
    static string Short(long v) => v >= 1_000_000 ? (v / 1_000_000.0).ToString("0.#", Inv) + "M" : v >= 10_000 ? (v / 1000.0).ToString("0.#", Inv) + "K" : v.ToString("N0", Inv);
}
