namespace Rbx.Api.Infrastructure;

public static class ClientAuthentication
{
    public static string BaseUrl(HttpRequest request, IConfiguration config)
    {
        var host = request.Host.Host;
        if (host is "localhost" or "127.0.0.1" or "::1") return $"{request.Scheme}://{request.Host}";
        var domain = config["Site:ClientDomain"];
        if (!string.IsNullOrWhiteSpace(domain)) return $"https://www.{domain}";
        domain = Domains(config).FirstOrDefault(d => host.Equals(d, StringComparison.OrdinalIgnoreCase)
            || host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase)) ?? config["Site:Domain"] ?? host;
        return $"https://www.{domain}";
    }

    public static string NegotiationUrl(HttpRequest request, IConfiguration config) => BaseUrl(request, config) + "/Login/Negotiate.ashx";

    public static string? CookieDomain(HttpRequest request, IConfiguration config, bool includeWebsiteHost)
    {
        var host = request.Host.Host;
        var domain = Domains(config).FirstOrDefault(d => host.Equals(d, StringComparison.OrdinalIgnoreCase)
            || host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase));
        if (domain is null) return null;
        var prefix = host.Equals(domain, StringComparison.OrdinalIgnoreCase) ? "" : host[..^(domain.Length + 1)];
        return !includeWebsiteHost && (prefix is "" or "www" or "admin") ? null : domain;
    }

    static IEnumerable<string> Domains(IConfiguration config) => new[] {
        config["Site:ClientDomain"], config["Site:Domains"], config["Site:Domain"], config["Site:Aliases"]
    }.SelectMany(s => (s ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        .Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(d => d.Length);
}
