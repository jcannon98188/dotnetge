using System;
using System.Collections.Generic;
using System.Numerics;
using DotNetGE.Ecs;
using DotNetGE.Systems;

namespace DotNetGE.Transforms;

/// <summary>
/// The Systems of the Transform family (ADR 0011, ADR 0029): they give every Entity with a <see cref="LocalTransform"/> a <see cref="WorldTransform"/>, resolve it
/// through <see cref="ParentLink"/>s, and keep the <see cref="PreviousWorldTransform"/> of <see cref="Interpolated"/> Entities. A Game adds them to its Systems with
/// <see cref="Create"/>; Core has no generator, so they are built by hand.
/// </summary>
/// <remarks>
/// <para>
/// In each Fixed Update the Systems run in this order: ensure, capture, then every System of yours that ordered itself after <see cref="CaptureSet"/>, then
/// propagate. Gameplay that moves Entities in a Fixed Update must therefore be in the System Set <see cref="CaptureSet"/>'s successors: order it
/// <c>After(CaptureSet)</c> and <c>Before(PropagateSet)</c>, so the previous Transform is taken before it moves and the world Transform is resolved after.
/// Propagation also runs in Update, so a System that moves Entities there orders itself <c>Before(PropagateSet)</c>.
/// </para>
/// <para>
/// A parent link resolves like this: an Entity whose parent is destroyed, null or has neither a <see cref="LocalTransform"/> nor a <see cref="WorldTransform"/> is a
/// root. A parent with a <see cref="WorldTransform"/> and no <see cref="LocalTransform"/> contributes that world Transform as it stands (something else, such as
/// physics, writes it). Entities on a parent cycle are all roots, whichever of them is reached first, and their children hang from them.
/// </para>
/// </remarks>
[UnstableApi]
public static class TransformSystems
{
    /// <summary>The System Set of the System that adds the missing <see cref="WorldTransform"/> and <see cref="PreviousWorldTransform"/> Components.</summary>
    public const string EnsureSet = "DotNetGE.Transforms.Ensure";

    /// <summary>The System Set of the System that captures previous Transforms at the start of a Fixed Update. Order gameplay that moves Entities after it.</summary>
    public const string CaptureSet = "DotNetGE.Transforms.Capture";

    /// <summary>The System Set of the Systems that resolve world Transforms. Order gameplay that moves Entities before it.</summary>
    public const string PropagateSet = "DotNetGE.Transforms.Propagate";

    /// <summary>
    /// Creates the Transform Systems for one Game. Each call returns new descriptors with their own scratch memory, so two Games never share state; add the result to the Systems
    /// of the Game (or of the World) that uses Transforms.
    /// </summary>
    public static IReadOnlyList<SystemDescriptor> Create()
    {
        var propagator = new Propagator();
        ComponentDescriptor[] ensureReads = [LocalTransform.Descriptor, WorldTransform.Descriptor, Interpolated.Descriptor, PreviousWorldTransform.Descriptor];
        ComponentDescriptor[] propagateReads = [LocalTransform.Descriptor, ParentLink.Descriptor];
        ComponentDescriptor[] propagateWrites = [WorldTransform.Descriptor, PreviousWorldTransform.Descriptor];

        // An ordering constraint may only name a Set that has Systems in the same Phase, so the Update Phase, which has no capture, orders only against propagation.
        SystemDescriptor Ensure(string name, Phase phase, string[] before) => new(
            name,
            phase,
            (world, commands) => Propagator.EnsureComponents(world, commands!),
            reads: ensureReads,
            usesCommands: true,
            sets: [EnsureSet],
            before: before);

        SystemDescriptor Propagate(string name, Phase phase) => new(
            name,
            phase,
            (world, _) => propagator.Propagate(world),
            reads: [.. propagateReads, Interpolated.Descriptor],
            writes: propagateWrites,
            sets: [PropagateSet],
            after: [EnsureSet]);

        return
        [
            Ensure("DotNetGE.Transforms.EnsureFixed", Phase.FixedUpdate, [CaptureSet, PropagateSet]),
            new SystemDescriptor(
                "DotNetGE.Transforms.Capture",
                Phase.FixedUpdate,
                (world, _) => Propagator.CaptureCurrent(world),
                reads: [WorldTransform.Descriptor, Interpolated.Descriptor],
                writes: [PreviousWorldTransform.Descriptor],
                sets: [CaptureSet],
                after: [EnsureSet],
                before: [PropagateSet]),
            Propagate("DotNetGE.Transforms.PropagateFixed", Phase.FixedUpdate),
            Ensure("DotNetGE.Transforms.EnsureUpdate", Phase.Update, [PropagateSet]),
            Propagate("DotNetGE.Transforms.PropagateUpdate", Phase.Update),
        ];
    }

