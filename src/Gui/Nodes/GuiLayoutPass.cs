using System;
using System.Collections.Generic;
using DotNetGE.Ecs;
using DotNetGE.Gui.Layout;

namespace DotNetGE.Gui;

/// <summary>
/// The layout pass over GUI nodes (ADR 0012): it reads the <see cref="GuiNode"/> tree and each node's <see cref="GuiBox"/>, runs the flexbox engine of <see cref="LayoutTree"/> under every
/// <see cref="GuiRoot"/> and writes a screen-space <see cref="GuiRect"/> to every node. A Scroll Area's content is moved by its <see cref="GuiScroll"/> offset, which the pass clamps to the content it finds.
/// The engine keeps no state between calls except what this pass rebuilds, so the result depends only on the World and the Surface size, and a Snapshot restore needs nothing else.
/// </summary>
[UnstableApi]
public static class GuiLayoutPass
{
    /// <summary>
    /// Lays out every GUI tree in <paramref name="world"/>. A root with a zero size fills the Surface of <paramref name="surfaceWidth"/> by <paramref name="surfaceHeight"/> physical pixels
    /// divided by its scale.
    /// </summary>
    /// <param name="world">The World.</param>
    /// <param name="surfaceWidth">The Surface width in logical units (physical pixels divided by the display scale).</param>
    /// <param name="surfaceHeight">The Surface height in logical units.</param>
    public static void Compute(World world, float surfaceWidth, float surfaceHeight)
    {
        ArgumentNullException.ThrowIfNull(world);
        var index = GuiTreeIndex.Build(world);
        foreach (var root in index.Roots)
        {
            LayoutRoot(world, root, index, surfaceWidth, surfaceHeight);
        }
    }

    private static void LayoutRoot(World world, Entity root, GuiTreeIndex index, float surfaceWidth, float surfaceHeight)
    {
        var data = world.Get<GuiRoot>(root);
        var scale = data.Scale > 0f ? data.Scale : 1f;
        var width = data.Width > 0f ? data.Width : surfaceWidth / scale;
        var height = data.Height > 0f ? data.Height : surfaceHeight / scale;
        var tree = new LayoutTree();
        var handles = new Dictionary<Entity, int>();
        var hidden = new HashSet<Entity>();
        var order = new List<Entity>();
        Build(tree, root, index, handles, hidden, order, parentHidden: false, width, height);
        tree.Compute(handles[root], width, height);
        var origin = new Dictionary<int, (float X, float Y)>();
        foreach (var entity in order)
        {
            var handle = handles[entity];
            ref var rect = ref world.Get<GuiRect>(entity);
            if (hidden.Contains(entity))
            {
                rect = default;
                continue;
            }

            var local = tree.GetRect(handle);
            var parent = tree.Node(handle).LayoutParent;
            var (px, py) = parent >= 0 && origin.TryGetValue(parent, out var o) ? o : (0f, 0f);
            var x = px + local.X;
            var y = py + local.Y;
            origin[handle] = (x, y);
            rect = new GuiRect { X = x, Y = y, Width = local.Width, Height = local.Height };
        }

        foreach (var entity in order)
        {
            if (!hidden.Contains(entity) && index.Nodes[entity].Node.Role == GuiRole.ScrollArea && world.Has<GuiScroll>(entity))
            {
                Scroll(world, entity, index);
            }
        }
    }

    /// <summary>Measures a Scroll Area's content, clamps its offset to it and moves everything below the area by the offset.</summary>
    private static void Scroll(World world, Entity area, GuiTreeIndex index)
    {
        var bounds = world.Get<GuiRect>(area);
        var right = bounds.X;
        var bottom = bounds.Y;
        var below = new List<Entity>();
        Collect(index, area, below);
        foreach (var entity in below)
        {
            var rect = world.Get<GuiRect>(entity);
            if (rect.Width <= 0f && rect.Height <= 0f)
            {
                continue;
            }

            right = Math.Max(right, rect.X + rect.Width);
            bottom = Math.Max(bottom, rect.Y + rect.Height);
        }

        ref var scroll = ref world.Get<GuiScroll>(area);
        scroll.ContentWidth = right - bounds.X;
        scroll.ContentHeight = bottom - bounds.Y;
        scroll.X = Math.Clamp(scroll.X, 0f, Math.Max(0f, scroll.ContentWidth - bounds.Width));
        scroll.Y = Math.Clamp(scroll.Y, 0f, Math.Max(0f, scroll.ContentHeight - bounds.Height));
        if (scroll.X == 0f && scroll.Y == 0f)
        {
            return;
        }

        foreach (var entity in below)
        {
            ref var rect = ref world.Get<GuiRect>(entity);
            if (rect.Width <= 0f && rect.Height <= 0f)
            {
                continue;
            }

            rect.X -= scroll.X;
            rect.Y -= scroll.Y;
        }
    }

    private static void Collect(GuiTreeIndex index, Entity node, List<Entity> into)
    {
        foreach (var child in index.ChildrenOf(node))
        {
            into.Add(child);
            Collect(index, child, into);
        }
    }

    private static void Build(LayoutTree tree, Entity entity, GuiTreeIndex index, Dictionary<Entity, int> handles, HashSet<Entity> hidden, List<Entity> order, bool parentHidden, float width, float height)
    {
        var info = index.Nodes[entity];
        var handle = tree.CreateNode();
        handles[entity] = handle;
        order.Add(entity);
        var isHidden = parentHidden || (info.Node.Flags & GuiNodeFlags.Hidden) != 0;
        if (isHidden)
        {
            hidden.Add(entity);
        }

        var style = info.Box.Style;
        if (info.Node.Parent.IsNull)
        {
            // A root is as large as the tree says, whatever its own style asks for.
            style.Width = Length.Px(width);
            style.Height = Length.Px(height);
        }

        if (isHidden)
        {
            style.Display = LayoutDisplay.None;
        }

        tree.SetStyle(handle, style);
        foreach (var child in index.ChildrenOf(entity))
        {
            Build(tree, child, index, handles, hidden, order, isHidden, width, height);
            tree.AppendChild(handle, handles[child]);
        }
    }
}
