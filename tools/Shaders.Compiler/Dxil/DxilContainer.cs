using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace DotNetGE.Shaders.Compiler.Dxil;

/// <summary>A DXBC-style container: <c>DXBC</c>, the 16-byte hash, the version, the size, the part offsets and the parts.</summary>
internal sealed class DxilContainer
{
    public List<(string FourCc, byte[] Data)> Parts { get; } = [];

    /// <summary>Decodes the parts of a container (the Cases use it to compare the parts DXC derives with ours).</summary>
    public static DxilContainer Parse(ReadOnlySpan<byte> bytes)
    {
        var container = new DxilContainer();
        var count = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes[28..]);
        for (var i = 0; i < count; i++)
        {
            var offset = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes[(32 + (i * 4))..]);
            var name = Encoding.ASCII.GetString(bytes.Slice(offset, 4));
            var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes[(offset + 4)..]);
            container.Parts.Add((name, bytes.Slice(offset + 8, size).ToArray()));
        }

        return container;
    }

    /// <summary>The signed container: the validator recomputes the hash over everything after the 20-byte prefix and refuses an unsigned module.</summary>
    public byte[] Build()
    {
        var headerSize = 32 + (Parts.Count * 4);
        var total = headerSize;
        foreach (var part in Parts)
        {
            total += 8 + part.Data.Length;
        }

        var bytes = new byte[total];
        Encoding.ASCII.GetBytes("DXBC").CopyTo(bytes, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(20), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(22), 0);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(24), (uint)total);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(28), (uint)Parts.Count);
        var offset = headerSize;
        for (var i = 0; i < Parts.Count; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(32 + (i * 4)), (uint)offset);
            Encoding.ASCII.GetBytes(Parts[i].FourCc).CopyTo(bytes, offset);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset + 4), (uint)Parts[i].Data.Length);
            Parts[i].Data.CopyTo(bytes, offset + 8);
            offset += 8 + Parts[i].Data.Length;
        }

        DxilHash.Compute(bytes.AsSpan(20)).CopyTo(bytes, 4);
        return bytes;
    }
}

/// <summary>
/// The validator's container hash: MD5 rounds with a non-standard padding scheme (DXC's <c>ComputeHashRetail</c>). It covers every byte after the
/// 20-byte magic and hash prefix.
/// </summary>
internal static class DxilHash
{
    private static readonly uint[] s_constants = BuildConstants();

    private static readonly int[] s_shifts = [7, 12, 17, 22, 5, 9, 14, 20, 4, 11, 16, 23, 6, 10, 15, 21];

    private static uint[] BuildConstants()
    {
        var k = new uint[64];
        for (var i = 0; i < 64; i++)
        {
            k[i] = (uint)(long)Math.Floor(Math.Abs(Math.Sin(i + 1)) * 4294967296.0);
        }

        return k;
    }

    private static void Transform(uint[] state, ReadOnlySpan<uint> x)
    {
        uint a = state[0], b = state[1], c = state[2], d = state[3];
        for (var i = 0; i < 64; i++)
        {
            uint f;
            int g;
            if (i < 16)
            {
                f = (b & c) | (~b & d);
                g = i;
            }
            else if (i < 32)
            {
                f = (d & b) | (~d & c);
                g = ((5 * i) + 1) & 15;
            }
            else if (i < 48)
            {
                f = b ^ c ^ d;
                g = ((3 * i) + 5) & 15;
            }
            else
            {
                f = c ^ (b | ~d);
                g = (7 * i) & 15;
            }

            var previous = d;
            d = c;
            c = b;
            var sum = a + f + s_constants[i] + x[g];
            var shift = s_shifts[((i / 16) * 4) + (i % 4)];
            b += (sum << shift) | (sum >> (32 - shift));
            a = previous;
        }

        state[0] += a;
        state[1] += b;
        state[2] += c;
        state[3] += d;
    }

    public static byte[] Compute(ReadOnlySpan<byte> data)
    {
        var byteCount = (uint)data.Length;
        var leftOver = byteCount & 0x3f;
        var two = leftOver >= 56;
        var padAmount = two ? 120 - leftOver : 56 - leftOver;
        var blocks = (byteCount + padAmount + 8) >> 6;
        var state = new uint[] { 0x67452301, 0xefcdab89, 0x98badcfe, 0x10325476 };
        var pad = new byte[64];
        pad[0] = 0x80;
        var x = new uint[16];
        var buffer = new byte[64];
        uint offset = 0;
        for (uint i = 0; i < blocks; i++, offset += 64)
        {
            var special = two ? i >= blocks - 2 : i == blocks - 1;
            if (!special)
            {
                for (var j = 0; j < 16; j++)
                {
                    x[j] = BinaryPrimitives.ReadUInt32LittleEndian(data[((int)offset + (j * 4))..]);
                }
            }
            else
            {
                Array.Clear(buffer);
                var rest = byteCount - offset;
                if (!two)
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(buffer, byteCount << 3);
                    data.Slice((int)offset, (int)rest).CopyTo(buffer.AsSpan(4));
                    pad.AsSpan(0, (int)padAmount).CopyTo(buffer.AsSpan(4 + (int)rest));
                    BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(60), 1 | (byteCount << 1));
                }
                else if (i == blocks - 2)
                {
                    data.Slice((int)offset, (int)rest).CopyTo(buffer);
                    pad.AsSpan(0, (int)(padAmount - 56)).CopyTo(buffer.AsSpan((int)rest));
                }
                else
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(buffer, byteCount << 3);
                    BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(60), 1 | (byteCount << 1));
                }

                for (var j = 0; j < 16; j++)
                {
                    x[j] = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(j * 4));
                }
            }

            Transform(state, x);
        }

        var result = new byte[16];
        for (var i = 0; i < 4; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(i * 4), state[i]);
        }

        return result;
    }
}
