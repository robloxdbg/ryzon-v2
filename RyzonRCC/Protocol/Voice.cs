using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace RyzonRCC.Protocol;

             
                                                                                                                  
                                                                                                      
   
                                                                                                                      
                                                                                                                       
                                                    
   
                                                                                                                       
                                                                                                       
              
public static class Voice
{
    // StringArray is a reflection "Array" (network ValueArray, 30) of strings. Declaring it as Tuple (29) does not
    // match the 0.742 client's descriptor for UserTurnAuth.uris.
    public enum Kind { String, BinaryUserIds, Bool, Int32, Int64, MuteState, ControlPath, StringArray, Array }

    // Forward: a client->server event the relay's native room implements. Client events with Forward=false are accepted
    // (so their arguments decode against the right schema) but answered by nobody, like telemetry and stream switching.
    public sealed record EventDef(string Name, bool ClientToServer, Kind[] Args, bool Forward = true);

    // Every VoiceChatService remote event registered by the pinned 0.742 engine (Studio version-9b554450a0fc4e65,
    // SHA-256 0DBF33F0...07E5), with argument types and order recovered from each event's reflection registration.
    // Argument names are noted for reference; MuteState is {Unmuted=0, Muted=1}, VoiceControlPath {Publish=0, Subscribe=1, Join=2}.
    public static readonly EventDef[] Events =
    [
        // client -> server
        new("VoiceChatClientVoiceCapability", true, []),
        new("VoiceChatClientVoiceCapabilityWithConfig", true, [Kind.Int64]),                       // sessionConfigFlags
        new("ClientRetryJoin", true, []),
        new("ClientRetryJoinWithConfig", true, [Kind.Int64]),                                      // sessionConfigFlags
        new("UpdateTurnAuthInfoRequest", true, []),
        new("PublishingHandshakeInitiated", true, [Kind.String, Kind.MuteState, Kind.String]),     // handshakeOffer, muteState, sessionId
        new("PublishingHandshakeInitiatedWithBothSdp", true,                                       // fullHandshakeOffer, compressedHandshakeOffer, muteState, sessionId, compressMode
            [Kind.String, Kind.String, Kind.MuteState, Kind.String, Kind.Int32]),
        new("PublishingHandshakeInitiatedWithCompressedSdp", true,                                 // compressedHandshakeOffer, muteState, sessionId, compressMode
            [Kind.String, Kind.MuteState, Kind.String, Kind.Int32], Forward: false),
        new("SubscriptionHandshakeAcked", true, [Kind.Int64, Kind.String, Kind.BinaryUserIds, Kind.String]), // eventTag, handshakeAnswer, usersToMute, sessionId
        new("SubscriptionHandshakeAckedWithBothSdp", true,                                         // eventTag, fullHandshakeAnswer, compressedSdpAnswer, usersToMute, sessionId, compressMode
            [Kind.Int64, Kind.String, Kind.String, Kind.BinaryUserIds, Kind.String, Kind.Int32]),
        new("SubscriptionHandshakeAckedWithCompressedSdp", true,                                   // eventTag, compressedSdpAnswer, usersToMute, sessionId, compressMode
            [Kind.Int64, Kind.String, Kind.BinaryUserIds, Kind.String, Kind.Int32], Forward: false),
        new("PublishStateChange", true, [Kind.MuteState, Kind.String]),                            // muteState, sessionId
        new("SubscribeStateChange", true, [Kind.MuteState, Kind.BinaryUserIds, Kind.String]),      // muteState, userIds, sessionId
        new("RelayCandidatesGathered", true,                                                       // voiceControlPath, serializedIceCandidates, isLast, sessionId, clientIp, clientPort
            [Kind.ControlPath, Kind.String, Kind.Bool, Kind.String, Kind.String, Kind.Int32]),
        new("VoiceChatPlayerMuteStateChangedClientToServer", true, [Kind.MuteState]),              // muteState
        new("ClientStreamSwitchAck", true, [Kind.Int64, Kind.String], Forward: false),             // eventTag, sessionId
        new("SubscriptionFeedStarted", true, [Kind.Int64, Kind.String], Forward: false),           // eventTag, sessionId
        new("VoiceChatSampleTaggedEventClientToServer", true, [Kind.Int64, Kind.String], Forward: false), // tag, sessionId
        new("SubscriberAudioQualitySample", true, [Kind.String], Forward: false),                  // sampleJson
        new("ACSCleanup", true, [], Forward: false),

        // server -> client
        new("JoinedVoice", false, [Kind.String, Kind.Int64, Kind.String, Kind.String]),            // channelName, participantId, sessionId, channelId
        new("JoinedVoiceV2", false,                                                                // ... + sfuImage, sfuTag, sfuDataCenterId
            [Kind.String, Kind.Int64, Kind.String, Kind.String, Kind.String, Kind.String, Kind.Int32]),
        new("ReJoinedVoice", false, [Kind.String, Kind.Int64, Kind.String, Kind.String]),
        new("ReJoinedVoiceV2", false, [Kind.String, Kind.Int64, Kind.String, Kind.String, Kind.String, Kind.String, Kind.Int32]),
        new("UserTurnAuth", false, [Kind.String, Kind.String, Kind.String, Kind.Int32, Kind.StringArray]), // sessionId, userName, password, ttl, uris
        new("UserTurnAuthV2", false,                                                               // ... + dataCenterId, dataCenterPop
            [Kind.String, Kind.String, Kind.String, Kind.Int32, Kind.StringArray, Kind.Int32, Kind.String]),
        new("FetchUserTurnAuthOperationFailed", false, [Kind.String]),                             // sessionId
        new("PublishingHandshakeAcked", false, [Kind.String, Kind.String]),                        // handshakeAnswer, sessionId
        new("PublishingHandshakeAckedWithBothSdp", false, [Kind.String, Kind.String, Kind.String, Kind.Int32]),
        new("PublishingHandshakeAckedWithCompressedSdp", false, [Kind.String, Kind.String, Kind.Int32]),
        new("PublishingHandshakeCompleted", false, [Kind.String]),                                 // sessionId
        new("SubscriptionHandshakeInitiated", false,                                               // handshakeOffer, newSubscriptionStates, isNewConnection, sessionId, eventTag
            [Kind.String, Kind.String, Kind.Bool, Kind.String, Kind.Int64]),
        new("SubscriptionHandshakeInitiatedWithBothSdp", false,
            [Kind.String, Kind.String, Kind.String, Kind.Bool, Kind.String, Kind.Int64, Kind.Int32]),
        new("SubscriptionHandshakeInitiatedWithCompressedSdp", false,
            [Kind.String, Kind.String, Kind.Bool, Kind.String, Kind.Int64, Kind.Int32]),
        new("SubscriptionHandshakeCompleted", false, [Kind.String, Kind.Int64]),                   // sessionId, eventTag
        new("SubscriptionReset", false, [Kind.String]),                                            // sessionId
        new("SsrcUserIdMappingUpdate", false, [Kind.Array, Kind.Array, Kind.Array, Kind.String, Kind.Int64]), // ssrcs, userIds, feedIds, sessionId, eventTag
        new("VoiceChatSubscriptionInitialBatchEmpty", false, [Kind.String]),                       // sessionId
        new("VoiceChatplayerMuteStatusChangedEvent", false, [Kind.Int64, Kind.Bool, Kind.String]), // userId, muted, sessionId
        new("VoiceChatPlayerMuteStateChangedServerToClient", false, [Kind.MuteState]),
        new("VoiceChatSampleTaggedEventServerToClient", false, [Kind.Int64, Kind.String]),
        new("VoiceSetupFailed", false, [Kind.ControlPath, Kind.String, Kind.String]),              // voiceControlPath, serializedFailure, sessionId
    ];

                                                                                                                          
                                                                                                              
                                                                  
    public static readonly string[] EnableProperties =
        ["UseNewControlPaths", "VoiceChatEnabledForUniverseOnRcc", "VoiceChatEnabledForPlaceOnRcc", "EnableDefaultVoice"];

