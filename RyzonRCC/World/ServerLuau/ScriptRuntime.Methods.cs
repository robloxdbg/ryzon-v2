using System.Numerics;
using RyzonRCC.Protocol;

namespace RyzonRCC.World.ServerLuau;

public sealed partial class ScriptRuntime
{
    bool CallMethod(SInst x, string method, List<object?> a, out List<object?> results)
    {
        results = new List<object?>();
        object? A(int i) => i < a.Count ? a[i] : null;
        switch (method)
        {
            case "GetPartBoundsInBox": case "GetPartBoundsInRadius":
            {
                                                                                 
                Vector3 centre, half;
                float radius = -1;
                if (method == "GetPartBoundsInBox")
                {
                    if (A(0) is not CFrameVal at || A(1) is not Vec3Val size) return false;
                    centre = new(at.X, at.Y, at.Z); half = new Vector3(size.X, size.Y, size.Z) * 0.5f;
                }
                else
                {
                    if (A(0) is not Vec3Val at) return false;
                    radius = (float)Num(A(1)); centre = new(at.X, at.Y, at.Z); half = new(radius);
                }
                var options = A(2) as Dictionary<object, object?>;
                var listed = (options?.GetValueOrDefault("FilterDescendantsInstances") as Dictionary<object, object?>)?.Values.OfType<SInst>().ToList() ?? new();
                bool include = IsIncludeFilter(options?.GetValueOrDefault("FilterType"));
                var found = new List<object?>();
                foreach (var part in _insts.Values)
                {
                    if (part.Destroyed || !IsBasePart(part) || part.ClassName == "Terrain" || !InWorkspace(part)) continue;
                    if (listed.Count > 0 && listed.Any(l => l == part || IsAncestorOf(l, part)) != include) continue;
                    var cf = GetCFrame(part);
                    var s = part.Data.Props.GetValueOrDefault("size") as Vec3Val ?? new Vec3Val(4, 1.2f, 2);
                    var ph = new Vector3(s.X, s.Y, s.Z) * 0.5f;
                    var p = new Vector3(cf.X, cf.Y, cf.Z);
                    if (radius >= 0)
                    {
                        if (Vector3.Distance(Vector3.Clamp(centre, p - ph, p + ph), centre) > radius) continue;
                    }
                    else if (MathF.Abs(p.X - centre.X) > half.X + ph.X || MathF.Abs(p.Y - centre.Y) > half.Y + ph.Y || MathF.Abs(p.Z - centre.Z) > half.Z + ph.Z) continue;
                    found.Add(part);
                }
                results.Add(found.ToArray());
                return true;
            }

            case "FindPartsInRegion3": case "FindPartsInRegion3WithIgnoreList": case "FindPartsInRegion3WithWhiteList":
            {
                if (A(0) is not Dictionary<object, object?> reg) return false;
                Vector3 mn, mx;
                if (reg.GetValueOrDefault("Min") is Vec3Val rmin && reg.GetValueOrDefault("Max") is Vec3Val rmax)
                { mn = new(rmin.X, rmin.Y, rmin.Z); mx = new(rmax.X, rmax.Y, rmax.Z); }
                else if (reg.GetValueOrDefault("CFrame") is CFrameVal rc && reg.GetValueOrDefault("Size") is Vec3Val rs)
                { var h = new Vector3(rs.X, rs.Y, rs.Z) * 0.5f; var c = new Vector3(rc.X, rc.Y, rc.Z); mn = c - h; mx = c + h; }
                else return false;
                var listed = (A(1) as Dictionary<object, object?>)?.Values.OfType<SInst>().ToList() ?? new();
                bool white = method.EndsWith("WhiteList", StringComparison.Ordinal);
                int cap = A(2) is double cd ? Math.Max(1, (int)cd) : 20;
                var found = new List<object?>();
                foreach (var part in _insts.Values)
                {
                    if (found.Count >= cap) break;
                    if (part.Destroyed || !IsBasePart(part) || part.ClassName == "Terrain" || !InWorkspace(part)) continue;
                    if (method != "FindPartsInRegion3" && listed.Count > 0 && listed.Any(l => l == part || IsAncestorOf(l, part)) != white) continue;
                    var pc = GetCFrame(part);
                    var ps = part.Data.Props.GetValueOrDefault("size") as Vec3Val ?? new Vec3Val(4, 1.2f, 2);
                    var ph = new Vector3(ps.X, ps.Y, ps.Z) * 0.5f;
                    var pp = new Vector3(pc.X, pc.Y, pc.Z);
                    if (pp.X + ph.X < mn.X || pp.X - ph.X > mx.X || pp.Y + ph.Y < mn.Y || pp.Y - ph.Y > mx.Y || pp.Z + ph.Z < mn.Z || pp.Z - ph.Z > mx.Z) continue;
                    found.Add(part);
                }
                results.Add(found.ToArray());
                return true;
            }

            case "GetPartsInPart":
            {
                if (A(0) is not SInst probe || !IsBasePart(probe)) return false;
                var probeSize = probe.Data.Props.GetValueOrDefault("size") as Vec3Val ?? new Vec3Val(4, 1.2f, 2);
                var args = new List<object?> { GetCFrame(probe), probeSize, A(1) };
                if (!CallMethod(x, "GetPartBoundsInBox", args, out results)) return false;
                if (results.Count > 0 && results[0] is object?[] hits) results[0] = hits.Where(h => !ReferenceEquals(h, probe)).ToArray();
                return true;
            }

            case "DistanceFromCharacter":
            {
                if (x.ClassName != "Player" || A(0) is not Vec3Val pt) return false;
                var chr = x.Data.Props.GetValueOrDefault("Character") is uint cid ? _insts.GetValueOrDefault(cid) : null;
                var root = chr?.Children.FirstOrDefault(c => c.Name == "HumanoidRootPart") ?? chr?.Children.FirstOrDefault(c => c.Name == "Torso") ?? chr?.Children.FirstOrDefault(c => c.Name == "Head");
                if (root is null) { results.Add(0.0); return true; }
                var rc = GetCFrame(root);
                results.Add((double)Vector3.Distance(new(rc.X, rc.Y, rc.Z), new(pt.X, pt.Y, pt.Z)));
                return true;
            }

            // ParticleEmitter:Emit(particleCount = 16) / :Clear() on the server: 0.742 fires the hidden OnEmitRequested /
            // OnClearRequested events, which replicate to every client that has the emitter.
            case "Emit":
            {
                if (x.ClassName != "ParticleEmitter") return false;
                int count = A(0) is null ? 16 : (int)Num(A(0));
                foreach (var peer in _peers.Keys) WriteRemoteEvent(x, peer, "OnEmitRequested", w => Replicator.WriteTypedValue(w, PropType.Int, count));
                return true;
            }
            case "Clear":
                if (x.ClassName == "Trail") return true; // a trail's segments are drawn by each client
                if (x.ClassName != "ParticleEmitter") return false;
                foreach (var peer in _peers.Keys) WriteRemoteEvent(x, peer, "OnClearRequested", _ => { });
                return true;

            case "TakeDamage":
                if (x.ClassName != "Humanoid") return false;
                if (x.Parent is not null && x.Parent.Children.Any(c => c.ClassName == "ForceField")) return true;
                SetProp(x, "Health", GetFloat(x, "Health_XML", 100) - Num(A(0)));
                return true;

            case "GetMass":
            {
                if (!IsBasePart(x)) return false;
                var s = x.Data.Props.GetValueOrDefault("size") as Vec3Val ?? new Vec3Val(4, 1.2f, 2);
                results.Add((double)(s.X * s.Y * s.Z * 0.7f));
                return true;
            }

            case "BreakJoints":
            {
                var parts = IsBasePart(x) ? new List<SInst> { x } : Descendants(x).Where(IsBasePart).ToList();
                var ids = parts.Select(p => p.Id).ToHashSet();
                var scope = x.Parent ?? x;
                var doomed = new HashSet<SInst>(parts.SelectMany(JointsOf));
                foreach (var j in Descendants(scope.Parent ?? scope).Where(IsJoint))
                {
                    if (j.Data.Props.GetValueOrDefault("Part0") is uint p0 && ids.Contains(p0) ||
                        j.Data.Props.GetValueOrDefault("Part1") is uint p1 && ids.Contains(p1))
                        doomed.Add(j);
                }
                foreach (var j in doomed) if (!j.Destroyed) Destroy(j);
                return true;
            }

            case "MakeJoints":
                MakeJoints(IsBasePart(x) ? [x] : Descendants(x).Where(IsBasePart).ToList());
                return true;

            case "Play": case "Resume":
                if (x.ClassName != "Sound") return false;
                SetProp(x, "Playing", false);
                SetProp(x, "Playing", true);
                Fire(x, "Played", x.Data.Props.GetValueOrDefault("SoundId") as string ?? "");
                return true;
            case "Stop": case "Pause":
                if (x.ClassName != "Sound") return false;
                SetProp(x, "Playing", false);
                Fire(x, "Stopped", "");
                return true;

            case "MoveTo":
                if (x.ClassName == "Humanoid") return true;
                if (A(0) is Vec3Val target)
                {
                    var pivot = GetPivot(x);
                    TranslateModel(x, new Vector3(target.X - pivot.X, target.Y - pivot.Y, target.Z - pivot.Z));
                }
                return true;
            case "TranslateBy": case "Move":
                if (A(0) is Vec3Val by) TranslateModel(x, new Vector3(by.X, by.Y, by.Z));
                return true;
            case "PivotTo": case "SetPrimaryPartCFrame":
                if (A(0) is CFrameVal to) PivotTo(x, to);
                return true;
            case "GetPivot": case "GetModelCFrame": case "GetPrimaryPartCFrame":
                results.Add(GetPivot(x));
                return true;
            case "GetExtentsSize": case "GetModelSize": case "GetBoundingBox":
            {
                // Roblox: the box of every part's corners, in the orientation of the model's pivot (GetBoundingBox returns
                // its CFrame and size; GetExtentsSize the size, oriented by the PrimaryPart).
                var parts = IsBasePart(x) ? [x] : Descendants(x).Where(IsBasePart).ToList();
                // Oriented like the PrimaryPart (or the part itself); a model without one is aligned to the world axes.
                var pivot = IsBasePart(x) || x.Data.Props.GetValueOrDefault("PrimaryPart") is uint pp && _insts.ContainsKey(pp)
                    ? GetPivot(x) : new CFrameVal(0, 0, 0);
                Vector3 rx = new(pivot.R00, pivot.R10, pivot.R20), ry = new(pivot.R01, pivot.R11, pivot.R21), rz = new(pivot.R02, pivot.R12, pivot.R22);
                if (parts.Count == 0)
                {
                    if (method == "GetBoundingBox") { results.Add(pivot); results.Add(new Vec3Val(0, 0, 0)); }
                    else results.Add(new Vec3Val(0, 0, 0));
                    return true;
                }
                Vector3 mn = new(float.MaxValue), mx = new(float.MinValue);
                foreach (var p in parts)
                {
                    var c = GetCFrame(p);
                    var s = p.Data.Props.GetValueOrDefault("size") as Vec3Val ?? new Vec3Val(4, 1.2f, 2);
                    Vector3 ax = new(c.R00, c.R10, c.R20), ay = new(c.R01, c.R11, c.R21), az = new(c.R02, c.R12, c.R22), at = new(c.X, c.Y, c.Z);
                    for (int i = 0; i < 8; i++)
                    {
                        var corner = at + ax * (s.X * ((i & 1) == 0 ? -0.5f : 0.5f)) + ay * (s.Y * ((i & 2) == 0 ? -0.5f : 0.5f)) + az * (s.Z * ((i & 4) == 0 ? -0.5f : 0.5f));
                        var local = new Vector3(Vector3.Dot(corner, rx), Vector3.Dot(corner, ry), Vector3.Dot(corner, rz));
                        mn = Vector3.Min(mn, local); mx = Vector3.Max(mx, local);
                    }
                }
                var e = mx - mn;
                if (method == "GetBoundingBox")
                {
                    var mid = (mn + mx) * 0.5f;
                    var world = rx * mid.X + ry * mid.Y + rz * mid.Z;
                    results.Add(pivot with { X = world.X, Y = world.Y, Z = world.Z });
                }
                results.Add(new Vec3Val(e.X, e.Y, e.Z));
                return true;
            }

            case "SetNetworkOwner": case "SetNetworkOwnershipAuto": case "Lock": case "Unlock": case "ApplyAngularImpulse":
            case "SetStateEnabled": case "AddAccessory": case "RemoveAccessories": case "BuildRigFromAttachments":
            case "ApplyDescription": case "SetMinutesAfterMidnight":
                return true;
            case "GetNetworkOwner": results.Add(null); return true;
            case "CanSetNetworkOwnership": results.Add(false); results.Add("not supported"); return true;
            case "GetState":
            {
                // The humanoid's state as far as the server knows it: Dead at zero health, Seated, PlatformStanding, the last
                // ChangeState, else Running (players' own humanoids are simulated by their clients).
                int state = 8;
                if (x.ClassName == "Humanoid")
                {
                    if (GetFloat(x, "Health_XML", 100) <= 0) state = 15;
                    else if (GetBool(x, "Sit", false)) state = 13;
                    else if (GetBool(x, "PlatformStand", false)) state = 14;
                    else if (x.Extra?.GetValueOrDefault("State") is int s) state = s;
                }
                results.Add(new EnumVal(state, "HumanoidStateType"));
                return true;
            }
            case "ChangeState":
                if (x.ClassName == "Humanoid") (x.Extra ??= new())["State"] = (int)Num(A(0));
                return true;
            case "IsGrounded": results.Add(!x.HasBody); return true;
            case "GetRootPart": results.Add(x); return true;
            case "GetConnectedParts": results.Add(new object?[] { x }); return true;
            case "GetJoints": results.Add(Array.Empty<object?>()); return true;
            case "GetAccessories": results.Add(x.Parent is null ? Array.Empty<object?>() : x.Parent.Children.Where(c => c.ClassName == "Accessory").Cast<object?>().ToArray()); return true;
            case "GetTouchingParts":
                results.Add((x.Touching ?? new()).Select(id => (object?)_insts.GetValueOrDefault(id)).Where(o => o is not null).ToArray());
                return true;
            case "GetVelocityAtPosition":
                GetProp(x, "Velocity", out var vv);
                results.Add(vv);
                return true;
            case "ApplyImpulse":
                if (A(0) is Vec3Val imp && IsBasePart(x))
                {
                    GetProp(x, "Velocity", out var cur);
                    var s = x.Data.Props.GetValueOrDefault("size") as Vec3Val ?? new Vec3Val(4, 1.2f, 2);
                    float mass = MathF.Max(0.01f, s.X * s.Y * s.Z * 0.7f);
                    var c = cur as Vec3Val ?? new Vec3Val(0, 0, 0);
                    SetProp(x, "Velocity", new Vec3Val(c.X + imp.X / mass, c.Y + imp.Y / mass, c.Z + imp.Z / mass));
                }
                return true;

            case "EquipTool":
                if (A(0) is SInst tool && x.ClassName == "Humanoid" && x.Parent is not null)
                {
                    SetParent(tool, x.Parent);
                    Fire(tool, "Equipped", null);
                }
                return true;
            case "UnequipTools":
                if (x.ClassName == "Humanoid" && x.Parent is not null)
                {
                    var player = _insts.Values.FirstOrDefault(p => p.ClassName == "Player" && p.Data.Props.GetValueOrDefault("Character") is uint c && c == x.Parent.Id);
                    var backpack = player?.Children.FirstOrDefault(c => c.ClassName == "Backpack");
                    foreach (var t in x.Parent.Children.Where(c => c.ClassName == "Tool").ToList())
                    {
                        if (backpack is not null) { SetParent(t, backpack); Fire(t, "Unequipped"); }
                    }
                }
                return true;

            case "LoadCharacter":
                foreach (var pj in _peers.Values)
                    if (pj.PlayerId == x.Id) pj.Rep.ScheduleRespawn();
                return true;
            case "Kick":
                Log.Info($"ScriptRuntime: Kick({A(0)}) on {x.Name} ignored");
                return true;

            case "FindPartOnRay": case "FindPartOnRayWithIgnoreList": case "FindPartOnRayWithWhitelist": case "Raycast":
            {
                Vec3Val? origin = null, dir = null;
                if (A(0) is Dictionary<object, object?> ray)
                {
                    origin = ray.GetValueOrDefault("Origin") as Vec3Val;
                    dir = ray.GetValueOrDefault("Direction") as Vec3Val;
                }
                else if (method == "Raycast") { origin = A(0) as Vec3Val; dir = A(1) as Vec3Val; }
                if (origin is null || dir is null) { results.Add(null); return true; }
                // What the ray may hit: FindPartOnRay(ray, ignoreDescendantsInstance), ...WithIgnoreList(ray, {..}),
                // ...WithWhitelist(ray, {..}), Raycast(origin, direction, RaycastParams).
                List<SInst> roots = new();
                bool only = false;
                if (method == "FindPartOnRay") { if (A(1) is SInst ignore) roots.Add(ignore); }
                else if (method == "Raycast")
                {
                    var options = A(2) as Dictionary<object, object?>;
                    roots = (options?.GetValueOrDefault("FilterDescendantsInstances") as Dictionary<object, object?>)?.Values.OfType<SInst>().ToList() ?? new();
                    only = IsIncludeFilter(options?.GetValueOrDefault("FilterType"));
                }
                else
                {
                    roots = (A(1) as Dictionary<object, object?>)?.Values.OfType<SInst>().ToList() ?? new();
                    only = method == "FindPartOnRayWithWhitelist";
                }
                bool Listed(SInst x) { for (var p = x; p is not null; p = p.Parent) if (roots.Contains(p)) return true; return false; }
                var hit = Raycast(origin, dir, out var hitPos, out var normal, x => only ? Listed(x) : !Listed(x));
                var material = new EnumVal((hit?.Data.Props.GetValueOrDefault("Material") as EnumVal)?.Value ?? (hit is null ? 1792 : 256), "Material");
                // Terrain is hit too, unless filtered out (it is an instance like any other in the filter list).
                var terrain = _insts.Values.FirstOrDefault(i => !i.Destroyed && i.Data.ClassName == "Terrain" && InWorkspace(i));
                if (terrain is not null && (only ? Listed(terrain) : !Listed(terrain)))
                {
                    bool ignoreWater = method == "Raycast" && (A(2) as Dictionary<object, object?>)?.GetValueOrDefault("IgnoreWater") is true
                        || method == "FindPartOnRayWithIgnoreList" && A(3) is true;
                    var o3 = new Vector3(origin.X, origin.Y, origin.Z);
                    var reach = hit is null ? new Vector3(dir.X, dir.Y, dir.Z) : new Vector3(hitPos.X, hitPos.Y, hitPos.Z) - o3;
                    var th = TerrainRaycast(o3, reach, ignoreWater);
                    if (th is { } t)
                    {
                        hit = terrain;
                        hitPos = new Vec3Val(t.Pos.X, t.Pos.Y, t.Pos.Z);
                        normal = new Vec3Val(t.Normal.X, t.Normal.Y, t.Normal.Z);
                        material = new EnumVal(VoxelMaterialEnum(t.Material), "Material");
                    }
                }
                if (method == "Raycast")
                {
                    if (hit is null) { results.Add(null); return true; }
                    results.Add(new Dictionary<object, object?> { ["Instance"] = hit, ["Position"] = hitPos, ["Normal"] = normal, ["Material"] = material, ["Distance"] = (double)Vector3.Distance(new(origin.X, origin.Y, origin.Z), new(hitPos.X, hitPos.Y, hitPos.Z)) });
                }
                else
                {
                    results.Add(hit);
                    results.Add(hitPos);
                    results.Add(normal);
                    results.Add(material);
                }
                return true;
            }
        }
        return false;
    }

