using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace DotNetGE.Rhi.D3D12;

/// <summary>
/// The shader module blob the D3D12 Backend consumes (<see cref="ShaderFormat.Dxil"/>): a pack of the signed DXIL containers the managed DXIL backend emits (ADR 0009), one
/// per entry point, because a Direct3D 12 pipeline takes one container per stage and an RHI module may hold several entry points. The layout, little-endian: the magic
/// <c>DNGX</c>, a u32 entry count, then for each entry a u32 name length, the UTF-8 name, a u32 container length and the container bytes.
/// </summary>
public static class DxilModule
{
    private static ReadOnlySpan<byte> Magic => "DNGX"u8;

    /// <summary>Packs <paramref name="entries"/> (entry point name to DXIL container) into a module blob.</summary>
    public static byte[] Pack(IReadOnlyList<(string Name, byte[] Container)> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var size = 8;
        var names = new byte[entries.Count][];
        for (var i = 0; i < entries.Count; i++)
        {
            names[i] = Encoding.UTF8.GetBytes(entries[i].Name);
            size += 8 + names[i].Length + entries[i].Container.Length;
        }

        var blob = new byte[size];
        Magic.CopyTo(blob);
        BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(4), (uint)entries.Count);
        var at = 8;
        for (var i = 0; i < entries.Count; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(at), (uint)names[i].Length);
            names[i].CopyTo(blob, at + 4);
            at += 4 + names[i].Length;
            BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(at), (uint)entries[i].Container.Length);
            entries[i].Container.CopyTo(blob, at + 4);
            at += 4 + entries[i].Container.Length;
        }

        return blob;
    }

    /// <summary>Reads a module blob. False, with the reason in <paramref name="error"/>, when it is not one.</summary>
    public static bool TryUnpack(ReadOnlySpan<byte> blob, out Dictionary<string, byte[]> entries, out string error)
    {
        entries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        if (blob.Length < 8 || !blob[..4].SequenceEqual(Magic))
        {
            error = "The blob is not a DXIL module pack (it does not start with DNGX).";
            return false;
        }

        var count = BinaryPrimitives.ReadUInt32LittleEndian(blob[4..]);
        var at = 8;
        for (uint i = 0; i < count; i++)
        {
            if (!ReadPart(blob, ref at, out var name) || !ReadPart(blob, ref at, out var container))
            {
                error = "The DXIL module pack is truncated.";
                entries.Clear();
                return false;
            }

            entries[Encoding.UTF8.GetString(name)] = container.ToArray();
        }

        error = string.Empty;
        return true;
    }

    private static bool ReadPart(ReadOnlySpan<byte> blob, ref int at, out ReadOnlySpan<byte> part)
    {
        part = default;
        if (at + 4 > blob.Length)
        {
            return false;
        }

        var length = BinaryPrimitives.ReadUInt32LittleEndian(blob[at..]);
        if (length > (uint)(blob.Length - at - 4))
        {
            return false;
        }

        part = blob.Slice(at + 4, (int)length);
        at += 4 + (int)length;
        return true;
    }
}