    public static readonly Dictionary<string, EventDef> ByName = Events.ToDictionary(e => e.Name);

    public static (byte Type, string? EnumName) SchemaType(Kind k) => k switch
    {
        Kind.String or Kind.BinaryUserIds => (PropType.String, null),
        Kind.Bool => (PropType.Bool, null),
        Kind.Int32 => (PropType.Int, null),
        Kind.Int64 => (PropType.Int64, null),
        Kind.MuteState => (PropType.Enum, "MuteState"),
        Kind.ControlPath => (PropType.Enum, "VoiceControlPath"),
        Kind.StringArray or Kind.Array => (PropType.ValueArray, null),
        _ => throw new ArgumentOutOfRangeException(nameof(k)),
    };

    const int MaxString = 100_000;

                                                                                                                       
                                                                         
    public static JsonArray? ToJson(EventDef def, object?[] args)
    {
        if (args.Length != def.Args.Length) return null;
        var a = new JsonArray();
        for (int i = 0; i < args.Length; i++)
        {
            switch (def.Args[i])
            {
                case Kind.String:
                    if (args[i] is not string s || s.Length > MaxString) return null;
                    a.Add(s);
                    break;
                case Kind.BinaryUserIds:
                    if (args[i] is not string ids || ids.Length % 8 != 0 || ids.Length > 8000) return null;
                    a.Add(new JsonObject { ["base64"] = Convert.ToBase64String(Encoding.Latin1.GetBytes(ids)) });
                    break;
                case Kind.Bool:
                    if (args[i] is not bool b) return null;
                    a.Add(b);
                    break;
                case Kind.Int32:
                    if (args[i] is not int n) return null;
                    a.Add(n);
                    break;
                case Kind.Int64:
                    if (args[i] is not long l || Math.Abs(l) > 9007199254740991L) return null;
                    a.Add(l);
                    break;
                case Kind.MuteState or Kind.ControlPath:
                    if (args[i] is not int e || e < 0 || e > EnumMax(def.Args[i])) return null;
                    a.Add(e);
                    break;
                default: return null;
            }
        }
        return a;
    }

                                                                                                                         
    public static (byte Type, object Val)[] FromJson(EventDef def, JsonArray args)
    {
        if (def.ClientToServer || args.Count != def.Args.Length) throw new FormatException("voice event shape");
        var result = new (byte, object)[args.Count];
        for (int i = 0; i < args.Count; i++)
        {
            var v = args[i] ?? throw new FormatException("voice null argument");
            result[i] = def.Args[i] switch
            {
                Kind.String => (PropType.String, Limit(v.GetValue<string>())),
                Kind.Bool => (PropType.Bool, v.GetValue<bool>()),
                Kind.Int32 => (PropType.Int, checked((int)Integer(v))),
                Kind.Int64 => (PropType.Int64, Integer(v)),
                Kind.MuteState or Kind.ControlPath => (PropType.Enum, Integer(v) is var e && e >= 0 && e <= EnumMax(def.Args[i]) ? (int)e : throw new FormatException("voice enum")),
                Kind.StringArray => (PropType.ValueArray, v.AsArray().Count <= 16
                    ? v.AsArray().Select(u => ((byte)PropType.String, (object)(u!.GetValue<string>() is { Length: <= 2048 } t ? t : throw new FormatException("voice URL")))).ToArray()
                    : throw new FormatException("voice URL array")),
                _ => throw new FormatException("voice argument kind"),
            };
        }
        return result;
    }

