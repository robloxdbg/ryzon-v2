using System.Globalization;
using System.Numerics;
using RyzonRCC.Protocol;

namespace RyzonRCC.World.ServerLuau;

public sealed partial class ScriptRuntime
{
    static readonly HashSet<string> ReplicatedServices = new(StringComparer.Ordinal)
    {
        "Workspace", "ReplicatedStorage", "ReplicatedFirst", "Lighting", "SoundService", "Teams", "Players",
        "RobloxReplicatedStorage", "Chat", "TextChatService",
    };

    static readonly HashSet<string> CreatableServices = new(StringComparer.Ordinal)
    {
        "ServerScriptService", "ServerStorage", "Debris", "RunService", "TweenService", "HttpService", "DataStoreService", "UserService", "MarketplaceService", "TextService", "LocalizationService", "PolicyService", "BadgeService", "TeleportService", "InsertService", "MemoryStoreService",
        "CollectionService", "PhysicsService", "PathfindingService", "MessagingService", "ContentProvider",
        "UserInputService", "GuiService", "ContextActionService", "ScriptContext", "Selection", "ChangeHistoryService",
        "KeyframeSequenceProvider", "GamePassService", "PointsService", "NetworkServer", "Stats", "VirtualUser",
        "AnalyticsService", "MemoryStoreService", "GroupService", "HapticService", "ProximityPromptService",
        "Visit", "GuiService", "StarterPlayer", "StarterGui", "StarterPack", "Teams", "SoundService", "Lighting",
    };

    static readonly HashSet<string> NoReplicateProps = new(StringComparer.Ordinal)
    {
        "NetworkOwnerV3", "ReplicationPV", "PhysicsRepRootPart", "NetworkIsSleeping", "NetworkOwnershipRule",
        "numExpectedDirectChildren",
    };

    // A script's Source goes out as the 16-byte key of bytecode the client got in the join data. Anything else
    // (source text a script set at runtime, a script nobody compiled) would be written as a key the client
    // doesn't have, and the client drops with error 260, so such a script goes out without a body.
    static bool UnsendableSource(SchemaProp sp, object? value) =>
        sp.Type is PropType.ProtectedString or PropType.ProtectedStringBytecode && value is not byte[] { Length: 16 };

    static bool IsBasePartClass(string c) => c is "Part" or "WedgePart" or "CornerWedgePart" or "TrussPart" or "Seat"
        or "SpawnLocation" or "MeshPart" or "UnionOperation" or "VehicleSeat" or "Terrain";
    static bool IsBasePart(SInst x) => IsBasePartClass(x.ClassName);
    static bool IsJoint(SInst x) => x.ClassName is "Weld" or "Snap" or "Motor6D" or "Motor" or "ManualWeld" or "Glue" or "WeldConstraint";
    static bool IsValueBase(SInst x) => x.ClassName.EndsWith("Value", StringComparison.Ordinal);

    bool IsReplicatedService(SInst s) => s.IsService && ReplicatedServices.Contains(s.ClassName);

                                                                                                                  

    void BuildTree()
    {
        foreach (var (name, id) in _world.ServiceIds.Concat(_world.ServerServiceIds))
        {
            var data = _world.ServiceData.GetValueOrDefault(name) ?? new WorldInstance { Id = id, ClassName = name };
            var svc = new SInst { Id = id, ClassName = name, Data = data, IsService = true, IsPlace = true };
            if (!data.Props.ContainsKey("Name")) data.Props["Name"] = name;
            _insts[id] = svc;
            _services[name] = svc;
            svc.Parent = _game;
            _game.Children.Add(svc);
        }
        var worldIds = _world.ReplicatedInstances.Select(i => i.Id).ToHashSet();
        var all = new List<WorldInstance>();
        all.AddRange(_world.SystemInstances);
        all.AddRange(_world.ReplicatedInstances);
        all.AddRange(_world.JoinDataInstances);
        all.AddRange(_world.ServerScripts);
        all.AddRange(_world.ServerOnlyInstances);
        foreach (var wi in all)
        {
            if (_insts.ContainsKey(wi.Id)) continue;
            _insts[wi.Id] = new SInst { Id = wi.Id, ClassName = wi.ClassName, Data = wi, IsPlace = true, IsWorldPlace = worldIds.Contains(wi.Id) };
        }
        foreach (var wi in all.OrderBy(w => w.Id))
        {
            var x = _insts[wi.Id];
            if (x.Parent is not null || x.IsService) continue;
            if (_insts.TryGetValue(wi.ParentId, out var p) && p != x)
            {
                x.Parent = p;
                p.Children.Add(x);
            }
        }
    }

    SInst? Service(string name)
    {
        if (_services.TryGetValue(name, out var s)) return s;
        if (!CreatableServices.Contains(name) && !ApiClasses.Services.Contains(name)) return null;
        var data = new WorldInstance { Id = _nextId++, ClassName = name };
        data.Props["Name"] = name;
        s = new SInst { Id = data.Id, ClassName = name, Data = data, IsService = true };
        _insts[s.Id] = s;
        _services[name] = s;
        s.Parent = _game;
        _game.Children.Add(s);
        return s;
    }

    SInst NewInstance(string className)
    {
        var data = new WorldInstance { Id = _nextId++, ClassName = className };
        var P = data.Props;
        P["Name"] = className;
        if (IsBasePartClass(className))
        {
            P["Anchored"] = false;
            P["CanCollide"] = true;
            P["CFrame"] = new CFrameVal(0, 0, 0);
            P["size"] = className == "TrussPart" ? new Vec3Val(2, 2, 2) : new Vec3Val(4, 1.2f, 2);
            P["BrickColor"] = 194;
            P["Color3uint8"] = new Color3u8Val(163, 162, 165);
            P["Material"] = 256;
            P["TopSurface"] = 3;
            P["BottomSurface"] = 4;
            P["Locked"] = false;
            P["Transparency"] = 0f;
            P["Reflectance"] = 0f;
            if (className is "Part" or "SpawnLocation") { P["shape"] = 1; P["formFactorRaw"] = 1; }
        }
        else if (className == "Humanoid")
        {
            P["Health_XML"] = 100f; P["MaxHealth"] = 100f; P["WalkSpeed"] = 16f; P["JumpPower"] = 50f;
        }
        else if (className == "Sound") { P["Volume"] = 0.5f; P["Looped"] = false; P["Pitch"] = 1f; }
        var x = new SInst { Id = data.Id, ClassName = className, Data = data };
        _insts[x.Id] = x;
        if (IsJoint(x)) _jointsChanged.Add(x); // indexed on the next lookup, once Part0/Part1 are set
        return x;
    }

                                                                                                                    

