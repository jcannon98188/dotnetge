using System;
using System.Collections.Generic;

namespace DotNetGE.Gui.Layout;

/// <summary>How an axis of a box is sized by whoever lays it out.</summary>
internal enum SizeMode : byte
{
    /// <summary>The border-box size is exactly the given value and counts as definite for percentages of descendants.</summary>
    Definite,

    /// <summary>The border-box size is exactly the given value but is not definite: percentage heights of descendants behave as auto.</summary>
    Forced,

    /// <summary>The size follows the content, up to the given available border-box size (CSS fit-content). A NaN available size is max-content.</summary>
    Fit,

    /// <summary>The size is the max-content size.</summary>
    Max,

    /// <summary>The size is the content size alone: like <see cref="Max"/> but the box's own min-height and max-height do not clamp it (a flex base size).</summary>
    Content,
}

/// <summary>What a parent tells a child box: how each axis is sized and the percentage bases the child resolves its own padding and sizes against.</summary>
internal readonly record struct Constraints(SizeMode WMode, float W, SizeMode HMode, float H, float PctW, float PctH);

/// <summary>The result of laying out a box: its border-box size and its first baseline measured down from its border-box top.</summary>
internal readonly record struct BoxResult(float W, float H, float Baseline, bool Escapes);

/// <summary>The padding plus border on each edge.</summary>
internal struct EdgeSizes
{
    public float L;
    public float T;
    public float R;
    public float B;

    public readonly float H => L + R;

    public readonly float V => T + B;
}

/// <summary>Absolute descendants whose containing block is the node that owns the frame.</summary>
internal sealed class AbsFrame
{
    public readonly List<PendingAbsolute> Pending = new();
}

/// <summary>The alignment that gives an absolutely positioned child its static position, as the sole flex item of its parent.</summary>
internal enum StaticAlign : byte
{
    Start,
    Center,
    End,
}

internal readonly record struct PendingAbsolute(
    int Child,
    int Parent,
    float ContentLeft,
    float ContentTop,
    float ContentWidth,
    float ContentHeight,
    StaticAlign Horizontal,
    StaticAlign Vertical,
    bool ParentRtl);

/// <summary>
/// The flexbox layout algorithm: CSS Flexbox Level 1 section 9, the intrinsic sizing of CSS Sizing 3 as Chromium implements it, absolute
/// positioning (CSS Positioned Layout 3) and relative offsets. One engine runs one <see cref="LayoutTree.Compute"/>.
/// </summary>
internal sealed partial class FlexEngine
{
    private const float Eps = 1e-3f;

    private readonly LayoutTree _tree;

    public FlexEngine(LayoutTree tree)
    {
        _tree = tree;
    }

    /// <summary>The number of boxes laid out (a cache hit is not one).</summary>
    public int BoxLayouts { get; private set; }

    public void LayoutRoot(int root, LayoutNode node, float availableWidth, float availableHeight)
    {
        var st = node.Style;
        var pb = PaddingBorder(in st, availableWidth);
        var w = ResolveBorderBox(st.Width, availableWidth, pb.H, st.BoxSizing);
        if (float.IsNaN(w))
        {
            w = availableWidth;
        }

        var h = ResolveBorderBox(st.Height, availableHeight, pb.V, st.BoxSizing);
        var hasHeight = !float.IsNaN(h) || !float.IsNaN(availableHeight);
        if (float.IsNaN(h))
        {
            h = availableHeight;
        }

        w = Clamp(w, ResolveBorderBox(st.MinWidth, availableWidth, pb.H, st.BoxSizing), ResolveBorderBox(st.MaxWidth, availableWidth, pb.H, st.BoxSizing));
        if (!float.IsNaN(h))
        {
            h = Clamp(h, ResolveBorderBox(st.MinHeight, availableHeight, pb.V, st.BoxSizing), ResolveBorderBox(st.MaxHeight, availableHeight, pb.V, st.BoxSizing));
        }

        var c = new Constraints(SizeMode.Definite, w, hasHeight ? SizeMode.Definite : SizeMode.Max, h, availableWidth, availableHeight);
        node.LayoutParent = -1;
        var result = Layout(root, c, LayoutDirection.Ltr, commit: true, outer: null, isRoot: true);
        node.X = 0;
        node.Y = 0;
        node.W = result.W;
        node.H = result.H;
    }

