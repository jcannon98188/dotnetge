using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DotNetGE.Assets;

// This file is also compiled into DotNetGE.Content.Build (the baker writes what the runtime reads). Keep it internal and free of APIs newer than netstandard2.0.

/// <summary>
/// The byte layout of Content Packs and their manifest (ADR 0017). Everything is little-endian.
/// A pack is a 32-byte header, an index and the Assets, each aligned to 16 bytes and individually readable by byte range:
/// <code>
/// header   magic "DNGEPACK" (8) | format version u32 | pack number u32 | build id u64 | entry count u32 | index length u32
/// index    kind count u32 | kinds (u32 length + UTF-8)... | entries... where an entry is
///          asset id u64 | offset u64 | stored length u32 | raw length u32 | kind index u32 | codec u32 | dependency count u32 | dependency ids u64...
/// </code>
/// The manifest names the packs of one Target Profile and the Asset Sets, so a loader can mount a profile from one small read plus one range read per pack:
/// <code>
/// magic "DNGEMNFT" (8) | format version u32 | build id u64 | profile string | engine version string | pack count u32
/// packs    name string | header and index length u32 ...
/// sets     set count u32 | set id u64 | name string | member count u32 | member ids u64 ...
/// </code>
/// A string is a u32 byte count and UTF-8 bytes. The compression codec, block size and pack splitting are open in ADR 0017: the codec field is
/// reserved and only <see cref="CodecNone"/> is defined.
/// </summary>
internal static class ContentPackFormat
{
    internal const uint FormatVersion = 1;
    internal const int HeaderLength = 32;
    internal const int Alignment = 16;
    internal const uint CodecNone = 0;
    internal const string DefaultManifestName = "content.manifest";

    private static readonly byte[] PackMagic = Encoding.ASCII.GetBytes("DNGEPACK");
    private static readonly byte[] ManifestMagic = Encoding.ASCII.GetBytes("DNGEMNFT");

    internal sealed class Item
    {
        public Item(ulong id, string kind, byte[] data, IReadOnlyList<ulong> dependencies)
        {
            Id = id;
            Kind = kind;
            Data = data;
            Dependencies = dependencies;
        }

        public ulong Id { get; }

        public string Kind { get; }

        public byte[] Data { get; }

        public IReadOnlyList<ulong> Dependencies { get; }
    }

    internal sealed class Entry
    {
        public ulong Id { get; set; }

        public long Offset { get; set; }

        public int StoredLength { get; set; }

        public int RawLength { get; set; }

        public string Kind { get; set; } = string.Empty;

        public uint Codec { get; set; }

        public ulong[] Dependencies { get; set; } = Array.Empty<ulong>();
    }

    internal sealed class PackHeader
    {
        public int PackNumber { get; set; }

        public ulong BuildId { get; set; }

        public int EntryCount { get; set; }

        public int IndexLength { get; set; }
    }

    internal sealed class ManifestPack
    {
        public ManifestPack(string name, int headAndIndexLength)
        {
            Name = name;
            HeadAndIndexLength = headAndIndexLength;
        }

        public string Name { get; }

        public int HeadAndIndexLength { get; }
    }

    internal sealed class ManifestSet
    {
        public ManifestSet(ulong id, string name, IReadOnlyList<ulong> members)
        {
            Id = id;
            Name = name;
            Members = members;
        }

        public ulong Id { get; }

        public string Name { get; }

        public IReadOnlyList<ulong> Members { get; }
    }

    internal sealed class Manifest
    {
        public ulong BuildId { get; set; }

        public string Profile { get; set; } = string.Empty;

        public string EngineVersion { get; set; } = string.Empty;

        public List<ManifestPack> Packs { get; } = new List<ManifestPack>();

        public List<ManifestSet> Sets { get; } = new List<ManifestSet>();
    }

    /// <summary>Raised when bytes are not a valid pack or manifest of the format this build reads.</summary>
    internal sealed class FormatException : Exception
    {
        public FormatException(string message, bool unsupportedVersion = false)
            : base(message)
        {
            UnsupportedVersion = unsupportedVersion;
        }

        public bool UnsupportedVersion { get; }
    }

