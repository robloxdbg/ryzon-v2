using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using RyzonRCC.Protocol;

namespace RyzonRCC.World.ServerLuau;

                                                                                                                      
                                                                                           
public sealed class SInst
{
    public DateTime TeleportedAt;
    
    
    public CFrameVal? Written;
    public DateTime WrittenAt;
    public uint Id;
    public string ClassName = "";
    public WorldInstance Data = null!;
    public SInst? Parent;
    public readonly List<SInst> Children = new();
    public bool IsService;
                                                                                                           
    public bool IsWorldPlace;
                                                                                              
    public bool IsPlace;
                                                                                                                              
    public byte OwnerPeer;
    public byte WireScope = 1;
    public uint WireId;
    public readonly HashSet<byte> KnownBy = new();
    public bool Destroyed;
    public bool ParentLocked;
    public bool ScriptRunning;
                                                                                     
    public uint CharHrp;
    public CFrameVal? CharOffset;
    public byte NetOwner;
    public bool HasBody;
    public HashSet<uint>? Touching;
    public Dictionary<string, object?>? Extra;

    public string Name => Data.Props.TryGetValue("Name", out var n) && n is string s ? s : ClassName;
    public override string ToString() => Name;
}

public sealed record BrickColorVal(int Number);
public sealed record EnumVal(int Value, string? Enum = null);
                                                                                                    
public sealed record EnumWire(ushort Id, int Value);

                                                                                                  
public sealed class PlayerJoinData
{
    public required byte PeerId;
    public required Replicator Rep;
    public required uint PlayerId;
    public required uint CharId;
    public required uint HrpId;
                                                                                                                         
    public required List<WorldInstance> Instances;
                                                                        
    public required Dictionary<uint, uint> BackpackCloneMap;
}

             
                                                                                                                      
                                                              
              
public sealed partial class ScriptRuntime
{
    const uint RuntimeIdBase = 0x20000000;
    const uint GameId = 0x1FFFFFF0;
    const double StepSeconds = 1.0 / 30.0;

    static ScriptRuntime? _current;
    static readonly LuauNative.HostCallback Callback = OnHostCall;

    readonly NetSchema _schema;
    readonly PlaceWorld _world;
    readonly PhysicsWorld? _physics;
    readonly long _placeId;
    readonly ConcurrentQueue<Action> _inbox = new();
    readonly Dictionary<uint, SInst> _insts = new();
    // Destroyed instances stay readable like on Roblox (a script holding a Player after they left can still read its
    // UserId, Name, ...; only Parent is locked). Kept here by id, oldest dropped past GraveyardMax.
    readonly Dictionary<uint, SInst> _graveyard = new();
    readonly Queue<uint> _graveyardOrder = new();
    const int GraveyardMax = 50000;
    readonly Dictionary<string, SInst> _services = new(StringComparer.Ordinal);
    readonly Dictionary<byte, PlayerJoinData> _peers = new();
    readonly Dictionary<(byte Peer, byte Scope, uint Id), uint> _clientRefs = new();
    readonly HashSet<(uint, string)> _listen = new();
    readonly HashSet<uint> _touchWatch = new();
    readonly Queue<(string Kind, uint A, string? B, object?[] Args)> _events = new();
    // Players whose first character is spawned but not yet announced (Player.Character reads nil until CharacterAdded).
    readonly HashSet<uint> _characterPending = new();
    readonly Dictionary<byte, NetWriter> _out = new();
    readonly Stopwatch _clock = Stopwatch.StartNew();
    readonly SInst _game;
    uint _nextId = RuntimeIdBase;
    IntPtr _L;
    Thread? _thread;

    public static ScriptRuntime? TryStart(PlaceWorld world, NetSchema schema, PhysicsWorld? physics, long placeId)
    {
        if (Environment.GetEnvironmentVariable("RYZON_SERVER_SCRIPTS") == "0")
        {
            Log.Info("ScriptRuntime: disabled (RYZON_SERVER_SCRIPTS=0)");
            return null;
        }
        try
        {
            var rt = new ScriptRuntime(world, schema, physics, placeId);
            rt.Start();
            return rt;
        }
        catch (Exception ex)
        {
            Log.Warn($"ScriptRuntime: not started ({ex.GetType().Name}: {ex.Message}); server Scripts will not run");
            return null;
        }
    }

    ScriptRuntime(PlaceWorld world, NetSchema schema, PhysicsWorld? physics, long placeId)
    {
        _world = world;
        _schema = schema;
        _physics = physics;
        _placeId = placeId;
        _game = new SInst { Id = GameId, ClassName = "DataModel", IsService = true, Data = new WorldInstance { Id = GameId, ClassName = "DataModel" } };
        _game.Data.Props["Name"] = "Place";
        _insts[GameId] = _game;
        BuildTree();
    }

