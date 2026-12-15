using System;
using System.Collections.Generic;

namespace DotNetGE.Gui.Layout;

internal sealed partial class FlexEngine
{
    private enum Dist : byte
    {
        Start,
        End,
        Center,
        Between,
        Around,
        Evenly,
        Stretch,
    }

    private sealed class Item
    {
        public int Id;
        public LayoutNode Node = null!;
        public EdgeSizes Pb;
        public float MS;
        public float ME;
        public float CS;
        public float CE;
        public bool AutoMS;
        public bool AutoME;
        public bool AutoCS;
        public bool AutoCE;
        public float PbMain;
        public float PbCross;
        public float Base;
        public float Hyp;
        public float Min;
        public float Max;
        public float Target;
        public bool Frozen;
        public float CrossHyp;
        public float Cross;
        public float MainPos;
        public float CrossPos;
        public float Baseline;
        public bool CrossAuto;
        public bool Stretch;
        public bool BaselineAligned;
        public bool ColumnBaseline;
        public bool CrossDefinite;
        public ItemAlignment Align;
        public float FlexFactor;
        public float Violation;

        public float OuterHyp => Hyp + MS + ME;

        public float OuterTarget => Target + MS + ME;

        public float OuterCrossHyp => CrossHyp + CS + CE;
    }

    private sealed class Line
    {
        public readonly List<Item> Items = new();
        public float Cross;
        public float Offset;
        public float MaxAscent;
        public float GroupCross;
    }

    private static float Mar(Length l, float basis, out bool auto)
    {
        if (l.Unit == LengthUnit.Auto)
        {
            auto = true;
            return 0;
        }

        auto = false;
        var v = ResolveLength(l, float.IsNaN(basis) ? 0 : basis);
        return float.IsNaN(v) ? 0 : v;
    }

    private static float GapValue(Length g, float basis)
    {
        var v = ResolveLength(g, float.IsNaN(basis) ? 0 : basis);
        return float.IsNaN(v) ? 0 : MathF.Max(0, v);
    }

    private static ItemAlignment EffectiveAlign(in LayoutStyle container, in LayoutStyle item)
    {
        var a = item.AlignSelf == ItemAlignment.Auto ? container.AlignItems : item.AlignSelf;
        return a is ItemAlignment.Auto or ItemAlignment.Normal ? ItemAlignment.Stretch : a;
    }

    private static Dist Normalize(ContentAlignment a, bool isJustify, bool horizontalAxis, bool flowStartIsLow, bool startSideLow)
    {
        switch (a)
        {
            case ContentAlignment.Normal:
                return isJustify ? Dist.Start : Dist.Stretch;
            case ContentAlignment.FlexStart:
                return Dist.Start;
            case ContentAlignment.FlexEnd:
                return Dist.End;
            case ContentAlignment.Center:
                return Dist.Center;
            case ContentAlignment.SpaceBetween:
                return Dist.Between;
            case ContentAlignment.SpaceAround:
                return Dist.Around;
            case ContentAlignment.SpaceEvenly:
                return Dist.Evenly;
            case ContentAlignment.Stretch:
                return isJustify ? Dist.Start : Dist.Stretch;
            case ContentAlignment.Left:
                if (horizontalAxis)
                {
                    return flowStartIsLow ? Dist.Start : Dist.End;
                }

                return flowStartIsLow == startSideLow ? Dist.Start : Dist.End;
            case ContentAlignment.Right:
                if (horizontalAxis)
                {
                    return flowStartIsLow ? Dist.End : Dist.Start;
                }

                return flowStartIsLow == startSideLow ? Dist.End : Dist.Start;
            case ContentAlignment.End:
                return flowStartIsLow == startSideLow ? Dist.End : Dist.Start;
            default:
                return flowStartIsLow == startSideLow ? Dist.Start : Dist.End;
        }
    }

    private static void Distribute(Dist d, float free, int n, out float lead, out float between)
    {
        lead = 0;
        between = 0;
        switch (d)
        {
            case Dist.End:
                lead = free;
                break;
            case Dist.Center:
                lead = free / 2;
                break;
            case Dist.Between:
                if (free > 0 && n > 1)
                {
                    between = free / (n - 1);
                }

                break;
            case Dist.Around:
                if (free > 0 && n > 0)
                {
                    between = free / n;
                    lead = between / 2;
                }

                break;
            case Dist.Evenly:
                if (free > 0 && n > 0)
                {
                    between = free / (n + 1);
                    lead = between;
                }

                break;
        }
    }

