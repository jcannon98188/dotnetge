using System;
using System.Collections.Generic;
using System.Numerics;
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
        : this(joints, morphs, loops, null, null)
    {
    }

    /// <summary>Creates a clip that carries root motion: the motion of the skeleton's root joint that the clip's own tracks no longer move (see <see cref="RootDelta"/>).</summary>
    /// <param name="joints">The joint tracks. The root joint's track holds the pose the root motion starts from.</param>
    /// <param name="morphs">The morph target tracks.</param>
    /// <param name="loops">True when playback wraps from the end to the start; false when it holds the last pose.</param>
    /// <param name="rootPosition">The root joint's translation over time, as the animation had it before it was taken out of the joint's track, or null.</param>
    /// <param name="rootRotation">The root joint's rotation over time (unit quaternions), or null.</param>
    /// <exception cref="ArgumentException">A track has the wrong number of components.</exception>
    public AnimationClip(IEnumerable<JointTrack> joints, IEnumerable<MorphTrack>? morphs, bool loops, KeyframeTrack? rootPosition, KeyframeTrack? rootRotation)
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

        Check(rootPosition, 3, "root position");
        Check(rootRotation, 4, "root rotation");
        RootPosition = rootPosition;
        RootRotation = rootRotation;
        duration = Math.Max(duration, Math.Max(End(rootPosition), End(rootRotation)));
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

    /// <summary>The translation of the root joint over time that was taken out of its joint track (root motion), or null.</summary>
    public KeyframeTrack? RootPosition { get; }

    /// <summary>The rotation of the root joint over time that was taken out of its joint track (root motion), or null.</summary>
    public KeyframeTrack? RootRotation { get; }

    /// <summary>True when the clip carries root motion: the importer was asked to extract it and the root joint moved.</summary>
    public bool HasRootMotion => RootPosition is not null || RootRotation is not null;

    /// <summary>
    /// How far the skeleton's root Entity has to move for the clip to look as it did before its root motion was taken out of the pose, between playback time <paramref name="from"/> and <paramref name="elapsed"/>
    /// seconds later (<paramref name="elapsed"/> is playback time, so a slot's speed is already in it). The pose holds the root joint where the clip starts, and the whole root joint's motion goes to the Entity: a move
    /// of <paramref name="position"/> (in metres, in the Entity's own space) after a turn of <paramref name="rotation"/>, to apply to the Entity's local Transform (see <see cref="Animator.ApplyRootMotion"/>).
    /// A looping clip carries on from where it ended when it wraps, so the jump from its last pose back to its first is not part of the motion; a clip that does not loop stops at its end. Without root motion, or without time,
    /// the move is none.
    /// </summary>
    /// <param name="from">The playback time the slot was at, in seconds.</param>
    /// <param name="elapsed">How much playback time has passed since.</param>
    /// <param name="position">The translation of the move.</param>
    /// <param name="rotation">The rotation of the move: a turn first, then <paramref name="position"/>.</param>
    public void RootDelta(double from, double elapsed, out Vector3 position, out Quaternion rotation)
    {
        var delta = RigidMove.Identity;
        if (HasRootMotion && elapsed > 0 && Duration > 0)
        {
            var start = Wrap(from);
            var end = start + elapsed;
            if (!Loops)
            {
                delta = Segment(start, Math.Min(end, Duration));
            }
            else
            {
                var wraps = (long)Math.Floor(end / Duration);
                if (wraps == 0)
                {
                    delta = Segment(start, end);
                }
                else
                {
                    // The rest of this loop, whole loops, and the start of the last one. A move applies to an Entity's matrix from the left (new = move * old), so a later part comes first in the product.
                    var rest = Segment(start, Duration);
                    var whole = Segment(0, Duration);
                    var middle = RigidMove.Identity;
                    for (var count = wraps - 1; count > 0; count >>= 1)
                    {
                        if ((count & 1) != 0)
                        {
                            middle = RigidMove.Then(middle, whole);
                        }

                        whole = RigidMove.Then(whole, whole);
                    }

                    var last = Segment(0, end - wraps * Duration);
                    delta = RigidMove.Then(RigidMove.Then(last, middle), rest);
                }
            }
        }

        position = delta.Position;
        rotation = delta.Rotation;
    }

    /// <summary>The move of the Entity between two playback times inside the clip: the root joint's motion from <paramref name="a"/> to <paramref name="b"/>, in the frame of the pose that holds it at the start.</summary>
    private RigidMove Segment(double a, double b)
    {
        var held = RootJoint(float.MinValue);
        var before = RootJoint((float)a);
        var after = RootJoint((float)b);

        // Entity move = held^-1 * after * before^-1 * held, as matrices that apply their left side first.
        return RigidMove.Then(RigidMove.Then(RigidMove.Then(RigidMove.Inverse(held), after), RigidMove.Inverse(before)), held);
    }

    private RigidMove RootJoint(float time)
    {
        var position = Vector3.Zero;
        var rotation = Quaternion.Identity;
        Span<float> sample = stackalloc float[4];
        if (RootPosition is { } p)
        {
            p.Sample(time, sample);
            position = new Vector3(sample[0], sample[1], sample[2]);
        }

        if (RootRotation is { } r)
        {
            r.Sample(time, sample);
            rotation = Quaternion.Normalize(new Quaternion(sample[0], sample[1], sample[2], sample[3]));
        }

        return new RigidMove(position, rotation);
    }

    /// <summary>A rotation followed by a translation, composed like row-vector matrices: <see cref="Then"/> applies its first argument first.</summary>
    private readonly struct RigidMove(Vector3 position, Quaternion rotation)
    {
        public static RigidMove Identity => new(Vector3.Zero, Quaternion.Identity);

        public Vector3 Position { get; } = position;

        public Quaternion Rotation { get; } = rotation;

        public static RigidMove Then(RigidMove first, RigidMove second) =>
            new(Vector3.Transform(first.Position, second.Rotation) + second.Position, Quaternion.Normalize(Quaternion.Concatenate(first.Rotation, second.Rotation)));

        public static RigidMove Inverse(RigidMove move)
        {
            var back = Quaternion.Inverse(move.Rotation);
            return new RigidMove(-Vector3.Transform(move.Position, back), back);
        }
    }

    /// <summary>Where in the clip <paramref name="time"/> seconds of playback land: wrapped into [0, duration) when the clip loops, held at the duration when it does not, 0 for a negative or not-a-number time or a clip without duration.</summary>
    public double Wrap(double time)
    {
        if (!(time > 0) || !(Duration > 0))
        {
            return 0;
        }

        return Loops ? time - Math.Floor(time / Duration) * Duration : Math.Min(time, Duration);
    }

    // TryGetValue first: GetValue(key, Bind) makes a new delegate from the method group on every call, an allocation per Evaluate of every pose even when the binding is cached.
    internal Binding BindTo(Skeleton skeleton) => _bindings.TryGetValue(skeleton, out var binding) ? binding : _bindings.GetValue(skeleton, Bind);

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
