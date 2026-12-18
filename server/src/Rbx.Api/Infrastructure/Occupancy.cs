using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Rbx.Api.Infrastructure;

                                                                                                                           
                                                                                                                             
public static class Occupancy
{
    public static Func<long, long, int> For(HttpContext http)
    {
        var byPlace = http.RequestServices.GetRequiredService<GameJobs>().PlayersByPlace();
        if (byPlace.Count == 0) return (_, _) => 0;
        var subPlaces = new Dictionary<long, long>(http.RequestServices.GetRequiredService<CreatorStore>().Shared().SubPlaces);
        return (universeId, rootPlaceId) =>
            byPlace.Sum(kv => kv.Key == rootPlaceId || subPlaces.GetValueOrDefault(kv.Key) == universeId ? kv.Value : 0);
    }
}