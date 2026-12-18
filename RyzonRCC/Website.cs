using System.Net.Http.Json;

namespace RyzonRCC;

                                                                        
public sealed class Website(Options options)
{
    readonly HttpClient _http = new() { BaseAddress = new Uri(options.Api + "/"), Timeout = TimeSpan.FromSeconds(10) };

                                                                                                                
    public async Task HeartbeatAsync(IEnumerable<long> players, CancellationToken cancellationToken = default)
    {
        try
        {
            using var r = await _http.PostAsJsonAsync("_h/gamejoin/v1/job-heartbeat", new { port = options.GamePort, players = players.ToArray() }, cancellationToken);
            if (!r.IsSuccessStatusCode) Log.Warn($"heartbeat rejected: HTTP {(int)r.StatusCode}");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        { Log.Warn($"heartbeat failed: {e.GetType().Name}"); }
    }

                                                                                 
    public async Task<bool> VerifyTicketAsync(long userId, string ticket, CancellationToken cancellationToken = default)
    {
        try
        {
            using var r = await _http.PostAsJsonAsync("_h/gamejoin/v1/verify-ticket", new { userId, ticket }, cancellationToken);
            if (!r.IsSuccessStatusCode) return false;
            var body = await r.Content.ReadFromJsonAsync<TicketAnswer>(cancellationToken);
            return body?.Valid == true;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
        { Log.Warn($"ticket check failed: {e.GetType().Name}"); return false; }
    }

    
    
    public async Task<bool> VerifyJoinAsync(long userId, string? ip, CancellationToken cancellationToken = default)
    {
        try
        {
            using var r = await _http.PostAsJsonAsync("_h/gamejoin/v1/verify-ticket", new { userId, ticket = "", port = options.GamePort, ip }, cancellationToken);
            if (!r.IsSuccessStatusCode) return false;
            var body = await r.Content.ReadFromJsonAsync<TicketAnswer>(cancellationToken);
            return body?.Valid == true;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
        { Log.Warn($"join check failed: {e.GetType().Name}"); return false; }
    }

    sealed record TicketAnswer(bool Valid);
}
