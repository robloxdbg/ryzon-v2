using System.Text.Json;

namespace Rbx.Api.Site;

                                                                         
                                                                            
public static class VoicePermissions
{
    // Voice is on by default: only an explicit "voiceChatOptIn": false (the user turned it off) opts out.
    public static bool OptedIn(string? settings)
    {
        if (string.IsNullOrWhiteSpace(settings)) return true;
        try
        {
            using var doc = JsonDocument.Parse(settings);
            return doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("voiceChatOptIn", out var consent)
                || consent.ValueKind != JsonValueKind.False;
        }
        catch (JsonException) { return true; }
    }

    // No age gate: every account can use voice (the isUnder13 argument is kept for the callers and ignored).
    public static bool Enabled(bool isUnder13, string? settings, bool nativeEnabled)
        => nativeEnabled && OptedIn(settings);
}
