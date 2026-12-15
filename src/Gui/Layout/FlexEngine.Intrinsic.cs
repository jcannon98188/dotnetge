using System;
using System.Collections.Generic;

namespace DotNetGE.Gui.Layout;

internal sealed partial class FlexEngine
{
    /// <summary>The min-content and max-content border-box widths of a node. They depend on the subtree only, so they are cached on the node.</summary>
    private void Intrinsic(int id, out float min, out float max)
    {
        var node = _tree.Node(id);
        if (node.IntrinsicValid)
        {
            min = node.IntrinsicMin;
            max = node.IntrinsicMax;
            return;
        }

        var st = node.Style;
        var pb = PaddingBorder(in st, float.NaN);
        float mn;
        float mx;
        if (node.Measure is { } measure)
        {
            mn = measure.MinContentWidth;
            mx = measure.MaxContentWidth;
        }
        else
        {
            var row = IsRow(st.FlexDirection);
            var ids = new List<int>();
            var absIds = new List<int>();
            Collect(id, id, ids, absIds, false);
            var gap = row ? GapValue(st.ColumnGap, float.NaN) : 0;
            float sumMin = 0;
            float sumMax = 0;
            float maxMin = 0;
            float maxMax = 0;
            for (var i = 0; i < ids.Count; i++)
            {
                Contribution(ids[i], row, out var cmin, out var cmax);
                sumMin += cmin;
                sumMax += cmax;
                maxMin = MathF.Max(maxMin, cmin);
                maxMax = MathF.Max(maxMax, cmax);
            }

            var gaps = ids.Count > 1 ? gap * (ids.Count - 1) : 0;
            if (row)
            {
                mn = st.FlexWrap == FlexWrap.NoWrap ? sumMin + gaps : maxMin;
                mx = sumMax + gaps;
            }
            else
            {
                mn = maxMin;
                mx = maxMax;
            }
        }

        mn += pb.H;
        mx += pb.H;
        mx = MathF.Max(mx, mn);
        node.IntrinsicValid = true;
        node.IntrinsicMin = mn;
        node.IntrinsicMax = mx;
        min = mn;
        max = mx;
    }

    /// <summary>The outer min-content and max-content contribution of an item to its container's width.</summary>
    private void Contribution(int id, bool parentRow, out float min, out float max)
    {
        var node = _tree.Node(id);
        var st = node.Style;
        var pb = PaddingBorder(in st, float.NaN);
        Intrinsic(id, out var mn, out var mx);
        var wl = st.Width;
        if (parentRow && !st.FlexBasis.IsAuto)
        {
            wl = st.FlexBasis;
        }

        var spec = wl.Unit == LengthUnit.Px ? ResolveBorderBox(wl, float.NaN, pb.H, st.BoxSizing) : float.NaN;
        if (float.IsNaN(spec) && st.AspectRatio > 0 && st.Height.Unit == LengthUnit.Px)
        {
            var hb = ResolveBorderBox(st.Height, float.NaN, pb.V, st.BoxSizing);
            spec = RatioMain(hb, st.AspectRatio, true, pb.H, pb.V, st.BoxSizing);
        }

        if (!float.IsNaN(spec))
        {
            mn = spec;
            mx = spec;
        }

        var minW = st.MinWidth.Unit == LengthUnit.Px ? ResolveBorderBox(st.MinWidth, float.NaN, pb.H, st.BoxSizing) : float.NaN;
        var maxW = st.MaxWidth.Unit == LengthUnit.Px ? ResolveBorderBox(st.MaxWidth, float.NaN, pb.H, st.BoxSizing) : float.NaN;
        mn = Clamp(mn, minW, maxW);
        mx = Clamp(mx, minW, maxW);
        var m = MarginPx(st.Margin.Left) + MarginPx(st.Margin.Right);
        min = mn + m;
        max = mx + m;
    }

    private static float MarginPx(Length l) => l.Unit == LengthUnit.Px ? l.Value : 0;
}
