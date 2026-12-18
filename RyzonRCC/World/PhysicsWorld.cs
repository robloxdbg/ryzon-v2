using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics;
using RyzonRCC.Protocol;

namespace RyzonRCC.World;

             
                                                         
                                                                                     
                                                                                                            
                                                                                                                    
                                                                                                                 
              
public sealed class PhysicsWorld
{
    public const byte ServerOwnerId = 2;
    const float CellSize = 16f;
    const float DefaultSimulationRadius = 100f;
    const float OwnershipHysteresis = 15f;
    const float MaxPositionMagnitude = 1_000_000f;
    const float MaxVelocityMagnitude = 10_000f;
    const int MaxAssembliesPerPacket = 16;

    static readonly HashSet<string> BasePartClasses = new(StringComparer.Ordinal)
    {
        "Part", "WedgePart", "CornerWedgePart", "TrussPart",
        "Seat", "VehicleSeat", "SpawnLocation", "MeshPart", "UnionOperation", "IntersectOperation"
    };

    static readonly HashSet<string> JointClasses = new(StringComparer.Ordinal)
    {
        "Weld", "Snap", "Motor6D", "WeldConstraint", "Glue", "Rotate"
    };

    public sealed class StaticCollider
    {
        public uint Id;
        public Vector3 Center;
        public Vector3 HalfExtents;
        public Vector3 AabbMin;
        public Vector3 AabbMax;
        public Quaternion Rotation;
        public bool IsAxisAligned;
    }

    public sealed class DynamicBody
    {
        public uint CanonicalId;
        public WorldInstance? Instance;
        public Vector3 Position;
        public Quaternion Rotation = Quaternion.Identity;
        public Vector3 LinearVelocity;
        public Vector3 AngularVelocity;
        public Vector3 HalfExtents = new(1f, 1f, 1f);
        public bool IsBall;
        public bool CanCollide = true;
        public byte OwnerPeerId = ServerOwnerId;
        public bool OwnershipLocked;
        public bool IsCharacter;
        public bool Sleeping;
        public bool Fallen;
        public float SleepTimer;
        public byte StateByte = 0x28;
        public byte[]? HistoryBytes;
        public bool Dirty = true;
        public DateTime LastClientUpdateUtc = DateTime.MinValue;
    }

    public readonly record struct OwnershipChange(uint CanonicalPartId, string ClassName, byte NewOwnerPeerId);

    readonly object _gate = new();
    readonly PlaceWorld _world;
    readonly Dictionary<(int, int, int), List<StaticCollider>> _staticGrid = new();
    readonly Dictionary<uint, DynamicBody> _bodies = new();
    readonly Dictionary<byte, uint> _peerCharacters = new();
    readonly ConcurrentDictionary<(uint, uint), byte> _activeTouches = new();
    readonly List<OwnershipChange> _pendingOwnershipChanges = new();
    readonly HashSet<uint> _staticChecked = new();

    float _ownershipCheckAccum;
    ulong _packetSequence;

    public float Gravity { get; }
    public float FallenPartsDestroyHeight { get; }
    public int StaticColliderCount { get; private set; }
    public int DynamicBodyCount { get { lock (_gate) return _bodies.Count; } }

    public PhysicsWorld(PlaceWorld world)
    {
        _world = world;
        Gravity = ReadWorkspaceFloat(world, "Gravity", 196.2f);
        FallenPartsDestroyHeight = Math.Clamp(ReadWorkspaceFloat(world, "FallenPartsDestroyHeight", -500f), -50_000f, -10f);
        BuildFromPlace(world);
    }

    static float ReadWorkspaceFloat(PlaceWorld world, string propName, float fallback)
    {
        if (world.ServiceData.TryGetValue("Workspace", out var ws) &&
            ws.Props.TryGetValue(propName, out var v))
        {
            try
            {
                float f = Convert.ToSingle(v, CultureInfo.InvariantCulture);
                if (float.IsFinite(f)) return f;
            }
            catch { }
        }
        return fallback;
    }

