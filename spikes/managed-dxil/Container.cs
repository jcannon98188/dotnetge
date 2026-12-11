using System.Buffers.Binary;
using System.Text;

namespace Spike;

/// <summary>DXBC-style container: 'DXBC', 16-byte hash, version, size, part offsets, parts.</summary>
public sealed class Container
{
    public List<(string FourCC, byte[] Data)> Parts = new();

    public static Container Parse(byte[] b)
    {
        var c = new Container();
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(28));
        for (int i = 0; i < count; i++)
        {
            int off = (int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(32 + i * 4));
            string cc = Encoding.ASCII.GetString(b, off, 4);
            int size = (int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(off + 4));
            c.Parts.Add((cc, b.AsSpan(off + 8, size).ToArray()));
        }
        return c;
    }

    public byte[] Build(bool sign = true)
    {
        int headerSize = 32 + Parts.Count * 4;
        int total = headerSize;
        foreach (var p in Parts) total += 8 + p.Data.Length;
        var o = new byte[total];
        Encoding.ASCII.GetBytes("DXBC").CopyTo(o, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(o.AsSpan(20), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(o.AsSpan(22), 0);
        BinaryPrimitives.WriteUInt32LittleEndian(o.AsSpan(24), (uint)total);
        BinaryPrimitives.WriteUInt32LittleEndian(o.AsSpan(28), (uint)Parts.Count);
        int off = headerSize;
        for (int i = 0; i < Parts.Count; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(o.AsSpan(32 + i * 4), (uint)off);
            Encoding.ASCII.GetBytes(Parts[i].FourCC).CopyTo(o, off);
            BinaryPrimitives.WriteUInt32LittleEndian(o.AsSpan(off + 4), (uint)Parts[i].Data.Length);
            Parts[i].Data.CopyTo(o, off + 8);
            off += 8 + Parts[i].Data.Length;
        }
        if (sign) DxilHash.Compute(o.AsSpan(20)).CopyTo(o, 4);
        return o;
    }
}

/// <summary>
/// The validator's container hash: MD5 rounds with a non-standard padding scheme
/// (DXC's ComputeHashRetail). Covers every byte after the 20-byte magic+hash prefix.
/// </summary>
public static class DxilHash
{
    static readonly uint[] K = BuildK();
    static readonly int[] S = { 7, 12, 17, 22, 5, 9, 14, 20, 4, 11, 16, 23, 6, 10, 15, 21 };

    static uint[] BuildK()
    {
        var k = new uint[64];
        for (int i = 0; i < 64; i++) k[i] = (uint)(long)Math.Floor(Math.Abs(Math.Sin(i + 1)) * 4294967296.0);
        return k;
    }

    static void Transform(uint[] st, ReadOnlySpan<uint> x)
    {
        uint a = st[0], b = st[1], c = st[2], d = st[3];
        for (int i = 0; i < 64; i++)
        {
            uint f; int g;
            if (i < 16) { f = (b & c) | (~b & d); g = i; }
            else if (i < 32) { f = (d & b) | (~d & c); g = (5 * i + 1) & 15; }
            else if (i < 48) { f = b ^ c ^ d; g = (3 * i + 5) & 15; }
            else { f = c ^ (b | ~d); g = (7 * i) & 15; }
            uint tmp = d; d = c; c = b;
            uint sum = a + f + K[i] + x[g];
            int s = S[(i / 16) * 4 + (i % 4)];
            b = b + ((sum << s) | (sum >> (32 - s)));
            a = tmp;
        }
        st[0] += a; st[1] += b; st[2] += c; st[3] += d;
    }

    public static byte[] Compute(ReadOnlySpan<byte> data)
    {
        uint byteCount = (uint)data.Length;
        uint leftOver = byteCount & 0x3f;
        bool two = leftOver >= 56;
        uint padAmount = two ? 120 - leftOver : 56 - leftOver;
        uint n = (byteCount + padAmount + 8) >> 6;
        var st = new uint[] { 0x67452301, 0xefcdab89, 0x98badcfe, 0x10325476 };
        var pad = new byte[64]; pad[0] = 0x80;
        var x = new uint[16];
        var xb = new byte[64];
        uint offset = 0;
        for (uint i = 0; i < n; i++, offset += 64)
        {
            bool special = two ? i >= n - 2 : i == n - 1;
            if (!special)
            {
                for (int j = 0; j < 16; j++) x[j] = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice((int)offset + j * 4));
            }
            else
            {
                Array.Clear(xb);
                uint rem = byteCount - offset;
                if (!two)
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(xb, byteCount << 3);
                    data.Slice((int)offset, (int)rem).CopyTo(xb.AsSpan(4));
                    pad.AsSpan(0, (int)padAmount).CopyTo(xb.AsSpan(4 + (int)rem));
                    BinaryPrimitives.WriteUInt32LittleEndian(xb.AsSpan(60), 1 | (byteCount << 1));
                }
                else if (i == n - 2)
                {
                    data.Slice((int)offset, (int)rem).CopyTo(xb);
                    pad.AsSpan(0, (int)(padAmount - 56)).CopyTo(xb.AsSpan((int)rem));
                }
                else
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(xb, byteCount << 3);
                    // 56 bytes taken from pad[padAmount-56 ..]; pad is 0x80 then zeros, and padAmount-56 >= 1 here, so all zeros
                    BinaryPrimitives.WriteUInt32LittleEndian(xb.AsSpan(60), 1 | (byteCount << 1));
                }
                for (int j = 0; j < 16; j++) x[j] = BinaryPrimitives.ReadUInt32LittleEndian(xb.AsSpan(j * 4));
            }
            Transform(st, x);
        }
        var r = new byte[16];
        for (int i = 0; i < 4; i++) BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(i * 4), st[i]);
        return r;
    }
}