    void Attach(SInst x, SInst parent)
    {
        x.Parent = parent;
        parent.Children.Add(x);
        x.Data.ParentId = parent.Id;
    }

    void Detach(SInst x)
    {
        x.Parent?.Children.Remove(x);
        x.Parent = null;
        x.Data.ParentId = 0;
    }

    bool IsAncestorOf(SInst a, SInst x)
    {
        for (var p = x.Parent; p is not null; p = p.Parent) if (p == a) return true;
        return false;
    }

    bool InWorkspace(SInst x)
    {
        for (var p = x.Parent; p is not null; p = p.Parent) if (p.ClassName == "Workspace") return true;
        return false;
    }

    bool IsCharacterModel(SInst m) => m.ClassName == "Model" && m.Children.Any(c => c.ClassName == "Humanoid");

    HashSet<byte> AudienceFor(SInst x, SInst? parent)
    {
        var set = new HashSet<byte>();
        if (parent is null || !CanReplicate(x)) return set;
        if (parent.IsService)
        {
            if (IsReplicatedService(parent)) set.UnionWith(_peers.Keys);
        }
        else set.UnionWith(parent.KnownBy);
        if (x.OwnerPeer != 0) set.IntersectWith([x.OwnerPeer]);
        if (x.WireScope != 1) set.Clear();                                          
        return set;
    }

    bool CanReplicate(SInst x) => !x.Destroyed && x.ClassName != "Script" && _schema.TryGet(x.ClassName, out _);

    void SetParent(SInst x, SInst? parent, byte fromPeer = 0)
    {
        if (x.IsService) throw new InvalidOperationException($"The Parent property of {x.Name} is locked");
        if (x.ParentLocked) throw new InvalidOperationException($"The Parent property of {x.Name} is locked, current parent: NULL, new parent {parent?.Name ?? "NULL"}");
        if (parent == x || (parent is not null && IsAncestorOf(x, parent)))
            throw new InvalidOperationException($"Attempt to set parent of {x.Name} to {parent?.Name} would result in circular reference");
        if (parent is not null && parent.Destroyed)
            throw new InvalidOperationException($"The Parent property of {x.Name} cannot be set to a destroyed instance");
        var old = x.Parent;
        if (old == parent) return;

        bool wasInWorkspace = InWorkspace(x);
        if (old is not null) FireDescendantRemoving(old, x);
        Detach(x);
        if (parent is not null) Attach(x, parent);
        SyncWorldList(x);

                                                        
        bool nowInWorkspace = InWorkspace(x);
        if (nowInWorkspace && !wasInWorkspace) EnterWorkspace(x);
        else if (!nowInWorkspace && wasInWorkspace) LeaveWorkspace(x);

                      
        var before = x.KnownBy.ToArray();
        var after = AudienceFor(x, parent);
        foreach (byte p in before)
        {
            if (p == fromPeer) continue;
            if (after.Contains(p)) WriteParentUpdate(x, p);
            else WriteDelete(x, p);
        }
        foreach (byte p in before) if (!after.Contains(p)) MarkUnknown(x, p);
        foreach (byte p in after)
        {
            if (before.Contains(p)) continue;
            if (p == fromPeer) { MarkKnown(x, p); continue; }
            ReplicateSubtree(x, p);
        }

                 
        if (old is not null) Fire(old, "ChildRemoved", x);
        if (parent is not null)
        {
            Fire(parent, "ChildAdded", x);
            for (var a = parent; a is not null; a = a.Parent) FireDescendantAdded(a, x);
        }
        FireAncestry(x, x, parent);
        FireChanged(x, "Parent");
        if (parent is not null && fromPeer == 0) StartScriptsIn(x);
    }

    void FireDescendantAdded(SInst ancestor, SInst x)
    {
        if (!Listening(ancestor, "DescendantAdded")) return;
        Fire(ancestor, "DescendantAdded", x);
        foreach (var d in Descendants(x)) Fire(ancestor, "DescendantAdded", d);
    }

    void FireDescendantRemoving(SInst oldParent, SInst x)
    {
        for (var a = oldParent; a is not null; a = a.Parent)
        {
            if (!Listening(a, "DescendantRemoving")) continue;
            Fire(a, "DescendantRemoving", x);
            foreach (var d in Descendants(x)) Fire(a, "DescendantRemoving", d);
        }
    }

    void FireAncestry(SInst root, SInst child, SInst? parent)
    {
        Fire(root, "AncestryChanged", child, parent);
        foreach (var c in root.Children) FireAncestry(c, child, parent);
    }

    // Depth-first, parents before children (like GetDescendants). One explicit stack: nested iterators cost a step per
    // level for every instance, which made deep maps slow.
    static IEnumerable<SInst> Descendants(SInst x)
    {
        var stack = new Stack<(SInst Node, int Next)>();
        var node = x; int i = 0;
        while (true)
        {
            if (i < node.Children.Count)
            {
                var c = node.Children[i];
                yield return c;
                if (c.Children.Count > 0) { stack.Push((node, i + 1)); node = c; i = 0; }
                else i++;
            }
            else if (stack.Count > 0) (node, i) = stack.Pop();
            else yield break;
        }
    }

