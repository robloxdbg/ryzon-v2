namespace Rbx.Api.Site;

using Microsoft.AspNetCore.Mvc;

/// <summary>
/// Client-side URL safety check. The 742 Player calls this before navigating
/// to URLs opened from in-game content. The service classifies URLs so the
/// client can enforce a safety policy without lifting every restriction to
/// "universal allow".
///
/// Observed traffic: POST apis.ryzonx.xyz/trusted-domains-service/v1/checkUrl
/// Returning 404 from generic Platform.Unimplemented fallback.
///
/// Native field names (from Player742 EXE strings): targetUrlCategory,
/// contextUrl, urlTrustCategory. Response schema is inferred from those
/// names and the endpoint's own-domain safety role. No credentials or body
/// values were captured from production.
/// </summary>
[ApiController]
public class TrustedDomainsController : ControllerBase
{
    /// <summary>
    /// Result categories the client uses to decide whether to open a URL.
    /// These values are chosen to be self-describing; the actual 742 native
    /// enum values are not yet confirmed.
    /// </summary>
    public const string Trusted = "Trusted";
    public const string Untrusted = "Untrusted";
    public const string SchemeRestricted = "SchemeRestricted";

    /// <summary>
    /// URL patterns that must never be navigated to by the client, regardless
    /// of domain. Mirrors the Player's own DomainAllowListKnownBlacklistRegex
    /// (file://.*) and similar scheme restrictions.
    /// </summary>
    static readonly string[] BlacklistedPrefixes =
    [
        "file://", "javascript:", "vbscript:", "data:text/html"
    ];

    [HttpPost("/_h/apis/trusted-domains-service/v1/checkUrl")]
    public IActionResult CheckUrl([FromBody] CheckUrlRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.TargetUrl))
        {
            return Ok(new CheckUrlResponse
            {
                TargetUrlCategory = Untrusted,
                UrlTrustCategory = Untrusted,
                ContextUrl = req.ContextUrl ?? "",
            });
        }

        var target = req.TargetUrl.Trim();

        // 1. Check blacklist patterns (file://, javascript:, etc.)
        foreach (var prefix in BlacklistedPrefixes)
        {
            if (target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return Ok(new CheckUrlResponse
                {
                    TargetUrlCategory = SchemeRestricted,
                    UrlTrustCategory = Untrusted,
                    ContextUrl = req.ContextUrl ?? "",
                });
            }
        }

        // 2. Check for non-HTTP schemes — any other scheme (mailto:, sms:, etc.)
        if (target.Contains(':'))
        {
            var colonIdx = target.IndexOf(':');
            var scheme = target[..colonIdx];
            if (scheme.Length > 0)
            {
                var isHttp = scheme.Equals("http", StringComparison.OrdinalIgnoreCase)
                          || scheme.Equals("https", StringComparison.OrdinalIgnoreCase);
                if (!isHttp)
                {
                    return Ok(new CheckUrlResponse
                    {
                        TargetUrlCategory = SchemeRestricted,
                        UrlTrustCategory = Untrusted,
                        ContextUrl = req.ContextUrl ?? "",
                    });
                }
            }
        }

        // 3. Verify the domain is one of our own or a permitted partner domain.
        // The client uses this to decide whether it can open in an in-game browser
        // versus handing off to the OS browser.
        if (TryParseHost(target, out var host))
        {
            var cfg = HttpContext.RequestServices.GetRequiredService<IConfiguration>();
            var trusted = GetTrustedDomains(cfg);
            var isTrusted = trusted.Any(t => IsSameOrSubdomain(host, t));
            if (isTrusted)
            {
                return Ok(new CheckUrlResponse
                {
                    TargetUrlCategory = Trusted,
                    UrlTrustCategory = Trusted,
                    ContextUrl = req.ContextUrl ?? "",
                });
            }
        }

        // 4. Domain not in our allowlist — classify as untrusted. The client
        // may still open it in an external browser depending on its policy,
        // but we do not blanket-allow every domain.
        return Ok(new CheckUrlResponse
        {
            TargetUrlCategory = Untrusted,
            UrlTrustCategory = Untrusted,
            ContextUrl = req.ContextUrl ?? "",
        });
    }

    static bool TryParseHost(string url, out string host)
    {
        host = "";
        try
        {
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
            {
                host = uri.Host;
                return true;
            }
        }
        catch { }
        return false;
    }

    static bool IsSameOrSubdomain(string host, string trusted)
    {
        return host.Equals(trusted, StringComparison.OrdinalIgnoreCase)
            || host.EndsWith("." + trusted, StringComparison.OrdinalIgnoreCase);
    }

    static IEnumerable<string> GetTrustedDomains(IConfiguration cfg)
    {
        var raw = cfg["Site:Domains"] ?? "";
        var client = cfg["Site:ClientDomain"] ?? "";
        var main = cfg["Site:Domain"] ?? "";
        return new[] { client, main }
            .Concat(raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .Select(d => d.ToLowerInvariant())
            .Distinct();
    }
}

/// <summary>
/// Request body for trusted-domains checkUrl. Schema is inferred from
/// native field names (targetUrlCategory, contextUrl, urlTrustCategory)
/// captured from Player742 EXE strings. The request body field names follow
/// the service's own convention and may not match native variable names.
/// </summary>
public record CheckUrlRequest(string? TargetUrl, string? ContextUrl);

/// <summary>
/// Response from trusted-domains checkUrl.
/// Field names match the native string table entries observed in the Player.
/// </summary>
public record CheckUrlResponse
{
    public string TargetUrlCategory { get; init; } = "";
    public string UrlTrustCategory { get; init; } = "";
    public string ContextUrl { get; init; } = "";
}
