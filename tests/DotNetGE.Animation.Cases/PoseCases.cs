using System;
using System.Collections.Generic;
using System.Numerics;
using DotNetGE.Sampling;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Animation.Cases;

/// <summary>
/// Poses (ADR 0028): the evaluation of animation layers over a skeleton into joint matrices, the skin palette and morph weights, against the naive double-precision pose model, for random clips,
/// weights, masks and additive layers over the sample skeleton, plus a few poses worked out by hand.
/// </summary>
public static class PoseCases
{
    private static readonly double Tolerance = Tolerances.Of("pose-matrix");
    private static readonly double MorphTolerance = Tolerances.Of("pose-morph");

    private static void AssertMatrices(double[][] expected, Matrix4x4[] actual, double tolerance, string what, string context)
    {
        for (var j = 0; j < expected.Length; j++)
        {
            var got = PoseReference.ToDouble(actual[j]);
            for (var i = 0; i < 16; i++)
            {
                Assert.Near(expected[j][i], got[i], tolerance, $"{what} of joint {j}, element {i}, {context}");
            }
        }
    }

    [Case]
    public static void Random_layers_over_the_sample_skeleton_pose_it_as_the_reference_does()
    {
        var skeleton = SampleSkeleton.Create();
        var random = new SeededRandom(CaseSeed.Use());
        var pose = new SkeletonPose(skeleton.Skeleton);
        for (var trial = 0; trial < 80; trial++)
        {
            var clips = new SampleClip[3];
            var built = new AnimationClip[3];
            for (var c = 0; c < clips.Length; c++)
            {
                clips[c] = SampleClip.Random(ref random, skeleton, loops: Draw.Chance(ref random, 0.7));
                built[c] = clips[c].Build(skeleton);
            }

            var layerCount = 1 + random.NextInt(4);
            var engine = new List<PoseLayer>();
            var reference = new List<ReferenceLayer>();
            for (var l = 0; l < layerCount; l++)
            {
                var which = random.NextInt(clips.Length);
                var time = Draw.Between(ref random, -0.5, 4);
                var weight = (float)(Draw.Chance(ref random, 0.15) ? 0 : Draw.Between(ref random, 0, 1.2));
                var mask = Draw.Chance(ref random, 0.5) ? -1 : random.NextInt(skeleton.Count);
                var additive = Draw.Chance(ref random, 0.3);
                engine.Add(new PoseLayer(built[which], time, weight, mask, additive));
                reference.Add(new ReferenceLayer(clips[which], time, weight, mask, additive));
            }

            pose.Evaluate(engine.ToArray());
            var (model, skin, morph) = PoseReference.Evaluate(skeleton, reference);
            var context = $"trial {trial} with {layerCount} layers";
            AssertMatrices(model, pose.Model, Tolerance, "model matrix", context);
            AssertMatrices(skin, pose.Skin, Tolerance, "skin matrix", context);
            for (var k = 0; k < morph.Length; k++)
            {
                Assert.Near(morph[k], pose.Morph[k], MorphTolerance, $"morph weight {k}, {context}");
            }
        }
    }

    [Case]
    public static void With_no_layers_the_pose_is_the_rest_pose_and_the_skin_palette_is_the_identity()
    {
        var skeleton = SampleSkeleton.Create();
        var pose = new SkeletonPose(skeleton.Skeleton);
        pose.Evaluate([]);
        var (model, _, morph) = PoseReference.Evaluate(skeleton, []);
        AssertMatrices(model, pose.Model, Tolerance, "model matrix", "the rest pose");
        for (var j = 0; j < skeleton.Count; j++)
        {
            var skin = PoseReference.ToDouble(pose.Skin[j]);
            for (var i = 0; i < 16; i++)
            {
                Assert.Near(i % 5 == 0 ? 1.0 : 0.0, skin[i], Tolerance, $"skin matrix of joint {j}, element {i}, at rest");
            }
        }

        Assert.Equal(0f, pose.Morph[0]);
        Assert.Equal(0d, morph[1]);
    }

    private static SampleClip MoveJoint(SampleSkeleton skeleton, int joint, float x, float y, float z)
    {
        var position = SampleClip.NoTracks(skeleton.Count);
        position[joint] = SampleClip.Constant(x, y, z);
        return new SampleClip { Position = position, Rotation = SampleClip.NoTracks(skeleton.Count), Scale = SampleClip.NoTracks(skeleton.Count), Morph = SampleClip.NoTracks(2) };
    }

