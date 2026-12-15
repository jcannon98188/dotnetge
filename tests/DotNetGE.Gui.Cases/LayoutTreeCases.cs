using System;
using DotNetGE.Gui.Layout;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Gui.Cases;

/// <summary>
/// Hand-written Cases for what the Chromium differential corpus cannot show: the CSS-visible behaviours spelled out as worked examples,
/// the measure hook, incremental layout and the tree's argument checks. The expected rectangles are worked out by hand from the CSS spec.
/// </summary>
public static class LayoutTreeCases
{
    private sealed class FixedText : ILayoutMeasure
    {
        public float MinContentWidth => 40;

        public float MaxContentWidth => 80;

        public float HeightForWidth(float width) => width >= 80 ? 10 : 20;
    }

    private static int Add(LayoutTree tree, LayoutStyle style, int parent = -1)
    {
        var node = tree.CreateNode();
        tree.SetStyle(node, style);
        if (parent >= 0)
        {
            tree.AppendChild(parent, node);
        }

        return node;
    }

    private static LayoutStyle Sized(float width, float height)
    {
        var style = LayoutStyle.Default;
        style.Width = Length.Px(width);
        style.Height = Length.Px(height);
        return style;
    }

    private static void AssertRect(LayoutTree tree, int node, float x, float y, float width, float height)
    {
        Assert.Equal(new LayoutRect(x, y, width, height), tree.GetRect(node));
    }

    [Case]
    public static void Flex_grow_shares_the_free_space_in_proportion()
    {
        var tree = new LayoutTree();
        var root = Add(tree, Sized(300, 100));
        var a = LayoutStyle.Default;
        a.FlexGrow = 1;
        var b = LayoutStyle.Default;
        b.FlexGrow = 2;
        var first = Add(tree, a, root);
        var second = Add(tree, b, root);
        tree.Compute(root, 800, 600);
        AssertRect(tree, first, 0, 0, 100, 100);
        AssertRect(tree, second, 100, 0, 200, 100);
    }

    [Case]
    public static void Flex_shrink_takes_the_overflow_in_proportion_to_the_base_size()
    {
        var tree = new LayoutTree();
        var root = Add(tree, Sized(100, 50));
        var first = Add(tree, Sized(100, 50), root);
        var second = Add(tree, Sized(200, 50), root);
        tree.Compute(root, 800, 600);
        Assert.Near(33.3333f, tree.GetRect(first).Width, 0.001f);
        Assert.Near(66.6667f, tree.GetRect(second).Width, 0.001f);
        Assert.Near(33.3333f, tree.GetRect(second).X, 0.001f);
    }

    [Case]
    public static void Justify_content_and_gap_place_the_items()
    {
        var tree = new LayoutTree();
        var rootStyle = Sized(200, 40);
        rootStyle.JustifyContent = ContentAlignment.Center;
        rootStyle.ColumnGap = Length.Px(10);
        var root = Add(tree, rootStyle);
        var first = Add(tree, Sized(50, 40), root);
        var second = Add(tree, Sized(50, 40), root);
        tree.Compute(root, 800, 600);
        AssertRect(tree, first, 45, 0, 50, 40);
        AssertRect(tree, second, 105, 0, 50, 40);
    }

    [Case]
    public static void Rtl_mirrors_the_main_axis_of_a_row()
    {
        var tree = new LayoutTree();
        var rootStyle = Sized(200, 40);
        rootStyle.Direction = LayoutDirection.Rtl;
        var root = Add(tree, rootStyle);
        var first = Add(tree, Sized(50, 40), root);
        var second = Add(tree, Sized(50, 40), root);
        tree.Compute(root, 800, 600);
        AssertRect(tree, first, 150, 0, 50, 40);
        AssertRect(tree, second, 100, 0, 50, 40);
    }

    [Case]
    public static void Wrap_breaks_lines_and_align_content_stretches_them()
    {
        var tree = new LayoutTree();
        var rootStyle = Sized(100, 100);
        rootStyle.FlexWrap = FlexWrap.Wrap;
        rootStyle.AlignContent = ContentAlignment.Stretch;
        var root = Add(tree, rootStyle);
        var first = Add(tree, Sized(60, 20), root);
        var second = Add(tree, Sized(60, 20), root);
        tree.Compute(root, 800, 600);
        AssertRect(tree, first, 0, 0, 60, 20);
        AssertRect(tree, second, 0, 50, 60, 20);
    }