    /// <summary>Lays out one box (or answers from the cache) and returns its size. With <paramref name="commit"/> the descendants' rectangles are written.</summary>
    private BoxResult Layout(int id, in Constraints c, LayoutDirection parentDir, bool commit, AbsFrame? outer, bool isRoot = false)
    {
        var node = _tree.Node(id);
        if (commit)
        {
            if (node.CommitValid && !node.CommitResult.Escapes && node.CommitKey == c && node.CommitDir == parentDir)
            {
                return node.CommitResult;
            }
        }
        else
        {
            foreach (var entry in node.Cache)
            {
                if (entry.Dir == parentDir && entry.Key == c)
                {
                    return entry.Result;
                }
            }
        }

        var result = LayoutCore(id, node, in c, parentDir, commit, outer, isRoot);
        if (commit)
        {
            node.CommitValid = true;
            node.CommitKey = c;
            node.CommitDir = parentDir;
            node.CommitResult = result;
        }
        else
        {
            if (node.Cache.Count >= 8)
            {
                node.Cache.RemoveAt(0);
            }

            node.Cache.Add(new CacheEntry(c, parentDir, result));
        }

        return result;
    }

    private static float ResolveLength(Length length, float basis)
    {
        switch (length.Unit)
        {
            case LengthUnit.Px:
                return length.Value;
            case LengthUnit.Percent:
                return float.IsNaN(basis) ? float.NaN : basis * length.Value / 100f;
            default:
                return float.NaN;
        }
    }

    /// <summary>A size property resolved to a border-box size, or NaN for <c>auto</c> and for a percentage of an indefinite basis.</summary>
    private static float ResolveBorderBox(Length length, float basis, float paddingBorder, BoxSizing boxSizing)
    {
        var v = ResolveLength(length, basis);
        if (float.IsNaN(v))
        {
            return float.NaN;
        }

        if (boxSizing == BoxSizing.ContentBox)
        {
            v = MathF.Max(v, 0) + paddingBorder;
        }

        return MathF.Max(v, paddingBorder);
    }

    private static EdgeSizes PaddingBorder(in LayoutStyle st, float pctBasis)
    {
        return new EdgeSizes
        {
            L = Pad(st.Padding.Left, pctBasis) + MathF.Max(st.Border.Left, 0),
            T = Pad(st.Padding.Top, pctBasis) + MathF.Max(st.Border.Top, 0),
            R = Pad(st.Padding.Right, pctBasis) + MathF.Max(st.Border.Right, 0),
            B = Pad(st.Padding.Bottom, pctBasis) + MathF.Max(st.Border.Bottom, 0),
        };

        static float Pad(Length l, float basis)
        {
            var v = ResolveLength(l, float.IsNaN(basis) ? 0 : basis);
            return float.IsNaN(v) ? 0 : MathF.Max(v, 0);
        }
    }

    private static bool IsRow(FlexDirection d) => d is FlexDirection.Row or FlexDirection.RowReverse;

    private static bool IsScrollContainer(LayoutOverflow o) => o is LayoutOverflow.Hidden or LayoutOverflow.Scroll or LayoutOverflow.Auto;

    private static float Clamp(float v, float min, float max)
    {
        if (!float.IsNaN(max))
        {
            v = MathF.Min(v, max);
        }

        if (!float.IsNaN(min))
        {
            v = MathF.Max(v, min);
        }

        return v;
    }

    /// <summary>The in-flow items and absolutely positioned children of a node, looking through <c>display: contents</c>.</summary>
    private void Collect(int id, int layoutParent, List<int> items, List<int> absolute, bool commit)
    {
        foreach (var child in _tree.Node(id).Children)
        {
            var cn = _tree.Node(child);
            switch (cn.Style.Display)
            {
                case LayoutDisplay.None:
                    if (commit)
                    {
                        cn.LayoutParent = layoutParent;
                        ZeroSubtree(child, layoutParent);
                    }

                    break;
                case LayoutDisplay.Contents:
                    if (commit)
                    {
                        cn.LayoutParent = layoutParent;
                        cn.X = cn.Y = cn.W = cn.H = 0;
                    }

                    Collect(child, layoutParent, items, absolute, commit);
                    break;
                default:
                    if (cn.Style.Position == LayoutPosition.Absolute)
                    {
                        absolute.Add(child);
                    }
                    else
                    {
                        items.Add(child);
                    }

                    break;
            }
        }
    }

    private void ZeroSubtree(int id, int layoutParent)
    {
        var n = _tree.Node(id);
        n.LayoutParent = layoutParent;
        n.X = n.Y = n.W = n.H = 0;
        n.CommitValid = false;
        foreach (var child in n.Children)
        {
            ZeroSubtree(child, id);
        }
    }
}
