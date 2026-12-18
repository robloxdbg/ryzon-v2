using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Numerics;
using System.Text;
using RyzonRCC.Transport;
using RyzonRCC.World;

namespace RyzonRCC.Protocol;

             
                                                                                
                                                                                        
                                                                                                          
              
public sealed class Replicator
{
    readonly IGamePeer _peer;
    readonly NetSchema _schema;
    readonly PlaceWorld _world;
    readonly byte _peerId;
    readonly Func<byte[], Task>? _broadcast;
    readonly ChatManager? _chat;
    readonly PhysicsWorld? _physics;
    readonly World.ServerLuau.ScriptRuntime? _runtime;
    Dictionary<uint, uint>? _cloneMapSink;
    List<WorldInstance>? _charRecord;
    byte[]? _charPacket;

    readonly ConcurrentDictionary<uint, uint> _canonicalToPeerId = new();
    readonly ConcurrentDictionary<uint, uint> _peerToCanonicalId = new();

    bool _flagsSent;
    bool _joined;
    readonly string _diagnosticConnection = Guid.NewGuid().ToString("N");
    int _admissionPending;
    readonly Website? _website;
    bool _disconnected;
    bool _physicsReady;
    bool _physicsLogged;
    int _physicsCount;
    // Movement counters, logged every 30 s per player: packets in, character updates accepted, physics packets out.
    int _physIn, _physAccepted, _physOut;
    long _physLoggedAt = Environment.TickCount64;
    uint _nextDynamicId;
    uint _hrpId;
                    
    JoinInfo? _joinInfo;
    uint _playerId, _backpackId, _charId, _humId;
    readonly HashSet<uint> _toolsInCharacter = new();
    int _respawnPending;                    
    uint _generalTextSourceId;
    uint _systemTextSourceId;

    public long? UserId { get; private set; }
    // Set by Program: runs when an account is admitted, before its join is replicated.
    public static Func<Replicator, Task>? Admitted;

    // Drops this client because the same account joined again.
    public async Task KickAsync()
    {
        try { await _peer.SendReliableOrderedAsync(new byte[] { RakNetPeer.IdDisconnectionNotification }); }
        catch (Exception e) { Log.Warn($"[{_peer.EndPoint}] kick notice failed: {e.Message}"); }
        OnDisconnected();
    }
    public string? UserName { get; private set; }
    public bool MarkerAcked { get; private set; }
    public byte PeerId => _peerId;
    public bool PhysicsReady => _physicsReady && !_disconnected;
    public bool IsDisconnected => _disconnected;
    public bool IsAdmitted => _joined && !_disconnected && !_peer.Disconnected;

                                                                                                                   

    public void Observe(uint playerId, uint characterId) => _runtime?.Observed(_peerId, playerId, characterId);

    byte[] OtherPlayerPacket(JoinInfo info, uint playerId)
    {
        var w = new NetWriter(256);
        w.WriteU8(0x83);
        EmitNewInstance(w, playerId, _schema.Get("Player"), _world.ServiceIds["Players"], null, [
            ("AccountAgeReplicate", info.AccountAge),
            ("DisplayName", info.DisplayName),
            ("HasVerifiedBadge", PlayerFlags.Get(info.UserId)?.Verified ?? false),
            ("MembershipTypeReplicate", PlayerFlags.Get(info.UserId)?.MembershipType ?? 0),
            ("Neutral", true),
            ("UserId", info.UserId),
            ("userId", info.UserId),
            ("Name", info.UserName),
        ]);
        w.WriteU8(0x00);
        return w.ToArray();
    }

    byte[] SetCharacterPacket(uint playerId, uint charId)
    {
        var w = new NetWriter(32);
        w.WriteU8(0x83);
        w.WriteU8(0x03);
        w.WriteRef(playerId);
        w.WriteU16LE(_schema.Get("Player").PropByName["Character"].GlobalIndex);
        w.WriteU8(0);
        w.WriteRef(charId);
        w.WriteU8(0x00);
        return w.ToArray();
    }

    static byte[] DeletePacket(uint id)
    {
        var w = new NetWriter(16);
        w.WriteU8(0x83);
        w.WriteU8(0x01);
        w.WriteRef(id);
        w.WriteU8(0x00);
        return w.ToArray();
    }

    public Replicator(
        IGamePeer peer, NetSchema schema, PlaceWorld world, byte peerId,
        Func<byte[], Task>? broadcast = null, ChatManager? chat = null, PhysicsWorld? physics = null,
        World.ServerLuau.ScriptRuntime? runtime = null, Website? website = null)
    {
        _peer = peer;
        _schema = schema;
        _world = world;
        _peerId = peerId;
        _broadcast = broadcast;
        _chat = chat;
        _physics = physics;
        _runtime = runtime;
        _website = website;
        _nextDynamicId = 0x400000u + (uint)peerId * 0x10000u;
        Log.Join("transport_session_created", _diagnosticConnection, _peerId);
    }

    public void OnDisconnected()
    {
        if (_disconnected) return;
        _disconnected = true;
        Log.Join("disconnected", _diagnosticConnection, _peerId, _joined ? "previously_admitted" : "not_admitted");
        if (Interlocked.Exchange(ref _voiceConnection, null) is { } vc)
        {
            Voice.Server?.Leave(vc);
            if (_userIdForVoice is long vu) Voice.ConnectionByUser.TryRemove(new KeyValuePair<long, string>(vu, vc));
        }
        _physicsReady = false;
        _physics?.UnregisterPeer(_peerId);
        _ = Roster.LeaveAsync(this, DeletePacket);
        _runtime?.PlayerLeft(_peerId);
        if (_chat is not null)
            _ = _chat.UnregisterAsync(_peerId);
    }

    public uint MapCanonicalToPeerId(uint canonicalId) =>
        _canonicalToPeerId.TryGetValue(canonicalId, out uint peerId) ? peerId
        : canonicalId >= 0x20000000u ? canonicalId : 0u;                                                       

                                                                                                                  
    // Instances this player got in its join data (by their own ids), so server scripts never send them again as new.
    public HashSet<uint> JoinSentIds { get; } = new();

    public Task SendRawAsync(byte[] pkt) => !IsAdmitted ? Task.CompletedTask : _peer.SendReliableOrderedAsync(pkt, channel: 0);

    public uint MapPeerToCanonicalId(uint peerPartId) =>
        _peerToCanonicalId.TryGetValue(peerPartId, out uint canonicalId) ? canonicalId : peerPartId;

    public async Task SendPhysicsTickAsync()
    {
        if (!PhysicsReady || _physics is null) return;
        await SendGameTimeAsync();
        var packets = _physics.BuildServerPacketsForPeer(_peerId, MapCanonicalToPeerId);
        for (int i = 0; i < packets.Count; i++)
            await _peer.SendUnreliableAsync(packets[i]);
        _physOut += packets.Count;
        if (Environment.TickCount64 - _physLoggedAt >= 30_000)
        {
            _physLoggedAt = Environment.TickCount64;
            Log.Info($"[{_peer.EndPoint}] movement (30 s): {Interlocked.Exchange(ref _physIn, 0)} physics packets in, {Interlocked.Exchange(ref _physAccepted, 0)} updates accepted, " +
                $"{_physOut} out, character at {_physics.GetPeerCharacterPosition(_peerId)?.ToString() ?? "none"}{(_peer is RnaPeer web ? $", {web.QueuedKB} KB queued" : "")}");
            _physOut = 0;
        }
    }

    // Real servers keep Workspace.DistributedGameTime moving. The client times things
    // such as chat bubbles against it, so without updates they never expire.
    static readonly System.Diagnostics.Stopwatch GameClock = System.Diagnostics.Stopwatch.StartNew();
    long _lastGameTimeMs = long.MinValue / 2;

    async Task SendGameTimeAsync()
    {
        long nowMs = GameClock.ElapsedMilliseconds;
        if (nowMs - _lastGameTimeMs < 1000) return;
        _lastGameTimeMs = nowMs;
        if (!_world.ServiceIds.TryGetValue("Workspace", out uint wsId) || !_schema.TryGet("Workspace", out var ws)
            || !ws.PropByName.TryGetValue("DistributedGameTime", out var dgt)) return;
        var w = new NetWriter(24);
        w.WriteU8(0x83);
        w.WriteU8(0x03);
        w.WriteRef(wsId);
        w.WriteU16LE(dgt.GlobalIndex);
        w.WriteU8(0);
        WriteTypedValue(w, dgt.Type, nowMs / 1000.0);
        w.WriteU8(0x00);
        await _peer.SendReliableOrderedAsync(w.ToArray(), channel: 0);
    }

    public async Task SendOwnershipChangeAsync(PhysicsWorld.OwnershipChange change)
    {
        if (!PhysicsReady) return;
        uint peerPartId = MapCanonicalToPeerId(change.CanonicalPartId);
        if (peerPartId == 0) return;
        var pkt = PhysicsCodec.BuildNetworkOwnerPacket(_schema, change.ClassName, peerPartId, change.NewOwnerPeerId);
        if (pkt is not null)
            await _peer.SendReliableOrderedAsync(pkt, channel: 0);
    }

    uint AllocDynamicId() => _nextDynamicId++;

    
    
    async Task<bool> TicketOkAsync(JoinInfo info, CancellationToken cancellationToken)
    {
        if (_website is null) return false;
        if (info.ClientTicket is { Length: 40 } direct && await _website.VerifyTicketAsync(info.UserId, direct, cancellationToken)) return true;
        var endpoint = _peer.EndPoint?.ToString() ?? "";
        var ip = endpoint.StartsWith('[') && endpoint.IndexOf(']') > 0 ? endpoint[1..endpoint.IndexOf(']')] : endpoint.Contains(':') ? endpoint[..endpoint.LastIndexOf(':')] : endpoint;
        if (await _website.VerifyJoinAsync(info.UserId, ip, cancellationToken)) { Log.Info($"[{_peer.EndPoint}] admitted by the join the website handed out (no readable ticket in the join data)"); return true; }
        return false;
    }

    JoinInfo? _pendingJoin;
    string? _submittedTicket;

    // 0x8A: [id][user id, zigzag varint][ticket length, varint][ticket] (then the client's hashes and platform).
    static string? ParseSubmittedTicket(byte[] msg)
    {
        int pos = 1;
        bool Varint(out ulong v)
        {
            v = 0;
            for (int shift = 0; shift < 64 && pos < msg.Length; shift += 7)
            {
                byte b = msg[pos++];
                v |= (ulong)(b & 0x7f) << shift;
                if ((b & 0x80) == 0) return true;
            }
            return false;
        }
        if (!Varint(out _) || !Varint(out var len) || len > 4096 || pos + (int)len > msg.Length) return null;
        return Encoding.UTF8.GetString(msg, pos, (int)len);
    }

    async Task AdmitAsync(JoinInfo info, CancellationToken cancellationToken)
    {
        if (Interlocked.CompareExchange(ref _admissionPending, 1, 0) != 0) return;
        try
        {
            if (_joined || _disconnected || _peer.Disconnected) return;
            if (!await TicketOkAsync(info, cancellationToken))
            {
                
                Log.Warn($"[{_peer.EndPoint}] Admission rejected: user {info.UserId}, ClientTicket {(info.ClientTicket is null ? "missing" : "length " + info.ClientTicket.Length)}, website {(_website is null ? "none" : "set")}");
                Log.Join("ticket_rejected", _diagnosticConnection, _peerId, "verification_failed");
                return;
            }
            if (cancellationToken.IsCancellationRequested || _disconnected || _peer.Disconnected) return;
            _joined = true;
        }
        finally { Interlocked.Exchange(ref _admissionPending, 0); }
        UserId = info.UserId;
        UserName = info.UserName;
        Log.Info("Join ticket accepted");
        Log.Join("player_admitted", _diagnosticConnection, _peerId);
        _ = Task.Run(async () =>
        {
            try {
                if (Admitted is { } admitted) await admitted(this);
                await SendFullJoinAsync(info);
                Log.Join("join_replication_sent", _diagnosticConnection, _peerId);
            }
            catch (Exception ex) {
                Log.Join("join_replication_failed", _diagnosticConnection, _peerId);
                Log.Warn($"[{_peer.EndPoint}] SendFullJoinAsync error: {ex}");
            }
        });
    }

    public async Task OnAppMessageAsync(byte[] msg, CancellationToken cancellationToken = default)
    {
        if (msg.Length > 0 && msg[0] != 0x1b && msg[0] != 0x15) _peer.Trace("<-", msg);
        if (msg.Length == 0 || cancellationToken.IsCancellationRequested || _disconnected || _peer.Disconnected) return;
        byte id = msg[0];
        if (id is not (0x1b or 0x90) && DebugFlags.On("RYZON_DUMP_PACKETS"))
            Log.Info($"[{_peer.EndPoint}] <- RAW {Convert.ToHexString(msg.AsSpan(0, Math.Min(msg.Length, 300)))}");

        switch (id)
        {
            case RakNetPeer.IdNewIncomingConnection:
            {
                if (!_flagsSent)
                {
                    _flagsSent = true;
                    Log.Join("transport_connected", _diagnosticConnection, _peerId);
                    await SendServerFlags93Async();
                }
                break;
            }
            case 0x90:
            {
                if (_joined) return;
                var info = TicketDecrypt.ParsePacket90(msg);
                if (info is null)
                {
                    Log.Warn($"[{_peer.EndPoint}] Failed to decrypt/parse 0x90 ticket (len={msg.Length})");
                    Log.Join("ticket_rejected", _diagnosticConnection, _peerId, "parse_failed");
                    return;
                }
                // The web client sends the join ticket in its own packet (0x8A) right after this one (its JSON has none:
                // ClientJoinData there is launch data, not a ticket).
                if (_peer is RnaPeer)
                {
                    if (_submittedTicket is null) { _pendingJoin = info; return; }
                    info = info with { ClientTicket = _submittedTicket };
                }
                await AdmitAsync(info, cancellationToken);
                break;
            }
            case 0x8a when _peer is RnaPeer:
            {
                if (_joined || ParseSubmittedTicket(msg) is not { } ticket) return;
                _submittedTicket = ticket;
                if (Interlocked.Exchange(ref _pendingJoin, null) is { } pending)
                    await AdmitAsync(pending with { ClientTicket = ticket }, cancellationToken);
                break;
            }
            case 0x83:                              
            {
                if (!_joined || _disconnected) return;
                HandleClientReplicData(msg);
                break;
            }
            case 0x1b:                                 
            {
                if (!_joined) return;
                if (!_physicsLogged)
                {
                    _physicsLogged = true;
                    Log.Join("client_physics_received", _diagnosticConnection, _peerId);
                    Log.Info($"[{_peer.EndPoint}] *** CLIENT LIVE PHYSICS ACTIVE (0x1b len={msg.Length}) ***");
                }
                if (_physics is not null)
                {
                    var (accepted, fell, died) = _physics.ApplyClientPhysicsPacket(_peerId, msg, MapPeerToCanonicalId);
                    Interlocked.Increment(ref _physIn); Interlocked.Add(ref _physAccepted, accepted);
                    if (died && _humId != 0 && Volatile.Read(ref _respawnPending) == 0)
                    {
                        Log.Info($"[{_peer.EndPoint}] character died (humanoid state Dead)");
                        _runtime?.ClientSetProp(_peerId, ((byte)1, _humId), "Health_XML", 0f);
                        ScheduleRespawn();
                    }
                    if (fell && _hrpId != 0 && _humId != 0 && Volatile.Read(ref _respawnPending) == 0)
                    {
                                                                                                                         
                                                                                               
                        Log.Info($"[{_peer.EndPoint}] character fell below FallenPartsDestroyHeight -> dies");
                        await SendHumanoidHealthAsync(0f);
                        _runtime?.ClientSetProp(_peerId, ((byte)1, _humId), "Health_XML", 0f);
                        ScheduleRespawn();
                    }
                    if (DebugFlags.On("RYZON_DEBUG_PHYSICS"))
                    {
                        _physicsCount++;
                        if (_physicsCount <= 3 || _physicsCount % 30 == 0)
                        {
                            var cpos = _physics.GetPeerCharacterPosition(_peerId);
                            Log.Info($"[{_peer.EndPoint}] PHYS #{_physicsCount} len={msg.Length} accepted={accepted} pos={cpos}");
                        }
                    }
                }
                break;
            }
            case 0x86:                      
            {
                if (!_joined) return;
                _physics?.ApplyClientTouchesPacket(_peerId, msg, MapPeerToCanonicalId);
                break;
            }
            case 0x85:
            case 0x8a:
            case 0x8f:
            case 0x92:
            case 0xa2:
            case 0xa3:
            case 0xa4:
            case 0xa7:
                                                                                                                       
                if (_seenIgnored.Add(id))
                    Log.Info($"[{_peer.EndPoint}] <- 0x{id:x2} ({msg.Length}B) {Convert.ToHexString(msg.AsSpan(1, Math.Min(msg.Length - 1, 96)))} \"{new string(msg.Skip(1).Take(96).Select(b => b is >= 32 and < 127 ? (char)b : (char)46).ToArray())}\"");
                break;
            case RakNetPeer.IdDisconnectionNotification:
            {
                Log.Info($"[{_peer.EndPoint}] Player {UserName ?? "?"} disconnected");
                OnDisconnected();
                break;
            }
            default:
            {
                Log.Info($"[{_peer.EndPoint}] <- unhandled app id=0x{id:x2} len={msg.Length}");
                break;
            }
        }
    }

