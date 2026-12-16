using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DotNetGE.Content.Build;

/// <summary>An sfnt font as its tables: read from a font file or one face of a collection, changed, and written back as a standalone font.</summary>
internal sealed class SfntFont
{
    private SfntFont(uint version, SortedDictionary<uint, byte[]> tables)
    {
        Version = version;
        Tables = tables;
    }

    internal uint Version { get; }

    internal SortedDictionary<uint, byte[]> Tables { get; }

    internal static uint Tag(string name) => ((uint)name[0] << 24) | ((uint)name[1] << 16) | ((uint)name[2] << 8) | name[3];

    internal static int U16(byte[] d, int p) => p >= 0 && p + 1 < d.Length ? (d[p] << 8) | d[p + 1] : 0;

    internal static int I16(byte[] d, int p) => (short)U16(d, p);

    internal static uint U32(byte[] d, int p) => p >= 0 && p + 3 < d.Length ? ((uint)d[p] << 24) | ((uint)d[p + 1] << 16) | ((uint)d[p + 2] << 8) | d[p + 3] : 0;

    /// <summary>The offsets of the fonts in <paramref name="data"/>: one for a single font, one for each face of a collection.</summary>
    internal static List<int> FontOffsets(byte[] data, out bool collection)
    {
        var offsets = new List<int>();
        collection = U32(data, 0) == Tag("ttcf");
        if (!collection)
        {
            offsets.Add(0);
            return offsets;
        }

        var count = (int)Math.Min(U32(data, 8), 4096u);
        for (var i = 0; i < count; i++)
        {
            var offset = (int)U32(data, 12 + i * 4);
            if (offset <= 0 || offset + 12 > data.Length)
            {
                throw new FormatException("The font collection lists a face outside the file.");
            }

            offsets.Add(offset);
        }

        return offsets;
    }

    internal static SfntFont Read(byte[] data, int fontOffset)
    {
        var version = U32(data, fontOffset);
        if (version != 0x00010000 && version != Tag("OTTO") && version != Tag("true"))
        {
            throw new FormatException("The file is not a TrueType or OpenType font.");
        }

        var count = U16(data, fontOffset + 4);
        var tables = new SortedDictionary<uint, byte[]>();
        for (var i = 0; i < count; i++)
        {
            var record = fontOffset + 12 + i * 16;
            var tag = U32(data, record);
            var offset = U32(data, record + 8);
            var length = U32(data, record + 12);
            if ((long)offset + length > data.Length)
            {
                throw new FormatException("The font's '" + Encoding.ASCII.GetString(new[] { (byte)(tag >> 24), (byte)(tag >> 16), (byte)(tag >> 8), (byte)tag }) + "' table runs past the end of the file.");
            }

            var table = new byte[length];
            Array.Copy(data, (int)offset, table, 0, (int)length);
            tables[tag] = table;
        }

        return new SfntFont(version, tables);
    }

    /// <summary>The PostScript name of a font (name ID 6), or null when it has none.</summary>
    internal string? PostScriptName()
    {
        if (!Tables.TryGetValue(Tag("name"), out var name))
        {
            return null;
        }

        var count = U16(name, 2);
        var strings = U16(name, 4);
        for (var i = 0; i < count; i++)
        {
            var record = 6 + i * 12;
            if (U16(name, record + 6) != 6)
            {
                continue;
            }

            var platform = U16(name, record);
            var length = U16(name, record + 8);
            var offset = strings + U16(name, record + 10);
            if (offset < 0 || offset + length > name.Length)
            {
                continue;
            }

            return platform == 1 ? Encoding.ASCII.GetString(name, offset, length) : Encoding.BigEndianUnicode.GetString(name, offset, length);
        }

        return null;
    }