    static int EnumMax(Kind k) => k == Kind.ControlPath ? 2 : 1;

    static string Limit(string s) => s.Length <= MaxString ? s : throw new FormatException("voice string limit");

    static long Integer(JsonNode v)
    {
        var d = v.GetValue<double>();
        if (!double.IsFinite(d) || Math.Floor(d) != d || Math.Abs(d) > 9007199254740991d) throw new FormatException("voice integer");
        return (long)d;
    }

                                                                                                                         

    // Players currently in a voice room, by user id (Replicator.StartVoiceAsync), so a browser page can find its player.
    public static readonly ConcurrentDictionary<long, string> ConnectionByUser = new();

    static readonly HttpClient WebVerify = new() { Timeout = TimeSpan.FromSeconds(5) };

    // The web client's voice page (Site/webclient/voice.js). The browser engine has no microphone or WebRTC, so the page does
    // the media itself with the browser's WebRTC, straight to the relay (TURN from UserTurnAuth), and this socket carries the
    // signalling: its first text frame {"voice":token} is a one-use token from the site (/web-voice/token, signed in, this
    // job's port), then {"event","args"} frames go to the player's voice connection and relay events come back as JSON.
    public static async Task ServeWebAsync(System.Net.WebSockets.WebSocket ws, string first, int port, System.Net.IPEndPoint ep, CancellationToken stop)
    {
        async Task Say(string json)
        {
            try { await ws.SendAsync(Encoding.UTF8.GetBytes(json), System.Net.WebSockets.WebSocketMessageType.Text, true, stop); } catch { }
        }
        string? token = null;
        try { token = JsonNode.Parse(first)?["voice"]?.GetValue<string>(); } catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException) { }
        if (token is not { Length: > 0 and < 200 } || Server is not { } bridge) { await Say("{\"error\":\"unavailable\"}"); return; }
        long? userId = null;
        try
        {
            var body = new JsonObject { ["token"] = token, ["port"] = port }.ToJsonString();
            using var res = await WebVerify.PostAsync(Appearance.Api.TrimEnd('/') + "/_h/gamejoin/v1/web-voice/verify", new StringContent(body, Encoding.UTF8, "application/json"), stop);
            if (res.IsSuccessStatusCode && JsonNode.Parse(await res.Content.ReadAsStringAsync(stop))?["userId"] is JsonValue v && v.TryGetValue<long>(out var id)) userId = id;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException) { }
        if (userId is not long user) { await Say("{\"error\":\"unauthorized\"}"); return; }
        if (!ConnectionByUser.TryGetValue(user, out var connection)) { await Say("{\"error\":\"not-in-voice\"}"); return; }

