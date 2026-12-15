using System;
using System.Collections.Generic;

namespace DotNetGE.Gui.Layout;

/// <summary>A node's border box in logical pixels, relative to the border box of its layout parent (the nearest ancestor that is not <c>display: contents</c>).</summary>
public readonly struct LayoutRect : IEquatable<LayoutRect>
{
    /// <summary>Creates a rectangle.</summary>
    public LayoutRect(float x, float y, float width, float height)
    {
        X = x;
        Y = y;
        Width = width;
        Height = height;
    }

    /// <summary>The left edge.</summary>
    public float X { get; }

    /// <summary>The top edge.</summary>
    public float Y { get; }

    /// <summary>The width.</summary>
    public float Width { get; }

    /// <summary>The height.</summary>
    public float Height { get; }

    /// <inheritdoc/>
    public bool Equals(LayoutRect other) => X.Equals(other.X) && Y.Equals(other.Y) && Width.Equals(other.Width) && Height.Equals(other.Height);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is LayoutRect other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(X, Y, Width, Height);

    /// <summary>Equality.</summary>
    public static bool operator ==(LayoutRect left, LayoutRect right) => left.Equals(right);

    /// <summary>Inequality.</summary>
    public static bool operator !=(LayoutRect left, LayoutRect right) => !left.Equals(right);

    /// <inheritdoc/>
    public override string ToString() => FormattableString.Invariant($"[{X}, {Y}, {Width}, {Height}]");
}

/// <summary>
/// What a leaf node (text, an image) tells layout about its content, in the way CSS asks a replaced or inline box: its minimum and maximum
/// content widths and its height at a given width. Sizes are content-box logical pixels.
/// </summary>
public interface ILayoutMeasure
{
    /// <summary>The min-content width: the narrowest width the content can take without overflowing.</summary>
    float MinContentWidth { get; }

    /// <summary>The max-content width: the width the content takes when nothing makes it wrap.</summary>
    float MaxContentWidth { get; }

    /// <summary>The content height at the given content width.</summary>
    float HeightForWidth(float width);
}

internal sealed class LayoutNode
{
    public LayoutStyle Style = LayoutStyle.Default;
    public int Parent = -1;
    public int LayoutParent = -1;
    public readonly List<int> Children = new();
    public ILayoutMeasure? Measure;
    public float X;
    public float Y;
    public float W;
    public float H;

    public bool IntrinsicValid;
    public float IntrinsicMin;
    public float IntrinsicMax;

    public readonly List<CacheEntry> Cache = new();
    public bool CommitValid;
    public Constraints CommitKey;
    public LayoutDirection CommitDir;
    public BoxResult CommitResult;

    public void Invalidate()
    {
        IntrinsicValid = false;
        Cache.Clear();
        CommitValid = false;
    }
}

internal readonly record struct CacheEntry(Constraints Key, LayoutDirection Dir, BoxResult Result);

/// <summary>
/// A tree of layout nodes and the flexbox layout over it (ADR 0012, ADR 0020). The supported properties behave as in CSS flexbox, which the
/// differential tests check against headless Chromium. Nodes are plain integer handles; the retained GUI maps its Entities onto them.
/// Layout is incremental: a node whose style, content or children did not change, and whose constraints are the same, is not laid out again.
/// </summary>
public sealed class LayoutTree
{
    private readonly List<LayoutNode> _nodes = new();
    private readonly Stack<int> _free = new();

    /// <summary>The number of box layouts the last <see cref="Compute"/> ran (one per node laid out; a clean subtree adds none).</summary>
    public int LastComputeBoxLayouts { get; private set; }

    /// <summary>Creates a node with the CSS initial style and returns its handle.</summary>
    public int CreateNode()
    {
        var node = new LayoutNode();
        if (_free.Count > 0)
        {
            var id = _free.Pop();
            _nodes[id] = node;
            return id;
        }

        _nodes.Add(node);
        return _nodes.Count - 1;
    }