    internal byte[] Write()
    {
        var count = Tables.Count;
        var entrySelector = 0;
        while ((1 << (entrySelector + 1)) <= count)
        {
            entrySelector++;
        }

        var searchRange = 16 * (1 << entrySelector);
        using var stream = new MemoryStream();
        var offsets = new Dictionary<uint, int>();
        var position = 12 + 16 * count;
        foreach (var pair in Tables)
        {
            offsets[pair.Key] = position;
            position += (pair.Value.Length + 3) & ~3;
        }

        // The head table's own checksum is taken with its checkSumAdjustment zeroed, and the adjustment is then set from the whole file's sum.
        var headTag = Tag("head");
        if (Tables.TryGetValue(headTag, out var head) && head.Length >= 12)
        {
            head[8] = head[9] = head[10] = head[11] = 0;
        }

        Put32(stream, Version);
        Put16(stream, count);
        Put16(stream, searchRange);
        Put16(stream, entrySelector);
        Put16(stream, count * 16 - searchRange);
        foreach (var pair in Tables)
        {
            Put32(stream, pair.Key);
            Put32(stream, Checksum(pair.Value));
            Put32(stream, (uint)offsets[pair.Key]);
            Put32(stream, (uint)pair.Value.Length);
        }

        foreach (var pair in Tables)
        {
            stream.Write(pair.Value, 0, pair.Value.Length);
            for (var pad = pair.Value.Length; (pad & 3) != 0; pad++)
            {
                stream.WriteByte(0);
            }
        }

        var bytes = stream.ToArray();
        if (head is not null && head.Length >= 12)
        {
            var adjustment = unchecked(0xB1B0AFBAu - Checksum(bytes));
            var at = offsets[headTag] + 8;
            bytes[at] = (byte)(adjustment >> 24);
            bytes[at + 1] = (byte)(adjustment >> 16);
            bytes[at + 2] = (byte)(adjustment >> 8);
            bytes[at + 3] = (byte)adjustment;
        }

        return bytes;
    }

    internal static uint Checksum(byte[] data)
    {
        uint sum = 0;
        for (var i = 0; i < data.Length; i += 4)
        {
            uint word = 0;
            for (var k = 0; k < 4; k++)
            {
                word = (word << 8) | (i + k < data.Length ? data[i + k] : (uint)0);
            }

            sum = unchecked(sum + word);
        }

        return sum;
    }

    internal static void Put16(Stream stream, int value)
    {
        stream.WriteByte((byte)(value >> 8));
        stream.WriteByte((byte)value);
    }

    internal static void Put32(Stream stream, uint value)
    {
        stream.WriteByte((byte)(value >> 24));
        stream.WriteByte((byte)(value >> 16));
        stream.WriteByte((byte)(value >> 8));
        stream.WriteByte((byte)value);
    }
}