        var outbox = System.Threading.Channels.Channel.CreateBounded<string>(new System.Threading.Channels.BoundedChannelOptions(256) { FullMode = System.Threading.Channels.BoundedChannelFullMode.DropOldest });
        using var done = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var writer = Task.Run(async () =>
        {
            try { await foreach (var json in outbox.Reader.ReadAllAsync(done.Token)) await ws.SendAsync(Encoding.UTF8.GetBytes(json), System.Net.WebSockets.WebSocketMessageType.Text, true, done.Token); }
            catch (Exception e) when (e is OperationCanceledException or System.Net.WebSockets.WebSocketException or IOException or ObjectDisposedException) { }
        });
        bridge.AttachWeb(connection, json => outbox.Writer.TryWrite(json));
        Log.Info($"[{ep}] voice page connected for user {user}");
        await Say("{\"ready\":true}");
        var buffer = new byte[256 * 1024];
        try
        {
            while (ws.State == System.Net.WebSockets.WebSocketState.Open && !done.IsCancellationRequested)
            {
                int length = 0;
                System.Net.WebSockets.ValueWebSocketReceiveResult r;
                do
                {
                    r = await ws.ReceiveAsync(buffer.AsMemory(length), done.Token);
                    length += r.Count;
                } while (!r.EndOfMessage && length < buffer.Length && r.MessageType != System.Net.WebSockets.WebSocketMessageType.Close);
                if (r.MessageType == System.Net.WebSockets.WebSocketMessageType.Close || !r.EndOfMessage) break;
                if (!ConnectionByUser.TryGetValue(user, out var current) || current != connection) break;   // the player left or rejoined
                if (WebClientEvent(Encoding.UTF8.GetString(buffer, 0, length)) is { } e) bridge.ClientEvent(connection, e.Name, e.Args);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or System.Net.WebSockets.WebSocketException or IOException or ObjectDisposedException) { }
        finally
        {
            bridge.AttachWeb(connection, null);
            outbox.Writer.TryComplete();
            done.Cancel();
            try { await writer; } catch { }
            Log.Info($"[{ep}] voice page closed for user {user}");
        }
    }

    // What a voice page may send, in the relay's own argument shapes (mute 1 = muted). Anything else is dropped.
    static (string Name, JsonArray Args)? WebClientEvent(string text)
    {
        JsonNode? node;
        try { node = JsonNode.Parse(text); } catch (System.Text.Json.JsonException) { return null; }
        if (node?["event"] is not JsonValue nv || !nv.TryGetValue<string>(out var name) || node["args"] is not JsonArray a) return null;
        static bool Str(JsonNode? n, int max, out string v) { v = ""; return n is JsonValue x && x.TryGetValue(out v!) && v.Length > 0 && v.Length <= max; }
        static bool Num(JsonNode? n, long min, long max, out long v) { v = 0; return n is JsonValue x && x.TryGetValue(out v) && v >= min && v <= max; }
        switch (name)
        {
            case "VoiceChatClientVoiceCapability":
                return (name, new JsonArray());
            case "PublishingHandshakeInitiated":
                if (a.Count < 2 || !Str(a[0], 65536, out var offer) || !offer.StartsWith("v=0", StringComparison.Ordinal) || !Num(a[1], 0, 1, out var mute)) return null;
                return (name, new JsonArray(offer, mute));
            case "SubscriptionHandshakeAcked":
                if (a.Count < 2 || !Num(a[0], 0, long.MaxValue, out var tag) || !Str(a[1], 65536, out var answer) || !answer.StartsWith("v=0", StringComparison.Ordinal)) return null;
                return (name, new JsonArray(tag, answer, new JsonObject { ["base64"] = "" }));
            case "PublishStateChange":
                if (a.Count < 1 || !Num(a[0], 0, 1, out var state)) return null;
                return (name, new JsonArray(state));
            default:
                return null;
        }
    }

