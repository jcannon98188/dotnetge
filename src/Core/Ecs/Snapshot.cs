using System;
using System.Buffers.Binary;
using System.IO;

namespace DotNetGE.Ecs;

/// <summary>
/// One World's state as plain bytes (ADR 0004): the Entity slots, every archetype's chunk data and the Text Store slot for slot, so
/// <see cref="World.Restore"/> rebuilds a World whose Component bytes keep their Entity and text handle values with no fix-up. It is an in-session and
/// Hot Reload tool, never a save format: it is session-local, only the build that wrote it reads it, and the format may change in any release
/// (ADR 0030 matches persisted formats strictly). Text Layouts and other derived data are not in it.
/// </summary>
public sealed class Snapshot
{
    internal const uint Magic = 0x53474E44; // "DNGS" read as little-endian bytes
    internal const uint FormatVersion = 1;

    /// <summary>Opens the optional section after the Text Store that holds the World's Resources and in-flight Events; a World with neither has no such section.</summary>
    internal const uint StoreMagic = 0x52455644; // "DVER" read as little-endian bytes

    private readonly byte[] _bytes;

    private Snapshot(byte[] bytes)
    {
        _bytes = bytes;
    }

    /// <summary>The Snapshot as bytes in the engine's own format. Equal Worlds give equal bytes on every platform.</summary>
    public ReadOnlySpan<byte> Bytes => _bytes;

    /// <summary>The number of bytes.</summary>
    public int Length => _bytes.Length;

    /// <summary>Wraps bytes that <see cref="Bytes"/> returned earlier in this session, copying them.</summary>
    /// <exception cref="InvalidDataException">The bytes are not a Snapshot of this format version.</exception>
    public static Snapshot FromBytes(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 8 || BinaryPrimitives.ReadUInt32LittleEndian(bytes) != Magic)
        {
            throw new InvalidDataException("The bytes are not a Snapshot.");
        }

        var version = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(4));
        if (version != FormatVersion)
        {
            throw new InvalidDataException($"The Snapshot has format version {version}; this engine reads version {FormatVersion}. Snapshots are session-local and are not loaded across engine versions.");
        }

        return new Snapshot(bytes.ToArray());
    }

    internal static Snapshot Complete(ByteWriter writer) => new(writer.ToArray());

    internal ByteReader Reader()
    {
        var reader = new ByteReader(_bytes);
        reader.Bytes(8);
        return reader;
    }
}
