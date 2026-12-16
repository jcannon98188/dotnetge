using System;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using DotNetGE.Assets;
using DotNetGE.Ecs;

namespace DotNetGE.Animation;

/// <summary>State bits of an <see cref="AnimationSlot"/>.</summary>
[Flags]
[UnstableApi]
public enum AnimationSlotFlags : byte
{
    /// <summary>Not playing: the slot holds its time. It still counts in the pose by its weight.</summary>
    None = 0,

    /// <summary>Playing: the slot's time advances each Frame by the Frame's elapsed time and the slot's speed.</summary>
    Playing = 1,

    /// <summary>The slot adds its clip's offset from the rest pose, scaled by its weight, instead of blending toward the clip.</summary>
    Additive = 2,
}

/// <summary>
/// One Animation Slot of an <see cref="Animator"/> (ADR 0028): a clip, how far into it, how fast time passes, how much it counts, and optionally the joint whose subtree it is limited to. Plain unmanaged data.
/// </summary>
[UnstableApi]
public struct AnimationSlot
{
    /// <summary>The clip to play; none leaves the slot out of the pose.</summary>
    public AssetRef<AnimationClip> Clip;

    /// <summary>Seconds of playback so far. The animation System advances it and wraps it when the clip loops.</summary>
    public double Time;

    /// <summary>How fast time passes: 1 is real time, 0 holds, a negative value counts as 0.</summary>
    public float Speed;

    /// <summary>How much the slot counts in the pose. Slots with no weight are left out; weights need not add up to one (see <see cref="SkeletonPose"/>).</summary>
    public float Weight;

    /// <summary>Limits the slot to a joint and its descendants: the joint's index plus one, or 0 for the whole skeleton.</summary>
    public int Mask;

    /// <summary>What the slot is doing.</summary>
    public AnimationSlotFlags Flags;

    /// <summary>A playing slot for <paramref name="clip"/> from its start.</summary>
    public static AnimationSlot Play(AssetRef<AnimationClip> clip, float weight = 1f, float speed = 1f) => new()
    {
        Clip = clip,
        Speed = speed,
        Weight = weight,
        Flags = AnimationSlotFlags.Playing,
    };
}

/// <summary>
/// The Animator Component (ADR 0028) of a skeleton's root Entity: the <see cref="Skeleton"/> it animates and a small fixed number of <see cref="AnimationSlot"/>s. Each Frame the animation System advances the
/// playing slots, builds the Entity's <see cref="SkeletonPose"/> (see <see cref="Poses"/>) from them and solves its <see cref="IkConstraint"/>s. There is no state-machine asset: a game sets slots from its own
/// Systems, and <see cref="Crossfade"/> ramps two slots' weights. It is plain unmanaged data, so Snapshots and Reload carry it, and it is cosmetic: never replicated or predicted.
/// </summary>
[Component]
[UnstableApi]
public partial struct Animator
{
    /// <summary>How many slots an Animator has.</summary>
    public const int SlotCount = 4;

    /// <summary>The skeleton the slots' clips animate.</summary>
    public AssetRef<Skeleton> Skeleton;

    /// <summary>The first slot.</summary>
    public AnimationSlot Slot0;

    /// <summary>The second slot.</summary>
    public AnimationSlot Slot1;

    /// <summary>The third slot.</summary>
    public AnimationSlot Slot2;

    /// <summary>The fourth slot.</summary>
    public AnimationSlot Slot3;

    /// <summary>An Animator of <paramref name="skeleton"/> with all slots empty.</summary>
    public static Animator Create(AssetRef<Skeleton> skeleton) => new() { Skeleton = skeleton };

    /// <summary>An Animator of <paramref name="skeleton"/> playing <paramref name="clip"/> at full weight in its first slot.</summary>
    public static Animator Create(AssetRef<Skeleton> skeleton, AssetRef<AnimationClip> clip) => new() { Skeleton = skeleton, Slot0 = AnimationSlot.Play(clip) };

