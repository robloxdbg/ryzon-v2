using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Rbx.Api.Infrastructure;

// Staff never see raw IPs: admin responses show "ip:<10 hex>" (HMAC-SHA256, server secret), so the same IP gives the same
// tag and staff can still spot shared addresses. Storage is unchanged (raw IPs stay in the DB); match/group on raw values.
public static class IpDisplay
{
    static byte[] key = SHA256.HashData("ryzon-admin-ip|unset"u8.ToArray());

    // Secret: Admin:IpHashSecret, else derived from secrets already in config (stable across restarts).
    public static void Init(IConfiguration cfg)
    {
        var s = cfg["Admin:IpHashSecret"];
        if (string.IsNullOrWhiteSpace(s)) s = "derived|" + cfg["Discord:BotApiSecret"] + "|" + cfg["Drops:KeySecret"] + "|" + cfg.GetConnectionString("Default");
        key = SHA256.HashData(Encoding.UTF8.GetBytes("ryzon-admin-ip|" + s));
    }

    public static string? Mask(string? ip) =>
        string.IsNullOrWhiteSpace(ip) ? null : "ip:" + Convert.ToHexString(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(ip.Trim())))[..10].ToLowerInvariant();

    // Free text (event details, audit details, activity summaries) may embed IPs: replace each IPv4/IPv6 literal with its mask.
    static readonly Regex Candidate = new(@"(?<![\w:.])[0-9A-Fa-f:.]*[.:][0-9A-Fa-f:.]*(?![\w:])", RegexOptions.Compiled);
    public static string? MaskText(string? text) => string.IsNullOrEmpty(text) ? text : Candidate.Replace(text, m =>
    {
        var t = m.Value.TrimEnd('.');
        var ok = IPAddress.TryParse(t, out var a)
            && (a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? t.Count(c => c == ':') >= 2 : t.Count(c => c == '.') == 3);
        return ok ? Mask(t) + m.Value[t.Length..] : m.Value;
    });
}