    void SyncWorldList(SInst x)
    {
        if (!x.IsWorldPlace) return;
        lock (_world.ReplicatedInstances)
        {
            bool inTree = false;
            for (var p = x.Parent; p is not null; p = p.Parent) if (p == _game) inTree = true;
            int idx = _world.ReplicatedInstances.IndexOf(x.Data);
            if (!inTree && idx >= 0) _world.ReplicatedInstances.RemoveAt(idx);
            else if (inTree && idx < 0) _world.ReplicatedInstances.Add(x.Data);
        }
    }

    void Destroy(SInst x, byte fromPeer = 0)
    {
        if (x.Destroyed || x.IsService) return;
        Fire(x, "Destroying");
        if (x.Parent is not null)
        {
            x.ParentLocked = false;
            SetParent(x, null, fromPeer);
        }
        DestroyQuiet(x);
    }

    void DestroyQuiet(SInst x)
    {
        foreach (var c in x.Children.ToArray()) DestroyQuiet(c);
        if (x.Parent is not null) Detach(x);
        x.Destroyed = true;
        x.ParentLocked = true;
        if (x.ClassName == "Script") StopScript(x);
        if (x.HasBody) { _physics?.RemoveBody(x.Id); x.HasBody = false; }
        _touchWatch.Remove(x.Id);
        _insts.Remove(x.Id);
        if (_graveyard.TryAdd(x.Id, x))
        {
            _graveyardOrder.Enqueue(x.Id);
            while (_graveyardOrder.Count > GraveyardMax)
            {
                var old = _graveyardOrder.Dequeue();
                _graveyard.Remove(old);
                Enqueue("forget", old, null);
            }
        }
        if (x.OwnerPeer != 0 && x.WireScope != 1) _clientRefs.Remove((x.OwnerPeer, x.WireScope, x.WireId));
        _listen.RemoveWhere(k => k.Item1 == x.Id);
        Enqueue("gone", x.Id, null);
    }

    // Parsed model assets by id (each load hands out new copies of these).
    static readonly System.Collections.Concurrent.ConcurrentDictionary<long, List<WorldInstance>> AssetModels = new();

    // Downloads started by assetready(id), so require(assetId) and InsertService:LoadAsset yield only the calling script
    // (as on Roblox) instead of stalling every script and player join while a large model downloads.
    static readonly System.Collections.Concurrent.ConcurrentDictionary<long, Task<List<WorldInstance>?>> AssetDownloads = new();

    static bool AssetReady(long id)
    {
        if (id <= 0 || AssetModels.ContainsKey(id)) return true;
        return AssetDownloads.GetOrAdd(id, i => Protocol.Appearance.LoadModelAsync(i)).IsCompleted;
    }

    // An animation asset's timing for server-side AnimationTracks: length, priority, looped, named keyframes and markers
    // (KeyframeSequence; a CurveAnimation gives its flags with length 0). 0 while downloading, -1 if it isn't one.
    static readonly System.Collections.Concurrent.ConcurrentDictionary<long, string> AnimInfos = new();
    static (int State, string? Json) AnimationInfo(long id)
    {
        if (AnimInfos.TryGetValue(id, out var cached)) return (1, cached);
        if (!AssetReady(id)) return (0, null);
        List<WorldInstance>? model = AssetModels.GetValueOrDefault(id);
        if (model is null && AssetDownloads.TryRemove(id, out var download))
        {
            try { model = download.GetAwaiter().GetResult(); } catch { model = null; }
            if (model is not null && AssetModels.Count < 200) AssetModels[id] = model;
        }
        var root = model?.FirstOrDefault(m => m.ClassName is "KeyframeSequence" or "CurveAnimation");
        if (root is null) return (-1, "not an animation");
        static double Num(object? v) => v is null ? 0 : Convert.ToDouble(v is EnumVal e ? e.Value : v, CultureInfo.InvariantCulture);
        var keyframes = new List<object>();
        var markers = new List<object>();
        double length = 0;
        foreach (var k in root.Children.Where(c => c.ClassName == "Keyframe"))
        {
            double t = Num(k.Props.GetValueOrDefault("Time"));
            length = Math.Max(length, t);
            var name = k.Props.GetValueOrDefault("Name") as string ?? "Keyframe";
            keyframes.Add(new { t, name });
            foreach (var m in k.Children.Where(c => c.ClassName == "KeyframeMarker"))
                markers.Add(new { t, name = m.Props.GetValueOrDefault("Name") as string ?? "", value = m.Props.GetValueOrDefault("Value") as string ?? "" });
        }
        var json = System.Text.Json.JsonSerializer.Serialize(new
        {
            length,
            priority = root.Props.TryGetValue("Priority", out var p) ? (int)Num(p) : 2,
            loop = root.Props.GetValueOrDefault("Loop") is true || root.Props.GetValueOrDefault("Loop") is bool b && b,
            keyframes, markers,
        });
        AnimInfos[id] = json;
        return (1, json);
    }

    // Avatar JSON per user, kept a minute (a lobby of statues asks for the same users again and again).
    static readonly System.Collections.Concurrent.ConcurrentDictionary<long, (Task<string?> Task, DateTime At)> Avatars = new();

    // 0 while downloading, 1 with the JSON, -1 with why it failed.
    static (int State, string? Json) AvatarJson(long userId)
    {
        if (userId <= 0) return (-1, "Invalid user id");
        var entry = Avatars.GetOrAdd(userId, id => (Protocol.Appearance.AvatarJsonAsync(id), DateTime.UtcNow));
        if (entry.Task.IsCompleted && DateTime.UtcNow - entry.At > TimeSpan.FromMinutes(1))
        {
            Avatars.TryRemove(userId, out _);
            entry = Avatars.GetOrAdd(userId, id => (Protocol.Appearance.AvatarJsonAsync(id), DateTime.UtcNow));
        }
        if (!entry.Task.IsCompleted) return (0, null);
        if (entry.Task.IsFaulted)
        {
            Avatars.TryRemove(userId, out _);
            return (-1, "HTTP " + (entry.Task.Exception?.InnerException?.Message ?? "error"));
        }
        return entry.Task.Result is { } json ? (1, json) : (-1, "HTTP 400 (Bad Request)");
    }

