using System;
using System.Collections.Generic;
using System.Numerics;
using DotNetGE.Assets;
using DotNetGE.Ecs;
using DotNetGE.Graphics;
using DotNetGE.Systems;
using DotNetGE.Transforms;

namespace DotNetGE.Animation;

/// <summary>
/// The skeletal animation System (ADR 0028): it runs in the Update Phase on variable time, after the Transform propagation, and for every <see cref="Animator"/> advances the playing slots, evaluates the slots into the
/// Entity's <see cref="SkeletonPose"/> (see <see cref="Poses"/>), solves the <see cref="IkConstraint"/>s against the world Transforms of that propagation, publishes the Skin Palette (see
/// <see cref="SkinPalettes"/>), and finally writes the world Transforms of <see cref="Socket"/>ed Entities from their joints and re-resolves the Entities below them. It is not a Prediction Set member: animation is cosmetic and a
/// Server can leave it out. A Game that uses it must also add <see cref="TransformSystems.Create"/>.
/// </summary>
[UnstableApi]
public static class SkeletalAnimationSystems
{
    /// <summary>The name of the System <see cref="Create"/> returns.</summary>
    public const string UpdateSystemName = "DotNetGE.Animation.UpdateSkeletons";

    /// <summary>The System Set of the skeletal animation System. Order Systems that read Poses or Socketed Transforms after it.</summary>
    public const string AnimationSet = "DotNetGE.Animation.Skeletal";

    /// <summary>
    /// Makes the System. <paramref name="assets"/> gives the Asset Service the skeletons and clips load from (an Animator whose skeleton is not loaded has no pose, and a slot whose clip is not loaded is left out),
    /// and <paramref name="delta"/> the time since the previous Frame (the Time Service's <c>Delta</c>). They are delegates because a Game builds its Services after its Systems.
    /// </summary>
    public static IReadOnlyList<SystemDescriptor> Create(Func<AssetService?> assets, Func<TimeSpan> delta)
    {
        ArgumentNullException.ThrowIfNull(assets);
        ArgumentNullException.ThrowIfNull(delta);
        var runner = new Runner();
        return
        [
            new SystemDescriptor(
                UpdateSystemName,
                Phase.Update,
                (world, _) =>
                {
                    var poses = Poses.Of(world);
                    var palettes = SkinPalettes.Of(world);
                    if (assets() is { } service)
                    {
                        runner.Run(world, service, delta().TotalSeconds, poses, palettes);
                    }
                    else
                    {
                        runner.Run(world, null, 0, poses, palettes);
                    }
                },
                reads: [IkConstraint.Descriptor, Socket.Descriptor, ParentLink.Descriptor, LocalTransform.Descriptor],
                writes: [Animator.Descriptor, WorldTransform.Descriptor],
                isExclusive: true,
                sets: [AnimationSet],
                after: [TransformSystems.PropagateSet]),
        ];
    }

    private sealed class Runner
    {
        private readonly PoseLayer[] _layers = new PoseLayer[Animator.SlotCount];
        private readonly List<IkConstraint> _constraints = [];
        private readonly List<Entity> _sockets = [];
        private readonly List<Entity> _needsWorld = [];
        private readonly List<Entity> _children = [];
        private readonly Dictionary<Entity, Matrix4x4> _resolved = [];
        private readonly HashSet<Entity> _visiting = [];
        private readonly HashSet<Entity> _socketSet = [];

        public void Run(World world, AssetService? assets, double deltaSeconds, Poses poses, SkinPalettes palettes)
        {
            poses.Begin();
            if (!(deltaSeconds > 0))
            {
                deltaSeconds = 0;
            }

            if (assets is not null)
            {
                Evaluate(world, assets, deltaSeconds, poses);
                SolveConstraints(world, poses);
            }

            foreach (var stale in poses.Sweep())
            {
                palettes.Remove(stale);
            }

            foreach (var (entity, pose) in poses.Entries())
            {
                palettes.Publish(entity, pose.Skin, pose.Morph);
            }

            PlaceSockets(world, poses);
        }

