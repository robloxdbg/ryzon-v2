                                                                                                                    
                                                                                                          
  
                                                                                                                 
                                                                                             
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

string Required(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v
    ? v : throw new InvalidOperationException(name + " is not set");

var exe = Path.GetFullPath(Required("ARBITER_EXE"));
var uploads = Path.GetFullPath(Required("ARBITER_UPLOADS")).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
var tokenFile = Required("ARBITER_TOKEN_FILE");
var url = Environment.GetEnvironmentVariable("ARBITER_URL") is { Length: > 0 } u ? u : "http://127.0.0.1:12100";
if (!new Uri(url).IsLoopback) throw new InvalidOperationException("the arbiter only listens on loopback");

if (!File.Exists(tokenFile)) File.WriteAllText(tokenFile, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
var token = Encoding.ASCII.GetBytes(File.ReadAllText(tokenFile).Trim());

// Places served by Roblox Studio 0.742 running as the game server (tools/studio-rcc: studio_rcc.dll injected into
// RobloxStudioBeta.exe -task StartServer) instead of RyzonRCC. Studio always loads <home>\AppData\Local\Roblox\server.rbxl,
// so only one Studio job runs at a time.
var studioPlaces = (Environment.GetEnvironmentVariable("ARBITER_STUDIO_PLACES") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
    .Select(long.Parse).ToHashSet();
var studioExe = Environment.GetEnvironmentVariable("ARBITER_STUDIO_EXE");
var studioDir = Environment.GetEnvironmentVariable("ARBITER_STUDIO_DIR");
var studioHome = Environment.GetEnvironmentVariable("ARBITER_STUDIO_HOME");
if (studioPlaces.Count > 0 && (studioExe is null || studioDir is null || studioHome is null))
    throw new InvalidOperationException("ARBITER_STUDIO_PLACES needs ARBITER_STUDIO_EXE, ARBITER_STUDIO_DIR and ARBITER_STUDIO_HOME");
var injector = studioDir is null ? null : Path.GetFullPath(Path.Combine(studioDir, "studio_rcc_inject.exe"));
var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };

var jobs = new ConcurrentDictionary<Guid, (JobInfo Info, Process Process)>();
var stateFile = Path.Combine(AppContext.BaseDirectory, "jobs.json");
var save = new object();
var startGate = new object();

void Save()
{
    lock (save) File.WriteAllText(stateFile, JsonSerializer.Serialize(jobs.Values.Select(j => j.Info).ToArray()));
}

                                                                                                               
if (File.Exists(stateFile))
    foreach (var info in JsonSerializer.Deserialize<JobInfo[]>(File.ReadAllText(stateFile)) ?? [])
    {
        try
        {
            var p = Process.GetProcessById(info.Pid);
            var file = p.MainModule?.FileName;
            if (string.Equals(file, exe, StringComparison.OrdinalIgnoreCase)) jobs[info.Id] = (info, p);
            else if (injector is not null && string.Equals(file, injector, StringComparison.OrdinalIgnoreCase)) jobs[info.Id] = (info, p);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

bool Inside(string path) => Path.GetFullPath(path).StartsWith(uploads, StringComparison.OrdinalIgnoreCase);

void Forget()
{
    var dead = jobs.Where(j => j.Value.Process.HasExited).Select(j => j.Key).ToList();
    foreach (var id in dead) jobs.TryRemove(id, out _);
    if (dead.Count > 0) Save();
}

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 256L * 1024 * 1024);
builder.WebHost.UseUrls(url);
var app = builder.Build();
// Studio jobs that survived an arbiter restart still need their heartbeats.
foreach (var j in jobs.Values.Where(j => IsInjector(j.Process))) _ = Task.Run(() => StudioBeats(j.Info, j.Process));
app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });

app.Use(async (context, next) =>
{
    var given = Encoding.ASCII.GetBytes(context.Request.Headers["X-Arbiter-Token"].ToString());
    if (!CryptographicOperations.FixedTimeEquals(given, token)) { context.Response.StatusCode = 401; return; }
    await next();
});

// The site's web client relay: a WebSocket from the API to a running job's RyzonRCC, which takes web clients on its game
// port's TCP twin on loopback. Messages are carried unchanged both ways.
app.Map("/web/{port:int}", async (HttpContext context, int port) =>
{
    if (!context.WebSockets.IsWebSocketRequest) { context.Response.StatusCode = 400; return; }
    Forget();
    if (!jobs.Values.Any(j => j.Info.Port == port)) { context.Response.StatusCode = 404; return; }
    using var rcc = new System.Net.WebSockets.ClientWebSocket();
    if (context.Request.Headers["X-Ryzon-Client"].ToString() is { Length: > 0 and < 64 } client) rcc.Options.SetRequestHeader("X-Ryzon-Client", client);
    try { await rcc.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/"), context.RequestAborted); }
    catch (Exception e) when (e is System.Net.WebSockets.WebSocketException or OperationCanceledException or HttpRequestException) { context.Response.StatusCode = 502; return; }
    using var site = await context.WebSockets.AcceptWebSocketAsync();
    await Relay(site, rcc, context.RequestAborted);
});

app.MapGet("/jobs", () => { Forget(); return jobs.Values.Select(j => j.Info).ToArray(); });

app.MapPost("/jobs", (StartRequest r) =>
{
    lock (startGate)
    {
        Forget();
        var placeFile = r.RelativePaths ? Path.GetFullPath(Path.Combine(uploads, r.PlaceFile)) : r.PlaceFile;
        var dataStores = r.RelativePaths && r.DataStores is not null ? Path.GetFullPath(Path.Combine(uploads, r.DataStores)) : r.DataStores;
        if (r.Port is < 1024 or > 65000 || r.PlaceId <= 0 || !Inside(placeFile)
            || dataStores is not null && !Inside(dataStores))
            return Results.BadRequest();
        if (jobs.Values.Any(j => j.Info.Port == r.Port)) return Results.Conflict();
        if (r.PlaceContent is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(placeFile)!);
            var temporary = placeFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temporary, r.PlaceContent);
                File.Move(temporary, placeFile, overwrite: true);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        if (!File.Exists(placeFile)) return Results.BadRequest();
        if (dataStores is not null) Directory.CreateDirectory(dataStores);
        if (studioPlaces.Contains(r.PlaceId)) return StartStudio(r, placeFile);
        var start = new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe)!, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { $"-gameport:{r.Port}", $"-controlport:{r.Port + 11500}", $"-placeid:{r.PlaceId}", $"-place:{placeFile}", "-logdir:" + Path.Combine("logs", "jobs", r.PlaceId.ToString()) })
            start.ArgumentList.Add(a);
        if (Environment.GetEnvironmentVariable("ARBITER_API") is { Length: > 0 } api) start.ArgumentList.Add($"-api:{api}");
        if (dataStores is not null) start.Environment["RYZON_DATASTORE_DIR"] = dataStores;
        var process = Process.Start(start)!;
        var info = new JobInfo(r.Id, r.PlaceId, r.Port, r.PrivateId, placeFile, process.Id);
        jobs[r.Id] = (info, process);
        Save();
        app.Logger.LogInformation("job {Job} started for place {Place} on port {Port}", r.Id, r.PlaceId, r.Port);
        return Results.Ok(info);
    }
});

                                                                                                      
// A place file the site has and this machine doesn't (POST /jobs answered 400), streamed as it is: a big place inside the
// job's JSON grows by a third and passed the 256 MB body limit. Only .rbxl/.rbxlx files under the uploads folder.
app.MapPut("/places/{**path}", async (HttpContext context, string path) =>
{
    if (context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
        limit.MaxRequestBodySize = 4L * 1024 * 1024 * 1024;
    var segments = path.Split('/');
    if (segments.Any(s => s.Length == 0 || s is "." or ".." || s.Contains('%') || s.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)) return Results.BadRequest();
    var placeFile = Path.GetFullPath(Path.Combine([uploads, .. segments]));
    if (!placeFile.StartsWith(uploads.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
        || !(placeFile.EndsWith(".rbxl", StringComparison.OrdinalIgnoreCase) || placeFile.EndsWith(".rbxlx", StringComparison.OrdinalIgnoreCase)))
        return Results.BadRequest();
    Directory.CreateDirectory(Path.GetDirectoryName(placeFile)!);
    var temporary = placeFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
    try
    {
        await using (var file = File.Create(temporary)) await context.Request.Body.CopyToAsync(file, context.RequestAborted);
        File.Move(temporary, placeFile, overwrite: true);
    }
    finally { if (File.Exists(temporary)) File.Delete(temporary); }
    return Results.Ok();
});

app.MapDelete("/jobs/{id:guid}", (Guid id) =>
{
    if (!jobs.TryRemove(id, out var job)) return Results.NotFound();
    Save();
    _ = Task.Run(async () =>
    {
        var asked = false;
        if (OperatingSystem.IsWindows() && EventWaitHandle.TryOpenExisting($"RyzonRCC-stop-{job.Info.Pid}", out var stop))
            using (stop) asked = stop.Set();
        else if (!OperatingSystem.IsWindows() && !job.Process.HasExited)
            asked = Posix.kill(job.Info.Pid, 15) == 0;
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(asked ? 10 : 0));
            await job.Process.WaitForExitAsync(limit.Token);
        }
        catch (OperationCanceledException) { if (!job.Process.HasExited) job.Process.Kill(true); }
        app.Logger.LogInformation("job {Job} stopped", id);
    });
    return Results.Ok();
});

