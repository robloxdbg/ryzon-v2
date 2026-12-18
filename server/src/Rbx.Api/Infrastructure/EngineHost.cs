using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace Rbx.Api.Infrastructure;

public sealed record EngineGame(long UniverseId, int PlaceVersion, long CreatorId, string CreatorType, int MaxPlayers, long PrivateOwnerId = 0);

public sealed record EngineJob(Guid Id, long PlaceId, int Port, long? PrivateId);

public sealed class EngineHost(IConfiguration config, ILogger<EngineHost> log)
{
    const string SoapNamespace = "http://ryzonx.xyz/";
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    static readonly HttpClient Slow = new() { Timeout = TimeSpan.FromSeconds(60) };

    public bool Configured => config["Engine:Arbiter"] is { Length: > 0 } && Key.Length > 0 && ArbiterKey.Length > 0;

    public bool For(long universeId)
    {
        if (!Configured || config["Engine:Universes"] is not { Length: > 0 } list) return false;
        foreach (var item in list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (item.Equals("all", StringComparison.OrdinalIgnoreCase) || long.TryParse(item, out var id) && id == universeId)
                return true;
        return false;
    }

    public string BaseUrl => (config["Engine:BaseUrl"] ?? "").TrimEnd('/');

    string Apex => BaseUrl.Replace("://www.", "://");

    string Key => ReadSecret("Engine:KeyFile", "Engine:Key");
    string ArbiterKey => ReadSecret("Engine:ArbiterKeyFile", "Engine:ArbiterKey");

    readonly Dictionary<string, (string Value, DateTime Read)> _secrets = [];

    string ReadSecret(string fileKey, string valueKey)
    {
        if (config[fileKey] is not { Length: > 0 } file) return config[valueKey]?.Trim() ?? "";
        lock (_secrets)
            if (_secrets.TryGetValue(file, out var cached) && DateTime.UtcNow - cached.Read < TimeSpan.FromMinutes(1)) return cached.Value;
        string value;
        try { value = File.ReadAllText(file).Trim(); }
        catch (IOException) { value = ""; }
        catch (UnauthorizedAccessException) { value = ""; }
        lock (_secrets) _secrets[file] = (value, DateTime.UtcNow);
        return value;
    }

    public bool Authorized(HttpRequest request)
    {
        var key = Key;
        var given = request.Headers["accesskey"].ToString();
        if (key.Length == 0 || given.Length == 0) return false;
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(key));
    }

    public string Ticket(long userId, Guid jobId)
    {
        var text = $"ryzon-join|{userId}|{jobId}|{DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 300}";
        var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(Key), Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(hash, 0, 20).ToLowerInvariant();
    }

    public bool Open(Guid jobId, long placeId, int port, EngineGame game, long? privateId)
    {
        var settings = new Dictionary<string, object?>
        {
            ["PlaceId"] = placeId,
            ["UniverseId"] = game.UniverseId,
            ["JobId"] = jobId.ToString(),
            ["GameId"] = jobId.ToString(),
            ["BaseUrl"] = BaseUrl + "/",
            ["PreferredPort"] = port,
            ["ApiKey"] = Key,
            ["PlaceFetchUrl"] = $"{Apex}/engine/v1/place?universeId={game.UniverseId}&placeId={placeId}&version={game.PlaceVersion}",
            ["PlaceVersion"] = game.PlaceVersion,
            ["CreatorId"] = game.CreatorId,
            ["CreatorType"] = game.CreatorType,
            ["MaxPlayers"] = game.MaxPlayers,
            ["GsmInterval"] = 15,
            ["MatchmakingContextId"] = 1,
            ["GameCode"] = privateId?.ToString() ?? "",
            ["VipOwnerId"] = game.PrivateOwnerId,
        };
        var script = JsonSerializer.Serialize(new { Mode = "GameServer", GameId = jobId.ToString(), Settings = settings });
        var body = new XElement(XName.Get("OpenJobEx", SoapNamespace),
            new XElement(XName.Get("job", SoapNamespace),
                new XElement(XName.Get("id", SoapNamespace), jobId.ToString()),
                new XElement(XName.Get("expirationInSeconds", SoapNamespace), 3600 * 24 * 5),
                new XElement(XName.Get("category", SoapNamespace), 0),
                new XElement(XName.Get("cores", SoapNamespace), 1)),
            new XElement(XName.Get("script", SoapNamespace),
                new XElement(XName.Get("name", SoapNamespace), "GameServer"),
                new XElement(XName.Get("script", SoapNamespace), script),
                new XElement(XName.Get("arguments", SoapNamespace))));
        var (status, answer) = Soap("OpenJobEx", body, Slow);
        if (status == 200) return true;
        log.LogWarning("the engine did not open job {Job} for place {Place}: {Status} {Answer}", jobId, placeId, status, answer.Length > 300 ? answer[..300] : answer);
        return false;
    }

