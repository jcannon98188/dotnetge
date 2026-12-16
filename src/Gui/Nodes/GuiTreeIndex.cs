using System;
using System.Collections.Generic;
using DotNetGE.Ecs;

namespace DotNetGE.Gui;

/// <summary>
/// A read-only index of the GUI trees of a World, rebuilt on demand: every node with its <see cref="GuiNode"/> and <see cref="GuiBox"/>, its children in draw order (by <see cref="GuiNode.Sibling"/>, then
/// creation order) and the roots in creation order. Nothing is kept between builds, so the index depends only on the World and a Snapshot restore needs nothing else.
/// </summary>
internal sealed class GuiTreeIndex
{
    public readonly struct Info
    {
        public Info(GuiNode node, GuiBox box)
        {
            Node = node;
            Box = box;
        }

        public GuiNode Node { get; }

        public GuiBox Box { get; }
    }

    private static readonly List<Entity> NoChildren = [];

    private readonly Dictionary<Entity, Info> _nodes = [];
    private readonly Dictionary<Entity, List<Entity>> _children = [];
    private readonly List<Entity> _roots = [];

    public IReadOnlyDictionary<Entity, Info> Nodes => _nodes;

    /// <summary>The GUI Roots in creation order.</summary>
    public IReadOnlyList<Entity> Roots => _roots;

    public IReadOnlyList<Entity> ChildrenOf(Entity node) => _children.TryGetValue(node, out var list) ? list : NoChildren;

    public static GuiTreeIndex Build(World world)
    {
        ArgumentNullException.ThrowIfNull(world);
        var index = new GuiTreeIndex();
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (!archetype.Has(GuiNode.Descriptor) || !archetype.Has(GuiBox.Descriptor) || !archetype.Has(GuiRect.Descriptor))
            {
                continue;
            }

            var isRoot = archetype.Has(GuiRoot.Descriptor);
            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.GetChunk(c);
                var entities = chunk.Entities;
                var columnNodes = chunk.GetColumn<GuiNode>();
                var boxes = chunk.GetColumn<GuiBox>();
                for (var i = 0; i < entities.Length; i++)
                {
                    index._nodes[entities[i]] = new Info(columnNodes[i], boxes[i]);
                    if (isRoot)
                    {
                        index._roots.Add(entities[i]);
                    }
                }
            }
        }

        foreach (var (entity, info) in index._nodes)
        {
            var parent = info.Node.Parent;
            if (parent.IsNull || !index._nodes.ContainsKey(parent))
            {
                continue;
            }

            if (!index._children.TryGetValue(parent, out var list))
            {
                index._children[parent] = list = [];
            }

            list.Add(entity);
        }

        foreach (var list in index._children.Values)
        {
            list.Sort((x, y) =>
            {
                var order = index._nodes[x].Node.Sibling.CompareTo(index._nodes[y].Node.Sibling);
                return order != 0 ? order : x.Index.CompareTo(y.Index);
            });
        }

        index._roots.Sort((x, y) => x.Index.CompareTo(y.Index));
        return index;
    }
}