    private static float RatioMain(float cross, float ratio, bool row, float pbMain, float pbCross, BoxSizing bs)
    {
        if (bs == BoxSizing.ContentBox)
        {
            var cc = MathF.Max(0, cross - pbCross);
            return (row ? cc * ratio : cc / ratio) + pbMain;
        }

        return row ? cross * ratio : cross / ratio;
    }

    private static float RatioCross(float main, float ratio, bool row, float pbMain, float pbCross, BoxSizing bs)
    {
        if (bs == BoxSizing.ContentBox)
        {
            var mc = MathF.Max(0, main - pbMain);
            return (row ? mc / ratio : mc * ratio) + pbCross;
        }

        return row ? main / ratio : main * ratio;
    }

    private BoxResult LayoutCore(int id, LayoutNode node, in Constraints c, LayoutDirection parentDir, bool commit, AbsFrame? outer, bool isRoot)
    {
        BoxLayouts++;
        var st = node.Style;
        var dir = st.Direction == LayoutDirection.Inherit ? parentDir : st.Direction;
        var rtl = dir == LayoutDirection.Rtl;
        var pb = PaddingBorder(in st, c.PctW);
        var owns = st.Position != LayoutPosition.Static || isRoot;
        AbsFrame? frame = commit ? (owns ? new AbsFrame() : outer) : null;
        var pendingStart = frame?.Pending.Count ?? 0;

        float w;
        if (c.WMode is SizeMode.Definite or SizeMode.Forced)
        {
            w = c.W;
        }
        else
        {
            Intrinsic(id, out var imin, out var imax);
            w = c.WMode == SizeMode.Max || float.IsNaN(c.W) ? imax : MathF.Min(MathF.Max(imin, c.W), imax);
        }

        w = MathF.Max(w, pb.H);
        var innerW = MathF.Max(0, w - pb.H);
        var hKnown = c.HMode is SizeMode.Definite or SizeMode.Forced;

        if (node.Measure is { } measure)
        {
            float lh;
            if (hKnown)
            {
                lh = c.H;
            }
            else
            {
                lh = measure.HeightForWidth(innerW) + pb.V;
            }

            if (commit)
            {
                node.W = w;
                node.H = lh;
                foreach (var child in node.Children)
                {
                    ZeroSubtree(child, id);
                }
            }

            return new BoxResult(w, lh, lh, false);
        }

        var row = IsRow(st.FlexDirection);
        var wrap = st.FlexWrap != FlexWrap.NoWrap;
        var innerHFixed = hKnown ? MathF.Max(0, c.H - pb.V) : float.NaN;
        var pctH = c.HMode == SizeMode.Definite ? innerHFixed : float.NaN;
        var mainReversed = row ? (st.FlexDirection == FlexDirection.RowReverse) ^ rtl : st.FlexDirection == FlexDirection.ColumnReverse;
        var crossReversed = (st.FlexWrap == FlexWrap.WrapReverse) ^ (!row && rtl);
        var mainBasis = row ? innerW : pctH;
        var crossBasis = row ? pctH : innerW;
        var mainGap = GapValue(row ? st.ColumnGap : st.RowGap, mainBasis);
        var crossGap = GapValue(row ? st.RowGap : st.ColumnGap, crossBasis);
        var crossDefiniteContainer = row ? hKnown : true;
        var crossStartSideLow = row || !rtl;

        var ids = new List<int>();
        var absIds = new List<int>();
        Collect(id, id, ids, absIds, commit);

        var minMainContainer = float.NaN;
        var maxMainContainer = float.NaN;
        var minCrossContainer = float.NaN;
        var maxCrossContainer = float.NaN;
        if (row)
        {
            minCrossContainer = ResolveBorderBox(st.MinHeight, c.PctH, pb.V, st.BoxSizing);
            maxCrossContainer = ResolveBorderBox(st.MaxHeight, c.PctH, pb.V, st.BoxSizing);
        }
        else
        {
            minMainContainer = ResolveBorderBox(st.MinHeight, c.PctH, pb.V, st.BoxSizing);
            maxMainContainer = ResolveBorderBox(st.MaxHeight, c.PctH, pb.V, st.BoxSizing);
        }

        // Flex items: margins, bases and hypothetical main sizes.
        var items = new List<Item>(ids.Count);
        foreach (var cid in ids)
        {
            var cn = _tree.Node(cid);
            var cst = cn.Style;
            var it = new Item { Id = cid, Node = cn };
            it.Pb = PaddingBorder(in cst, innerW);
            var ml = Mar(cst.Margin.Left, innerW, out var aL);
            var mr = Mar(cst.Margin.Right, innerW, out var aR);
            var mt = Mar(cst.Margin.Top, innerW, out var aT);
            var mb = Mar(cst.Margin.Bottom, innerW, out var aB);
            float mLow, mHigh, cLow, cHigh;
            bool amLow, amHigh, acLow, acHigh;
            if (row)
            {
                mLow = ml; mHigh = mr; amLow = aL; amHigh = aR;
                cLow = mt; cHigh = mb; acLow = aT; acHigh = aB;
            }
            else
            {
                mLow = mt; mHigh = mb; amLow = aT; amHigh = aB;
                cLow = ml; cHigh = mr; acLow = aL; acHigh = aR;
            }

            if (!mainReversed)
            {
                it.MS = mLow; it.ME = mHigh; it.AutoMS = amLow; it.AutoME = amHigh;
            }
            else
            {
                it.MS = mHigh; it.ME = mLow; it.AutoMS = amHigh; it.AutoME = amLow;
            }

            if (!crossReversed)
            {
                it.CS = cLow; it.CE = cHigh; it.AutoCS = acLow; it.AutoCE = acHigh;
            }
            else
            {
                it.CS = cHigh; it.CE = cLow; it.AutoCS = acHigh; it.AutoCE = acLow;
            }

            it.PbMain = row ? it.Pb.H : it.Pb.V;
            it.PbCross = row ? it.Pb.V : it.Pb.H;
            it.Align = EffectiveAlign(in st, in cst);
            var crossLen = row ? cst.Height : cst.Width;
            var crossSpec = ResolveBorderBox(crossLen, crossBasis, it.PbCross, cst.BoxSizing);
            it.CrossAuto = float.IsNaN(crossSpec);
            var alignFlowStart = it.Align;
            if (alignFlowStart is ItemAlignment.Start or ItemAlignment.End)
            {
                var same = !crossReversed == crossStartSideLow;
                alignFlowStart = (alignFlowStart == ItemAlignment.Start) == same ? ItemAlignment.FlexStart : ItemAlignment.FlexEnd;
                it.Align = alignFlowStart;
            }

            if (!row && it.Align == ItemAlignment.Baseline)
            {
                // Chromium: on a column container the shared baseline of the items in a line is their left edge, and the group sits at the start.
                it.ColumnBaseline = true;
                it.Align = ItemAlignment.FlexStart;
            }

            it.Stretch = it.Align == ItemAlignment.Stretch && it.CrossAuto && !it.AutoCS && !it.AutoCE;
            it.BaselineAligned = row && it.Align == ItemAlignment.Baseline;
            it.FlexFactor = 0;

            // Min / max along the main axis (border-box), automatic minimum applied below.
            var mainLen = row ? cst.Width : cst.Height;
            var minLen = row ? cst.MinWidth : cst.MinHeight;
            var maxLen = row ? cst.MaxWidth : cst.MaxHeight;
            var spec = ResolveBorderBox(mainLen, mainBasis, it.PbMain, cst.BoxSizing);
            var max = ResolveBorderBox(maxLen, mainBasis, it.PbMain, cst.BoxSizing);
            it.Max = max;
            var minAuto = minLen.IsAuto;
            var min = ResolveBorderBox(minLen, mainBasis, it.PbMain, cst.BoxSizing);
            if (!minAuto && float.IsNaN(min))
            {
                min = 0;
            }

            // Flex base size.
            var ratio = cst.AspectRatio;
            float crossForMeasure = float.NaN;
            if (!row)
            {
                crossForMeasure = ColumnItemWidth(it, in cst, innerW, stretch: it.Stretch);
            }

            float basis = float.NaN;
            if (!cst.FlexBasis.IsAuto)
            {
                basis = ResolveBorderBox(cst.FlexBasis, mainBasis, it.PbMain, cst.BoxSizing);
            }
            else
            {
                basis = spec;
            }

            if (float.IsNaN(basis) && ratio > 0)
            {
                float crossDef = float.NaN;
                if (!it.CrossAuto)
                {
                    crossDef = crossSpec;
                }
                else if (it.Stretch && crossDefiniteContainer)
                {
                    crossDef = (row ? (hKnown ? innerHFixed : float.NaN) : innerW) - it.CS - it.CE;
                    if (!float.IsNaN(crossDef))
                    {
                        crossDef = MathF.Max(crossDef, it.PbCross);
                    }
                }

                if (!float.IsNaN(crossDef))
                {
                    basis = RatioMain(crossDef, ratio, row, it.PbMain, it.PbCross, cst.BoxSizing);
                }
            }

            float contentMin = float.NaN;
            if (float.IsNaN(basis) || minAuto)
            {
                if (row)
                {
                    Intrinsic(cid, out var cmin, out var cmax);
                    if (float.IsNaN(basis))
                    {
                        basis = cmax;
                    }

                    contentMin = cmin;
                }
                else
                {
                    var h = ColumnContentHeight(it, dir, crossForMeasure, innerW, pctH);
                    if (float.IsNaN(basis))
                    {
                        basis = h;
                    }

                    contentMin = h;
                }
            }

            if (minAuto)
            {
                if (IsScrollContainer(cst.Overflow))
                {
                    min = 0;
                }
                else
                {
                    var suggestion = contentMin;
                    if (!float.IsNaN(max))
                    {
                        suggestion = MathF.Min(suggestion, max);
                    }

                    min = float.IsNaN(spec) ? suggestion : MathF.Min(spec, suggestion);
                }
            }

            min = MathF.Max(min, it.PbMain);
            if (!float.IsNaN(it.Max))
            {
                it.Max = MathF.Max(it.Max, it.PbMain);
            }

            it.Min = min;
            it.Base = MathF.Max(basis, it.PbMain);
            it.Hyp = Clamp(it.Base, it.Min, it.Max);
            items.Add(it);
        }

        // Lines.
        float availMain;
        if (row)
        {
            availMain = innerW;
        }
        else if (hKnown)
        {
            availMain = innerHFixed;
        }
        else
        {
            availMain = float.IsNaN(maxMainContainer) ? float.PositiveInfinity : MathF.Max(0, maxMainContainer - pb.V);
        }

        var lines = new List<Line>();
        if (items.Count > 0)
        {
            var cur = new Line();
            lines.Add(cur);
            var sum = 0f;
            foreach (var it in items)
            {
                var add = it.OuterHyp + (cur.Items.Count > 0 ? mainGap : 0);
                if (wrap && cur.Items.Count > 0 && sum + add > availMain + 1e-4f)
                {
                    cur = new Line();
                    lines.Add(cur);
                    sum = 0;
                    add = it.OuterHyp;
                }

                cur.Items.Add(it);
                sum += add;
            }
        }

        float innerMain;
        if (row)
        {
            innerMain = innerW;
        }
        else if (hKnown)
        {
            innerMain = innerHFixed;
        }
        else
        {
            var longest = 0f;
            foreach (var line in lines)
            {
                var s = 0f;
                for (var i = 0; i < line.Items.Count; i++)
                {
                    s += line.Items[i].OuterHyp + (i > 0 ? mainGap : 0);
                }

                longest = MathF.Max(longest, s);
            }

            innerMain = c.HMode == SizeMode.Content
                ? longest
                : MathF.Max(0, Clamp(longest + pb.V, minMainContainer, maxMainContainer) - pb.V);
        }

        // Resolve flexible lengths, then main-axis positions.
        var mainStartSideLow = true;
        var mainFlowStartLow = !mainReversed;
        var justify = Normalize(st.JustifyContent, true, row, mainFlowStartLow, row ? !rtl : mainStartSideLow);
        foreach (var line in lines)
        {
            ResolveFlexibleLengths(line, innerMain, mainGap);
            var n = line.Items.Count;
            var used = mainGap * (n - 1);
            var autoCount = 0;
            foreach (var it in line.Items)
            {
                used += it.OuterTarget;
                autoCount += (it.AutoMS ? 1 : 0) + (it.AutoME ? 1 : 0);
            }

            var free = innerMain - used;
            float lead = 0;
            float between = 0;
            if (autoCount > 0 && free > 0)
            {
                var share = free / autoCount;
                foreach (var it in line.Items)
                {
                    if (it.AutoMS)
                    {
                        it.MS = share;
                    }

                    if (it.AutoME)
                    {
                        it.ME = share;
                    }
                }
            }
            else
            {
                var dj = free < 0 && justify is Dist.Around or Dist.Evenly
                    ? Normalize(ContentAlignment.Start, true, row, mainFlowStartLow, row ? !rtl : mainStartSideLow)
                    : justify;
                Distribute(dj, free, n, out lead, out between);
            }

            var pos = lead;
            foreach (var it in line.Items)
            {
                it.MainPos = pos + it.MS;
                pos += it.OuterTarget + mainGap + between;
            }
        }

        // Cross sizes of the items, then of the lines.
        foreach (var line in lines)
        {
            var maxAscent = 0f;
            var maxDescent = 0f;
            var maxOther = 0f;
            foreach (var it in line.Items)
            {
                var cst = it.Node.Style;
                float crossHyp;
                if (row)
                {
                    var h = ResolveBorderBox(cst.Height, pctH, it.Pb.V, cst.BoxSizing);
                    if (float.IsNaN(h) && cst.AspectRatio > 0)
                    {
                        h = RatioCross(it.Target, cst.AspectRatio, true, it.PbMain, it.PbCross, cst.BoxSizing);
                    }

                    if (float.IsNaN(h) || it.BaselineAligned)
                    {
                        var measureH = float.IsNaN(h)
                            ? new Constraints(SizeMode.Definite, it.Target, SizeMode.Fit, float.NaN, innerW, pctH)
                            : new Constraints(SizeMode.Definite, it.Target, SizeMode.Definite, h, innerW, pctH);
                        var res = Layout(it.Id, measureH, dir, false, null);
                        it.Baseline = res.Baseline;
                        if (float.IsNaN(h))
                        {
                            h = res.H;
                        }
                    }

                    var minH = ResolveBorderBox(cst.MinHeight, pctH, it.Pb.V, cst.BoxSizing);
                    var maxH = ResolveBorderBox(cst.MaxHeight, pctH, it.Pb.V, cst.BoxSizing);
                    crossHyp = MathF.Max(Clamp(h, minH, maxH), it.Pb.V);
                }
                else
                {
                    crossHyp = ColumnItemWidth(it, in cst, innerW, stretch: false);
                }

                it.CrossHyp = crossHyp;
                if (it.ColumnBaseline)
                {
                    line.GroupCross = MathF.Max(line.GroupCross, it.OuterCrossHyp);
                }

                if (it.BaselineAligned)
                {
                    var ascent = it.CS + it.Baseline;
                    maxAscent = MathF.Max(maxAscent, ascent);
                    maxDescent = MathF.Max(maxDescent, it.OuterCrossHyp - ascent);
                }
                else
                {
                    maxOther = MathF.Max(maxOther, it.OuterCrossHyp);
                }
            }

            line.MaxAscent = maxAscent;
            line.Cross = MathF.Max(maxAscent + maxDescent, maxOther);
        }

        float innerCross;
        if (crossDefiniteContainer)
        {
            innerCross = row ? innerHFixed : innerW;
        }
        else
        {
            var total = crossGap * Math.Max(0, lines.Count - 1);
            foreach (var line in lines)
            {
                total += line.Cross;
            }

            innerCross = c.HMode == SizeMode.Content
                ? total
                : MathF.Max(0, Clamp(total + pb.V, minCrossContainer, maxCrossContainer) - pb.V);
        }

        if (!wrap)
        {
            if (lines.Count == 1)
            {
                lines[0].Cross = innerCross;
            }
        }
        else if (lines.Count > 0)
        {
            var total = crossGap * (lines.Count - 1);
            foreach (var line in lines)
            {
                total += line.Cross;
            }

            var free = innerCross - total;
            var ac = Normalize(st.AlignContent, false, !row, !crossReversed, crossStartSideLow);
            float lead = 0;
            float between = 0;
            if (ac == Dist.Stretch)
            {
                if (free > 0)
                {
                    var add = free / lines.Count;
                    foreach (var line in lines)
                    {
                        line.Cross += add;
                    }
                }
            }
            else
            {
                Distribute(ac, free, lines.Count, out lead, out between);
            }

            var pos = lead;
            foreach (var line in lines)
            {
                line.Offset = pos;
                pos += line.Cross + crossGap + between;
            }
        }

        // Final item sizes, positions and (when committing) the layout of the items.
        var mainDef = c.HMode == SizeMode.Definite;
        float baseline = float.NaN;
        foreach (var line in lines)
        {
            foreach (var it in line.Items)
            {
                var cst = it.Node.Style;
                var outerCross = it.CrossHyp + it.CS + it.CE;
                if (it.Stretch)
                {
                    var minC = ResolveBorderBox(row ? cst.MinHeight : cst.MinWidth, crossBasis, it.PbCross, cst.BoxSizing);
                    var maxC = ResolveBorderBox(row ? cst.MaxHeight : cst.MaxWidth, crossBasis, it.PbCross, cst.BoxSizing);
                    it.Cross = MathF.Max(Clamp(line.Cross - it.CS - it.CE, minC, maxC), it.PbCross);
                }
                else
                {
                    it.Cross = it.CrossHyp;
                }

                outerCross = it.Cross + it.CS + it.CE;
                it.CrossDefinite = !it.CrossAuto || it.Stretch;
                var slack = line.Cross - outerCross;
                float crossOff;
                if (it.AutoCS || it.AutoCE)
                {
                    if (slack > 0)
                    {
                        if (it.AutoCS && it.AutoCE)
                        {
                            it.CS = slack / 2;
                            it.CE = slack / 2;
                        }
                        else if (it.AutoCS)
                        {
                            it.CS = slack;
                        }
                        else
                        {
                            it.CE = slack;
                        }
                    }

                    crossOff = it.CS;
                }
                else if (it.BaselineAligned)
                {
                    crossOff = line.MaxAscent - it.Baseline;
                }
                else if (it.ColumnBaseline)
                {
                    crossOff = crossReversed ? line.GroupCross - outerCross + it.CS : it.CS;
                }
                else
                {
                    switch (it.Align)
                    {
                        case ItemAlignment.FlexEnd:
                            crossOff = slack + it.CS;
                            break;
                        case ItemAlignment.Center:
                            crossOff = (slack / 2) + it.CS;
                            break;
                        default:
                            crossOff = it.CS;
                            break;
                    }
                }

                it.CrossPos = line.Offset + crossOff;
            }
        }

        var innerContentCross = innerCross;
        float h2;
        if (hKnown)
        {
            h2 = c.H;
        }
        else
        {
            h2 = (row ? innerContentCross : innerMain) + pb.V;
        }

        var firstLine = lines.Count > 0 ? lines[0] : null;
        foreach (var line in lines)
        {
            foreach (var it in line.Items)
            {
                var cst = it.Node.Style;
                Constraints cons;
                if (row)
                {
                    cons = new Constraints(SizeMode.Definite, it.Target, it.CrossDefinite ? SizeMode.Definite : SizeMode.Forced, it.Cross, innerW, pctH);
                }
                else
                {
                    var ownH = ResolveBorderBox(cst.Height, pctH, it.Pb.V, cst.BoxSizing);
                    var itemDef = mainDef || (!float.IsNaN(ownH) && MathF.Abs(it.Target - ownH) < Eps);
                    cons = new Constraints(SizeMode.Definite, it.Cross, itemDef ? SizeMode.Definite : SizeMode.Forced, it.Target, innerW, pctH);
                }

                var res = Layout(it.Id, cons, dir, commit, frame);
                var mainPhys = mainReversed ? innerMain - it.MainPos - it.Target : it.MainPos;
                var crossPhys = crossReversed ? innerCross - it.CrossPos - it.Cross : it.CrossPos;
                var x = row ? pb.L + mainPhys : pb.L + crossPhys;
                var y = row ? pb.T + crossPhys : pb.T + mainPhys;
                if (cst.Position == LayoutPosition.Relative)
                {
                    var ix = ResolveLength(cst.Inset.Left, innerW);
                    var iy = ResolveLength(cst.Inset.Top, pctH);
                    var ir = ResolveLength(cst.Inset.Right, innerW);
                    var ib = ResolveLength(cst.Inset.Bottom, pctH);
                    var cdir = cst.Direction == LayoutDirection.Inherit ? dir : cst.Direction;
                    float dx = 0;
                    float dy = 0;
                    if (!float.IsNaN(ix) && (float.IsNaN(ir) || cdir == LayoutDirection.Ltr))
                    {
                        dx = ix;
                    }
                    else if (!float.IsNaN(ir))
                    {
                        dx = -ir;
                    }

                    if (!float.IsNaN(iy))
                    {
                        dy = iy;
                    }
                    else if (!float.IsNaN(ib))
                    {
                        dy = -ib;
                    }

                    x += dx;
                    y += dy;
                }

                if (commit)
                {
                    it.Node.LayoutParent = id;
                    it.Node.X = x;
                    it.Node.Y = y;
                }

                it.Baseline = res.Baseline;
                it.MainPos = y; // reused below as the physical top for baselines
                it.CrossPos = x;
            }
        }

        // The container's first baseline.
        if (firstLine != null && firstLine.Items.Count > 0)
        {
            Item pick = firstLine.Items[0];
            if (row)
            {
                foreach (var it in firstLine.Items)
                {
                    if (it.BaselineAligned)
                    {
                        pick = it;
                        break;
                    }
                }
            }
            else if (mainReversed)
            {
                pick = firstLine.Items[firstLine.Items.Count - 1];
            }

            baseline = pick.MainPos + pick.Baseline;
        }

        if (float.IsNaN(baseline))
        {
            baseline = h2;
        }

        // Absolute children.
        if (commit && frame != null && absIds.Count > 0)
        {
            var innerHFinal = MathF.Max(0, h2 - pb.V);
            foreach (var aid in absIds)
            {
                var an = _tree.Node(aid);
                an.LayoutParent = id;
                var ast = an.Style;
                var aalign = EffectiveAlign(in st, in ast);
                var hz = row ? Normalize(st.JustifyContent, true, true, mainFlowStartLow, !rtl) : CrossStatic(aalign, crossReversed, crossStartSideLow);
                var vt = row ? CrossStatic(aalign, crossReversed, crossStartSideLow) : Normalize(st.JustifyContent, true, false, mainFlowStartLow, true);
                frame.Pending.Add(new PendingAbsolute(
                    aid, id, pb.L, pb.T, innerW, innerHFinal,
                    ToStatic(hz, row ? mainFlowStartLow : !crossReversed),
                    ToStatic(vt, row ? !crossReversed : mainFlowStartLow),
                    rtl));
            }
        }

        if (commit)
        {
            node.W = w;
            node.H = h2;
            if (owns && frame != null)
            {
                ResolveAbsolute(id, node, frame, w, h2, dir);
            }
        }

        var escapes = commit && !owns && frame != null && frame.Pending.Count > pendingStart;
        return new BoxResult(w, h2, baseline, escapes);
    }