    void Start()
    {
        string prelude = LoadPrelude();
        _L = LuauNative.ryz_open();
        if (_current is not null) throw new InvalidOperationException("only one ScriptRuntime per process");
        _current = this;
        LuauNative.ryz_setcallback(Callback);
        foreach (var (name, id) in NativeNames)
            LuauNative.Register(_L, "__n", name, id);
        var err = LuauNative.DoString(_L, "=Prelude", prelude);
        if (err is not null) throw new InvalidOperationException("prelude failed: " + err);

        int scripts = 0;
        foreach (var x in _insts.Values.ToList())
        {
            if (x.ClassName == "Script" && TryStartScript(x)) scripts++;
        }
        Log.Info($"ScriptRuntime: Luau VM ready, {_insts.Count} instances, {scripts} server Scripts started");
        _thread = new Thread(Loop) { IsBackground = true, Name = "ScriptRuntime" };
        _thread.Start();
    }

    static string LoadPrelude()
    {
        using var s = typeof(ScriptRuntime).Assembly.GetManifestResourceStream("RyzonRCC.Prelude.luau")
            ?? throw new FileNotFoundException("embedded Prelude.luau missing");
        using var r = new StreamReader(s);
        return ApiClasses.LuauTable() + r.ReadToEnd();
    }

                                                                                                                         
    public void Post(Action a) => _inbox.Enqueue(a);

                                                                                                                      
                                                                                                                           
    public void Close() => Post(() =>
    {
        var players = Service("Players");
        if (players is not null)
            foreach (var data in _peers.Values.ToList())
                if (_insts.GetValueOrDefault(data.PlayerId) is { } player) Fire(players, "PlayerRemoving", player);
        DrainEvents();
        SetDeadline(5000);
        var err = LuauNative.CallGlobal(_L, "__close", 0);
        SetDeadline(0);
        if (err is not null) Log.Warn($"ScriptRuntime: close error: {err}");
    });

    void Loop()
    {
        double last = _clock.Elapsed.TotalSeconds;
        while (true)
        {
            double frameStart = _clock.Elapsed.TotalSeconds;
            try
            {
                while (_inbox.TryDequeue(out var a))
                {
                    try { a(); }
                    catch (Exception ex) { Log.Warn($"ScriptRuntime: inbound error: {ex.Message}"); }
                }
                var slow = System.Diagnostics.Stopwatch.StartNew();
                RunTimers();
                Slow("timers", slow);
                DrainEvents();
                Slow("events", slow);
                double now = _clock.Elapsed.TotalSeconds;
                double dt = Math.Clamp(now - last, 0.001, 0.25);
                last = now;
                LuauNative.lua_checkstack(_L, 4);
                LuauNative.lua_pushnumber(_L, now);
                LuauNative.lua_pushnumber(_L, dt);
                SetDeadline(5000);
                var err = LuauNative.CallGlobal(_L, "__step", 2);
                SetDeadline(0);
                if (err is not null) Log.Warn($"ScriptRuntime: step error: {err}");
                Slow("step", slow);
                DrainEvents();
                Slow("step events", slow);
                ScanTouches();
                Slow("touches", slow);
                DrainEvents();
                Slow("touch events", slow);
                FlushOut();
                Slow("flush", slow);
            }
            catch (Exception ex)
            {
                Log.Warn($"ScriptRuntime: frame error: {ex}");
            }
            double spent = _clock.Elapsed.TotalSeconds - frameStart;
            int sleepMs = (int)((StepSeconds - spent) * 1000);
            Thread.Sleep(Math.Max(1, sleepMs));
        }
    }

                                                                                                                  

    void Enqueue(string kind, uint a, string? b, params object?[] args) => _events.Enqueue((kind, a, b, args));

    bool Listening(SInst x, string ev) => _listen.Contains((x.Id, ev));

                                                                                       
    void Fire(SInst x, string ev, params object?[] args)
    {
        if (Listening(x, ev)) Enqueue("ev", x.Id, ev, args ?? new object?[] { null });
    }

    void FireChanged(SInst x, string prop, object? valueForValueBase = null, bool isValueBase = false)
    {
        if (Listening(x, "Changed")) Enqueue("ev", x.Id, "Changed", isValueBase ? valueForValueBase : prop);
        if (Listening(x, "Changed:" + prop)) Enqueue("ev", x.Id, "Changed:" + prop);
    }

    // Anything that holds the script thread for over a second (every script, join and remote waits on it) is logged.
    static void Slow(string what, System.Diagnostics.Stopwatch sw)
    {
        if (sw.ElapsedMilliseconds > 1000) Log.Warn($"ScriptRuntime: {what} held the script thread {sw.ElapsedMilliseconds} ms");
        sw.Restart();
    }

