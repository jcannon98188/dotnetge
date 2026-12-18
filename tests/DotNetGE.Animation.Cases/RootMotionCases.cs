using System;
using System.Linq;
using System.Numerics;
using DotNetGE.Content.Build;
using DotNetGE.Content.Cases;
using DotNetGE.Graphics;
using DotNetGE.Sampling;
using DotNetGE.Testing.Cases;
using DotNetGE.Transforms;

namespace DotNetGE.Animation.Cases;

/// <summary>
/// Root motion (ADR 0028, ADR 0036): the importer can take the translation and rotation of a skeleton's root joint out of the pose and bake them as the clip's root motion; the pose then holds the root where the clip
/// starts, the Animator hands the move of each Frame to the Entity, and an Entity that applies it looks as the clip looked before the motion was taken out. The Oracle is matrix algebra written out here, not the
/// quaternion algebra the clip uses: the Entity's matrix after a Frame is the move times its matrix before, and the whole skin it draws is the skin of the original pose carried by the Entity's matrix.
/// </summary>
public static class RootMotionCases
{
    private static readonly double Tolerance = Tolerances.Of("keyframe-sample");

    private static readonly double PoseTolerance = Tolerances.Of("pose-matrix");

    private delegate void AnimatorEdit(ref Animator animator);

    private static GltfImportSettings Extract => new() { RootMotion = RootMotionMode.Extract };

    private static float[] Sample(KeyframeTrack track, float time)
    {
        var result = new float[track.Components];
        track.Sample(time, result);
        return result;
    }

