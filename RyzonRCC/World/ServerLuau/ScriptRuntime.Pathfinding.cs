using System.Numerics;

namespace RyzonRCC.World.ServerLuau;

// PathfindingService:CreatePath():ComputeAsync, done like Roblox's navmesh query: the agent walks on top of collidable
// parts, steps up to a ledge it can climb (or jumps when AgentCanJump), drops down, and keeps AgentRadius and AgentHeight
// clear of walls. Characters (models with a Humanoid) and parts with CanCollide off are not obstacles, as on Roblox.
// The search is A* over a ground grid; the result is string-pulled and spaced like Roblox's waypoints.
public sealed partial class ScriptRuntime
{
    sealed class Obstacle
    {
        public Vector3 C, Ax, Ay, Az, Half, Min, Max;
    }

    sealed class ObstacleSet
    {
        public const float Bucket = 16f;
        public readonly Dictionary<(int, int), List<Obstacle>> Buckets = new();
        public readonly List<Obstacle> Big = new();

        public void Add(Obstacle o)
        {
            int x0 = (int)MathF.Floor(o.Min.X / Bucket), x1 = (int)MathF.Floor(o.Max.X / Bucket);
            int z0 = (int)MathF.Floor(o.Min.Z / Bucket), z1 = (int)MathF.Floor(o.Max.Z / Bucket);
            if ((long)(x1 - x0 + 1) * (z1 - z0 + 1) > 256) { Big.Add(o); return; }
            for (int x = x0; x <= x1; x++)
                for (int z = z0; z <= z1; z++)
                {
                    if (!Buckets.TryGetValue((x, z), out var list)) Buckets[(x, z)] = list = new();
                    list.Add(o);
                }
        }

        // Nearest entry distance along the ray (origin o, unit u, length len), or -1.
        public float Cast(Vector3 o, Vector3 u, float len, out Vector3 normal)
        {
            Vector3 hitNormal = default;
            var end = o + u * len;
            int x0 = (int)MathF.Floor(MathF.Min(o.X, end.X) / Bucket), x1 = (int)MathF.Floor(MathF.Max(o.X, end.X) / Bucket);
            int z0 = (int)MathF.Floor(MathF.Min(o.Z, end.Z) / Bucket), z1 = (int)MathF.Floor(MathF.Max(o.Z, end.Z) / Bucket);
            float best = len; bool hit = false;
            HashSet<Obstacle>? seen = (x1 - x0) + (z1 - z0) > 0 ? new() : null;
            void Test(Obstacle b)
            {
                if (seen is not null && !seen.Add(b)) return;
                var p = o - b.C;
                Vector3 lo = new(Vector3.Dot(p, b.Ax), Vector3.Dot(p, b.Ay), Vector3.Dot(p, b.Az));
                Vector3 ld = new(Vector3.Dot(u, b.Ax), Vector3.Dot(u, b.Ay), Vector3.Dot(u, b.Az));
                float tEnter = float.NegativeInfinity, tExit = float.PositiveInfinity; int axis = -1; float side = 0;
                for (int k = 0; k < 3; k++)
                {
                    float oc = k == 0 ? lo.X : k == 1 ? lo.Y : lo.Z, dc = k == 0 ? ld.X : k == 1 ? ld.Y : ld.Z, h = k == 0 ? b.Half.X : k == 1 ? b.Half.Y : b.Half.Z;
                    if (MathF.Abs(dc) < 1e-8f) { if (oc < -h || oc > h) return; continue; }
                    float t1 = (-h - oc) / dc, t2 = (h - oc) / dc, s = -1;
                    if (t1 > t2) { (t1, t2) = (t2, t1); s = 1; }
                    if (t1 > tEnter) { tEnter = t1; axis = k; side = s; }
                    if (t2 < tExit) tExit = t2;
                    if (tEnter > tExit) return;
                }
                if (tEnter < 0 || tEnter >= best || axis < 0) return;
                best = tEnter; hit = true;
                hitNormal = (axis == 0 ? b.Ax : axis == 1 ? b.Ay : b.Az) * side;
            }
            foreach (var b in Big) Test(b);
            for (int x = x0; x <= x1; x++)
                for (int z = z0; z <= z1; z++)
                    if (Buckets.TryGetValue((x, z), out var list)) foreach (var b in list) Test(b);
            normal = hitNormal;
            return hit ? best : -1;
        }
    }

    bool IsCharacterPart(SInst x)
    {
        for (var p = x.Parent; p is not null && p != _game; p = p.Parent)
            if (p.ClassName == "Model" && p.Children.Any(c => !c.Destroyed && c.ClassName == "Humanoid")) return true;
        return false;
    }

