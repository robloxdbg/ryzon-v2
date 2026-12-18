using System.Net.Http.Json;
using System.Text.Json;
using RyzonRCC.Protocol;

namespace RyzonRCC.World.ServerLuau;

                                                                                                                        
                                                                                          
static class Badges
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(6) };
    public static int GamePort;

    public static (bool Awarded, string? Message, string? Error) Award(long userId, long badgeId)
    {
        try
        {
            using var res = Http.PostAsJsonAsync($"{Appearance.Api}/_h/gamejoin/v1/award-badge", new { port = GamePort, userId, badgeId }).GetAwaiter().GetResult();
            if (!res.IsSuccessStatusCode) return (false, null, $"HTTP {(int)res.StatusCode}");
            var root = JsonDocument.Parse(res.Content.ReadAsStringAsync().GetAwaiter().GetResult()).RootElement;
            bool awarded = root.TryGetProperty("awarded", out var a) && a.GetBoolean();
            string? message = root.TryGetProperty("message", out var m) ? m.GetString() : null;
            string? error = root.TryGetProperty("error", out var e) ? e.GetString() : null;
            return (awarded, message, error);
        }
        catch (Exception e) { return (false, null, e.Message); }
    }

    public static bool? Has(long userId, long badgeId)
    {
        try
        {
            var text = Http.GetStringAsync($"{Appearance.Api}/_h/badges/v1/users/{userId}/badges/awarded-dates?badgeIds={badgeId}").GetAwaiter().GetResult();
            return JsonDocument.Parse(text).RootElement.GetProperty("data").EnumerateArray().Any(x => x.GetProperty("badgeId").GetInt64() == badgeId);
        }
        catch { return null; }
    }

    public static string? Info(long badgeId)
    {
        try
        {
            using var res = Http.GetAsync($"{Appearance.Api}/_h/badges/v1/badges/{badgeId}").GetAwaiter().GetResult();
            return res.IsSuccessStatusCode ? res.Content.ReadAsStringAsync().GetAwaiter().GetResult() : null;
        }
        catch { return null; }
    }
}