    // Enum.RaycastFilterType.Include (1; the old Whitelist), as an enum item or a number.
    static bool IsIncludeFilter(object? v) => v switch { EnumVal e => e.Value == 1, double d => d == 1, _ => false };

    // Exact ray test against every part in Workspace (each as its oriented box), like the engine's: the nearest surface
    // the ray enters within its length. Parts the ray starts inside are not hit. Misses report the ray's end point.
    SInst? Raycast(Vec3Val origin, Vec3Val dir, out Vec3Val hitPos, out Vec3Val normal, Func<SInst, bool>? accept = null)
    {
        var o = new Vector3(origin.X, origin.Y, origin.Z);
        var d = new Vector3(dir.X, dir.Y, dir.Z);
        float len = MathF.Min(d.Length(), 15000f);
        hitPos = new Vec3Val(o.X + d.X, o.Y + d.Y, o.Z + d.Z);
        normal = new Vec3Val(0, 0, 0);
        if (len < 1e-4f) return null;
        var u = d / d.Length();
        float best = len;
        SInst? found = null;
        Vector3 bestNormal = default;
        foreach (var x in _insts.Values)
        {
            if (x.Destroyed || !IsBasePart(x) || x.ClassName == "Terrain" || !InWorkspace(x)) continue;
            if (x.Data.Props.GetValueOrDefault("CanQuery") is false) continue;
            if (accept is not null && !accept(x)) continue;
            var c = GetCFrame(x);
            var half = (x.Data.Props.GetValueOrDefault("size") as Vec3Val ?? new Vec3Val(4, 1.2f, 2)) is var sz ? new Vector3(sz.X, sz.Y, sz.Z) * 0.5f : default;
            Vector3 ax = new(c.R00, c.R10, c.R20), ay = new(c.R01, c.R11, c.R21), az = new(c.R02, c.R12, c.R22);
            var p = o - new Vector3(c.X, c.Y, c.Z);
            Vector3 lo = new(Vector3.Dot(p, ax), Vector3.Dot(p, ay), Vector3.Dot(p, az));
            Vector3 ld = new(Vector3.Dot(u, ax), Vector3.Dot(u, ay), Vector3.Dot(u, az));
            float tEnter = float.NegativeInfinity, tExit = float.PositiveInfinity;
            int axis = -1; float side = 0;
            bool miss = false;
            for (int k = 0; k < 3 && !miss; k++)
            {
                float oc = k == 0 ? lo.X : k == 1 ? lo.Y : lo.Z, dc = k == 0 ? ld.X : k == 1 ? ld.Y : ld.Z, h = k == 0 ? half.X : k == 1 ? half.Y : half.Z;
                if (MathF.Abs(dc) < 1e-8f) { if (oc < -h || oc > h) miss = true; continue; }
                float t1 = (-h - oc) / dc, t2 = (h - oc) / dc, s1 = -1;
                if (t1 > t2) { (t1, t2) = (t2, t1); s1 = 1; }
                if (t1 > tEnter) { tEnter = t1; axis = k; side = s1; }
                if (t2 < tExit) tExit = t2;
                if (tEnter > tExit) miss = true;
            }
            if (miss || tEnter < 0 || tEnter >= best || axis < 0) continue;
            best = tEnter; found = x;
            bestNormal = (axis == 0 ? ax : axis == 1 ? ay : az) * side;
        }
        if (found is null) return null;
        var at = o + u * best;
        hitPos = new Vec3Val(at.X, at.Y, at.Z);
        normal = new Vec3Val(bestNormal.X, bestNormal.Y, bestNormal.Z);
        return found;
    }