    void DrainEvents()
    {
        int budget = 20000;
        while (_events.Count > 0 && budget-- > 0)
        {
            var (kind, a, b, args) = _events.Dequeue();
            // A script destroyed or disabled after its start was queued never starts (Roblox runs no code in a destroyed
            // script). Tycoon kits clone their purchase models and destroy the originals during startup; the originals'
            // queued starts used to run once with script.Parent nil.
            if (kind == "run" && (!_insts.TryGetValue(a, out var started) || !started.ScriptRunning)) continue;
            args ??= new object?[] { null };
            LuauNative.lua_checkstack(_L, 8 + args.Length * 16);
            LuauNative.PushStr(_L, kind);
            LuauNative.lua_pushnumber(_L, a);
            int n = 2;
            if (b is null) LuauNative.lua_pushnil(_L); else LuauNative.PushStr(_L, b);
            n++;
            foreach (var v in args) n += PushVal(_L, v);
            var took = System.Diagnostics.Stopwatch.StartNew();
            SetDeadline(5000);
            var err = LuauNative.CallGlobal(_L, "__dispatch", n);
            if (took.ElapsedMilliseconds > 1000) Log.Warn($"ScriptRuntime: slow dispatch {kind} {(_insts.TryGetValue(a, out var on) ? FullName(on) : a.ToString())} {b}: {took.ElapsedMilliseconds} ms");
            SetDeadline(0);
            if (err is not null) Log.Warn($"ScriptRuntime: dispatch {kind} error: {err}");
        }
        if (_events.Count > 0)
        {
            Log.Warn($"ScriptRuntime: event cascade cut off ({_events.Count} events dropped)");
            _events.Clear();
        }
    }

                                                                                                                  

    bool IsRunnableLocation(SInst x)
    {
        for (var p = x.Parent; p is not null; p = p.Parent)
        {
            if (p.ClassName is "Workspace" or "ServerScriptService" or "Backpack") return true;
            if (p.ClassName is "StarterPack" or "StarterGui" or "StarterPlayer" or "ServerStorage" or "ReplicatedStorage"
                or "Lighting" or "ReplicatedFirst" or "StarterGear") return false;
        }
        return false;
    }

    bool TryStartScript(SInst x)
    {
        if (x.ClassName != "Script" || x.ScriptRunning || x.Destroyed) return false;
        if (x.Data.Props.TryGetValue("Disabled", out var d) && d is true) return false;
        if (x.Data.Props.TryGetValue("RunContext", out var rc) && rc is int rci && rci == 2) return false;          
        if (!IsRunnableLocation(x)) return false;
        x.ScriptRunning = true;
        Enqueue("run", x.Id, null);
        return true;
    }

    void StopScript(SInst x)
    {
        if (!x.ScriptRunning) return;
        x.ScriptRunning = false;
        Enqueue("stop", x.Id, null);
    }

    void StartScriptsIn(SInst root)
    {
        if (root.ClassName == "Script") TryStartScript(root);
        foreach (var c in root.Children.ToArray()) StartScriptsIn(c);
    }

                                                                                                                  

    public void PlayerJoined(PlayerJoinData data) => Post(() => OnPlayerJoined(data));
    public void PlayerLeft(byte peerId) => Post(() => OnPlayerLeft(peerId));
    public void CharacterRespawned(byte peerId, uint oldCharId, uint charId, uint hrpId, List<WorldInstance> instances) =>
        Post(() => OnCharacterRespawned(peerId, oldCharId, charId, hrpId, instances));

    public void ClientSetParent(byte peer, (byte, uint) inst, (byte, uint) parent) =>
        Post(() => OnClientSetParent(peer, inst, parent));

    public void ClientNewInstance(byte peer, (byte, uint) inst, string className, Dictionary<string, object?> props, (byte, uint) parent) =>
        Post(() => OnClientNewInstance(peer, inst, className, props, parent));

    public void ClientDelete(byte peer, (byte, uint) inst) => Post(() => OnClientDelete(peer, inst));

    public void ClientRemoteEvent(byte peer, (byte, uint) remote, object?[] args) =>
        Post(() => OnClientRemoteEvent(peer, remote, args));

    public void ClientRemoteInvoke(byte peer, (byte, uint) remote, int invocationId, object?[] args) =>
        Post(() => OnClientRemoteInvoke(peer, remote, invocationId, args));

                                                                            
    public void ClientInvokeReply(byte peer, int invocationId, bool ok, object?[] values) => Post(() =>
    {
        var args = ok ? values.Select(v => FromWire(peer, v)).ToArray() : new object?[] { values.Length > 0 ? values[0] : "invoke failed" };
        Enqueue("clientreply", (uint)invocationId, ok ? "ok" : "error", args.Length == 0 ? new object?[] { null } : args);
    });

                                                                                                                                
    public void ClientDetectorAction(byte peer, (byte, uint) inst, string? signal)
    {
        if (signal is null) return;
        Post(() => OnClientDetectorAction(peer, inst, signal));
    }