    [Case]
    public static void Percentages_resolve_against_the_content_box_of_the_parent()
    {
        var tree = new LayoutTree();
        var rootStyle = Sized(200, 100);
        rootStyle.Padding.SetAll(Length.Px(10));
        rootStyle.BoxSizing = BoxSizing.ContentBox;
        var root = Add(tree, rootStyle);
        var childStyle = LayoutStyle.Default;
        childStyle.Width = Length.Percent(50);
        childStyle.Height = Length.Percent(50);
        var child = Add(tree, childStyle, root);
        tree.Compute(root, 800, 600);
        AssertRect(tree, root, 0, 0, 220, 120);
        AssertRect(tree, child, 10, 10, 100, 50);
    }

    [Case]
    public static void Absolute_children_leave_the_flow_and_use_the_positioned_ancestor()
    {
        var tree = new LayoutTree();
        var root = Add(tree, Sized(200, 100));
        var flow = Add(tree, Sized(50, 100), root);
        var absStyle = Sized(30, 30);
        absStyle.Position = LayoutPosition.Absolute;
        absStyle.Inset.Right = Length.Px(10);
        absStyle.Inset.Bottom = Length.Px(5);
        var abs = Add(tree, absStyle, root);
        tree.Compute(root, 800, 600);
        AssertRect(tree, flow, 0, 0, 50, 100);
        AssertRect(tree, abs, 160, 65, 30, 30);
    }

    [Case]
    public static void Display_none_has_no_box_and_display_contents_hands_its_children_to_the_parent()
    {
        var tree = new LayoutTree();
        var root = Add(tree, Sized(200, 50));
        var hiddenStyle = Sized(80, 50);
        hiddenStyle.Display = LayoutDisplay.None;
        var hidden = Add(tree, hiddenStyle, root);
        var contentsStyle = LayoutStyle.Default;
        contentsStyle.Display = LayoutDisplay.Contents;
        var contents = Add(tree, contentsStyle, root);
        var inner = Add(tree, Sized(60, 50), contents);
        var after = Add(tree, Sized(40, 50), root);
        tree.Compute(root, 800, 600);
        AssertRect(tree, hidden, 0, 0, 0, 0);
        AssertRect(tree, inner, 0, 0, 60, 50);
        AssertRect(tree, after, 60, 0, 40, 50);
    }

    [Case]
    public static void A_leaf_measure_sizes_the_leaf_like_replaced_content()
    {
        var tree = new LayoutTree();
        var rootStyle = LayoutStyle.Default;
        rootStyle.FlexDirection = FlexDirection.Column;
        rootStyle.Width = Length.Px(100);
        var root = Add(tree, rootStyle);
        var leaf = Add(tree, LayoutStyle.Default, root);
        tree.SetMeasure(leaf, new FixedText());
        tree.Compute(root, 800, float.NaN);

        // Stretched to the container's 100px, so the text fits on one line.
        AssertRect(tree, leaf, 0, 0, 100, 10);
        AssertRect(tree, root, 0, 0, 100, 10);

        rootStyle.Width = Length.Px(60);
        tree.SetStyle(root, rootStyle);
        tree.Compute(root, 800, float.NaN);
        AssertRect(tree, leaf, 0, 0, 60, 20);
    }

    [Case]
    public static void A_row_item_never_shrinks_below_its_min_content()
    {
        var tree = new LayoutTree();
        var root = Add(tree, Sized(30, 30));
        var leaf = Add(tree, LayoutStyle.Default, root);
        tree.SetMeasure(leaf, new FixedText());
        tree.Compute(root, 800, 600);

        // The 80 wide item must shrink into 30, but its automatic minimum size is the min-content width, 40.
        Assert.Equal(40f, tree.GetRect(leaf).Width);
    }