    public static Bridge? Server { get; private set; }

                                                                                                          
                                                                                                            
    public static void Start(string api)
    {
        if (Environment.GetEnvironmentVariable("RYZON_VOICE") == "0") return;
        var key = Environment.GetEnvironmentVariable("RYZON_VOICE_CONTROL_KEY");
        if (string.IsNullOrWhiteSpace(key))
        {
            var file = Environment.GetEnvironmentVariable("RYZON_VOICE_KEY_FILE") ?? @"C:\ryzon-local\voice\voice-key.txt";
            try { if (File.Exists(file)) key = File.ReadAllText(file).Trim(); } catch { key = null; }
        }
        if (key is null || key.Length < 32) { Log.Info("Voice: no relay key; native voice off"); return; }
        var url = (Environment.GetEnvironmentVariable("RYZON_VOICE_CONTROL_URL") ?? "http://127.0.0.1:5210").TrimEnd('/');
        Server = new Bridge(url, key, api.TrimEnd('/') + "/_h/gamejoin/v1/voice-state");
        Log.Info($"Voice: native proximity voice bridge to {url}");
    }

    public sealed class Bridge
    {
        sealed class Member
        {
            public required Replicator Rep;
            public long UserId;
            public bool Joined, Revoked;
            public long[] Blocked = [];
            public string Position = "null", SentPosition = "null";
            public DateTime WindowStart;
            public int EventsInWindow;
            public Action<string>? Web;          // set while the player's browser voice page is connected
        }

        abstract record Command(string Connection);
        sealed record Add(string Connection, long UserId, Replicator Rep) : Command(Connection);
        sealed record Remove(string Connection) : Command(Connection);
        sealed record Event(string Connection, string Name, JsonArray Args) : Command(Connection);
        sealed record AttachWebSink(string Connection, Action<string>? Sink) : Command(Connection);

        readonly string _url, _stateUrl;
        readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(5) };
        readonly HttpClient _site = new() { Timeout = TimeSpan.FromSeconds(5) };
        readonly string _room = "job-" + Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        readonly BlockingCollection<Command> _commands = new(new ConcurrentQueue<Command>(), 4096);
        readonly Dictionary<string, Member> _members = new();                      
        bool _roomOpen;
        int _stateFailures;
        int _nextConnection;

        public Bridge(string url, string key, string stateUrl)
        {
            _url = url;
            _stateUrl = stateUrl;
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
            new Thread(Run) { IsBackground = true, Name = "voice-bridge" }.Start();
        }

                                                                                                                      
        public async Task<bool> EligibleAsync(long userId)
        {
            try
            {
                var players = await StateAsync([userId]);
                return players.TryGetValue(userId, out var p) && p.Enabled;
            }
            catch (Exception e) { Log.Warn($"Voice: eligibility check failed: {e.Message}"); return false; }
        }

        public string Join(long userId, Replicator rep)
        {
            var connection = "c" + Interlocked.Increment(ref _nextConnection);
            _commands.Add(new Add(connection, userId, rep));
            return connection;
        }

                                                                                    
        public void Leave(string connection) => _commands.Add(new Remove(connection));

        public void ClientEvent(string connection, string name, JsonArray args) => _commands.TryAdd(new Event(connection, name, args));

        // Browser voice: relay events of this connection go to the page (JSON) instead of the engine; null detaches and leaves.
        public void AttachWeb(string connection, Action<string>? sink) => _commands.TryAdd(new AttachWebSink(connection, sink));