    void BuildFromPlace(PlaceWorld world)
    {
        var partsById = new Dictionary<uint, WorldInstance>();
        var adj = new Dictionary<uint, List<uint>>();

        void AddEdge(uint a, uint b)
        {
            if (a == 0 || b == 0 || a == b) return;
            if (!adj.TryGetValue(a, out var la)) adj[a] = la = new List<uint>();
            la.Add(b);
            if (!adj.TryGetValue(b, out var lb)) adj[b] = lb = new List<uint>();
            lb.Add(a);
        }

        foreach (var inst in world.ReplicatedInstances)
        {
            if (BasePartClasses.Contains(inst.ClassName))
                partsById[inst.Id] = inst;
        }

        foreach (var inst in world.ReplicatedInstances)
        {
            if (!JointClasses.Contains(inst.ClassName)) continue;
            if (inst.Props.TryGetValue("Enabled", out var en) && en is bool b && !b) continue;
            uint p0 = inst.Props.TryGetValue("Part0", out var o0) && o0 is uint u0 ? u0 : 0;
            uint p1 = inst.Props.TryGetValue("Part1", out var o1) && o1 is uint u1 ? u1 : 0;
            if (partsById.ContainsKey(p0) && partsById.ContainsKey(p1))
                AddEdge(p0, p1);
        }

                                                                                                                  
        var partAabbs = new Dictionary<uint, (Vector3 Center, Vector3 Half, Quaternion Rot, Vector3 Min, Vector3 Max, bool AxisAligned)>(partsById.Count);
        var unanchoredGrid = new Dictionary<(int, int, int), List<uint>>();
        var unanchoredOverflow = new List<uint>();

        foreach (var (id, part) in partsById)
        {
            if (part.Props.GetValueOrDefault("CFrame") is not CFrameVal cf) continue;
            var sz = part.Props.GetValueOrDefault("size") as Vec3Val ?? new Vec3Val(4, 1, 2);
            var (center, rot) = PhysicsCodec.FromCFrame(cf);
            var half = new Vector3(MathF.Abs(sz.X) * 0.5f, MathF.Abs(sz.Y) * 0.5f, MathF.Abs(sz.Z) * 0.5f);
            ComputeWorldAabb(center, half, rot, out var min, out var max, out bool axisAligned);
            partAabbs[id] = (center, half, rot, min, max, axisAligned);

            bool anchored = part.Props.TryGetValue("Anchored", out var ao) && ao is bool ab && ab;
            if (!anchored)
            {
                int minX = CellCoord(min.X), maxX = CellCoord(max.X);
                int minY = CellCoord(min.Y), maxY = CellCoord(max.Y);
                int minZ = CellCoord(min.Z), maxZ = CellCoord(max.Z);
                if ((long)(maxX - minX + 1) * (maxY - minY + 1) * (maxZ - minZ + 1) > 1024)
                {
                    unanchoredOverflow.Add(id);
                }
                else
                {
                    for (int x = minX; x <= maxX; x++)
                    for (int y = minY; y <= maxY; y++)
                    for (int z = minZ; z <= maxZ; z++)
                    {
                        var key = (x, y, z);
                        if (!unanchoredGrid.TryGetValue(key, out var list))
                            unanchoredGrid[key] = list = new List<uint>();
                        list.Add(id);
                    }
                }
            }
        }

                                                                                                         
                                                                                                                  
        var grounded = new HashSet<uint>();
        var queue = new Queue<uint>();
        foreach (var (id, part) in partsById)
        {
            bool anchored = part.Props.TryGetValue("Anchored", out var ao) && ao is bool ab && ab;
            if (anchored && grounded.Add(id))
                queue.Enqueue(id);
        }

        const float TouchEps = 0.15f;
        var candidateSet = new HashSet<uint>();
        while (queue.Count > 0)
        {
            uint cur = queue.Dequeue();
            if (adj.TryGetValue(cur, out var neighbors))
            {
                foreach (uint nxt in neighbors)
                {
                    if (grounded.Add(nxt))
                        queue.Enqueue(nxt);
                }
            }

            if (!partAabbs.TryGetValue(cur, out var curBox)) continue;
            var curPart = partsById[cur];
            var qMin = curBox.Min - new Vector3(TouchEps);
            var qMax = curBox.Max + new Vector3(TouchEps);

            int minX = CellCoord(qMin.X), maxX = CellCoord(qMax.X);
            int minY = CellCoord(qMin.Y), maxY = CellCoord(qMax.Y);
            int minZ = CellCoord(qMin.Z), maxZ = CellCoord(qMax.Z);

                                                                                                                 
            if ((long)(maxX - minX + 1) * (maxY - minY + 1) * (maxZ - minZ + 1) > 4096)
            {
                foreach (var (candId, candBox) in partAabbs)
                {
                    if (grounded.Contains(candId)) continue;
                    if (AabbOverlaps(qMin, qMax, candBox.Min, candBox.Max) &&
                        HasJoiningSurface(curPart, partsById[candId]))
                    {
                        if (grounded.Add(candId)) queue.Enqueue(candId);
                    }
                }
                continue;
            }

            candidateSet.Clear();
            foreach (uint ov in unanchoredOverflow)
                if (!grounded.Contains(ov)) candidateSet.Add(ov);

            for (int x = minX; x <= maxX; x++)
            for (int y = minY; y <= maxY; y++)
            for (int z = minZ; z <= maxZ; z++)
            {
                if (!unanchoredGrid.TryGetValue((x, y, z), out var cell)) continue;
                for (int i = 0; i < cell.Count; i++)
                {
                    uint cid = cell[i];
                    if (!grounded.Contains(cid)) candidateSet.Add(cid);
                }
            }

            foreach (uint candId in candidateSet)
            {
                if (grounded.Contains(candId)) continue;
                var candBox = partAabbs[candId];
                if (AabbOverlaps(qMin, qMax, candBox.Min, candBox.Max) &&
                    HasJoiningSurface(curPart, partsById[candId]))
                {
                    if (grounded.Add(candId)) queue.Enqueue(candId);
                }
            }
        }

                                                             
        int staticCount = 0;
        foreach (uint id in grounded)
        {
            var part = partsById[id];
            bool canCollide = !part.Props.TryGetValue("CanCollide", out var cc) || (cc is bool cb && cb);
            if (!canCollide) continue;
            if (!partAabbs.TryGetValue(id, out var box)) continue;
            if (box.Half.X < 1e-4f || box.Half.Y < 1e-4f || box.Half.Z < 1e-4f) continue;

            var col = new StaticCollider
            {
                Id = id,
                Center = box.Center,
                HalfExtents = box.Half,
                AabbMin = box.Min,
                AabbMax = box.Max,
                Rotation = box.Rot,
                IsAxisAligned = box.AxisAligned,
            };
            InsertStaticCollider(col);
            staticCount++;
        }
        StaticColliderCount = staticCount;

                                                                                                       
        var visited = new HashSet<uint>(grounded);
        // Parts held by a mover would only fall here, since movers are not simulated on the server.
        var held = world.ReplicatedInstances
            .Where(i => i.ClassName is "BodyVelocity" or "BodyPosition" or "BodyForce")
            .Select(i => i.ParentId).ToHashSet();
        int dynamicCount = 0;
        foreach (var (id, part) in partsById)
        {
            if (visited.Contains(id)) continue;

                                          
            var comp = new List<WorldInstance>();
            var q = new Queue<uint>();
            visited.Add(id);
            q.Enqueue(id);
            while (q.Count > 0)
            {
                uint cur = q.Dequeue();
                comp.Add(partsById[cur]);
                if (!adj.TryGetValue(cur, out var neighbors)) continue;
                foreach (uint nxt in neighbors)
                {
                    if (visited.Add(nxt))
                        q.Enqueue(nxt);
                }
            }

                                                          
            if (comp.Any(p => held.Contains(p.Id))) continue;

            WorldInstance root = comp[0];
            float bestVol = -1f;
            foreach (var p in comp)
            {
                var s = p.Props.GetValueOrDefault("size") as Vec3Val ?? new Vec3Val(4, 1, 2);
                float vol = MathF.Abs(s.X * s.Y * s.Z);
                if (vol > bestVol) { bestVol = vol; root = p; }
            }

            var cf = root.Props.GetValueOrDefault("CFrame") as CFrameVal ?? new CFrameVal(0, 10, 0);
            var sz = root.Props.GetValueOrDefault("size") as Vec3Val ?? new Vec3Val(4, 1, 2);
            var vel = root.Props.GetValueOrDefault("Velocity") as Vec3Val;
            var rvel = root.Props.GetValueOrDefault("RotVelocity") as Vec3Val;
            var (pos, rot) = PhysicsCodec.FromCFrame(cf);
            bool canCollide = !root.Props.TryGetValue("CanCollide", out var cc) || (cc is bool cb && cb);
            bool isBall = root.Props.TryGetValue("shape", out var sh) && Convert.ToInt32(sh) == 0;

            var body = new DynamicBody
            {
                CanonicalId = root.Id,
                Instance = root,
                Position = pos,
                Rotation = rot,
                LinearVelocity = vel is not null ? new Vector3(vel.X, vel.Y, vel.Z) : Vector3.Zero,
                AngularVelocity = rvel is not null ? new Vector3(rvel.X, rvel.Y, rvel.Z) : Vector3.Zero,
                HalfExtents = new Vector3(MathF.Max(0.1f, MathF.Abs(sz.X) * 0.5f), MathF.Max(0.1f, MathF.Abs(sz.Y) * 0.5f), MathF.Max(0.1f, MathF.Abs(sz.Z) * 0.5f)),
                IsBall = isBall,
                CanCollide = canCollide,
                OwnerPeerId = ServerOwnerId,
                OwnershipLocked = false,
                Sleeping = false,
                Dirty = true,
            };
            _bodies[root.Id] = body;
            dynamicCount++;
        }

        Log.Info($"PhysicsWorld: initialized {staticCount} static colliders, {dynamicCount} dynamic assemblies (Gravity={Gravity}, FallenHeight={FallenPartsDestroyHeight})");
    }

