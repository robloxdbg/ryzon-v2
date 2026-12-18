using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json;
using RyzonRCC.World;

namespace RyzonRCC.Protocol;

                                                                                                                      
                                                                                                 
                                                                                                                             
public static class PlayerFlags
{
    public sealed record Flags(bool Admin, bool Verified, bool Plus, bool Tester, bool CanManage = false, string? BadgeColor = null)
    {
                                                                                                                           
                                                                                                                        
        // Enum.MembershipType.Premium (4) for Plus members: Plus is this site's Premium, and games gate perks, doors and
        // their "needs Premium" prompts on Player.MembershipType.
        public int MembershipType => Plus ? 4 : 0;
    }

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(3) };
    static readonly ConcurrentDictionary<long, Flags> Cache = new();

    public static Flags? Get(long userId) => Cache.GetValueOrDefault(userId);

    public static async Task<Flags?> FetchAsync(long userId)
    {
        if (Cache.TryGetValue(userId, out var known)) return known;
        try
        {
            using var res = await Http.PostAsJsonAsync($"{Appearance.Api}/_h/gamejoin/v1/player-flags", new { players = new[] { userId }, placeId = R15Rig.PlaceId });
            if (!res.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            foreach (var p in doc.RootElement.GetProperty("players").EnumerateArray())
            {
                if (p.GetProperty("userId").GetInt64() != userId) continue;
                bool B(string k) => p.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
                var color = p.TryGetProperty("badgeColor", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
                var flags = new Flags(B("admin"), B("verified"), B("plus"), B("tester"), B("canManage"), color);
                Cache[userId] = flags;
                return flags;
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException)
        {
            Log.Warn($"player flags for {userId}: {e.Message}");
        }
        return null;
    }

                                                                                                                             
                            
    public const string PlusGlyph = "\uE003";

                                                                                                      
    public static string DecorateName(string displayName, Flags? f) =>
        f is { Plus: true } && !displayName.EndsWith(PlusGlyph, StringComparison.Ordinal) ? displayName + " " + PlusGlyph : displayName;

                                                                                                           
    public static Dictionary<object, object?> GroupDetails(Flags? f) => new()
    {
        ["Admin"] = f?.Admin ?? false,
        ["Intern"] = f is { Tester: true, Admin: false },
        ["Star"] = false,
    };
}