    private static void AssertSample(KeyframeTrack? track, float time, float[] expected, string what)
    {
        Assert.True(track is not null, what + " has a track");
        var actual = Sample(track!, time);
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.Near(expected[i], actual[i], Tolerance, $"{what} at {time}, element {i}");
        }
    }

    private static void AssertMatrix(Matrix4x4 expected, Matrix4x4 actual, double tolerance, string what)
    {
        var e = ToArray(expected);
        var a = ToArray(actual);
        for (var i = 0; i < 16; i++)
        {
            Assert.Near(e[i], a[i], tolerance, $"{what}, element {i}");
        }
    }

    private static float[] ToArray(Matrix4x4 m) =>
        [m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44];

    /// <summary>The matrix of a rotation followed by a translation, the way a joint's local pose is one.</summary>
    private static Matrix4x4 Pose(Vector3 position, Quaternion rotation) => Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(position);

    private static Matrix4x4 Pose(KeyframeTrack? position, KeyframeTrack? rotation, float time)
    {
        var p = position is null ? Vector3.Zero : new Vector3(Sample(position, time)[0], Sample(position, time)[1], Sample(position, time)[2]);
        var r = rotation is null ? Quaternion.Identity : new Quaternion(Sample(rotation, time)[0], Sample(rotation, time)[1], Sample(rotation, time)[2], Sample(rotation, time)[3]);
        return Pose(p, r);
    }

    private static Matrix4x4 Inverse(Matrix4x4 m) => Matrix4x4.Invert(m, out var inverse) ? inverse : throw new InvalidOperationException("the matrix has no inverse");

    [Case]
    public static void The_root_joint_keeps_its_motion_by_default_and_hands_it_to_the_clip_when_the_import_extracts_it()
    {
        var kept = GltfRig.Load(RigModels.Path, RigModels.Walker(drive: true));
        var walk = kept.GetClip("Walk");
        Assert.False(walk.HasRootMotion, "an import with no settings leaves the motion in the pose");
        AssertSample(GltfRig.TrackOf(walk, "Hip")!.Value.Position, 2f, [4, 1, 0], "the hip's last key stays in its own track");

        var rig = GltfRig.Load(RigModels.Path, RigModels.Walker(drive: true), settings: Extract);
        var extracted = rig.GetClip("Walk");
        Assert.True(extracted.HasRootMotion, "the hip's translation is the clip's root motion");
        Assert.True(extracted.RootRotation is null, "the walk has no rotation of the hip to extract");
        AssertSample(extracted.RootPosition, 0f, [0, 1, 0], "root position");
        AssertSample(extracted.RootPosition, 1f, [2, 1, 0], "root position");
        AssertSample(extracted.RootPosition, 2f, [4, 1, 0], "root position");
        foreach (var time in new[] { 0f, 1f, 2f })
        {
            AssertSample(GltfRig.TrackOf(extracted, "Hip")!.Value.Position, time, [0, 1, 0], "the hip's held position");
        }

        Assert.Near(2, extracted.Duration, 1e-6, "the clip lasts as long as it did");
        AssertSample(GltfRig.TrackOf(extracted, "Spine")!.Value.Rotation, 2f, [0, 0, 0.70710678f, 0.70710678f], "a joint that is not the root keeps its rotation");
        AssertSample(GltfRig.TrackOf(extracted, "Head")!.Value.Scale, 1f, [2, 2, 2], "a joint that is not the root keeps its scale");
        Assert.False(rig.GetClip("Bob").HasRootMotion, "a clip that does not move the root joint has none to extract");

        var drive = rig.GetClip("Drive");
        AssertSample(drive.RootPosition, 2f, [2, 1, 2], "the drive's root position");
        AssertSample(drive.RootRotation, 2f, [0, 0.70710678f, 0, 0.70710678f], "the drive's root rotation");
        AssertSample(GltfRig.TrackOf(drive, "Hip")!.Value.Rotation, 1.5f, [0, 0, 0, 1], "the hip's held rotation");
        AssertSample(GltfRig.TrackOf(drive, "Spine")!.Value.Rotation, 2f, [0.70710678f, 0, 0, 0.70710678f], "the spine bends as it did");

        var bytes = AnimationClipFormat.Encode(extracted);
        Assert.SequenceEqual(bytes, AnimationClipFormat.Encode(AnimationClipFormat.Decode(bytes)), "a clip with root motion re-encodes to the same bytes");
        Assert.True(AnimationClipFormat.Decode(bytes).HasRootMotion, "root motion survives the baked form");
        Assert.Throws<SkeletalDataException>(() => AnimationClipFormat.Decode([.. bytes, 7]));
    }

    [Case]
    public static void Extracting_root_motion_changes_the_bake_of_the_clips_and_of_nothing_else_unless_asked()
    {
        var model = RigModels.Walker();
        var plain = GltfRig.Bake(RigModels.Path, model, new MemoryFiles());
        var again = GltfRig.Bake(RigModels.Path, model, new MemoryFiles(), settings: new GltfImportSettings());
        Assert.Equal(plain.Count, again.Count, "default settings bake the same files");
        foreach (var file in plain)
        {
            Assert.SequenceEqual(file.Value, again[file.Key], "the default settings change nothing in " + file.Key);
        }

        // The setting reaches the clips and nothing else: what is loaded from the two bakes is the same skeleton, skin and unmoved clip, and a different walk.
        var kept = GltfRig.Load(RigModels.Path, model);
        var rig = GltfRig.Load(RigModels.Path, model, settings: Extract);
        Assert.SequenceEqual(SkeletonFormat.Encode(kept.GetSkeleton("Walker")), SkeletonFormat.Encode(rig.GetSkeleton("Walker")), "the skeleton does not depend on the root motion setting");
        Assert.SequenceEqual(SkinFormat.Encode(kept.GetSkin("Body")), SkinFormat.Encode(rig.GetSkin("Body")), "the skin does not depend on the root motion setting");
        Assert.SequenceEqual(AnimationClipFormat.Encode(kept.GetClip("Bob")), AnimationClipFormat.Encode(rig.GetClip("Bob")), "a clip that does not move the root joint is the same either way");
        Assert.False(AnimationClipFormat.Encode(kept.GetClip("Walk")).AsSpan().SequenceEqual(AnimationClipFormat.Encode(rig.GetClip("Walk"))), "the walk moves the root joint, so it bakes differently");
    }

    [Case]
    public static void A_clip_gives_the_move_of_the_root_Entity_between_two_times_as_the_matrices_of_the_root_joint_say()
    {
        // The root joint starts away from the origin and turned, so the move is not simply the difference of two poses.
        var startRotation = Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(0.4f, -0.2f, 0.3f));
        var endRotation = Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(1.9f, 0.5f, -0.6f));
        var middleRotation = Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(1.0f, 0.1f, 0.2f));
        var position = new KeyframeTrack([0f, 1f, 3f], [1, 2, 3, 2, 2, 3, 4, 0, -1], 3, Interpolation.Linear);
        var rotation = new KeyframeTrack(
            [0f, 1f, 3f],
            [startRotation.X, startRotation.Y, startRotation.Z, startRotation.W, middleRotation.X, middleRotation.Y, middleRotation.Z, middleRotation.W, endRotation.X, endRotation.Y, endRotation.Z, endRotation.W],
            4,
            Interpolation.Linear,
            isRotation: true);
        var clip = new AnimationClip([], null, loops: false, position, rotation);
        Assert.Near(3, clip.Duration, 1e-6, "root motion is part of the duration");

        var held = Pose(position, rotation, 0f);
        foreach (var (from, to) in new[] { (0.0, 1.0), (0.25, 0.5), (0.5, 2.0), (1.0, 3.0), (0.0, 3.0), (2.5, 7.0) })
        {
            clip.RootDelta(from, to - from, out var move, out var turn);
            var before = Pose(position, rotation, (float)from);
            var after = Pose(position, rotation, (float)Math.Min(to, 3.0));

            // M(t) = held^-1 * J(t) moves an Entity from its first place; the Frame's move takes M(from) to M(to).
            var expected = Inverse(held) * after * Inverse(before) * held;
            AssertMatrix(expected, Pose(move, turn), PoseTolerance, $"the move from {from} to {to}");
        }

        // A looping clip carries on from where it ended: the move over a wrap is the rest of this loop, then the whole loops, then the start of the last one, each applied after the one before.
        var looping = new AnimationClip([], null, loops: true, position, rotation);
        Matrix4x4 Segment(double a, double b) => Inverse(held) * Pose(position, rotation, (float)b) * Inverse(Pose(position, rotation, (float)a)) * held;
        foreach (var (from, elapsed, wraps) in new[] { (2.5, 1.0, 1), (1.0, 7.0, 2), (0.0, 9.5, 3) })
        {
            var end = from + elapsed;
            var expected = Segment(0, end - (wraps * 3.0));
            for (var whole = 1; whole < wraps; whole++)
            {
                expected *= Segment(0, 3);
            }

            expected *= Segment(from, 3);
            looping.RootDelta(from, elapsed, out var move, out var turn);
            AssertMatrix(expected, Pose(move, turn), PoseTolerance, $"the move over {wraps} wrap(s) from {from}");
        }

        clip.RootDelta(2.0, 0.0, out var none, out var noTurn);
        Assert.Equal(Vector3.Zero, none, "no time, no move");
        Assert.Near(1, noTurn.W, Tolerance, "no time, no turn");
        new AnimationClip([]).RootDelta(0, 1, out var nothing, out var nothingTurn);
        Assert.Equal(Vector3.Zero, nothing, "a clip without root motion never moves the Entity");
        Assert.Near(1, nothingTurn.W, Tolerance, "a clip without root motion never turns the Entity");
    }

    [Case]
    public static void A_looping_clip_carries_its_motion_over_the_wrap_and_a_clip_that_does_not_loop_stops_at_its_end()
    {
        var position = new KeyframeTrack([0f, 2f], [0, 1, 0, 4, 1, 0], 3, Interpolation.Linear);
        var looping = new AnimationClip([], null, loops: true, position, null);
        var once = new AnimationClip([], null, loops: false, position, null);

        void Check(AnimationClip clip, double from, double elapsed, float expected, string what)
        {
            clip.RootDelta(from, elapsed, out var move, out var turn);
            Assert.Near(expected, move.X, Tolerance, what + ", x");
            Assert.Near(0, move.Y, Tolerance, what + ", y");
            Assert.Near(0, move.Z, Tolerance, what + ", z");
            Assert.Near(1, turn.W, Tolerance, what + ", turn");
        }

        Check(looping, 0.5, 0.5, 1f, "inside the loop");
        Check(looping, 1.5, 1.0, 2f, "over the wrap: half a second to the end and half a second from the start");
        Check(looping, 0.0, 5.0, 10f, "two whole loops and a half");
        Check(looping, 1.0, 40.0, 80f, "twenty loops");
        Check(once, 1.5, 3.0, 1f, "a clip that does not loop moves to its end");
        Check(once, 2.0, 1.0, 0f, "and then no more");
        Check(once, 3.5, 1.0, 0f, "a time past the end is at the end");
    }

    [Case]
    public static void An_Entity_that_applies_the_root_motion_of_each_Frame_wears_the_pose_the_clip_had_before_it_was_extracted()
    {
        var model = RigModels.Walker(drive: true);
        using var original = SkeletalRig.Baked(RigModels.Path, model, null, "Walker", "Drive");
        using var extracted = SkeletalRig.Baked(RigModels.Path, model, Extract, "Walker", "Drive");
        var drawn = original.Spawn(GltfRig.ClipRef(RigModels.Path, "Drive"));
        var mover = extracted.Spawn(GltfRig.ClipRef(RigModels.Path, "Drive"));

        // Two seconds loop; a hundred and twenty Frames of 1/64 second stop short of the wrap, where the original pose jumps back and the moving Entity carries on.
        Matrix4x4 firstHip = default;
        var farthest = 0f;
        for (var frame = 1; frame <= 120; frame++)
        {
            original.Step();
            extracted.Step();
            ref var animator = ref extracted.World.Get<Animator>(mover);
            animator.ApplyRootMotion(ref extracted.World.Get<LocalTransform>(mover));

            var local = extracted.World.Get<LocalTransform>(mover);
            var entity = Matrix4x4.CreateFromQuaternion(local.Rotation) * Matrix4x4.CreateTranslation(local.Position);
            var drawnPose = original.PoseOf(drawn);
            var heldPose = extracted.PoseOf(mover);
            if (frame == 1)
            {
                firstHip = heldPose.Model[0];
                AssertMatrix(Matrix4x4.Identity, entity, PoseTolerance, "the first Frame has no time to move in");
            }

            AssertMatrix(firstHip, heldPose.Model[0], PoseTolerance, $"the root joint is held where the clip starts, frame {frame}");
            for (var joint = 0; joint < 3; joint++)
            {
                // A vertex goes through the skin of the pose, then the Entity's matrix; the moving Entity must put it where the original pose did.
                AssertMatrix(drawnPose.Skin[joint], heldPose.Skin[joint] * entity, PoseTolerance, $"joint {joint} skin, frame {frame}");
            }

            farthest = Math.Max(farthest, local.Position.Length());
        }

        Assert.True(farthest > 2f, "the Entity moved a good way: " + farthest);
    }

    [Case]
    public static void Applying_the_root_motion_to_a_turned_and_scaled_Transform_composes_like_the_matrix_product()
    {
        using var rig = SkeletalRig.Baked(RigModels.Path, RigModels.Walker(drive: true), Extract, "Walker", "Drive");
        var entity = rig.Spawn(GltfRig.ClipRef(RigModels.Path, "Drive"));
        var start = new LocalTransform
        {
            Position = new Vector3(5, 0, -3),
            Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2),
            Scale = new Vector3(2, 2, 2),
        };
        rig.World.Get<LocalTransform>(entity) = start;
        rig.Step();
        for (var frame = 0; frame < 40; frame++)
        {
            rig.Step();
            var animator = rig.World.Get<Animator>(entity);
            ref var transform = ref rig.World.Get<LocalTransform>(entity);
            var before = Matrix4x4.CreateScale(transform.Scale) * Matrix4x4.CreateFromQuaternion(transform.Rotation) * Matrix4x4.CreateTranslation(transform.Position);
            var move = Pose(animator.RootPosition, animator.RootRotation);
            animator.ApplyRootMotion(ref transform);
            var after = Matrix4x4.CreateScale(transform.Scale) * Matrix4x4.CreateFromQuaternion(transform.Rotation) * Matrix4x4.CreateTranslation(transform.Position);
            AssertMatrix(move * before, after, PoseTolerance, $"the Transform after frame {frame}");
        }

        Assert.Equal(new Vector3(2, 2, 2), rig.World.Get<LocalTransform>(entity).Scale, "root motion never scales the Entity");
    }

    [Case]
    public static void Only_slots_that_play_a_whole_skeleton_give_root_motion_and_by_their_weight_and_speed()
    {
        float DeltaOf(AnimatorEdit? edit)
        {
            using var rig = SkeletalRig.Baked(RigModels.Path, RigModels.Walker(), Extract, "Walker", "Walk");
            var entity = rig.Spawn(GltfRig.ClipRef(RigModels.Path, "Walk"));
            rig.Step();
            ref var animator = ref rig.World.Get<Animator>(entity);
            edit?.Invoke(ref animator);
            rig.Step();
            return rig.World.Get<Animator>(entity).RootPosition.X;
        }

        // The walk moves the root two metres a second and a Frame is 1/64 second.
        Assert.Near(2f / 64, DeltaOf(null), Tolerance, "a playing slot");
        Assert.Near(1f / 64, DeltaOf((ref Animator a) => a.Slot0.Weight = 0.5f), Tolerance, "half the weight, half the move");
        Assert.Near(4f / 64, DeltaOf((ref Animator a) => a.Slot0.Speed = 2f), Tolerance, "twice the speed, twice the move");
        Assert.Equal(0f, DeltaOf((ref Animator a) => a.Slot0.Flags = AnimationSlotFlags.None), "a paused slot does not move the Entity");
        Assert.Equal(0f, DeltaOf((ref Animator a) => a.Slot0.Weight = 0f), "a slot with no weight does not move the Entity");
        Assert.Equal(0f, DeltaOf((ref Animator a) => a.Slot0.Flags = AnimationSlotFlags.Playing | AnimationSlotFlags.Additive), "an additive slot adds to the pose, not to the Entity");
        Assert.Equal(0f, DeltaOf((ref Animator a) => a.Slot0.Mask = 1), "a masked slot poses part of the skeleton, not the Entity");
    }
}
