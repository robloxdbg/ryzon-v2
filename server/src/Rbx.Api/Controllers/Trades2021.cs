using Microsoft.AspNetCore.Mvc;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Controllers;

// The 2021 trade window sends offers to the version 1 addresses. Same rules: this only reshapes the request.
public partial class TradesController
{
    public record OfferV1(long UserId, long? Robux, long[]? UserAssetIds);
    public record TradeRequestV1(OfferV1[] Offers);

    TradeRequestV2 FromV1(TradeRequestV1 req)
    {
        var me = HttpContext.RequireUser();
        var mine = req.Offers?.FirstOrDefault(o => o.UserId == me.Id);
        var theirs = req.Offers?.FirstOrDefault(o => o.UserId != me.Id);
        static OfferRequest? Shape(OfferV1? o) => o is null ? null : new OfferRequest(o.UserId, o.Robux ?? 0, (o.UserAssetIds ?? []).Select(id => id.ToString()).ToList());
        return new TradeRequestV2(Shape(mine)!, Shape(theirs)!);
    }

    [HttpPost("/_h/trades/v1/trades/send")]
    public Task<object> SendV1([FromBody] TradeRequestV1 req) => Send(FromV1(req));

    [HttpPost("/_h/trades/v1/trades/{id:long}/counter")]
    public Task<object> CounterV1(long id, [FromBody] TradeRequestV1 req) => Counter(id, FromV1(req));
}