// Data store files for the Creator Dashboard's Data Stores Manager. The RCC keeps each store in
// uploads/datastores/<universe>/<hash>.json, with the store's id in <hash>.name; the API reads and edits them here.
string StoreDir(long universe) => Path.Combine(uploads, "datastores", universe.ToString());
bool StoreFile(string file) => System.Text.RegularExpressions.Regex.IsMatch(file, "^[0-9a-f]{32}\\.json$");

app.MapGet("/datastores/{universe:long}", (long universe) =>
{
    var dir = StoreDir(universe);
    if (!Directory.Exists(dir)) return Results.Ok(Array.Empty<object>());
    return Results.Ok(Directory.GetFiles(dir, "*.json").Select(path =>
    {
        var label = Path.ChangeExtension(path, ".name");
        var info = new FileInfo(path);
        return new { file = info.Name, name = File.Exists(label) ? File.ReadAllText(label) : null, bytes = info.Length, modified = info.LastWriteTimeUtc };
    }).ToArray());
});

app.MapGet("/datastores/{universe:long}/{file}", (long universe, string file) =>
{
    var path = Path.Combine(StoreDir(universe), file);
    return StoreFile(file) && File.Exists(path) ? Results.Text(File.ReadAllText(path), "application/json") : Results.NotFound();
});