/// <summary>
/// Coverage-based subsetting of TrueType-outline fonts (ADR 0024). The glyph ids stay as they are, which keeps every GSUB, GPOS and GDEF table valid without
/// rewriting them: the outlines of glyphs the coverage does not reach are emptied, and the character map is cut to the coverage. A glyph stays when a covered
/// character maps to it, when a composite glyph uses it, or when a substitution of GSUB (any feature, any script) can produce it from glyphs that stay, so ligatures,
/// alternates and contextual forms of covered text still draw. Fonts with CFF outlines are not subset and bake whole.
/// </summary>
internal static class FontSubsetter
{
    /// <summary>Subsets <paramref name="font"/> to <paramref name="settings"/>; false when the font has no TrueType outlines and so was left as it is.</summary>
    internal static bool Subset(SfntFont font, FontImportSettings settings)
    {
        var tables = font.Tables;
        if (!tables.TryGetValue(SfntFont.Tag("glyf"), out var glyf)
            || !tables.TryGetValue(SfntFont.Tag("loca"), out var loca)
            || !tables.TryGetValue(SfntFont.Tag("cmap"), out var cmap)
            || !tables.TryGetValue(SfntFont.Tag("head"), out var head)
            || !tables.TryGetValue(SfntFont.Tag("maxp"), out var maxp))
        {
            return false;
        }

        var glyphCount = SfntFont.U16(maxp, 4);
        var longLoca = SfntFont.I16(head, 50) != 0;
        var offsets = ReadLoca(loca, glyphCount, longLoca, glyf.Length);

        var pairs = ReadCmap(cmap);
        var kept = new List<KeyValuePair<int, int>>();
        var retained = new bool[glyphCount];
        retained[0] = true;
        foreach (var pair in pairs)
        {
            if (pair.Value > 0 && pair.Value < glyphCount && pair.Key != 0xFFFF && settings.Covers(pair.Key))
            {
                kept.Add(pair);
                retained[pair.Value] = true;
            }
        }

        tables.TryGetValue(SfntFont.Tag("GSUB"), out var gsub);
        var scanned = new bool[glyphCount];
        for (var changed = true; changed;)
        {
            changed = false;
            for (var g = 0; g < glyphCount; g++)
            {
                if (retained[g] && !scanned[g])
                {
                    scanned[g] = true;
                    changed |= AddComponents(glyf, offsets, g, retained);
                }
            }

            if (gsub is not null)
            {
                changed |= CloseOverGsub(gsub, retained);
            }
        }

        // Rebuild glyf and loca: a glyph that stays keeps its bytes, any other becomes empty (an empty glyph draws nothing and advances by its hmtx width).
        var align = longLoca ? 4 : 2;
        using var newGlyf = new MemoryStream();
        var newOffsets = new uint[glyphCount + 1];
        for (var g = 0; g < glyphCount; g++)
        {
            newOffsets[g] = (uint)newGlyf.Length;
            if (retained[g])
            {
                newGlyf.Write(glyf, (int)offsets[g], (int)(offsets[g + 1] - offsets[g]));
                while (newGlyf.Length % align != 0)
                {
                    newGlyf.WriteByte(0);
                }
            }
        }

        newOffsets[glyphCount] = (uint)newGlyf.Length;
        using var newLoca = new MemoryStream();
        foreach (var offset in newOffsets)
        {
            if (longLoca)
            {
                SfntFont.Put32(newLoca, offset);
            }
            else
            {
                SfntFont.Put16(newLoca, (int)(offset / 2));
            }
        }

        tables[SfntFont.Tag("glyf")] = newGlyf.ToArray();
        tables[SfntFont.Tag("loca")] = newLoca.ToArray();
        tables[SfntFont.Tag("cmap")] = WriteCmap(kept);

        // A digital signature covers the file as it was, so it no longer holds.
        tables.Remove(SfntFont.Tag("DSIG"));
        return true;
    }

    private static uint[] ReadLoca(byte[] loca, int glyphCount, bool longLoca, int glyfLength)
    {
        var offsets = new uint[glyphCount + 1];
        var entrySize = longLoca ? 4 : 2;
        if (loca.Length < (glyphCount + 1) * entrySize)
        {
            throw new FormatException("The font's loca table is shorter than its glyph count.");
        }

        for (var i = 0; i <= glyphCount; i++)
        {
            offsets[i] = longLoca ? SfntFont.U32(loca, i * 4) : (uint)SfntFont.U16(loca, i * 2) * 2;
            if (offsets[i] > glyfLength || (i > 0 && offsets[i] < offsets[i - 1]))
            {
                throw new FormatException("The font's loca table is damaged: glyph " + i + " starts outside or before the one before it.");
            }
        }

        return offsets;
    }