    [Case]
    public static void A_clean_tree_is_not_laid_out_again()
    {
        var tree = BuildTwoBranches(out _, out _, out var root);
        tree.Compute(root, 400, 400);
        Assert.True(tree.LastComputeBoxLayouts > 0);
        tree.Compute(root, 400, 400);
        Assert.Equal(0, tree.LastComputeBoxLayouts);
    }

    [Case]
    public static void Changing_one_leaf_lays_out_only_its_branch()
    {
        var tree = BuildTwoBranches(out var leafInA, out var leafInB, out var root);
        tree.Compute(root, 400, 400);
        var full = tree.LastComputeBoxLayouts;
        var untouched = tree.GetRect(leafInB);

        tree.SetStyle(leafInA, Sized(70, 50));
        tree.Compute(root, 400, 400);
        var partial = tree.LastComputeBoxLayouts;

        Assert.True(partial > 0, "the changed branch must be laid out");
        Assert.True(partial < full, $"expected fewer box layouts than the full {full}, got {partial}");
        AssertRect(tree, leafInA, 0, 0, 70, 50);
        Assert.Equal(untouched, tree.GetRect(leafInB));
    }

    [Case]
    public static void Marking_a_measured_leaf_dirty_relays_out_its_ancestors()
    {
        var tree = new LayoutTree();
        var rootStyle = Sized(100, 100);
        rootStyle.AlignItems = ItemAlignment.FlexStart;
        var root = Add(tree, rootStyle);
        var leaf = Add(tree, LayoutStyle.Default, root);
        var text = new GrowingText();
        tree.SetMeasure(leaf, text);
        tree.Compute(root, 400, 400);
        Assert.Equal(10f, tree.GetRect(leaf).Height);

        text.Lines = 3;
        tree.MarkDirty(leaf);
        tree.Compute(root, 400, 400);
        Assert.Equal(30f, tree.GetRect(leaf).Height);
    }

    [Case]
    public static void The_tree_rejects_cycles_foreign_children_and_dead_handles()
    {
        var tree = new LayoutTree();
        var parent = Add(tree, LayoutStyle.Default);
        var child = Add(tree, LayoutStyle.Default, parent);
        var stranger = Add(tree, LayoutStyle.Default);

        Assert.Throws<ArgumentException>(() => tree.AppendChild(parent, parent));
        Assert.Throws<ArgumentException>(() => tree.AppendChild(child, parent));
        Assert.Throws<ArgumentException>(() => tree.RemoveChild(parent, stranger));
        Assert.Throws<ArgumentException>(() => tree.GetRect(999));

        tree.DestroyNode(child);
        Assert.Throws<ArgumentException>(() => tree.GetRect(child));
        Assert.Equal(0, tree.GetChildCount(parent));
    }

    [Case]
    public static void Moving_a_child_between_parents_updates_both()
    {
        var tree = new LayoutTree();
        var left = Add(tree, LayoutStyle.Default);
        var right = Add(tree, LayoutStyle.Default);
        var child = Add(tree, LayoutStyle.Default, left);
        tree.AppendChild(right, child);
        Assert.Equal(0, tree.GetChildCount(left));
        Assert.Equal(1, tree.GetChildCount(right));
        Assert.Equal(right, tree.GetParent(child));
        Assert.Equal(child, tree.GetChild(right, 0));
    }

    private sealed class GrowingText : ILayoutMeasure
    {
        public int Lines { get; set; } = 1;

        public float MinContentWidth => 10;

        public float MaxContentWidth => 10;

        public float HeightForWidth(float width) => 10 * Lines;
    }

    private static LayoutTree BuildTwoBranches(out int leafInA, out int leafInB, out int root)
    {
        var tree = new LayoutTree();
        var rootStyle = Sized(400, 400);
        rootStyle.FlexDirection = FlexDirection.Column;
        root = Add(tree, rootStyle);
        var branchStyle = Sized(400, 100);
        var a = Add(tree, branchStyle, root);
        var b = Add(tree, branchStyle, root);
        leafInA = Add(tree, Sized(50, 50), a);
        Add(tree, Sized(50, 50), a);
        leafInB = Add(tree, Sized(50, 50), b);
        Add(tree, Sized(50, 50), b);
        return tree;
    }
}