    CFrameVal GetPivot(SInst x)
    {
        if (IsBasePart(x)) return GetCFrame(x);
        if (x.Data.Props.GetValueOrDefault("PrimaryPart") is uint pp && _insts.TryGetValue(pp, out var prim)) return GetCFrame(prim);
        var first = Descendants(x).FirstOrDefault(IsBasePart);
        return first is null ? new CFrameVal(0, 0, 0) : GetCFrame(first);
    }

    void TranslateModel(SInst x, Vector3 by)
    {
        
        var moved = (IsBasePart(x) ? [x] : Descendants(x).Where(IsBasePart).ToList()).Select(p => (Part: p, At: GetCFrame(p))).ToList();
        foreach (var (p, c) in moved) SetPose(p, Cf.WithPos(c, c.X + by.X, c.Y + by.Y, c.Z + by.Z));
    }

    void PivotTo(SInst x, CFrameVal to)
    {
        var from = GetPivot(x);
        var delta = Cf.Mul(to, Cf.Inv(from));
        var pivot = IsBasePart(x) ? x
            : x.Data.Props.GetValueOrDefault("PrimaryPart") is uint pp && _insts.TryGetValue(pp, out var prim) ? prim
            : Descendants(x).FirstOrDefault(IsBasePart);
        var moved = (IsBasePart(x) ? [x] : Descendants(x).Where(IsBasePart).ToList()).Select(p => (Part: p, At: GetCFrame(p))).ToList();
        
        foreach (var (p, c) in moved) SetPose(p, p == pivot ? to : Cf.Mul(delta, c));
    }

                                                                                                                   
                                                                                                    