    /// <summary>The characters the font maps, in code point order, from its best Unicode subtable (format 12, else format 4).</summary>
    private static List<KeyValuePair<int, int>> ReadCmap(byte[] cmap)
    {
        var count = SfntFont.U16(cmap, 2);
        var best = -1;
        var bestRank = -1;
        for (var i = 0; i < count; i++)
        {
            var platform = SfntFont.U16(cmap, 4 + i * 8);
            var encoding = SfntFont.U16(cmap, 6 + i * 8);
            var offset = (int)SfntFont.U32(cmap, 8 + i * 8);
            if (offset <= 0 || offset + 4 > cmap.Length)
            {
                continue;
            }

            var format = SfntFont.U16(cmap, offset);
            var unicode = platform == 0 || (platform == 3 && (encoding == 1 || encoding == 10));
            if (!unicode || (format != 4 && format != 12))
            {
                continue;
            }

            var rank = format == 12 ? 2 : 1;
            if (rank > bestRank)
            {
                best = offset;
                bestRank = rank;
            }
        }

        var result = new List<KeyValuePair<int, int>>();
        if (best < 0)
        {
            throw new FormatException("The font has no Unicode character map (cmap format 4 or 12), so a coverage cannot be applied to it.");
        }

        if (bestRank == 2)
        {
            var groups = (int)Math.Min(SfntFont.U32(cmap, best + 12), 1_000_000u);
            for (var i = 0; i < groups; i++)
            {
                var at = best + 16 + i * 12;
                var start = SfntFont.U32(cmap, at);
                var end = SfntFont.U32(cmap, at + 4);
                var gid = SfntFont.U32(cmap, at + 8);
                if (end < start || end > 0x10FFFF)
                {
                    continue;
                }

                for (var c = start; c <= end; c++)
                {
                    result.Add(new KeyValuePair<int, int>((int)c, (int)(gid + (c - start))));
                }
            }
        }
        else
        {
            var segments = SfntFont.U16(cmap, best + 6) / 2;
            var ends = best + 14;
            var starts = ends + segments * 2 + 2;
            var deltas = starts + segments * 2;
            var ranges = deltas + segments * 2;
            for (var s = 0; s < segments; s++)
            {
                var start = SfntFont.U16(cmap, starts + s * 2);
                var end = SfntFont.U16(cmap, ends + s * 2);
                var delta = SfntFont.U16(cmap, deltas + s * 2);
                var rangeOffset = SfntFont.U16(cmap, ranges + s * 2);
                for (var c = start; c <= end && c != 0xFFFF; c++)
                {
                    int gid;
                    if (rangeOffset == 0)
                    {
                        gid = (c + delta) & 0xFFFF;
                    }
                    else
                    {
                        var index = SfntFont.U16(cmap, ranges + s * 2 + rangeOffset + (c - start) * 2);
                        gid = index == 0 ? 0 : (index + delta) & 0xFFFF;
                    }

                    if (gid != 0)
                    {
                        result.Add(new KeyValuePair<int, int>(c, gid));
                    }
                }
            }
        }

        result.Sort((a, b) => a.Key.CompareTo(b.Key));
        return result;
    }

    private static byte[] WriteCmap(List<KeyValuePair<int, int>> kept)
    {
        var anyAstral = false;
        foreach (var pair in kept)
        {
            if (pair.Key > 0xFFFF)
            {
                anyAstral = true;
            }
        }

        // Format 4 segments: runs of consecutive characters whose glyph ids are consecutive too, so one delta serves the run.
        var starts = new List<int>();
        var ends = new List<int>();
        var deltas = new List<int>();
        foreach (var pair in kept)
        {
            if (pair.Key > 0xFFFF)
            {
                break;
            }

            var last = ends.Count - 1;
            var delta = (pair.Value - pair.Key) & 0xFFFF;
            if (last >= 0 && ends[last] == pair.Key - 1 && deltas[last] == delta)
            {
                ends[last] = pair.Key;
            }
            else
            {
                starts.Add(pair.Key);
                ends.Add(pair.Key);
                deltas.Add(delta);
            }
        }

        starts.Add(0xFFFF);
        ends.Add(0xFFFF);
        deltas.Add(1);

        var useFormat4 = starts.Count <= 8000;
        var subtable4 = useFormat4 ? WriteFormat4(starts, ends, deltas) : Array.Empty<byte>();
        var subtable12 = anyAstral || !useFormat4 ? WriteFormat12(kept) : Array.Empty<byte>();

        var records = new List<int[]>();
        var headerSize = 4;
        var recordCount = (subtable4.Length > 0 ? 2 : 0) + (subtable12.Length > 0 ? 2 : 0);
        var offset4 = headerSize + recordCount * 8;
        var offset12 = offset4 + subtable4.Length;
        if (subtable4.Length > 0)
        {
            records.Add(new[] { 0, 3, offset4 });
            records.Add(new[] { 3, 1, offset4 });
        }

        if (subtable12.Length > 0)
        {
            records.Add(new[] { 0, 4, offset12 });
            records.Add(new[] { 3, 10, offset12 });
        }

        using var stream = new MemoryStream();
        SfntFont.Put16(stream, 0);
        SfntFont.Put16(stream, records.Count);
        foreach (var record in records)
        {
            SfntFont.Put16(stream, record[0]);
            SfntFont.Put16(stream, record[1]);
            SfntFont.Put32(stream, (uint)record[2]);
        }

        stream.Write(subtable4, 0, subtable4.Length);
        stream.Write(subtable12, 0, subtable12.Length);
        return stream.ToArray();
    }