    /// <summary>Writes a pack holding <paramref name="items"/>, sorted by id so the same Assets always give the same bytes.</summary>
    internal static byte[] WritePack(ulong buildId, int packNumber, IEnumerable<Item> items)
    {
        var sorted = new List<Item>(items);
        sorted.Sort((a, b) => a.Id.CompareTo(b.Id));
        for (var i = 1; i < sorted.Count; i++)
        {
            if (sorted[i].Id == sorted[i - 1].Id)
            {
                throw new ArgumentException("Asset id 0x" + sorted[i].Id.ToString("x16") + " is in the pack twice.");
            }
        }

        var kinds = new List<string>();
        var kindIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var item in sorted)
        {
            if (!kindIndex.ContainsKey(item.Kind))
            {
                kindIndex[item.Kind] = kinds.Count;
                kinds.Add(item.Kind);
            }
        }

        var indexLength = 4;
        foreach (var kind in kinds)
        {
            indexLength += 4 + Encoding.UTF8.GetByteCount(kind);
        }

        foreach (var item in sorted)
        {
            indexLength += 8 + 8 + 4 + 4 + 4 + 4 + 4 + (8 * item.Dependencies.Count);
        }

        var cursor = Align(HeaderLength + (long)indexLength);
        var offsets = new long[sorted.Count];
        for (var i = 0; i < sorted.Count; i++)
        {
            offsets[i] = cursor;
            cursor = Align(cursor + sorted[i].Data.Length);
        }