    private static Dist CrossStatic(ItemAlignment a, bool crossReversed, bool crossStartSideLow)
    {
        switch (a)
        {
            case ItemAlignment.FlexEnd:
                return Dist.End;
            case ItemAlignment.Center:
                return Dist.Center;
            case ItemAlignment.End:
                return !crossReversed == crossStartSideLow ? Dist.End : Dist.Start;
            default:
                return Dist.Start;
        }
    }

    /// <summary>Converts a flow-relative alignment into the physical side (low is left or top) the box lands on.</summary>
    private static StaticAlign ToStatic(Dist d, bool flowStartLow)
    {
        switch (d)
        {
            case Dist.End:
                return flowStartLow ? StaticAlign.End : StaticAlign.Start;
            case Dist.Center:
            case Dist.Around:
            case Dist.Evenly:
                return StaticAlign.Center;
            default:
                return flowStartLow ? StaticAlign.Start : StaticAlign.End;
        }
    }

    private float ColumnItemWidth(Item it, in LayoutStyle cst, float innerW, bool stretch)
    {
        var w = ResolveBorderBox(cst.Width, innerW, it.Pb.H, cst.BoxSizing);
        if (float.IsNaN(w))
        {
            var avail = innerW - it.CS - it.CE;
            if (stretch)
            {
                w = avail;
            }
            else
            {
                Intrinsic(it.Id, out var mn, out var mx);
                w = MathF.Min(MathF.Max(mn, avail), mx);
            }
        }

        var minW = ResolveBorderBox(cst.MinWidth, innerW, it.Pb.H, cst.BoxSizing);
        var maxW = ResolveBorderBox(cst.MaxWidth, innerW, it.Pb.H, cst.BoxSizing);
        return MathF.Max(Clamp(w, minW, maxW), it.Pb.H);
    }