    private static byte[] WriteFormat4(List<int> starts, List<int> ends, List<int> deltas)
    {
        var segments = starts.Count;
        var log = 0;
        while ((1 << (log + 1)) <= segments)
        {
            log++;
        }

        var searchRange = 2 * (1 << log);
        using var stream = new MemoryStream();
        SfntFont.Put16(stream, 4);
        SfntFont.Put16(stream, 16 + segments * 8);
        SfntFont.Put16(stream, 0);
        SfntFont.Put16(stream, segments * 2);
        SfntFont.Put16(stream, searchRange);
        SfntFont.Put16(stream, log);
        SfntFont.Put16(stream, segments * 2 - searchRange);
        foreach (var end in ends)
        {
            SfntFont.Put16(stream, end);
        }

        SfntFont.Put16(stream, 0);
        foreach (var start in starts)
        {
            SfntFont.Put16(stream, start);
        }

        foreach (var delta in deltas)
        {
            SfntFont.Put16(stream, delta);
        }

        for (var i = 0; i < segments; i++)
        {
            SfntFont.Put16(stream, 0);
        }

        return stream.ToArray();
    }

    private static byte[] WriteFormat12(List<KeyValuePair<int, int>> kept)
    {
        var groups = new List<int[]>();
        foreach (var pair in kept)
        {
            var last = groups.Count - 1;
            if (last >= 0 && groups[last][1] == pair.Key - 1 && groups[last][2] + (groups[last][1] - groups[last][0]) + 1 == pair.Value)
            {
                groups[last][1] = pair.Key;
            }
            else
            {
                groups.Add(new[] { pair.Key, pair.Key, pair.Value });
            }
        }

        using var stream = new MemoryStream();
        SfntFont.Put16(stream, 12);
        SfntFont.Put16(stream, 0);
        SfntFont.Put32(stream, (uint)(16 + groups.Count * 12));
        SfntFont.Put32(stream, 0);
        SfntFont.Put32(stream, (uint)groups.Count);
        foreach (var group in groups)
        {
            SfntFont.Put32(stream, (uint)group[0]);
            SfntFont.Put32(stream, (uint)group[1]);
            SfntFont.Put32(stream, (uint)group[2]);
        }

        return stream.ToArray();
    }

    /// <summary>Marks the components of composite glyph <paramref name="glyph"/>; true when it marked one that was not.</summary>
    private static bool AddComponents(byte[] glyf, uint[] offsets, int glyph, bool[] retained)
    {
        var start = (int)offsets[glyph];
        var end = (int)offsets[glyph + 1];
        if (end - start < 10 || SfntFont.I16(glyf, start) >= 0)
        {
            return false;
        }

        var changed = false;
        var p = start + 10;
        while (p + 4 <= end)
        {
            var flags = SfntFont.U16(glyf, p);
            var component = SfntFont.U16(glyf, p + 2);
            p += 4;
            if (component < retained.Length && !retained[component])
            {
                retained[component] = true;
                changed = true;
            }

            p += (flags & 0x0001) != 0 ? 4 : 2;
            if ((flags & 0x0008) != 0)
            {
                p += 2;
            }
            else if ((flags & 0x0040) != 0)
            {
                p += 4;
            }
            else if ((flags & 0x0080) != 0)
            {
                p += 8;
            }

            if ((flags & 0x0020) == 0)
            {
                break;
            }
        }

        return changed;
    }

