using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Rbx.Api.Controllers;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// The handle market: owned usernames (OwnedUsernames.cs) can be sold for Robux and traded between players.
// - Sell: an owner lists a name they own but aren't using (username_listings). Anyone can buy it at that price; the buyer pays
//   Robux, the seller's share (Economy:CreatorShare) is held as Pending Robux like any sale, and the name moves to the buyer.
// - Trade: a player offers one of their names and/or Robux for a name another player owns, even the one they are using. If the
//   other player accepts, the names change hands; anyone who gives away their active name switches to the name they receive
//   (or, receiving none, to another name they own).
//   Robux in a trade pays the same fee as in item trades (TradesController.RobuxFee), so it isn't a free way to move Robux.
// - Names bought or traded for are marked Source = purchase / trade and don't count against their new owner's donor limit;
//   their owner can always switch to them. They keep counting for whoever claimed them free (ClaimedBy).
[ApiController]
public class UsernameMarketController(AppDb db, IOptions<EconomyOptions> econ) : ControllerBase
{
    const long MaxPrice = 10_000_000;
    const int MaxOpenTrades = 20;

    public sealed class Listing { public string Username { get; set; } = ""; public long SellerId { get; set; } public long Price { get; set; } public DateTime ListedAt { get; set; } public string SellerName { get; set; } = ""; }
    public sealed class TradeRow
    {
        public long Id { get; set; } public long FromUserId { get; set; } public long ToUserId { get; set; } public string? Give { get; set; } public string Want { get; set; } = "";
        public long Robux { get; set; } public string Status { get; set; } = ""; public DateTime CreatedAt { get; set; }
        public string FromName { get; set; } = ""; public string ToName { get; set; } = "";
    }

    public record ListRequest(string? Username, long Price);
    public record NameRequest(string? Username);
    public record BuyRequest(string? Username, long? ExpectedPrice);
    public record TradeRequest(string? Want, string? Give, long Robux);

    async Task<long> OwnerOf(string name) =>
        await OwnedUsernames.OwnerAsync(db, name) ?? throw ApiException.NotFound("Nobody owns that username.");

    async Task<string> Active(long userId) =>
        (await db.Database.SqlQuery<string>($"""SELECT "Username"::text AS "Value" FROM users WHERE "Id" = {userId} FOR UPDATE""").ToListAsync()).Single();

    // Gives the name to another account (ownership only; the caller fixes up active names).
    Task Move(string name, long from, long to, string source) => db.Database.ExecuteSqlInterpolatedAsync($"""
        UPDATE owned_usernames SET "ClaimedBy" = CASE WHEN "Source" = 'claim' THEN "UserId" ELSE "ClaimedBy" END, "UserId" = {to}, "Source" = {source}, "ClaimedAt" = now() WHERE "Username" = {name}::citext AND "UserId" = {from}
        """);

    // Listings and open offers for a name end when it changes hands.
    Task Settle(string name) => db.Database.ExecuteSqlInterpolatedAsync($"""
        DELETE FROM username_listings WHERE "Username" = {name}::citext;
        UPDATE username_trades SET "Status" = 'expired', "ClosedAt" = now() WHERE "Status" = 'open' AND ("Want" = {name}::citext OR "Give" = {name}::citext);
        """);