    void InsertStaticCollider(StaticCollider col)
    {
        int minX = CellCoord(col.AabbMin.X), maxX = CellCoord(col.AabbMax.X);
        int minY = CellCoord(col.AabbMin.Y), maxY = CellCoord(col.AabbMax.Y);
        int minZ = CellCoord(col.AabbMin.Z), maxZ = CellCoord(col.AabbMax.Z);

                                                                                                                         
        int spanX = maxX - minX + 1;
        int spanY = maxY - minY + 1;
        int spanZ = maxZ - minZ + 1;
        if ((long)spanX * spanY * spanZ > 4096)
        {
                                                                   
            var key = (int.MinValue, 0, 0);
            if (!_staticGrid.TryGetValue(key, out var list))
                _staticGrid[key] = list = new List<StaticCollider>();
            list.Add(col);
            return;
        }

        for (int x = minX; x <= maxX; x++)
        for (int y = minY; y <= maxY; y++)
        for (int z = minZ; z <= maxZ; z++)
        {
            var key = (x, y, z);
            if (!_staticGrid.TryGetValue(key, out var list))
                _staticGrid[key] = list = new List<StaticCollider>();
            list.Add(col);
        }
    }

    static int CellCoord(float v) => (int)MathF.Floor(v / CellSize);

    public void RegisterCharacter(byte peerId, uint hrpId, Vector3 spawnPos)
    {
        lock (_gate)
        {
            _peerCharacters[peerId] = hrpId;
            _bodies[hrpId] = new DynamicBody
            {
                CanonicalId = hrpId,
                Position = spawnPos,
                Rotation = Quaternion.Identity,
                HalfExtents = new Vector3(1f, 2.5f, 0.5f),
                CanCollide = true,
                OwnerPeerId = peerId,
                OwnershipLocked = true,
                IsCharacter = true,
                Sleeping = false,
                Dirty = true,
                LastClientUpdateUtc = DateTime.UtcNow,
            };
        }
    }