        private void Evaluate(World world, AssetService assets, double deltaSeconds, Poses poses)
        {
            for (var a = 0; a < world.ArchetypeCount; a++)
            {
                var archetype = world.GetArchetype(a);
                if (!archetype.Has(Animator.Descriptor))
                {
                    continue;
                }

                for (var c = 0; c < archetype.ChunkCount; c++)
                {
                    var chunk = archetype.GetChunk(c);
                    var entities = chunk.Entities;
                    var animators = chunk.GetColumn<Animator>();
                    for (var i = 0; i < animators.Length; i++)
                    {
                        ref var animator = ref animators[i];
                        if (animator.Skeleton.IsNull || !assets.TryGet(animator.Skeleton, out var skeleton) || skeleton is null)
                        {
                            continue;
                        }

                        var count = 0;
                        var rootPosition = Vector3.Zero;
                        var rootRotation = Quaternion.Identity;
                        for (var s = 0; s < Animator.SlotCount; s++)
                        {
                            ref var slot = ref animator.Slot(s);
                            if (slot.Clip.IsNull || !assets.TryGet(slot.Clip, out var clip) || clip is null)
                            {
                                continue;
                            }

                            if ((slot.Flags & AnimationSlotFlags.Playing) != 0)
                            {
                                var speed = slot.Speed > 0 ? slot.Speed : 0;
                                var before = slot.Time;
                                slot.Time = clip.Wrap(slot.Time + deltaSeconds * speed);

                                // Root motion comes from the slots that pose the whole skeleton and replace the pose; a masked or additive slot leaves the Entity where it is.
                                if (clip.HasRootMotion && slot.Weight > 0 && slot.Mask == 0 && (slot.Flags & AnimationSlotFlags.Additive) == 0 && deltaSeconds * speed > 0)
                                {
                                    clip.RootDelta(before, deltaSeconds * speed, out var move, out var turn);
                                    rootPosition += move * slot.Weight;
                                    rootRotation = Quaternion.Normalize(Quaternion.Concatenate(Quaternion.Slerp(Quaternion.Identity, turn, Math.Min(slot.Weight, 1f)), rootRotation));
                                }
                            }

                            if (slot.Weight > 0)
                            {
                                _layers[count++] = new PoseLayer(clip, slot.Time, slot.Weight, slot.Mask - 1, (slot.Flags & AnimationSlotFlags.Additive) != 0);
                            }
                        }

                        animator.RootPosition = rootPosition;
                        animator.RootRotation = rootRotation;
                        poses.Acquire(entities[i], skeleton).Evaluate(_layers.AsSpan(0, count));
                        Array.Clear(_layers);
                    }
                }
            }
        }

        private void SolveConstraints(World world, Poses poses)
        {
            _constraints.Clear();
            for (var a = 0; a < world.ArchetypeCount; a++)
            {
                var archetype = world.GetArchetype(a);
                if (!archetype.Has(IkConstraint.Descriptor))
                {
                    continue;
                }

                for (var c = 0; c < archetype.ChunkCount; c++)
                {
                    foreach (var constraint in archetype.GetChunk(c).GetColumn<IkConstraint>())
                    {
                        _constraints.Add(constraint);
                    }
                }
            }

            foreach (var constraint in _constraints)
            {
                if (!(constraint.Weight > 0) || !poses.TryGet(constraint.Skeleton, out var pose) || pose.Skeleton.FindChain(constraint.Chain) is not { } chain)
                {
                    continue;
                }

                var root = world.TryGet(constraint.Skeleton, out WorldTransform rootWorld) ? rootWorld.Matrix : Matrix4x4.Identity;
                if (!Matrix4x4.Invert(root, out var toModel) || !TryModelPoint(world, constraint.Target, toModel, out var target))
                {
                    continue;
                }

                Vector3? pole = TryModelPoint(world, constraint.Pole, toModel, out var poleModel) ? poleModel : null;
                IkSolvers.Solve(pose, chain, target, pole, constraint.Weight);
            }
        }

        private static bool TryModelPoint(World world, Entity entity, Matrix4x4 toModel, out Vector3 point)
        {
            point = default;
            if (entity.IsNull || !world.IsAlive(entity) || !world.TryGet(entity, out WorldTransform transform))
            {
                return false;
            }

            point = Vector3.Transform(transform.Position, toModel);
            return true;
        }