app.MapPut("/datastores/{universe:long}/{file}", (long universe, string file, StoreWrite w) =>
{
    if (!StoreFile(file) || w.Content is null) return Results.BadRequest();
    var dir = StoreDir(universe);
    Directory.CreateDirectory(dir);
    var path = Path.Combine(dir, file);
    var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
    File.WriteAllText(temporary, w.Content, new UTF8Encoding(false));
    File.Move(temporary, path, overwrite: true);
    if (w.Name is { Length: > 0 }) File.WriteAllText(Path.ChangeExtension(path, ".name"), w.Name, new UTF8Encoding(false));
    return Results.Ok();
});

app.MapDelete("/datastores/{universe:long}/{file}", (long universe, string file) =>
{
    if (!StoreFile(file)) return Results.BadRequest();
    var path = Path.Combine(StoreDir(universe), file);
    File.Delete(path);
    File.Delete(Path.ChangeExtension(path, ".name"));
    return Results.Ok();
});

IResult StartStudio(StartRequest r, string placeFile)
{
    if (!placeFile.EndsWith(".rbxlx", StringComparison.OrdinalIgnoreCase)) return Results.BadRequest();
    if (jobs.Values.Any(j => IsInjector(j.Process))) return Results.Conflict();
    var place = File.ReadAllText(placeFile);
    var service = System.Text.RegularExpressions.Regex.Match(place, @"<Item class=""ServerScriptService""[^>]*>\s*<Properties>[\s\S]*?</Properties>");
    if (!service.Success) return Results.BadRequest();
    // The beat script tells the arbiter who is in the server: Studio writes its prints to its log as CreatorOutput.
    const string beat = "local Players = game:GetService(\"Players\")\nwhile true do\n\tlocal ids = {}\n\tfor _, p in Players:GetPlayers() do table.insert(ids, p.UserId) end\n\tprint(\"RYZON_PLAYERS:\" .. table.concat(ids, \",\"))\n\ttask.wait(5)\nend";
    var item = $"<Item class=\"Script\" referent=\"RYZONBEAT\"><Properties><string name=\"Name\">RyzonStudioBeat</string><bool name=\"Disabled\">false</bool><ProtectedString name=\"Source\"><![CDATA[{beat}]]></ProtectedString></Properties></Item>";
    var at = service.Index + service.Length;
    var roblox = Path.Combine(studioHome!, "AppData", "Local", "Roblox");
    Directory.CreateDirectory(roblox);
    var server = Path.Combine(roblox, "server.rbxl");
    File.WriteAllText(server, place[..at] + item + place[at..], new UTF8Encoding(false));

    var owner = Environment.ProcessId.ToString();
    var start = new ProcessStartInfo(injector!) { WorkingDirectory = studioDir!, UseShellExecute = false, CreateNoWindow = true };
    foreach (var a in new[] { Path.Combine(studioDir!, "studio_rcc.dll"), studioExe!,
        "-placeVersion", "0", "-creatorId", "0", "-task", "StartServer", "-localProjectFile", server.Replace('\\', '/'),
        "-placeId", "0", "-universeId", "0", "-studiotestservicemode", "-port", r.Port.ToString(), "-creatorType", "0",
        "-numTestServerPlayersUponStartup", "0", "-edittargetid", "03c7f621-57d2-6d65-0b2d-107f000007b9", "-editpid", owner,
        "-userid", "1", "-parentPid", owner, "-parentSessionGuid", "2C1F7F39-3EC8-4F98-9771-1C5C29C0A84E",
        "-baseUrl", "https://www.ryzonx.xyz", "-channel", "production", "-instanceId", "StudioServer", "-playTestSessionGuid", r.Id.ToString() })
        start.ArgumentList.Add(a);
    // Studio finds server.rbxl, its settings and its login through the profile, so give it the configured user's.
    start.Environment["USERPROFILE"] = studioHome;
    start.Environment["LOCALAPPDATA"] = Path.Combine(studioHome!, "AppData", "Local");
    start.Environment["APPDATA"] = Path.Combine(studioHome!, "AppData", "Roaming");
    start.Environment["STUDIO_RCC_LOG"] = Path.Combine(studioDir!, $"studio_rcc_{r.Port}.log");
    var process = Process.Start(start)!;
    var info = new JobInfo(r.Id, r.PlaceId, r.Port, r.PrivateId, placeFile, process.Id);
    jobs[r.Id] = (info, process);
    Save();
    _ = Task.Run(() => StudioBeats(info, process));
    app.Logger.LogInformation("studio job {Job} started for place {Place} on port {Port}", r.Id, r.PlaceId, r.Port);
    return Results.Ok(info);
}