    /// <summary>The slot at <paramref name="index"/>, 0 to <see cref="SlotCount"/> - 1.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The index is not a slot.</exception>
    [UnscopedRef]
    public ref AnimationSlot Slot(int index)
    {
        switch (index)
        {
            case 0:
                return ref Slot0;
            case 1:
                return ref Slot1;
            case 2:
                return ref Slot2;
            case 3:
                return ref Slot3;
            default:
                throw new ArgumentOutOfRangeException(nameof(index), index, "An Animator has four slots.");
        }
    }

    /// <summary>
    /// Ramps two slots' weights for a crossfade: <paramref name="from"/> gets <c>1 - t</c> and <paramref name="to"/> gets <c>t</c>, with <paramref name="t"/> clamped to 0 to 1. Call it each Frame with a
    /// <paramref name="t"/> that rises from 0 to 1 over the fade's length.
    /// </summary>
    public void Crossfade(int from, int to, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        Slot(from).Weight = 1f - t;
        Slot(to).Weight = t;
    }
}

/// <summary>
/// An IK Constraint (ADR 0028): an Entity that asks the animation System to pull one named IK Chain of a skeleton toward a target Entity. Chain geometry is rig data in the <see cref="Skeleton"/>; the constraint
/// only names it, so Scenes store constraints and Snapshots carry them. Targets and poles read the world Transforms of the first propagation, so a target that is itself socketed on another skeleton lags one Frame.
/// </summary>
[Component]
[UnstableApi]
public partial struct IkConstraint
{
    /// <summary>The root Entity of the skeleton (the one with the <see cref="Animator"/>).</summary>
    public Entity Skeleton;

    /// <summary>The <see cref="IkChain.Id"/> of the chain to solve, which is the <see cref="NameHash"/> of its name.</summary>
    public ulong Chain;

    /// <summary>The Entity whose world position the chain reaches for (its world rotation does not matter).</summary>
    public Entity Target;

    /// <summary>For a two-bone chain, the Entity whose world position the middle joint bends toward; none keeps the bend the pose already has.</summary>
    public Entity Pole;

    /// <summary>How much of the solution is applied: 0 leaves the pose as the animation made it, 1 is the full solution.</summary>
    public float Weight;

    /// <summary>A constraint on <paramref name="skeleton"/>'s chain called <paramref name="chain"/> toward <paramref name="target"/>, at full weight.</summary>
    public static IkConstraint Create(Entity skeleton, string chain, Entity target, Entity pole = default, float weight = 1f) => new()
    {
        Skeleton = skeleton,
        Chain = NameHash.Of(chain),
        Target = target,
        Pole = pole,
        Weight = weight,
    };
}

/// <summary>
/// A Socket (ADR 0028, ADR 0011): an Entity attached to one joint of a skeleton. It is a <see cref="DotNetGE.Ecs.ParentLink"/> to the skeleton's root Entity plus this joint id, an optional offset in the joint's
/// space, and a <see cref="DotNetGE.Transforms.WorldTransform"/>, with no <see cref="DotNetGE.Transforms.LocalTransform"/>: after the animation set the animation System writes the world Transform from the joint
/// matrix and the root's world Transform, and re-resolves the children of the Socketed Entity (Entities with a parent link and a local Transform) from it.
/// </summary>
[Component]
[UnstableApi]
public partial struct Socket
{
    /// <summary>The index of the joint in the skeleton's joint list.</summary>
    public int Joint;

    /// <summary>The offset from the joint, in the joint's space.</summary>
    public Vector3 Position;

    /// <summary>The rotation relative to the joint; a zero quaternion counts as the identity.</summary>
    public Quaternion Rotation;

    /// <summary>A Socket on joint <paramref name="joint"/> with no offset.</summary>
    public static Socket Create(int joint) => new() { Joint = joint, Rotation = Quaternion.Identity };
}
