using System;
using DotNetGE.Ecs;
using DotNetGE.Hosting;

namespace DotNetGE.Recordings;

/// <summary>
/// The World-hash checkpoint of a Recording (ADR 0020): a 64-bit FNV-1a hash of the bytes of a Snapshot, which equal Worlds share on every platform.
/// It is a fingerprint for catching drift, not a security measure. The hash of a Game covers every World in the order they were added.
/// </summary>
[UnstableApi]
public static class WorldHash
{
    private const ulong Offset = 14695981039346656037UL;
    private const ulong Prime = 1099511628211UL;

    /// <summary>The hash of one World's Snapshot.</summary>
    public static ulong Of(World world)
    {
        ArgumentNullException.ThrowIfNull(world);
        return Add(Offset, world.TakeSnapshot().Bytes);
    }

    /// <summary>The hash of every World of <paramref name="game"/>: each World's Snapshot length and bytes, in the order the Worlds were added.</summary>
    public static ulong Of(Game game)
    {
        ArgumentNullException.ThrowIfNull(game);
        var hash = Offset;
        Span<byte> length = stackalloc byte[4];
        foreach (var world in game.Worlds)
        {
            var bytes = world.TakeSnapshot().Bytes;
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(length, bytes.Length);
            hash = Add(hash, length);
            hash = Add(hash, bytes);
        }

        return hash;
    }

    private static ulong Add(ulong hash, ReadOnlySpan<byte> bytes)
    {
        foreach (var b in bytes)
        {
            hash = (hash ^ b) * Prime;
        }

        return hash;
    }
}