    void OnClientDetectorAction(byte peer, (byte, uint) instRef, string signal)
    {
        if (Early(peer, () => OnClientDetectorAction(peer, instRef, signal))) return;
        var x = ResolveRef(peer, instRef);
        if (x is null || !_peers.TryGetValue(peer, out var pj)) return;
        var player = _insts.GetValueOrDefault(pj.PlayerId);
        if (player is null) return;
        if (x.ClassName == "ProximityPrompt")
        {
            if (x.Data.Props.TryGetValue("Enabled", out var en) && en is false) return;
            var svc = Service("ProximityPromptService");
            if (signal is "Triggered" or "TriggerEnded")
            {
                Fire(x, signal, player);
                if (svc is not null) Fire(svc, "Prompt" + signal, x, player);
            }
            else if (svc is not null) Fire(svc, signal, x, player);
        }
        else if (x.ClassName == "ClickDetector") Fire(x, signal, player);
        DrainEvents();
    }

    // A client's purchase prompt finished (MarketplaceService events). The player is always the sender's own, never one
    // the client names. Like Roblox, scripts get PromptGamePassPurchaseFinished(player, id, purchased) and friends; a
    // developer product's grant comes through ProcessReceipt (the Prelude checks for receipts when these fire).
    public void ClientPurchase(byte peer, string ev, object?[] args) => Post(() =>
    {
        if (!_peers.TryGetValue(peer, out var pj) || _insts.GetValueOrDefault(pj.PlayerId) is not { } player) return;
        var svc = Service("MarketplaceService");
        if (svc is null) return;
        long Id(int i) => args.Length > i ? Convert.ToInt64(args[i] ?? 0L, CultureInfo.InvariantCulture) : 0;
        bool Bool(int i) => args.Length > i && args[i] is true;
        double userId = player.Data.Props.GetValueOrDefault("UserId") is { } u ? Convert.ToDouble(u, CultureInfo.InvariantCulture) : 0;
        switch (ev)
        {
            case "PromptGamePassPurchaseFinished": case "PromptPurchaseFinished": case "PromptBundlePurchaseFinished":
                Fire(svc, ev, player, (double)Id(1), Bool(2)); break;
            case "PromptProductPurchaseFinished":
                Fire(svc, ev, userId, (double)Id(1), Bool(2)); break;
            case "PromptPremiumPurchaseFinished":
                Fire(svc, ev); break;
            case "ClientPurchaseSuccess":
                Fire(svc, ev, args.Length > 0 ? args[0] as string ?? "" : "", userId, (double)Id(2)); break;
            default: return;
        }
        DrainEvents();
    });

    // A player's chat message, before it is delivered. As on Roblox: Player.Chatted fires for every message, and a message
    // whose first word is an enabled TextChatCommand's alias (the defaults such as /e, or a game's own) fires that command's
    // Triggered(originTextSource, text) and is not delivered to anyone. deliver(true) = broadcast it.
    public void ClientChat(byte peer, string text, uint textSourceId, Action<bool> deliver) => Post(() =>
    {
        bool command = false;
        try { command = OnClientChat(peer, text, textSourceId); }
        catch (Exception ex) { Log.Warn($"ScriptRuntime: chat hook error: {ex.Message}"); }
        finally { deliver(!command); }
    });

    bool OnClientChat(byte peer, string text, uint textSourceId)
    {
        var player = _peers.TryGetValue(peer, out var pj) ? _insts.GetValueOrDefault(pj.PlayerId) : null;
        string first = text.TrimStart().Split(' ', 2)[0];
        SInst? command = null;
        if (first.Length > 0 && Service("TextChatService") is { } tcs)
            command = Descendants(tcs).FirstOrDefault(x => x.ClassName == "TextChatCommand" && !x.Destroyed
                && !(x.Data.Props.TryGetValue("Enabled", out var en) && en is false)
                && (Alias(x, "PrimaryAlias") || Alias(x, "SecondaryAlias")));
        bool Alias(SInst cmd, string prop) =>
            cmd.Data.Props.TryGetValue(prop, out var a) && a is string s && s.Length > 0 && string.Equals(s, first, StringComparison.OrdinalIgnoreCase);

        if (player is not null) Fire(player, "Chatted", text, null);
        if (command is not null) Fire(command, "Triggered", _insts.GetValueOrDefault(textSourceId), text);
        DrainEvents();
        return command is not null;
    }

    public void ClientHumanoid(byte peer, (byte, uint) humanoid, string action, (byte, uint) tool) =>
        Post(() =>
        {
            if (Early(peer, () => ClientHumanoid(peer, humanoid, action, tool))) return;
            var hum = ResolveRef(peer, humanoid);
            if (hum is null || !_peers.TryGetValue(peer, out var pj)) return;
            var player = _insts.GetValueOrDefault(pj.PlayerId);
            if (player is null) return;
            Enqueue("humanoid", hum.Id, action, player, action == "ServerEquipTool" ? ResolveRef(peer, tool) : null);
            DrainEvents();
        });

    public void ClientSeat(byte peer, (byte, uint) seat, bool create, (byte, uint) humanoid) =>
        Post(() => OnClientSeat(peer, seat, create, humanoid));

