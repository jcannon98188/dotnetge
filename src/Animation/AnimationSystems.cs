using System;
using System.Collections.Generic;
using DotNetGE.Assets;
using DotNetGE.Ecs;
using DotNetGE.Graphics;
using DotNetGE.Systems;

namespace DotNetGE.Animation;

/// <summary>
/// The animation System (ADR 0028): it runs in the Update Phase on variable time, never in a Fixed Update, advances every <see cref="SpriteAnimator"/> by the Frame's elapsed time and its own speed, writes the
/// current sprite of the clip into the Entity's <see cref="Sprite"/> (when it has one) and raises the clip's Animation Events into <see cref="AnimationEvents"/>. A Game registers the descriptor returned by
/// <see cref="Create"/> next to its other Systems. The state lives in the Components only, so the System is the same on a Server (which can leave it out) and on a rolled-back World.
/// </summary>
[UnstableApi]
public static class AnimationSystems
{
    /// <summary>The name of the System <see cref="Create"/> returns.</summary>
    public const string UpdateSystemName = "DotNetGE.Animation.UpdateSpriteAnimators";

    /// <summary>
    /// Makes the System. <paramref name="assets"/> gives the Asset Service the clips load from (a clip that is not loaded yet leaves its animator where it is), <paramref name="delta"/> the time since the previous Frame (the
    /// Time Service's <c>Delta</c>) and <paramref name="frameCount"/> the number of the Frame (its <c>FrameCount</c>). They are delegates because a Game builds its Services after its Systems.
    /// </summary>
    public static IReadOnlyList<SystemDescriptor> Create(Func<AssetService?> assets, Func<TimeSpan> delta, Func<long> frameCount)
    {
        ArgumentNullException.ThrowIfNull(assets);
        ArgumentNullException.ThrowIfNull(delta);
        ArgumentNullException.ThrowIfNull(frameCount);
        var crossings = new List<double>();
        var found = new List<(double At, int Marker)>();
        return
        [
            new SystemDescriptor(
                UpdateSystemName,
                Phase.Update,
                (world, _) =>
                {
                    var events = AnimationEvents.Begin(world);
                    if (assets() is { } service)
                    {
                        Update(world, service, delta().TotalSeconds, frameCount(), events, crossings, found);
                    }
                },
                reads: [],
                writes: [SpriteAnimator.Descriptor, Sprite.Descriptor],
                isExclusive: true),
        ];
    }

    /// <summary>
    /// Advances every animator of <paramref name="world"/> by <paramref name="deltaSeconds"/> and appends the Animation Events to <paramref name="events"/>. It is what the System runs, public for Cases and tools.
    /// </summary>
    public static void Update(World world, AssetService assets, double deltaSeconds, long frame, List<AnimationEvent> events)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(assets);
        ArgumentNullException.ThrowIfNull(events);
        Update(world, assets, deltaSeconds, frame, events, [], []);
    }

    private static void Update(World world, AssetService assets, double deltaSeconds, long frame, List<AnimationEvent> events, List<double> crossings, List<(double At, int Marker)> found)
    {
        if (!(deltaSeconds > 0))
        {
            deltaSeconds = 0;
        }

        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (!archetype.Has(SpriteAnimator.Descriptor))
            {
                continue;
            }

            var hasSprite = archetype.Has(Sprite.Descriptor);
            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.GetChunk(c);
                var entities = chunk.Entities;
                var animators = chunk.GetColumn<SpriteAnimator>();
                var sprites = hasSprite ? chunk.GetColumn<Sprite>() : default;
                for (var i = 0; i < animators.Length; i++)
                {
                    ref var animator = ref animators[i];
                    if (animator.Clip.IsNull || !assets.TryGet(animator.Clip, out var clip) || clip is null)
                    {
                        continue;
                    }

                    if (animator.Clip != animator.ActiveClip)
                    {
                        animator.ActiveClip = animator.Clip;
                        animator.Elapsed = 0;
                        animator.Frame = -1;
                        animator.Flags &= ~(SpriteAnimatorFlags.Started | SpriteAnimatorFlags.Finished);
                    }

                    var playback = clip.Playback;
                    var before = playback.Normalize(animator.Elapsed);
                    var after = before;
                    if ((animator.Flags & SpriteAnimatorFlags.Playing) != 0)
                    {
                        var speed = animator.Speed > 0 ? animator.Speed : 0;
                        after = playback.Normalize(before + deltaSeconds * speed);
                        Raise(entities[i], animator.Clip, clip, before, after, (animator.Flags & SpriteAnimatorFlags.Started) == 0, frame, events, crossings, found);
                        animator.Flags |= SpriteAnimatorFlags.Started;
                        if (playback.IsFinished(after))
                        {
                            animator.Flags = (animator.Flags & ~SpriteAnimatorFlags.Playing) | SpriteAnimatorFlags.Finished;
                        }
                    }

                    animator.Elapsed = after;
                    var showing = clip.FrameAt(playback.Position(after, out _));
                    if (showing != animator.Frame)
                    {
                        animator.Frame = showing;
                        if (hasSprite)
                        {
                            sprites[i].Image = clip.Frames[showing].Image;
                        }
                    }
                }
            }
        }
    }

    private static void Raise(Entity entity, AssetRef<SpriteClip> reference, SpriteClip clip, double before, double after, bool includeStart, long frame, List<AnimationEvent> events, List<double> crossings, List<(double At, int Marker)> found)
    {
        if (clip.Markers.Count == 0)
        {
            return;
        }

        found.Clear();
        for (var m = 0; m < clip.Markers.Count; m++)
        {
            crossings.Clear();
            clip.Playback.AppendCrossings(clip.Markers[m].Time, before, after, includeStart, crossings);
            foreach (var at in crossings)
            {
                found.Add((at, m));
            }
        }

        // Earlier crossings first; markers that share a time keep the order the clip lists them in.
        found.Sort(static (x, y) => x.At != y.At ? x.At.CompareTo(y.At) : x.Marker.CompareTo(y.Marker));
        foreach (var (_, marker) in found)
        {
            events.Add(new AnimationEvent(entity, reference, clip.Markers[marker].Time, clip.Markers[marker].Id, frame));
        }
    }
}
