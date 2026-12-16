using System;
using System.Collections.Generic;
using DotNetGE.Ecs;
using DotNetGE.Gui.Layout;

namespace DotNetGE.Gui;

/// <summary>
/// The layout pass over GUI nodes (ADR 0012): it reads the <see cref="GuiNode"/> tree and each node's <see cref="GuiBox"/>, runs the flexbox engine of <see cref="LayoutTree"/> under every
/// <see cref="GuiRoot"/> and writes a screen-space <see cref="GuiRect"/> to every node. The engine keeps no state between calls except what this pass rebuilds, so the result depends only on
/// the World and the Surface size, and a Snapshot restore needs nothing else.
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
        var nodes = new Dictionary<Entity, Info>();
        var roots = new List<Entity>();
        Gather(world, nodes, roots);
        var children = new Dictionary<Entity, List<Entity>>();
        foreach (var (entity, info) in nodes)
        {
            if (info.Node.Parent.IsNull || !nodes.ContainsKey(info.Node.Parent))
            {
                if (world.Has<GuiRoot>(entity) && !roots.Contains(entity))
                {
                    roots.Add(entity);
                }

                continue;
            }

            if (!children.TryGetValue(info.Node.Parent, out var list))
            {
                children[info.Node.Parent] = list = [];
            }

            list.Add(entity);
        }

        foreach (var list in children.Values)
        {
            list.Sort((a, b) =>
            {
                var order = nodes[a].Node.Sibling.CompareTo(nodes[b].Node.Sibling);
                return order != 0 ? order : a.Index.CompareTo(b.Index);
            });
        }

        roots.Sort((a, b) => a.Index.CompareTo(b.Index));
        foreach (var root in roots)
        {
            LayoutRoot(world, root, nodes, children, surfaceWidth, surfaceHeight);
        }
    }

    private static void LayoutRoot(World world, Entity root, Dictionary<Entity, Info> nodes, Dictionary<Entity, List<Entity>> children, float surfaceWidth, float surfaceHeight)
    {
        var data = world.Get<GuiRoot>(root);
        var scale = data.Scale > 0f ? data.Scale : 1f;
        var width = data.Width > 0f ? data.Width : surfaceWidth / scale;
        var height = data.Height > 0f ? data.Height : surfaceHeight / scale;
        var tree = new LayoutTree();
        var handles = new Dictionary<Entity, int>();
        var order = new List<Entity>();
        Build(tree, root, nodes, children, handles, order, hidden: false, isRoot: true, width, height);
        tree.Compute(handles[root], width, height);
        var origin = new Dictionary<int, (float X, float Y)>();
        foreach (var entity in order)
        {
            var handle = handles[entity];
            ref var rect = ref world.Get<GuiRect>(entity);
            if (nodes[entity].Hidden)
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
    }

    private static void Build(LayoutTree tree, Entity entity, Dictionary<Entity, Info> nodes, Dictionary<Entity, List<Entity>> children, Dictionary<Entity, int> handles, List<Entity> order, bool hidden, bool isRoot, float width, float height)
    {
        var info = nodes[entity];
        var handle = tree.CreateNode();
        handles[entity] = handle;
        order.Add(entity);
        info.Hidden = hidden || (info.Node.Flags & GuiNodeFlags.Hidden) != 0;
        nodes[entity] = info;
        var style = info.Box.Style;
        if (isRoot)
        {
            style.Width = Length.Px(width);
            style.Height = Length.Px(height);
        }

        if (info.Hidden)
        {
            style.Display = LayoutDisplay.None;
        }

        tree.SetStyle(handle, style);
        if (!children.TryGetValue(entity, out var list))
        {
            return;
        }

        foreach (var child in list)
        {
            Build(tree, child, nodes, children, handles, order, info.Hidden, isRoot: false, width, height);
            tree.AppendChild(handle, handles[child]);
        }
    }

    private static void Gather(World world, Dictionary<Entity, Info> nodes, List<Entity> roots)
    {
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (!archetype.Has(GuiNode.Descriptor) || !archetype.Has(GuiBox.Descriptor) || !archetype.Has(GuiRect.Descriptor))
            {
                continue;
            }

            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.GetChunk(c);
                var entities = chunk.Entities;
                var columnNodes = chunk.GetColumn<GuiNode>();
                var boxes = chunk.GetColumn<GuiBox>();
                for (var i = 0; i < entities.Length; i++)
                {
                    nodes[entities[i]] = new Info { Node = columnNodes[i], Box = boxes[i] };
                }
            }
        }
    }

    private struct Info
    {
        public GuiNode Node;
        public GuiBox Box;
        public bool Hidden;
    }
}