    private float ColumnContentHeight(Item it, LayoutDirection dir, float crossWidth, float innerW, float pctH)
    {
        var res = Layout(it.Id, new Constraints(SizeMode.Definite, crossWidth, SizeMode.Content, float.NaN, innerW, pctH), dir, false, null);
        return res.H;
    }

    private static void ResolveFlexibleLengths(Line line, float innerMain, float gap)
    {
        var items = line.Items;
        var n = items.Count;
        var gaps = gap * (n - 1);
        var sumHyp = gaps;
        foreach (var it in items)
        {
            sumHyp += it.OuterHyp;
        }

        var grow = sumHyp < innerMain;
        foreach (var it in items)
        {
            var cst = it.Node.Style;
            it.FlexFactor = grow ? cst.FlexGrow : cst.FlexShrink;
            if (it.FlexFactor <= 0 || (grow && it.Base > it.Hyp) || (!grow && it.Base < it.Hyp))
            {
                it.Target = it.Hyp;
                it.Frozen = true;
            }
            else
            {
                it.Target = it.Base;
                it.Frozen = false;
            }
        }

        var initialFree = innerMain - gaps;
        foreach (var it in items)
        {
            initialFree -= (it.Frozen ? it.Target : it.Base) + it.MS + it.ME;
        }

        for (var guard = 0; guard < n + 2; guard++)
        {
            var unfrozen = 0;
            var sumFactor = 0f;
            var remaining = innerMain - gaps;
            foreach (var it in items)
            {
                remaining -= (it.Frozen ? it.Target : it.Base) + it.MS + it.ME;
                if (!it.Frozen)
                {
                    unfrozen++;
                    sumFactor += it.FlexFactor;
                }
            }

            if (unfrozen == 0)
            {
                break;
            }

            if (sumFactor < 1)
            {
                var scaled = initialFree * sumFactor;
                if (MathF.Abs(scaled) < MathF.Abs(remaining))
                {
                    remaining = scaled;
                }
            }

            if (remaining != 0)
            {
                if (grow)
                {
                    foreach (var it in items)
                    {
                        if (!it.Frozen)
                        {
                            it.Target = it.Base + (remaining * it.FlexFactor / sumFactor);
                        }
                    }
                }
                else
                {
                    var scaledSum = 0f;
                    foreach (var it in items)
                    {
                        if (!it.Frozen)
                        {
                            scaledSum += it.FlexFactor * MathF.Max(0, it.Base - it.PbMain);
                        }
                    }

                    if (scaledSum > 0)
                    {
                        foreach (var it in items)
                        {
                            if (!it.Frozen)
                            {
                                var share = it.FlexFactor * MathF.Max(0, it.Base - it.PbMain) / scaledSum;
                                it.Target = it.Base + (remaining * share);
                            }
                        }
                    }
                }
            }

            var violation = 0f;
            foreach (var it in items)
            {
                it.Violation = 0;
                if (!it.Frozen)
                {
                    var clamped = Clamp(it.Target, it.Min, it.Max);
                    it.Violation = clamped - it.Target;
                    violation += it.Violation;
                    it.Target = clamped;
                }
            }

            foreach (var it in items)
            {
                if (!it.Frozen && (violation == 0 || (violation > 0 && it.Violation > 0) || (violation < 0 && it.Violation < 0)))
                {
                    it.Frozen = true;
                }
            }
        }

        foreach (var it in items)
        {
            it.Target = MathF.Max(it.Target, it.PbMain);
        }
    }
}