    // Character models being dressed, by description spec (Players:CreateHumanoidModelFromDescription, ApplyDescription).
    readonly Dictionary<string, Task<(Protocol.Appearance Look, bool R15)>> _dressing = new(StringComparer.Ordinal);

    (int State, SInst? Model, string? Why) HumanoidModelFor(string spec)
    {
        if (!_dressing.TryGetValue(spec, out var task))
        {
            if (_dressing.Count > 64) _dressing.Clear();
            task = Task.Run(async () =>
            {
                using var doc = System.Text.Json.JsonDocument.Parse(spec);
                var look = await Protocol.Appearance.FromDescriptionAsync(doc.RootElement);
                return (look, look.R15);
            });
            _dressing[spec] = task;
        }
        if (!task.IsCompleted) return (0, null, null);
        _dressing.Remove(spec);
        if (task.IsFaulted) return (-1, null, task.Exception?.InnerException?.Message);
        var (dressed, r15) = task.Result;
        var tree = Protocol.HumanoidModel.Build(dressed, r15);
        if (tree is null) return (-1, null, "R15 rig is not available on this server");
        var roots = MakeCopies([tree], out _);
        return (1, roots[0], null);
    }

    List<SInst>? LoadAssetCopies(long id, out string why)
    {
        why = "";
        if (id <= 0) { why = "Asset id is not valid."; return null; }
        if (!AssetModels.TryGetValue(id, out var model))
        {
            try { model = AssetDownloads.TryRemove(id, out var download) ? download.GetAwaiter().GetResult() : Protocol.Appearance.LoadModel(id); }
            catch (Exception e) { why = $"Asset {id} is not a model ({e.GetType().Name})."; return null; }
            if (model is null) { why = $"Asset {id} could not be loaded (it must be a public model)."; return null; }
            if (AssetModels.Count < 200) AssetModels[id] = model;
        }
        var roots = MakeCopies(model, out var count);
        Log.Info($"ScriptRuntime: loaded asset {id} ({count} instances)");
        return roots;
    }

    // Fresh, unparented script instances for a parsed tree.
    List<SInst> MakeCopies(IEnumerable<WorldInstance> model, out int count)
    {
        var byReferent = new Dictionary<string, uint>(StringComparer.Ordinal);
        var made = new List<SInst>();
        SInst Make(WorldInstance w)
        {
            var x = NewInstance(w.ClassName);
            x.Data.Props.Clear();
            foreach (var (k, v) in w.Props) x.Data.Props[k] = v;
            x.Data.Props.Remove("numExpectedDirectChildren");
            if (!string.IsNullOrEmpty(w.Referent)) byReferent[w.Referent] = x.Id;
            made.Add(x);
            foreach (var c in w.Children) Attach(Make(c), x);
            return x;
        }
        var roots = model.Select(Make).ToList();
        // References inside the asset (welds, ObjectValues, PrimaryPart) point at the new copies; others are dropped.
        foreach (var x in made)
            foreach (var (k, v) in x.Data.Props.ToList())
                if (v is PendingRef pr)
                {
                    if (byReferent.TryGetValue(pr.Referent, out var to)) x.Data.Props[k] = to;
                    else x.Data.Props.Remove(k);
                }
        count = made.Count;
        return roots;
    }

    SInst CloneTree(SInst src)
    {
        var map = new Dictionary<uint, uint>();
        var clones = new List<SInst>();
        SInst Copy(SInst s)
        {
            var c = NewInstance(s.ClassName);
            c.Data.Props.Clear();
            foreach (var (k, v) in s.Data.Props) c.Data.Props[k] = v;
            c.Data.Props.Remove("numExpectedDirectChildren");
            if (s.Extra is not null) c.Extra = new(s.Extra);
            if (IsBasePart(s)) c.Data.Props["CFrame"] = GetCFrame(s);
            map[s.Id] = c.Id;
            clones.Add(c);
            foreach (var ch in s.Children)
            {
                if (ch.Data.Props.TryGetValue("Archivable", out var a) && a is false) continue;
                Attach(Copy(ch), c);
            }
            return c;
        }
        var root = Copy(src);
        foreach (var c in clones)
            foreach (var (k, v) in c.Data.Props.ToList())
                if (v is uint r && map.TryGetValue(r, out var nr)) c.Data.Props[k] = nr;
        return root;
    }

                                                                                                                    

    void EnterWorkspace(SInst root)
    {
        foreach (var ex in Descendants(root).Prepend(root).Where(c => c.ClassName == "Explosion").ToList())
            _timers.Add((0, () => { if (!ex.Destroyed && InWorkspace(ex)) Explode(ex); }));
        if (_physics is null) return;
        var parts = new List<SInst>();
        if (IsBasePart(root)) parts.Add(root);
        parts.AddRange(Descendants(root).Where(IsBasePart));
        if (parts.Count == 0) return;
        byte owner = PhysicsWorld.ServerOwnerId;
        bool serverOnly = DebugFlags.On("RYZON_RUNTIME_SERVER_PHYSICS");
        foreach (var x in parts)
        {
            if (x.IsPlace || x.OwnerPeer != 0 || x.HasBody) continue;
            if (GetBool(x, "Anchored", false)) { x.NetOwner = PhysicsWorld.ServerOwnerId; continue; }
            var cf = GetCFrame(x);
            if (owner == PhysicsWorld.ServerOwnerId && !serverOnly) owner = NearestPeer(new Vector3(cf.X, cf.Y, cf.Z));
            var (pos, rot) = PhysicsCodec.FromCFrame(cf);
            var size = x.Data.Props.GetValueOrDefault("size") as Vec3Val ?? new Vec3Val(4, 1.2f, 2);
            var vel = x.Data.Props.GetValueOrDefault("Velocity") as Vec3Val;
            x.NetOwner = owner;
            x.HasBody = true;
            _physics.AddRuntimeBody(x.Id, pos, rot, new Vector3(size.X, size.Y, size.Z) * 0.5f,
                vel is null ? Vector3.Zero : new Vector3(vel.X, vel.Y, vel.Z), owner,
                GetInt(x, "shape", 1) == 0, GetBool(x, "CanCollide", true));
        }
    }