    ObstacleSet ObstaclesIn(Vector3 min, Vector3 max)
    {
        var set = new ObstacleSet();
        foreach (var x in _insts.Values)
        {
            if (x.Destroyed || !IsBasePart(x) || x.ClassName == "Terrain") continue;
            var p = x.Data.Props;
            if (p.GetValueOrDefault("CanCollide") is false) continue;
            if (!InWorkspace(x) || IsCharacterPart(x)) continue;
            var c = GetCFrame(x);
            var sz = p.GetValueOrDefault("size") as Vec3Val ?? new Vec3Val(4, 1.2f, 2);
            var o = new Obstacle
            {
                C = new(c.X, c.Y, c.Z), Ax = new(c.R00, c.R10, c.R20), Ay = new(c.R01, c.R11, c.R21), Az = new(c.R02, c.R12, c.R22),
                Half = new Vector3(sz.X, sz.Y, sz.Z) * 0.5f,
            };
            var ext = new Vector3(
                MathF.Abs(o.Ax.X) * o.Half.X + MathF.Abs(o.Ay.X) * o.Half.Y + MathF.Abs(o.Az.X) * o.Half.Z,
                MathF.Abs(o.Ax.Y) * o.Half.X + MathF.Abs(o.Ay.Y) * o.Half.Y + MathF.Abs(o.Az.Y) * o.Half.Z,
                MathF.Abs(o.Ax.Z) * o.Half.X + MathF.Abs(o.Ay.Z) * o.Half.Y + MathF.Abs(o.Az.Z) * o.Half.Z);
            o.Min = o.C - ext; o.Max = o.C + ext;
            if (o.Max.X < min.X || o.Min.X > max.X || o.Max.Y < min.Y || o.Min.Y > max.Y || o.Max.Z < min.Z || o.Min.Z > max.Z) continue;
            set.Add(o);
        }
        return set;
    }

