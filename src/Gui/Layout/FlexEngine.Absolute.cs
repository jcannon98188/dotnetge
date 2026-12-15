using System;

namespace DotNetGE.Gui.Layout;

internal sealed partial class FlexEngine
{
    /// <summary>Lays out the absolutely positioned descendants whose containing block is <paramref name="owner"/> (CSS 2.1 10.3.7 and 10.6.4, with the flex container's static position).</summary>
    private void ResolveAbsolute(int ownerId, LayoutNode owner, AbsFrame frame, float ownerW, float ownerH, LayoutDirection ownerDir)
    {
        var ost = owner.Style;
        var bl = MathF.Max(ost.Border.Left, 0);
        var bt = MathF.Max(ost.Border.Top, 0);
        var cbW = MathF.Max(0, ownerW - bl - MathF.Max(ost.Border.Right, 0));
        var cbH = MathF.Max(0, ownerH - bt - MathF.Max(ost.Border.Bottom, 0));
        var cbRtl = ownerDir == LayoutDirection.Rtl;
        for (var i = 0; i < frame.Pending.Count; i++)
        {
            var p = frame.Pending[i];
            var ox = -bl;
            var oy = -bt;
            for (var a = p.Parent; a != ownerId; a = _tree.Node(a).LayoutParent)
            {
                var an = _tree.Node(a);
                ox += an.X;
                oy += an.Y;
            }

            LayoutAbsoluteChild(in p, ox, oy, cbW, cbH, cbRtl);
        }

        frame.Pending.Clear();
    }

    private static float StaticStart(StaticAlign a, float start, float extent, float outer)
    {
        switch (a)
        {
            case StaticAlign.Center:
                return start + ((extent - outer) / 2);
            case StaticAlign.End:
                return start + extent - outer;
            default:
                return start;
        }
    }

    private void LayoutAbsoluteChild(in PendingAbsolute p, float ox, float oy, float cbW, float cbH, bool cbRtl)
    {
        var node = _tree.Node(p.Child);
        var st = node.Style;
        var bs = st.BoxSizing;
        var pb = PaddingBorder(in st, cbW);
        var ml = Mar(st.Margin.Left, cbW, out var autoML);
        var mr = Mar(st.Margin.Right, cbW, out var autoMR);
        var mt = Mar(st.Margin.Top, cbW, out var autoMT);
        var mb = Mar(st.Margin.Bottom, cbW, out var autoMB);
        var insL = ResolveLength(st.Inset.Left, cbW);
        var insR = ResolveLength(st.Inset.Right, cbW);
        var insT = ResolveLength(st.Inset.Top, cbH);
        var insB = ResolveLength(st.Inset.Bottom, cbH);
        var wSpec = ResolveBorderBox(st.Width, cbW, pb.H, bs);
        var hSpec = ResolveBorderBox(st.Height, cbH, pb.V, bs);
        var minW = ResolveBorderBox(st.MinWidth, cbW, pb.H, bs);
        var maxW = ResolveBorderBox(st.MaxWidth, cbW, pb.H, bs);
        var minH = ResolveBorderBox(st.MinHeight, cbH, pb.V, bs);
        var maxH = ResolveBorderBox(st.MaxHeight, cbH, pb.V, bs);
        var ratio = st.AspectRatio;
        if (ratio > 0 && float.IsNaN(wSpec) && !float.IsNaN(hSpec))
        {
            wSpec = RatioMain(hSpec, ratio, true, pb.H, pb.V, bs);
        }

        var sBaseX = ox + p.ContentLeft;
        var sBaseY = oy + p.ContentTop;

        // Horizontal.
        float bw;
        if (!float.IsNaN(wSpec))
        {
            bw = wSpec;
        }
        else if (!float.IsNaN(insL) && !float.IsNaN(insR))
        {
            bw = cbW - insL - insR - ml - mr;
        }
        else
        {
            float avail;
            if (!float.IsNaN(insL))
            {
                avail = cbW - insL - ml - mr;
            }
            else if (!float.IsNaN(insR))
            {
                avail = cbW - insR - ml - mr;
            }
            else
            {
                avail = cbRtl ? sBaseX + p.ContentWidth - ml - mr : cbW - sBaseX - ml - mr;
            }

            Intrinsic(p.Child, out var imin, out var imax);
            bw = MathF.Min(MathF.Max(imin, avail), imax);
        }

        bw = MathF.Max(Clamp(bw, minW, maxW), pb.H);
        float x;
        if (!float.IsNaN(insL) && !float.IsNaN(insR))
        {
            var free = cbW - insL - insR - bw - ml - mr;
            var over = false;
            if (autoML && autoMR)
            {
                if (free >= 0)
                {
                    ml = free / 2;
                    mr = free / 2;
                }
                else if (cbRtl)
                {
                    ml = free;
                }
                else
                {
                    mr = free;
                }
            }
            else if (autoML)
            {
                ml = free;
            }
            else if (autoMR)
            {
                mr = free;
            }
            else
            {
                over = true;
            }

            x = over && cbRtl ? cbW - insR - mr - bw : insL + ml;
        }
        else if (!float.IsNaN(insL))
        {
            x = insL + ml;
        }
        else if (!float.IsNaN(insR))
        {
            x = cbW - insR - mr - bw;
        }
        else
        {
            x = StaticStart(p.Horizontal, sBaseX, p.ContentWidth, bw + ml + mr) + ml;
        }

        // Vertical.
        var dir = p.ParentRtl ? LayoutDirection.Rtl : LayoutDirection.Ltr;
        var stretchV = float.IsNaN(hSpec) && !float.IsNaN(insT) && !float.IsNaN(insB);
        if (ratio > 0 && float.IsNaN(hSpec))
        {
            hSpec = RatioCross(bw, ratio, true, pb.H, pb.V, bs);
        }

        float bh;
        var heightDefinite = true;
        if (!float.IsNaN(hSpec))
        {
            bh = hSpec;
        }
        else if (stretchV)
        {
            bh = cbH - insT - insB - mt - mb;
        }
        else
        {
            var res = Layout(p.Child, new Constraints(SizeMode.Definite, bw, SizeMode.Fit, float.NaN, cbW, cbH), dir, false, null);
            bh = res.H;
            heightDefinite = false;
        }

        bh = MathF.Max(Clamp(bh, minH, maxH), pb.V);
        float y;
        if (!float.IsNaN(insT) && !float.IsNaN(insB))
        {
            var free = cbH - insT - insB - bh - mt - mb;
            if (autoMT && autoMB)
            {
                mt = free / 2;
                mb = free / 2;
                if (free < 0)
                {
                    mt = 0;
                    mb = free;
                }
            }
            else if (autoMT)
            {
                mt = free;
            }
            else if (autoMB)
            {
                mb = free;
            }

            y = insT + mt;
        }
        else if (!float.IsNaN(insT))
        {
            y = insT + mt;
        }
        else if (!float.IsNaN(insB))
        {
            y = cbH - insB - mb - bh;
        }
        else
        {
            y = StaticStart(p.Vertical, sBaseY, p.ContentHeight, bh + mt + mb) + mt;
        }

        var cons = new Constraints(SizeMode.Definite, bw, heightDefinite ? SizeMode.Definite : SizeMode.Forced, bh, cbW, cbH);
        Layout(p.Child, cons, dir, true, null);
        node.LayoutParent = p.Parent;
        node.X = x - ox;
        node.Y = y - oy;
    }
}
