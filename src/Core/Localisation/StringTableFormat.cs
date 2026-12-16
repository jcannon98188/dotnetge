using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DotNetGE.Localisation;

// This file is also compiled into DotNetGE.Content.Build and DotNetGE.Text, so that the baker writes and the runtime reads one byte format. Keep it
// internal and free of APIs newer than netstandard2.0.

/// <summary>
/// The baked form of one String Table in one locale (ADR 0024): the entries sorted by 64-bit key id, each with its MessageFormat 2 message source, so the
/// runtime finds a key by binary search and parses a message only when it is first used. Layout, all little-endian: the magic <c>DNST</c>, a u16 version,
/// the locale and the table name (each a u32 byte count and UTF-8), a u32 entry count, then per entry a u64 id and the message (a u32 byte count and UTF-8).
/// </summary>
internal static class StringTableFormat
{
    internal const ushort Version = 1;

    private static readonly byte[] Magic = { (byte)'D', (byte)'N', (byte)'S', (byte)'T' };

    /// <summary>Writes the baked bytes of a table. The same entries always give the same bytes, whatever order they were given in.</summary>
    /// <exception cref="ArgumentException">Two keys of the table have the same 64-bit id.</exception>
    internal static byte[] Write(string table, string locale, IReadOnlyList<StringsEntry> entries)
    {
        var ids = new ulong[entries.Count];
        var order = new int[entries.Count];
        for (var i = 0; i < ids.Length; i++)
        {
            ids[i] = StringIdentity.Hash(table, entries[i].Key);
            order[i] = i;
        }

        Array.Sort(order, (a, b) => ids[a].CompareTo(ids[b]));
        for (var i = 1; i < order.Length; i++)
        {
            if (ids[order[i]] == ids[order[i - 1]])
            {
                throw new ArgumentException("The keys '" + entries[order[i - 1]].Key + "' and '" + entries[order[i]].Key + "' of the table '" + table + "' have the same 64-bit id; rename one of them.");
            }
        }

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, new UTF8Encoding(false));
        writer.Write(Magic);
        writer.Write(Version);
        WriteString(writer, locale);
        WriteString(writer, table);
        writer.Write((uint)entries.Count);
        foreach (var index in order)
        {
            writer.Write(ids[index]);
            WriteString(writer, entries[index].Message);
        }

        writer.Flush();
        return stream.ToArray();
    }

    /// <summary>Reads the baked bytes of a table.</summary>
    /// <exception cref="InvalidDataException">The bytes are not a String Table of this version, or are cut short or out of order.</exception>
    internal static void Read(byte[] data, out string table, out string locale, out ulong[] ids, out string[] messages)
    {
        if (data.Length < 6 || data[0] != Magic[0] || data[1] != Magic[1] || data[2] != Magic[2] || data[3] != Magic[3])
        {
            throw new InvalidDataException("The bytes are not a baked String Table (the DNST marker is missing).");
        }

        var version = (ushort)(data[4] | (data[5] << 8));
        if (version != Version)
        {
            throw new InvalidDataException("The baked String Table is version " + version + "; this engine reads version " + Version + ".");
        }

        var position = 6;
        locale = ReadString(data, ref position);
        table = ReadString(data, ref position);
        var count = ReadU32(data, ref position);

        // An entry is at least 12 bytes, so a count the remaining bytes cannot hold is damage, not a request for a huge array.
        if (count > (uint)((data.Length - position) / 12))
        {
            throw new InvalidDataException("The baked String Table is cut short: it declares " + count + " entries.");
        }

        ids = new ulong[count];
        messages = new string[count];
        for (var i = 0; i < ids.Length; i++)
        {
            ids[i] = ReadU64(data, ref position);
            messages[i] = ReadString(data, ref position);
            if (i > 0 && ids[i] <= ids[i - 1])
            {
                throw new InvalidDataException("The baked String Table is damaged: its entries are not in key id order.");
            }
        }

        if (position != data.Length)
        {
            throw new InvalidDataException("The baked String Table has " + (data.Length - position) + " unexpected bytes after its last entry.");
        }
    }

    private static void WriteString(BinaryWriter writer, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        writer.Write((uint)bytes.Length);
        writer.Write(bytes);
    }

    private static string ReadString(byte[] data, ref int position)
    {
        var length = ReadU32(data, ref position);
        if (length > (uint)(data.Length - position))
        {
            throw new InvalidDataException("The baked String Table is cut short in the middle of a string.");
        }

        var value = Encoding.UTF8.GetString(data, position, (int)length);
        position += (int)length;
        return value;
    }

    private static uint ReadU32(byte[] data, ref int position)
    {
        if (data.Length - position < 4)
        {
            throw new InvalidDataException("The baked String Table is cut short.");
        }

        var value = (uint)(data[position] | (data[position + 1] << 8) | (data[position + 2] << 16) | (data[position + 3] << 24));
        position += 4;
        return value;
    }

    private static ulong ReadU64(byte[] data, ref int position)
    {
        var low = ReadU32(data, ref position);
        var high = ReadU32(data, ref position);
        return low | ((ulong)high << 32);
    }
}