    // Makes `name` the account's username, as OwnedUsernames' switch does (history, display name follows).
    async Task SetActive(long userId, string old, string name)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO username_history ("UserId", "Username", "ChangedAt")
            SELECT {userId}, {old}, now() WHERE NOT EXISTS (SELECT 1 FROM username_history WHERE "UserId" = {userId} AND lower("Username") = lower({old}))
            """);
        await db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM username_history WHERE "UserId" = {userId} AND lower("Username") = lower({name})""");
        await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE users SET "Username" = {name}, "DisplayName" = {name} WHERE "Id" = {userId}""");
    }

    // ---- Selling --------------------------------------------------------------------------------------------------

    [HttpGet("/_h/ryzon/usernames/market")]
    public async Task<object> Market([FromQuery] string? q)
    {
        HttpContext.RequireUser();
        await OwnedUsernames.EnsureAsync(db);
        var pattern = "%" + Like.Escape((q ?? "").Trim()) + "%";
        var rows = await db.Database.SqlQuery<Listing>($"""
            SELECT l."Username"::text AS "Username", l."SellerId", l."Price", l."ListedAt", u."Username"::text AS "SellerName"
            FROM username_listings l JOIN owned_usernames o ON o."Username" = l."Username" AND o."UserId" = l."SellerId" JOIN users u ON u."Id" = l."SellerId"
            WHERE l."Username"::text ILIKE {pattern} ESCAPE '\' AND u."Username" <> l."Username"
            ORDER BY length(l."Username"::text), l."Price", l."ListedAt" LIMIT 100
            """).ToListAsync();
        return new { listings = rows.Select(l => new { username = l.Username, price = l.Price, sellerId = l.SellerId, sellerName = l.SellerName, listedAt = l.ListedAt }) };
    }

    [HttpPost("/_h/ryzon/usernames/sell")]
    public async Task<object> Sell(ListRequest req)
    {
        var me = HttpContext.RequireUser();
        var name = (req.Username ?? "").Trim();
        if (req.Price is < 1 or > MaxPrice) throw ApiException.BadRequest(1, $"Set a price from 1 to {MaxPrice:N0} Robux.");
        await OwnedUsernames.EnsureAsync(db);
        await using var tx = await db.Database.BeginTransactionAsync();
        await OwnedUsernames.LockNameAsync(db, name);
        await OwnedUsernames.LockUserAsync(db, me.Id);
        if (await OwnedUsernames.OwnerAsync(db, name) != me.Id) throw ApiException.Forbidden(2, "You don't own that username.");
        if (string.Equals(await Active(me.Id), name, StringComparison.OrdinalIgnoreCase))
            throw ApiException.BadRequest(3, "You're using that username. Switch to another one before selling it, or offer it in a trade.");
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO username_listings ("Username", "SellerId", "Price") VALUES ({name}::citext, {me.Id}, {req.Price})
            ON CONFLICT ("Username") DO UPDATE SET "SellerId" = EXCLUDED."SellerId", "Price" = EXCLUDED."Price", "ListedAt" = now()
            """);
        await tx.CommitAsync();
        return new { listed = true, username = name, price = req.Price };
    }

    [HttpPost("/_h/ryzon/usernames/unlist")]
    public async Task<object> Unlist(NameRequest req)
    {
        var me = HttpContext.RequireUser();
        await OwnedUsernames.EnsureAsync(db);
        var gone = await db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM username_listings WHERE "Username" = {(req.Username ?? "").Trim()}::citext AND "SellerId" = {me.Id}""");
        if (gone == 0) throw ApiException.NotFound("That username isn't listed.");
        return new { listed = false };
    }

    [HttpPost("/_h/ryzon/usernames/buy")]
    public async Task<object> Buy(BuyRequest req)
    {
        var me = HttpContext.RequireUser();
        var name = (req.Username ?? "").Trim();
        await Privacy.EnsureCanSpend(db, me.Id);
        await OwnedUsernames.EnsureAsync(db);
        await using var tx = await db.Database.BeginTransactionAsync();
        await OwnedUsernames.LockNameAsync(db, name);
        var listing = (await db.Database.SqlQuery<Listing>($"""
            SELECT "Username"::text AS "Username", "SellerId", "Price", "ListedAt", '' AS "SellerName" FROM username_listings WHERE "Username" = {name}::citext
            """).ToListAsync()).FirstOrDefault() ?? throw ApiException.NotFound("That username isn't for sale.");
        if (listing.SellerId == me.Id) throw ApiException.BadRequest(4, "That's your own listing.");
        if (req.ExpectedPrice is { } expected && expected != listing.Price) throw ApiException.Conflict(5, $"The price changed to {listing.Price:N0} Robux.");
        var (first, second) = listing.SellerId < me.Id ? (listing.SellerId, me.Id) : (me.Id, listing.SellerId);
        await OwnedUsernames.LockUserAsync(db, first);
        await OwnedUsernames.LockUserAsync(db, second);
        if (await OwnedUsernames.OwnerAsync(db, name) != listing.SellerId || string.Equals(await Active(listing.SellerId), name, StringComparison.OrdinalIgnoreCase))
        {
            await Settle(name); await tx.CommitAsync();
            throw ApiException.Conflict(6, "That username is no longer for sale.");
        }
        var price = listing.Price;
        if (await db.Users.Where(u => u.Id == me.Id && u.Robux >= price).ExecuteUpdateAsync(s => s.SetProperty(u => u.Robux, u => u.Robux - price)) == 0)
            throw ApiException.BadRequest(7, "You don't have enough Robux.");
        var what = $"Username \"{name}\"";
        db.Transactions.Add(new Transaction { UserId = me.Id, Kind = TransactionKind.Purchase, Description = what, Amount = -price, CounterpartyUserId = listing.SellerId });
        var payout = (long)Math.Floor(price * econ.Value.CreatorShare);
        if (payout > 0)
        {
            var sale = new Transaction { UserId = listing.SellerId, Kind = TransactionKind.Sale, Description = what, Amount = payout, CounterpartyUserId = me.Id };
            db.Transactions.Add(sale);
            Economy.PendingRobux.Add(db, payout, me.Id, null, userId: listing.SellerId, tx: sale);
        }
        await db.SaveChangesAsync();
        await Move(name, listing.SellerId, me.Id, "purchase");
        await Settle(name);
        await tx.CommitAsync();
        return new { bought = true, username = name, price };
    }

    // ---- Trading --------------------------------------------------------------------------------------------------

    async Task<List<TradeRow>> Trades(long userId, string where) => await db.Database.SqlQueryRaw<TradeRow>($"""
        SELECT t."Id", t."FromUserId", t."ToUserId", t."Give"::text AS "Give", t."Want"::text AS "Want", t."Robux", t."Status", t."CreatedAt",
               f."Username"::text AS "FromName", o."Username"::text AS "ToName"
        FROM username_trades t JOIN users f ON f."Id" = t."FromUserId" JOIN users o ON o."Id" = t."ToUserId"
        WHERE {where} ORDER BY t."CreatedAt" DESC LIMIT 50
        """, userId).ToListAsync();

    static object Shape(TradeRow t) => new
    {
        id = t.Id, fromUserId = t.FromUserId, fromName = t.FromName, toUserId = t.ToUserId, toName = t.ToName,
        give = t.Give, want = t.Want, robux = t.Robux, status = t.Status, createdAt = t.CreatedAt,
    };

    [HttpGet("/_h/ryzon/usernames/trades")]
    public async Task<object> MyTrades()
    {
        var me = HttpContext.RequireUser();
        await OwnedUsernames.EnsureAsync(db);
        return new
        {
            incoming = (await Trades(me.Id, """t."ToUserId" = {0} AND t."Status" = 'open'""")).Select(Shape),
            outgoing = (await Trades(me.Id, """t."FromUserId" = {0} AND t."Status" = 'open'""")).Select(Shape),
            history = (await Trades(me.Id, """(t."ToUserId" = {0} OR t."FromUserId" = {0}) AND t."Status" <> 'open'""")).Select(Shape),
        };
    }

    [HttpPost("/_h/ryzon/usernames/trades")]
    public async Task<object> Offer(TradeRequest req)
    {
        var me = HttpContext.RequireUser();
        var want = (req.Want ?? "").Trim(); var give = string.IsNullOrWhiteSpace(req.Give) ? null : req.Give.Trim();
        if (req.Robux is < 0 or > MaxPrice) throw ApiException.BadRequest(1, $"Offer from 0 to {MaxPrice:N0} Robux.");
        if (give is null && req.Robux == 0) throw ApiException.BadRequest(2, "Offer a username, Robux or both.");
        if (req.Robux > 0) await Privacy.EnsureCanSpend(db, me.Id);
        await OwnedUsernames.EnsureAsync(db);
        var owner = await OwnerOf(want);
        if (owner == me.Id) throw ApiException.BadRequest(3, "You already own that username.");
        if (give is not null && await OwnedUsernames.OwnerAsync(db, give) != me.Id) throw ApiException.Forbidden(4, "You don't own the username you're offering.");
        if (await db.Users.Where(u => u.Id == me.Id).Select(u => u.Robux).FirstAsync() < req.Robux) throw ApiException.BadRequest(5, "You don't have that much Robux.");
        var open = await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM username_trades WHERE "FromUserId" = {me.Id} AND "Status" = 'open'""").SingleAsync();
        if (open >= MaxOpenTrades) throw ApiException.Conflict(6, $"You have {MaxOpenTrades} open offers. Cancel some first.");
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO username_trades ("FromUserId", "ToUserId", "Give", "Want", "Robux") VALUES ({me.Id}, {owner}, {give}::citext, {want}::citext, {req.Robux})
            """);
        return await MyTrades();
    }

    [HttpPost("/_h/ryzon/usernames/trades/{id:long}/decline")]
    public async Task<object> Decline(long id)
    {
        var me = HttpContext.RequireUser();
        await OwnedUsernames.EnsureAsync(db);
        // the receiver declines, the sender cancels
        var n = await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE username_trades SET "Status" = CASE WHEN "ToUserId" = {me.Id} THEN 'declined' ELSE 'cancelled' END, "ClosedAt" = now()
            WHERE "Id" = {id} AND "Status" = 'open' AND ({me.Id} IN ("ToUserId", "FromUserId"))
            """);
        if (n == 0) throw ApiException.NotFound("That offer isn't open.");
        return await MyTrades();
    }

    [HttpPost("/_h/ryzon/usernames/trades/{id:long}/accept")]
    public async Task<object> Accept(long id)
    {
        var me = HttpContext.RequireUser();
        await OwnedUsernames.EnsureAsync(db);
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            var t = (await Trades(me.Id, "t.\"Id\" = " + id + """ AND t."ToUserId" = {0} AND t."Status" = 'open'""")).FirstOrDefault()
                ?? throw ApiException.NotFound("That offer isn't open.");
            // names first, then users, in a fixed order (as everywhere else), so two accepts can't deadlock
            foreach (var n in new[] { t.Want, t.Give }.OfType<string>().OrderBy(x => x.ToLowerInvariant())) await OwnedUsernames.LockNameAsync(db, n);
            await OwnedUsernames.LockUserAsync(db, Math.Min(t.FromUserId, t.ToUserId));
            await OwnedUsernames.LockUserAsync(db, Math.Max(t.FromUserId, t.ToUserId));
            // Read again under the locks: the sender may have cancelled (or another accept finished) while this one waited.
            if ((await db.Database.SqlQuery<string>($"""SELECT "Status" AS "Value" FROM username_trades WHERE "Id" = {id} FOR UPDATE""").ToListAsync()).Single() != "open")
                throw ApiException.NotFound("That offer isn't open.");
            async Task Expire(string why)
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE username_trades SET "Status" = 'expired', "ClosedAt" = now() WHERE "Id" = {id}""");
                await tx.CommitAsync();
                throw ApiException.Conflict(7, why);
            }
            if (await OwnedUsernames.OwnerAsync(db, t.Want) != me.Id) await Expire("You no longer own that username.");
            if (t.Give is not null && await OwnedUsernames.OwnerAsync(db, t.Give) != t.FromUserId) await Expire($"{t.FromName} no longer owns \"{t.Give}\".");

            var myActive = await Active(me.Id);
            var theirActive = await Active(t.FromUserId);
            var iGiveActive = string.Equals(myActive, t.Want, StringComparison.OrdinalIgnoreCase);
            var theyGiveActive = t.Give is not null && string.Equals(theirActive, t.Give, StringComparison.OrdinalIgnoreCase);
            // giving away your active name without receiving one needs another owned name to switch to
            string? myNext = iGiveActive ? t.Give ?? (await OwnedUsernames.OfAsync(db, me.Id)).Where(o => !string.Equals(o.Username, t.Want, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(o => o.ClaimedAt).Select(o => o.Username).FirstOrDefault() : null;
            if (iGiveActive && myNext is null) throw ApiException.BadRequest(8, "That's the only username you own. Claim or buy another one before trading it away.");

            if (t.Robux > 0)
            {
                if (await db.Users.Where(u => u.Id == t.FromUserId && u.Robux >= t.Robux).ExecuteUpdateAsync(s => s.SetProperty(u => u.Robux, u => u.Robux - t.Robux)) == 0)
                    await Expire($"{t.FromName} doesn't have the Robux they offered any more.");
                var received = (long)Math.Floor(t.Robux * (1 - TradesController.RobuxFee));
                await db.Users.Where(u => u.Id == me.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Robux, u => u.Robux + received));
                var what = $"Username trade: \"{t.Want}\"" + (t.Give is null ? "" : $" for \"{t.Give}\"");
                db.Transactions.Add(new Transaction { UserId = t.FromUserId, Kind = TransactionKind.Trade, Description = what, Amount = -t.Robux, CounterpartyUserId = me.Id });
                db.Transactions.Add(new Transaction { UserId = me.Id, Kind = TransactionKind.Trade, Description = what, Amount = received, CounterpartyUserId = t.FromUserId });
                await db.SaveChangesAsync();
            }

            // A user's name must be unique on users too: whoever gives away an active name steps onto a placeholder first.
            var placeholder = "rzswap" + id;
            if (iGiveActive) await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE users SET "Username" = {placeholder + "a"} WHERE "Id" = {me.Id}""");
            if (theyGiveActive) await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE users SET "Username" = {placeholder + "b"} WHERE "Id" = {t.FromUserId}""");
            await Move(t.Want, me.Id, t.FromUserId, "trade");
            if (t.Give is not null) await Move(t.Give, t.FromUserId, me.Id, "trade");
            if (theyGiveActive) await SetActive(t.FromUserId, theirActive, t.Want);
            if (iGiveActive) await SetActive(me.Id, myActive, myNext!);
            await db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM owned_usernames WHERE "Username" IN ({placeholder + "a"}::citext, {placeholder + "b"}::citext)""");
            await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE username_trades SET "Status" = 'accepted', "ClosedAt" = now() WHERE "Id" = {id}""");
            await Settle(t.Want);
            if (t.Give is not null) await Settle(t.Give);
            await tx.CommitAsync();
        }
        SessionCache.Clear(); // CurrentUser carries the username
        return await MyTrades();
    }
}