    public void Close(Guid jobId) => _ = Task.Run(() =>
    {
        var body = new XElement(XName.Get("CloseJob", SoapNamespace), new XElement(XName.Get("jobID", SoapNamespace), jobId.ToString()));
        var (status, _) = Soap("CloseJob", body, Slow);
        if (status != 200) log.LogWarning("the engine did not close job {Job}: {Status}", jobId, status);
    });

    public IReadOnlyList<EngineJob>? Running()
    {
        if (!Configured) return null;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, config["Engine:Arbiter"]!.TrimEnd('/') + "/status");
            request.Headers.Add("X-Arbiter-Key", ArbiterKey);
            using var response = Http.Send(request);
            if (!response.IsSuccessStatusCode) return null;
            using var json = JsonDocument.Parse(response.Content.ReadAsStream());
            var jobs = new List<EngineJob>();
            foreach (var job in json.RootElement.GetProperty("jobs").EnumerateArray())
            {
                if (!Guid.TryParse(job.GetProperty("jobId").GetString(), out var id)) continue;
                if (!job.TryGetProperty("alive", out var alive) || !alive.GetBoolean()) continue;
                var placeId = job.TryGetProperty("placeId", out var p) ? p.GetInt64() : 0;
                var port = job.TryGetProperty("gamePort", out var g) ? g.GetInt32() : 0;
                var code = job.TryGetProperty("gameCode", out var c) ? c.GetString() : null;
                if (placeId <= 0 || port <= 0) continue;
                jobs.Add(new EngineJob(id, placeId, port, long.TryParse(code, out var privateId) ? privateId : null));
            }
            return jobs;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            log.LogWarning("the engine arbiter did not answer: {Error}", e.Message);
            return null;
        }
    }

    (int Status, string Body) Soap(string operation, XElement body, HttpClient client)
    {
        if (!Configured) return (0, "the engine is not configured");
        XNamespace soap = "http://schemas.xmlsoap.org/soap/envelope/";
        var envelope = new XDocument(new XDeclaration("1.0", "utf-8", null),
            new XElement(soap + "Envelope", new XAttribute(XNamespace.Xmlns + "soap", soap), new XElement(soap + "Body", body)));
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, config["Engine:Arbiter"]!.TrimEnd('/') + "/")
            {
                Content = new StringContent(envelope.Declaration + envelope.ToString(SaveOptions.DisableFormatting), Encoding.UTF8, "text/xml"),
            };
            request.Headers.Add("X-Arbiter-Key", ArbiterKey);
            request.Headers.TryAddWithoutValidation("SOAPAction", $"\"{SoapNamespace}{operation}\"");
            using var response = client.Send(request);
            using var reader = new StreamReader(response.Content.ReadAsStream());
            return ((int)response.StatusCode, reader.ReadToEnd());
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
        {
            return (0, e.Message);
        }
    }
}