    /// <summary>The state and the algorithms behind the Systems. One per <see cref="Create"/>; its scratch memory is reused every run, and Systems that conflict never run at once.</summary>
    private sealed class Propagator
    {
        private readonly Dictionary<Entity, Matrix4x4> _resolved = [];
        private readonly List<Entity> _chain = [];
        private readonly HashSet<Entity> _inChain = [];

        public static void EnsureComponents(World world, CommandBuffer commands)
        {
            var missingWorld = new WorldTransform { Matrix = Matrix4x4.Identity };
            for (var a = 0; a < world.ArchetypeCount; a++)
            {
                var archetype = world.GetArchetype(a);
                var needsWorld = archetype.Has(LocalTransform.Descriptor) && !archetype.Has(WorldTransform.Descriptor);
                var needsPrevious = archetype.Has(Interpolated.Descriptor) && !archetype.Has(PreviousWorldTransform.Descriptor);
                if (!needsWorld && !needsPrevious)
                {
                    continue;
                }

                for (var c = 0; c < archetype.ChunkCount; c++)
                {
                    foreach (var entity in archetype.GetChunk(c).Entities)
                    {
                        if (needsWorld)
                        {
                            commands.Add(entity, in missingWorld);
                        }

                        if (needsPrevious)
                        {
                            commands.Add(entity, default(PreviousWorldTransform));
                        }
                    }
                }
            }
        }

        public static void CaptureCurrent(World world)
        {
            for (var a = 0; a < world.ArchetypeCount; a++)
            {
                var archetype = world.GetArchetype(a);
                if (!archetype.Has(Interpolated.Descriptor) || !archetype.Has(PreviousWorldTransform.Descriptor) || !archetype.Has(WorldTransform.Descriptor))
                {
                    continue;
                }

                for (var c = 0; c < archetype.ChunkCount; c++)
                {
                    var chunk = archetype.GetChunk(c);
                    var previous = chunk.GetColumn<PreviousWorldTransform>();
                    var worlds = chunk.GetColumn<WorldTransform>();
                    for (var i = 0; i < previous.Length; i++)
                    {
                        // A previous Transform that was never set belongs to an Entity whose world Transform has not been resolved yet: propagation sets it, so the
                        // Entity starts out drawn where it is rather than sliding in from the origin.
                        if (previous[i].HasValue)
                        {
                            previous[i] = TransformMath.Capture(worlds[i]);
                        }
                    }
                }
            }
        }

        public void Propagate(World world)
        {
            _resolved.Clear();
            var hasHierarchy = false;
            for (var a = 0; a < world.ArchetypeCount; a++)
            {
                var archetype = world.GetArchetype(a);
                if (!archetype.Has(LocalTransform.Descriptor) || !archetype.Has(WorldTransform.Descriptor))
                {
                    continue;
                }

                if (archetype.Has(ParentLink.Descriptor))
                {
                    hasHierarchy = true;
                    continue;
                }

                for (var c = 0; c < archetype.ChunkCount; c++)
                {
                    var chunk = archetype.GetChunk(c);
                    var locals = chunk.GetColumn<LocalTransform>();
                    var worlds = chunk.GetColumn<WorldTransform>();
                    for (var i = 0; i < locals.Length; i++)
                    {
                        worlds[i].Matrix = TransformMath.Compose(locals[i].Position, locals[i].Rotation, locals[i].Scale);
                    }
                }
            }

            if (hasHierarchy)
            {
                for (var a = 0; a < world.ArchetypeCount; a++)
                {
                    var archetype = world.GetArchetype(a);
                    if (!archetype.Has(LocalTransform.Descriptor) || !archetype.Has(WorldTransform.Descriptor) || !archetype.Has(ParentLink.Descriptor))
                    {
                        continue;
                    }

                    for (var c = 0; c < archetype.ChunkCount; c++)
                    {
                        foreach (var entity in archetype.GetChunk(c).Entities)
                        {
                            Resolve(world, entity);
                        }
                    }
                }
            }

            for (var a = 0; a < world.ArchetypeCount; a++)
            {
                var archetype = world.GetArchetype(a);
                if (!archetype.Has(Interpolated.Descriptor) || !archetype.Has(PreviousWorldTransform.Descriptor) || !archetype.Has(WorldTransform.Descriptor))
                {
                    continue;
                }

                for (var c = 0; c < archetype.ChunkCount; c++)
                {
                    var chunk = archetype.GetChunk(c);
                    var previous = chunk.GetColumn<PreviousWorldTransform>();
                    var worlds = chunk.GetColumn<WorldTransform>();
                    for (var i = 0; i < previous.Length; i++)
                    {
                        if (!previous[i].HasValue)
                        {
                            previous[i] = TransformMath.Capture(worlds[i]);
                        }
                    }
                }
            }
        }