    private static bool CloseOverGsub(byte[] gsub, bool[] retained)
    {
        var lookupList = SfntFont.U16(gsub, 8);
        if (lookupList == 0)
        {
            return false;
        }

        var changed = false;
        var count = SfntFont.U16(gsub, lookupList);
        for (var i = 0; i < count; i++)
        {
            var lookup = lookupList + SfntFont.U16(gsub, lookupList + 2 + i * 2);
            var type = SfntFont.U16(gsub, lookup);
            var subtables = SfntFont.U16(gsub, lookup + 4);
            for (var j = 0; j < subtables; j++)
            {
                changed |= Subtable(gsub, lookup + SfntFont.U16(gsub, lookup + 6 + j * 2), type, retained);
            }
        }

        return changed;
    }

    private static bool Subtable(byte[] d, int sub, int type, bool[] retained)
    {
        if (type == 7)
        {
            return SfntFont.U16(d, sub) == 1 && Subtable(d, sub + (int)SfntFont.U32(d, sub + 4), SfntFont.U16(d, sub + 2), retained);
        }

        // Contextual lookups (5, 6) produce nothing themselves: they apply other lookups, which are visited on their own.
        if (type < 1 || type > 8 || type == 5 || type == 6)
        {
            return false;
        }

        var format = SfntFont.U16(d, sub);
        var changed = false;
        bool Add(int glyph)
        {
            if (glyph >= 0 && glyph < retained.Length && !retained[glyph])
            {
                retained[glyph] = true;
                changed = true;
            }

            return true;
        }

        var covered = Coverage(d, sub + SfntFont.U16(d, sub + 2));
        switch (type)
        {
            case 1 when format == 1:
                var delta = SfntFont.I16(d, sub + 4);
                foreach (var entry in covered)
                {
                    if (entry.Key < retained.Length && retained[entry.Key])
                    {
                        Add((entry.Key + delta) & 0xFFFF);
                    }
                }

                break;
            case 1 when format == 2:
                var singles = SfntFont.U16(d, sub + 4);
                foreach (var entry in covered)
                {
                    if (entry.Key < retained.Length && retained[entry.Key] && entry.Value < singles)
                    {
                        Add(SfntFont.U16(d, sub + 6 + entry.Value * 2));
                    }
                }

                break;
            case 2 when format == 1:
            case 3 when format == 1:
                var sets = SfntFont.U16(d, sub + 4);
                foreach (var entry in covered)
                {
                    if (entry.Key < retained.Length && retained[entry.Key] && entry.Value < sets)
                    {
                        var set = sub + SfntFont.U16(d, sub + 6 + entry.Value * 2);
                        var glyphs = SfntFont.U16(d, set);
                        for (var k = 0; k < glyphs; k++)
                        {
                            Add(SfntFont.U16(d, set + 2 + k * 2));
                        }
                    }
                }

                break;
            case 4 when format == 1:
                var ligatureSets = SfntFont.U16(d, sub + 4);
                foreach (var entry in covered)
                {
                    if (entry.Key >= retained.Length || !retained[entry.Key] || entry.Value >= ligatureSets)
                    {
                        continue;
                    }

                    var set = sub + SfntFont.U16(d, sub + 6 + entry.Value * 2);
                    var ligatures = SfntFont.U16(d, set);
                    for (var l = 0; l < ligatures; l++)
                    {
                        var ligature = set + SfntFont.U16(d, set + 2 + l * 2);
                        var components = SfntFont.U16(d, ligature + 2);
                        var all = true;
                        for (var k = 0; k < components - 1 && all; k++)
                        {
                            var component = SfntFont.U16(d, ligature + 4 + k * 2);
                            all = component < retained.Length && retained[component];
                        }

                        if (all)
                        {
                            Add(SfntFont.U16(d, ligature));
                        }
                    }
                }

                break;
            case 8 when format == 1:
                var p = sub + 4;
                p += 2 + SfntFont.U16(d, p) * 2;
                p += 2 + SfntFont.U16(d, p) * 2;
                var substitutes = SfntFont.U16(d, p);
                foreach (var entry in covered)
                {
                    if (entry.Key < retained.Length && retained[entry.Key] && entry.Value < substitutes)
                    {
                        Add(SfntFont.U16(d, p + 2 + entry.Value * 2));
                    }
                }

                break;
        }

        return changed;
    }