    void LeaveWorkspace(SInst root)
    {
        if (_physics is null) return;
        foreach (var x in Descendants(root).Prepend(root))
        {
            if (!x.HasBody) continue;
            var cf = GetCFrame(x);
            x.Data.Props["CFrame"] = cf;
            _physics.RemoveBody(x.Id);
            x.HasBody = false;
        }
    }

    byte NearestPeer(Vector3 pos)
    {
        byte best = PhysicsWorld.ServerOwnerId;
        float bestD = 150f * 150f;
        if (_physics is null) return best;
        foreach (var peer in _peers.Keys)
        {
            var c = _physics.GetPeerCharacterPosition(peer);
            if (c is null) continue;
            float d = Vector3.DistanceSquared(c.Value, pos);
            if (d < bestD) { bestD = d; best = peer; }
        }
        return best;
    }

    CFrameVal GetCFrame(SInst x, int depth = 0)
    {
        
        
        if (x.CharHrp != 0 && _insts.TryGetValue(x.CharHrp, out var root) && root.Written is { } put &&
            DateTime.UtcNow - root.WrittenAt < TimeSpan.FromSeconds(1))
            return x == root || x.CharOffset is null ? (x == root ? put : x.Data.Props.GetValueOrDefault("CFrame") as CFrameVal ?? put) : Cf.Mul(put, x.CharOffset);
        if (_physics is not null)
        {
            uint bodyId = x.HasBody || x.IsWorldPlace ? x.Id : 0;
            if (bodyId != 0 && _physics.TryGetPose(bodyId, out var pos, out var rot, out _))
                return PhysicsCodec.ToCFrame(pos, rot);
            if (x.CharHrp != 0 && x.CharOffset is { } off && _physics.TryGetPose(x.CharHrp, out var hp, out var hr, out _))
                return Cf.Mul(PhysicsCodec.ToCFrame(hp, hr), off);
        }
        if (depth < 4 && x.CharHrp == 0 && !x.HasBody)
        {
                                                                                      
            var joint = FindJoint(x);
            if (joint is not null && joint.Data.Props.GetValueOrDefault("Part0") is uint p0 && _insts.TryGetValue(p0, out var part0))
            {
                var c0 = joint.Data.Props.GetValueOrDefault("C0") as CFrameVal ?? new CFrameVal(0, 0, 0);
                var c1 = joint.Data.Props.GetValueOrDefault("C1") as CFrameVal ?? new CFrameVal(0, 0, 0);
                return Cf.Mul(Cf.Mul(GetCFrame(part0, depth + 1), c0), Cf.Inv(c1));
            }
        }
        return x.Data.Props.GetValueOrDefault("CFrame") as CFrameVal ?? new CFrameVal(0, 0, 0);
    }

    // The joint holding this part (its Part1), from the joint index: scanning the model's descendants for every part
    // made Clone and MakeJoints on a map quadratic (seconds of a stalled server per NDS map).
    SInst? FindJoint(SInst part)
    {
        if (!JointIndex().TryGetValue(part.Id, out var list)) return null;
        foreach (var j in list)
            if (!j.Destroyed && j.Parent is not null && j.Data.Props.GetValueOrDefault("Part1") is uint p1 && p1 == part.Id) return j;
        return null;
    }

    void SetPose(SInst x, CFrameVal cf)
    {
        var now = DateTime.UtcNow;
        x.Data.Props["CFrame"] = cf;
        if (x.OwnerPeer != 0 && x.CharHrp == x.Id) { x.Written = cf; x.WrittenAt = now; }
        if (x.HasBody && _physics is not null)
        {
            var (pos, rot) = PhysicsCodec.FromCFrame(cf);
            _physics.SetBodyPose(x.Id, pos, rot, null);
        }
                                                                                                                  
                                                                                                                      
        if (x.OwnerPeer != 0 && x.Name == "HumanoidRootPart" && _physics?.GetPeerCharacterPosition(x.OwnerPeer) is { } seen &&
            Vector3.Distance(seen, new Vector3(cf.X, cf.Y, cf.Z)) > 4 && now - x.TeleportedAt > TimeSpan.FromSeconds(0.5))
        {
            x.TeleportedAt = now;
            Log.Info($"ScriptRuntime: teleporting peer {x.OwnerPeer} to ({cf.X:0}, {cf.Y:0}, {cf.Z:0}) from ({seen.X:0}, {seen.Y:0}, {seen.Z:0})");
            SendState(x, x.OwnerPeer, "p", "CFrame", cf);
        }
        ReplicateProp(x, "CFrame", cf);
    }

                                                                                                                    

    readonly List<uint> _overlapScratch = new();

    void ScanTouches()
    {
        if (_physics is null || _touchWatch.Count == 0) return;
        foreach (uint id in _touchWatch.ToArray())
        {
            if (!_insts.TryGetValue(id, out var x) || !IsBasePart(x)) continue;
            if (!InWorkspace(x)) { x.Touching?.Clear(); continue; }
            bool selfDynamic = x.HasBody || x.CharHrp != 0 || (x.OwnerPeer != 0) || !GetBool(x, "Anchored", true);
            var cf = GetCFrame(x);
            var size = x.Data.Props.GetValueOrDefault("size") as Vec3Val ?? new Vec3Val(4, 1.2f, 2);
            var (pos, rot) = PhysicsCodec.FromCFrame(cf);
            _overlapScratch.Clear();
            _physics.QueryOverlaps(pos, new Vector3(size.X, size.Y, size.Z) * 0.5f, rot, x.Id, _overlapScratch);
            var now = new HashSet<uint>();
            foreach (uint hitId in _overlapScratch)
            {
                if (hitId == x.CharHrp) continue;
                if (!_insts.TryGetValue(hitId, out var hit)) continue;
                bool hitDynamic = _physics.HasBody(hitId);
                if (!selfDynamic && !hitDynamic) continue;
                if (x.CharHrp != 0 && hit.CharHrp == x.CharHrp) continue;
                if (hit.Id == x.Id) continue;
                if (!GetBool(hit, "CanTouch", true) && hit.CharHrp == 0) continue;
                                                                                                       
                if (hitDynamic && hit.Name == "HumanoidRootPart" && hit.Parent is not null)
                    hit = hit.Parent.Children.FirstOrDefault(c => c.Name == "Torso") ?? hit;
                now.Add(hit.Id);
            }
            x.Touching ??= new();
            foreach (uint h in now)
                if (!x.Touching.Contains(h) && _insts.TryGetValue(h, out var hi)) Fire(x, "Touched", hi);
            foreach (uint h in x.Touching)
                if (!now.Contains(h) && _insts.TryGetValue(h, out var ho)) Fire(x, "TouchEnded", ho);
            x.Touching = now;
        }
    }

                                                                                                                    

