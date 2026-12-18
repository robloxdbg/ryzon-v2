using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ActionConstraints;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Template;
using Microsoft.Extensions.DependencyInjection;

if (args.Length < 2) throw new ArgumentException("Usage: Client742ApiAudit <observed-requests.json> <output-directory> [player-strings.txt]");
var output = Path.GetFullPath(args[1]);
Directory.CreateDirectory(output);
var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, WriteIndented = true };
var observation = JsonSerializer.Deserialize<Observation>(File.ReadAllText(args[0]), options)!;
if (observation.ClientBuild != "0.742.0.7421053") throw new InvalidDataException("Expected pinned 0.742 observations.");
var services = new ServiceCollection();
services.AddLogging();
services.AddRouting();
services.AddControllers().AddApplicationPart(typeof(Rbx.Api.Site.ClientAuthController).Assembly);
await using var provider = services.BuildServiceProvider();
var actions = provider.GetRequiredService<IActionDescriptorCollectionProvider>().ActionDescriptors.Items
    .OfType<ControllerActionDescriptor>()
    .Where(a => a.AttributeRouteInfo?.Template is not null)
    .Select(a => new {
        Route = a.AttributeRouteInfo!.Template!,
        Methods = a.ActionConstraints?.OfType<HttpMethodActionConstraint>().SelectMany(c => c.HttpMethods).Distinct().ToArray() ?? [],
        Controller = a.ControllerName, Action = a.ActionName
    }).ToArray();
File.WriteAllText(Path.Combine(output, "implemented-routes.json"), JsonSerializer.Serialize(actions, options));
string InternalPath(string host, string path)
{
    foreach (var domain in new[] { "ryzonx.xyz", "ryzon.wtf" })
    {
        if (host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase))
        {
            var service = host[..^(domain.Length + 1)].ToLowerInvariant();
            if (service is "www" or "admin") return path;
            if (service == "setup1") service = "setup";
            return path.StartsWith("/_h/") ? path : "/_h/" + service + path;
        }
    }
    return path;
}
bool Matches(string template, string path)
{
    try {
        var parsed = TemplateParser.Parse(template);
        var values = new RouteValueDictionary();
        if (!new TemplateMatcher(parsed, new RouteValueDictionary()).TryMatch(new PathString(path), values)) return false;
        var resolver = provider.GetRequiredService<IInlineConstraintResolver>();
        foreach (var parameter in parsed.Parameters)
            foreach (var inline in parameter.InlineConstraints)
                if (resolver.ResolveConstraint(inline.Constraint) is { } constraint
                    && !constraint.Match(new DefaultHttpContext { RequestServices = provider }, null, parameter.Name!, values, RouteDirection.IncomingRequest)) return false;
        return true;
    }
    catch (ArgumentException) { return false; }
}
var results = observation.Requests.Select(request => {
    var path = InternalPath(request.Host, request.Path);
    // Explicit non-controller mapping in Rbx.Api/Program.cs; route coverage
    // does not establish a successful authenticated websocket session.
    var mappedHub = request.Method == "GET" && path.TrimEnd('/').Equals("/_h/realtime-signalr/userhub", StringComparison.OrdinalIgnoreCase);
    var matches = actions.Where(a => a.Action != "Unimplemented" && (a.Methods.Length == 0 || a.Methods.Contains(request.Method, StringComparer.OrdinalIgnoreCase)
        || request.Method == "HEAD" && a.Methods.Contains("GET")) && Matches(a.Route, path)).ToArray();
    return new {
        request.Method, request.Host, request.Path, InternalPath = path, request.Statuses, request.QueryNames,
        HasRouteCandidate = matches.Length != 0 || mappedHub, MappedHub = mappedHub,
        Matches = matches.Select(m => new { m.Route, m.Controller, m.Action }),
        Limitation = "Route-template coverage only; parameter constraints, authentication, response schema and semantics require separate checks."
    };
}).ToArray();
File.WriteAllText(Path.Combine(output, "observed-coverage.json"), JsonSerializer.Serialize(new {
    observation.ClientBuild, observation.Source, ObservedOnly = true, RouteCount = actions.Length,
    ObservedRequestCount = results.Length, MissingRouteCandidates = results.Count(r => !r.HasRouteCandidate), Results = results
}, options));
if (args.Length >= 3)
{
    var candidates = new Dictionary<string, object>(StringComparer.Ordinal);
    int lineNumber = 0;
    foreach (var line in File.ReadLines(args[2]))
    {
        lineNumber++;
        foreach (Match match in Regex.Matches(line, "https?://[^\\s\\\"<>]+"))
        {
            if (!Uri.TryCreate(match.Value, UriKind.Absolute, out var uri)) continue;
            if (!uri.Host.Equals("roblox.com", StringComparison.OrdinalIgnoreCase) && !uri.Host.EndsWith(".roblox.com", StringComparison.OrdinalIgnoreCase)) continue;
            var key = uri.Host + uri.AbsolutePath;
            candidates.TryAdd(key, new { uri.Host, Path = uri.AbsolutePath, SourceLine = lineNumber,
                Evidence = "Static string candidate only; method and whether the app actually calls it are unknown." });
        }
    }
    File.WriteAllText(Path.Combine(output, "native-url-candidates.json"), JsonSerializer.Serialize(candidates.OrderBy(p => p.Key).Select(p => p.Value), options));
}
Console.WriteLine($"Recorded {actions.Length} route templates; {results.Length} observed request combinations; {results.Count(r => !r.HasRouteCandidate)} without a route candidate.");
foreach (var r in results.Where(r => !r.HasRouteCandidate)) Console.WriteLine($"MISSING {r.Method} {r.Host}{r.Path}");

record Observation(string ClientBuild, string Source, RequestObservation[] Requests);
record RequestObservation(string Method, string Host, string Path, Dictionary<string, int> Statuses, string[] QueryNames);