    /// <summary>The glyphs of a Coverage table with each one's coverage index.</summary>
    private static List<KeyValuePair<int, int>> Coverage(byte[] d, int at)
    {
        var result = new List<KeyValuePair<int, int>>();
        var format = SfntFont.U16(d, at);
        var count = SfntFont.U16(d, at + 2);
        if (format == 1)
        {
            for (var i = 0; i < count; i++)
            {
                result.Add(new KeyValuePair<int, int>(SfntFont.U16(d, at + 4 + i * 2), i));
            }
        }
        else if (format == 2)
        {
            for (var i = 0; i < count; i++)
            {
                var start = SfntFont.U16(d, at + 4 + i * 6);
                var end = SfntFont.U16(d, at + 6 + i * 6);
                var index = SfntFont.U16(d, at + 8 + i * 6);
                for (var g = start; g <= end; g++)
                {
                    result.Add(new KeyValuePair<int, int>(g, index + g - start));
                }
            }
        }

        return result;
    }
}

/// <summary>
/// The importer of <c>font</c> Assets (ADR 0024): reads a TrueType or OpenType font, or one face of a TrueType collection (<c>noto.ttc#NotoSansJP-Regular</c>,
/// named by its PostScript name), applies the declared coverage and writes a standalone font file the runtime parses as it is. A font with the default coverage
/// is baked byte for byte. WOFF and WOFF2 are not decoded by this build; convert them to TTF or OTF first.
/// </summary>
public sealed class FontImporter : IAssetImporter
{
    private readonly Func<ImportContext, FontImportSettings>? _settings;

    /// <summary>Creates the importer. <paramref name="settings"/> gives each font's import settings (read from its <c>.import</c> sidecar); without it every font bakes whole.</summary>
    public FontImporter(Func<ImportContext, FontImportSettings>? settings = null)
    {
        _settings = settings;
    }

    /// <inheritdoc />
    public string Kind => "font";

    /// <inheritdoc />
    /// <remarks>Raise this whenever the subsetter changes in a way that changes bytes.</remarks>
    public int Version => 1;

    /// <inheritdoc />
    public byte[] Import(ImportContext context)
    {
        if (context is null)
        {
            throw new ArgumentNullException(nameof(context));
        }

        var data = context.Source;
        if (data.Length < 12)
        {
            throw new FormatException("'" + context.Path + "' is too short to be a font.");
        }

        var magic = SfntFont.U32(data, 0);
        if (magic == SfntFont.Tag("wOFF") || magic == SfntFont.Tag("wOF2"))
        {
            throw new FormatException("'" + context.Path + "' is a WOFF font; this build reads TTF, OTF and TTC. Convert it to TTF or OTF first.");
        }

        var offsets = SfntFont.FontOffsets(data, out var collection);
        var offset = 0;
        if (collection)
        {
            offset = FindFace(context, data, offsets);
        }
        else if (context.Fragment is not null)
        {
            throw new FormatException("'" + context.Path + "' is not a font collection, so it has no face '" + context.Fragment + "'.");
        }

        var settings = _settings?.Invoke(context) ?? FontImportSettings.Whole;
        if (!collection && settings.IsWhole)
        {
            SfntFont.Read(data, 0);
            return data;
        }

        var font = SfntFont.Read(data, offset);
        var changed = !settings.IsWhole && FontSubsetter.Subset(font, settings);
        if (!collection && !changed)
        {
            return data;
        }

        return font.Write();
    }

    private static int FindFace(ImportContext context, byte[] data, List<int> offsets)
    {
        var names = new List<string>();
        foreach (var offset in offsets)
        {
            var name = SfntFont.Read(data, offset).PostScriptName() ?? "(unnamed)";
            if (context.Fragment is not null && string.Equals(name, context.Fragment, StringComparison.Ordinal))
            {
                return offset;
            }

            names.Add(name);
        }

        if (context.Fragment is null)
        {
            throw new FormatException("'" + context.Path + "' is a font collection; name the face with #, one of: " + string.Join(", ", names) + ".");
        }

        throw new FormatException("'" + context.Path + "' has no face '" + context.Fragment + "'; its faces are: " + string.Join(", ", names) + ".");
    }
}