    // A script-created instance waiting in a peer's packet for its "new object" item (see ReplicateSubtree). Parent is
    // where it was when replicated: later moves follow it as their own parent updates.
    sealed record DeferredNew(SInst X, SInst? Parent);

    // Each peer's packet so far: finished byte runs and DeferredNew items, then the writer _out[peer].
    readonly Dictionary<byte, List<object>> _outParts = new();
    readonly Dictionary<byte, int> _outPartBytes = new();
    // Instances whose item hasn't been written yet, per peer: a reference to one of them is sent as nil until it exists.
    readonly Dictionary<byte, HashSet<SInst>> _pendingNew = new();

    NetWriter Out(byte peer)
    {
        if (!_out.TryGetValue(peer, out var w))
        {
            w = new NetWriter(1024);
            w.WriteU8(0x83);
            _out[peer] = w;
        }
        else if (w.Length + _outPartBytes.GetValueOrDefault(peer) > 16 * 1024)
        {
            SendOut(peer, w);
            w = new NetWriter(1024);
            w.WriteU8(0x83);
            _out[peer] = w;
        }
        return w;
    }

    void Defer(byte peer, SInst x)
    {
        var w = Out(peer);
        if (!_outParts.TryGetValue(peer, out var parts)) _outParts[peer] = parts = new();
        if (w.Length > 0) parts.Add(w.ToArray());
        parts.Add(new DeferredNew(x, x.Parent));
        _outPartBytes[peer] = _outPartBytes.GetValueOrDefault(peer) + w.Length + 96;
        _out[peer] = new NetWriter(1024);
        if (!_pendingNew.TryGetValue(peer, out var pending)) _pendingNew[peer] = pending = new();
        pending.Add(x);
    }

    // x's "new object" item for this peer with its properties as they are now.
    byte[]? BuildNewItem(SInst x, SInst? parent, byte peer)
    {
        if (!_schema.TryGet(x.ClassName, out var cls)) return null;
        uint id = Wire(x, peer);
        if (id == 0) return null;
        var pending = _pendingNew.GetValueOrDefault(peer);
        var props = new List<(string, object)>();
        foreach (var (k, v) in x.Data.Props)
        {
            if (v is null || NoReplicateProps.Contains(k) || !cls.PropByName.TryGetValue(k, out var sp)) continue;
            if (UnsendableSource(sp, v)) continue;
            if (k == "Archivable" && v is true) continue;
            if (k == "CFrame" && IsBasePart(x)) continue;
            // A reference to an instance this client doesn't have yet goes out as nil; that instance's own item and the
            // property update after it set it.
            if (sp.Type == PropType.Ref && v is uint rid && _insts.GetValueOrDefault(rid) is { } target && pending?.Contains(target) == true)
            {
                props.Add((k, 0u));
                continue;
            }
            props.Add((k, MapForPeer(sp, v, peer)));
        }
        if (IsBasePart(x) && cls.PropByName.ContainsKey("CFrame")) props.Add(("CFrame", GetCFrame(x)));
        IEnumerable<(string, object)>? pre = cls.PropByName.ContainsKey("NetworkOwnerV3")
            ? [("NetworkOwnerV3", x.NetOwner == 0 ? PhysicsWorld.ServerOwnerId : x.NetOwner)]
            : null;
        var one = new NetWriter(256);
        try
        {
            Replicator.EmitNewInstance(one, id, cls, Wire(parent, peer), pre, props);
        }
        catch (Exception ex)
        {
            Log.Warn($"ScriptRuntime: cannot replicate {x.ClassName} '{x.Name}': {ex.Message}");
            return null;
        }
        if (DebugFlags.On("RYZON_ITEM_MAP"))
            Log.Info($"item map (scripts): peer {peer} new {x.ClassName} '{x.Name}' wid=0x{id:x} props: {string.Join(", ", props.Select(p => p.Item1))}{(one.Length < 400 ? " hex=" + Convert.ToHexString(one.ToArray()) : "")}");
        return one.ToArray();
    }

    int _outSeq;
    void SendOut(byte peer, NetWriter w)
    {
        _outPartBytes.Remove(peer);
        var pkt = w;
        if (_outParts.Remove(peer, out var parts))
        {
            pkt = new NetWriter(_outPartBytes.GetValueOrDefault(peer) + w.Length + 1024);
            var pending = _pendingNew.GetValueOrDefault(peer);
            foreach (var part in parts)
            {
                if (part is byte[] bytes) { pkt.WriteBytes(bytes); continue; }
                var d = (DeferredNew)part;
                pending?.Remove(d.X);
                if (BuildNewItem(d.X, d.Parent, peer) is { } item) pkt.WriteBytes(item);
            }
            pkt.WriteBytes(w.ToArray());
        }
        if (pkt.Length <= 1 || !_peers.TryGetValue(peer, out var pj)) return;
        pkt.WriteU8(0x00);
        if (DebugFlags.On("RYZON_ITEM_MAP")) Log.Info($"item map (scripts): peer {peer} flush #{++_outSeq} length {pkt.Length}");
        try { pj.Rep.SendRawAsync(pkt.ToArray()).GetAwaiter().GetResult(); }
        catch (Exception ex) { Log.Warn($"ScriptRuntime: send to peer {peer} failed: {ex.Message}"); }
    }