    [Case]
    public static void A_full_weight_layer_moves_a_joint_and_carries_its_children_with_it()
    {
        var skeleton = SampleSkeleton.Create();
        var pose = new SkeletonPose(skeleton.Skeleton);

        // The root has no rotation and a scale of one, so the spine, at rest one metre above it, ends up at (1, 3, 3) when the root is put at (1, 2, 3).
        pose.Evaluate([new PoseLayer(MoveJoint(skeleton, SampleSkeleton.Root, 1, 2, 3).Build(skeleton), 0.25, 1f)]);
        Assert.Near(1f, pose.Model[SampleSkeleton.Root].Translation.X, 1e-6f);
        Assert.Near(2f, pose.Model[SampleSkeleton.Root].Translation.Y, 1e-6f);
        Assert.Near(3f, pose.Model[SampleSkeleton.Spine].Translation.Z, 1e-6f);
        Assert.Near(3f, pose.Model[SampleSkeleton.Spine].Translation.Y, 1e-6f);
        Assert.Near(1f, pose.Model[SampleSkeleton.Spine].Translation.X, 1e-6f);
    }

    [Case]
    public static void A_half_weight_layer_moves_the_joint_half_way_from_the_rest_pose()
    {
        var skeleton = SampleSkeleton.Create();
        var pose = new SkeletonPose(skeleton.Skeleton);
        pose.Evaluate([new PoseLayer(MoveJoint(skeleton, SampleSkeleton.Root, 2, 0, 0).Build(skeleton), 0, 0.5f)]);
        Assert.Near(1f, pose.Model[SampleSkeleton.Root].Translation.X, 1e-6f);
    }

    [Case]
    public static void A_pose_evaluated_again_with_a_clip_it_has_seen_allocates_nothing()
    {
        var skeleton = SampleSkeleton.Create();
        var pose = new SkeletonPose(skeleton.Skeleton);
        var layers = new[] { new PoseLayer(MoveJoint(skeleton, SampleSkeleton.Root, 1, 2, 3).Build(skeleton), 0.25, 1f) };

        // The first Evaluate binds the clip to the skeleton and may allocate; the ones after it have everything cached.
        pose.Evaluate(layers);
        pose.Evaluate(layers);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
        {
            pose.Evaluate(layers);
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated == 0, $"100 warm Evaluates of a skeleton pose allocated {allocated} bytes; a crowd of characters evaluates one pose each every Frame, so it has to be none.");
    }

    [Case]
    public static void Two_layers_crossfade_by_their_weights_and_a_zero_weight_layer_has_no_effect()
    {
        var skeleton = SampleSkeleton.Create();
        var pose = new SkeletonPose(skeleton.Skeleton);
        var left = MoveJoint(skeleton, SampleSkeleton.Root, -2, 0, 0).Build(skeleton);
        var right = MoveJoint(skeleton, SampleSkeleton.Root, 6, 0, 0).Build(skeleton);
        pose.Evaluate([new PoseLayer(left, 0, 0.75f), new PoseLayer(right, 0, 0.25f)]);
        Assert.Near(0f, pose.Model[SampleSkeleton.Root].Translation.X, 1e-6f);
        pose.Evaluate([new PoseLayer(left, 0, 1f), new PoseLayer(right, 0, 0f)]);
        Assert.Near(-2f, pose.Model[SampleSkeleton.Root].Translation.X, 1e-6f);
    }

    [Case]
    public static void A_masked_layer_leaves_every_joint_outside_the_mask_subtree_alone()
    {
        var skeleton = SampleSkeleton.Create();
        var rest = new SkeletonPose(skeleton.Skeleton);
        rest.Evaluate([]);
        var position = SampleClip.NoTracks(skeleton.Count);
        position[SampleSkeleton.Spine] = SampleClip.Constant(0, 5, 0);
        position[SampleSkeleton.ShoulderLeft] = SampleClip.Constant(0, 0, 4);
        var clip = new SampleClip { Position = position, Rotation = SampleClip.NoTracks(skeleton.Count), Scale = SampleClip.NoTracks(skeleton.Count), Morph = SampleClip.NoTracks(2) }.Build(skeleton);
        var pose = new SkeletonPose(skeleton.Skeleton);
        pose.Evaluate([new PoseLayer(clip, 0, 1f, SampleSkeleton.ShoulderLeft)]);

        Assert.Equal(rest.Model[SampleSkeleton.Spine], pose.Model[SampleSkeleton.Spine], "the spine is outside the mask");
        Assert.Equal(rest.Model[SampleSkeleton.ShoulderRight], pose.Model[SampleSkeleton.ShoulderRight], "the right shoulder is outside the mask");
        var expected = Vector3.Transform(new Vector3(0, 0, 4), rest.Model[SampleSkeleton.Spine]);
        Assert.Near(expected.X, pose.Model[SampleSkeleton.ShoulderLeft].Translation.X, 1e-5f, "the left shoulder moved to its place in the spine's frame");
        Assert.Near(expected.Y, pose.Model[SampleSkeleton.ShoulderLeft].Translation.Y, 1e-5f);
        Assert.Near(expected.Z, pose.Model[SampleSkeleton.ShoulderLeft].Translation.Z, 1e-5f);
        Assert.NotEqual(rest.Model[SampleSkeleton.HandLeft], pose.Model[SampleSkeleton.HandLeft], "the hand follows its shoulder");
    }