    public void UnregisterPeer(byte peerId)
    {
        lock (_gate)
        {
            if (_peerCharacters.Remove(peerId, out uint hrpId))
                _bodies.Remove(hrpId);

            foreach (var body in _bodies.Values)
            {
                if (body.OwnerPeerId == peerId && !body.OwnershipLocked)
                {
                    body.OwnerPeerId = ServerOwnerId;
                    body.Sleeping = false;
                    body.Dirty = true;
                    _pendingOwnershipChanges.Add(new OwnershipChange(body.CanonicalId, body.Instance?.ClassName ?? "Part", ServerOwnerId));
                }
            }
        }
    }

    public Vector3? GetPeerCharacterPosition(byte peerId)
    {
        lock (_gate)
        {
            if (_peerCharacters.TryGetValue(peerId, out uint hrpId) && _bodies.TryGetValue(hrpId, out var body))
                return body.Position;
            return null;
        }
    }

                 
                                                                                     
                                                                                                                             
                  
    public (int Accepted, bool CharacterFellOutOfWorld, bool CharacterDied) ApplyClientPhysicsPacket(
        byte peerId,
        ReadOnlySpan<byte> rawPacket,
        Func<uint, uint>? peerToCanonicalId = null)
    {
        var pkt = PhysicsCodec.DecodePhysicsPacket(rawPacket, isServerToClient: false);
        if (pkt is null || pkt.Assemblies.Count == 0)
            return (0, false, false);

        int accepted = 0;
        bool fell = false, died = false;
        var now = DateTime.UtcNow;

        lock (_gate)
        {
            foreach (var a in pkt.Assemblies)
            {
                if (a.Position.LengthSquared() > MaxPositionMagnitude * MaxPositionMagnitude) continue;
                if (a.LinearVelocity.LengthSquared() > MaxVelocityMagnitude * MaxVelocityMagnitude) continue;

                uint canonicalId = peerToCanonicalId is not null ? peerToCanonicalId(a.RootPartId) : a.RootPartId;
                if (!_bodies.TryGetValue(canonicalId, out var body))
                    continue;

                                                                                         
                if (body.OwnerPeerId != peerId)
                    continue;

                body.Position = a.Position;
                body.Rotation = a.Rotation;
                body.LinearVelocity = a.LinearVelocity;
                body.AngularVelocity = a.AngularVelocity;
                body.StateByte = a.StateByte;
                body.HistoryBytes = a.HistoryBytes;
                body.LastClientUpdateUtc = now;
                body.Sleeping = false;
                body.Dirty = true;
                accepted++;

                if (body.Instance is not null)
                    body.Instance.Props["CFrame"] = PhysicsCodec.ToCFrame(body.Position, body.Rotation);

                if (body.IsCharacter && body.Position.Y < FallenPartsDestroyHeight)
                    fell = true;
                                                                             
                if (body.IsCharacter && (a.StateByte & 0x1F) == 15)
                    died = true;
            }
        }

        return (accepted, fell, died);
    }

    public void ApplyClientTouchesPacket(byte peerId, ReadOnlySpan<byte> rawPacket, Func<uint, uint>? peerToCanonicalId = null)
    {
        var pairs = PhysicsCodec.DecodeTouchesPacket(rawPacket);
        foreach (var p in pairs)
        {
            uint a = peerToCanonicalId is not null ? peerToCanonicalId(p.PartAId) : p.PartAId;
            uint b = peerToCanonicalId is not null ? peerToCanonicalId(p.PartBId) : p.PartBId;
            if (a == 0 || b == 0) continue;
            var key = a < b ? (a, b) : (b, a);
            bool ended = (p.Flags & 0x80) != 0;
            if (ended)
                _activeTouches.TryRemove(key, out _);
            else
                _activeTouches[key] = p.Flags;
            TouchReported?.Invoke(peerId, a, b, !ended);
        }
    }

                 
                                                                                                     
                                                                                                        
                  
