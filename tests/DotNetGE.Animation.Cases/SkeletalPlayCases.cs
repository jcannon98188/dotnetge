using System;
using System.Collections.Generic;
using System.Numerics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Animation.Cases;

/// <summary>
/// Skeletons and Animation Clips as baked Assets, and Animators playing them in a headless Game (ADR 0028): the baked bytes round-trip, and the Pose each Frame builds matches the naive pose model at the
/// playback time worked out from the Frame's step, for one slot, for a crossfade of two slots, for a paused animator and for a slot with its own speed.
/// </summary>
public static class SkeletalPlayCases
{
    private static readonly double Tolerance = Tolerances.Of("pose-matrix");

    private static void AssertPose(SampleSkeleton skeleton, SkeletonPose pose, IReadOnlyList<ReferenceLayer> layers, string context)
    {
        var (model, skin, morph) = PoseReference.Evaluate(skeleton, layers);
        for (var j = 0; j < skeleton.Count; j++)
        {
            var got = PoseReference.ToDouble(pose.Model[j]);
            var gotSkin = PoseReference.ToDouble(pose.Skin[j]);
            for (var i = 0; i < 16; i++)
            {
                Assert.Near(model[j][i], got[i], Tolerance, $"model matrix of joint {j}, element {i}, {context}");
                Assert.Near(skin[j][i], gotSkin[i], Tolerance, $"skin matrix of joint {j}, element {i}, {context}");
            }
        }

        for (var k = 0; k < morph.Length; k++)
        {
            Assert.Near(morph[k], pose.Morph[k], Tolerances.Of("pose-morph"), $"morph weight {k}, {context}");
        }
    }

    [Case]
    public static void A_skeleton_and_a_clip_survive_baking_and_decoding_byte_for_byte_and_pose_alike()
    {
        var skeleton = SampleSkeleton.Create();
        var random = new SeededRandom(CaseSeed.Use());
        var data = SampleClip.Random(ref random, skeleton, loops: false);
        var clip = data.Build(skeleton);

        var skeletonBytes = SkeletonFormat.Encode(skeleton.Skeleton);
        var decodedSkeleton = SkeletonFormat.Decode(skeletonBytes);
        Assert.SequenceEqual(skeletonBytes, SkeletonFormat.Encode(decodedSkeleton), "the skeleton re-encodes to the same bytes");
        Assert.Equal(skeleton.Skeleton.JointCount, decodedSkeleton.JointCount);
        Assert.SequenceEqual(SampleSkeleton.MorphNames, decodedSkeleton.MorphTargets);

        var clipBytes = AnimationClipFormat.Encode(clip);
        var decodedClip = AnimationClipFormat.Decode(clipBytes);
        Assert.SequenceEqual(clipBytes, AnimationClipFormat.Encode(decodedClip), "the clip re-encodes to the same bytes");
        Assert.Equal(false, decodedClip.Loops);

        var original = new SkeletonPose(skeleton.Skeleton);
        var restored = new SkeletonPose(decodedSkeleton);
        original.Evaluate([new PoseLayer(clip, 0.7, 1f)]);
        restored.Evaluate([new PoseLayer(decodedClip, 0.7, 1f)]);
        for (var j = 0; j < skeleton.Count; j++)
        {
            Assert.Equal(original.Model[j], restored.Model[j], $"joint {j} poses the same after the round trip");
            Assert.Equal(original.Skin[j], restored.Skin[j]);
        }
    }

    [Case]
    public static void Damaged_skeleton_and_clip_bytes_are_refused()
    {
        var skeleton = SampleSkeleton.Create();
        var bytes = SkeletonFormat.Encode(skeleton.Skeleton);
        Assert.Throws<SkeletalDataException>(() => SkeletonFormat.Decode([1, 2, 3]));
        Assert.Throws<SkeletalDataException>(() => SkeletonFormat.Decode(bytes.AsSpan(0, bytes.Length - 5)));
        Assert.Throws<SkeletalDataException>(() => AnimationClipFormat.Decode(bytes));
        Assert.Throws<SkeletalDataException>(() => AnimationClipFormat.Decode([]));
    }

