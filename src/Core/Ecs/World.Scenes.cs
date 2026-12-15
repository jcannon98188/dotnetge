using System.Collections.Generic;

namespace DotNetGE.Ecs;

public sealed unsafe partial class World
{
    /// <summary>True when <paramref name="entity"/> has a Component marked replicated (ADR 0005). The entity must be alive.</summary>
    internal bool HasReplicatedComponent(Entity entity)
    {
        foreach (var type in _archetypes[_slots[entity.Index].Archetype].Types)
        {
            if (type.IsReplicated)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Every Entity that descends from <paramref name="root"/> through <see cref="ParentLink"/>, children before the Entities they hang from (the order does not matter to a destroy).
    /// It reads the parent links of the whole World once: a Scene instance is destroyed rarely compared to how often it is read.
    /// </summary>
    private List<Entity> DescendantsOf(Entity root)
    {
        var children = new Dictionary<ulong, List<Entity>>();
        var linkDescriptor = ParentLink.Descriptor;
        foreach (var archetype in _archetypes)
        {
            if (archetype.EntityCount == 0 || !archetype.Has(linkDescriptor))
            {
                continue;
            }

            var offset = archetype.ColumnOffset(linkDescriptor);
            for (var row = 0; row < archetype.EntityCount; row++)
            {
                var chunk = archetype.Chunks[row / archetype.Capacity];
                var at = row % archetype.Capacity;
                var child = ((Entity*)chunk.Base)[at];
                var parent = ((ParentLink*)(chunk.Base + offset))[at].Value;
                if (!children.TryGetValue(parent.Value, out var list))
                {
                    list = [];
                    children.Add(parent.Value, list);
                }

                list.Add(child);
            }
        }

        var result = new List<Entity>();
        var pending = new Stack<Entity>();
        var seen = new HashSet<ulong> { root.Value };
        pending.Push(root);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (!children.TryGetValue(current.Value, out var list))
            {
                continue;
            }

            foreach (var child in list)
            {
                if (seen.Add(child.Value))
                {
                    result.Add(child);
                    pending.Push(child);
                }
            }
        }

        result.Reverse();
        return result;
    }
}
