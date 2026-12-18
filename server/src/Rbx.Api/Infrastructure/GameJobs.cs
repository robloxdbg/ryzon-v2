using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;

namespace Rbx.Api.Infrastructure;

public class GameJob
{
    public Guid Id { get; init; }
    public long PlaceId { get; init; }
    public int Port { get; init; }
    
    public long? PrivateId { get; init; }
    public Process? Process { get; init; }
                                                                                            
    public bool Arbitrated { get; init; }
    public bool Engine { get; init; }
    public DateTime Started { get; init; } = DateTime.UtcNow;
    public DateTime LastBeat { get; set; }
    
    public DateTime LastBusy { get; set; } = DateTime.UtcNow;
    public long[] Players { get; set; } = [];
    public DateTime LastPlayers { get; set; }
}







public class GameJobs(IConfiguration config, ILogger<GameJobs> log, EngineHost engine) : BackgroundService
{
    TimeSpan IdleLimit => TimeSpan.FromMinutes(Math.Max(1, config.GetValue("Rcc:IdleMinutes", 3)));
    int MaxJobs => Math.Clamp(config.GetValue("Rcc:MaxJobs", 6), 1, 40);
    readonly object _gate = new();
    readonly List<GameJob> _jobs = [];
    
    readonly HashSet<string> _broken = [];
    readonly Dictionary<Guid, string> _files = [];

    public static bool Listening(int port) => IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners().Any(l => l.Port == port);

    
    public IReadOnlyList<GameJob> For(long placeId)
    {
        lock (_gate)
        {
            foreach (var dead in _jobs.Where(j => j.Process is { HasExited: true }).ToList())
            {
                if (dead.LastBeat == default && dead.Process!.ExitTime - dead.Process.StartTime < TimeSpan.FromSeconds(30) && _files.TryGetValue(dead.Id, out var file))
                    _broken.Add(file);
                _jobs.Remove(dead);
            }
            return _jobs.Where(j => j.PlaceId == placeId && j.PrivateId is null).ToList();
        }
    }

    public int Playing(long placeId) => For(placeId).Sum(j => j.Players.Length);

                                                                                          
    public Dictionary<long, int> PlayersByPlace()
    {
        lock (_gate)
        {
            For(0);                                    
            return _jobs.GroupBy(j => j.PlaceId).ToDictionary(g => g.Key, g => g.Sum(j => j.Players.Length));
        }
    }

    public GameJob? Private(long privateId)
    {
        lock (_gate) { For(0); return _jobs.FirstOrDefault(j => j.PrivateId == privateId); }
    }

    
    public IReadOnlyList<GameJob> All(long placeId)
    {
        lock (_gate) return For(placeId).Concat(_jobs.Where(j => j.PlaceId == placeId && j.PrivateId is not null)).ToList();
    }

    
    
    public GameJob? Join(long placeId, int maxPlayers, string? placeFile, Guid? wanted, string dataStores, long? privateId = null, EngineGame? engineGame = null)
    {
        lock (_gate)
        {
            if (privateId is { } room)
            {
                var own = Private(room) ?? (placeFile is not null && !_broken.Contains(placeFile) ? Start(placeId, placeFile, room, dataStores, engineGame) : null);
                if (own is not null) own.LastBusy = DateTime.UtcNow;
                return own is not null && own.Players.Length >= maxPlayers ? null : own;
            }
            var live = For(placeId);
            var job = wanted is { } id ? live.FirstOrDefault(j => j.Id == id)
                : live.FirstOrDefault(j => j.Players.Length < maxPlayers);
            if (job is null && wanted is null && placeFile is not null && !_broken.Contains(placeFile))
                job = Start(placeId, placeFile, null, dataStores, engineGame);
            if (job is not null) job.LastBusy = DateTime.UtcNow;
            return job;
        }
    }

