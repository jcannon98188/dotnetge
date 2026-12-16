using System;

namespace DotNetGE.Ecs;

/// <summary>
/// One fixed-size block of raw memory holding the Entities of one <see cref="Archetype"/> side by side: an Entity column, then one
/// column per non-Tag Component (ADR 0002). It is the one non-generic chunk type, so storage costs no generic instantiation per
/// Component. Rows are dense: every chunk of an archetype is full except the last.
/// </summary>
public sealed unsafe class Chunk
{
    private readonly ulong[] _versions;

    internal Chunk(Archetype archetype, byte* memory, ulong version)
    {
        Archetype = archetype;
        Base = memory;
        _versions = new ulong[archetype.Types.Length];
        Array.Fill(_versions, version);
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

    /// <summary>
    /// The bytes of one row of the column of <paramref name="descriptor"/>: the Component value of the Entity in <paramref name="row"/>, in the layout its
    /// <see cref="ComponentDescriptor.Fields"/> describe. It is for tools that show a value without knowing its type, such as the Debug UI's Entity browser. The span is
    /// valid until the next structural change.
    /// </summary>
    /// <param name="descriptor">The Component.</param>
    /// <param name="row">The row, from 0 up to <see cref="Count"/>.</param>
    /// <exception cref="InvalidOperationException">The archetype has no such Component, or it is a Tag.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="row"/> is not a used row.</exception>
    [UnstableApi]
    public ReadOnlySpan<byte> GetRowBytes(ComponentDescriptor descriptor, int row)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        var offset = Archetype.ColumnOffset(descriptor);
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(row, Count);
        return new ReadOnlySpan<byte>(Base + offset + (row * descriptor.Size), descriptor.Size);
    }

    /// <summary>
    /// The Change Version of the column of <paramref name="descriptor"/> (ADR 0013): the World's version counter when the column was last
    /// possibly written. It is a conservative stamp, so a column can report a version later than its last real write, never earlier.
    /// </summary>
    /// <exception cref="InvalidOperationException">The archetype has no such Component, or it is a Tag.</exception>
    public ulong GetVersion(ComponentDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        _ = Archetype.ColumnOffset(descriptor);
        return _versions[Archetype.IndexOf(descriptor.StableId)];
    }

    /// <summary>The Change Version of the column of Component <typeparamref name="T"/>; see <see cref="GetVersion(ComponentDescriptor)"/>.</summary>
    public ulong GetVersion<T>()
        where T : unmanaged, IComponent => GetVersion(T.Descriptor);

    /// <summary>
    /// The <c>Changed</c> filter (ADR 0013): true when the column of <typeparamref name="T"/> may have been written after version
    /// <paramref name="since"/>. A System passes <see cref="Systems.SystemContext.LastRunVersion"/> to see what changed since it last ran. The filter
    /// is chunk-granular and conservative: it can report a change that did not happen but never misses one.
    /// </summary>
    public bool Changed<T>(ulong since)
        where T : unmanaged, IComponent => GetVersion(T.Descriptor) > since;

    /// <summary>The <c>Changed</c> filter for the Component <paramref name="descriptor"/>; see <see cref="Changed{T}(ulong)"/>.</summary>
    public bool Changed(ComponentDescriptor descriptor, ulong since) => GetVersion(descriptor) > since;

    internal void Bump(int typeIndex, ulong version) => _versions[typeIndex] = version;

    internal void BumpAll(ulong version) => Array.Fill(_versions, version);

    /// <summary>The values of Component <typeparamref name="T"/> in the used rows. The span is valid until the next structural change.</summary>
    /// <exception cref="InvalidOperationException">The archetype has no such Component, or it is a Tag.</exception>
    public Span<T> GetColumn<T>()
        where T : unmanaged, IComponent
    {
        var offset = Archetype.ColumnOffset(T.Descriptor);
        return new Span<T>(Base + offset, Count);
    }
}