    public List<OwnershipChange> Step(float dt)
    {
        dt = Math.Clamp(dt, 0.001f, 0.05f);
        List<OwnershipChange> changes;

        lock (_gate)
        {
                                                                                          
            _ownershipCheckAccum += dt;
            if (_ownershipCheckAccum >= 0.5f)
            {
                _ownershipCheckAccum = 0f;
                                                                                                               
                                                                                                                
                                                                                                     
                if (RyzonRCC.Protocol.DebugFlags.On("RYZON_DYNAMIC_OWNERSHIP"))
                    UpdateDynamicOwnershipLocked();
            }

                                                            
            var awakeBodies = new List<DynamicBody>();
            foreach (var body in _bodies.Values)
            {
                if (body.OwnerPeerId != ServerOwnerId || body.Sleeping || body.Fallen || body.IsCharacter)
                    continue;
                awakeBodies.Add(body);
            }

            foreach (var body in awakeBodies)
            {
                StepBodyLocked(body, dt);
            }

                                                                                                                 
            int dynCap = Math.Min(awakeBodies.Count, 128);
            for (int i = 0; i < dynCap; i++)
            {
                var a = awakeBodies[i];
                if (!a.CanCollide) continue;
                for (int j = i + 1; j < dynCap; j++)
                {
                    var b = awakeBodies[j];
                    if (!b.CanCollide) continue;
                    ResolveDynamicPair(a, b);
                }
            }

                                                           
            foreach (var body in awakeBodies)
            {
                if (body.Position.Y < FallenPartsDestroyHeight)
                {
                    body.Fallen = true;
                    body.Sleeping = true;
                    body.LinearVelocity = Vector3.Zero;
                    body.AngularVelocity = Vector3.Zero;
                    continue;
                }

                float speedSq = body.LinearVelocity.LengthSquared();
                float angSq = body.AngularVelocity.LengthSquared();
                if (speedSq < 0.05f && angSq < 0.05f)
                {
                    body.SleepTimer += dt;
                    if (body.SleepTimer >= 0.5f)
                    {
                        body.Sleeping = true;
                        body.LinearVelocity = Vector3.Zero;
                        body.AngularVelocity = Vector3.Zero;
                    }
                }
                else
                {
                    body.SleepTimer = 0f;
                }

                body.Dirty = true;
                if (body.Instance is not null)
                    body.Instance.Props["CFrame"] = PhysicsCodec.ToCFrame(body.Position, body.Rotation);
            }

            changes = _pendingOwnershipChanges.Count > 0 ? new List<OwnershipChange>(_pendingOwnershipChanges) : [];
            _pendingOwnershipChanges.Clear();
        }

        return changes;
    }

