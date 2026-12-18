using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json;
using RyzonRCC.Protocol;

namespace RyzonRCC.World.ServerLuau;

                                                                                                                   
                                                                                                                     
static class UserLookup
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(4) };
    static readonly ConcurrentDictionary<long, string?> Names = new();
    static readonly ConcurrentDictionary<string, long?> Ids = new(StringComparer.OrdinalIgnoreCase);

    public static string? NameOf(long userId)
    {
        if (userId <= 0) return null;
        if (Names.TryGetValue(userId, out var cached)) return cached;
        string? name = null;
        try
        {
            using var res = Http.GetAsync($"{Appearance.Api}/_h/users/v1/users/{userId}").GetAwaiter().GetResult();
            if (res.IsSuccessStatusCode)
                name = JsonDocument.Parse(res.Content.ReadAsStringAsync().GetAwaiter().GetResult()).RootElement.GetProperty("name").GetString();
            else if ((int)res.StatusCode >= 500) return null;                                      
        }
        catch { return null; }
        Names[userId] = name;
        return name;
    }

    public static long? IdOf(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 64) return null;
        if (Ids.TryGetValue(name, out var cached)) return cached;
        long? id = null;
        try
        {
            using var res = Http.PostAsJsonAsync($"{Appearance.Api}/_h/users/v1/usernames/users",
                new { usernames = new[] { name }, excludeBannedUsers = false }).GetAwaiter().GetResult();
            if (!res.IsSuccessStatusCode) return null;
            var data = JsonDocument.Parse(res.Content.ReadAsStringAsync().GetAwaiter().GetResult()).RootElement.GetProperty("data");
            if (data.GetArrayLength() > 0) id = data[0].GetProperty("id").GetInt64();
        }
        catch { return null; }
        Ids[name] = id;
        return id;
    }
}