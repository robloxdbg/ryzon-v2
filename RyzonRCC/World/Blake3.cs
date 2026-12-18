using System.Buffers.Binary;
using System.Numerics;

namespace RyzonRCC.World;

                                                                                                                         
static class Blake3
{
    static readonly uint[] IV =
    [
        0x6A09E667, 0xBB67AE85, 0x3C6EF372, 0xA54FF53A,
        0x510E527F, 0x9B05688C, 0x1F83D9AB, 0x5BE0CD19,
    ];
    static readonly int[] Perm = [2, 6, 3, 10, 7, 0, 4, 13, 1, 11, 12, 5, 9, 14, 15, 8];
    const uint ChunkStart = 1, ChunkEnd = 2, Parent = 4, Root = 8;
    const int BlockLen = 64, ChunkLen = 1024;

    static void G(Span<uint> s, int a, int b, int c, int d, uint x, uint y)
    {
        s[a] = s[a] + s[b] + x; s[d] = BitOperations.RotateRight(s[d] ^ s[a], 16);
        s[c] = s[c] + s[d];     s[b] = BitOperations.RotateRight(s[b] ^ s[c], 12);
        s[a] = s[a] + s[b] + y; s[d] = BitOperations.RotateRight(s[d] ^ s[a], 8);
        s[c] = s[c] + s[d];     s[b] = BitOperations.RotateRight(s[b] ^ s[c], 7);
    }

    static void Compress(ReadOnlySpan<uint> cv, ReadOnlySpan<byte> block, uint blockLen, ulong counter, uint flags, Span<uint> outCv)
    {
        Span<uint> m = stackalloc uint[16];
        Span<byte> padded = stackalloc byte[BlockLen];
        padded.Clear();
        block.CopyTo(padded);
        for (int i = 0; i < 16; i++) m[i] = BinaryPrimitives.ReadUInt32LittleEndian(padded[(4 * i)..]);
        Span<uint> s = stackalloc uint[16];
        for (int i = 0; i < 8; i++) s[i] = cv[i];
        s[8] = IV[0]; s[9] = IV[1]; s[10] = IV[2]; s[11] = IV[3];
        s[12] = (uint)counter; s[13] = (uint)(counter >> 32); s[14] = blockLen; s[15] = flags;
        Span<uint> tmp = stackalloc uint[16];
        for (int r = 0; r < 7; r++)
        {
            G(s, 0, 4, 8, 12, m[0], m[1]); G(s, 1, 5, 9, 13, m[2], m[3]);
            G(s, 2, 6, 10, 14, m[4], m[5]); G(s, 3, 7, 11, 15, m[6], m[7]);
            G(s, 0, 5, 10, 15, m[8], m[9]); G(s, 1, 6, 11, 12, m[10], m[11]);
            G(s, 2, 7, 8, 13, m[12], m[13]); G(s, 3, 4, 9, 14, m[14], m[15]);
            if (r < 6)
            {
                for (int j = 0; j < 16; j++) tmp[j] = m[Perm[j]];
                tmp.CopyTo(m);
            }
        }
        for (int i = 0; i < 8; i++) outCv[i] = s[i] ^ s[i + 8];
    }

                                                                                              
    record struct Node(uint[] Cv, byte[] Block, uint BlockLen, ulong Counter, uint Flags)
    {
        public uint[] ChainingValue()
        {
            var o = new uint[8];
            Compress(Cv, Block, BlockLen, Counter, Flags, o);
            return o;
        }
    }

    static Node ChunkNode(ReadOnlySpan<byte> chunk, ulong counter)
    {
        var cv = (uint[])IV.Clone();
        int blocks = Math.Max(1, (chunk.Length + BlockLen - 1) / BlockLen);
        for (int b = 0; b < blocks - 1; b++)
            Compress(cv, chunk.Slice(b * BlockLen, BlockLen), BlockLen, counter, b == 0 ? ChunkStart : 0, cv);
        var last = chunk[((blocks - 1) * BlockLen)..].ToArray();
        uint flags = ChunkEnd | (blocks == 1 ? ChunkStart : 0);
        return new Node(cv, last, (uint)last.Length, counter, flags);
    }

    static Node ParentNode(uint[] left, uint[] right)
    {
        var block = new byte[BlockLen];
        for (int i = 0; i < 8; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(4 * i), left[i]);
            BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(32 + 4 * i), right[i]);
        }
        return new Node((uint[])IV.Clone(), block, BlockLen, 0, Parent);
    }

    public static byte[] Hash(ReadOnlySpan<byte> input)
    {
        var stack = new List<uint[]>();
        ulong chunk = 0;
        int pos = 0;
                                                                                      
        while (input.Length - pos > ChunkLen)
        {
            var cv = ChunkNode(input.Slice(pos, ChunkLen), chunk).ChainingValue();
            pos += ChunkLen;
            chunk++;
            for (ulong total = chunk; (total & 1) == 0; total >>= 1)
            {
                cv = ParentNode(stack[^1], cv).ChainingValue();
                stack.RemoveAt(stack.Count - 1);
            }
            stack.Add(cv);
        }
        var node = ChunkNode(input[pos..], chunk);
        for (int i = stack.Count - 1; i >= 0; i--)
            node = ParentNode(stack[i], node.ChainingValue());

        var root = new uint[8];
        Compress(node.Cv, node.Block, node.BlockLen, node.Counter, node.Flags | Root, root);
        var output = new byte[32];
        for (int i = 0; i < 8; i++) BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(4 * i), root[i]);
        return output;
    }
}
