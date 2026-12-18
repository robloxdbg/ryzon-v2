using System.Numerics;

namespace RyzonRCC.World.ServerLuau;

// Terrain editing from server scripts, like Roblox's: Fill{Ball,Block,Cylinder,Wedge,Region}, ReplaceMaterial,
// Read/WriteVoxels, GetCell and Clear work on the 4-stud voxel grid (the place's own terrain, PlaceWorld.TerrainChunks),
// and every edit sends its changed chunks to the players (Replicator.SendTerrainUpdate), so late joiners get the
// edited terrain too. A cell is material | occupancy << 8 | water << 16 (TerrainReplication).
public sealed partial class ScriptRuntime
{
    const int MaxEditCells = 4_000_000;

    // Voxel material ids (SmoothGrid order).
    static readonly string[] VoxelMaterials =
    {
        "Air", "Water", "Grass", "Slate", "Concrete", "Brick", "Sand", "WoodPlanks", "Rock", "Glacier", "Snow", "Sandstone",
        "Mud", "Basalt", "Ground", "CrackedLava", "Asphalt", "Cobblestone", "Ice", "LeafyGrass", "Salt", "Limestone", "Pavement",
    };

    // Enum.Material values of the voxel materials, in the same order.
    static readonly int[] VoxelMaterialEnums =
    {
        1792, 2048, 1280, 800, 816, 848, 1296, 528, 896, 1552, 1328, 912, 1344, 788, 1360, 804, 1376, 880, 1536, 1284, 1392, 820, 836,
    };

    static int VoxelMaterialEnum(int id) => id >= 0 && id < VoxelMaterialEnums.Length ? VoxelMaterialEnums[id] : 1792;

    public static int VoxelMaterialId(string name)
    {
        int i = Array.IndexOf(VoxelMaterials, name);
        return i < 0 ? -1 : i;
    }

    public static string VoxelMaterialName(int id) => id >= 0 && id < VoxelMaterials.Length ? VoxelMaterials[id] : "Air";

    static (int, int, int) ChunkOf(int cx, int cy, int cz, out int index)
    {
        int kx = cx >> 4, ky = cy >> 4, kz = cz >> 4;
        index = (cx & 15) + 16 * ((cz & 15) + 16 * (cy & 15));
        return (kx, ky, kz);
    }

    int GetCell(int cx, int cy, int cz)
    {
        var key = ChunkOf(cx, cy, cz, out int i);
        return _world.TerrainChunks.TryGetValue(key, out var cells) ? cells[i] : 0;
    }

    void SetCell(int cx, int cy, int cz, int cell, HashSet<(int, int, int)> dirty)
    {
        var key = ChunkOf(cx, cy, cz, out int i);
        if (!_world.TerrainChunks.TryGetValue(key, out var cells))
        {
            if (cell == 0) return;
            _world.TerrainChunks[key] = cells = new int[TerrainReplication.Cells];
        }
        if (cells[i] == cell) return;
        cells[i] = cell;
        dirty.Add(key);
    }

    // Applies a fill with signed distance sd (studs, positive inside) over the cells whose centres fall in [lo, hi].
    // Occupancy follows the distance across the cell, like Roblox's smooth fills; Air carves.
    bool FillShape(Vector3 lo, Vector3 hi, Func<Vector3, float> sd, int material)
    {
        int x0 = (int)MathF.Floor(lo.X / 4) - 1, y0 = (int)MathF.Floor(lo.Y / 4) - 1, z0 = (int)MathF.Floor(lo.Z / 4) - 1;
        int x1 = (int)MathF.Floor(hi.X / 4) + 1, y1 = (int)MathF.Floor(hi.Y / 4) + 1, z1 = (int)MathF.Floor(hi.Z / 4) + 1;
        if ((long)(x1 - x0 + 1) * (y1 - y0 + 1) * (z1 - z0 + 1) > MaxEditCells) return false;
        var dirty = new HashSet<(int, int, int)>();
        lock (_world.TerrainLock)
        {
            for (int cy = y0; cy <= y1; cy++)
            for (int cz = z0; cz <= z1; cz++)
            for (int cx = x0; cx <= x1; cx++)
            {
                float d = sd(new Vector3(cx * 4 + 2, cy * 4 + 2, cz * 4 + 2));
                float occ = Math.Clamp(d / 4 + 0.5f, 0, 1);
                if (occ <= 0) continue;
                int old = GetCell(cx, cy, cz), oldMat = old & 0xFF, oldOcc = oldMat == 0 ? 0 : old >> 8 & 0xFF;
                int occByte = (int)MathF.Round(occ * 255);
                int cell;
                if (material == 0)
                {
                    int left = Math.Min(oldOcc, 255 - occByte);
                    cell = left <= 0 ? 0 : oldMat | left << 8;
                }
                else
                {
                    if (occByte <= 0) continue;
                    int mat = oldMat == 0 || occByte >= oldOcc || oldMat == material ? material : oldMat;
                    cell = mat | Math.Max(oldOcc, occByte) << 8;
                }
                SetCell(cx, cy, cz, cell, dirty);
            }
        }
        Publish(dirty);
        return true;
    }