    // Model:MakeJoints / BasePart:MakeJoints, as 0.742 does them (JointsService, traced from Studio's binary):
    // every part in the list is tried against each part whose bounding box is within 0.05 studs of it, except pairs
    // already jointed. For each face of the part in NormalId order (Right, Top, Back, Left, Bottom, Front), the other
    // part's face pointing most nearly back at it is paired with it, and the first face pair that joins makes the joint:
    //   a Weld surface on either face -> Weld; Studs/Inlet/Universal pairs (Studs-Inlet, Studs-Universal,
    //   Inlet-Universal, Universal-Universal) -> Snap; otherwise a Glue surface on either face -> Glue.
    // Faces join only when touching: every axis of one part is parallel to an axis of the other (|a x b| < 0.01), the
    // face rectangles overlap by more than 0.1 studs along both edges of the first face, and every corner of each
    // face is within 0.01 studs of the other face's plane. Part0 is the part being joined, Part1 the other, the joint
    // is parented to Part0, C0 is Part0's face frame and C1 = Part1^-1 * Part0 * C0.
    // Not done: Hinge/Motor/SteppingMotor surfaces (Roblox makes Rotate/RotateP/RotateV joints there).
    long _jointBuildTicks, _jointParentTicks;

    void MakeJoints(List<SInst> parts)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        _jointBuildTicks = _jointParentTicks = 0;
        var world = new List<SInst>();
        if (Service("Workspace") is { } ws)
            foreach (var p in Descendants(ws)) if (IsBasePart(p) && !p.Destroyed && p.CharHrp == 0) world.Add(p);
        if (world.Count == 0) return;