    /// <summary>Destroys a node and its whole subtree; the handles may be reused.</summary>
    public void DestroyNode(int node)
    {
        var data = Get(node);
        if (data.Parent >= 0)
        {
            RemoveChild(data.Parent, node);
        }

        DestroySubtree(node);
    }

    /// <summary>Sets the style of a node.</summary>
    public void SetStyle(int node, in LayoutStyle style)
    {
        var data = Get(node);
        data.Style = style;
        MarkDirty(node);
    }

    /// <summary>The style of a node.</summary>
    public LayoutStyle GetStyle(int node) => Get(node).Style;

    /// <summary>Attaches a measure to a leaf node, or removes it with null.</summary>
    public void SetMeasure(int node, ILayoutMeasure? measure)
    {
        Get(node).Measure = measure;
        MarkDirty(node);
    }

    /// <summary>Tells layout the content of a leaf changed (its measure now answers differently).</summary>
    public void MarkDirty(int node)
    {
        for (var n = node; n >= 0; n = _nodes[n].Parent)
        {
            _nodes[n].Invalidate();
        }
    }

    /// <summary>Appends a child, moving it from its current parent if it has one.</summary>
    public void AppendChild(int parent, int child) => InsertChild(parent, Get(parent).Children.Count, child);

    /// <summary>Inserts a child at an index among the parent's children, moving it from its current parent if it has one.</summary>
    public void InsertChild(int parent, int index, int child)
    {
        var p = Get(parent);
        var c = Get(child);
        if (parent == child)
        {
            throw new ArgumentException("A node cannot be its own child.", nameof(child));
        }

        for (var a = p.Parent; a >= 0; a = _nodes[a].Parent)
        {
            if (a == child)
            {
                throw new ArgumentException("A node cannot be a child of its own descendant.", nameof(child));
            }
        }

        if (c.Parent >= 0)
        {
            var oldParent = c.Parent;
            RemoveChild(oldParent, child);
            if (oldParent == parent && index > p.Children.Count)
            {
                index = p.Children.Count;
            }
        }

        p.Children.Insert(index, child);
        c.Parent = parent;
        MarkDirty(parent);
    }

    /// <summary>Detaches a child from its parent; the child and its subtree stay alive.</summary>
    public void RemoveChild(int parent, int child)
    {
        var p = Get(parent);
        if (!p.Children.Remove(child))
        {
            throw new ArgumentException("The node is not a child of that parent.", nameof(child));
        }

        Get(child).Parent = -1;
        MarkDirty(parent);
    }

    /// <summary>The parent of a node, or -1.</summary>
    public int GetParent(int node) => Get(node).Parent;

    /// <summary>The number of children of a node.</summary>
    public int GetChildCount(int node) => Get(node).Children.Count;

    /// <summary>The child at an index.</summary>
    public int GetChild(int node, int index) => Get(node).Children[index];

    /// <summary>The border box of a node from the last <see cref="Compute"/>, relative to its layout parent's border box.</summary>
    public LayoutRect GetRect(int node)
    {
        var n = Get(node);
        return new LayoutRect(n.X, n.Y, n.W, n.H);
    }

    /// <summary>
    /// Lays out the tree under <paramref name="root"/> in a containing block of the given size. The root takes its own <c>width</c> and
    /// <c>height</c> when they are set, otherwise the available size; a NaN available height lets the root's height follow its content.
    /// </summary>
    public void Compute(int root, float availableWidth, float availableHeight)
    {
        var data = Get(root);
        var engine = new FlexEngine(this);
        engine.LayoutRoot(root, data, availableWidth, availableHeight);
        LastComputeBoxLayouts = engine.BoxLayouts;
    }

    internal LayoutNode Node(int id) => _nodes[id];

    private LayoutNode Get(int id)
    {
        if ((uint)id >= (uint)_nodes.Count || _nodes[id] is null)
        {
            throw new ArgumentException("Not a node of this tree.", nameof(id));
        }

        return _nodes[id];
    }

    private void DestroySubtree(int node)
    {
        var data = _nodes[node];
        foreach (var child in data.Children.ToArray())
        {
            DestroySubtree(child);
        }

        _nodes[node] = null!;
        _free.Push(node);
    }
}