    void Publish(HashSet<(int, int, int)> dirty)
    {
        if (dirty.Count == 0) return;
        List<byte[]> blocks;
        lock (_world.TerrainLock)
        {
            foreach (var key in dirty)
                if (_world.TerrainChunks.TryGetValue(key, out var cells) && Array.TrueForAll(cells, c => c == 0))
                    _world.TerrainChunks.Remove(key);
            blocks = TerrainReplication.BuildBlocks(_world.TerrainChunks, dirty);
        }
        _world.TerrainChanged();
        var terrain = _insts.Values.FirstOrDefault(i => !i.Destroyed && i.Data.ClassName == "Terrain" && InWorkspace(i));
        if (terrain is null) return;
        foreach (var pj in _peers.Values) pj.Rep.SendTerrainUpdate(terrain.Id, blocks);
    }

    static float BoxDistance(Vector3 p, Vector3 half)
    {
        var q = Vector3.Abs(p) - half;
        float outside = Vector3.Max(q, Vector3.Zero).Length();
        float inside = MathF.Min(MathF.Max(q.X, MathF.Max(q.Y, q.Z)), 0);
        return -(outside + inside);
    }

    // The world-space bounds of a box (centre c, unit axes ax ay az, half extents h).
    static (Vector3, Vector3) BoxBounds(Vector3 c, Vector3 ax, Vector3 ay, Vector3 az, Vector3 h)
    {
        var e = Vector3.Abs(ax) * h.X + Vector3.Abs(ay) * h.Y + Vector3.Abs(az) * h.Z;
        return (c - e, c + e);
    }