        // Bounding boxes on a coarse grid, so each part only meets its neighbours.
        const float Cell = 16f;
        var boxes = new Dictionary<SInst, (Vector3 Min, Vector3 Max)>(world.Count);
        // Joints don't move parts, so each part's CFrame is read once (GetCFrame follows joints, and pairs share parts).
        var frames = new Dictionary<SInst, CFrameVal>(world.Count);
        var grid = new Dictionary<(int, int, int), List<SInst>>();
        foreach (var p in world)
        {
            var cf = frames[p] = GetCFrame(p);
            var b = WorldBox(p, cf);
            boxes[p] = b;
            for (int gx = (int)MathF.Floor(b.Min.X / Cell); gx <= (int)MathF.Floor(b.Max.X / Cell); gx++)
            for (int gy = (int)MathF.Floor(b.Min.Y / Cell); gy <= (int)MathF.Floor(b.Max.Y / Cell); gy++)
            for (int gz = (int)MathF.Floor(b.Min.Z / Cell); gz <= (int)MathF.Floor(b.Max.Z / Cell); gz++)
            {
                if (!grid.TryGetValue((gx, gy, gz), out var cell)) grid[(gx, gy, gz)] = cell = new();
                cell.Add(p);
            }
        }

        long boxMs = clock.ElapsedMilliseconds;
        var made = new List<SInst>();
        var seen = new HashSet<SInst>();
        foreach (var a in parts)
        {
            if (a.Destroyed || !InWorkspace(a) || a.CharHrp != 0 || !boxes.TryGetValue(a, out var ab)) continue;
            seen.Clear();
            var min = ab.Min - new Vector3(0.05f); var max = ab.Max + new Vector3(0.05f);
            for (int gx = (int)MathF.Floor(min.X / Cell); gx <= (int)MathF.Floor(max.X / Cell); gx++)
            for (int gy = (int)MathF.Floor(min.Y / Cell); gy <= (int)MathF.Floor(max.Y / Cell); gy++)
            for (int gz = (int)MathF.Floor(min.Z / Cell); gz <= (int)MathF.Floor(max.Z / Cell); gz++)
            {
                if (!grid.TryGetValue((gx, gy, gz), out var cell)) continue;
                foreach (var b in cell)
                {
                    if (b == a || !seen.Add(b)) continue;
                    var bb = boxes[b];
                    if (bb.Max.X < min.X || bb.Min.X > max.X || bb.Max.Y < min.Y || bb.Min.Y > max.Y || bb.Max.Z < min.Z || bb.Min.Z > max.Z) continue;
                    if (Jointed(a, b)) continue;
                    long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    if (BuildJoint(a, b, frames[a], frames[b]) is { } joint) made.Add(joint);
                    _jointBuildTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
                }
            }
        }
        long pairMs = clock.ElapsedMilliseconds;
        GroundJointedBodies(made);
        double f = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        if (made.Count > 0) Log.Info($"ScriptRuntime: MakeJoints on {parts.Count} parts made {made.Count} joints " +
            $"({made.Count(j => j.ClassName == "Snap")} Snap, {made.Count(j => j.ClassName == "Weld")} Weld, {made.Count(j => j.ClassName == "Glue")} Glue) " +
            $"in {clock.ElapsedMilliseconds} ms (boxes {boxMs}, pairs {pairMs - boxMs}: build {_jointBuildTicks * f:0} of which parenting {_jointParentTicks * f:0}, grounding {clock.ElapsedMilliseconds - pairMs})");
    }

    // Joints by part (Part0 and Part1), built from every joint the runtime knows and kept up as MakeJoints adds joints.
    // New joints and joints whose Part0/Part1 changed since the last lookup (NewInstance, SetProp) are added then; entries
    // are checked against the joint's current parts, so a stale one is skipped rather than trusted.
    Dictionary<uint, List<SInst>>? _jointsByPart;
    readonly HashSet<SInst> _jointsChanged = new();

    Dictionary<uint, List<SInst>> JointIndex()
    {
        if (_jointsByPart is null)
        {
            _jointsByPart = new();
            _jointsChanged.Clear();
            foreach (var j in _insts.Values) if (IsJoint(j) && !j.Destroyed) IndexJoint(j);
        }
        else if (_jointsChanged.Count > 0)
        {
            foreach (var j in _jointsChanged) if (!j.Destroyed) IndexJoint(j);
            _jointsChanged.Clear();
        }
        return _jointsByPart;
    }

    void IndexJoint(SInst j)
    {
        var index = _jointsByPart!;
        foreach (var key in new[] { "Part0", "Part1" })
            if (j.Data.Props.GetValueOrDefault(key) is uint id && id != 0)
            {
                if (!index.TryGetValue(id, out var list)) index[id] = list = new();
                if (!list.Contains(j)) list.Add(j);
            }
    }

    IEnumerable<SInst> JointsOf(SInst part)
    {
        if (!JointIndex().TryGetValue(part.Id, out var list)) return [];
        list.RemoveAll(j => j.Destroyed);
        return list.Where(j => j.Data.Props.GetValueOrDefault("Part0") is uint p0 && p0 == part.Id
                            || j.Data.Props.GetValueOrDefault("Part1") is uint p1 && p1 == part.Id).ToList();
    }

    bool Jointed(SInst a, SInst b) => JointsOf(a).Any(j =>
        j.Data.Props.GetValueOrDefault("Part0") is uint p0 && j.Data.Props.GetValueOrDefault("Part1") is uint p1
        && (p0 == a.Id && p1 == b.Id || p0 == b.Id && p1 == a.Id));

    (Vector3 Min, Vector3 Max) WorldBox(SInst p, CFrameVal cf)
    {
        var h = PartHalf(p);
        var ext = new Vector3(
            MathF.Abs(cf.R00) * h.X + MathF.Abs(cf.R01) * h.Y + MathF.Abs(cf.R02) * h.Z,
            MathF.Abs(cf.R10) * h.X + MathF.Abs(cf.R11) * h.Y + MathF.Abs(cf.R12) * h.Z,
            MathF.Abs(cf.R20) * h.X + MathF.Abs(cf.R21) * h.Y + MathF.Abs(cf.R22) * h.Z);
        var c = new Vector3(cf.X, cf.Y, cf.Z);
        return (c - ext, c + ext);
    }

    Vector3 PartHalf(SInst p)
    {
        var s = p.Data.Props.GetValueOrDefault("size") as Vec3Val ?? new Vec3Val(4, 1.2f, 2);
        return new Vector3(MathF.Abs(s.X), MathF.Abs(s.Y), MathF.Abs(s.Z)) * 0.5f;
    }

    static Vector3 Axis(CFrameVal cf, int k) => k switch
    {
        0 => new Vector3(cf.R00, cf.R10, cf.R20),
        1 => new Vector3(cf.R01, cf.R11, cf.R21),
        _ => new Vector3(cf.R02, cf.R12, cf.R22),
    };

    static readonly string[] SurfaceProps = ["RightSurface", "TopSurface", "BackSurface", "LeftSurface", "BottomSurface", "FrontSurface"];

    // Which faces a shape has as flat joinable faces (the binary asks the part's geometry; blocks have all six).
    bool HasFace(SInst p, int face)
    {
        if (p.ClassName == "WedgePart") return face is 0 or 2 or 3 or 4;               // the slope replaces Top and Front
        if (p.ClassName is "CornerWedgePart") return face == 4;
        if (p.ClassName is "Part" or "SpawnLocation" or "Seat" or "VehicleSeat")
        {
            int shape = GetInt(p, "shape", 1);
            if (shape == 0) return false;                                                 // ball
            if (shape == 2) return face is 0 or 3;                                        // cylinder: its flat ends
        }
        return true;
    }

    SInst? BuildJoint(SInst a, SInst b, CFrameVal acf, CFrameVal bcf)
    {
        if (!Aligned(acf, bcf)) return null;
        var ah = PartHalf(a); var bh = PartHalf(b);
        for (int face = 0; face < 6; face++)
        {
            if (!HasFace(a, face)) continue;
            var normal = Axis(acf, face % 3) * (face < 3 ? 1f : -1f);
            int other = FacePointing(bcf, -normal);
            if (!HasFace(b, other)) continue;
            int sa = GetInt(a, SurfaceProps[face], 0), sb = GetInt(b, SurfaceProps[other], 0);
            bool weld = sa == 2 || sb == 2;
            bool snap = (sa == 3 && (sb == 4 || sb == 5)) || (sa == 4 && (sb == 3 || sb == 5)) || (sa == 5 && (sb == 3 || sb == 4 || sb == 5));
            bool glue = sa == 1 || sb == 1;
            if (!weld && !snap && !glue) continue;
            if (!FacesTouch(acf, ah, face, bcf, bh, other)) continue;
            string cls = weld ? "Weld" : snap ? "Snap" : "Glue";
            var c0 = FaceFrame(face, ah);
            var c1 = Cf.Mul(Cf.Inv(bcf), Cf.Mul(acf, c0));
            var joint = NewInstance(cls);
            var P = joint.Data.Props;
            P["Name"] = cls;
            P["Part0"] = a.Id;
            P["Part1"] = b.Id;
            P["C0"] = c0;
            P["C1"] = c1;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            SetParent(joint, a);
            _jointParentTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            IndexJoint(joint);
            return joint;
        }
        return null;
    }

    static bool Aligned(CFrameVal a, CFrameVal b)
    {
        for (int i = 0; i < 3; i++)
        {
            var ai = Axis(a, i);
            bool any = false;
            for (int j = 0; j < 3 && !any; j++) any = Vector3.Cross(ai, Axis(b, j)).Length() < 0.01f;
            if (!any) return false;
        }
        return true;
    }

    // The face of a part whose outward normal is closest to dir (world space).
    static int FacePointing(CFrameVal cf, Vector3 dir)
    {
        float x = Vector3.Dot(dir, Axis(cf, 0)), y = Vector3.Dot(dir, Axis(cf, 1)), z = Vector3.Dot(dir, Axis(cf, 2));
        float ax = MathF.Abs(x), ay = MathF.Abs(y), az = MathF.Abs(z);
        if (ax > ay && ax > az) return x > 0 ? 0 : 3;
        if (ay >= ax && ay > az) return y > 0 ? 1 : 4;
        return z > 0 ? 2 : 5;
    }

    static Vector3[] FaceCorners(CFrameVal cf, Vector3 half, int face)
    {
        int k = face % 3;
        float sign = face < 3 ? 1f : -1f;
        float[] h = [half.X, half.Y, half.Z];
        var center = new Vector3(cf.X, cf.Y, cf.Z) + Axis(cf, k) * (sign * h[k]);
        int u = (k + 1) % 3, v = (k + 2) % 3;
        var du = Axis(cf, u) * h[u]; var dv = Axis(cf, v) * h[v];
        return [center - du - dv, center + du - dv, center + du + dv, center - du + dv];
    }

    static bool FacesTouch(CFrameVal acf, Vector3 ah, int fa, CFrameVal bcf, Vector3 bh, int fb)
    {
        var qa = FaceCorners(acf, ah, fa); var qb = FaceCorners(bcf, bh, fb);
        // Overlap by more than 0.1 along both edges of face A.
        foreach (var edge in new[] { qa[1] - qa[0], qa[3] - qa[0] })
        {
            if (edge.LengthSquared() < 1e-12f) return false;
            var u = Vector3.Normalize(edge);
            float aMin = float.MaxValue, aMax = float.MinValue, bMin = float.MaxValue, bMax = float.MinValue;
            foreach (var c in qa) { float d = Vector3.Dot(c - qa[0], u); aMin = MathF.Min(aMin, d); aMax = MathF.Max(aMax, d); }
            foreach (var c in qb) { float d = Vector3.Dot(c - qa[0], u); bMin = MathF.Min(bMin, d); bMax = MathF.Max(bMax, d); }
            if (bMax - 0.1f < aMin || aMax < bMin + 0.1f) return false;
        }
        // Every corner of each face within 0.01 of the other face's plane.
        return WithinPlane(qa, qb) && WithinPlane(qb, qa);
    }

    static bool WithinPlane(Vector3[] plane, Vector3[] points)
    {
        var n = Vector3.Cross(plane[1] - plane[0], plane[3] - plane[0]);
        if (n.LengthSquared() < 1e-12f) return false;
        n = Vector3.Normalize(n);
        foreach (var p in points) if (MathF.Abs(Vector3.Dot(p - plane[0], n)) > 0.01f) return false;
        return true;
    }

    // C0: the joint's frame on Part0's face (its centre, pointing out of the face).
    static CFrameVal FaceFrame(int face, Vector3 half)
    {
        int k = face % 3;
        float sign = face < 3 ? 1f : -1f;
        float[] h = [half.X, half.Y, half.Z];
        var p = new float[3]; p[k] = sign * h[k];
        return new CFrameVal(p[0], p[1], p[2]);
    }

    // A part the server simulates (it had a body when it came into the Workspace) that is now jointed to an anchored
    // part through joints is held in place, as its assembly is anchored.
    void GroundJointedBodies(List<SInst> made)
    {
        if (_physics is null || made.Count == 0) return;
        var touched = new HashSet<SInst>();
        foreach (var j in made)
            foreach (var key in new[] { "Part0", "Part1" })
                if (j.Data.Props.GetValueOrDefault(key) is uint id && _insts.TryGetValue(id, out var p) && p.HasBody) touched.Add(p);
        foreach (var start in touched)
        {
            if (!start.HasBody) continue;
            var seen = new HashSet<SInst> { start };
            var queue = new Queue<SInst>(); queue.Enqueue(start);
            bool anchored = false;
            while (queue.Count > 0 && !anchored && seen.Count < 20000)
            {
                var p = queue.Dequeue();
                if (GetBool(p, "Anchored", false)) { anchored = true; break; }
                foreach (var j in JointsOf(p))
                    foreach (var key in new[] { "Part0", "Part1" })
                        if (j.Data.Props.GetValueOrDefault(key) is uint id && _insts.TryGetValue(id, out var q) && seen.Add(q)) queue.Enqueue(q);
            }
            if (!anchored) continue;
            foreach (var p in seen)
            {
                if (!p.HasBody) continue;
                p.Data.Props["CFrame"] = GetCFrame(p);
                _physics.RemoveBody(p.Id);
                p.HasBody = false;
            }
        }
    }


                                                                                                                              
    void Explode(SInst e)
    {
        var pos = e.Data.Props.GetValueOrDefault("Position") as Vec3Val ?? new Vec3Val(0, 0, 0);
        float radius = GetFloat(e, "BlastRadius", 4);
        float pressure = GetFloat(e, "BlastPressure", 500000);
        float jointPct = GetFloat(e, "DestroyJointRadiusPercent", 1);
        var center = new Vector3(pos.X, pos.Y, pos.Z);
        var hits = new List<uint>();
        _physics?.QueryOverlaps(center, new Vector3(radius), Quaternion.Identity, 0, hits);

                                                               
        foreach (var hrp in _insts.Values.Where(i => i.Name == "HumanoidRootPart" && i.Parent is not null).ToList())
        {
            var hc = GetCFrame(hrp);
            float dist = Vector3.Distance(center, new Vector3(hc.X, hc.Y, hc.Z));
            if (dist > radius + 2) continue;
            var model = hrp.Parent!;
            foreach (var limb in model.Children.Where(IsBasePart).ToList()) Fire(e, "Hit", limb, (double)dist);
            if (dist <= radius * jointPct && model.Children.FirstOrDefault(c => c.ClassName == "Humanoid") is { } hum
                && !model.Children.Any(c => c.ClassName == "ForceField"))
                SetProp(hum, "Health", 0.0);
        }
        foreach (uint id in hits)
        {
            if (!_insts.TryGetValue(id, out var part) || part.CharHrp != 0 || part.Name == "HumanoidRootPart") continue;
            var pc = GetCFrame(part);
            var pp = new Vector3(pc.X, pc.Y, pc.Z);
            float dist = Vector3.Distance(center, pp);
            Fire(e, "Hit", part, (double)dist);
            if (part.HasBody && pressure > 0)
            {
                var dir = dist < 0.01f ? Vector3.UnitY : Vector3.Normalize(pp - center);
                GetProp(part, "Velocity", out var cur);
                var c = cur as Vec3Val ?? new Vec3Val(0, 0, 0);
                var push = dir * MathF.Min(200f, pressure / 5000f);
                SetProp(part, "Velocity", new Vec3Val(c.X + push.X, c.Y + push.Y, c.Z + push.Z));
            }
        }

        if (GetBool(e, "Visible", true))
        {
            var flash = NewInstance("Part");
            var P = flash.Data.Props;
            P["Name"] = "Explosion";
            P["Anchored"] = true;
            P["CanCollide"] = false;
            P["CanTouch"] = false;
            P["shape"] = 0;
            P["Material"] = 288;
            P["Transparency"] = 0.35f;
            P["Color3uint8"] = new Color3u8Val(255, 140, 30);
            P["TopSurface"] = 0;
            P["BottomSurface"] = 0;
            float d = MathF.Max(1f, radius * 2);
            P["size"] = new Vec3Val(d, d, d);
            P["CFrame"] = new CFrameVal(pos.X, pos.Y, pos.Z);
            if (Service("Workspace") is { } ws) SetParent(flash, ws);
            _timers.Add((_clock.Elapsed.TotalSeconds + 0.35, () => { if (!flash.Destroyed) Destroy(flash); }));
        }
        _timers.Add((_clock.Elapsed.TotalSeconds + 0.1, () => { if (!e.Destroyed) Destroy(e); }));
    }

    readonly List<(double At, Action Run)> _timers = new();

    void RunTimers()
    {
        if (_timers.Count == 0) return;
        double now = _clock.Elapsed.TotalSeconds;
        var due = _timers.Where(t => t.At <= now).ToList();
        _timers.RemoveAll(t => t.At <= now);
        foreach (var t in due)
        {
            try { t.Run(); } catch (Exception ex) { Log.Warn($"ScriptRuntime: timer error: {ex.Message}"); }
        }
    }
}