        async Task<Dictionary<long, (bool Enabled, long[] Blocked)>> StateAsync(IEnumerable<long> ids)
        {
            using var res = await _site.PostAsync(_stateUrl, new StringContent(new JsonObject { ["players"] = new JsonArray(ids.Select(i => (JsonNode)i).ToArray()) }.ToJsonString(), Encoding.UTF8, "application/json"));
            res.EnsureSuccessStatusCode();
            var players = JsonNode.Parse(await res.Content.ReadAsStringAsync())?["players"]?.AsArray() ?? throw new FormatException("no players in the voice state answer");
            var map = new Dictionary<long, (bool, long[])>();
            foreach (var p in players)
            {
                if (p?["userId"] is not { } id) continue;
                var blocked = p["blocked"] is JsonArray b ? b.Take(1000).Select(x => x!.GetValue<long>()).ToArray() : [];
                map[id.GetValue<long>()] = (p["enabled"]?.GetValue<bool>() == true, blocked);
            }
            return map;
        }

        string Call(HttpMethod method, string path, string body)
        {
            using var req = new HttpRequestMessage(method, _url + path) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            using var res = _http.Send(req);
            var text = new StreamReader(res.Content.ReadAsStream()).ReadToEnd();
            if (!res.IsSuccessStatusCode) throw new HttpRequestException($"relay {method} answered {(int)res.StatusCode}");
            return text;
        }

        bool EnsureRoom()
        {
            if (_roomOpen) return true;
            try { Call(HttpMethod.Post, $"/rooms/{_room}", "{}"); _roomOpen = true; }
            catch (Exception e) { Log.Warn($"Voice: could not open the relay room: {e.Message}"); }
            return _roomOpen;
        }

        void Collect(string response)
        {
            if (JsonNode.Parse(response)?["events"] is not JsonArray events) return;
            foreach (var item in events)
            {
                var connection = item?["participantId"]?.GetValue<string>();
                var name = item?["event"]?.GetValue<string>();
                if (connection is null || name is null || item!["args"] is not JsonArray args) continue;
                if (!_members.TryGetValue(connection, out var m) || !m.Joined) continue;
                if (m.Web is { } web) { web(item.ToJsonString()); continue; }
                try
                {
                    if (!ByName.TryGetValue(name, out var def)) throw new FormatException("unknown voice event");
                    m.Rep.SendVoiceEvent(def, FromJson(def, args));
                }
                catch (Exception)
                {
                                                                                    
                    Log.Warn($"Voice: dropped a relay event ({name}) that does not match the native schema");
                }
            }
        }

        static string Ids(IEnumerable<long> ids) => "[" + string.Join(',', ids) + "]";

        void JoinRoom(string connection, Member m)
        {
            if (m.Joined || m.Revoked || !EnsureRoom()) return;
            m.SentPosition = m.Position;
            Call(HttpMethod.Post, $"/rooms/{_room}/participants/{connection}",
                $"{{\"userId\":{m.UserId},\"authorized\":true,\"consented\":true,\"position\":{m.Position},\"muted\":true,\"blocked\":{Ids(m.Blocked)}}}");
            m.Joined = true;
            Log.Info($"Voice: user {m.UserId} joined the voice room");
        }

        void LeaveRoom(string connection, Member m)
        {
            if (!m.Joined) return;
            m.Joined = false;
            try { Call(HttpMethod.Delete, $"/rooms/{_room}/participants/{connection}", "{}"); }
            catch (Exception e)
            {
                                                                                               
                Log.Warn($"Voice: leave failed, closing the room: {e.Message}");
                try { Call(HttpMethod.Delete, $"/rooms/{_room}", "{}"); } catch { }
                _roomOpen = false;
                foreach (var other in _members.Values) other.Joined = false;
            }
        }