    // terrain(op, ...): see the Prelude's Terrain methods. Returns values on the Lua stack.
    int TerrainOp(IntPtr L)
    {
        string op = ArgS(L, 1);
        float F(int i) => (float)LuauNative.ToNum(L, i);
        Vector3 V(int i) => new(F(i), F(i + 1), F(i + 2));
        // A CFrame passed as px py pz then the rotation's three columns (right, up, back).
        (Vector3 c, Vector3 ax, Vector3 ay, Vector3 az) Frame(int i) => (V(i), V(i + 3), V(i + 6), V(i + 9));
        Vector3 Local(Vector3 p, Vector3 c, Vector3 ax, Vector3 ay, Vector3 az)
        {
            var d = p - c;
            return new(Vector3.Dot(d, ax), Vector3.Dot(d, ay), Vector3.Dot(d, az));
        }
        bool ok = true;
        switch (op)
        {
            case "ball":
            {
                var c = V(2); float r = F(5);
                ok = FillShape(c - new Vector3(r), c + new Vector3(r), p => r - Vector3.Distance(p, c), (int)F(6));
                break;
            }
            case "block":
            {
                var (c, ax, ay, az) = Frame(2); var half = V(14) / 2;
                var (lo, hi) = BoxBounds(c, ax, ay, az, half);
                ok = FillShape(lo, hi, p => BoxDistance(Local(p, c, ax, ay, az), half), (int)F(17));
                break;
            }
            case "cylinder":
            {
                var (c, ax, ay, az) = Frame(2); float height = F(14), radius = F(15);
                var half = new Vector3(radius, height / 2, radius);
                var (lo, hi) = BoxBounds(c, ax, ay, az, half);
                ok = FillShape(lo, hi, p =>
                {
                    var l = Local(p, c, ax, ay, az);
                    float dr = MathF.Sqrt(l.X * l.X + l.Z * l.Z) - radius, dy = MathF.Abs(l.Y) - height / 2;
                    float outside = new Vector2(MathF.Max(dr, 0), MathF.Max(dy, 0)).Length();
                    return -(outside + MathF.Min(MathF.Max(dr, dy), 0));
                }, (int)F(16));
                break;
            }
            case "wedge":
            {
                // Like a WedgePart: full height at the back (+Z), sloping down to the front (-Z).
                var (c, ax, ay, az) = Frame(2); var half = V(14) / 2;
                var (lo, hi) = BoxBounds(c, ax, ay, az, half);
                float len = MathF.Sqrt(half.Y * half.Y + half.Z * half.Z);
                ok = FillShape(lo, hi, p =>
                {
                    var l = Local(p, c, ax, ay, az);
                    float slope = len < 1e-4f ? 0 : ((l.Z + half.Z) * half.Y - (l.Y + half.Y) * half.Z) / len;
                    return MathF.Min(BoxDistance(l, half), slope);
                }, (int)F(17));
                break;
            }
            case "region":
            {
                // FillRegion(region, 4, material): whole cells.
                var lo = V(2); var hi = V(5); int material = (int)F(8);
                int x0 = (int)MathF.Round(lo.X / 4), y0 = (int)MathF.Round(lo.Y / 4), z0 = (int)MathF.Round(lo.Z / 4);
                int x1 = (int)MathF.Round(hi.X / 4), y1 = (int)MathF.Round(hi.Y / 4), z1 = (int)MathF.Round(hi.Z / 4);
                if ((long)Math.Max(0, x1 - x0) * Math.Max(0, y1 - y0) * Math.Max(0, z1 - z0) > MaxEditCells) { ok = false; break; }
                var dirty = new HashSet<(int, int, int)>();
                lock (_world.TerrainLock)
                    for (int cy = y0; cy < y1; cy++)
                    for (int cz = z0; cz < z1; cz++)
                    for (int cx = x0; cx < x1; cx++)
                        SetCell(cx, cy, cz, material == 0 ? 0 : material | 255 << 8, dirty);
                Publish(dirty);
                break;
            }
            case "replace":
            {
                var lo = V(2); var hi = V(5); int from = (int)F(8), to = (int)F(9);
                int x0 = (int)MathF.Round(lo.X / 4), y0 = (int)MathF.Round(lo.Y / 4), z0 = (int)MathF.Round(lo.Z / 4);
                int x1 = (int)MathF.Round(hi.X / 4), y1 = (int)MathF.Round(hi.Y / 4), z1 = (int)MathF.Round(hi.Z / 4);
                if ((long)Math.Max(0, x1 - x0) * Math.Max(0, y1 - y0) * Math.Max(0, z1 - z0) > MaxEditCells) { ok = false; break; }
                var dirty = new HashSet<(int, int, int)>();
                lock (_world.TerrainLock)
                    for (int cy = y0; cy < y1; cy++)
                    for (int cz = z0; cz < z1; cz++)
                    for (int cx = x0; cx < x1; cx++)
                    {
                        int cell = GetCell(cx, cy, cz);
                        if ((cell & 0xFF) != from || (from == 0 && cell != 0)) continue;
                        int occ = from == 0 ? 255 : cell >> 8 & 0xFF;
                        SetCell(cx, cy, cz, to == 0 ? 0 : to | occ << 8 | (cell & 0xFF0000), dirty);
                    }
                Publish(dirty);
                break;
            }
            case "clear":
            {
                HashSet<(int, int, int)> dirty;
                lock (_world.TerrainLock)
                {
                    dirty = _world.TerrainChunks.Keys.ToHashSet();
                    _world.TerrainChunks.Clear();
                }
                Publish(dirty);
                break;
            }
            case "cell":
            {
                int cell;
                lock (_world.TerrainLock) cell = GetCell((int)MathF.Floor(F(2)), (int)MathF.Floor(F(3)), (int)MathF.Floor(F(4)));
                LuauNative.lua_pushnumber(L, cell & 0xFF);
                LuauNative.lua_pushnumber(L, (cell & 0xFF) == 0 ? 0 : (cell >> 8 & 0xFF) / 255.0);
                return 2;
            }
            case "read":
            {
                // read(x0, y0, z0, x1, y1, z1) in cells, end exclusive: { mat, occ, ... } x fastest, then y, then z.
                int x0 = (int)F(2), y0 = (int)F(3), z0 = (int)F(4), x1 = (int)F(5), y1 = (int)F(6), z1 = (int)F(7);
                long count = (long)Math.Max(0, x1 - x0) * Math.Max(0, y1 - y0) * Math.Max(0, z1 - z0);
                if (count > MaxEditCells) { LuauNative.lua_pushnil(L); return 1; }
                LuauNative.lua_createtable(L, (int)count * 2, 0);
                int n = 1;
                lock (_world.TerrainLock)
                    for (int cz = z0; cz < z1; cz++)
                    for (int cy = y0; cy < y1; cy++)
                    for (int cx = x0; cx < x1; cx++)
                    {
                        int cell = GetCell(cx, cy, cz), mat = cell & 0xFF;
                        LuauNative.lua_pushnumber(L, mat); LuauNative.lua_rawseti(L, -2, n++);
                        LuauNative.lua_pushnumber(L, mat == 0 ? 0 : (cell >> 8 & 0xFF) / 255.0); LuauNative.lua_rawseti(L, -2, n++);
                    }
                return 1;
            }
            case "write":
            {
                // write(x0, y0, z0, x1, y1, z1, hex): two hex bytes (material, occupancy) per cell, in read's order.
                int x0 = (int)F(2), y0 = (int)F(3), z0 = (int)F(4), x1 = (int)F(5), y1 = (int)F(6), z1 = (int)F(7);
                string hex = ArgS(L, 8);
                long count = (long)Math.Max(0, x1 - x0) * Math.Max(0, y1 - y0) * Math.Max(0, z1 - z0);
                if (count > MaxEditCells || hex.Length < count * 4) { ok = false; break; }
                var dirty = new HashSet<(int, int, int)>();
                int at = 0;
                lock (_world.TerrainLock)
                    for (int cz = z0; cz < z1; cz++)
                    for (int cy = y0; cy < y1; cy++)
                    for (int cx = x0; cx < x1; cx++)
                    {
                        int mat = Convert.ToInt32(hex.Substring(at, 2), 16), occ = Convert.ToInt32(hex.Substring(at + 2, 2), 16);
                        at += 4;
                        SetCell(cx, cy, cz, mat == 0 || occ == 0 ? 0 : mat | occ << 8, dirty);
                    }
                Publish(dirty);
                break;
            }
            case "raycast":
            {
                // raycast(ox, oy, oz, dx, dy, dz, ignoreWater): position, normal, material of the first solid cell, or nil.
                var hit = TerrainRaycast(V(2), V(5), LuauNative.ToBool(L, 8));
                if (hit is null) { LuauNative.lua_pushnil(L); return 1; }
                var (pos, normal, mat) = hit.Value;
                foreach (var v in new[] { pos.X, pos.Y, pos.Z, normal.X, normal.Y, normal.Z }) LuauNative.lua_pushnumber(L, v);
                LuauNative.lua_pushnumber(L, mat);
                return 7;
            }
            case "any":
            {
                bool any;
                lock (_world.TerrainLock) any = _world.TerrainChunks.Count > 0;
                LuauNative.lua_pushboolean(L, any ? 1 : 0);
                return 1;
            }
        }
        LuauNative.lua_pushboolean(L, ok ? 1 : 0);
        return 1;
    }

