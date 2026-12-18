using System;
using System.Collections.Generic;

namespace DotNetGE.Ecs;

/// <summary>
/// The set of Entities that have exactly the same Components, stored together in <see cref="Chunk"/>s. An Entity moves to another
/// archetype when a Component is added or removed (ADR 0002). Component types are kept in stable-id order, so the chunk layout
/// depends only on which Components the archetype has, never on the order they were first used.
/// </summary>
public sealed class Archetype
{
    internal const int ColumnAlignment = 16;
    private readonly ComponentDescriptor[] _types;
    private readonly int[] _columnOffsets;
    private readonly List<Chunk> _chunks = [];

    internal Archetype(int id, ComponentDescriptor[] sortedTypes, int[] worldIndices)
    {
        Id = id;
        _types = sortedTypes;
        WorldIndices = worldIndices;
        _columnOffsets = new int[sortedTypes.Length];
        Capacity = Layout(sortedTypes, _columnOffsets);
    }

    /// <summary>The position of this archetype in <see cref="World.GetArchetype"/>; archetypes are numbered in creation order.</summary>
    public int Id { get; }

    /// <summary>The Component types of this archetype, sorted by stable id.</summary>
    public ReadOnlySpan<ComponentDescriptor> Types => _types;

    /// <summary>The number of Entities stored.</summary>
    public int EntityCount { get; internal set; }

    /// <summary>The number of rows each chunk holds.</summary>
    public int Capacity { get; }

    /// <summary>The number of chunks in use.</summary>
    public int ChunkCount => _chunks.Count;

    /// <summary>The chunk at <paramref name="index"/>.</summary>
    public Chunk GetChunk(int index) => _chunks[index];

    /// <summary>True when the archetype has the Component (or Tag) <paramref name="descriptor"/>.</summary>
    public bool Has(ComponentDescriptor descriptor) => IndexOf(descriptor.StableId) >= 0;

    /// <summary>The world-local component indices of <see cref="Types"/>, in the same order.</summary>
    internal int[] WorldIndices { get; }

    /// <summary>Cache of the archetype reached by adding the Component with each world-local index, filled lazily.</summary>
    internal Archetype?[] AddEdges = [];

    /// <summary>Cache of the archetype reached by removing the Component with each world-local index, filled lazily.</summary>
    internal Archetype?[] RemoveEdges = [];

    /// <summary>The Component this archetype was last asked to add, and where that led: a one-entry cache in front of <see cref="AddEdges"/> so a repeated structural change skips the World's Component lookup.</summary>
    internal ComponentDescriptor? LastAdded;

    internal Archetype? LastAddedTarget;

    /// <summary>The Component this archetype was last asked to remove, and where that led; see <see cref="LastAdded"/>.</summary>
    internal ComponentDescriptor? LastRemoved;

    internal Archetype? LastRemovedTarget;

    internal List<Chunk> Chunks => _chunks;

    /// <summary>The one chunk this archetype emptied last, kept (block zeroed, versions stale) for its next growth to reuse. It is not in <see cref="Chunks"/> and no query, Snapshot or hash sees it.</summary>
    internal Chunk? SpareChunk;

    internal int IndexOf(ulong stableId)
    {
        for (var i = 0; i < _types.Length; i++)
        {
            if (_types[i].StableId == stableId)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>The byte offset of the column of <paramref name="descriptor"/> inside every chunk.</summary>
    internal int ColumnOffset(ComponentDescriptor descriptor)
    {
        var index = IndexOf(descriptor.StableId);
        if (index < 0 || _types[index].IsTag)
        {
            throw new InvalidOperationException(index < 0
                ? $"Archetype {Id} has no {descriptor.Name} column."
                : $"{descriptor.Name} is a Tag and has no column.");
        }

        return _columnOffsets[index];
    }

    internal int ColumnOffsetAt(int typeIndex) => _columnOffsets[typeIndex];

    /// <summary>The rows a chunk holds for an archetype whose Components have the given <paramref name="sizes"/> in bytes (0 for a Tag), in stable-id order. Reload uses it to read a Snapshot written with another layout.</summary>
    internal static int CapacityOf(ReadOnlySpan<int> sizes) => Layout(sizes, new int[sizes.Length]);

    private static int Layout(ComponentDescriptor[] types, int[] offsets)
    {
        var sizes = new int[types.Length];
        for (var i = 0; i < sizes.Length; i++)
        {
            sizes[i] = types[i].Size;
        }

        return Layout(sizes, offsets);
    }

    private static int Layout(ReadOnlySpan<int> sizes, int[] offsets)
    {
        var rowBytes = sizeof(ulong);
        foreach (var size in sizes)
        {
            rowBytes += size;
        }

        var capacity = Chunk.Size / rowBytes;
        while (capacity > 0)
        {
            var end = capacity * sizeof(ulong);
            for (var i = 0; i < sizes.Length; i++)
            {
                if (sizes[i] == 0)
                {
                    offsets[i] = -1;
                    continue;
                }

                end = (end + ColumnAlignment - 1) & ~(ColumnAlignment - 1);
                offsets[i] = end;
                end += capacity * sizes[i];
            }

            if (end <= Chunk.Size)
            {
                return capacity;
            }

            capacity--;
        }

        throw new ArgumentException($"The Components with sizes {string.Join(", ", sizes.ToArray())} together are too large for one {Chunk.Size}-byte chunk row.");
    }
}