    void HandleClientReplicData(byte[] msg)
    {
        if (msg.Length < 2) return;
        var r = new NetReader(msg, 1);
        try
        {
            while (r.Remaining > 0)
            {
                int subStart = r.Pos;
                byte sub = r.ReadU8();
                if (sub == 0x00) break;

                if (sub == 0x01 && r.Remaining >= 1)
                {
                    var del = r.ReadRef();                              
                    _runtime?.ClientDelete(_peerId, del);
                }
                else if (sub == 0x02 && r.Remaining >= 3)
                {
                                                                                                       
                    var newRef = r.ReadRef();
                    ushort classId = r.ReadU16LE();
                    if (!_schema.TryGetById(classId, out var ncls))
                    {
                        Log.Warn($"[{_peer.EndPoint}] <- 0x83 NewInstance unknown classId={classId}");
                        break;
                    }
                    var props = new Dictionary<string, object?>(StringComparer.Ordinal);
                    for (int section = 0; section < 2; section++)
                    {
                        while (true)
                        {
                            byte li = r.ReadU8();
                            if (li == 0xFF) break;
                            var np = ncls.Props[li];
                            props[np.Name] = r.ReadTypedValue(np.Type);
                        }
                    }
                    var newParent = r.ReadRef();
                    _runtime?.ClientNewInstance(_peerId, newRef, ncls.Name, props, newParent);
                }
                else if (sub == 0x03 && r.Remaining >= 3)
                {
                    var target = r.ReadRef();
                    ushort propId = r.ReadU16LE();
                    _ = r.ReadU8();                                            
                    if (propId == _schema.ParentPropId)
                    {
                        var parentRef = r.ReadRef();
                        if (target.Item1 == 1)
                        {
                            if (parentRef.Item1 == 1 && parentRef.Item2 == _charId) _toolsInCharacter.Add(target.Item2);
                            else _toolsInCharacter.Remove(target.Item2);
                        }
                        _runtime?.ClientSetParent(_peerId, target, parentRef);
                        continue;
                    }
                    if (!_schema.TryGetProp(propId, out var sp))
                    {
                        Log.Warn($"[{_peer.EndPoint}] <- 0x83 Property unknown propId={propId} raw={Convert.ToHexString(msg)}");
                        break;
                    }
                    var pv = r.ReadTypedValue(sp.Type);
                    if (target.Item1 == 1 && target.Item2 == _humId && _humId != 0 && IsDeathUpdate(sp.Name, pv))
                    {
                        Log.Info($"[{_peer.EndPoint}] character died ({sp.Name}={pv})");
                        ScheduleRespawn();
                    }
                    _runtime?.ClientSetProp(_peerId, target, sp.Name, pv);
                }
                else if (sub == 0x04 && r.Remaining >= 4)
                {
                    uint markerId = r.ReadU32LE();
                    MarkerAcked = true;
                    Log.Join("read_marker_received", _diagnosticConnection, _peerId, markerId == 1 ? "initial_marker" : "other_marker");
                    Log.Info($"[{_peer.EndPoint}] CLIENT READ MARKER id={markerId}");
                }
                else if (sub == 0x10 && r.Remaining >= 4)
                {
                    _ = r.ReadU32LE();       
                }
                else if (sub == 0x05 && r.Remaining >= 34)
                {
                    var pingData = r.ReadBytes(34);
                                                                                                                        
                                                                                                              
                    if (r.Remaining >= 4 && msg[r.Pos] != 0 && msg[r.Pos + 1] == pingData[2] && msg[r.Pos + 2] == pingData[3] && msg[r.Pos + 3] == 0)
                        _ = r.ReadBytes(4);
                                                                                      
                    uint nowMs = (uint)Environment.TickCount64;
                    var w = new NetWriter(49);
                    w.WriteU8(0x83);
                    w.WriteU8(0x06);
                    w.WriteU8(0x01);
                    w.WriteBytes(pingData.Slice(1, 8));                             
                    w.WriteBytes(pingData.Slice(9, 4));                             
                    w.WriteU32LE(nowMs);
                    w.WriteU32LE(nowMs);
                    w.WriteU32LE(nowMs);
                    w.WriteU32LE(1);
                    w.WriteU32LE(0);
                    w.WriteU32LE(0);
                    w.WriteU64LE(0);
                    w.WriteU8(pingData[33]);                           
                    w.WriteU8(0x00);                              
                    _ = _peer.SendReliableOrderedAsync(w.ToArray(), channel: 0);
                }
                else if (sub == 0x07 && r.Remaining >= 3)
                {
                    var (_, instId) = r.ReadRef();
                    ushort eventId = r.ReadU16LE();
                    if (!_schema.TryGetEvent(eventId, out var ev))
                    {
                        Log.Warn($"[{_peer.EndPoint}] <- 0x83 EventInvocation unknown eventId={eventId} inst=0x{instId:x}");
                        break;
                    }

                    var argVals = new object?[ev.Args.Count];
                    bool voiceEvent = ev.ClassName == "VoiceChatService";
                    for (int i = 0; i < ev.Args.Count; i++)
                        argVals[i] = voiceEvent && ev.Args[i].Type == PropType.String ? r.ReadStringLatin1() : r.ReadTypedValue(ev.Args[i].Type);

                    if (ev.ClassName == "Animator" && ev.Name == "OnCombinedUpdate")
                    {
                        if (DebugFlags.On("RYZON_LOG_ANIM"))
                            Log.Info($"[{_peer.EndPoint}] <- Animator.OnCombinedUpdate 0x{instId:x} raw={Convert.ToHexString(msg)}");
                        // Forward only a complete, single Animator event in its original 0.742 wire format.
                        // Re-encoding its ContentId through WriteTypedValue corrupts the packet (error 261).
                        if (_charRecord?.Any(i => i.Id == instId && i.ClassName == "Animator") == true
                            && subStart == 1 && r.Remaining == 1 && msg[^1] == 0)
                            _ = Roster.RelayAsync(this, msg);
                    }
                    else HandleClientEvent(instId, ev, argVals);
                }
                else
                {
                                                                                   
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"[{_peer.EndPoint}] HandleClientReplicData parse error at pos={r.Pos}/{msg.Length}: {ex.Message} raw={Convert.ToHexString(msg)}");
        }
    }

    void HandleClientEvent(uint instId, SchemaEvent ev, object?[] args)
    {
        if (ev.ClassName == "VoiceChatService")
        {
            Log.Info($"[{_peer.EndPoint}] voice <- client {ev.Name} ({string.Join(", ", args.Select(x => x is string t ? "string " + t.Length : x?.ToString() ?? "null"))}) connection={_voiceConnection is not null} service={_world.ServiceIds.TryGetValue("VoiceChatService", out var vl) && vl == instId} accepted={Voice.ByName.TryGetValue(ev.Name, out var ld) && ld.ClientToServer && Voice.ToJson(ld, args) is not null}");
            if (_voiceConnection is { } vc && Voice.Server is { } vb && _world.ServiceIds.TryGetValue("VoiceChatService", out var vsvc) && instId == vsvc
                && Voice.ByName.TryGetValue(ev.Name, out var vdef) && vdef.ClientToServer && vdef.Forward && Voice.ToJson(vdef, args) is { } vargs)
                vb.ClientEvent(vc, ev.Name, vargs);
            return;
        }
        if (ev.ClassName == "Animator" && ev.Name == "OnCombinedUpdate")
        {
                                                                                                                  
            if (_charRecord?.Any(i => i.Id == instId && i.ClassName == "Animator") != true) return;
            var typed = new (byte Type, object Val)[args.Length];
            for (int i = 0; i < args.Length; i++) typed[i] = (ev.Args[i].Type, args[i]!);
            _ = Roster.RelayAsync(this, BuildEventInvocationPacket(instId, ev.GlobalIndex, typed));
            return;
        }
        if (ev.ClassName == "ClickDetector" && ev.Name == "MouseActionReplicated")
        {
            _runtime?.ClientDetectorAction(_peerId, ((byte)1, instId), args.Length > 1 && args[1] is int action ? action switch
            {
                0 => "MouseClick", 1 => "MouseHoverEnter", 2 => "MouseHoverLeave", 3 => "RightMouseClick", _ => null
            } : null);
            return;
        }
        if (ev.ClassName == "Humanoid" && ev.Name is "ServerBreakJoints" or "ServerResetCharacter" or "ServerEquipTool")
        {
            if (instId != _humId || _humId == 0) return;                                     
            var tool = args.Length > 0 && args[0] is ValueTuple<byte, uint> tref ? tref : default;
            if (ev.Name != "ServerEquipTool")
            {
                Log.Info($"[{_peer.EndPoint}] character reset ({ev.Name})");
                ScheduleRespawn();
            }
            _runtime?.ClientHumanoid(_peerId, ((byte)1, instId), ev.Name, tool);
            return;
        }
        if (ev.ClassName == "Seat" && ev.Name is "RemoteCreateSeatWeld" or "RemoteDestroySeatWeld")
        {
            var humanoid = args.Length > 0 && args[0] is ValueTuple<byte, uint> href ? href : default;
            _runtime?.ClientSeat(_peerId, ((byte)1, instId), ev.Name == "RemoteCreateSeatWeld", humanoid);
            return;
        }
        if (ev.ClassName == "ProximityPrompt" && ev.Name.EndsWith("ActionReplicated", StringComparison.Ordinal))
        {
            _runtime?.ClientDetectorAction(_peerId, ((byte)1, instId), ev.Name switch
            {
                "TriggeredActionReplicated" => "Triggered", "TriggerEndedActionReplicated" => "TriggerEnded",
                "ButtonHoldBeganActionReplicated" => "PromptButtonHoldBegan", "ButtonHoldEndedActionReplicated" => "PromptButtonHoldEnded", _ => null
            });
            return;
        }
        if (ev.ClassName == "RemoteFunction" && ev.Name == "RemoteOnInvokeServer" && args.Length >= 3)
        {
            int invocationId = args[0] is int id ? id : 0;
            string rfName = _world.RemoteFunctionsById.GetValueOrDefault(instId, $"0x{instId:x}");
            if (_runtime is not null && rfName is not ("GetServerType" or "GetServerChannel" or "GetServerVersion"))
            {
                var tuple = args[^1] as object?[] ?? Array.Empty<object?>();
                _runtime.ClientRemoteInvoke(_peerId, ((byte)1, instId), invocationId, tuple);
                return;
            }
            (byte, object)[] replyTuple = rfName switch
            {
                "GetServerType" => [(PropType.String, "StandardServer")],
                "GetServerChannel" => [(PropType.String, "production")],
                "GetServerVersion" => [(PropType.String, "0.742.0.7421053")],
                _ => []
            };
            Log.Info($"[{_peer.EndPoint}] <- RemoteFunction.InvokeServer '{rfName}' (inv={invocationId}) -> reply ({replyTuple.Length} args)");
            SendEventInvocation(instId, _schema.Get("RemoteFunction").GlobalEventIdx("RemoteOnInvokeSuccess"),
                (PropType.Int, invocationId),
                (PropType.Tuple, replyTuple));
            return;
        }

        if (ev.ClassName == "MarketplaceService")
        {
            Log.Info($"[{_peer.EndPoint}] <- MarketplaceService.{ev.Name} ({args.Length} args)");
            _runtime?.ClientPurchase(_peerId, ev.Name, args);
            return;
        }

        if (ev.ClassName == "Chat" && ev.Name == "ReconcileCommunicationAccessSignal")
        {
            if (_world.ServiceIds.TryGetValue("Chat", out uint chatRef) && _schema.TryGet("Chat", out var chatCls))
            {
                Log.Info($"[{_peer.EndPoint}] <- Chat.ReconcileCommunicationAccessSignal -> replying AllUsers");
                SendEventInvocation(chatRef, chatCls.GlobalEventIdx("ReconcileCommunicationAccessCompleted"),
                    (PropType.String, "AllUsers"));
            }
            return;
        }

        if (ev.ClassName == "TextChatService" &&
            ev.Name is "ClientToServerMessageReplicateSignalV2" or "ClientToServerMessageReplicateSignalV3" or "ClientToServerMessageReplicateSignalV4" &&
            args.Length >= 5)
        {
            if (_chat is not null)
            {
                _chat.HandleClientChatMessage(_peerId, _peer.EndPoint.ToString(), args);
                return;
            }

                                                                                   
            string text = ChatFilter.Apply(args[0] as string ?? "");
            string metadata = args[1] as string ?? "";
            string messageId = args[2] as string ?? "";
            uint textSourceId = _generalTextSourceId != 0
                ? _generalTextSourceId
                : (args[3] is ValueTuple<byte, uint> ts ? ts.Item2 : 0u);
            uint channelId = _world.RbxGeneralChannelId != 0
                ? _world.RbxGeneralChannelId
                : (args[4] is ValueTuple<byte, uint> ch ? ch.Item2 : 0u);
            long unixTs = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            Log.Info($"[{_peer.EndPoint}] [CHAT] {UserName ?? "?"}: {text} (msgId={messageId}, ch=0x{channelId:x}, src=0x{textSourceId:x})");

            var pkt = BuildEventInvocationPacket(
                _world.ServiceIds["TextChatService"],
                _schema.Get("TextChatService").GlobalEventIdx("ServerToClientMessageReplicateSignal"),
                (PropType.String, text),
                (PropType.String, ""),                     
                (PropType.String, metadata),
                (PropType.String, messageId),
                (PropType.Ref, textSourceId),              
                (PropType.Ref, channelId),                  
                (PropType.Int64, unixTs * 1000),
                (PropType.Enum, ChatManager.StatusSuccess));

            if (_broadcast is not null)
                _ = _broadcast(pkt);
            else
                _ = _peer.SendReliableOrderedAsync(pkt, channel: 0);
            return;
        }

        if (ev.ClassName == "RemoteFunction" && ev.Name is "RemoteOnInvokeSuccess" or "RemoteOnInvokeError" && args.Length >= 2 && args[0] is int replyId)
        {
            bool ok = ev.Name == "RemoteOnInvokeSuccess";
            _runtime?.ClientInvokeReply(_peerId, replyId, ok, ok ? args[1] as object?[] ?? Array.Empty<object?>() : new object?[] { args[1] });
            return;
        }

        if (ev.ClassName is "RemoteEvent" or "UnreliableRemoteEvent")
        {
            string reName = _world.RemoteEventsById.GetValueOrDefault(instId, $"0x{instId:x}");
            if (DebugFlags.On("RYZON_LOG_REMOTES"))
                Log.Info($"[{_peer.EndPoint}] <- RemoteEvent '{reName}' ({ev.Name})");
            if (_runtime is not null)
            {
                var tuple = args.Length > 0 ? args[^1] as object?[] ?? Array.Empty<object?>() : Array.Empty<object?>();
                _runtime.ClientRemoteEvent(_peerId, ((byte)1, instId), tuple);
            }
        }
    }

    byte[] BuildEventInvocationPacket(uint instId, ushort globalEventId, params (byte Type, object Val)[] args)
    {
        var w = new NetWriter(128);
        w.WriteU8(0x83);
        w.WriteU8(0x07);
        w.WriteRef(instId);
        w.WriteU16LE(globalEventId);
        foreach (var (t, v) in args)
            WriteTypedValue(w, t, v);
        w.WriteU8(0x00);
        return w.ToArray();
    }

    void SendEventInvocation(uint instId, ushort globalEventId, params (byte Type, object Val)[] args)
    {
        var pkt = BuildEventInvocationPacket(instId, globalEventId, args);
        _ = _peer.SendReliableOrderedAsync(pkt, channel: 0);
    }

    async Task SendServerFlags93Async()
    {
                                                  
                                                                       
        (string K, string V)[] flags =
        [
            ("RCCChannelName", ""),
            ("StudioOpenWithStreaming", "false"),
            ("DebugAdaptivePVCompressor", "false"),
            ("IAS_InstancePointersHoldAcrossReplication3", "true"),
        ];
        var w = new NetWriter(256);
        w.WriteU8(0x93);
        w.WriteU8(0x00);
        w.WriteU16LE((ushort)flags.Length);
        foreach (var (k, v) in flags)
        {
            var kb = Encoding.UTF8.GetBytes(k);
            var vb = Encoding.UTF8.GetBytes(v);
            w.WriteU16LE((ushort)kb.Length); w.WriteBytes(kb);
            w.WriteU16LE((ushort)vb.Length); w.WriteBytes(vb);
        }
        Log.Info($"[{_peer.EndPoint}] -> 0x93 ServerFlags ({w.Length}B)");
        await _peer.SendReliableOrderedAsync(w.ToArray(), channel: 0);
    }

    async Task SendFullJoinAsync(JoinInfo info)
    {
        var flagsLookup = PlayerFlags.FetchAsync(info.UserId);                                       
                                                                                                                 
                                                                                                                 
                                                                                                              
        var voiceEligibleTask = Voice.Server is { } voiceBridge && !_disconnected
            && _world.ServiceIds.ContainsKey("VoiceChatService")
            ? voiceBridge.EligibleAsync(info.UserId)
            : Task.FromResult(false);
                                                  
        Log.Info($"[{_peer.EndPoint}] -> 0x97 NetworkSchema ({_schema.Packet97.Length}B)");
        await _peer.SendReliableOrderedAsync(_schema.Packet97, channel: 0);

                                                                  
        var pkt81 = BuildPacket81();
        Log.Info($"[{_peer.EndPoint}] -> 0x81 Globals ({pkt81.Length}B, peerId={_peerId})");
        await _peer.SendReliableOrderedAsync(pkt81, channel: 0);

                                                                                             
        var marker = new NetWriter(8);
        marker.WriteU8(0x84);
        marker.WriteU32LE(1);
        Log.Info($"[{_peer.EndPoint}] -> 0x84 Marker(1)");
        await _peer.SendReliableOrderedAsync(marker.ToArray(), channel: 0);

                                                                                  
        uint playerId = AllocDynamicId();
        uint playerGuiId = AllocDynamicId();
        uint playerScriptsId = AllocDynamicId();
        uint backpackId = AllocDynamicId();
        uint starterGearId = AllocDynamicId();
        var playerScriptInstances = CloneStarterScriptTree(
            playerScriptsId, "StarterPlayerScripts", _world.SystemInstances, _world.JoinDataInstances);
        bool hasStarterPack = _world.ServiceIds.TryGetValue("StarterPack", out uint starterPackId);
        var backpackCloneMap = new Dictionary<uint, uint>();
        _cloneMapSink = backpackCloneMap;
        List<WorldInstance> backpackItems = hasStarterPack
            ? CloneInstanceSubtrees(backpackId, [starterPackId], _world.ReplicatedInstances, _world.JoinDataInstances)
            : new List<WorldInstance>();
        _cloneMapSink = null;
        List<WorldInstance> starterGearItems = hasStarterPack
            ? CloneInstanceSubtrees(starterGearId, [starterPackId], _world.ReplicatedInstances, _world.JoinDataInstances)
            : new List<WorldInstance>();
        bool hasStarterGui = _world.ServiceIds.TryGetValue("StarterGui", out uint starterGuiId);
        List<WorldInstance> playerGuiItems = hasStarterGui
            ? CloneInstanceSubtrees(playerGuiId, [starterGuiId], _world.ReplicatedInstances, _world.JoinDataInstances)
            : new List<WorldInstance>();
        uint charId = AllocDynamicId();
        _joinInfo = info;
        _playerId = playerId;
        _backpackId = backpackId;
        var playerScriptTemplateIds = GetStarterScriptTemplateIds(
            _world.SystemInstances, _world.JoinDataInstances);
        HashSet<uint> starterGuiTemplateIds = hasStarterGui
            ? GetSubtreeIds(
                _world.ReplicatedInstances.Concat(_world.JoinDataInstances)
                    .Where(instance => instance.ParentId == starterGuiId)
                    .Select(instance => instance.Id),
                _world.ReplicatedInstances, _world.JoinDataInstances)
            : new HashSet<uint>();
        // StarterPack's contents replicate to every client, as in Roblox (scripts there never run on the client; games
        // such as Uno's iPad load their modules from StarterPack.<Tool>). The player's Backpack gets its own copies.
        var excludedTemplateIds = new HashSet<uint>(starterGuiTemplateIds);
        var systemInstances = _world.SystemInstances
            .Where(instance => !playerScriptTemplateIds.Contains(instance.Id))
            .ToList();
        var placeScriptInstances = _world.JoinDataInstances
            .Where(instance => !playerScriptTemplateIds.Contains(instance.Id) &&
                !excludedTemplateIds.Contains(instance.Id))
            .ToList();
        if (await Task.WhenAny(flagsLookup, Task.Delay(1500)) != flagsLookup)
            Log.Warn($"[{_peer.EndPoint}] player flags lookup slow; joining without badges");
                                                                                                          
        info = info with { DisplayName = PlayerFlags.DecorateName(info.DisplayName, PlayerFlags.Get(info.UserId)) };
        _joinInfo = info;
        var pktPlayer = BuildInitialPlayerPacket(
            info, playerId, playerGuiId, playerScriptsId, charId,
            playerGuiItems.Count(instance => instance.ParentId == playerGuiId),
            playerScriptInstances.Count(instance => instance.ParentId == playerScriptsId));
        Log.Info($"[{_peer.EndPoint}] -> 0x83 Initial Player + Tag(12) ({pktPlayer.Length}B, playerRef=0x{playerId:x})");
        await _peer.SendReliableOrderedAsync(pktPlayer, channel: 0);

        HoldScripts(playerScriptInstances);
        HoldScripts(playerGuiItems);
                                                                                                              
        await SendScriptSourcesJoinDataAsync();
        await SendInstancesJoinDataAsync(systemInstances, "system");
                                                                                                                       
                                                                                                                       
                                                                                                               
        await SendInstancesJoinDataAsync(placeScriptInstances, "place scripts");
                                                                                                                       
                                                                                                                   
                                                                      
        await SendInstancesJoinDataAsync(playerScriptInstances, "player scripts");
        await SendInstancesJoinDataAsync(playerGuiItems, "PlayerGui");
        bool joinDataWorld = DebugFlags.On("RYZON_JOINDATA_WORLD");
        if (joinDataWorld)
            await SendInstancesJoinDataAsync(
                _world.ReplicatedInstances.Where(instance => !excludedTemplateIds.Contains(instance.Id)).ToList(),
                "world");

                                                                                                                           
        _generalTextSourceId = _world.RbxGeneralChannelId != 0 ? AllocDynamicId() : 0u;
        _systemTextSourceId = _world.RbxSystemChannelId != 0 ? AllocDynamicId() : 0u;
        bool voiceEligible = false;
        try { voiceEligible = await voiceEligibleTask.WaitAsync(TimeSpan.FromSeconds(2)); }
        catch (Exception e) { Log.Warn($"[{_peer.EndPoint}] voice eligibility lookup failed: {e.Message}"); }
        // Ready before the client learns voice is on: it asks to join at once, and an early request was dropped.
        try { await StartVoiceAsync(info, voiceEligible); }
        catch (Exception e) { Log.Warn($"[{_peer.EndPoint}] voice start failed: {e.Message}"); }
        var pktLoaded = BuildPostJoinDataPacket(
            info, playerId, backpackId, starterGearId,
            backpackItems.Count(instance => instance.ParentId == backpackId),
            starterGearItems.Count(instance => instance.ParentId == starterGearId),
            voiceEligible);
        Log.Info($"[{_peer.EndPoint}] -> 0x83 Tag(13) GameLoaded + Containers ({pktLoaded.Length}B)");
        await _peer.SendReliableOrderedAsync(pktLoaded, channel: 0);

        if (_chat is not null)
        {
            await _chat.RegisterAsync(new ChatManager.Participant
            {
                PeerId = _peerId,
                UserId = info.UserId,
                UserName = info.UserName,
                DisplayName = info.DisplayName,
                PlayerId = playerId,
                GeneralTextSourceId = _generalTextSourceId,
                SystemTextSourceId = _systemTextSourceId,
                SendAsync = pkt => _peer.SendReliableOrderedAsync(pkt, channel: 0),
            });
        }

                                                                                                                                       
                                                                                                                                      
        var playerOwnedCopies = backpackItems.Concat(starterGearItems).ToList();
        var scriptAndDescendantIds = GetSubtreeIds(
            playerOwnedCopies
                .Where(instance => instance.ClassName is "LocalScript" or "ModuleScript")
                .Select(instance => instance.Id),
            playerOwnedCopies);
        var playerOwnedScripts = playerOwnedCopies
            .Where(instance => scriptAndDescendantIds.Contains(instance.Id))
            .ToList();
        var playerOwnedInstances = playerOwnedCopies
            .Where(instance => !scriptAndDescendantIds.Contains(instance.Id))
            .ToList();
        await SendWorldAsNewInstancesAsync(
            excludedTemplateIds, playerOwnedInstances, !joinDataWorld);
        await SendTerrainAsync();
        await SendInstancesJoinDataAsync(playerOwnedScripts, "StarterPack scripts");

                                                                      
        await SendR6CharacterAsync(info, charId);
        await HideOwnNameAsync();
                                                                                                                      
                                                                                                                        
        await _peer.SendReliableOrderedAsync(SetCharacterPacket(playerId, charId), channel: 0);
        Log.Info($"[{_peer.EndPoint}] -> 0x83 Character spawned at {_world.SpawnPoint} (charRef=0x{charId:x})");
        var characterScriptInstances = CloneStarterScriptTree(
            charId, "StarterCharacterScripts", _world.SystemInstances, _world.JoinDataInstances, _world.ReplicatedInstances);
        HoldScripts(characterScriptInstances);
        await SendInstancesJoinDataAsync(characterScriptInstances, "character scripts");

        if (_runtime is not null)
        {
            WorldInstance Container(uint id, string cls, uint parent, params (string, object)[] props)
            {
                var wi = new WorldInstance { Id = id, ClassName = cls, ParentId = parent };
                wi.Props["Name"] = cls;
                foreach (var (k, v) in props) wi.Props[k] = v;
                return wi;
            }
            var own = new List<WorldInstance>
            {
                Container(playerId, "Player", _world.ServiceIds["Players"], ("Name", info.UserName), ("UserId", info.UserId),
                    ("userId", info.UserId), ("DisplayName", info.DisplayName), ("Character", charId), ("Neutral", true),
                    ("AccountAgeReplicate", info.AccountAge),
                    ("HasVerifiedBadge", PlayerFlags.Get(info.UserId)?.Verified ?? false),
                    ("MembershipTypeReplicate", PlayerFlags.Get(info.UserId)?.MembershipType ?? 0)),
                Container(playerGuiId, "PlayerGui", playerId),
                Container(playerScriptsId, "PlayerScripts", playerId),
                Container(backpackId, "Backpack", playerId),
                Container(starterGearId, "StarterGear", playerId),
            };
            // The player's RBXGeneral TextSource (sent to clients by the join packet and ChatManager), so server scripts can
            // find it and TextChatCommand.Triggered gets it as originTextSource.
            if (_generalTextSourceId != 0 && _world.RbxGeneralChannelId != 0)
                own.Add(Container(_generalTextSourceId, "TextSource", _world.RbxGeneralChannelId,
                    ("Name", info.UserName), ("UserId", info.UserId), ("CanSend", true)));
            own.AddRange(playerScriptInstances);
            own.AddRange(playerGuiItems);
            own.AddRange(backpackItems);
            own.AddRange(starterGearItems);
            own.AddRange(_charRecord ?? new List<WorldInstance>());
            own.AddRange(characterScriptInstances);
            _runtime.PlayerJoined(new World.ServerLuau.PlayerJoinData
            {
                PeerId = _peerId,
                Rep = this,
                PlayerId = playerId,
                CharId = charId,
                HrpId = _hrpId,
                Instances = own,
                BackpackCloneMap = backpackCloneMap,
            });
        }

        if (_charPacket is not null)
            await Roster.EnterAsync(this, playerId, OtherPlayerPacket(info, playerId), charId, _charPacket, SetCharacterPacket);

                                                                                   
        if (DebugFlags.On("RYZON_DEBUG_BOX"))
        {
            await SendDebugBoxAsync();
            Log.Info($"[{_peer.EndPoint}] -> 0x83 debug box sent around {_world.SpawnPoint}");
        }
    }

    async Task SendDebugBoxAsync()
    {
        uint wsId = _world.ServiceIds["Workspace"];
        var sp = _world.SpawnPoint;
        var cls = _schema.Get("Part");
        const float D = 120f, S = 400f;

        var w = new NetWriter(2048);
        w.WriteU8(0x83);
        void Slab(string name, float x, float y, float z, float sx, float sy, float sz, byte r, byte g, byte b,
            IEnumerable<(string, object)>? extra = null)
        {
            var props = new List<(string, object)>
            {
                ("Anchored", true),
                ("CanCollide", false),
                ("CFrame", new CFrameVal(x, y, z)),
                ("Color3uint8", new Color3u8Val(r, g, b)),
                ("Material", 256),
                ("size", new Vec3Val(sx, sy, sz)),
                ("Name", name),
            };
            if (extra is not null) props.AddRange(extra);
            EmitNewInstance(w, AllocDynamicId(), cls, wsId, null, props);
        }


                                                                                                  
        var variants = new (byte R, byte G, byte B, (string, object)[] Props)[]
        {
            (255, 0, 0, []),
            (0, 255, 0, [("TopSurface", 0), ("BottomSurface", 0), ("FrontSurface", 0), ("BackSurface", 0),
                         ("LeftSurface", 0), ("RightSurface", 0)]),
            (0, 0, 255, [("Locked", true), ("Reflectance", 0f), ("Transparency", 0f)]),
            (255, 255, 0, [("Velocity", new Vec3Val(0, 0, 0)), ("RotVelocity", new Vec3Val(0, 0, 0))]),
            (255, 0, 255, [("TopSurface", 0), ("BottomSurface", 0), ("FrontSurface", 0), ("BackSurface", 0),
                           ("LeftSurface", 0), ("RightSurface", 0),
                           ("Locked", true), ("Reflectance", 0f), ("Transparency", 0f),
                           ("Velocity", new Vec3Val(0, 0, 0)), ("RotVelocity", new Vec3Val(0, 0, 0))]),
            (0, 255, 255, [("BrickColor", 28), ("shape", 1), ("formFactorRaw", 1), ("archivable", true),
                           ("TopSurface", 3), ("BottomSurface", 0)]),
        };
        for (int k = 0; k < variants.Length; k++)
        {
            var v = variants[k];
            Slab($"Variant{k}", sp.X - 75f + k * 30f, sp.Y, sp.Z - D + 2f, 20, 20, 0.5f, v.R, v.G, v.B, v.Props);
        }

                                                                        
        Slab("ProbePX", sp.X + D, sp.Y, sp.Z, 2, S, S, 255, 0, 0);
        Slab("ProbeNX", sp.X - D, sp.Y, sp.Z, 2, S, S, 0, 255, 0);
        Slab("ProbePY", sp.X, sp.Y + D, sp.Z, S, 2, S, 0, 128, 255);
        Slab("ProbeNY", sp.X, sp.Y - D, sp.Z, S, 2, S, 255, 160, 0);
        Slab("ProbePZ", sp.X, sp.Y, sp.Z + D, S, S, 2, 255, 255, 0);
        Slab("ProbeNZ", sp.X, sp.Y, sp.Z - D, S, S, 2, 255, 0, 255);
        w.WriteU8(0x00);
        await _peer.SendReliableOrderedAsync(w.ToArray(), channel: 0);
    }

    byte[] BuildPacket81()
    {
        var w = new NetWriter(512);
        w.WriteU8(0x81);
                                                                        
        w.WriteBool(false);
        w.WriteBool(true);
        w.WriteBool(true);
        w.WriteBool(true);
        w.WriteBool(true);
        w.WriteBool(false);
        w.WriteBool(true);
                  
        w.WriteU8(_peerId);

                        
        var services = _world.ServiceIds.Where(kv => _schema.TryGet(kv.Key, out _)).ToList();
        w.WriteVarInt((ulong)services.Count);
        foreach (var (name, refId) in services)
        {
            var cls = _schema.Get(name);
            w.WriteRef(refId);
            w.WriteU16LE(cls.Id);
            bool replicated = name is not ("ReplicatedFirst" or "CSGDictionaryService" or "JointsService");
            w.WriteBool(replicated);
            w.WriteBool(true);
        }
        return w.ToArray();
    }

    byte[] BuildInitialPlayerPacket(
        JoinInfo info, uint playerId, uint playerGuiId, uint playerScriptsId, uint charId,
        int playerGuiChildCount, int playerScriptsChildCount)
    {
        var w = new NetWriter(512);
        w.WriteU8(0x83);

                                    
        var pCls = _schema.Get("Player");
        EmitNewInstance(w, playerId, pCls, _world.ServiceIds["Players"], null, [
            ("AccountAgeReplicate", info.AccountAge),
            ("AutoJumpEnabled", GetStarterPlayerBool("AutoJumpEnabled", true)),
            ("CameraMaxZoomDistance", GetStarterPlayerFloat("CameraMaxZoomDistance", 128f)),
            ("CameraMinZoomDistance", GetStarterPlayerFloat("CameraMinZoomDistance", 0.5f)),
            ("CanLoadCharacterAppearance", false),
            ("Character", charId),
            ("ChararacterRegionId", new Vec3Val(float.NaN, float.NaN, float.NaN)),
            ("ChatPrivacyMode", 0),
            ("DevEnableMouseLock", true),
            ("DisplayName", info.DisplayName),
            ("HasVerifiedBadge", PlayerFlags.Get(info.UserId)?.Verified ?? false),
            ("MembershipTypeReplicate", PlayerFlags.Get(info.UserId)?.MembershipType ?? 0),
            ("Neutral", true),
            ("UserId", info.UserId),
            ("userId", info.UserId),
            ("Name", info.UserName),
            ("numExpectedDirectChildren", 4),
        ]);

                    
        EmitNewInstance(w, playerGuiId, _schema.Get("PlayerGui"), playerId, null, [
            ("Name", "PlayerGui"),
            ("numExpectedDirectChildren", playerGuiChildCount),
        ]);

                                                                                                  
                                                                                                   
        EmitNewInstance(w, playerScriptsId, _schema.Get("PlayerScripts"), playerId, null, [
            ("Name", "PlayerScripts"),
            ("numExpectedDirectChildren", playerScriptsChildCount),
        ]);

                                            
        w.WriteU8(0x10);
        w.WriteU32LE(12);

        w.WriteU8(0x00);                      
        return w.ToArray();
    }

    List<WorldInstance> CloneStarterScriptTree(
        uint parentId, string rootClassName, params IEnumerable<WorldInstance>[] sourceGroups)
    {
        var instances = sourceGroups.SelectMany(group => group)
            .GroupBy(instance => instance.Id)
            .Select(group => group.First())
            .ToList();
                                                                                                                    
                                                                                                                   
                                                                                                
        var defaults = sourceGroups.Length > 1 ? sourceGroups[0].Select(instance => instance.Id).ToHashSet() : new HashSet<uint>();
        var rootIds = instances
            .Where(instance => instance.ClassName == rootClassName)
            .OrderBy(instance => defaults.Contains(instance.Id))
            .Select(instance => instance.Id)
            .ToList();
        return CloneInstanceSubtrees(parentId, rootIds, deduplicateTopLevelNames: true, sourceGroups);
    }

    List<WorldInstance> CloneInstanceSubtrees(
        uint targetParentId, IEnumerable<uint> sourceRootIds, params IEnumerable<WorldInstance>[] sourceGroups)
        => CloneInstanceSubtrees(targetParentId, sourceRootIds, deduplicateTopLevelNames: false, sourceGroups);

    List<WorldInstance> CloneInstanceSubtrees(
        uint targetParentId, IEnumerable<uint> sourceRootIds, bool deduplicateTopLevelNames, params IEnumerable<WorldInstance>[] sourceGroups)
    {
        var instances = sourceGroups.SelectMany(group => group)
            .GroupBy(instance => instance.Id)
            .Select(group => group.First())
            .ToDictionary(instance => instance.Id);
        var childrenByParent = instances.Values
            .GroupBy(instance => instance.ParentId)
            .ToDictionary(group => group.Key, group => group.OrderBy(instance => instance.Id).ToList());
        var clones = new List<WorldInstance>();
        var clonedIds = new Dictionary<uint, uint>();
        var sourceByCloneId = new Dictionary<uint, WorldInstance>();
        var seenTopNames = deduplicateTopLevelNames ? new HashSet<string>(StringComparer.Ordinal) : null;

        void CloneChildren(uint sourceParentId, uint cloneParentId, bool isTopLevel)
        {
            if (!childrenByParent.TryGetValue(sourceParentId, out var children))
                return;

            foreach (var source in children)
            {
                if (isTopLevel && seenTopNames is not null &&
                    source.Props.TryGetValue("Name", out var nameObj) && nameObj is string topName &&
                    !seenTopNames.Add(topName))
                {
                    continue;
                }
                uint cloneId = AllocDynamicId();
                var clone = new WorldInstance
                {
                    Id = cloneId,
                    ClassName = source.ClassName,
                    ParentId = cloneParentId,
                };
                foreach (var (name, value) in source.Props)
                    clone.Props[name] = value;
                clones.Add(clone);
                clonedIds[source.Id] = cloneId;
                sourceByCloneId[cloneId] = source;
                CloneChildren(source.Id, cloneId, isTopLevel: false);
            }
        }

        foreach (uint rootId in sourceRootIds.Distinct())
            CloneChildren(rootId, targetParentId, isTopLevel: true);
        if (_cloneMapSink is not null)
            foreach (var (src, dst) in clonedIds) _cloneMapSink[src] = dst;

        foreach (var clone in clones)
        {
            var source = sourceByCloneId[clone.Id];
            foreach (var property in source.Props)
            {
                if (property.Value is uint referencedId && clonedIds.TryGetValue(referencedId, out uint remappedId))
                    clone.Props[property.Key] = remappedId;
            }
        }

        return clones;
    }

    static HashSet<uint> GetStarterScriptTemplateIds(params IEnumerable<WorldInstance>[] sourceGroups)
    {
        var instances = sourceGroups.SelectMany(group => group)
            .GroupBy(instance => instance.Id)
            .Select(group => group.First())
            .ToList();
        return GetSubtreeIds(
            instances
                .Where(instance => instance.ClassName is "StarterPlayerScripts" or "StarterCharacterScripts")
                .Select(instance => instance.Id),
            sourceGroups);
    }

    static HashSet<uint> GetSubtreeIds(
        IEnumerable<uint> rootIds, params IEnumerable<WorldInstance>[] sourceGroups)
    {
        var instances = sourceGroups.SelectMany(group => group)
            .GroupBy(instance => instance.Id)
            .Select(group => group.First())
            .ToDictionary(instance => instance.Id);
        var childrenByParent = instances.Values
            .GroupBy(instance => instance.ParentId)
            .ToDictionary(group => group.Key, group => group.ToList());
        var subtreeIds = new HashSet<uint>();
        var pending = new Stack<uint>(rootIds);

        while (pending.Count > 0)
        {
            uint id = pending.Pop();
            if (!subtreeIds.Add(id) || !childrenByParent.TryGetValue(id, out var children))
                continue;
            foreach (var child in children)
                pending.Push(child.Id);
        }

        return subtreeIds;
    }

    byte[] BuildPostJoinDataPacket(
        JoinInfo info, uint playerId, uint backpackId, uint starterGearId,
        int backpackItemCount, int starterGearItemCount, bool voiceEligible)
    {
        var w = new NetWriter(1024);
        w.WriteU8(0x83);

                                                                                                             
                                                                                                             
                                                                                         
        if (DebugFlags.On("RYZON_TCS_PROP_UPDATES"))
        {
                                                                                                
                                                                                                           
            if (_world.ServiceIds.TryGetValue("TextChatService", out uint tcsRef) && _schema.TryGet("TextChatService", out var tcsCls))
            {
                void SetTcs(string pn, object pv)
                {
                    if (!tcsCls.PropByName.TryGetValue(pn, out var sp)) return;
                    w.WriteU8(0x03);
                    w.WriteRef(tcsRef);
                    w.WriteU16LE(sp.GlobalIndex);
                    WriteTypedValue(w, sp.Type, pv);
                }
                SetTcs("ChatVersion", 1);                                    
                SetTcs("CreateDefaultTextChannels", true);
                SetTcs("CreateDefaultCommands", true);
                SetTcs("IsLegacyChatDisabled", false);
            }
            if (_world.ServiceIds.TryGetValue("Chat", out uint chatPropRef) && _schema.TryGet("Chat", out var chatPropCls))
            {
                void SetChat(string pn, object pv)
                {
                    if (!chatPropCls.PropByName.TryGetValue(pn, out var sp)) return;
                    w.WriteU8(0x03);
                    w.WriteRef(chatPropRef);
                    w.WriteU16LE(sp.GlobalIndex);
                    WriteTypedValue(w, sp.Type, pv);
                }
                SetChat("BubbleChatEnabled", true);
                SetChat("LoadDefaultChat", true);
            }

        }

                                                                                                         
        w.WriteU8(0x10);
        w.WriteU32LE(13);

                                                                                                                
                                                                                                                     
                                                                                                              
                                                                                                                   
                                                                                        
        if (voiceEligible && _world.ServiceIds.TryGetValue("VoiceChatService", out uint vcsRef)
            && _schema.TryGet("VoiceChatService", out var vcsCls))
        {
            foreach (var name in Voice.EnableProperties)
            {
                if (!vcsCls.PropByName.TryGetValue(name, out var vsp)) continue;
                w.WriteU8(0x03);
                w.WriteRef(vcsRef);
                w.WriteU16LE(vsp.GlobalIndex);
                w.WriteU8(0);                                                                  
                w.WriteBool(true);
            }
        }

                      
        EmitNewInstance(w, starterGearId, _schema.Get("StarterGear"), playerId, null, [
            ("Name", "StarterGear"),
            ("numExpectedDirectChildren", starterGearItemCount),
        ]);

                   
        EmitNewInstance(w, backpackId, _schema.Get("Backpack"), playerId, null, [
            ("Name", "Backpack"),
            ("numExpectedDirectChildren", backpackItemCount),
        ]);

                                                                                                 
        if (_schema.TryGet("TextSource", out var tsCls))
        {
            if (_world.RbxGeneralChannelId != 0 && _generalTextSourceId != 0)
            {
                EmitNewInstance(w, _generalTextSourceId, tsCls, _world.RbxGeneralChannelId, null, [
                    ("CanSend", true),
                    ("UserIdReplicated", info.UserId),
                    ("Name", info.UserName),
                ]);
            }
            if (_world.RbxSystemChannelId != 0 && _systemTextSourceId != 0)
            {
                EmitNewInstance(w, _systemTextSourceId, tsCls, _world.RbxSystemChannelId, null, [
                    ("CanSend", false),
                    ("UserIdReplicated", info.UserId),
                    ("Name", info.UserName),
                ]);
            }
        }

                                                                                      
                                                                                                            
        if (_world.ServiceIds.TryGetValue("AvatarChatService", out uint acsRef) && _schema.TryGet("AvatarChatService", out var acsCls))
        {
            w.WriteU8(0x07);
            w.WriteRef(acsRef);
            w.WriteU16LE(acsCls.GlobalEventIdx("OnClientFeatures"));
            // 565 turns on the 0.742 client's voice features (with EnableDefaultVoice and the *OnRcc flags set above); 0 leaves them off.
            WriteTypedValue(w, PropType.Int, voiceEligible ? 565 : 0);
        }

                                                                                                         
        if (_world.ServiceIds.TryGetValue("Chat", out uint chatRef) && _schema.TryGet("Chat", out var chatCls))
        {
            w.WriteU8(0x07);
            w.WriteRef(chatRef);
            w.WriteU16LE(chatCls.GlobalEventIdx("ReconcileCommunicationAccessCompleted"));
            WriteTypedValue(w, PropType.String, "AllUsers");
        }

                                                                   
        if (_world.RemoteEventIdsByName.TryGetValue("NewPlayerCanManageDetails", out uint canManageRef) && _schema.TryGet("RemoteEvent", out var reCls))
        {
            w.WriteU8(0x07);
            w.WriteRef(canManageRef);
            w.WriteU16LE(reCls.GlobalEventIdx("OnClientEvent"));
            WriteTypedValue(w, PropType.Tuple, new (byte, object)[]
            {
                (PropType.String, info.UserId.ToString()),
                // The player list shows this as the place owner icon: only the game's owner and editors (from the site).
                (PropType.Bool, PlayerFlags.Get(info.UserId)?.CanManage ?? false),
            });
        }

                                                                                    
        if (_world.ServiceData.TryGetValue("Lighting", out var lighting) && _schema.TryGet("Lighting", out var lCls))
        {
            uint lRef = _world.ServiceIds["Lighting"];
            foreach (var (pn, pv) in lighting.Props)
            {
                if (pn is "Name" or "Archivable" || !lCls.PropByName.TryGetValue(pn, out var sp)) continue;
                var one = new NetWriter(64);
                try { WriteTypedValue(one, sp.Type, pv); }
                catch (Exception e) { Log.Warn($"Lighting.{pn} not sent: {e.Message}"); continue; }
                w.WriteU8(0x03);
                w.WriteRef(lRef);
                w.WriteU16LE(sp.GlobalIndex);
                w.WriteU8(0);                                                                  
                w.WriteBytes(one.ToArray());
            }
        }

                                                                                      
        // MaterialService: Studio shows a place without a saved Use2022Materials (older places) with the
        // legacy material set. The client's own default is the 2022 set, so send the place's value, or false.
        if (_world.ServiceIds.TryGetValue("MaterialService", out uint msRef) && _schema.TryGet("MaterialService", out var msCls))
        {
            var msProps = new Dictionary<string, object>(StringComparer.Ordinal);
            if (_world.ServiceData.TryGetValue("MaterialService", out var msData))
                foreach (var (pn, pv) in msData.Props) if (pv is not null) msProps[pn] = pv;
            if (msProps.TryGetValue("Use2022Materials", out var u22) && !msProps.ContainsKey("Use2022MaterialsXml"))
                msProps["Use2022MaterialsXml"] = u22;
            if (!msProps.ContainsKey("Use2022MaterialsXml")) msProps["Use2022MaterialsXml"] = false;
            foreach (var (pn, pv) in msProps)
            {
                if (pn is "Name" or "Archivable" || !msCls.PropByName.TryGetValue(pn, out var sp)) continue;
                var one = new NetWriter(64);
                try { WriteTypedValue(one, sp.Type, pv); }
                catch (Exception e) { Log.Warn($"MaterialService.{pn} not sent: {e.Message}"); continue; }
                w.WriteU8(0x03);
                w.WriteRef(msRef);
                w.WriteU16LE(sp.GlobalIndex);
                w.WriteU8(0);
                w.WriteBytes(one.ToArray());
            }
        }
        if (_schema.TryGet("Workspace", out var wCls))
        {
            uint wsRef = _world.ServiceIds["Workspace"];
            float gravity = _physics?.Gravity ?? 196.2f;
            if (_physics is null && _world.ServiceData.TryGetValue("Workspace", out var wsData) &&
                wsData.Props.TryGetValue("Gravity", out var gObj))
            {
                gravity = Convert.ToSingle(gObj, System.Globalization.CultureInfo.InvariantCulture);
            }
            w.WriteU8(0x03);
            w.WriteRef(wsRef);
            w.WriteU16LE(wCls.GlobalPropIdx("Gravity"));
            w.WriteU8(0);
            w.WriteF32LE(gravity);

            if (wCls.PropByName.TryGetValue("FallenPartsDestroyHeight", out var fpProp))
            {
                float fallenHeight = _physics?.FallenPartsDestroyHeight ?? -500f;
                w.WriteU8(0x03);
                w.WriteRef(wsRef);
                w.WriteU16LE(fpProp.GlobalIndex);
                w.WriteU8(0);
                w.WriteF32LE(fallenHeight);
            }
        }

        w.WriteU8(0x00);                      
        return w.ToArray();
    }

    async Task SendScriptSourcesJoinDataAsync()
    {
        if (_world.ScriptSources.Count == 0) return;
        const int TargetUncompBytes = 48 * 1024;
        var chunk = new NetWriter(TargetUncompBytes + 4096);
        int entries = 0;
        int totalChunks = 0;

        async Task FlushAsync()
        {
            if (entries == 0) return;
            var raw = chunk.ToArray();
            var pkt = new NetWriter(raw.Length / 2 + 32);
            pkt.WriteU8(0x83);
            pkt.WriteU8(0x16);                  
            pkt.WriteU8(1);                                                             
            pkt.WriteZstdBlock(raw, level: 3);
            pkt.WriteU8(0x00);                                                    
            await _peer.SendReliableOrderedAsync(pkt.ToArray(), channel: 0);
            totalChunks++;
            chunk = new NetWriter(TargetUncompBytes + 4096);
            entries = 0;
        }

                                                                                                   
        var sentKeys = new HashSet<string>();
        foreach (var entry in _world.ScriptSources)
        {
            if (!sentKeys.Add(Convert.ToHexString(entry.Key))) continue;
            chunk.WriteBytes(entry.Key);                            
            chunk.WriteU8(entry.Type);                                                    
            chunk.WriteVarInt((ulong)entry.SourceBytes.Length);
            chunk.WriteBytes(entry.SourceBytes);
            entries++;
            if (chunk.Length >= TargetUncompBytes)
                await FlushAsync();
        }
        await FlushAsync();
        Log.Info($"[{_peer.EndPoint}] -> 0x83 JoinDataItemV2 flag=1 sent {_world.ScriptSources.Count} script sources in {totalChunks} chunks");
    }

                 
                                                                                                                   
                                                                                                                 
                                                                                                                    
                                                                                    
                  
    async Task SendWorldAsNewInstancesAsync(
        HashSet<uint> excludedIds, List<WorldInstance> additionalInstances, bool includePlaceWorld)
    {
        const int TargetPacketBytes = 16 * 1024;
        var pkt = new NetWriter(TargetPacketBytes + 4096);
        pkt.WriteU8(0x83);
        int inPacket = 0, packets = 0, sent = 0, skipped = 0;

        async Task FlushAsync()
        {
            if (inPacket == 0) return;
            pkt.WriteU8(0x00);                      
            await _peer.SendReliableOrderedAsync(pkt.ToArray(), channel: 0);
            packets++;
            pkt = new NetWriter(TargetPacketBytes + 4096);
            pkt.WriteU8(0x83);
            inPacket = 0;
        }

                                                                                                          
                                                                             
        bool flatten = DebugFlags.On("RYZON_DEBUG_FLATTEN");
        var remap = new Dictionary<uint, uint>();
        var additionalIds = additionalInstances.Select(instance => instance.Id).ToHashSet();
        uint wsId = _world.ServiceIds["Workspace"];
        List<WorldInstance> instancesToSend;
        lock (_world.ReplicatedInstances)
        {
            instancesToSend = (includePlaceWorld ? _world.ReplicatedInstances : Enumerable.Empty<WorldInstance>())
                .Where(instance => !excludedIds.Contains(instance.Id))
                .Concat(additionalInstances)
                .ToList();
        }

                                                                                                        
                                                                                                        
        foreach (var inst in instancesToSend)
        {
            if (!additionalIds.Contains(inst.Id) && !remap.ContainsKey(inst.Id))
            {
                uint mapped = AllocDynamicId();
                remap[inst.Id] = mapped;
                _canonicalToPeerId[inst.Id] = mapped;
                _peerToCanonicalId[mapped] = inst.Id;
            }
        }

        foreach (var inst in instancesToSend)
        {
            bool isAdditional = additionalIds.Contains(inst.Id);
            if (!_schema.TryGet(inst.ClassName, out var cls)) { skipped++; continue; }
            var one = new NetWriter(256);
            try
            {
                IEnumerable<(string, object)> props;
                if (!isAdditional && cls.PropByName.ContainsKey("CFrame") && cls.PropByName.ContainsKey("size"))
                {
                                                                                                                
                                                                                                                      
                                                                                    
                    var list = new List<(string, object)>(inst.Props.Count + 4);
                    foreach (var kv in inst.Props)
                    {
                        if (kv.Key == "Archivable" && kv.Value is true) continue;
                        if (kv.Key is "NetworkOwnerV3" or "NetworkIsSleeping" or "NetworkOwnershipRule" or "PhysicsRepRootPart" or "ReplicationPV") continue;
                        if (!cls.PropByName.TryGetValue(kv.Key, out var sp)) continue;
                        object v = kv.Value;
                        if (kv.Key == "CFrame" && v is CFrameVal cf) v = OffsetProbe(cf);
                        else if (kv.Key == "size" && v is Vec3Val sz) v = ThickProbe(sz);
                        else if (v is uint refVal && sp.Type == PropType.Ref && remap.TryGetValue(refVal, out var mappedRef)) v = mappedRef;
                        list.Add((kv.Key, v));
                    }
                    if (!inst.Props.ContainsKey("Anchored")) list.Add(("Anchored", true));
                    if (!inst.Props.ContainsKey("CanCollide")) list.Add(("CanCollide", true));
                    if (!inst.Props.ContainsKey("CFrame")) list.Add(("CFrame", OffsetProbe(new CFrameVal(0, 0, 0))));
                    if (!inst.Props.ContainsKey("Color3uint8")) list.Add(("Color3uint8", new Color3u8Val(163, 162, 165)));
                    if (!inst.Props.ContainsKey("Material")) list.Add(("Material", 256));
                    if (!inst.Props.ContainsKey("size")) list.Add(("size", ThickProbe(new Vec3Val(4, 1, 2))));
                    if (!inst.Props.ContainsKey("Name")) list.Add(("Name", inst.ClassName));
                    props = list;
                }
                else
                {
                    props = inst.Props
                        .Where(kv => !(kv.Key == "Archivable" && kv.Value is true))
                        .Select(kv =>
                        {
                            object v = kv.Value;
                            if (!isAdditional && v is uint refVal && cls.PropByName.TryGetValue(kv.Key, out var sp) && sp.Type == PropType.Ref && remap.TryGetValue(refVal, out var mappedRef))
                                v = mappedRef;
                            return (kv.Key, v);
                        });
                }
                uint parent = !isAdditional && flatten && cls.PropByName.ContainsKey("CFrame") && cls.PropByName.ContainsKey("size") ? wsId : inst.ParentId;
                uint id = isAdditional ? inst.Id : remap[inst.Id];
                if (remap.TryGetValue(parent, out var mappedParent)) parent = mappedParent;
                IEnumerable<(string, object)>? preProps = !isAdditional && cls.PropByName.ContainsKey("NetworkOwnerV3")
                    ? [("NetworkOwnerV3", PhysicsWorld.ServerOwnerId)]
                    : null;
                EmitNewInstance(one, id, cls, parent, preProps, props);
            }
            catch (Exception ex)
            {
                skipped++;
                Log.Warn($"world instance {inst.ClassName} '{inst.Props.GetValueOrDefault("Name")}' skipped: {ex.Message}");
                continue;
            }
            // RYZON_ITEM_MAP: where each item sits in its packet, to match a client's "progress" offset to an instance.
            if (DebugFlags.On("RYZON_ITEM_MAP"))
                Log.Info($"item map: packet {packets + 1} @{pkt.Length}-{pkt.Length + one.Length} {inst.ClassName} '{inst.Props.GetValueOrDefault("Name")}' wid=0x{MapCanonicalToPeerId(inst.Id):x} props: {string.Join(", ", inst.Props.Keys.Where(cls.PropByName.ContainsKey).Select(k => $"{k}:{cls.PropByName[k].Type}"))}");
            pkt.WriteBytes(one.ToArray());
            inPacket++;
            sent++;
            if (pkt.Length >= TargetPacketBytes) await FlushAsync();
        }
        await FlushAsync();
        Log.Info($"[{_peer.EndPoint}] -> 0x83 world sent as {sent} NewInstance items in {packets} packets ({skipped} skipped)");
    }

                                                                                                                            
    static readonly bool ThickOn = DebugFlags.On("RYZON_DEBUG_THICK");
                                                                                                                      
    static readonly bool OffsetOn = DebugFlags.On("RYZON_DEBUG_OFFSET");
    static CFrameVal OffsetProbe(CFrameVal c) => OffsetOn ? c with { Y = c.Y - 20, Z = c.Z - 200 } : c;
    static Vec3Val ThickProbe(Vec3Val v) =>
        ThickOn ? new Vec3Val(MathF.Max(v.X, 2), MathF.Max(v.Y, 2), MathF.Max(v.Z, 2)) : v;

    // Must follow the Terrain instance on the same ordered channel: the client drops voxels for a
    // terrain it does not have yet.
    async Task SendTerrainAsync()
    {
        if (_world.TerrainBlocks.Count == 0) return;
        var terrain = _world.ReplicatedInstances.Concat(_world.JoinDataInstances)
            .FirstOrDefault(instance => instance.ClassName == "Terrain");
        if (terrain is null) return;
        uint id = _canonicalToPeerId.TryGetValue(terrain.Id, out uint mapped) ? mapped : terrain.Id;
        int bytes = 0;
        foreach (var block in _world.TerrainBlocks)
        {
            var w = new NetWriter(block.Length + 8);
            w.WriteU8(0x8D);
            w.WriteRef(id);
            w.WriteBytes(block);
            bytes += w.Length;
            await _peer.SendReliableOrderedAsync(w.ToArray(), channel: 0);
        }
        Log.Info($"[{_peer.EndPoint}] -> 0x8D terrain in {_world.TerrainBlocks.Count} packets ({bytes / 1024} KB)");
    }

    async Task SendInstancesJoinDataAsync(List<WorldInstance> instances, string label)
    {
        if (instances.Count == 0) return;
        const int TargetUncompBytes = 64 * 1024;
        var chunk = new NetWriter(TargetUncompBytes + 4096);
        int chunkCount = 0;
        int totalChunks = 0;
        int totalInstances = 0;
                                                                                                                   
                                                                                                                      
                                            
        byte chunkFlag = 2;

        async Task FlushChunkAsync()
        {
            if (chunkCount == 0) return;
            var raw = chunk.ToArray();
            var pkt = new NetWriter(raw.Length / 2 + 32);
            pkt.WriteU8(0x83);
            pkt.WriteU8(0x16);                  
            pkt.WriteU8(chunkFlag);                                      
            pkt.WriteZstdBlock(raw, level: 3);
            pkt.WriteU32LE((uint)chunkCount);
            pkt.WriteU8(0x00);                                                  
            pkt.WriteU8(0x00);                      
            await _peer.SendReliableOrderedAsync(pkt.ToArray(), channel: 0);
            totalChunks++;
            totalInstances += chunkCount;
            chunk = new NetWriter(TargetUncompBytes + 4096);
            chunkCount = 0;
        }

        foreach (var inst in instances)
        {
            if (!_schema.TryGet(inst.ClassName, out var cls)) continue;
            JoinSentIds.Add(inst.Id);
            byte flag = inst.ClassName is "LocalScript" or "ModuleScript" or "Script" ? (byte)3 : (byte)2;
            if (flag != chunkFlag)
            {
                await FlushChunkAsync();                                                              
                chunkFlag = flag;
            }
            WriteJoinDataInstance(chunk, cls, inst);
            chunkCount++;
            if (chunk.Length >= TargetUncompBytes)
                await FlushChunkAsync();
        }
        await FlushChunkAsync();
        Log.Info($"[{_peer.EndPoint}] -> 0x83 JoinDataItemV2 ({label}) sent {totalInstances} instances in {totalChunks} chunks");
    }

                                                                                                                       
                                                                                                                      
                                                                                                                    
                                                                                                              
    void HoldScripts(List<WorldInstance> instances)
    {
        if (_runtime is null) return;
        foreach (var script in instances.Where(i => i.ClassName == "LocalScript"))
        {
                                                                                                                         
                                 
            if (script.Props.GetValueOrDefault("Name") is "RyzonStateBridge" or "RyzonToolBridge" or "PlayerScriptsLoader" or "RbxCharacterSounds") continue;
            if (script.Props.GetValueOrDefault("Disabled") is true) continue;
            script.Props["Disabled"] = true;
            script.Props[World.ServerLuau.ScriptRuntime.HeldMark] = true;
        }
    }

    void WriteJoinDataInstance(NetWriter w, SchemaClass cls, WorldInstance inst)
    {
        w.WriteRef(inst.Id);
        w.WriteU16LE(cls.Id);

                                                                                                  
        bool isBasePart = cls.PropByName.ContainsKey("NetworkOwnerV3");
        foreach (var sp in cls.Props)
        {
            if (inst.Props.TryGetValue(sp.Name, out var val))
            {
                if (NetSchema.RefByBridge(cls.Name, sp.Type)) continue;
                if (sp.Name == "Archivable" && val is bool ab && ab) continue;
                w.WriteU8(sp.LocalIndex);
                WriteTypedValue(w, sp.Type, val);
            }
            else if (isBasePart && sp.Name == "NetworkOwnerV3")
            {
                w.WriteU8(sp.LocalIndex);
                w.WriteU8(2);               
            }
        }
        w.WriteU8(0xFF);
        w.WriteRef(inst.ParentId);
    }

    static bool IsDeathUpdate(string prop, object? value)
    {
        try
        {
            return prop switch
            {
                "Health_XML" => value is not null && Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture) <= 0,
                "NetworkHumanoidState" => value is not null && Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture) == 15,        
                _ => false,
            };
        }
        catch { return false; }
    }

    async Task SendHumanoidHealthAsync(float health)
    {
        if (_humId == 0 || !_schema.TryGet("Humanoid", out var hum) || !hum.PropByName.TryGetValue("Health_XML", out var hp)) return;
        var w = new NetWriter(24);
        w.WriteU8(0x83);
        w.WriteU8(0x03);
        w.WriteRef(_humId);
        w.WriteU16LE(hp.GlobalIndex);
        w.WriteU8(0);
        WriteTypedValue(w, hp.Type, health);
        w.WriteU8(0x00);
        await _peer.SendReliableOrderedAsync(w.ToArray(), channel: 0);
    }

                                                                                                               
    // Real clients never draw their own name. Tell only the owner's client to hide it;
    // the shared character packet other players get keeps the normal setting.
    async Task HideOwnNameAsync()
    {
        if (_humId == 0 || !_schema.TryGet("Humanoid", out var hum) || !hum.PropByName.TryGetValue("DisplayDistanceType", out var ddt)) return;
        var w = new NetWriter(24);
        w.WriteU8(0x83);
        w.WriteU8(0x03);
        w.WriteRef(_humId);
        w.WriteU16LE(ddt.GlobalIndex);
        w.WriteU8(0);
        WriteTypedValue(w, ddt.Type, 2); // HumanoidDisplayDistanceType.None
        w.WriteU8(0x00);
        await _peer.SendReliableOrderedAsync(w.ToArray(), channel: 0);
    }

    public bool IsOwnHumanoid(uint humanoidId) => humanoidId != 0 && humanoidId == _humId;

                                                                                             
    public void ScheduleRespawn()
    {
        if (_disconnected || _joinInfo is null || Interlocked.Exchange(ref _respawnPending, 1) == 1) return;
        float delay = 5f;
        if (_world.ServiceData.TryGetValue("Players", out var players) && players.Props.TryGetValue("RespawnTime", out var rt))
        {
            try { delay = Convert.ToSingle(rt, System.Globalization.CultureInfo.InvariantCulture); } catch { }
        }
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(delay, 0f, 60f)));
                if (!_disconnected) await RespawnAsync();
            }
            catch (Exception ex) { Log.Warn($"[{_peer.EndPoint}] respawn failed: {ex.Message}"); }
            finally { Interlocked.Exchange(ref _respawnPending, 0); }
        });
    }

    async Task RespawnAsync()
    {
        var info = _joinInfo!;
        uint oldCharId = _charId;
        var w = new NetWriter(256);
        w.WriteU8(0x83);
                                                                                                      
        var tools = _toolsInCharacter.ToArray();
        _toolsInCharacter.Clear();
        foreach (uint tool in tools)
        {
            w.WriteU8(0x03);
            w.WriteRef(tool);
            w.WriteU16LE(_schema.ParentPropId);
            w.WriteU8(0);
            w.WriteRef(_backpackId);
            _runtime?.ClientSetParent(_peerId, ((byte)1, tool), ((byte)1, _backpackId));
        }
        if (oldCharId != 0)
        {
            w.WriteU8(0x01);
            w.WriteRef(oldCharId);
        }
        w.WriteU8(0x00);
        _humId = 0;
        await _peer.SendReliableOrderedAsync(w.ToArray(), channel: 0);

        uint charId = AllocDynamicId();
        await SendR6CharacterAsync(info, charId);
        await HideOwnNameAsync();

        var pc = new NetWriter(32);
        pc.WriteU8(0x83);
        pc.WriteU8(0x03);
        pc.WriteRef(_playerId);
        pc.WriteU16LE(_schema.Get("Player").PropByName["Character"].GlobalIndex);
        pc.WriteU8(0);
        pc.WriteRef(charId);
        pc.WriteU8(0x00);
        await _peer.SendReliableOrderedAsync(pc.ToArray(), channel: 0);

        var characterScriptInstances = CloneStarterScriptTree(
            charId, "StarterCharacterScripts", _world.SystemInstances, _world.JoinDataInstances, _world.ReplicatedInstances);
        HoldScripts(characterScriptInstances);
        await SendInstancesJoinDataAsync(characterScriptInstances, "character scripts");
        Log.Info($"[{_peer.EndPoint}] respawned character at {_world.SpawnPoint} (charRef=0x{charId:x}, {tools.Length} tools returned)");

        if (_runtime is not null)
        {
            var own = new List<WorldInstance>(_charRecord ?? new List<WorldInstance>());
            own.AddRange(characterScriptInstances);
            _runtime.CharacterRespawned(_peerId, oldCharId, charId, _hrpId, own);
        }
                                                                                                   
        await Roster.RespawnedAsync(this, charId, _charPacket!, DeletePacket, SetCharacterPacket);
    }

    async Task SendR6CharacterAsync(JoinInfo info, uint charId)
    {
        uint wsId = _world.ServiceIds["Workspace"];
        var sp = _world.SpawnPoint;
        float cx = sp.X, cy = sp.Y, cz = sp.Z;

        uint hrpId = AllocDynamicId();
        uint torsoId = AllocDynamicId();
        uint headId = AllocDynamicId();
        uint headMeshId = AllocDynamicId();
        uint faceDecalId = AllocDynamicId();
        uint lArmId = AllocDynamicId();
        uint rArmId = AllocDynamicId();
        uint lLegId = AllocDynamicId();
        uint rLegId = AllocDynamicId();
        uint humId = AllocDynamicId();
        uint animId = AllocDynamicId();
        uint bcId = AllocDynamicId();
        var look = await Appearance.LoadAsync(Appearance.Api, info.UserId);
        bool wantsR15 = WantsR15(look);
        if (wantsR15 && R15Rig.Template is null) Log.Warn($"[{_peer.EndPoint}] R15 wanted but no R15 rig is loaded; sending R6");
        if (wantsR15 && R15Rig.Template is { } rig)
        {
            Log.Info($"[{_peer.EndPoint}] sending R15 character ({look.Emotes.Count} equipped emotes)");
            try
            {
                await SendR15CharacterAsync(info, charId, look, rig);
                return;
            }
            catch (Exception e) when (_charId != charId)                                       
            {
                Log.Warn($"[{_peer.EndPoint}] R15 character failed, sending R6: {e}");
            }
        }
        uint rootJointId = AllocDynamicId();
        uint neckId = AllocDynamicId();
        uint lShoulderId = AllocDynamicId();
        uint rShoulderId = AllocDynamicId();
        uint lHipId = AllocDynamicId();
        uint rHipId = AllocDynamicId();

        var w = new NetWriter(4096);
        w.WriteU8(0x83);
        var record = new List<WorldInstance>();
        void EmitRec(NetWriter wr, uint id, SchemaClass cls, uint parent,
            IEnumerable<(string Name, object Val)>? pre, IEnumerable<(string Name, object Val)> props)
        {
            var list = props.ToList();
            var wi = new WorldInstance { Id = id, ClassName = cls.Name, ParentId = parent };
            foreach (var (k, v) in list) wi.Props[k] = v;
            record.Add(wi);
            EmitNewInstance(wr, id, cls, parent, pre, list);
        }

                          
        var mCls = _schema.Get("Model");
        EmitRec(w, charId, mCls, wsId, null, [
            ("PrimaryPart", hrpId),
            ("Name", info.UserName)
        ]);

                                                                                                        
        var partCls = _schema.Get("Part");
        void EmitCharPart(uint id, string name, float px, float py, float pz, float sx, float sy, float sz,
            byte r, byte g, byte b, bool canCollide, float transparency = 0f, int topSurf = 0, int botSurf = 0)
        {
            var props = new List<(string, object)>
            {
                ("Anchored", false),
                ("BottomSurface", botSurf),
                ("CFrame", new CFrameVal(px, py, pz)),
                ("CanCollide", canCollide),
                ("Color3uint8", new Color3u8Val(r, g, b)),
                ("Material", 256),
                ("TopSurface", topSurf),
                ("size", new Vec3Val(sx, sy, sz)),
                ("Name", name),
            };
            if (transparency > 0f) props.Add(("Transparency", transparency));
            EmitRec(w, id, partCls, charId, [("NetworkOwnerV3", _peerId)], props);
        }

                                                                                                   
        EmitCharPart(hrpId, "HumanoidRootPart", cx, cy, cz, 2f, 2f, 1f, 163, 162, 165, canCollide: false, transparency: 1f);
        EmitCharPart(torsoId, "Torso", cx, cy, cz, 2f, 2f, 1f, look.ColorOf("Torso").R, look.ColorOf("Torso").G, look.ColorOf("Torso").B, canCollide: true);
        EmitCharPart(headId, "Head", cx, cy + 1.5f, cz, 2f, 1f, 1f, look.ColorOf("Head").R, look.ColorOf("Head").G, look.ColorOf("Head").B, canCollide: true);
        EmitCharPart(lArmId, "Left Arm", cx - 1.5f, cy, cz, 1f, 2f, 1f, look.ColorOf("Left Arm").R, look.ColorOf("Left Arm").G, look.ColorOf("Left Arm").B, canCollide: false);
        EmitCharPart(rArmId, "Right Arm", cx + 1.5f, cy, cz, 1f, 2f, 1f, look.ColorOf("Right Arm").R, look.ColorOf("Right Arm").G, look.ColorOf("Right Arm").B, canCollide: false);
        EmitCharPart(lLegId, "Left Leg", cx - 0.5f, cy - 2f, cz, 1f, 2f, 1f, look.ColorOf("Left Leg").R, look.ColorOf("Left Leg").G, look.ColorOf("Left Leg").B, canCollide: false);
        EmitCharPart(rLegId, "Right Leg", cx + 0.5f, cy - 2f, cz, 1f, 2f, 1f, look.ColorOf("Right Leg").R, look.ColorOf("Right Leg").G, look.ColorOf("Right Leg").B, canCollide: false);

                                               
        EmitRec(w, headMeshId, _schema.Get("SpecialMesh"), headId, null, [
            ("MeshType", 0),
            ("Scale", new Vec3Val(1.25f, 1.25f, 1.25f)),
            ("Name", "Mesh"),
        ]);

                          
        EmitRec(w, faceDecalId, _schema.Get("Decal"), headId, null, [
            ("TextureContent", look.Face ?? "rbxasset://textures/face.png"),
            ("Face", 5),
            ("Name", "face"),
        ]);

                            
        var m6Cls = _schema.Get("Motor6D");
        void EmitMotor(uint id, string name, uint parent, uint p0, uint p1, CFrameVal c0, CFrameVal c1)
        {
            EmitRec(w, id, m6Cls, parent, null, [
                ("C0", c0),
                ("C1", c1),
                ("Enabled", true),
                ("Part0", p0),
                ("Part1", p1),
                ("Name", name),
            ]);
        }

                                          
        var r6Root = new CFrameVal(0, 0, 0, -1, 0, 0, 0, 0, 1, 0, 1, 0);
        EmitMotor(rootJointId, "RootJoint", hrpId, hrpId, torsoId, r6Root, r6Root);
        EmitMotor(neckId, "Neck", torsoId, torsoId, headId,
            new CFrameVal(0, 1, 0, -1, 0, 0, 0, 0, 1, 0, 1, 0),
            new CFrameVal(0, -0.5f, 0, -1, 0, 0, 0, 0, 1, 0, 1, 0));
        EmitMotor(rShoulderId, "Right Shoulder", torsoId, torsoId, rArmId,
            new CFrameVal(1f, 0.5f, 0f, 0, 0, 1, 0, 1, 0, -1, 0, 0),
            new CFrameVal(-0.5f, 0.5f, 0f, 0, 0, 1, 0, 1, 0, -1, 0, 0));
        EmitMotor(lShoulderId, "Left Shoulder", torsoId, torsoId, lArmId,
            new CFrameVal(-1f, 0.5f, 0f, 0, 0, -1, 0, 1, 0, 1, 0, 0),
            new CFrameVal(0.5f, 0.5f, 0f, 0, 0, -1, 0, 1, 0, 1, 0, 0));
        EmitMotor(rHipId, "Right Hip", torsoId, torsoId, rLegId,
            new CFrameVal(1f, -1f, 0f, 0, 0, 1, 0, 1, 0, -1, 0, 0),
            new CFrameVal(0.5f, 1f, 0f, 0, 0, 1, 0, 1, 0, -1, 0, 0));
        EmitMotor(lHipId, "Left Hip", torsoId, torsoId, lLegId,
            new CFrameVal(-1f, -1f, 0f, 0, 0, -1, 0, 1, 0, 1, 0, 0),
            new CFrameVal(-0.5f, 1f, 0f, 0, 0, -1, 0, 1, 0, 1, 0, 0));

                        
        EmitRec(w, humId, _schema.Get("Humanoid"), charId, null, [
            ("AutoRotate", true),
            ("DisplayName", info.DisplayName),
            ("EvaluateStateMachine", true),
            ("Health_XML", 100f),
            ("HipHeight", 0f),
            ("JumpPower", GetStarterPlayerFloat("CharacterJumpPower", 50f)),
            ("MaxHealth", 100f),
            ("RigType", 0),
            ("UseJumpPower", GetStarterPlayerBool("CharacterUseJumpPower", true)),
            ("WalkSpeed", GetStarterPlayerFloat("CharacterWalkSpeed", 16f)),
            ("Name", "Humanoid"),
        ]);

                                  
        EmitRec(w, animId, _schema.Get("Animator"), humId, null, [("Name", "Animator")]);

                     
        Color3Val Tint(string part) { var c = look.ColorOf(part); return new Color3Val(c.R / 255f, c.G / 255f, c.B / 255f); }
        EmitRec(w, bcId, _schema.Get("BodyColors"), charId, null, [
            ("HeadColor3", Tint("Head")),
            ("LeftArmColor3", Tint("Left Arm")),
            ("LeftLegColor3", Tint("Left Leg")),
            ("RightArmColor3", Tint("Right Arm")),
            ("RightLegColor3", Tint("Right Leg")),
            ("TorsoColor3", Tint("Torso")),
            ("Name", "Body Colors"),
        ]);

        if (look.Shirt is not null)
            EmitRec(w, AllocDynamicId(), _schema.Get("Shirt"), charId, null, [("ShirtTemplate", look.Shirt), ("Name", "Shirt")]);
        if (look.Pants is not null)
            EmitRec(w, AllocDynamicId(), _schema.Get("Pants"), charId, null, [("PantsTemplate", look.Pants), ("Name", "Pants")]);
        if (look.TShirt is not null)
            EmitRec(w, AllocDynamicId(), _schema.Get("ShirtGraphic"), charId, null, [("Graphic", look.TShirt), ("Name", "Shirt Graphic")]);

                                                                                                           
        var bodyAt = new Dictionary<string, (uint Id, Vector3 At)>
        {
            ["Head"] = (headId, new(cx, cy + 1.5f, cz)), ["Torso"] = (torsoId, new(cx, cy, cz)),
            ["Left Arm"] = (lArmId, new(cx - 1.5f, cy, cz)), ["Right Arm"] = (rArmId, new(cx + 1.5f, cy, cz)),
            ["Left Leg"] = (lLegId, new(cx - 0.5f, cy - 2f, cz)), ["Right Leg"] = (rLegId, new(cx + 0.5f, cy - 2f, cz)),
        };
        foreach (var accessory in look.Accessories)
        {
            var handle = accessory.Children.FirstOrDefault(c => c.ClassName is "Part" or "MeshPart" && c.Props.GetValueOrDefault("Name") as string == "Handle");
            if (handle is null) continue;
            
            if (handle.Children.Any(c => c.ClassName == "WrapLayer")) continue;
            var attachment = handle.Children.FirstOrDefault(c => c.ClassName == "Attachment"
                && c.Props.GetValueOrDefault("Name") is string n && Appearance.Sockets.ContainsKey(n));
            var socket = attachment is null ? ("Head", 0f, 0.5f, 0f) : Appearance.Sockets[(string)attachment.Props["Name"]];
            var body = bodyAt[socket.Item1];
            var c1 = new CFrameVal(socket.Item2, socket.Item3, socket.Item4);
            var c0 = attachment?.Props.GetValueOrDefault("CFrame") as CFrameVal
                ?? accessory.Props.GetValueOrDefault("AttachmentPoint") as CFrameVal ?? new CFrameVal(0, 0, 0);
                                                                                     
                                                                     
            var back = new Vector3(c0.R00 * c0.X + c0.R10 * c0.Y + c0.R20 * c0.Z, c0.R01 * c0.X + c0.R11 * c0.Y + c0.R21 * c0.Z, c0.R02 * c0.X + c0.R12 * c0.Y + c0.R22 * c0.Z);
            var at = body.At + new Vector3(c1.X, c1.Y, c1.Z) - back;
            var held = new CFrameVal(at.X, at.Y, at.Z, c0.R00, c0.R10, c0.R20, c0.R01, c0.R11, c0.R21, c0.R02, c0.R12, c0.R22);

            uint accId = AllocDynamicId(), handleId = AllocDynamicId();
            var accProps = new List<(string, object)> { ("Name", accessory.Props.GetValueOrDefault("Name") as string ?? "Accessory") };
            if (accessory.Props.GetValueOrDefault("AttachmentPoint") is CFrameVal point) accProps.Add(("AttachmentPoint", point));
            EmitRec(w, accId, _schema.Get("Accessory"), charId, null, accProps);

            var handleProps = new List<(string, object)>
            {
                ("Name", "Handle"), ("Anchored", false), ("CanCollide", false), ("Massless", true), ("CFrame", held),
            };
            Copy(handle, handleProps, "size", "Color3uint8", "Material", "Transparency", "Reflectance", "shape", "MeshId", "TextureID", "InitialSize");
            EmitRec(w, handleId, _schema.Get(handle.ClassName), accId, [("NetworkOwnerV3", _peerId)], handleProps);
            foreach (var child in handle.Children)
            {
                if (child.ClassName == "SpecialMesh")
                {
                    var meshProps = new List<(string, object)> { ("Name", "Mesh") };
                    Copy(child, meshProps, "MeshType", "MeshId", "TextureId", "Offset", "Scale", "VertexColor");
                    EmitRec(w, AllocDynamicId(), _schema.Get("SpecialMesh"), handleId, null, meshProps);
                }
                else if (child.ClassName == "Attachment" && child.Props.GetValueOrDefault("CFrame") is CFrameVal where)
                {
                    uint attachmentId = AllocDynamicId();
                    EmitRec(w, attachmentId, _schema.Get("Attachment"), handleId, null,
                        [("CFrame", where), ("Name", child.Props.GetValueOrDefault("Name") as string ?? "Attachment")]);
                    foreach (var inner in child.Children) EmitEffect(inner, attachmentId);
                }
                else EmitEffect(child, handleId);
            }
            EmitRec(w, AllocDynamicId(), _schema.Get("Weld"), handleId, null, [
                ("C0", c0), ("C1", c1), ("Enabled", true), ("Part0", handleId), ("Part1", body.Id), ("Name", "AccessoryWeld"),
            ]);
        }
        void EmitEffect(WorldInstance effect, uint parent)
        {
            if (!Effects.IsEffect(effect.ClassName) || !_schema.TryGet(effect.ClassName, out var cls)) return;
            uint id = AllocDynamicId();
            EmitRec(w, id, cls, parent, null, Effects.Props(effect));
            var extra = Effects.Look(effect);
            if (extra.Length > 0)
                EmitRec(w, AllocDynamicId(), _schema.Get("StringValue"), id, null, [("Value", extra), ("Name", Effects.LookName)]);
        }
        static void Copy(WorldInstance from, List<(string, object)> to, params string[] names)
        {
            foreach (var name in names)
                if (from.Props.TryGetValue(name, out var value) && value is not null)
                    to.Add((name, value is string s && (name.EndsWith("Id", StringComparison.Ordinal) || name == "TextureID") ? Appearance.Normalise(s) : value));
        }

        w.WriteU8(0x00);                      
        _charPacket = w.ToArray();
        await _peer.SendReliableOrderedAsync(_charPacket, channel: 0);

        _hrpId = hrpId;
        _humId = humId;
        _charId = charId;
        _charRecord = record;
        _physics?.RegisterCharacter(_peerId, hrpId, new Vector3(cx, cy, cz));
        _physicsReady = true;
    }

                                                                                                                                  
    bool WantsR15(Appearance look)
    {
        int setting = _world.ServiceData.TryGetValue("StarterPlayer", out var sp) && sp.Props.TryGetValue("GameSettingsAvatar", out var v)
            ? Convert.ToInt32(v, System.Globalization.CultureInfo.InvariantCulture) : 2;
        // R15 is the default: only a game explicitly set to R6 in Studio gives R6. "Player's choice" and places with no setting
        // get R15 too (a game set to R15 is built for it: its scripts look for UpperTorso, R15 animations...).
        return !DebugFlags.On("RYZON_FORCE_R6") && setting != 0;
    }

                                                                                                                         
                                                                                                                         
    async Task SendR15CharacterAsync(JoinInfo info, uint charId, Appearance look, WorldInstance rig)
    {
        uint wsId = _world.ServiceIds["Workspace"];
        var sp = _world.SpawnPoint;
        rig = R15Look.Dress(rig, look);
        var hrpTemplate = rig.Children.First(c => c.Props.GetValueOrDefault("Name") as string == "HumanoidRootPart");
        var hrpAt = hrpTemplate.Props.GetValueOrDefault("CFrame") as CFrameVal ?? new CFrameVal(0, 0, 0);
                                                                                                
        float dx = sp.X - hrpAt.X, dy = sp.Y - hrpAt.Y, dz = sp.Z - hrpAt.Z;

        var ids = new Dictionary<WorldInstance, uint>();
        var byReferent = new Dictionary<string, uint>(StringComparer.Ordinal);
        void Assign(WorldInstance x)
        {
            ids[x] = x == rig ? charId : AllocDynamicId();
            if (!string.IsNullOrEmpty(x.Referent)) byReferent[x.Referent] = ids[x];
            foreach (var c in x.Children) Assign(c);
        }
        Assign(rig);

        var w = new NetWriter(16384);
        w.WriteU8(0x83);
        var record = new List<WorldInstance>();
        void EmitRec(uint id, SchemaClass cls, uint parent, IEnumerable<(string Name, object Val)>? pre, List<(string Name, object Val)> props)
        {
            var wi = new WorldInstance { Id = id, ClassName = cls.Name, ParentId = parent };
            foreach (var (k, v) in props) wi.Props[k] = v;
            record.Add(wi);
            EmitNewInstance(w, id, cls, parent, pre, props);
        }

        uint hrpId = ids[hrpTemplate], humId = 0;
        var parts = new Dictionary<string, (uint Id, CFrameVal At)>(StringComparer.Ordinal);
        var attachments = new Dictionary<string, (uint Part, CFrameVal Local)>(StringComparer.Ordinal);
        bool hasAnimator = false;

        void EmitHatEffect(WorldInstance effect, uint parent)
        {
            if (!Effects.IsEffect(effect.ClassName) || !_schema.TryGet(effect.ClassName, out var cls)) return;
            uint id = AllocDynamicId();
            EmitRec(id, cls, parent, null, Effects.Props(effect));
            var extra = Effects.Look(effect);
            if (extra.Length > 0)
                EmitRec(AllocDynamicId(), _schema.Get("StringValue"), id, null, [("Value", extra), ("Name", Effects.LookName)]);
        }

        void Emit(WorldInstance x, uint parent, WorldInstance? owner)
        {
            if (!_schema.TryGet(x.ClassName, out var cls)) return;
            string name = x.Props.GetValueOrDefault("Name") as string ?? x.ClassName;
            var props = new List<(string Name, object Val)>();
            foreach (var (k, v) in x.Props)
            {
                if (v is null || k == "Name") continue;
                object value = v;
                if (v is PendingRef pr)
                {
                    if (!byReferent.TryGetValue(pr.Referent, out var target)) continue;
                    value = target;
                }
                else if (v is string s && k is "MeshId" or "TextureID" or "TextureId" or "CageMeshId") value = Appearance.Normalise(s);
                props.Add((k, value));
            }
            void Set(string key, object value) { props.RemoveAll(p => p.Name == key); props.Add((key, value)); }
            Set("Name", name);
            IEnumerable<(string, object)>? pre = null;
            bool isPart = x.ClassName is "Part" or "MeshPart";
            if (isPart && x.Props.GetValueOrDefault("CFrame") is CFrameVal at)
            {
                var moved = at with { X = at.X + dx, Y = at.Y + dy, Z = at.Z + dz };
                Set("CFrame", moved);
                Set("Anchored", false);
                if (name != "HumanoidRootPart")
                {
                    var c = look.ColorOf(R15Rig.ColorSlot(name));
                    Set("Color3uint8", c);
                }
                else Set("Transparency", 1f);
                pre = [("NetworkOwnerV3", _peerId)];
                parts[name] = (ids[x], moved);
            }
            if (x.ClassName == "Attachment" && x.Props.GetValueOrDefault("CFrame") is CFrameVal local && owner is not null
                && owner.ClassName is "Part" or "MeshPart" && !(name.EndsWith("RigAttachment", StringComparison.Ordinal)))
                attachments.TryAdd(name, (ids[owner], local));
            if (x.ClassName == "Decal" && name == "face") Set("TextureContent", look.Face ?? (x.Props.GetValueOrDefault("Texture") as string ?? "rbxasset://textures/face.png"));
            if (x.ClassName == "Humanoid")
            {
                humId = ids[x];
                Set("DisplayName", info.DisplayName);
                Set("RigType", 1);
                Set("Health_XML", 100f);
                Set("MaxHealth", 100f);
                Set("JumpPower", GetStarterPlayerFloat("CharacterJumpPower", 50f));
                Set("UseJumpPower", GetStarterPlayerBool("CharacterUseJumpPower", true));
                Set("WalkSpeed", GetStarterPlayerFloat("CharacterWalkSpeed", 16f));
            }
            if (x.ClassName == "Animator") hasAnimator = true;
            if (x.ClassName == "NumberValue")
            {
                // Keep the humanoid's scale values in step with the sizes R15Look applied.
                float? scale = name switch
                {
                    "BodyWidthScale" => look.WidthScale, "BodyHeightScale" => look.HeightScale,
                    "BodyDepthScale" => look.DepthScale, "HeadScale" => look.HeadScale,
                    "BodyTypeScale" => look.BodyTypeScale, "BodyProportionScale" => look.ProportionScale, _ => null,
                };
                if (scale is { } worn) Set("Value", (double)worn);
            }
            if (x == rig) { props.Clear(); props.Add(("Name", info.UserName)); props.Add(("PrimaryPart", hrpId)); }
            EmitRec(ids[x], cls, parent, pre, props);
            foreach (var child in x.Children)
                if (child.ClassName != "Vector3Value") Emit(child, ids[x], x);
        }
                                                                                                                
        Emit(rig, wsId, null);
        if (humId != 0 && !hasAnimator) EmitRec(AllocDynamicId(), _schema.Get("Animator"), humId, null, [("Name", "Animator")]);

        Color3Val Tint(string part) { var c = look.ColorOf(part); return new Color3Val(c.R / 255f, c.G / 255f, c.B / 255f); }
        EmitRec(AllocDynamicId(), _schema.Get("BodyColors"), charId, null, [
            ("HeadColor3", Tint("Head")), ("LeftArmColor3", Tint("Left Arm")), ("LeftLegColor3", Tint("Left Leg")),
            ("RightArmColor3", Tint("Right Arm")), ("RightLegColor3", Tint("Right Leg")), ("TorsoColor3", Tint("Torso")),
            ("Name", "Body Colors"),
        ]);
        if (look.Shirt is not null) EmitRec(AllocDynamicId(), _schema.Get("Shirt"), charId, null, [("ShirtTemplate", look.Shirt), ("Name", "Shirt")]);
        if (look.Pants is not null) EmitRec(AllocDynamicId(), _schema.Get("Pants"), charId, null, [("PantsTemplate", look.Pants), ("Name", "Pants")]);
        if (look.TShirt is not null) EmitRec(AllocDynamicId(), _schema.Get("ShirtGraphic"), charId, null, [("Graphic", look.TShirt), ("Name", "Shirt Graphic")]);
        if (look.Animations.Count > 0)
        {
            uint animationsId = AllocDynamicId();
            EmitRec(animationsId, _schema.Get("Folder"), charId, null, [("Name", "RyzonAnims")]);
            foreach (var (state, animation) in look.Animations)
                EmitRec(AllocDynamicId(), _schema.Get("StringValue"), animationsId, null, [("Value", animation), ("Name", state)]);
        }
        // The avatar editor's emote wheel, for the in-game Emotes menu and Humanoid:PlayEmote. A player who has equipped none
        // gets Roblox's free emotes, so the wheel (and /e hello, /e salute, ...) works for everyone.
        if (humId != 0 && _schema.TryGet("HumanoidDescription", out var descriptionCls))
        {
            var (emoteData, equippedData) = Appearance.EmoteData(look.Emotes.Count > 0 ? look.Emotes : Appearance.FreeEmotes.AsEnumerable());
            EmitRec(AllocDynamicId(), descriptionCls, humId, null, [("Name", "HumanoidDescription"), ("EmotesDataInternal", emoteData), ("EquippedEmotesDataInternal", equippedData)]);
        }

        foreach (var accessory in look.Accessories)
        {
            var handle = accessory.Children.FirstOrDefault(c => c.ClassName is "Part" or "MeshPart" && c.Props.GetValueOrDefault("Name") as string == "Handle");
            if (handle is null || !_schema.TryGet(handle.ClassName, out var handleCls)) continue;
            var own = handle.Children.FirstOrDefault(c => c.ClassName == "Attachment" && c.Props.GetValueOrDefault("Name") is string n && attachments.ContainsKey(n));
            CFrameVal c0, c1; uint bodyId; CFrameVal bodyAt;
            if (own is not null)
            {
                var (partId, local) = attachments[(string)own.Props["Name"]];
                bodyId = partId;
                bodyAt = parts.Values.First(p => p.Id == partId).At;
                c0 = own.Props.GetValueOrDefault("CFrame") as CFrameVal ?? new CFrameVal(0, 0, 0);
                c1 = local;
            }
            else
            {
                                                                            
                if (!parts.TryGetValue("Head", out var head)) continue;
                bodyId = head.Id; bodyAt = head.At;
                c0 = accessory.Props.GetValueOrDefault("AttachmentPoint") as CFrameVal ?? new CFrameVal(0, 0, 0);
                c1 = new CFrameVal(0, 0.5f, 0);
            }
                                                                    
            var factor = R15Look.Factor(look, parts.FirstOrDefault(p => p.Value.Id == bodyId).Key, BodyScaling.TypeOf(handle));
            CFrameVal Scaled(CFrameVal c) => c with { X = c.X * factor.X, Y = c.Y * factor.Y, Z = c.Z * factor.Z };
            c0 = Scaled(c0);
            var held = R15Rig.Mul(R15Rig.Mul(bodyAt, c1), R15Rig.Inverse(c0));

            uint accId = AllocDynamicId(), handleId = AllocDynamicId();
            var accProps = new List<(string, object)> { ("Name", accessory.Props.GetValueOrDefault("Name") as string ?? "Accessory") };
            if (accessory.Props.GetValueOrDefault("AttachmentPoint") is CFrameVal point) accProps.Add(("AttachmentPoint", point));
            EmitRec(accId, _schema.Get("Accessory"), charId, null, accProps);
            var handleProps = new List<(string, object)> { ("Name", "Handle"), ("Anchored", false), ("CanCollide", false), ("Massless", true), ("CFrame", held) };
            foreach (var key in new[] { "size", "Color3uint8", "Material", "Transparency", "Reflectance", "shape", "MeshId", "TextureID", "InitialSize", look.Layered ? "HasSkinnedMesh" : "size" }.Distinct())
                if (handle.Props.TryGetValue(key, out var value) && value is not null)
                    handleProps.Add((key, value is string s && key is "MeshId" or "TextureID" ? Appearance.Normalise(s)
                        : value is Vec3Val v && key == "size" ? new Vec3Val(v.X * factor.X, v.Y * factor.Y, v.Z * factor.Z) : value));
            EmitRec(handleId, handleCls, accId, [("NetworkOwnerV3", _peerId)], handleProps);
            foreach (var child in handle.Children)
            {
                if (child.ClassName == "SurfaceAppearance")
                {
                    var look3d = new List<(string, object)> { ("Name", "SurfaceAppearance") };
                    foreach (var key in new[] { "AlphaMode", "ColorMap", "MetalnessMap", "NormalMap", "RoughnessMap" })
                        if (child.Props.TryGetValue(key, out var value) && value is not null && value is not "")
                            look3d.Add((key, value is string s ? Appearance.Normalise(s) : value));
                    EmitRec(AllocDynamicId(), _schema.Get("SurfaceAppearance"), handleId, null, look3d);
                }
                else if (child.ClassName == "SpecialMesh")
                {
                    var meshProps = new List<(string, object)> { ("Name", "Mesh") };
                    foreach (var key in new[] { "MeshType", "MeshId", "TextureId", "Offset", "Scale", "VertexColor" })
                        if (child.Props.TryGetValue(key, out var value) && value is not null)
                            meshProps.Add((key, value is string s && key is "MeshId" or "TextureId" ? Appearance.Normalise(s)
                                : value is Vec3Val v && key is "Offset" or "Scale" ? new Vec3Val(v.X * factor.X, v.Y * factor.Y, v.Z * factor.Z) : value));
                    EmitRec(AllocDynamicId(), _schema.Get("SpecialMesh"), handleId, null, meshProps);
                }
                else if (child.ClassName == "WrapLayer" && look.Layered)
                {
                    var layer = _schema.Get("WrapLayer");
                    var wrap = new List<(string, object)> { ("Name", child.Props.GetValueOrDefault("Name") as string ?? "WrapLayer") };
                    foreach (var prop in layer.Props)
                        if (prop.Name != "Name" && child.Props.TryGetValue(prop.Name, out var value) && value is not null)
                            wrap.Add((prop.Name, value is string s && prop.Name is "CageMeshId" or "ReferenceMeshId" ? Appearance.Normalise(s) : value));
                    foreach (var (id, content) in new[] { ("CageMeshId", "CageMeshContent"), ("ReferenceMeshId", "ReferenceMeshContent") })
                        if (child.Props.GetValueOrDefault(id) is string url && url.Length > 0)
                        {
                            wrap.RemoveAll(p => p.Item1 == content);
                            wrap.Add((content, Appearance.Normalise(url)));
                        }
                    EmitRec(AllocDynamicId(), layer, handleId, null, wrap);
                }
                else if (child.ClassName == "Attachment" && child.Props.GetValueOrDefault("CFrame") is CFrameVal where)
                {
                    uint attachmentId = AllocDynamicId();
                    EmitRec(attachmentId, _schema.Get("Attachment"), handleId, null, [("CFrame", Scaled(where)), ("Name", child.Props.GetValueOrDefault("Name") as string ?? "Attachment")]);
                    foreach (var inner in child.Children) EmitHatEffect(inner, attachmentId);
                }
                else EmitHatEffect(child, handleId);
            }
            EmitRec(AllocDynamicId(), _schema.Get("Weld"), handleId, null, [("C0", c0), ("C1", c1), ("Enabled", true), ("Part0", handleId), ("Part1", bodyId), ("Name", "AccessoryWeld")]);
        }

        w.WriteU8(0x00);
        _charPacket = w.ToArray();
        await _peer.SendReliableOrderedAsync(_charPacket, channel: 0);
        Log.Info($"[{_peer.EndPoint}] -> 0x83 R15 character ({record.Count} instances, {look.Accessories.Count} accessories, animations: {string.Join(",", look.Animations.Keys)}, width {look.WidthScale} height {look.HeightScale})");

        _hrpId = hrpId;
        _humId = humId;
        _charId = charId;
        _charRecord = record;
        _physics?.RegisterCharacter(_peerId, hrpId, new Vector3(sp.X, sp.Y, sp.Z));
        _physicsReady = true;
    }

    string? _voiceConnection;
    long? _userIdForVoice;
    readonly HashSet<byte> _seenIgnored = new();

                                                                                                          
                                                                                                              
                                                                                                        
    async Task StartVoiceAsync(JoinInfo info, bool voiceEligible)
    {
        if (!voiceEligible || Voice.Server is not { } vb || _disconnected) return;
        _voiceConnection = vb.Join(info.UserId, this);
        _userIdForVoice = info.UserId;
        Voice.ConnectionByUser[info.UserId] = _voiceConnection;      // the browser voice page (Voice.ServeWebAsync) finds the player here
        if (_disconnected && Interlocked.Exchange(ref _voiceConnection, null) is { } late)
        {
            vb.Leave(late);
            Voice.ConnectionByUser.TryRemove(new KeyValuePair<long, string>(info.UserId, late));
        }
        Log.Info($"[{_peer.EndPoint}] voice enabled for {info.UserName}");
        await Task.CompletedTask;
    }

                                                                                                                         
    public Vector3? VoicePosition() =>
        _disconnected || _humId == 0 || Volatile.Read(ref _respawnPending) != 0 ? null : _physics?.GetPeerCharacterPosition(_peerId);

    public void SendVoiceEvent(Voice.EventDef def, (byte Type, object Val)[] args)
    {
        if (_disconnected || !_world.ServiceIds.TryGetValue("VoiceChatService", out var svc) || !_schema.TryGet("VoiceChatService", out var cls)
            || !cls.EventByName.TryGetValue(def.Name, out var ev)) return;
        Log.Info($"[{_peer.EndPoint}] voice -> client {def.Name} ({args.Length} args)");
        SendEventInvocation(svc, ev.GlobalIndex, args);
    }

    // A server-played AnimationTrack (an NPC's or any Animator a server script drives), sent the way a 0.742 client sends its
    // own character's tracks: Animator.OnCombinedUpdate with the animation, playing, fade time, weight, speed, time
    // position, priority, looped and the update's change mask (34 when a track starts, 160 afterwards, as clients send).
    public void SendAnimatorTrack(uint animatorRef, string animation, bool playing, float fade, float weight, float speed,
        float timePosition, int priority, bool looped, uint mask)
    {
        if (!_schema.TryGet("Animator", out var cls) || !cls.EventByName.TryGetValue("OnCombinedUpdate", out var ev)) return;
        var w = new NetWriter(96 + animation.Length);
        w.WriteU8(0x83);
        w.WriteU8(0x07);
        w.WriteRef(animatorRef);
        w.WriteU16LE(ev.GlobalIndex);
        w.WriteU8(0x00);
        w.WriteString(animation);
        w.WriteU8(playing ? (byte)1 : (byte)0);
        w.WriteF32LE(fade);
        w.WriteF32LE(weight);
        w.WriteF32LE(speed);
        w.WriteF32LE(timePosition);
        w.WriteVarInt((ulong)Math.Max(0, priority));
        w.WriteU8(looped ? (byte)1 : (byte)0);
        w.WriteVarInt(mask);
        w.WriteU8(0x00);
        _ = _peer.SendReliableOrderedAsync(w.ToArray(), channel: 0);
    }

    // Terrain edited by a server script (Terrain:Fill*, WriteVoxels, Clear): the changed chunks, whole, as 0x8D.
    public void SendTerrainUpdate(uint terrainId, List<byte[]> blocks)
    {
        uint id = _canonicalToPeerId.TryGetValue(terrainId, out uint mapped) ? mapped : terrainId;
        foreach (var block in blocks)
        {
            var w = new NetWriter(block.Length + 8);
            w.WriteU8(0x8D);
            w.WriteRef(id);
            w.WriteBytes(block);
            _ = _peer.SendReliableOrderedAsync(w.ToArray(), channel: 0);
        }
    }

    // MarketplaceService:Prompt*Purchase on the server: the Requested event that opens this client's purchase prompt.
    public void SendPurchasePrompt(string eventName, uint playerRef, long id, bool equip)
    {
        if (!_world.ServiceIds.TryGetValue("MarketplaceService", out var svc) || !_schema.TryGet("MarketplaceService", out var cls)
            || !cls.EventByName.TryGetValue(eventName, out var ev)) return;
        Log.Info($"[{_peer.EndPoint}] -> MarketplaceService.{eventName} {id}");
        if (eventName is "PromptProductPurchaseRequested" or "PromptPurchaseRequested")
            SendEventInvocation(svc, ev.GlobalIndex, (PropType.Ref, playerRef), (PropType.Int64, id), (PropType.Bool, equip), (PropType.Enum, 0));
        else if (eventName == "PromptPremiumPurchaseRequested")
            SendEventInvocation(svc, ev.GlobalIndex, (PropType.Ref, playerRef));
        else
            SendEventInvocation(svc, ev.GlobalIndex, (PropType.Ref, playerRef), (PropType.Int64, id));
    }

    public void SendBadgeAwarded(string message, long userId, long badgeId)
    {
        if (!_world.ServiceIds.TryGetValue("BadgeService", out var svc) || !_schema.TryGet("BadgeService", out var cls)
            || !cls.EventByName.TryGetValue("BadgeAwarded", out var ev)) return;
        SendEventInvocation(svc, ev.GlobalIndex, (PropType.String, message), (PropType.Int64, userId), (PropType.Int64, badgeId));
    }

    float GetStarterPlayerFloat(string name, float fallback)
    {
        if (!_world.ServiceData.TryGetValue("StarterPlayer", out var service) ||
            !service.Props.TryGetValue(name, out var value))
            return fallback;
        return Convert.ToSingle(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    bool GetStarterPlayerBool(string name, bool fallback)
    {
        if (!_world.ServiceData.TryGetValue("StarterPlayer", out var service) ||
            !service.Props.TryGetValue(name, out var value))
            return fallback;
        return Convert.ToBoolean(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    internal static void EmitNewInstance(
        NetWriter w, uint id, SchemaClass cls, uint parentId,
        IEnumerable<(string Name, object Val)>? preProps,
        IEnumerable<(string Name, object Val)> props)
    {
        w.WriteU8(0x02);
        w.WriteRef(id);
        w.WriteU16LE(cls.Id);
        if (preProps is not null)
        {
            foreach (var (sp, val) in ResolveSorted(cls, preProps))
            {
                w.WriteU8(sp.LocalIndex);
                WriteTypedValue(w, sp.Type, val);
            }
        }
        w.WriteU8(0xFF);
        foreach (var (sp, val) in ResolveSorted(cls, props))
        {
            if (NetSchema.RefByBridge(cls.Name, sp.Type)) continue;
            w.WriteU8(sp.LocalIndex);
            WriteTypedValue(w, sp.Type, val);
        }
        w.WriteU8(0xFF);
        w.WriteRef(parentId);
    }

    static List<(SchemaProp Prop, object Val)> ResolveSorted(SchemaClass cls, IEnumerable<(string Name, object Val)> items)
    {
        // One entry per property (the last value given): two names for the same property (aliases such as size/Size)
        // would otherwise send it twice, and the client drops the connection ("Invalid new object item: too many
        // properties").
        var byIndex = new Dictionary<byte, (SchemaProp, object)>();
        foreach (var (name, val) in items)
        {
            if (cls.PropByName.TryGetValue(name, out var sp))
                byIndex[sp.LocalIndex] = (sp, val);
        }
        var list = byIndex.Values.ToList();
        list.Sort((a, b) => a.Item1.LocalIndex.CompareTo(b.Item1.LocalIndex));
        return list;
    }

    static void WriteProp(NetWriter w, SchemaClass cls, string name, object value)
    {
        if (!cls.PropByName.TryGetValue(name, out var sp)) return;
        w.WriteU8(sp.LocalIndex);
        WriteTypedValue(w, sp.Type, value);
    }

    internal static void WriteTypedValue(NetWriter w, byte propType, object val)
    {
        switch (propType)
        {
            case PropType.Bool:
                w.WriteBool(val is bool b ? b : Convert.ToBoolean(val));
                break;
            case PropType.Int:
                w.WriteZigZag32(val is int i ? i : Convert.ToInt32(val));
                break;
            case PropType.Int64:
                w.WriteZigZag64(val is long l ? l : Convert.ToInt64(val));
                break;
            case PropType.Float:
                w.WriteF32LE(val is float f ? f : Convert.ToSingle(val));
                break;
            case PropType.Double:
                w.WriteF64LE(val is double d ? d : Convert.ToDouble(val));
                break;
            case PropType.Enum:
                w.WriteVarInt((ulong)(uint)(val is int ei ? ei : Convert.ToInt32(val)));
                break;
            case PropType.String:
                w.WriteString(val as string ?? "");
                break;
            case PropType.ProtectedString:
            case PropType.ProtectedStringBytecode:
                if (val is byte[] psKey && psKey.Length == 16)
                    w.WriteBytes(psKey);
                else
                    w.WriteBytes(new byte[16]);
                break;
            case PropType.BinaryString:
                if (val is byte[] bin) { w.WriteVarInt((ulong)bin.Length); w.WriteBytes(bin); }
                else w.WriteString(val as string ?? "");
                break;
            case PropType.CachedName:
                w.WriteCachedName(val as string ?? "");
                break;
            case PropType.ContentId:
                w.WriteContentId(val as string ?? "");
                break;
            case PropType.Content:
                w.WriteContent(val as string ?? "");
                break;
            case PropType.BrickColor:
                // A fixed u16 (as in remote arguments). It was a varint, which is two bytes only from 128 up: a BrickColor
                // below 128 (TeamColor, BrickColorValue) shifted the rest of the item and the 2026 client dropped with
                // "Invalid property id: out of bounds or out of order" (error 260, a grey screen).
                w.WriteU16LE((ushort)(val switch { int bci => bci, World.ServerLuau.BrickColorVal bcv => bcv.Number, _ => Convert.ToInt32(val) }));
                break;
            case PropType.Color3:
                if (val is Color3Val c3) w.WriteColor3(c3.R, c3.G, c3.B);
                else w.WriteColor3(0, 0, 0);
                break;
            case PropType.Color3uint8:
                if (val is Color3u8Val c8) w.WriteColor3uint8(c8.R, c8.G, c8.B);
                else w.WriteColor3uint8(163, 162, 165);
                break;
            case PropType.Vector2:
                if (val is Vec2Val v2) w.WriteVector2(v2.X, v2.Y);
                else if (val is Vec3Val v23) w.WriteVector2(v23.X, v23.Y);
                else w.WriteVector2(0, 0);
                break;
            case PropType.Vector3:
                if (val is Vec3Val v3) w.WriteVector3(v3.X, v3.Y, v3.Z);
                else w.WriteVector3(0, 0, 0);
                break;
            case PropType.UDim:
                if (val is UDimVal ud) w.WriteUDim(ud.Scale, ud.Offset);
                else w.WriteUDim(0, 0);
                break;
            case PropType.UDim2:
                if (val is UDim2Val ud2) w.WriteUDim2(ud2.XS, ud2.XO, ud2.YS, ud2.YO);
                else w.WriteUDim2(0, 0, 0, 0);
                break;
            case PropType.NumberRange:
                if (val is NumberRangeVal nr) w.WriteNumberRange(nr.Min, nr.Max);
                else w.WriteNumberRange(0, 0);
                break;
            case PropType.Rect2D:
                if (val is Rect2DVal r2) w.WriteRect2D(r2.MinX, r2.MinY, r2.MaxX, r2.MaxY);
                else w.WriteRect2D(0, 0, 0, 0);
                break;
            case PropType.CFrame:
                if (val is CFrameVal cf)
                    w.WriteCFrame(cf.X, cf.Y, cf.Z, cf.R00, cf.R01, cf.R02, cf.R10, cf.R11, cf.R12, cf.R20, cf.R21, cf.R22);
                else
                    w.WriteIdentityCFrame(0, 0, 0);
                break;
            case PropType.Ref:
                w.WriteRef(val is uint u ? u : 0u);
                break;
            case PropType.Tuple:
            case PropType.ValueArray:
                if (val is (byte, object)[] tupleItems)
                {
                    w.WriteVarInt((ulong)tupleItems.Length);
                    foreach (var (it, iv) in tupleItems)
                    {
                        w.WriteU8(it);
                        WriteTypedValue(w, it, iv);
                    }
                }
                else
                {
                    w.WriteVarInt(0);
                }
                break;
            case PropType.DateTime:
                w.WriteU64LE((ulong)(val is long ms ? ms : Convert.ToInt64(val)));
                break;
            case PropType.NetworkOwnerV3:
                w.WriteU8(val is byte ob ? ob : (byte)Convert.ToInt32(val));
                break;
            default:
                throw new NotSupportedException($"Unsupported propType {propType}");
        }
    }
}
