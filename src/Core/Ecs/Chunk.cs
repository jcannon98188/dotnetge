using System;

namespace DotNetGE.Ecs;

/// <summary>
/// One fixed-size block of raw memory holding the Entities of one <see cref="Archetype"/> side by side: an Entity column, then one
/// column per non-Tag Component (ADR 0002). It is the one non-generic chunk type, so storage costs no generic instantiation per
/// Component. Rows are dense: every chunk of an archetype is full except the last.
/// </summary>
public sealed unsafe class Chunk
{
    internal Chunk(Archetype archetype, byte* memory)
    {
        Archetype = archetype;
        Base = memory;
    }

    /// <summary>The size in bytes of every chunk.</summary>
    public const int Size = 16 * 1024;

    /// <summary>The archetype whose Entities this chunk holds.</summary>
    public Archetype Archetype { get; }

    internal byte* Base { get; }

    /// <summary>The number of rows in use.</summary>
    public int Count { get; internal set; }

    /// <summary>The number of rows this chunk can hold.</summary>
    public int Capacity => Archetype.Capacity;

    /// <summary>The Entity in each used row.</summary>
    public ReadOnlySpan<Entity> Entities => new(Base, Count);

    /// <summary>The whole chunk block as bytes, unused rows included (they are kept zeroed), so a snapshot or a test can compare or copy it.</summary>
    public ReadOnlySpan<byte> Memory => new(Base, Size);

    /// <summary>The values of Component <typeparamref name="T"/> in the used rows. The span is valid until the next structural change.</summary>
    /// <exception cref="InvalidOperationException">The archetype has no such Component, or it is a Tag.</exception>
    public Span<T> GetColumn<T>()
        where T : unmanaged, IComponent
    {
        var offset = Archetype.ColumnOffset(T.Descriptor);
        return new Span<T>(Base + offset, Count);
    }
}