        using (var stream = new MemoryStream())
        {
            var writer = new Writer(stream);
            stream.Write(PackMagic, 0, PackMagic.Length);
            writer.U32(FormatVersion);
            writer.U32((uint)packNumber);
            writer.U64(buildId);
            writer.U32((uint)sorted.Count);
            writer.U32((uint)indexLength);

            writer.U32((uint)kinds.Count);
            foreach (var kind in kinds)
            {
                writer.Str(kind);
            }

            for (var i = 0; i < sorted.Count; i++)
            {
                var item = sorted[i];
                writer.U64(item.Id);
                writer.U64((ulong)offsets[i]);
                writer.U32((uint)item.Data.Length);
                writer.U32((uint)item.Data.Length);
                writer.U32((uint)kindIndex[item.Kind]);
                writer.U32(CodecNone);
                writer.U32((uint)item.Dependencies.Count);
                foreach (var dependency in item.Dependencies)
                {
                    writer.U64(dependency);
                }
            }

            for (var i = 0; i < sorted.Count; i++)
            {
                writer.PadTo(offsets[i]);
                stream.Write(sorted[i].Data, 0, sorted[i].Data.Length);
            }

            return stream.ToArray();
        }
    }

    /// <summary>The number of leading bytes of a pack that hold its header and index: what a loader reads to learn what the pack contains.</summary>
    internal static int HeadAndIndexLength(byte[] pack) => HeaderLength + ParseHeader(pack).IndexLength;

    internal static PackHeader ParseHeader(byte[] data)
    {
        if (data.Length < HeaderLength)
        {
            throw new FormatException("the pack is shorter than its header");
        }

        for (var i = 0; i < PackMagic.Length; i++)
        {
            if (data[i] != PackMagic[i])
            {
                throw new FormatException("the file is not a Content Pack");
            }
        }

        var reader = new Reader(data, PackMagic.Length);
        var version = reader.U32();
        if (version != FormatVersion)
        {
            throw new FormatException("the pack has format version " + version + " and this build reads " + FormatVersion, unsupportedVersion: true);
        }

        return new PackHeader
        {
            PackNumber = (int)reader.U32(),
            BuildId = reader.U64(),
            EntryCount = (int)reader.U32(),
            IndexLength = (int)reader.U32(),
        };
    }

    /// <summary>Parses the index that follows the header; <paramref name="data"/> holds at least <see cref="HeaderLength"/> plus the header's index length bytes.</summary>
    internal static Entry[] ParseIndex(byte[] data, PackHeader header)
    {
        if (data.Length < HeaderLength + header.IndexLength)
        {
            throw new FormatException("the pack index is truncated");
        }

        var reader = new Reader(data, HeaderLength);
        var kinds = new string[reader.Count()];
        for (var i = 0; i < kinds.Length; i++)
        {
            kinds[i] = reader.Str();
        }

        var entries = new Entry[header.EntryCount];
        for (var i = 0; i < entries.Length; i++)
        {
            var entry = new Entry
            {
                Id = reader.U64(),
                Offset = (long)reader.U64(),
                StoredLength = (int)reader.U32(),
                RawLength = (int)reader.U32(),
            };
            var kind = reader.U32();
            if (kind >= kinds.Length)
            {
                throw new FormatException("an index entry names a kind that does not exist");
            }

            entry.Kind = kinds[kind];
            entry.Codec = reader.U32();
            var dependencies = new ulong[reader.Count()];
            for (var d = 0; d < dependencies.Length; d++)
            {
                dependencies[d] = reader.U64();
            }

            entry.Dependencies = dependencies;
            entries[i] = entry;
        }

        return entries;
    }

    internal static byte[] WriteManifest(Manifest manifest)
    {
        using (var stream = new MemoryStream())
        {
            var writer = new Writer(stream);
            stream.Write(ManifestMagic, 0, ManifestMagic.Length);
            writer.U32(FormatVersion);
            writer.U64(manifest.BuildId);
            writer.Str(manifest.Profile);
            writer.Str(manifest.EngineVersion);
            writer.U32((uint)manifest.Packs.Count);
            foreach (var pack in manifest.Packs)
            {
                writer.Str(pack.Name);
                writer.U32((uint)pack.HeadAndIndexLength);
            }

            writer.U32((uint)manifest.Sets.Count);
            foreach (var set in manifest.Sets)
            {
                writer.U64(set.Id);
                writer.Str(set.Name);
                writer.U32((uint)set.Members.Count);
                foreach (var member in set.Members)
                {
                    writer.U64(member);
                }
            }

            return stream.ToArray();
        }
    }

    internal static Manifest ParseManifest(byte[] data)
    {
        if (data.Length < ManifestMagic.Length + 4)
        {
            throw new FormatException("the manifest is too short");
        }

        for (var i = 0; i < ManifestMagic.Length; i++)
        {
            if (data[i] != ManifestMagic[i])
            {
                throw new FormatException("the file is not a Content Pack manifest");
            }
        }

        var reader = new Reader(data, ManifestMagic.Length);
        var version = reader.U32();
        if (version != FormatVersion)
        {
            throw new FormatException("the manifest has format version " + version + " and this build reads " + FormatVersion, unsupportedVersion: true);
        }

        var manifest = new Manifest { BuildId = reader.U64(), Profile = reader.Str(), EngineVersion = reader.Str() };
        var packs = reader.Count();
        for (var i = 0; i < packs; i++)
        {
            manifest.Packs.Add(new ManifestPack(reader.Str(), (int)reader.U32()));
        }

        var sets = reader.Count();
        for (var i = 0; i < sets; i++)
        {
            var id = reader.U64();
            var name = reader.Str();
            var members = new ulong[reader.Count()];
            for (var m = 0; m < members.Length; m++)
            {
                members[m] = reader.U64();
            }

            manifest.Sets.Add(new ManifestSet(id, name, members));
        }

        return manifest;
    }

    private static long Align(long value) => (value + Alignment - 1) / Alignment * Alignment;

    private sealed class Writer
    {
        private readonly MemoryStream _stream;

        public Writer(MemoryStream stream)
        {
            _stream = stream;
        }

        public void U32(uint value)
        {
            for (var i = 0; i < 4; i++)
            {
                _stream.WriteByte((byte)(value >> (8 * i)));
            }
        }

        public void U64(ulong value)
        {
            for (var i = 0; i < 8; i++)
            {
                _stream.WriteByte((byte)(value >> (8 * i)));
            }
        }

        public void Str(string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            U32((uint)bytes.Length);
            _stream.Write(bytes, 0, bytes.Length);
        }

        public void PadTo(long position)
        {
            while (_stream.Position < position)
            {
                _stream.WriteByte(0);
            }
        }
    }

    private sealed class Reader
    {
        private readonly byte[] _data;
        private int _position;

        public Reader(byte[] data, int position)
        {
            _data = data;
            _position = position;
        }

        public uint U32()
        {
            Need(4);
            var value = (uint)(_data[_position] | (_data[_position + 1] << 8) | (_data[_position + 2] << 16) | (_data[_position + 3] << 24));
            _position += 4;
            return value;
        }

        public ulong U64()
        {
            var low = U32();
            var high = U32();
            return low | ((ulong)high << 32);
        }

        /// <summary>A count that must fit in what is left of the data, so a corrupt count cannot allocate gigabytes.</summary>
        public int Count()
        {
            var count = U32();
            if (count > (uint)(_data.Length - _position))
            {
                throw new FormatException("a count runs past the end of the data");
            }

            return (int)count;
        }

        public string Str()
        {
            var length = Count();
            var value = Encoding.UTF8.GetString(_data, _position, length);
            _position += length;
            return value;
        }

        private void Need(int count)
        {
            if (_data.Length - _position < count)
            {
                throw new FormatException("the data ends early");
            }
        }
    }
}