    void FlushOut()
    {
        foreach (var (peer, w) in _out.ToList()) SendOut(peer, w);
        _out.Clear();
        _outParts.Clear();
        _outPartBytes.Clear();
        _pendingNew.Clear();
    }

    uint Wire(SInst? t, byte peer)
    {
        if (t is null) return 0;
                                                                                              
        if (t.OwnerPeer != 0) return t.WireScope == 1 && (t.OwnerPeer == peer || t.KnownBy.Contains(peer)) ? t.WireId : 0;
        if (t.IsWorldPlace) return _peers.TryGetValue(peer, out var pj) ? pj.Rep.MapCanonicalToPeerId(t.Id) : 0;
        return t.Id;
    }

    object MapForPeer(SchemaProp sp, object v, byte peer)
    {
        if (sp.Type == PropType.Ref) return v is uint id ? Wire(_insts.GetValueOrDefault(id), peer) : 0u;
        return v;
    }

    void MarkUnknown(SInst x, byte p)
    {
        x.KnownBy.Remove(p);
        foreach (var c in x.Children) MarkUnknown(c, p);
    }

    void MarkKnown(SInst x, byte p)
    {
        if (!CanReplicate(x)) return;
        x.KnownBy.Add(p);
        foreach (var c in x.Children) MarkKnown(c, p);
    }

    int _replLogged;