    void UpdateDynamicOwnershipLocked()
    {
        if (_peerCharacters.Count == 0) return;

        var charPositions = new List<(byte PeerId, Vector3 Pos)>(_peerCharacters.Count);
        foreach (var (peerId, hrpId) in _peerCharacters)
        {
            if (_bodies.TryGetValue(hrpId, out var cBody))
                charPositions.Add((peerId, cBody.Position));
        }
        if (charPositions.Count == 0) return;

        float radiusSq = DefaultSimulationRadius * DefaultSimulationRadius;
        float releaseRadiusSq = (DefaultSimulationRadius + OwnershipHysteresis) * (DefaultSimulationRadius + OwnershipHysteresis);

        foreach (var body in _bodies.Values)
        {
            if (body.OwnershipLocked || body.Fallen) continue;

            byte bestPeer = ServerOwnerId;
            float bestDistSq = float.MaxValue;
            float currentOwnerDistSq = float.MaxValue;

            foreach (var (peerId, cPos) in charPositions)
            {
                float dSq = Vector3.DistanceSquared(body.Position, cPos);
                if (peerId == body.OwnerPeerId) currentOwnerDistSq = dSq;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    bestPeer = peerId;
                }
            }

            if (body.OwnerPeerId == ServerOwnerId)
            {
                if (bestPeer != ServerOwnerId && bestDistSq <= radiusSq)
                {
                    body.OwnerPeerId = bestPeer;
                    body.Sleeping = false;
                    body.Dirty = true;
                    _pendingOwnershipChanges.Add(new OwnershipChange(body.CanonicalId, body.Instance?.ClassName ?? "Part", bestPeer));
                }
            }
            else
            {
                if (currentOwnerDistSq > releaseRadiusSq)
                {
                    byte nextOwner = bestDistSq <= radiusSq ? bestPeer : ServerOwnerId;
                    if (nextOwner != body.OwnerPeerId)
                    {
                        body.OwnerPeerId = nextOwner;
                        body.Sleeping = false;
                        body.Dirty = true;
                        _pendingOwnershipChanges.Add(new OwnershipChange(body.CanonicalId, body.Instance?.ClassName ?? "Part", nextOwner));
                    }
                }
            }
        }
    }

    void StepBodyLocked(DynamicBody body, float dt)
    {
                                  
        body.LinearVelocity += new Vector3(0f, -Gravity * dt, 0f);
        body.LinearVelocity *= 0.996f;
        body.AngularVelocity *= 0.98f;

                                  
        float speedSq = body.LinearVelocity.LengthSquared();
        if (speedSq > 250_000f)
            body.LinearVelocity = Vector3.Normalize(body.LinearVelocity) * 500f;

        body.Position += body.LinearVelocity * dt;

        if (body.AngularVelocity.LengthSquared() > 1e-6f)
        {
            float angle = body.AngularVelocity.Length() * dt;
            var axis = Vector3.Normalize(body.AngularVelocity);
            body.Rotation = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(axis, angle) * body.Rotation);
        }

        if (!body.CanCollide) return;

                                    
        ComputeWorldAabb(body.Position, body.HalfExtents, body.Rotation, out var bMin, out var bMax, out _);
        int minX = CellCoord(bMin.X), maxX = CellCoord(bMax.X);
        int minY = CellCoord(bMin.Y), maxY = CellCoord(bMax.Y);
        int minZ = CellCoord(bMin.Z), maxZ = CellCoord(bMax.Z);

        _staticChecked.Clear();

        void TestBucket((int, int, int) key)
        {
            if (!_staticGrid.TryGetValue(key, out var bucket)) return;
            for (int i = 0; i < bucket.Count; i++)
            {
                var col = bucket[i];
                if (!_staticChecked.Add(col.Id)) continue;
                ResolveStaticCollision(body, col);
            }
        }

                                                                       
        TestBucket((int.MinValue, 0, 0));

        for (int x = minX; x <= maxX; x++)
        for (int y = minY; y <= maxY; y++)
        for (int z = minZ; z <= maxZ; z++)
            TestBucket((x, y, z));
    }

    static void ResolveStaticCollision(DynamicBody body, StaticCollider col)
    {
                                     
        var bHalf = body.HalfExtents;
        var bMin = body.Position - bHalf;
        var bMax = body.Position + bHalf;

        if (bMax.X <= col.AabbMin.X || bMin.X >= col.AabbMax.X ||
            bMax.Y <= col.AabbMin.Y || bMin.Y >= col.AabbMax.Y ||
            bMax.Z <= col.AabbMin.Z || bMin.Z >= col.AabbMax.Z)
            return;

                                                                                                
        Vector3 normal;
        float penetration;

        if (col.IsAxisAligned)
        {
            float ox = MathF.Min(bMax.X - col.AabbMin.X, col.AabbMax.X - bMin.X);
            float oy = MathF.Min(bMax.Y - col.AabbMin.Y, col.AabbMax.Y - bMin.Y);
            float oz = MathF.Min(bMax.Z - col.AabbMin.Z, col.AabbMax.Z - bMin.Z);

            if (oy <= ox && oy <= oz)
            {
                penetration = oy;
                normal = body.Position.Y >= col.Center.Y ? Vector3.UnitY : -Vector3.UnitY;
            }
            else if (ox <= oz)
            {
                penetration = ox;
                normal = body.Position.X >= col.Center.X ? Vector3.UnitX : -Vector3.UnitX;
            }
            else
            {
                penetration = oz;
                normal = body.Position.Z >= col.Center.Z ? Vector3.UnitZ : -Vector3.UnitZ;
            }
        }
        else
        {
                                                                                                        
            var invRot = Quaternion.Conjugate(col.Rotation);
            var localPos = Vector3.Transform(body.Position - col.Center, invRot);
            float radius = body.IsBall
                ? bHalf.X
                : MathF.Min(bHalf.X, MathF.Min(bHalf.Y, bHalf.Z));

            var closest = Vector3.Clamp(localPos, -col.HalfExtents, col.HalfExtents);
            var diff = localPos - closest;
            float distSq = diff.LengthSquared();
            if (distSq >= radius * radius) return;

            Vector3 localNormal;
            if (distSq > 1e-8f)
            {
                float dist = MathF.Sqrt(distSq);
                localNormal = diff / dist;
                penetration = radius - dist;
            }
            else
            {
                                                                           
                float dx = col.HalfExtents.X - MathF.Abs(localPos.X);
                float dy = col.HalfExtents.Y - MathF.Abs(localPos.Y);
                float dz = col.HalfExtents.Z - MathF.Abs(localPos.Z);
                if (dy <= dx && dy <= dz)
                {
                    localNormal = localPos.Y >= 0 ? Vector3.UnitY : -Vector3.UnitY;
                    penetration = dy + radius;
                }
                else if (dx <= dz)
                {
                    localNormal = localPos.X >= 0 ? Vector3.UnitX : -Vector3.UnitX;
                    penetration = dx + radius;
                }
                else
                {
                    localNormal = localPos.Z >= 0 ? Vector3.UnitZ : -Vector3.UnitZ;
                    penetration = dz + radius;
                }
            }
            normal = Vector3.Normalize(Vector3.Transform(localNormal, col.Rotation));
        }

                                           
        body.Position += normal * penetration;

        float vn = Vector3.Dot(body.LinearVelocity, normal);
        if (vn < 0f)
        {
            const float restitution = 0.15f;
            float bounce = vn < -3f ? -(1f + restitution) * vn : -vn;
            body.LinearVelocity += normal * bounce;

                               
            var tangent = body.LinearVelocity - normal * Vector3.Dot(body.LinearVelocity, normal);
            body.LinearVelocity -= tangent * 0.2f;
            if (normal.Y > 0.5f)
                body.AngularVelocity *= 0.85f;
        }
    }

    static void ResolveDynamicPair(DynamicBody a, DynamicBody b)
    {
        var diff = b.Position - a.Position;
        var sumHalf = a.HalfExtents + b.HalfExtents;
        float ox = sumHalf.X - MathF.Abs(diff.X);
        if (ox <= 0f) return;
        float oy = sumHalf.Y - MathF.Abs(diff.Y);
        if (oy <= 0f) return;
        float oz = sumHalf.Z - MathF.Abs(diff.Z);
        if (oz <= 0f) return;

        Vector3 normal;
        float pen;
        if (oy <= ox && oy <= oz) { pen = oy; normal = diff.Y >= 0 ? Vector3.UnitY : -Vector3.UnitY; }
        else if (ox <= oz) { pen = ox; normal = diff.X >= 0 ? Vector3.UnitX : -Vector3.UnitX; }
        else { pen = oz; normal = diff.Z >= 0 ? Vector3.UnitZ : -Vector3.UnitZ; }

        var sep = normal * (pen * 0.5f);
        a.Position -= sep;
        b.Position += sep;

        var relVel = b.LinearVelocity - a.LinearVelocity;
        float vn = Vector3.Dot(relVel, normal);
        if (vn < 0f)
        {
            var impulse = normal * (vn * 0.55f);
            a.LinearVelocity += impulse;
            b.LinearVelocity -= impulse;
        }
    }

                 
                                                                                                       
                                                                                    
                  
    public List<byte[]> BuildServerPacketsForPeer(byte targetPeerId, Func<uint, uint>? canonicalToPeerId = null)
    {
        var packets = new List<byte[]>();
        var batch = new List<PhysicsAssemblyState>(MaxAssembliesPerPacket);
        ulong nowMs = (ulong)Environment.TickCount64;

        lock (_gate)
        {
            foreach (var body in _bodies.Values)
            {
                if (body.OwnerPeerId == targetPeerId || body.Fallen) continue;
                if (!body.Dirty && body.Sleeping) continue;

                                                                                        
                uint mappedId = body.IsCharacter || canonicalToPeerId is null ? body.CanonicalId : canonicalToPeerId(body.CanonicalId);
                if (mappedId == 0) continue;

                batch.Add(new PhysicsAssemblyState
                {
                    RootPartId = mappedId,
                    Position = body.Position,
                    Rotation = body.Rotation,
                    LinearVelocity = body.LinearVelocity,
                    AngularVelocity = body.AngularVelocity,
                    StateByte = body.StateByte,
                    HistoryBytes = body.HistoryBytes,
                });

                if (batch.Count >= MaxAssembliesPerPacket)
                {
                    packets.Add(PhysicsCodec.EncodeServerPhysicsPacket(nowMs, ++_packetSequence, batch));
                    batch.Clear();
                }
            }

            if (batch.Count > 0)
            {
                packets.Add(PhysicsCodec.EncodeServerPhysicsPacket(nowMs, ++_packetSequence, batch));
            }
        }

        return packets;
    }

                                                                                                                   

                                                                                                   
    public void AddRuntimeBody(uint id, Vector3 pos, Quaternion rot, Vector3 halfExtents, Vector3 velocity,
        byte owner, bool isBall, bool canCollide)
    {
        lock (_gate)
        {
            _bodies[id] = new DynamicBody
            {
                CanonicalId = id,
                Position = pos,
                Rotation = rot,
                HalfExtents = halfExtents,
                LinearVelocity = velocity,
                IsBall = isBall,
                CanCollide = canCollide,
                OwnerPeerId = owner,
                OwnershipLocked = true,
                Sleeping = false,
                Dirty = true,
                LastClientUpdateUtc = DateTime.UtcNow,
            };
        }
    }

    public void RemoveBody(uint id)
    {
        lock (_gate)
        {
            if (_bodies.TryGetValue(id, out var b) && !b.IsCharacter)
                _bodies.Remove(id);
        }
    }

    public bool HasBody(uint id)
    {
        lock (_gate) return _bodies.ContainsKey(id);
    }

    public bool TryGetPose(uint id, out Vector3 pos, out Quaternion rot, out Vector3 velocity)
    {
        lock (_gate)
        {
            if (_bodies.TryGetValue(id, out var b))
            {
                pos = b.Position; rot = b.Rotation; velocity = b.LinearVelocity;
                return true;
            }
        }
        pos = default; rot = Quaternion.Identity; velocity = default;
        return false;
    }

    public void SetBodyPose(uint id, Vector3? pos, Quaternion? rot, Vector3? velocity)
    {
        lock (_gate)
        {
            if (!_bodies.TryGetValue(id, out var b)) return;
            if (pos is { } p) b.Position = p;
            if (rot is { } r) b.Rotation = r;
            if (velocity is { } v) b.LinearVelocity = v;
            b.Sleeping = false;
            b.SleepTimer = 0f;
            b.Fallen = false;
            b.Dirty = true;
        }
    }

                                                                                                                             
    public void QueryOverlaps(Vector3 center, Vector3 half, Quaternion rot, uint selfId, List<uint> results)
    {
        ComputeWorldAabb(center, half + new Vector3(0.05f), rot, out var qMin, out var qMax, out _);
        lock (_gate)
        {
            var seen = new HashSet<uint>();
            void Bucket((int, int, int) key)
            {
                if (!_staticGrid.TryGetValue(key, out var bucket)) return;
                foreach (var col in bucket)
                {
                    if (col.Id == selfId || !seen.Add(col.Id)) continue;
                    if (AabbOverlaps(qMin, qMax, col.AabbMin, col.AabbMax)) results.Add(col.Id);
                }
            }
            Bucket((int.MinValue, 0, 0));
            int minX = CellCoord(qMin.X), maxX = CellCoord(qMax.X);
            int minY = CellCoord(qMin.Y), maxY = CellCoord(qMax.Y);
            int minZ = CellCoord(qMin.Z), maxZ = CellCoord(qMax.Z);
            if ((long)(maxX - minX + 1) * (maxY - minY + 1) * (maxZ - minZ + 1) <= 4096)
            {
                for (int x = minX; x <= maxX; x++)
                for (int y = minY; y <= maxY; y++)
                for (int z = minZ; z <= maxZ; z++)
                    Bucket((x, y, z));
            }
            foreach (var b in _bodies.Values)
            {
                if (b.CanonicalId == selfId || b.Fallen) continue;
                if (AabbOverlaps(qMin, qMax, b.Position - b.HalfExtents, b.Position + b.HalfExtents))
                    results.Add(b.CanonicalId);
            }
        }
    }

                                                                                                            
    public event Action<byte, uint, uint, bool>? TouchReported;

                                                                                                      
    public void ClearDirtyFlags()
    {
        lock (_gate)
        {
            foreach (var body in _bodies.Values)
            {
                if (body.Sleeping || body.OwnerPeerId != ServerOwnerId)
                    body.Dirty = false;
            }
        }
    }

    static void ComputeWorldAabb(Vector3 center, Vector3 half, Quaternion rot, out Vector3 min, out Vector3 max, out bool axisAligned)
    {
        PhysicsCodec.QuaternionToMatrix(rot,
            out float r00, out float r01, out float r02,
            out float r10, out float r11, out float r12,
            out float r20, out float r21, out float r22);

        float ex = MathF.Abs(r00) * half.X + MathF.Abs(r01) * half.Y + MathF.Abs(r02) * half.Z;
        float ey = MathF.Abs(r10) * half.X + MathF.Abs(r11) * half.Y + MathF.Abs(r12) * half.Z;
        float ez = MathF.Abs(r20) * half.X + MathF.Abs(r21) * half.Y + MathF.Abs(r22) * half.Z;
        var ext = new Vector3(ex, ey, ez);
        min = center - ext;
        max = center + ext;

                                                                               
        axisAligned =
            (MathF.Abs(r00) > 0.999f || MathF.Abs(r01) > 0.999f || MathF.Abs(r02) > 0.999f) &&
            (MathF.Abs(r10) > 0.999f || MathF.Abs(r11) > 0.999f || MathF.Abs(r12) > 0.999f) &&
            (MathF.Abs(r20) > 0.999f || MathF.Abs(r21) > 0.999f || MathF.Abs(r22) > 0.999f);
    }

    static bool AabbOverlaps(Vector3 aMin, Vector3 aMax, Vector3 bMin, Vector3 bMax) =>
        aMin.X <= bMax.X && aMax.X >= bMin.X &&
        aMin.Y <= bMax.Y && aMax.Y >= bMin.Y &&
        aMin.Z <= bMax.Z && aMax.Z >= bMin.Z;

    static int GetSurface(WorldInstance part, string name, int fallback)
    {
        if (part.Props.TryGetValue(name, out var v))
        {
            try { return Convert.ToInt32(v, CultureInfo.InvariantCulture); } catch { }
        }
        return fallback;
    }

    static bool HasJoiningSurface(WorldInstance a, WorldInstance b)
    {
        int aTop = GetSurface(a, "TopSurface", 3);
        int aBot = GetSurface(a, "BottomSurface", 4);
        int bTop = GetSurface(b, "TopSurface", 3);
        int bBot = GetSurface(b, "BottomSurface", 4);

                                                        
        if ((aTop == 3 && bBot == 4) || (bTop == 3 && aBot == 4))
            return true;

                                                        
        static bool AnySticky(WorldInstance p, int top, int bot)
        {
            if (top is 1 or 2 or 5 || bot is 1 or 2 or 5) return true;
            if (GetSurface(p, "FrontSurface", 0) is 1 or 2 or 5) return true;
            if (GetSurface(p, "BackSurface", 0) is 1 or 2 or 5) return true;
            if (GetSurface(p, "LeftSurface", 0) is 1 or 2 or 5) return true;
            if (GetSurface(p, "RightSurface", 0) is 1 or 2 or 5) return true;
            return false;
        }

        return AnySticky(a, aTop, aBot) || AnySticky(b, bTop, bBot);
    }
}
