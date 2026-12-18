using System;

namespace Stress2D;

/// <summary>What <see cref="DrawItem.Kind"/> says a drawn thing is.</summary>
public static class DrawKind
{
    /// <summary>A sprite of the swarm; <see cref="DrawItem.Frame"/> is its flipbook frame.</summary>
    public const int Swarmer = 0;

    /// <summary>A ball of the physics pile; <see cref="DrawItem.Frame"/> is its tint.</summary>
    public const int Ball = 1;
}

/// <summary>One thing to draw: where it is, what it is and which image or tint it shows. The Game reports these and holds no renderer; the Presentation turns them into sprites.</summary>
public struct DrawItem
{
    /// <summary>The centre in world units.</summary>
    public float X;

    /// <summary>The centre in world units.</summary>
    public float Y;

    /// <summary>One of <see cref="DrawKind"/>.</summary>
    public int Kind;

    /// <summary>The flipbook frame of a swarmer, the tint of a ball.</summary>
    public int Frame;
}

/// <summary>
/// A list of <see cref="DrawItem"/>s that a Launcher keeps and the host refills every frame (<see cref="StressHost.Fill"/>): it grows by doubling when a step adds to the World and never shrinks, so a frame
/// of a step that has stopped adding allocates nothing.
/// </summary>
public sealed class DrawList
{
    private DrawItem[] _items;

    /// <summary>Makes a list with room for <paramref name="capacity"/> items.</summary>
    public DrawList(int capacity = 1024)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _items = new DrawItem[capacity];
    }

    /// <summary>How many items there are.</summary>
    public int Count { get; private set; }

    /// <summary>The items, in the order the World holds them.</summary>
    public ReadOnlySpan<DrawItem> Items => new(_items, 0, Count);

    /// <summary>Empties the list; its storage stays.</summary>
    public void Clear() => Count = 0;

    /// <summary>Makes room for <paramref name="extra"/> more items and returns the span to write them in; <see cref="Commit"/> says how many were written.</summary>
    public Span<DrawItem> Reserve(int extra)
    {
        if (Count + extra > _items.Length)
        {
            Array.Resize(ref _items, Math.Max(_items.Length * 2, Count + extra));
        }

        return new Span<DrawItem>(_items, Count, extra);
    }

    /// <summary>Counts <paramref name="written"/> items of the last <see cref="Reserve"/> as part of the list.</summary>
    public void Commit(int written) => Count += written;
}