    // Steps the ray through the voxel grid (Amanatides-Woo); a cell counts as solid past half occupancy.
    (Vector3 Pos, Vector3 Normal, int Material)? TerrainRaycast(Vector3 o, Vector3 dir, bool ignoreWater)
    {
        float len = dir.Length();
        if (len < 1e-6f) return null;
        lock (_world.TerrainLock)
        {
            if (_world.TerrainChunks.Count == 0) return null;
            var u = dir / len;
            int cx = (int)MathF.Floor(o.X / 4), cy = (int)MathF.Floor(o.Y / 4), cz = (int)MathF.Floor(o.Z / 4);
            int sx = MathF.Sign(u.X), sy = MathF.Sign(u.Y), sz = MathF.Sign(u.Z);
            float Next(float p, float d, int c, int s) => s == 0 ? float.PositiveInfinity : ((c + (s > 0 ? 1 : 0)) * 4 - p) / d;
            float tx = Next(o.X, u.X, cx, sx), ty = Next(o.Y, u.Y, cy, sy), tz = Next(o.Z, u.Z, cz, sz);
            float dx = sx == 0 ? float.PositiveInfinity : 4 / MathF.Abs(u.X), dy = sy == 0 ? float.PositiveInfinity : 4 / MathF.Abs(u.Y),
                  dz = sz == 0 ? float.PositiveInfinity : 4 / MathF.Abs(u.Z);
            float t = 0; var normal = -u;
            for (int steps = 0; steps < 4096 && t <= len; steps++)
            {
                int cell = GetCell(cx, cy, cz), mat = cell & 0xFF;
                if (mat != 0 && (cell >> 8 & 0xFF) >= 128 && !(ignoreWater && mat == 1))
                    return (o + u * t, normal, mat);
                if (tx <= ty && tx <= tz) { t = tx; tx += dx; cx += sx; normal = new(-sx, 0, 0); }
                else if (ty <= tz) { t = ty; ty += dy; cy += sy; normal = new(0, -sy, 0); }
                else { t = tz; tz += dz; cz += sz; normal = new(0, 0, -sz); }
            }
            return null;
        }
    }
}