    GameJob? Start(long placeId, string placeFile, long? privateId = null, string? dataStores = null, EngineGame? engineGame = null)
    {
                                                
        var backend = config["Rcc:Backend"];
        // Test sites run without game servers.
        if (string.Equals(backend, "Off", StringComparison.OrdinalIgnoreCase)) return null;
        if (string.Equals(backend, "Studio", StringComparison.OrdinalIgnoreCase))
        {
            var failure = StudioRcc.CheckPrerequisites(config)
                ?? "The matched Studio build has no verified local-RCC adapter.";
            log.LogError("Studio job unavailable for place {Place}: {Failure}", placeId, failure);
            return null;
        }
        if (!string.IsNullOrEmpty(backend) && !string.Equals(backend, "RyzonRCC", StringComparison.OrdinalIgnoreCase))
        {
            log.LogError("Invalid Rcc:Backend. Expected RyzonRCC or Studio.");
            return null;
        }

        if (!File.Exists(placeFile) || _jobs.Count >= MaxJobs) return null;
        var first = config.GetValue("Rcc:FirstJobPort", 53640);
        var port = Enumerable.Range(first, MaxJobs + 10).FirstOrDefault(p => _jobs.All(j => j.Port != p) && !Listening(p));
        if (port == 0) return null;
        PendingJoins.Forget(port);
        if (engineGame is not null && engine.For(engineGame.UniverseId))
            return StartWithEngine(placeId, placeFile, port, privateId, engineGame);
        if (config["Rcc:Arbiter"] is { Length: > 0 })
            return StartWithArbiter(placeId, placeFile, port, privateId, dataStores);

        var exe = RyzonRcc.Executable(config);
        if (exe is null)
        {
            log.LogError("no game server for place {Place}: RyzonRCC is not built at {Exe}", placeId, RyzonRcc.Describe(config));
            return null;
        }
        var start = new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe)!, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { $"-gameport:{port}", $"-controlport:{port + 11500}", $"-placeid:{placeId}", $"-place:{placeFile}", $"-logdir:logs\\jobs\\{placeId}" })
            start.ArgumentList.Add(a);
        
        if (dataStores is not null) start.Environment["RYZON_DATASTORE_DIR"] = dataStores;
        try
        {
            var job = new GameJob { Id = Guid.NewGuid(), PlaceId = placeId, Port = port, Process = Process.Start(start), PrivateId = privateId };
            _jobs.Add(job); _files[job.Id] = placeFile;
            log.LogInformation("job {Job} started for place {Place} on port {Port}", job.Id, placeId, port);
            return job;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            log.LogError(e, "could not start a job for place {Place}", placeId);
            return null;
        }
    }

    
    public (long PlaceId, long[] Joined, long[] Stayed, TimeSpan Since)? Beat(int port, long[] players)
    {
        lock (_gate)
        {
            var job = _jobs.FirstOrDefault(j => j.Port == port);
            if (job is null) return null;
            var now = DateTime.UtcNow;
            var since = job.LastBeat == default || now - job.LastBeat > TimeSpan.FromMinutes(1) ? TimeSpan.Zero : now - job.LastBeat;
            var joined = players.Except(job.Players).ToArray();
            var stayed = players.Intersect(job.Players).ToArray();
            job.Players = players; job.LastBeat = now;
            if (players.Length > 0) job.LastBusy = now;
            return (job.PlaceId, joined, stayed, since);
        }
    }

    
                                                                               
    public GameJob? ByPort(int port)
    {
        lock (_gate) return _jobs.FirstOrDefault(j => j.Port == port);
    }

    public bool Leave(long userId)
    {
        lock (_gate)
        {
            var left = false;
            foreach (var job in _jobs.Where(j => j.Players.Contains(userId)))
            {
                job.Players = job.Players.Where(p => p != userId).ToArray();
                left = true;
            }
            return left;
        }
    }

    public bool Shutdown(long placeId, Guid id)
    {
        lock (_gate)
        {
            var job = _jobs.FirstOrDefault(j => j.Id == id && j.PlaceId == placeId);
            if (job is null) return false;
            Kill(job); _jobs.Remove(job);
            return true;
        }
    }

    void Kill(GameJob job)
    {
        try
        {
            if (job.Engine)
            {
                engine.Close(job.Id);
                return;
            }
            if (job.Arbitrated)
            {
                using var response = Arbiter(HttpMethod.Delete, $"jobs/{job.Id}");
                return;
            }
            if (job.Process is not { HasExited: false } process) return;
                                                                                                
            if (OperatingSystem.IsWindows() && EventWaitHandle.TryOpenExisting($"RyzonRCC-stop-{process.Id}", out var stop))
            {
                using (stop) stop.Set();
                _ = Task.Run(async () =>
                {
                    using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                    try { await process.WaitForExitAsync(limit.Token); }
                    catch (OperationCanceledException) { ForceKill(job); }
                    catch (InvalidOperationException) { }
                });
                return;
            }
            ForceKill(job);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { log.LogWarning(e, "stopping job {Job}", job.Id); }
    }

    void ForceKill(GameJob job)
    {
        try { if (job.Process is { HasExited: false }) job.Process.Kill(true); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { log.LogWarning(e, "stopping job {Job}", job.Id); }
    }

                                                                                                                         

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };
    // Starting a job carries the whole place file (Pokemon Brick Bronze is ~1 GB) over the tunnel, so it gets far longer.
    static readonly HttpClient Upload = new() { Timeout = TimeSpan.FromMinutes(5) };
    sealed record ArbiterJob(Guid Id, long PlaceId, int Port, long? PrivateId, string PlaceFile, int Pid);

    HttpResponseMessage? Arbiter(HttpMethod method, string path, object? body = null)
    {
        if (config["Rcc:Arbiter"] is not { Length: > 0 } url || config["Rcc:ArbiterTokenFile"] is not { Length: > 0 } file) return null;
        try
        {
            using var request = new HttpRequestMessage(method, url.TrimEnd('/') + "/" + path);
            request.Headers.Add("X-Arbiter-Token", File.ReadAllText(file).Trim());
            if (body is not null) request.Content = body as HttpContent ?? System.Net.Http.Json.JsonContent.Create(body);
            return (body is null ? Http : Upload).Send(request);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
        {
            log.LogWarning("the RCC arbiter did not answer: {Error}", e.Message);
            return null;
        }
    }

    static T? Body<T>(HttpResponseMessage response) =>
        System.Text.Json.JsonSerializer.Deserialize<T>(response.Content.ReadAsStream(), new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));

    GameJob? Track(ArbiterJob found)
    {
        try
        {
            var job = new GameJob { Id = found.Id, PlaceId = found.PlaceId, Port = found.Port, PrivateId = found.PrivateId, Arbitrated = true };
            _jobs.Add(job); _files[job.Id] = found.PlaceFile;
            return job;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
    }

    GameJob? StartWithArbiter(long placeId, string placeFile, int port, long? privateId, string? dataStores)
    {
        var uploads = Path.GetFullPath(config["Uploads:Dir"] ?? Path.Combine(AppContext.BaseDirectory, "uploads"));
        var relativePlace = Path.GetRelativePath(uploads, placeFile);
        var relativeStores = dataStores is null ? null : Path.GetRelativePath(uploads, dataStores);
        if (relativePlace.StartsWith("..") || relativeStores?.StartsWith("..") == true) return null;
        // Published place files never change (each version has its own file), so the place travels only when the arbiter's
        // machine doesn't have that file yet (it answers 400). Sending a big place every time is slow and costs this host
        // several times the file's size in memory.
        object Request(bool content) => new
        {
            id = Guid.NewGuid(), placeId, port, privateId, placeFile = relativePlace,
            dataStores = relativeStores, relativePaths = true, placeContent = content ? File.ReadAllBytes(placeFile) : null,
        };
        var response = Arbiter(HttpMethod.Post, "jobs", Request(false));
        if (response is { StatusCode: System.Net.HttpStatusCode.BadRequest })
        {
            response.Dispose();
            // The file is streamed as it is (PUT /places/<path>): inside a JSON body it grows by a third and a place over
            // ~190 MB passed the arbiter's 256 MB limit (413), so that game never got a server. An arbiter without that
            // endpoint still takes the place in the job request.
            var path = string.Join('/', relativePlace.Split(Path.DirectorySeparatorChar, '/').Select(Uri.EscapeDataString));
            HttpResponseMessage? put;
            using (var file = File.OpenRead(placeFile))
                put = Arbiter(HttpMethod.Put, "places/" + path, new StreamContent(file, 1 << 20) { Headers = { ContentLength = file.Length } });
            using (put)
                response = put is { IsSuccessStatusCode: true } ? Arbiter(HttpMethod.Post, "jobs", Request(false))
                    : put is { StatusCode: System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.MethodNotAllowed } ? Arbiter(HttpMethod.Post, "jobs", Request(true))
                    : null;
            if (put is { IsSuccessStatusCode: false }) log.LogWarning("the RCC arbiter refused place file {File}: {Status}", relativePlace, (int)put.StatusCode);
        }
        using var _ = response;
        if (response is not { IsSuccessStatusCode: true } || Body<ArbiterJob>(response) is not { } started) return null;
        var job = Track(started);
        if (job is not null) log.LogInformation("job {Job} started by the arbiter for place {Place} on port {Port}", job.Id, placeId, port);
        return job;
    }

                                                                                               
    void Adopt()
    {
        using var response = Arbiter(HttpMethod.Get, "jobs");
        if (response is not { IsSuccessStatusCode: true } || Body<ArbiterJob[]>(response) is not { } running) return;
        lock (_gate)
        {
            var ids = running.Select(j => j.Id).ToHashSet();
            _jobs.RemoveAll(j => j.Arbitrated && !j.Engine && !ids.Contains(j.Id));
            foreach (var found in running)
                if (_jobs.All(j => j.Id != found.Id) && Track(found) is { } job)
                    log.LogInformation("job {Job} for place {Place} on port {Port} is still running", job.Id, job.PlaceId, job.Port);
        }
    }

    GameJob? StartWithEngine(long placeId, string placeFile, int port, long? privateId, EngineGame game)
    {
        var job = new GameJob { Id = Guid.NewGuid(), PlaceId = placeId, Port = port, PrivateId = privateId, Arbitrated = true, Engine = true };
        if (!engine.Open(job.Id, placeId, port, game, privateId)) return null;
        _jobs.Add(job); _files[job.Id] = placeFile;
        log.LogInformation("job {Job} started on the engine for place {Place} on port {Port}", job.Id, placeId, port);
        return job;
    }

    void AdoptEngine()
    {
        if (engine.Running() is not { } running) return;
        lock (_gate)
        {
            var ids = running.Select(j => j.Id).ToHashSet();
            _jobs.RemoveAll(j => j.Engine && !ids.Contains(j.Id));
            foreach (var found in running)
                if (_jobs.All(j => j.Id != found.Id) && _jobs.All(j => j.Port != found.Port))
                {
                    _jobs.Add(new GameJob { Id = found.Id, PlaceId = found.PlaceId, Port = found.Port, PrivateId = found.PrivateId, Arbitrated = true, Engine = true });
                    log.LogInformation("engine job {Job} for place {Place} on port {Port} is still running", found.Id, found.PlaceId, found.Port);
                }
        }
    }

    public GameJob? EngineBeat(Guid id, long placeId, int port)
    {
        lock (_gate)
        {
            var job = _jobs.FirstOrDefault(j => j.Id == id);
            if (job is null)
            {
                if (placeId <= 0 || port <= 0 || _jobs.Any(j => j.Port == port)) return null;
                _jobs.Add(job = new GameJob { Id = id, PlaceId = placeId, Port = port, Arbitrated = true, Engine = true });
                log.LogInformation("engine job {Job} for place {Place} on port {Port} reported in", id, placeId, port);
            }
            if (!job.Engine) return null;
            job.LastBeat = DateTime.UtcNow;
            return job;
        }
    }

    public long? EngineJoined(Guid id, long userId)
    {
        lock (_gate)
        {
            if (_jobs.FirstOrDefault(j => j.Id == id && j.Engine) is not { } job) return null;
            if (job.Players.Contains(userId)) return null;
            job.Players = job.Players.Append(userId).ToArray();
            job.LastBusy = DateTime.UtcNow;
            return job.PlaceId;
        }
    }

    public void EngineLeft(Guid id, long userId)
    {
        lock (_gate)
            if (_jobs.FirstOrDefault(j => j.Id == id && j.Engine) is { } job)
                job.Players = job.Players.Where(p => p != userId).ToArray();
    }

    public (long PlaceId, long[] Joined, long[] Stayed, TimeSpan Since)? EnginePlayers(Guid id, long[] players)
    {
        lock (_gate)
        {
            if (_jobs.FirstOrDefault(j => j.Id == id && j.Engine) is not { } job) return null;
            var now = DateTime.UtcNow;
            var since = job.LastPlayers == default || now - job.LastPlayers > TimeSpan.FromMinutes(1) ? TimeSpan.Zero : now - job.LastPlayers;
            var joined = players.Except(job.Players).ToArray();
            var stayed = players.Intersect(job.Players).ToArray();
            job.Players = players; job.LastPlayers = now;
            if (players.Length > 0) job.LastBusy = now;
            return (job.PlaceId, joined, stayed, since);
        }
    }

    public GameJob? ById(Guid id)
    {
        lock (_gate) return _jobs.FirstOrDefault(j => j.Id == id);
    }

    public void EngineClosed(Guid id)
    {
        lock (_gate) _jobs.RemoveAll(j => j.Id == id && j.Engine);
    }

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        Adopt();
        AdoptEngine();
        return base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(20), stop);
                Adopt();
                AdoptEngine();
                lock (_gate)
                    
                    foreach (var job in _jobs.Where(j => (j.Arbitrated || j.Process is { HasExited: false }) && DateTime.UtcNow - j.LastBusy > IdleLimit).ToList())
                    {
                        Kill(job); _jobs.Remove(job);
                    }
            }
        }
        catch (OperationCanceledException) { }
        finally { lock (_gate) foreach (var job in _jobs.Where(j => !j.Arbitrated)) Kill(job); }
    }
}
