using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// Stops "instant buy" scripts that post a purchase as soon as an item page opens. Every item purchase needs a one-time ticket
// (X-Buy-Ticket), which brand/buyguard.js asks for at the first Buy click. A ticket belongs to one user and the exact items,
// can't be had while a drop is still closed to that user (so none can be prepared early), and must be MinAge old. No
// captcha: the owner had it removed (2026-12-17) because it cost buyers a click. Refusals are kept in drop_purchase_attempts (reason buy_*).
// shortcut: tickets live in this process's memory, move them to the database if the API ever runs as more than one instance.
[ApiController]
public class BuyGuard(AppDb db) : ControllerBase
{
    static readonly TimeSpan MinAge = TimeSpan.FromMilliseconds(1200), MaxAge = TimeSpan.FromMinutes(3);
    const int MaxOpen = 5;   // per user (a few tabs); the oldest goes first
    public record Ticket(long UserId, HashSet<long> Items, DateTime At);
    public record TicketRequest(string[]? Items);
    static readonly ConcurrentDictionary<string, Ticket> Tickets = new();

    [HttpPost("/v1/buy/ticket")]
    public async Task<object> Open(TicketRequest req)
    {
        var me = HttpContext.RequireUser();
        if (req.Items is not { Length: > 0 and <= 100 }) throw ApiException.BadRequest(1, "Choose an item first.");
        var ids = req.Items.Select(s => long.TryParse(s, out var n) ? n : Catalog.Collectibles.ItemIdFor(s) ?? 0).ToHashSet();
        var items = await db.CatalogItems.AsNoTracking().Where(i => ids.Contains(i.Id)).ToListAsync();
        if (items.Count == 0) return new { needed = false };   // game passes are bought through the same address
        foreach (var i in items)
            if (await DropGate.CheckPurchaseAsync(db, HttpContext, me.Id, i.Id, null) is { } closed) throw closed;
        var now = DateTime.UtcNow;
        // Only what can be bought right now, so a script can't hold a ready ticket for an item staff are about to release.
        var resold = await Controllers.CatalogController.LowestResales(db, ids);
        ids = items.Where(i => Controllers.CatalogController.OnSaleNow(i, now) || resold.ContainsKey(i.Id)).Select(i => i.Id).ToHashSet();
        if (ids.Count == 0) throw ApiException.BadRequest(1, "This item is not currently for sale.");
        foreach (var (k, t) in Tickets) if (now - t.At > MaxAge) Tickets.TryRemove(k, out _);
        foreach (var (k, _) in Tickets.Where(x => x.Value.UserId == me.Id).OrderByDescending(x => x.Value.At).Skip(MaxOpen - 1)) Tickets.TryRemove(k, out _);
        var ticket = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        Tickets[ticket] = new(me.Id, ids, now);
        return new { needed = true, ticket, minMs = (int)MinAge.TotalMilliseconds };
    }

    // Null = allowed, else why not. The cart buys several items in one request: its ticket is spent once and covers them all.
    public static async Task<string?> CheckAsync(HttpContext http, long userId, long itemId, long? resaleCopy = null)
    {
        if (http.Items["buy.ticket"] is not Ticket t)
        {
            var id = http.Request.Headers["X-Buy-Ticket"].FirstOrDefault();
            if (string.IsNullOrEmpty(id)) return "buy_no_click";
            if (!Tickets.TryRemove(id, out t!) || t.UserId != userId) return "buy_bad_ticket";
            var age = DateTime.UtcNow - t.At;
            if (age < MinAge) return "buy_too_fast";
            if (age > MaxAge) return "buy_expired";
            http.Items["buy.ticket"] = t;
        }
        if (!t.Items.Contains(itemId)) return "buy_other_item";
        // Stock once per item: a cart can't repeat a line to take many copies. Each resale copy is its own listing, so any number of those.
        return resaleCopy is not null || http.Items.TryAdd("buy.item." + itemId, true) ? null : "buy_other_item";
    }
}
