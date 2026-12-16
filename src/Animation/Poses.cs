using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DotNetGE.Ecs;

namespace DotNetGE.Animation;

/// <summary>
/// The Pose cache (ADR 0028): the <see cref="SkeletonPose"/> of every Entity with an <see cref="Animator"/>, a derived per-World table that the animation System rebuilds every Frame and that is never stored in a
/// Snapshot (it is like the Physics Scene). Entities that are destroyed, lose their Animator or whose skeleton is not loaded drop out of it at the next Frame.
/// </summary>
[UnstableApi]
public sealed class Poses
{
    private static readonly ConditionalWeakTable<World, Poses> Tables = new();

    private readonly Dictionary<Entity, Entry> _poses = [];
    private readonly List<Entity> _stale = [];
    private int _generation;

    private struct Entry
    {
        public SkeletonPose Pose;
        public int Seen;
    }

    /// <summary>The cache of <paramref name="world"/>.</summary>
    public static Poses Of(World world)
    {
        ArgumentNullException.ThrowIfNull(world);
        return Tables.GetValue(world, static _ => new Poses());
    }

    /// <summary>How many Entities have a pose.</summary>
    public int Count => _poses.Count;

    /// <summary>Gets the pose built for <paramref name="entity"/> in the last Frame the animation System ran.</summary>
    public bool TryGet(Entity entity, out SkeletonPose pose)
    {
        if (_poses.TryGetValue(entity, out var entry))
        {
            pose = entry.Pose;
            return true;
        }

        pose = null!;
        return false;
    }

    /// <summary>Starts a Frame of the animation System.</summary>
    internal void Begin() => _generation++;

    /// <summary>The pose of <paramref name="entity"/> for this Frame, made again when its skeleton changed, and marked as seen.</summary>
    internal SkeletonPose Acquire(Entity entity, Skeleton skeleton)
    {
        if (!_poses.TryGetValue(entity, out var entry) || !ReferenceEquals(entry.Pose.Skeleton, skeleton))
        {
            entry.Pose = new SkeletonPose(skeleton);
        }

        entry.Seen = _generation;
        _poses[entity] = entry;
        return entry.Pose;
    }

    /// <summary>Drops the poses that were not acquired this Frame and returns them so their palettes can go too.</summary>
    internal List<Entity> Sweep()
    {
        _stale.Clear();
        foreach (var (entity, entry) in _poses)
        {
            if (entry.Seen != _generation)
            {
                _stale.Add(entity);
            }
        }

        foreach (var entity in _stale)
        {
            _poses.Remove(entity);
        }

        return _stale;
    }

    internal IEnumerable<KeyValuePair<Entity, SkeletonPose>> Entries()
    {
        foreach (var (entity, entry) in _poses)
        {
            yield return new KeyValuePair<Entity, SkeletonPose>(entity, entry.Pose);
        }
    }
}