        /// <summary>Resolves the world matrix of <paramref name="start"/>, an Entity with a parent link, and of every ancestor above it that has not been resolved yet.</summary>
        private void Resolve(World world, Entity start)
        {
            if (_resolved.ContainsKey(start))
            {
                return;
            }

            _chain.Clear();
            _inChain.Clear();
            var next = start;
            Matrix4x4 above = default;
            var hasAbove = false;
            while (true)
            {
                _chain.Add(next);
                _inChain.Add(next);
                var parent = world.Get<ParentLink>(next).Value;
                if (parent.IsNull || !world.IsAlive(parent) || !TryParentWorld(world, parent, out var parentWorld, out var climb))
                {
                    break;
                }

                if (!climb)
                {
                    above = parentWorld;
                    hasAbove = true;
                    break;
                }

                if (_resolved.TryGetValue(parent, out parentWorld))
                {
                    above = parentWorld;
                    hasAbove = true;
                    break;
                }

                if (_inChain.Contains(parent))
                {
                    // The chain came back to an Entity it already holds, so that Entity and everything after it in the chain is on a cycle. Each is a root; resolving them
                    // here, from their local Transforms alone, makes the result the same whichever of them was reached first.
                    var cycleStart = _chain.IndexOf(parent);
                    for (var i = cycleStart; i < _chain.Count; i++)
                    {
                        var member = _chain[i];
                        var matrix = LocalMatrix(world, member);
                        world.Get<WorldTransform>(member).Matrix = matrix;
                        _resolved[member] = matrix;
                    }

                    above = _resolved[parent];
                    hasAbove = true;
                    _chain.RemoveRange(cycleStart, _chain.Count - cycleStart);
                    break;
                }

                next = parent;
            }

            for (var i = _chain.Count - 1; i >= 0; i--)
            {
                var entity = _chain[i];
                var matrix = LocalMatrix(world, entity);
                if (hasAbove)
                {
                    matrix *= above;
                }

                world.Get<WorldTransform>(entity).Matrix = matrix;
                _resolved[entity] = matrix;
                above = matrix;
                hasAbove = true;
            }
        }

        /// <summary>
        /// The world matrix of <paramref name="parent"/> as a parent. <paramref name="climb"/> is true when the Entity has its own parent link and so may not be resolved yet;
        /// false means <paramref name="parentWorld"/> is final. Returns false when the parent contributes nothing (the child is a root).
        /// </summary>
        private static bool TryParentWorld(World world, Entity parent, out Matrix4x4 parentWorld, out bool climb)
        {
            parentWorld = default;
            climb = false;
            var hasLocal = world.Has<LocalTransform>(parent);
            if (hasLocal && world.Has<WorldTransform>(parent))
            {
                if (world.Has<ParentLink>(parent))
                {
                    climb = true;
                    return true;
                }

                // A root with a Transform: the first pass has already resolved it.
                parentWorld = world.Get<WorldTransform>(parent).Matrix;
                return true;
            }

            if (!hasLocal && world.TryGet(parent, out WorldTransform external))
            {
                parentWorld = external.Matrix;
                return true;
            }

            return false;
        }

        private static Matrix4x4 LocalMatrix(World world, Entity entity)
        {
            ref readonly var local = ref world.Get<LocalTransform>(entity);
            return TransformMath.Compose(local.Position, local.Rotation, local.Scale);
        }
    }
}