    void OnClientSeat(byte peer, (byte, uint) seatRef, bool create, (byte, uint) humanoidRef)
    {
        if (Early(peer, () => OnClientSeat(peer, seatRef, create, humanoidRef))) return;
        var seat = ResolveRef(peer, seatRef);
        if (seat is null || !_peers.TryGetValue(peer, out var pj)) return;
        var player = _insts.GetValueOrDefault(pj.PlayerId);
        if (player is null) return;
                                                                                                                                       
        Enqueue("seat", seat.Id, create ? "create" : "destroy", player, create ? ResolveRef(peer, humanoidRef) : null);
        DrainEvents();
    }

    public void ClientSetProp(byte peer, (byte, uint) inst, string prop, object? value) =>
        Post(() => OnClientSetProp(peer, inst, prop, value));

    SInst? ResolveRef(byte peer, (byte Scope, uint Id) r)
    {
        if (r.Scope == 0) return null;
        if (r.Scope == 1)
        {
            uint id = r.Id;
            if (_peers.TryGetValue(peer, out var pj)) id = pj.Rep.MapPeerToCanonicalId(id);
            return _insts.GetValueOrDefault(id);
        }
        return _clientRefs.TryGetValue((peer, r.Scope, r.Id), out var rid) ? _insts.GetValueOrDefault(rid) : null;
    }

                                                                                                               
                                                              
    readonly Dictionary<byte, List<Action>> _early = new();

    bool Early(byte peer, Action again)
    {
        if (_peers.ContainsKey(peer)) return false;
        if (!_early.TryGetValue(peer, out var held)) _early[peer] = held = new List<Action>();
        if (held.Count < 500) held.Add(again);
        return true;
    }

                                                                                                                      
                                                                                                
    public void Observed(byte observer, uint playerId, uint characterId) => Post(() =>
    {
        if (!_peers.ContainsKey(observer)) return;
        if (_insts.GetValueOrDefault(playerId) is { } player)
        {
            player.KnownBy.Add(observer);
            foreach (var child in player.Children.Where(c => c.OwnerPeer == 0).ToList()) ReplicateSubtree(child, observer);
        }
        if (_insts.GetValueOrDefault(characterId) is { } character) Share(character, observer);
    });

    void Share(SInst x, byte observer)
    {
        if (x.OwnerPeer == 0) { ReplicateSubtree(x, observer); return; }
        x.KnownBy.Add(observer);
        foreach (var child in x.Children.ToList()) Share(child, observer);
    }

    void OnPlayerJoined(PlayerJoinData data)
    {
        byte peer = data.PeerId;
        _peers[peer] = data;
                                                                                                                        
        ReleaseScriptsSoon(peer);

                                                          
        foreach (var svc in _services.Values) if (IsReplicatedService(svc)) svc.KnownBy.Add(peer);
        var toSend = new List<SInst>();
        void Mark(SInst x)
        {
            foreach (var c in x.Children)
            {
                if (c.OwnerPeer != 0 || !CanReplicate(c) || !x.KnownBy.Contains(peer)) continue;
                if (c.IsWorldPlace ? data.Rep.MapCanonicalToPeerId(c.Id) != 0 : c.IsPlace)
                {
                    c.KnownBy.Add(peer);
                    Mark(c);
                }
                else toSend.Add(c);
            }
        }
        foreach (var svc in _services.Values) if (svc.KnownBy.Contains(peer)) Mark(svc);

                                     
        RegisterOwn(peer, data.Instances, data.CharId, data.HrpId);
        SInst? player = _insts.GetValueOrDefault(data.PlayerId), character = _insts.GetValueOrDefault(data.CharId);

                                                                
        foreach (var tmpl in _insts.Values.Where(i => i.ClassName == "Script" && i.IsPlace).ToList())
        {
            if (tmpl.Parent is null || !data.BackpackCloneMap.TryGetValue(tmpl.Parent.Id, out uint cloneParent)) continue;
            var target = _insts.GetValueOrDefault(cloneParent);
            if (target is null) continue;
            var copy = CloneTree(tmpl);
            Attach(copy, target);
        }

        foreach (var x in toSend) ReplicateSubtree(x, peer);
        var justSent = new HashSet<SInst>();
        void Note(SInst x) { justSent.Add(x); foreach (var c in x.Children) Note(c); }
        foreach (var x in toSend) Note(x);
        SendJoinState(peer, justSent);
        if (player is not null)
        {
            AssignTeam(player);
            StartScriptsIn(player);
            var players = Service("Players");
            if (players is not null)
            {
                Fire(players, "PlayerAdded", player);
                Fire(players, "ChildAdded", player);
            }
            if (character is not null)
            {
                StartScriptsIn(character);
                // Roblox spawns the character once the PlayerAdded handlers have run: Player.Character is nil inside them and the
                // CharacterAdded they connect fires afterwards. Firing it in the same step reached no handler (none were connected
                // yet), so the usual PlayerAdded -> CharacterAdded setup (ragdolls, team colors, tools, stats) never ran for the first spawn.
                var spawned = (player, character);
                _characterPending.Add(player.Id);
                _timers.Add((_clock.Elapsed.TotalSeconds + 0.1, () =>
                {
                    _characterPending.Remove(spawned.player.Id);
                    if (spawned.player.Destroyed || spawned.character.Destroyed) return;
                    Fire(spawned.player, "CharacterAdded", spawned.character);
                    Fire(spawned.player, "CharacterAppearanceLoaded", spawned.character);
                }));
            }
        }
        SendGroupDetails(peer);
        Log.Info($"ScriptRuntime: player joined (peer {peer}, {data.Instances.Count} own instances, {toSend.Count} script-made instances sent)");
        if (_early.Remove(peer, out var held))
        {
            DrainEvents();                                                           
            Log.Info($"ScriptRuntime: delivering {held.Count} early client message(s) of peer {peer}");
            foreach (var send in held) send();
        }
    }

                                                                                                               
                                                                                                                                 
