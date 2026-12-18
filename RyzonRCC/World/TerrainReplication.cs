using RyzonRCC.Protocol;

namespace RyzonRCC.World;

// Terrain the way the 0.742 engine replicates it: packet 0x8D carries the Terrain instance's reference and
// a zstd block of 16x16x16-cell chunks, which the client writes straight into its voxel grid.
// Layout taken from 0.742 Studio (Replicator sendClusterPacket and DeserializedClusterItem).
//
// Chunk: header byte (log2 of the side in the low 4 bits, LOD in the top 2, 0x10 / 0x20 for a 16 / 32 bit
// position delta), x y z delta from the previous chunk in the packet (chunk units, little endian), a byte
// that is 1 for an empty chunk, the voxel runs, and the number of partial-update masks (always 0 here).
// The voxel runs are the same encoding the place file's SmoothGrid uses.
public static class TerrainReplication
{
    const int SavedLog = 5, SavedSide = 1 << SavedLog, SavedCells = SavedSide * SavedSide * SavedSide;
    public const int Side = 16, Cells = Side * Side * Side;
    const byte SideLog = 4;
    const int ChunksPerPacket = 64;

    // A cell is material | occupancy << 8 | water << 16. Cell order is x, then z, then y.
    public static Dictionary<(int X, int Y, int Z), int[]> Decode(byte[] grid)
    {
        var chunks = new Dictionary<(int, int, int), int[]>();
        if (grid.Length < 2) return chunks;
        if (grid[0] != 1 || grid[1] != SavedLog) throw new InvalidDataException($"Unknown terrain layout {grid[0]}/{grid[1]}.");
        int position = 2;
        byte Next() => position < grid.Length ? grid[position++] : throw new InvalidDataException("Terrain data is cut short.");
        var at = new int[3];
        var saved = new int[SavedCells];
        var header = new byte[12];
        while (position < grid.Length)
        {
            for (int i = 0; i < header.Length; i++) header[i] = Next();
            for (int axis = 0; axis < 3; axis++)
                at[axis] += (header[axis] << 24) | (header[3 + axis] << 16) | (header[6 + axis] << 8) | header[9 + axis];

            for (int filled = 0; filled < SavedCells;)
            {
                int flags = Next();
                int material = flags & 63;
                int occupancy = (flags & 64) != 0 ? Next() : material == 0 ? 0 : 255;
                int count = 1, water = 0;
                if ((flags & 128) != 0)
                {
                    int more = Next();
                    // A run of one never needs a length, so a zero length marks a following water byte.
                    if (more == 0) water = Next();
                    else count = more + 1;
                }
                if (filled + count > SavedCells) throw new InvalidDataException("Terrain run overflows its chunk.");
                Array.Fill(saved, material | occupancy << 8 | water << 16, filled, count);
                filled += count;
            }

            for (int part = 0; part < 8; part++)
            {
                int ox = (part & 1) * Side, oy = (part >> 1 & 1) * Side, oz = (part >> 2) * Side;
                var cells = new int[Cells];
                bool any = false;
                for (int y = 0; y < Side; y++)
                for (int z = 0; z < Side; z++)
                for (int x = 0; x < Side; x++)
                {
                    int cell = saved[ox + x + SavedSide * (oz + z + SavedSide * (oy + y))];
                    cells[x + Side * (z + Side * y)] = cell;
                    any |= (cell & 0xFF) != 0 || cell >> 16 != 0;
                }
                if (any) chunks[(at[0] * 2 + ox / Side, at[1] * 2 + oy / Side, at[2] * 2 + oz / Side)] = cells;
            }
        }
        return chunks;
    }

    public static void WriteRuns(NetWriter w, ReadOnlySpan<int> cells)
    {
        for (int start = 0; start < cells.Length;)
        {
            int cell = cells[start], water = cell >> 16, length = 1;
            if (water == 0)
                while (start + length < cells.Length && cells[start + length] == cell) length++;
            start += length;

            int material = cell & 63, occupancy = cell >> 8 & 0xFF;
            bool partial = material != 0 && occupancy != 255;
            int head = material | (partial ? 64 : 0);
            while (length > 256)
            {
                w.WriteU8((byte)(head | 128));
                if (partial) w.WriteU8((byte)occupancy);
                w.WriteU8(255);
                length -= 256;
            }
            w.WriteU8((byte)(head | (length > 1 || water != 0 ? 128 : 0)));
            if (partial) w.WriteU8((byte)occupancy);
            if (water != 0) { w.WriteU8(0); w.WriteU8((byte)water); }
            else if (length > 1) w.WriteU8((byte)(length - 1));
        }
    }

    static void WritePosition(NetWriter w, int dx, int dy, int dz)
    {
        if (dx == (sbyte)dx && dy == (sbyte)dy && dz == (sbyte)dz)
        {
            w.WriteU8(SideLog);
            w.WriteU8((byte)dx); w.WriteU8((byte)dy); w.WriteU8((byte)dz);
        }
        else if (dx == (short)dx && dy == (short)dy && dz == (short)dz)
        {
            w.WriteU8(SideLog | 0x10);
            w.WriteU16LE((ushort)dx); w.WriteU16LE((ushort)dy); w.WriteU16LE((ushort)dz);
        }
        else
        {
            w.WriteU8(SideLog | 0x20);
            w.WriteU32LE((uint)dx); w.WriteU32LE((uint)dy); w.WriteU32LE((uint)dz);
        }
    }

    // The zstd blocks that follow the instance reference, chunks nearest the given point (in studs) first.
    public static List<byte[]> BuildBlocks(byte[] grid, float fromX, float fromY, float fromZ) =>
        BuildBlocks(Decode(grid), fromX, fromY, fromZ);

    public static List<byte[]> BuildBlocks(Dictionary<(int X, int Y, int Z), int[]> chunks, float fromX, float fromY, float fromZ)
    {
        const float studsPerChunk = Side * 4;
        float Distance((int X, int Y, int Z) at)
        {
            float x = (at.X + 0.5f) * studsPerChunk - fromX, y = (at.Y + 0.5f) * studsPerChunk - fromY,
                  z = (at.Z + 0.5f) * studsPerChunk - fromZ;
            return x * x + y * y + z * z;
        }
        return BuildBlocks(chunks, chunks.Keys.OrderBy(Distance));
    }

    // Blocks carrying the given chunks whole (an edit): a chunk missing from the map is sent as all air.
    public static List<byte[]> BuildBlocks(Dictionary<(int X, int Y, int Z), int[]> chunks, IEnumerable<(int X, int Y, int Z)> keys)
    {
        var air = new int[Cells];
        var blocks = new List<byte[]>();
        foreach (var batch in keys.Chunk(ChunksPerPacket))
        {
            var body = new NetWriter(64 * 1024);
            (int X, int Y, int Z) previous = default;       // positions start over in every packet
            foreach (var at in batch)
            {
                WritePosition(body, at.X - previous.X, at.Y - previous.Y, at.Z - previous.Z);
                previous = at;
                body.WriteU8(0);                            // not empty
                WriteRuns(body, chunks.TryGetValue(at, out var cells) ? cells : air);
                body.WriteU8(0);                            // no masks: the whole chunk
            }
            var block = new NetWriter(body.Length / 4 + 64);
            block.WriteZstdBlock(body.ToArray(), level: 3);
            blocks.Add(block.ToArray());
        }
        return blocks;
    }
}