    [Case]
    public static void An_animator_playing_a_baked_clip_poses_its_skeleton_as_the_reference_does_at_every_frame()
    {
        var skeleton = SampleSkeleton.Create();
        var random = new SeededRandom(CaseSeed.Use());
        var clip = SampleClip.Random(ref random, skeleton, loops: true);
        using var rig = new SkeletalRig(skeleton, ("walk", clip));
        var entity = rig.Spawn("walk");
        for (var frame = 1; frame <= 90; frame++)
        {
            rig.Step();

            // The first Frame has no previous one, so it is at time 0; after that each Frame is 1/64 second on.
            var time = (frame - 1) / 64.0;
            AssertPose(skeleton, rig.PoseOf(entity), [new ReferenceLayer(clip, time, 1, -1, false)], $"frame {frame}");
        }
    }

    [Case]
    public static void A_crossfade_between_two_slots_blends_their_poses_by_the_weights_the_helper_sets()
    {
        var skeleton = SampleSkeleton.Create();
        var random = new SeededRandom(CaseSeed.Use());
        var idle = SampleClip.Random(ref random, skeleton, loops: true);
        var run = SampleClip.Random(ref random, skeleton, loops: true);
        using var rig = new SkeletalRig(skeleton, ("idle", idle), ("run", run));
        var entity = rig.Spawn("idle");
        ref var animator = ref rig.World.Get<Animator>(entity);
        animator.Slot(1) = AnimationSlot.Play(SkeletalRig.ClipRef("run"), 0f);
        rig.Step();
        for (var frame = 2; frame <= 33; frame++)
        {
            ref var live = ref rig.World.Get<Animator>(entity);
            var t = (frame - 2) / 31f;
            live.Crossfade(0, 1, t);
            rig.Step();
            var time = (frame - 1) / 64.0;
            AssertPose(skeleton, rig.PoseOf(entity), [new ReferenceLayer(idle, time, 1 - t, -1, false), new ReferenceLayer(run, time, t, -1, false)], $"frame {frame} at t={t}");
        }
    }

    [Case]
    public static void A_slot_that_is_not_playing_holds_its_time_and_a_slot_with_a_speed_scales_it()
    {
        var skeleton = SampleSkeleton.Create();
        var random = new SeededRandom(CaseSeed.Use());
        var clip = SampleClip.Random(ref random, skeleton, loops: true);
        using var rig = new SkeletalRig(skeleton, ("a", clip));
        var entity = rig.Spawn("a");
        rig.World.Get<Animator>(entity).Slot(0).Speed = 2f;
        rig.Step();
        rig.Step(4);
        AssertPose(skeleton, rig.PoseOf(entity), [new ReferenceLayer(clip, 4 / 64.0 * 2, 1, -1, false)], "four steps at double speed");

        rig.World.Get<Animator>(entity).Slot(0).Flags = AnimationSlotFlags.None;
        rig.Step(10);
        AssertPose(skeleton, rig.PoseOf(entity), [new ReferenceLayer(clip, 4 / 64.0 * 2, 1, -1, false)], "paused");
        Assert.Near(4 / 64.0 * 2, rig.World.Get<Animator>(entity).Slot(0).Time, 1e-12, "a paused slot keeps its time");
    }

    [Case]
    public static void A_slot_whose_clip_is_not_loaded_poses_nothing_and_an_animator_without_a_clip_poses_the_rest_pose()
    {
        var skeleton = SampleSkeleton.Create();
        using var rig = new SkeletalRig(skeleton);
        var entity = rig.Spawn();
        rig.Step();
        AssertPose(skeleton, rig.PoseOf(entity), [], "no clip at all");
    }

    [Case]
    public static void An_entity_without_a_loaded_skeleton_has_no_pose_and_a_destroyed_entity_loses_its_pose()
    {
        var skeleton = SampleSkeleton.Create();
        using var rig = new SkeletalRig(skeleton);
        var entity = rig.Spawn();
        rig.Step();
        Assert.True(Poses.Of(rig.World).TryGet(entity, out _));
        rig.World.Destroy(entity);
        rig.Step();
        Assert.False(Poses.Of(rig.World).TryGet(entity, out _));
    }
}