    void SendGroupDetails(byte newPeer)
    {
        var remote = _insts.Values.FirstOrDefault(i => i.ClassName == "RemoteEvent" && i.Name == "NewPlayerGroupDetails"
            && i.Parent?.ClassName == "RobloxReplicatedStorage");
        if (remote is null || !_peers.TryGetValue(newPeer, out var joined) || joined.Rep.UserId is not long newUser) return;
        var all = new Dictionary<object, object?>();
        foreach (var pj in _peers.Values)
            if (pj.Rep.UserId is long uid) all[uid.ToString(CultureInfo.InvariantCulture)] = PlayerFlags.GroupDetails(PlayerFlags.Get(uid));
        WriteRemoteEvent(remote, newPeer, "OnClientEvent", w => WriteTuple(w, newPeer, [all]));
        var mine = new Dictionary<object, object?> { [newUser.ToString(CultureInfo.InvariantCulture)] = PlayerFlags.GroupDetails(PlayerFlags.Get(newUser)) };
        foreach (var peer in _peers.Keys)
            if (peer != newPeer) WriteRemoteEvent(remote, peer, "OnClientEvent", w => WriteTuple(w, peer, [mine]));
        SendProfileSettings(newPeer, newUser);
    }

    // Newer CoreScripts (0.750, the web client) look up a player's profile settings before any player list icon
    // (admin, intern, star, place owner) and wait until the server sends them, so every player gets them once.
    void SendProfileSettings(byte newPeer, long newUser)
    {
        var remote = _insts.Values.FirstOrDefault(i => i.ClassName == "RemoteEvent" && i.Name == "SendPlayerProfileSettings"
            && i.Parent?.ClassName == "RobloxReplicatedStorage");
        if (remote is null) return;
        static Dictionary<object, object?> Settings() => new() { ["isInExperienceNameEnabled"] = false };
        foreach (var pj in _peers.Values)
            if (pj.Rep.UserId is long uid)
            {
                var id = uid.ToString(CultureInfo.InvariantCulture);
                WriteRemoteEvent(remote, newPeer, "OnClientEvent", w => WriteTuple(w, newPeer, [id, Settings()]));
            }
        var mine = newUser.ToString(CultureInfo.InvariantCulture);
        foreach (var peer in _peers.Keys)
            if (peer != newPeer) WriteRemoteEvent(remote, peer, "OnClientEvent", w => WriteTuple(w, peer, [mine, Settings()]));
    }

    static readonly Dictionary<string, CFrameVal> R6Offsets = new(StringComparer.Ordinal)
    {
        ["HumanoidRootPart"] = new(0, 0, 0), ["Torso"] = new(0, 0, 0), ["Head"] = new(0, 1.5f, 0),
        ["Left Arm"] = new(-1.5f, 0, 0), ["Right Arm"] = new(1.5f, 0, 0),
        ["Left Leg"] = new(-0.5f, -2, 0), ["Right Leg"] = new(0.5f, -2, 0),
    };

    void RegisterOwn(byte peer, List<WorldInstance> instances, uint charId, uint hrpId)
    {
        var hrpAt = instances.FirstOrDefault(i => i.Id == hrpId)?.Props.GetValueOrDefault("CFrame") as CFrameVal;
        foreach (var wi in instances)
        {
            var x = new SInst { Id = wi.Id, ClassName = wi.ClassName, Data = wi, OwnerPeer = peer, WireId = wi.Id };
            x.KnownBy.Add(peer);
            _insts[x.Id] = x;
            var parent = _insts.GetValueOrDefault(wi.ParentId);
            if (parent is not null) { x.Parent = parent; parent.Children.Add(x); }
            if (IsBasePart(x) && wi.ParentId == charId)
            {
                                                                                                      
                if (R6Offsets.TryGetValue(x.Name, out var off)) { x.CharHrp = hrpId; x.CharOffset = off; }
                else if (hrpAt is not null && wi.Props.GetValueOrDefault("CFrame") is CFrameVal at)
                {
                    x.CharHrp = hrpId;
                    x.CharOffset = RyzonRCC.Protocol.R15Rig.Mul(RyzonRCC.Protocol.R15Rig.Inverse(hrpAt), at);
                }
            }
        }
    }