bool IsInjector(Process p)
{
    try { return !p.HasExited && string.Equals(p.MainModule?.FileName, injector, StringComparison.OrdinalIgnoreCase); }
    catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
}

// Follows the Studio server's log (the one whose command line carries the job id). Once its network server is up it posts
// the heartbeat RyzonRCC would send, with the players from the beat script's latest line.
async Task StudioBeats(JobInfo job, Process process)
{
    var api = Environment.GetEnvironmentVariable("ARBITER_API");
    if (api is null) return;
    var logs = Path.Combine(studioHome!, "AppData", "Local", "Roblox", "logs");
    var id = job.Id.ToString();
    string? log = null;
    long offset = 0;
    var ready = false;
    long[] players = [];
    var next = DateTime.MinValue;
    while (!process.HasExited)
    {
        await Task.Delay(1000);
        try
        {
            log ??= Directory.Exists(logs)
                ? new DirectoryInfo(logs).GetFiles("*_Studio_*_last.log")
                    .Where(f => f.LastWriteTimeUtc > DateTime.UtcNow.AddHours(-1)).OrderByDescending(f => f.LastWriteTimeUtc)
                    .FirstOrDefault(f => Head(f.FullName).Contains(id, StringComparison.OrdinalIgnoreCase))?.FullName
                : null;
            if (log is null) continue;
            using (var stream = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                stream.Position = offset;
                var buffer = new byte[stream.Length - offset];
                var read = stream.ReadAtLeast(buffer, buffer.Length, false);
                var end = Array.LastIndexOf(buffer, (byte)'\n', read - 1);
                if (read > 0 && end >= 0)
                {
                    offset += end + 1;
                    foreach (var line in Encoding.UTF8.GetString(buffer, 0, end).Split('\n'))
                    {
                        if (line.Contains("Started Raknet network server")) ready = true;
                        var mark = line.IndexOf("RYZON_PLAYERS:", StringComparison.Ordinal);
                        if (mark >= 0)
                            players = line[(mark + 14)..].Trim().Split(',', StringSplitOptions.RemoveEmptyEntries)
                                .Select(v => long.TryParse(v, out var n) ? n : 0).Where(n => n > 0).ToArray();
                    }
                }
            }
            if (!ready || DateTime.UtcNow < next) continue;
            next = DateTime.UtcNow.AddSeconds(5);
            using var r = await http.PostAsJsonAsync(api.TrimEnd('/') + "/_h/gamejoin/v1/job-heartbeat", new { port = job.Port, players });
        }
        catch (Exception e) when (e is IOException or HttpRequestException or TaskCanceledException or UnauthorizedAccessException)
        {
            app.Logger.LogWarning("studio job {Job}: {Error}", job.Id, e.Message);
        }
    }
}

