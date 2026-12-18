using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// "Limited drop" picker: random off-sale limiteds by tier of their Roblox RAP (roblox_rap, filled from Roblox resale-data),
// with a small chance each pick rolls a better tier. It only picks; releasing still goes through Stock / Anti-Sniping.
[ApiController]
public class DropPickerController(AppDb db, AvatarRender render) : ControllerBase
{
    public const string Schema = """
        CREATE TABLE IF NOT EXISTS roblox_rap (
            "CatalogItemId" bigint PRIMARY KEY REFERENCES catalog_items ("Id") ON DELETE CASCADE,
            "Rap" bigint NOT NULL,
            "UpdatedAt" timestamp with time zone NOT NULL DEFAULT now());
        """;

    static readonly string[] Tiers = ["small", "avg", "large", "big", "godly"];
    static readonly long[] Floors = [0, 1_000, 10_000, 50_000, 250_000];

    public record Row(long Id, string Name, long Rap);

    [HttpGet("/__admin/api/drop-picker")]
    public async Task<object> Pick([FromQuery] int count = 1, [FromQuery] string tier = "avg", [FromQuery] string? exclude = null)
    {
        await StaffGate.RequireAsync(HttpContext, db, "marketplace");
        count = Math.Clamp(count, 1, 10);
        var t = Array.IndexOf(Tiers, tier);
        if (t < 0) throw ApiException.BadRequest(1, "Tier must be small, avg, large, big or godly.");
        var pool = await db.Database.SqlQuery<Row>($"""
            SELECT c."Id", c."Name", r."Rap" FROM catalog_items c JOIN roblox_rap r ON r."CatalogItemId" = c."Id"
            WHERE (c."Limited" <> 0 OR c."TotalQuantity" IS NOT NULL) AND NOT c."IsForSale" AND c."TakenDownAt" IS NULL
              AND NOT EXISTS (SELECT 1 FROM user_assets a WHERE a."CatalogItemId" = c."Id")
            """).ToListAsync();
        // exclude: ids already on screen, so "Re-roll this one" never repeats a pick.
        var skip = (exclude ?? "").Split(',').Select(x => long.TryParse(x, out var v) ? v : 0).ToHashSet();
        pool = pool.Where(p => !skip.Contains(p.Id)).ToList();
        int TierOf(long rap) { var i = Floors.Length - 1; while (i > 0 && rap < Floors[i]) i--; return i; }
        var byTier = Enumerable.Range(0, Tiers.Length).Select(i => pool.Where(p => TierOf(p.Rap) == i).ToList()).ToArray();
        var sizes = Tiers.Select((x, i) => new { tier = x, count = byTier[i].Count }).ToList();
        var picked = new List<(Row Row, int Tier)>();
        for (var n = 0; n < count; n++)
        {
            // 80% the chosen tier, 15% one tier up, 5% two up; falls back down if a tier has nothing left.
            var roll = Random.Shared.NextDouble();
            var want = Math.Min(Tiers.Length - 1, t + (roll < 0.05 ? 2 : roll < 0.20 ? 1 : 0));
            var k = want; while (k >= 0 && byTier[k].Count == 0) k--;
            if (k < 0) { k = want; while (k < Tiers.Length && byTier[k].Count == 0) k++; }
            if (k >= Tiers.Length) break;
            var list = byTier[k]; var i = Random.Shared.Next(list.Count); picked.Add((list[i], k)); list.RemoveAt(i);
        }
        var ids = picked.Select(p => p.Row.Id).ToList();
        var pics = await Stock.PicturesAsync(render, Request, await db.CatalogItems.AsNoTracking().Where(c => ids.Contains(c.Id)).ToListAsync());
        var items = picked.Select(p => new { id = p.Row.Id, name = p.Row.Name, robloxRap = p.Row.Rap, tier = Tiers[p.Tier], lucky = p.Tier > t, thumbnail = pics.GetValueOrDefault(p.Row.Id) });
        return new { tier = Tiers[t], requested = count, items, poolSizes = sizes };
    }
}
