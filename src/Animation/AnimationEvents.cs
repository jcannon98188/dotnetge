using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DotNetGE.Assets;
using DotNetGE.Ecs;

namespace DotNetGE.Animation;

/// <summary>
/// An Animation Event (ADR 0028): a marker baked into a clip that playback crossed. It says which Entity's animator played it, from which clip, the marker's time in the clip and its id, and the number of the
/// Frame (the Time Service's <c>FrameCount</c>) the animation system ran in.
/// </summary>
[UnstableApi]
public readonly struct AnimationEvent : IEquatable<AnimationEvent>
{
    /// <summary>Creates an event.</summary>
    public AnimationEvent(Entity entity, AssetRef<SpriteClip> clip, float time, int id, long frame)
    {
        Entity = entity;
        Clip = clip;
        Time = time;
        Id = id;
        Frame = frame;
    }

    /// <summary>The Entity whose animator crossed the marker.</summary>
    public Entity Entity { get; }

    /// <summary>The clip the marker belongs to.</summary>
    public AssetRef<SpriteClip> Clip { get; }

    /// <summary>The marker's time in the clip, in seconds.</summary>
    public float Time { get; }

    /// <summary>The marker's id, as the clip's author set it.</summary>
    public int Id { get; }

    /// <summary>The Frame the event was raised in.</summary>
    public long Frame { get; }

    /// <inheritdoc />
    public bool Equals(AnimationEvent other) => Entity == other.Entity && Clip == other.Clip && Time == other.Time && Id == other.Id && Frame == other.Frame;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is AnimationEvent other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Entity, Clip, Time, Id, Frame);

    /// <summary>Equality.</summary>
    public static bool operator ==(AnimationEvent left, AnimationEvent right) => left.Equals(right);

    /// <summary>Inequality.</summary>
    public static bool operator !=(AnimationEvent left, AnimationEvent right) => !left.Equals(right);
}

/// <summary>
/// The Animation Events of a World. The animation system replaces the list each time it runs, so the events a Frame raised are there until the next Frame's animation update; a System that runs after it in the
/// Update Phase, or the Render Phase, reads them. Within a Frame they are in the order the playback crossed the markers (earlier first), and entities in World order.
/// </summary>
[UnstableApi]
public static class AnimationEvents
{
    private static readonly ConditionalWeakTable<World, List<AnimationEvent>> Lists = new();

    /// <summary>The events the last run of the animation system raised in <paramref name="world"/>.</summary>
    public static IReadOnlyList<AnimationEvent> Of(World world)
    {
        ArgumentNullException.ThrowIfNull(world);
        return Lists.TryGetValue(world, out var list) ? list : [];
    }

    internal static List<AnimationEvent> Begin(World world)
    {
        var list = Lists.GetOrCreateValue(world);
        list.Clear();
        return list;
    }
}