static string Head(string path)
{
    try
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var buffer = new byte[4096];
        return Encoding.UTF8.GetString(buffer, 0, stream.Read(buffer));
    }
    catch (IOException) { return ""; }
}

app.Run();

static async Task Relay(System.Net.WebSockets.WebSocket a, System.Net.WebSockets.WebSocket b, CancellationToken stop)
{
    using var done = CancellationTokenSource.CreateLinkedTokenSource(stop);
    async Task Copy(System.Net.WebSockets.WebSocket from, System.Net.WebSockets.WebSocket to)
    {
        var buffer = new byte[64 * 1024];
        try
        {
            while (!done.IsCancellationRequested)
            {
                var r = await from.ReceiveAsync(buffer, done.Token);
                if (r.MessageType == System.Net.WebSockets.WebSocketMessageType.Close) break;
                await to.SendAsync(buffer.AsMemory(0, r.Count), r.MessageType, r.EndOfMessage, done.Token);
            }
        }
        catch (Exception e) when (e is System.Net.WebSockets.WebSocketException or OperationCanceledException or IOException) { }
        finally { done.Cancel(); }
    }
    await Task.WhenAll(Copy(a, b), Copy(b, a));
    foreach (var s in new[] { a, b })
        try { if (s.State == System.Net.WebSockets.WebSocketState.Open) await s.CloseOutputAsync(System.Net.WebSockets.WebSocketCloseStatus.NormalClosure, null, CancellationToken.None); }
        catch (Exception e) when (e is System.Net.WebSockets.WebSocketException or IOException or ObjectDisposedException) { }
}

static class Posix
{
    [System.Runtime.InteropServices.DllImport("libc", SetLastError = true)]
    public static extern int kill(int pid, int sig);
}

record StartRequest(Guid Id, long PlaceId, int Port, long? PrivateId, string PlaceFile, string? DataStores, bool RelativePaths = false, byte[]? PlaceContent = null);
record JobInfo(Guid Id, long PlaceId, int Port, long? PrivateId, string PlaceFile, int Pid);
record StoreWrite(string? Name, string? Content);