    void OnCharacterRespawned(byte peer, uint oldCharId, uint charId, uint hrpId, List<WorldInstance> instances)
    {
        if (!_peers.TryGetValue(peer, out var pj)) return;
        var player = _insts.GetValueOrDefault(pj.PlayerId);
        var old = _insts.GetValueOrDefault(oldCharId);
        if (old is not null)
        {
            if (player is not null) Fire(player, "CharacterRemoving", old);
                                                                              
            foreach (var p in old.KnownBy.ToArray()) if (p != peer) WriteDelete(old, p);
            DestroyQuiet(old);
        }
        pj.CharId = charId;
        pj.HrpId = hrpId;
        RegisterOwn(peer, instances, charId, hrpId);
        var character = _insts.GetValueOrDefault(charId);
        if (player is null || character is null) return;
        player.Data.Props["Character"] = charId;
        StartScriptsIn(character);
        Fire(player, "CharacterAdded", character);
        Fire(player, "CharacterAppearanceLoaded", character);
        SendJoinState(peer, new HashSet<SInst>(_insts.Values.Where(i => !(i.OwnerPeer == peer && IsAncestorOf(character, i)))));
        ReleaseScriptsSoon(peer);
    }

    void OnPlayerLeft(byte peer)
    {
        _early.Remove(peer);
        if (!_peers.Remove(peer, out var data)) return;
        _out.Remove(peer);
        _outParts.Remove(peer);
        _outPartBytes.Remove(peer);
        _pendingNew.Remove(peer);
        var player = _insts.GetValueOrDefault(data.PlayerId);
        var players = Service("Players");
        if (player is not null && players is not null) Fire(players, "PlayerRemoving", player);
        DrainEvents();                                                                                  
        foreach (var x in _insts.Values.Where(i => i.OwnerPeer == peer).ToList())
        {
            if (x.Parent is not null && x.Parent.OwnerPeer != peer) Detach(x);
        }
        foreach (var x in _insts.Values.Where(i => i.OwnerPeer == peer).ToList()) DestroyQuiet(x);
        foreach (var x in _insts.Values) x.KnownBy.Remove(peer);
        foreach (var k in _clientRefs.Keys.Where(k => k.Peer == peer).ToList()) _clientRefs.Remove(k);
    }

    void OnClientSetParent(byte peer, (byte, uint) instRef, (byte, uint) parentRef)
    {
        var x = ResolveRef(peer, instRef);
        var p = ResolveRef(peer, parentRef);
        if (x is null) { Log.Warn($"ScriptRuntime: client reparent of unknown ref {instRef}"); return; }
        if (!ClientMayReparent(peer, x, p)) { Log.Warn($"ScriptRuntime: peer {peer} may not move {x.ClassName} {x.Name}"); return; }
        var old = x.Parent;
        try { SetParent(x, p, fromPeer: peer); }
        catch (Exception ex) { Log.Warn($"ScriptRuntime: client reparent of {x.Name} rejected: {ex.Message}"); return; }
        if (x.ClassName == "Tool")
        {
            Log.Info($"ScriptRuntime: {x.Name} {(p is not null && IsCharacterModel(p) ? "equipped" : "unequipped")} by peer {peer}");
            if (old is not null && IsCharacterModel(old)) Fire(x, "Unequipped");
            if (p is not null && IsCharacterModel(p)) Fire(x, "Equipped", null);
        }
    }

    // FilteringEnabled: a client moves only what it owns. The one server object it may move is a Tool between its own
    // Backpack and character (equipping a tool a server script handed out), or from its character into Workspace when
    // the tool can be dropped. Anything else (the map, other players, server folders) stays where the server put it.
    bool ClientMayReparent(byte peer, SInst x, SInst? to)
    {
        if (x.OwnerPeer == peer) return true;
        if (x.OwnerPeer != 0 || x.ClassName is not ("Tool" or "HopperBin")) return false;
        if (!_peers.TryGetValue(peer, out var data) || _insts.GetValueOrDefault(data.PlayerId) is not { } player) return false;
        var backpack = player.Children.FirstOrDefault(c => c.ClassName == "Backpack");
        var character = player.Data.Props.GetValueOrDefault("Character") is uint cid ? _insts.GetValueOrDefault(cid) : null;
        character ??= _insts.GetValueOrDefault(data.CharId);
        bool Mine(SInst? s) => s is not null && (s == backpack || s == character);
        if (!Mine(x.Parent)) return false;
        if (Mine(to)) return true;
        return to?.ClassName == "Workspace" && x.Parent == character && GetBool(x, "CanBeDropped", true);
    }