    [Case]
    public static void An_additive_layer_adds_its_offset_from_the_rest_pose_scaled_by_its_weight()
    {
        var skeleton = SampleSkeleton.Create();
        var rest = new SkeletonPose(skeleton.Skeleton);
        rest.Evaluate([]);
        var pose = new SkeletonPose(skeleton.Skeleton);

        // The spine's rest position is (0, 1, 0); the clip says (0, 1, 2), an offset of 2 metres in z; half of it is added.
        var clip = MoveJoint(skeleton, SampleSkeleton.Spine, 0, 1, 2).Build(skeleton);
        pose.Evaluate([new PoseLayer(clip, 0, 0.5f, -1, true)]);
        Assert.Near(rest.Model[SampleSkeleton.Spine].Translation.Z + 1f, pose.Model[SampleSkeleton.Spine].Translation.Z, 1e-6f);
        Assert.Near(rest.Model[SampleSkeleton.Spine].Translation.Y, pose.Model[SampleSkeleton.Spine].Translation.Y, 1e-6f);
    }

    [Case]
    public static void A_clip_that_loops_wraps_its_time_and_one_that_does_not_holds_its_last_pose()
    {
        var skeleton = SampleSkeleton.Create();
        var times = new float[] { 0f, 1f };
        var values = new float[] { 0, 0, 0, 4, 0, 0 };
        TrackData Track() => new() { Times = times, Values = values, Components = 3, Interpolation = Interpolation.Linear, IsRotation = false };
        SampleClip Make(bool loops)
        {
            var position = SampleClip.NoTracks(skeleton.Count);
            position[SampleSkeleton.Root] = Track();
            return new SampleClip { Position = position, Rotation = SampleClip.NoTracks(skeleton.Count), Scale = SampleClip.NoTracks(skeleton.Count), Morph = SampleClip.NoTracks(2), Loops = loops };
        }

        var looping = Make(true).Build(skeleton);
        var once = Make(false).Build(skeleton);
        var pose = new SkeletonPose(skeleton.Skeleton);
        pose.Evaluate([new PoseLayer(looping, 2.25, 1f)]);
        Assert.Near(1f, pose.Model[SampleSkeleton.Root].Translation.X, 1e-5f, "a looping clip is a quarter of the way through its third pass");
        pose.Evaluate([new PoseLayer(once, 2.25, 1f)]);
        Assert.Near(4f, pose.Model[SampleSkeleton.Root].Translation.X, 1e-5f, "a clip that does not loop holds its last pose");
    }

    [Case]
    public static void A_clip_whose_joint_names_the_skeleton_lacks_leaves_the_matched_joints_playing_and_the_rest_at_rest()
    {
        var skeleton = SampleSkeleton.Create();
        var clip = new AnimationClip(
            [
                JointTrack.Named("no such joint", new KeyframeTrack([0f], [9f, 9f, 9f], 3, Interpolation.Step), null, null),
                JointTrack.Named("hand.L", new KeyframeTrack([0f], [0f, 3f, 0f], 3, Interpolation.Step), null, null),
            ]);
        var pose = new SkeletonPose(skeleton.Skeleton);
        pose.Evaluate([new PoseLayer(clip, 0, 1f)]);
        var rest = new SkeletonPose(skeleton.Skeleton);
        rest.Evaluate([]);
        Assert.Equal(rest.Model[SampleSkeleton.Head], pose.Model[SampleSkeleton.Head]);
        Assert.NotEqual(rest.Model[SampleSkeleton.HandLeft], pose.Model[SampleSkeleton.HandLeft]);
    }
}