        void Handle(Command command)
        {
            switch (command)
            {
                case Add a:
                    _members[a.Connection] = new Member { Rep = a.Rep, UserId = a.UserId };
                    RefreshState();
                    return;
                case AttachWebSink w:
                    if (!_members.TryGetValue(w.Connection, out var wm)) return;
                    LeaveRoom(w.Connection, wm);        // a fresh capability event joins again with the page's own media
                    wm.Web = w.Sink;
                    return;
                case Remove r:
                    if (_members.Remove(r.Connection, out var gone)) LeaveRoom(r.Connection, gone);
                    return;
                case Event e:
                    if (!_members.TryGetValue(e.Connection, out var m)) return;
                    var now = DateTime.UtcNow;
                    if (now - m.WindowStart >= TimeSpan.FromSeconds(10)) { m.WindowStart = now; m.EventsInWindow = 0; }
                    if (++m.EventsInWindow > 100 || m.Revoked) return;
                    if (e.Name.StartsWith("VoiceChatClientVoiceCapability", StringComparison.Ordinal))
                    {
                        RefreshState();                                                                      
                        if (_stateFailures != 0) return;
                        JoinRoom(e.Connection, m);
                    }
                    if (!m.Joined) return;
                    var body = new JsonObject { ["event"] = e.Name, ["args"] = e.Args };
                    Collect(Call(HttpMethod.Post, $"/rooms/{_room}/native/participants/{e.Connection}/events", body.ToJsonString()));
                    return;
            }
        }

        void RefreshState()
        {
            if (_members.Count == 0) return;
            try
            {
                var state = StateAsync(_members.Values.Select(m => m.UserId).Distinct()).GetAwaiter().GetResult();
                foreach (var (connection, m) in _members)
                {
                    var (enabled, blocked) = state.GetValueOrDefault(m.UserId);
                    if (!enabled)
                    {
                        if (!m.Revoked) Log.Info($"Voice: user {m.UserId} is not eligible (opted out, age or voice off)");
                        m.Revoked = true;
                        LeaveRoom(connection, m);
                        continue;
                    }
                    if (m.Joined && !m.Blocked.SequenceEqual(blocked))
                        Call(HttpMethod.Patch, $"/rooms/{_room}/participants/{connection}", $"{{\"blocked\":{Ids(blocked)}}}");
                    m.Blocked = blocked;
                }
                _stateFailures = 0;
            }
            catch (Exception e)
            {
                Log.Warn($"Voice: could not refresh consent and blocks: {e.Message}");
                                                                           
                if (++_stateFailures >= 3)
                    foreach (var (connection, m) in _members) LeaveRoom(connection, m);
            }
        }

        void SendPositions(bool send)
        {
            foreach (var (connection, m) in _members)
            {
                var p = m.Rep.VoicePosition();
                                                                                                               
                m.Position = p is { } v && float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z) && Math.Abs(v.X) < 1e6 && Math.Abs(v.Y) < 1e6 && Math.Abs(v.Z) < 1e6
                    ? $"[{(long)Math.Round(v.X)},{(long)Math.Round(v.Y)},{(long)Math.Round(v.Z)}]" : "null";
                if (!send || !m.Joined || m.Position == m.SentPosition) continue;
                Call(HttpMethod.Patch, $"/rooms/{_room}/participants/{connection}", $"{{\"position\":{m.Position}}}");
                m.SentPosition = m.Position;
            }
        }

        void Guard(Action work)
        {
            try { work(); }
            catch (Exception e) { Log.Warn($"Voice: relay request failed: {e.Message}"); }
        }

        void Run()
        {
            var lastTick = DateTime.UtcNow; var lastState = lastTick; var lastRenew = lastTick; var lastPositions = lastTick;
            while (true)
            {
                if (_commands.TryTake(out var first, 100))
                {
                    Guard(() => Handle(first));
                    while (_commands.TryTake(out var more)) Guard(() => Handle(more));
                }
                var now = DateTime.UtcNow;
                bool active = _members.Values.Any(m => m.Joined);
                if (now - lastState >= TimeSpan.FromSeconds(3)) { lastState = now; Guard(RefreshState); }
                if (now - lastPositions >= TimeSpan.FromMilliseconds(200)) { lastPositions = now; Guard(() => SendPositions(active)); }
                if (active && now - lastTick >= TimeSpan.FromMilliseconds(500))
                {
                    lastTick = now;
                    Guard(() => Collect(Call(HttpMethod.Post, $"/rooms/{_room}/native/tick", "{}")));
                }
                if (_roomOpen && now - lastRenew >= TimeSpan.FromSeconds(60))
                {
                    lastRenew = now;
                    try { Call(HttpMethod.Patch, $"/rooms/{_room}", "{}"); }
                    catch (Exception e)
                    {
                        Log.Warn($"Voice: relay room lost: {e.Message}");
                        _roomOpen = false;
                        foreach (var m in _members.Values) m.Joined = false;
                    }
                }
            }
        }
    }
}