    void OnClientNewInstance(byte peer, (byte Scope, uint Id) r, string className, Dictionary<string, object?> props, (byte, uint) parentRef)
    {
        var wi = new WorldInstance { Id = _nextId++, ClassName = className };
        foreach (var (k, v) in props)
        {
            if (v is ValueTuple<byte, uint> rr) wi.Props[k] = ResolveRef(peer, rr)?.Id ?? 0u;
            else if (v is not null) wi.Props[k] = v;
        }
        var x = new SInst { Id = wi.Id, ClassName = className, Data = wi, OwnerPeer = peer, WireScope = r.Scope, WireId = r.Id };
        x.KnownBy.Add(peer);
        _insts[x.Id] = x;
        _clientRefs[(peer, r.Scope, r.Id)] = x.Id;
        var parent = ResolveRef(peer, parentRef);
        if (parent is not null) Attach(x, parent);
    }

    void OnClientDelete(byte peer, (byte, uint) r)
    {
        var x = ResolveRef(peer, r);
        if (x is null || x.OwnerPeer != peer) return;
        Destroy(x, fromPeer: peer);
    }

    void OnClientSetProp(byte peer, (byte, uint) r, string prop, object? value)
    {
        var x = ResolveRef(peer, r);
        if (x is null || x.OwnerPeer != peer || value is null) return;
        if (value is ValueTuple<byte, uint>) return;
        if (x.ClassName == "Humanoid" && prop == "Health_XML")
        {
            float old = GetFloat(x, "Health_XML", 100);
            float h = (float)Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture);
            x.Data.Props[prop] = h;
            if (h != old) Fire(x, "HealthChanged", (double)h);
            if (old > 0 && h <= 0) Fire(x, "Died");
            return;
        }
        x.Data.Props[prop] = value;
    }

    void OnClientRemoteEvent(byte peer, (byte, uint) remoteRef, object?[] args)
    {
        if (Early(peer, () => OnClientRemoteEvent(peer, remoteRef, args))) return;
        var remote = ResolveRef(peer, remoteRef);
        if (remote is null) { Log.Warn($"ScriptRuntime: RemoteEvent from peer {peer} on unknown ref {remoteRef}"); return; }
        if (!_peers.TryGetValue(peer, out var pj)) return;
        var player = _insts.GetValueOrDefault(pj.PlayerId);
        var vals = args.Select(a => FromWire(peer, a)).ToArray();
        if (remote.Name == PlayerScriptsBuilder.ToolBridgeRemoteName && remote.OwnerPeer == peer)
        {
            if (vals.Length >= 2 && vals[0] is SInst tool && vals[1] is string what)
            {
                if (vals.Length >= 3 && vals[2] is Vec3Val hit && tool.Parent is not null)
                {
                    var hum = tool.Parent.Children.FirstOrDefault(c => c.ClassName == "Humanoid");
                    if (hum is not null) (hum.Extra ??= new())["TargetPoint"] = hit;
                }
                if (what is "Activated") Log.Info($"ScriptRuntime: {tool.Name} activated");
                if (what is "Activated" or "Deactivated") Fire(tool, what);
            }
            return;
        }
        if (remote.ClassName is "RemoteEvent" or "UnreliableRemoteEvent")
        {
            var full = new object?[vals.Length + 1];
            full[0] = player;
            Array.Copy(vals, 0, full, 1, vals.Length);
            Fire(remote, "OnServerEvent", full);
        }
    }

    void OnClientRemoteInvoke(byte peer, (byte, uint) remoteRef, int invocationId, object?[] args)
    {
        if (Early(peer, () => OnClientRemoteInvoke(peer, remoteRef, invocationId, args))) return;
        var remote = ResolveRef(peer, remoteRef);
        if (remote is null || !_peers.TryGetValue(peer, out var pj)) return;
        var vals = args.Select(a => FromWire(peer, a)).ToList();
        vals.Insert(0, (double)invocationId);
        vals.Insert(0, (double)peer);
        Enqueue("invoke", remote.Id, null, vals.Prepend(pj.PlayerId == 0 ? null : (object?)_insts.GetValueOrDefault(pj.PlayerId)).ToArray());
    }

    object? FromWire(byte peer, object? v) => v switch
    {
        ValueTuple<byte, uint> r => ResolveRef(peer, r),
        EnumWire e => new EnumVal(e.Value, _schema.EnumName(e.Id)),
        object?[] list => list.Select(item => FromWire(peer, item)).ToArray(),
        Dictionary<string, object?> table => table.ToDictionary(kv => (object)kv.Key, kv => FromWire(peer, kv.Value)),
        Dictionary<object, object?> table => table.ToDictionary(kv => kv.Key, kv => FromWire(peer, kv.Value)),
        int i => (double)i,
        long l => (double)l,
        float f => (double)f,
        _ => v,
    };
}