    void ReplicateSubtree(SInst x, byte peer)
    {
        if (!CanReplicate(x) || !_schema.TryGet(x.ClassName, out var cls)) return;
        uint id = Wire(x, peer);
        if (id == 0) return;
        // Already on this client from its join data (by the same id): a second "new object" for it makes the client drop
        // the connection ("Invalid new object item"). Tell it where the instance is now instead.
        if (x.IsPlace && !x.IsWorldPlace && _peers.TryGetValue(peer, out var joined) && joined.Rep.JoinSentIds.Contains(x.Id))
        {
            x.KnownBy.Add(peer);
            WriteParentUpdate(x, peer);
            foreach (var c in x.Children) ReplicateSubtree(c, peer);
            return;
        }
        // The item itself is written when this frame's packet goes out, with the instance's properties as they are then:
        // like Roblox, a script's Instance.new(class, parent) followed by setting Name reaches clients already named (the
        // player list makes a leaderstats column from the name it first sees).
        Defer(peer, x);
        if (DebugFlags.On("RYZON_ITEM_MAP"))
            Log.Info($"item map (scripts): peer {peer} deferred {x.ClassName} '{x.Name}' wid=0x{id:x}");
        x.KnownBy.Add(peer);
        SendAllState(x, peer);
        if (_replLogged < 40 && x.Parent?.ClassName == "Workspace")
        {
            _replLogged++;
            var cf = IsBasePart(x) ? GetCFrame(x) : null;
            Log.Info($"ScriptRuntime: -> peer {peer} new {x.ClassName} '{x.Name}' id=0x{id:x}{(cf is null ? "" : $" at ({cf.X:0.#}, {cf.Y:0.#}, {cf.Z:0.#}) owner={x.NetOwner}")}");
        }
        foreach (var c in x.Children) ReplicateSubtree(c, peer);
    }

    void ReplicateProp(SInst x, string storageKey, object? value)
    {
        if (x.KnownBy.Count == 0 || value is null || NoReplicateProps.Contains(storageKey)) return;
        if (!_schema.TryGet(x.ClassName, out var cls) || !cls.PropByName.TryGetValue(storageKey, out var sp)) return;
        if (UnsendableSource(sp, value)) return;
                                                                                                                  
                                                                                                   
        if (sp.Type is PropType.Content or PropType.ContentId)
        {
            string property = storageKey switch
            {
                "AudioContent" => "SoundId",
                "TextureContent" => x.ClassName == "Tool" ? "TextureId" : "Texture",
                _ => storageKey,
            };
            foreach (byte p in x.KnownBy.ToArray()) SendState(x, p, "p", property, value as string ?? "");
            return;
        }
        if (NetSchema.RefByBridge(x.ClassName, sp.Type))
        {
            var target = value is uint reference ? _insts.GetValueOrDefault(reference) : null;
            foreach (byte p in x.KnownBy.ToArray()) SendState(x, p, "p", storageKey, target);
            return;
        }
        foreach (byte p in x.KnownBy)
        {
            
            if (storageKey == "CFrame" && x.OwnerPeer == p && IsBasePart(x)) continue;
            uint id = Wire(x, p);
            if (id == 0) continue;
            var one = new NetWriter(64);
            try
            {
                one.WriteU8(0x03);
                one.WriteRef(id);
                one.WriteU16LE(sp.GlobalIndex);
                one.WriteU8(0);                                                                  
                Replicator.WriteTypedValue(one, sp.Type, MapForPeer(sp, value, p));
            }
            catch (Exception ex)
            {
                Log.Warn($"ScriptRuntime: cannot replicate {x.ClassName}.{storageKey}: {ex.Message}");
                return;
            }
            Out(p).WriteBytes(one.ToArray());
        }
    }

    void WriteParentUpdate(SInst x, byte p)
    {
        uint id = Wire(x, p);
        if (id == 0) return;
        var w = Out(p);
        w.WriteU8(0x03);
        w.WriteRef(id);
        w.WriteU16LE(_schema.ParentPropId);
        w.WriteU8(0);
        w.WriteRef(Wire(x.Parent, p));
    }

    void WriteDelete(SInst x, byte p)
    {
        uint id = Wire(x, p);
        if (id == 0) return;
        var w = Out(p);
        w.WriteU8(0x01);
        w.WriteRef(id);
    }

    void WriteRemoteEvent(SInst remote, byte peer, string eventName, Action<NetWriter> args)
    {
        if (!_schema.TryGet(remote.ClassName, out var cls) || !cls.EventByName.TryGetValue(eventName, out var ev)) return;
        uint id = Wire(remote, peer);
        if (id == 0) return;
        var w = Out(peer);
        w.WriteU8(0x07);
        w.WriteRef(id);
        w.WriteU16LE(ev.GlobalIndex);
        args(w);
    }

    void WriteTuple(NetWriter w, byte peer, IList<object?> vals)
    {
        w.WriteVarInt((ulong)vals.Count);
        foreach (var v in vals) WriteVariant(w, peer, v, 0);
    }

                                                                                                               
                                                                                                                  
                                                                
    void WriteVariant(NetWriter w, byte peer, object? v, int depth)
    {
            switch (v)
            {
                case null: w.WriteU8(0); break;
                case Dictionary<object, object?> t when depth < 32:
                {
                    bool isArray = true;
                    for (int k = 1; k <= t.Count && isArray; k++) isArray = t.ContainsKey((double)k);
                    if (isArray)
                    {
                        w.WriteU8(PropType.ValueArray);
                        w.WriteVarInt((ulong)t.Count);
                        for (int k = 1; k <= t.Count; k++) WriteVariant(w, peer, t[(double)k], depth + 1);
                        break;
                    }
                    var entries = t.Where(kv => kv.Key is string or double).ToList();
                    w.WriteU8(PropType.ValueTable);
                    w.WriteVarInt((ulong)entries.Count);
                    foreach (var (key, val) in entries)
                    {
                        w.WriteString(key is double d ? d.ToString("R", System.Globalization.CultureInfo.InvariantCulture) : (string)key);
                        WriteVariant(w, peer, val, depth + 1);
                    }
                    break;
                }
                case object?[] arr when depth < 32:
                    w.WriteU8(PropType.ValueArray);
                    w.WriteVarInt((ulong)arr.Length);
                    foreach (var item in arr) WriteVariant(w, peer, item, depth + 1);
                    break;
                case bool b: w.WriteU8(PropType.Bool); w.WriteBool(b); break;
                case double d: w.WriteU8(PropType.Double); w.WriteF64LE(d); break;
                case float f: w.WriteU8(PropType.Double); w.WriteF64LE(f); break;
                case int n: w.WriteU8(PropType.Double); w.WriteF64LE(n); break;
                case long n: w.WriteU8(PropType.Double); w.WriteF64LE(n); break;
                case string s: w.WriteU8(PropType.String); w.WriteString(s); break;
                case SInst x: w.WriteU8(PropType.Ref); w.WriteRef(Wire(x, peer)); break;
                case Vec3Val v3: w.WriteU8(PropType.Vector3); w.WriteVector3(v3.X, v3.Y, v3.Z); break;
                case Vec2Val v2: w.WriteU8(PropType.Vector2); w.WriteVector2(v2.X, v2.Y); break;
                case NumberRangeVal range: w.WriteU8(PropType.NumberRange); w.WriteNumberRange(range.Min, range.Max); break;
                case BufferVal buffer:
                    w.WriteU8(PropType.Buffer); w.WriteU8(0); w.WriteVarInt((ulong)buffer.Bytes.Length); w.WriteBytes(buffer.Bytes);
                    break;
                case Color3Val c: w.WriteU8(PropType.Color3); w.WriteColor3(c.R, c.G, c.B); break;
                                                                                           
                case BrickColorVal bc: w.WriteU8(PropType.BrickColor); w.WriteU16LE((ushort)bc.Number); break;
                case CFrameVal cf:
                    w.WriteU8(PropType.CFrame);
                    w.WriteCFrame(cf.X, cf.Y, cf.Z, cf.R00, cf.R01, cf.R02, cf.R10, cf.R11, cf.R12, cf.R20, cf.R21, cf.R22);
                    break;
                case UDim2Val u: w.WriteU8(PropType.UDim2); w.WriteUDim2(u.XS, u.XO, u.YS, u.YO); break;
                case EnumVal e when e.Enum is not null && _schema.TryGetEnumId(e.Enum, out ushort enumId):
                    w.WriteU8(PropType.Enum); w.WriteU16LE(enumId); w.WriteVarInt((ulong)(uint)e.Value);
                    break;
                case EnumVal e: w.WriteU8(PropType.Double); w.WriteF64LE(e.Value); break;
                default: w.WriteU8(0); break;
            }
    }
}

                                                                                              
static class Cf
{
    public static CFrameVal Mul(CFrameVal a, CFrameVal b) => new(
        a.X + a.R00 * b.X + a.R01 * b.Y + a.R02 * b.Z,
        a.Y + a.R10 * b.X + a.R11 * b.Y + a.R12 * b.Z,
        a.Z + a.R20 * b.X + a.R21 * b.Y + a.R22 * b.Z,
        a.R00 * b.R00 + a.R01 * b.R10 + a.R02 * b.R20, a.R00 * b.R01 + a.R01 * b.R11 + a.R02 * b.R21, a.R00 * b.R02 + a.R01 * b.R12 + a.R02 * b.R22,
        a.R10 * b.R00 + a.R11 * b.R10 + a.R12 * b.R20, a.R10 * b.R01 + a.R11 * b.R11 + a.R12 * b.R21, a.R10 * b.R02 + a.R11 * b.R12 + a.R12 * b.R22,
        a.R20 * b.R00 + a.R21 * b.R10 + a.R22 * b.R20, a.R20 * b.R01 + a.R21 * b.R11 + a.R22 * b.R21, a.R20 * b.R02 + a.R21 * b.R12 + a.R22 * b.R22);

    public static CFrameVal Inv(CFrameVal a) => new(
        -(a.R00 * a.X + a.R10 * a.Y + a.R20 * a.Z),
        -(a.R01 * a.X + a.R11 * a.Y + a.R21 * a.Z),
        -(a.R02 * a.X + a.R12 * a.Y + a.R22 * a.Z),
        a.R00, a.R10, a.R20, a.R01, a.R11, a.R21, a.R02, a.R12, a.R22);

    public static CFrameVal WithPos(CFrameVal a, float x, float y, float z) => a with { X = x, Y = y, Z = z };
}