    // Returns the waypoints (position, jump?) from 'from' to 'to', or null when there is no path.
    List<(Vector3 Pos, bool Jump)>? FindPath(Vector3 from, Vector3 to, float radius, float height, bool canJump, float spacing)
    {
        radius = Math.Clamp(radius, 0.5f, 10f); height = Math.Clamp(height, 1f, 30f); spacing = Math.Clamp(spacing, 1f, 50f);
        float stepUp = 2.25f, jumpUp = canJump ? 7.2f : stepUp, drop = 40f;
        float dist = Vector3.Distance(new(from.X, 0, from.Z), new(to.X, 0, to.Z));
        float margin = Math.Clamp(dist * 0.5f + 24f, 24f, 256f);
        var min = Vector3.Min(from, to) - new Vector3(margin, drop + height, margin);
        var max = Vector3.Max(from, to) + new Vector3(margin, height + jumpUp + 8, margin);
        var obs = ObstaclesIn(min, max);
        float cell = Math.Clamp(radius, 1.5f, 3f);

        // The walkable surface under (x, z) at or below 'top' (up to 'drop' below it).
        float? Ground(float x, float y, float z, float up)
        {
            var o = new Vector3(x, y + up, z);
            float d = obs.Cast(o, new Vector3(0, -1, 0), up + drop, out var n);
            if (d < 0 || n.Y < 0.35f) return null;
            return o.Y - d;
        }
        // Whether the agent can move from a to b (both on the ground) without a wall in the way.
        bool Clear(Vector3 a, Vector3 b)
        {
            float top = MathF.Max(a.Y, b.Y);
            var flatA = new Vector3(a.X, 0, a.Z); var flatB = new Vector3(b.X, 0, b.Z);
            var d = flatB - flatA; float len = d.Length();
            if (len < 1e-3f) return true;
            var u = d / len; var side = new Vector3(-u.Z, 0, u.X) * (radius * 0.75f);
            foreach (float h in new[] { MathF.Min(stepUp + 0.3f, height * 0.5f), height * 0.6f, height - 0.3f })
                foreach (var off in new[] { Vector3.Zero, side, -side })
                {
                    var o = new Vector3(a.X, top + h, a.Z) + off;
                    if (obs.Cast(o, u, len, out _) >= 0) return false;
                }
            return true;
        }
        // Walk along the ground from a to b in small steps: every step must have ground within the climb limits.
        bool Walkable(Vector3 a, Vector3 b, out bool jump)
        {
            jump = false;
            float len = Vector3.Distance(new(a.X, 0, a.Z), new(b.X, 0, b.Z));
            int steps = Math.Max(1, (int)MathF.Ceiling(len / cell));
            var prev = a;
            for (int i = 1; i <= steps; i++)
            {
                float t = (float)i / steps;
                float x = a.X + (b.X - a.X) * t, z = a.Z + (b.Z - a.Z) * t;
                var g = i == steps ? (float?)b.Y : Ground(x, prev.Y, z, jumpUp + 0.5f);
                if (g is null) return false;
                float rise = g.Value - prev.Y;
                if (rise > jumpUp || rise < -drop) return false;
                if (rise > stepUp) jump = true;
                var next = new Vector3(x, g.Value, z);
                if (!Clear(prev, next)) return false;
                prev = next;
            }
            return true;
        }

        var startG = Ground(from.X, from.Y, from.Z, 1f) ?? Ground(from.X, from.Y, from.Z, height);
        var goalG = Ground(to.X, to.Y, to.Z, 1f) ?? Ground(to.X, to.Y, to.Z, height);
        if (startG is null || goalG is null) return null;
        var start = new Vector3(from.X, startG.Value, from.Z);
        var goal = new Vector3(to.X, goalG.Value, to.Z);

        List<(Vector3, bool)> nodesPath;
        if (Walkable(start, goal, out var directJump)) nodesPath = [(start, false), (goal, directJump)];
        else
        {
            // A* over ground cells; a cell is (ix, iz, floor) so stacked floors are separate nodes.
            static (int, int, int) Key(Vector3 p, float cell) => ((int)MathF.Round(p.X / cell), (int)MathF.Round(p.Z / cell), (int)MathF.Floor(p.Y / 3f));
            var open = new PriorityQueue<(int, int, int), float>();
            var pos = new Dictionary<(int, int, int), Vector3>();
            var g = new Dictionary<(int, int, int), float>();
            var cameFrom = new Dictionary<(int, int, int), (int, int, int)>();
            var jumps = new HashSet<(int, int, int)>();
            var closed = new HashSet<(int, int, int)>();
            var sk = Key(start, cell);
            pos[sk] = start; g[sk] = 0; open.Enqueue(sk, Vector3.Distance(start, goal));
            (int, int, int)? reached = null;
            int expanded = 0;
            while (open.Count > 0 && expanded < 8000)
            {
                var k = open.Dequeue();
                if (!closed.Add(k)) continue;
                expanded++;
                var p = pos[k];
                if (Vector3.Distance(new(p.X, 0, p.Z), new(goal.X, 0, goal.Z)) <= cell * 2.5f && MathF.Abs(p.Y - goal.Y) <= jumpUp && Walkable(p, goal, out var lastJump))
                {
                    reached = k;
                    if (lastJump) jumps.Add((int.MinValue, 0, 0));
                    break;
                }
                for (int dx = -1; dx <= 1; dx++)
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        if (dx == 0 && dz == 0) continue;
                        float nx = (k.Item1 + dx) * cell, nz = (k.Item2 + dz) * cell;
                        if (nx < min.X || nx > max.X || nz < min.Z || nz > max.Z) continue;
                        var ng = Ground(nx, p.Y, nz, jumpUp + 0.5f);
                        if (ng is null) continue;
                        float rise = ng.Value - p.Y;
                        if (rise > jumpUp || rise < -drop) continue;
                        var np = new Vector3(nx, ng.Value, nz);
                        var nk = Key(np, cell);
                        if (closed.Contains(nk)) continue;
                        if (!Clear(p, np)) continue;
                        float cost = g[k] + Vector3.Distance(p, np) + (rise > stepUp ? 2f : 0f);
                        if (g.TryGetValue(nk, out var old) && old <= cost) continue;
                        g[nk] = cost; pos[nk] = np; cameFrom[nk] = k;
                        if (rise > stepUp) jumps.Add(nk); else jumps.Remove(nk);
                        open.Enqueue(nk, cost + Vector3.Distance(np, goal));
                    }
            }
            if (reached is null) return null;
            var chain = new List<(Vector3, bool)>();
            var at = reached.Value;
            chain.Add((goal, jumps.Contains((int.MinValue, 0, 0))));
            while (true)
            {
                chain.Add((pos[at], jumps.Contains(at)));
                if (!cameFrom.TryGetValue(at, out var prevKey)) break;
                at = prevKey;
            }
            chain.Reverse();
            chain[0] = (start, false);
            // String-pull: from each kept point, skip ahead to the farthest point still walkable in a straight line.
            nodesPath = [chain[0]];
            int i0 = 0;
            while (i0 < chain.Count - 1)
            {
                int best = i0 + 1; bool bestJump = chain[i0 + 1].Item2;
                for (int j = chain.Count - 1; j > i0 + 1; j--)
                    if (Walkable(chain[i0].Item1, chain[j].Item1, out var jj)) { best = j; bestJump = jj; break; }
                nodesPath.Add((chain[best].Item1, bestJump));
                i0 = best;
            }
        }

        // Waypoints every 'spacing' studs along each straight run, on the ground, like Roblox's.
        var result = new List<(Vector3, bool)> { (nodesPath[0].Item1, false) };
        for (int i = 1; i < nodesPath.Count; i++)
        {
            var (a, _) = nodesPath[i - 1]; var (b, jump) = nodesPath[i];
            float len = Vector3.Distance(new(a.X, 0, a.Z), new(b.X, 0, b.Z));
            int n = Math.Max(1, (int)MathF.Ceiling(len / spacing));
            var prev = a;
            for (int s = 1; s <= n; s++)
            {
                float t = (float)s / n;
                float x = a.X + (b.X - a.X) * t, z = a.Z + (b.Z - a.Z) * t;
                float y = s == n ? b.Y : Ground(x, prev.Y, z, jumpUp + 0.5f) ?? (a.Y + (b.Y - a.Y) * t);
                bool j = s == n ? jump && y - prev.Y > stepUp : y - prev.Y > stepUp;
                var w = new Vector3(x, y, z);
                result.Add((w, j));
                prev = w;
            }
        }
        return result;
    }
}
