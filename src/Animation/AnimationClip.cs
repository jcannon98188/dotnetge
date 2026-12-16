using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DotNetGE.Sampling;

namespace DotNetGE.Animation;

/// <summary>The tracks of one joint of an <see cref="AnimationClip"/>: translation, rotation and scale, each optional (a joint without a track keeps its rest value). The joint is addressed by the <see cref="NameHash"/> of its name.</summary>
/// <param name="Joint">The <see cref="NameHash"/> of the joint's name.</param>
/// <param name="Position">A three-component track in metres, or null.</param>
/// <param name="Rotation">A four-component rotation track (unit quaternions), or null.</param>
/// <param name="Scale">A three-component track, or null.</param>
[UnstableApi]
public readonly record struct JointTrack(ulong Joint, KeyframeTrack? Position, KeyframeTrack? Rotation, KeyframeTrack? Scale)
{
    /// <summary>The tracks of the joint called <paramref name="name"/>.</summary>
    public static JointTrack Named(string name, KeyframeTrack? position, KeyframeTrack? rotation, KeyframeTrack? scale) => new(NameHash.Of(name), position, rotation, scale);
}

/// <summary>The weight of one morph target over time, addressed by the <see cref="NameHash"/> of the target's name (the glTF <c>weights</c> channel).</summary>
/// <param name="Target">The <see cref="NameHash"/> of the morph target's name.</param>
/// <param name="Weights">A one-component track.</param>
[UnstableApi]
public readonly record struct MorphTrack(ulong Target, KeyframeTrack Weights)
{
    /// <summary>The track of the morph target called <paramref name="name"/>.</summary>
    public static MorphTrack Named(string name, KeyframeTrack weights) => new(NameHash.Of(name), weights);
}

/// <summary>
/// An Animation Clip as an Asset (ADR 0028, ADR 0023): the keyframe tracks of a skeleton's joints and morph targets, addressed by name hash so a clip plays on any skeleton whose joint names match. It is immutable
/// and shared. A track binds to a skeleton's joint indices the first time the clip is played on it, and that binding is cached per skeleton; there is no retargeting, tracks that match no joint are ignored and
/// joints without a track stay in the rest pose.
/// </summary>
[UnstableApi]
public sealed class AnimationClip
{
    private readonly JointTrack[] _joints;
    private readonly MorphTrack[] _morphs;
    private readonly ConditionalWeakTable<Skeleton, Binding> _bindings = new();

    /// <summary>Creates a clip.</summary>
    /// <param name="joints">The joint tracks.</param>
    /// <param name="morphs">The morph target tracks.</param>
    /// <param name="loops">True when playback wraps from the end to the start; false when it holds the last pose.</param>
    /// <exception cref="ArgumentException">A track has the wrong number of components.</exception>
    public AnimationClip(IEnumerable<JointTrack> joints, IEnumerable<MorphTrack>? morphs = null, bool loops = true)
    {
        ArgumentNullException.ThrowIfNull(joints);
        _joints = [.. joints];
        _morphs = morphs is null ? [] : [.. morphs];
        Loops = loops;
        var duration = 0f;
        foreach (var joint in _joints)
        {
            Check(joint.Position, 3, "position");
            Check(joint.Rotation, 4, "rotation");
            Check(joint.Scale, 3, "scale");
            duration = Math.Max(duration, Math.Max(End(joint.Position), Math.Max(End(joint.Rotation), End(joint.Scale))));
        }

        foreach (var morph in _morphs)
        {
            Check(morph.Weights, 1, "morph weight");
            duration = Math.Max(duration, End(morph.Weights));
        }

        Duration = duration;
    }

    /// <summary>The time of the last key of any track, in seconds, or 0.</summary>
    public float Duration { get; }

    /// <summary>True when playback wraps from the end to the start.</summary>
    public bool Loops { get; }

    /// <summary>The joint tracks.</summary>
    public ReadOnlySpan<JointTrack> JointTracks => _joints;

    /// <summary>The morph target tracks.</summary>
    public ReadOnlySpan<MorphTrack> MorphTracks => _morphs;

    /// <summary>Where in the clip <paramref name="time"/> seconds of playback land: wrapped into [0, duration) when the clip loops, held at the duration when it does not, 0 for a negative or not-a-number time or a clip without duration.</summary>
    public double Wrap(double time)
    {
        if (!(time > 0) || !(Duration > 0))
        {
            return 0;
        }

        return Loops ? time - Math.Floor(time / Duration) * Duration : Math.Min(time, Duration);
    }

    internal Binding BindTo(Skeleton skeleton) => _bindings.GetValue(skeleton, Bind);

    private Binding Bind(Skeleton skeleton)
    {
        var joints = new int[_joints.Length];
        for (var i = 0; i < joints.Length; i++)
        {
            joints[i] = skeleton.IndexOf(_joints[i].Joint);
        }

        var morphs = new int[_morphs.Length];
        for (var i = 0; i < morphs.Length; i++)
        {
            morphs[i] = skeleton.MorphIndexOf(_morphs[i].Target);
        }

        return new Binding(joints, morphs);
    }

    private static void Check(KeyframeTrack? track, int components, string what)
    {
        if (track is not null && (track.Components != components || (components == 4) != track.IsRotation))
        {
            throw new ArgumentException($"A {what} track has {track.Components} components{(components == 4 ? " and must be a rotation" : string.Empty)}; it needs {components}.");
        }
    }

    private static float End(KeyframeTrack? track) => track is null ? 0 : track.EndTime;

    /// <summary>The joint and morph index of each track of a clip on one skeleton, -1 where the skeleton has none.</summary>
    internal sealed class Binding(int[] joints, int[] morphs)
    {
        public int[] Joints { get; } = joints;

        public int[] Morphs { get; } = morphs;
    }
}