        private void PlaceSockets(World world, Poses poses)
        {
            _sockets.Clear();
            _needsWorld.Clear();
            for (var a = 0; a < world.ArchetypeCount; a++)
            {
                var archetype = world.GetArchetype(a);
                if (!archetype.Has(Socket.Descriptor) || !archetype.Has(ParentLink.Descriptor))
                {
                    continue;
                }

                var hasWorld = archetype.Has(WorldTransform.Descriptor);
                for (var c = 0; c < archetype.ChunkCount; c++)
                {
                    foreach (var entity in archetype.GetChunk(c).Entities)
                    {
                        (hasWorld ? _sockets : _needsWorld).Add(entity);
                    }
                }
            }

            // A Socket is given its world Transform here, so the Game does not have to add one.
            foreach (var entity in _needsWorld)
            {
                world.Add(entity, new WorldTransform { Matrix = Matrix4x4.Identity });
                _sockets.Add(entity);
            }

            if (_sockets.Count == 0)
            {
                return;
            }

            _resolved.Clear();
            _socketSet.Clear();
            foreach (var entity in _sockets)
            {
                var socket = world.Get<Socket>(entity);
                var parent = world.Get<ParentLink>(entity).Value;
                if (parent.IsNull || !poses.TryGet(parent, out var pose) || socket.Joint < 0 || socket.Joint >= pose.Model.Length)
                {
                    continue;
                }

                var rotation = socket.Rotation == default ? Quaternion.Identity : Quaternion.Normalize(socket.Rotation);
                var offset = Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(socket.Position);
                var root = world.TryGet(parent, out WorldTransform rootWorld) ? rootWorld.Matrix : Matrix4x4.Identity;
                var matrix = offset * pose.Model[socket.Joint] * root;
                world.Get<WorldTransform>(entity).Matrix = matrix;
                _resolved[entity] = matrix;
                _socketSet.Add(entity);
            }

            if (_resolved.Count == 0)
            {
                return;
            }

            // The Entities below a Socket were resolved by the first propagation from the Socket's world Transform of the previous Frame; resolve them again from this one.
            _children.Clear();
            for (var a = 0; a < world.ArchetypeCount; a++)
            {
                var archetype = world.GetArchetype(a);
                if (!archetype.Has(ParentLink.Descriptor) || !archetype.Has(LocalTransform.Descriptor) || !archetype.Has(WorldTransform.Descriptor))
                {
                    continue;
                }

                for (var c = 0; c < archetype.ChunkCount; c++)
                {
                    foreach (var entity in archetype.GetChunk(c).Entities)
                    {
                        _children.Add(entity);
                    }
                }
            }

            _visiting.Clear();
            foreach (var entity in _children)
            {
                if (TryResolve(world, entity, out var matrix))
                {
                    world.Get<WorldTransform>(entity).Matrix = matrix;
                }
            }
        }

        /// <summary>The new world matrix of <paramref name="entity"/> when it hangs below a Socket, found by walking up its parent links.</summary>
        private bool TryResolve(World world, Entity entity, out Matrix4x4 matrix)
        {
            if (_resolved.TryGetValue(entity, out matrix))
            {
                return !_socketSet.Contains(entity);
            }

            matrix = default;
            if (!_visiting.Add(entity))
            {
                return false;
            }

            var found = false;
            var parent = world.Get<ParentLink>(entity).Value;
            if (!parent.IsNull && world.IsAlive(parent))
            {
                Matrix4x4 above = default;
                if (_socketSet.Contains(parent))
                {
                    above = _resolved[parent];
                    found = true;
                }
                else if (world.Has<ParentLink>(parent) && world.Has<LocalTransform>(parent) && world.Has<WorldTransform>(parent))
                {
                    found = TryResolve(world, parent, out above);
                }

                if (found)
                {
                    ref readonly var local = ref world.Get<LocalTransform>(entity);
                    matrix = TransformMath.Compose(local.Position, local.Rotation, local.Scale) * above;
                    _resolved[entity] = matrix;
                }
            }

            _visiting.Remove(entity);
            return found;
        }
    }
}
