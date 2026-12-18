using System;
using System.Linq;
using System.Numerics;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Ecs;
using DotNetGE.Recordings;
using DotNetGE.Testing.Cases;
using DotNetGE.Transforms;

namespace DotNetGE.Animation.Cases;

/// <summary>
/// Imported clips play deterministically (ADR 0028, ADR 0020): sampling a clip is a pure function of the time asked, a pose has the same hash however often and in whatever order it is sampled and whichever bake
/// the clip came from, a hash of the poses of a played clip is pinned, and a Snapshot taken in the middle of a playback restores into a World that carries on exactly where the first one went, in its poses,
/// its root motion and its World hash.
/// </summary>
public static class ClipDeterminismCases
{
    private const ulong Offset = 14695981039346656037UL;

    private const ulong Prime = 1099511628211UL;

    /// <summary>The pinned hash rounds a skin matrix element to a two-hundredth.</summary>
    private const double Grid = 200.0;

    private static ulong Add(ulong hash, int value)
    {
        for (var shift = 0; shift < 32; shift += 8)
        {
            hash = (hash ^ (byte)(value >> shift)) * Prime;
        }

        return hash;
    }

    /// <summary>The FNV-1a hash of every bit of the skin matrices of a pose.</summary>
    private static ulong BitHash(SkeletonPose pose)
    {
        var hash = Offset;
        foreach (var matrix in pose.Skin)
        {
            foreach (var value in Elements(matrix))
            {
                hash = Add(hash, BitConverter.SingleToInt32Bits(value));
            }
        }

        return hash;
    }

    /// <summary>
    /// The FNV-1a hash of the skin matrices of a pose rounded to a two-hundredth, which every runtime computes alike: the last bits of a float depend on how a runtime fuses its arithmetic (a few parts in ten million), and a rounding
    /// does not as long as no value sits within a hundredth of a step from the middle between two roundings (fifty thousand times the error), which the hash asserts.
    /// </summary>
    private static ulong RoundedHash(ulong hash, SkeletonPose pose, string context)
    {
        foreach (var matrix in pose.Skin)
        {
            foreach (var value in Elements(matrix))
            {
                var scaled = value * Grid;
                var distance = Math.Abs(scaled - Math.Floor(scaled) - 0.5);
                Assert.True(distance > 0.01,$"{context}: {value} is too close to a rounding boundary for a hash that every runtime must agree on");
                hash = Add(hash, (int)Math.Round(scaled));
            }
        }

        return hash;
    }

    private static float[] Elements(Matrix4x4 m) =>
        [m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44];

    private static ulong HashAt(Skeleton skeleton, AnimationClip clip, double time)
    {
        var pose = new SkeletonPose(skeleton);
        pose.Evaluate([new PoseLayer(clip, time, 1f)]);
        return BitHash(pose);
    }

    [Case]
    public static void Sampling_an_imported_clip_gives_bit_identical_poses_in_any_order_any_number_of_times_and_from_any_bake()
    {
        var model = RigModels.Walker(drive: true);
        var first = GltfRig.Load(RigModels.Path, model);
        var second = GltfRig.Load(RigModels.Path, model);
        var times = Enumerable.Range(0, 140).Select(i => i / 64.0).Concat([0.1, 0.7123456789, 1.999999, 2.0, 5.3]).ToArray();
        foreach (var name in new[] { "Walk", "Bob", "Drive" })
        {
            var skeleton = first.GetSkeleton("Walker");
            var clip = first.GetClip(name);
            var forward = times.Select(t => HashAt(skeleton, clip, t)).ToArray();

            // The same pose object reused over reversed times, a fresh one per time from the other bake, and the first bake sampled again.
            var reused = new SkeletonPose(skeleton);
            var reversed = new ulong[times.Length];
            for (var i = times.Length - 1; i >= 0; i--)
            {
                reused.Evaluate([new PoseLayer(clip, times[i], 1f)]);
                reversed[i] = BitHash(reused);
            }

            var other = times.Select(t => HashAt(second.GetSkeleton("Walker"), second.GetClip(name), t)).ToArray();
            var again = times.Select(t => HashAt(skeleton, clip, t)).ToArray();
            Assert.SequenceEqual(forward, reversed, name + ": the pose at a time does not depend on the poses before it");
            Assert.SequenceEqual(forward, other, name + ": two bakes of the model sample alike");
            Assert.SequenceEqual(forward, again, name + ": asking again gives the same bits");
            Assert.True(forward.Distinct().Count() > 20, name + ": the hash tells poses apart, or the Case proves nothing");
        }
    }

    [Case]
    public static void The_hash_of_the_poses_of_a_played_clip_is_pinned_in_a_form_every_runtime_agrees_on()
    {
        using var rig = SkeletalRig.Baked(RigModels.Path, RigModels.Walker(drive: true), null, "Walker", "Drive");
        var entity = rig.Spawn(GltfRig.ClipRef(RigModels.Path, "Drive"));
        var hash = Offset;
        for (var frame = 1; frame <= 128; frame++)
        {
            rig.Step();
            if (frame % 16 == 0)
            {
                hash = RoundedHash(hash, rig.PoseOf(entity), $"frame {frame}");
            }
        }

        // A hash of eight poses, one every quarter second of the two-second drive. It changes when the importer, the sampler or the skinning maths does; the Cases that compare matrices say which.
        Assert.Equal(5387907946946192732UL, hash, "the pinned hash of the drive's poses");
    }

    private static ulong Fresh(byte[] model, AssetRef<AnimationClip> clip)
    {
        using var rig = SkeletalRig.Baked(RigModels.Path, model, new GltfImportSettings { RootMotion = RootMotionMode.Extract }, "Walker", "Drive");
        rig.Spawn(clip);
        return WorldHash.Of(rig.Game);
    }

    [Case]
    public static void The_World_hash_of_a_played_clip_is_the_same_in_every_run_and_moves_with_the_playback()
    {
        ulong Played(int frames)
        {
            using var rig = SkeletalRig.Baked(RigModels.Path, RigModels.Walker(drive: true), null, "Walker", "Drive");
            rig.Spawn(GltfRig.ClipRef(RigModels.Path, "Drive"));
            rig.Step(1);
            for (var frame = 1; frame < frames; frame++)
            {
                rig.Step();
            }

            return WorldHash.Of(rig.Game);
        }

        var hashes = Enumerable.Range(1, 40).Select(Played).ToArray();
        Assert.SequenceEqual(hashes, Enumerable.Range(1, 40).Select(Played), "two runs of the same playback hash alike Frame by Frame");
        Assert.Equal(hashes.Length, hashes.Distinct().Count(), "every Frame of the playback is a different World");
    }

    [Case]
    public static void A_Snapshot_taken_in_the_middle_of_a_playback_restores_a_World_that_plays_on_exactly_as_the_first_did()
    {
        var model = RigModels.Walker(drive: true);
        var clip = GltfRig.ClipRef(RigModels.Path, "Drive");
        using var first = SkeletalRig.Baked(RigModels.Path, model, new GltfImportSettings { RootMotion = RootMotionMode.Extract }, "Walker", "Drive");
        var entity = first.Spawn(clip);

        void StepAndMove(SkeletalRig rig)
        {
            rig.Step();
            rig.World.Get<Animator>(entity).ApplyRootMotion(ref rig.World.Get<LocalTransform>(entity));
        }

        for (var frame = 0; frame < 50; frame++)
        {
            StepAndMove(first);
        }

        var snapshot = first.World.TakeSnapshot();
        var time = first.World.Get<Animator>(entity).Slot0.Time;
        Assert.True(time > 0.5 && time < 1.0, "the Snapshot is taken part of the way into the clip: " + time);

        using var resumed = SkeletalRig.Baked(RigModels.Path, model, new GltfImportSettings { RootMotion = RootMotionMode.Extract }, "Walker", "Drive");
        resumed.Restore(snapshot);
        Assert.Equal(time, resumed.World.Get<Animator>(entity).Slot0.Time, "the restored Animator is where it was");
        Assert.Equal(WorldHash.Of(first.Game), WorldHash.Of(resumed.Game), "the restored World hashes as the World the Snapshot was taken of");
        Assert.NotEqual(WorldHash.Of(first.Game), Fresh(model, clip), "a World that has not played hashes differently, or the hash proves nothing");

        // A restored Game's first Frame has no time before it, so the restored World shows the moment of the Snapshot in it, and each Frame after it matches one of the first World's.
        StepAndMove(resumed);
        Assert.Equal(BitHash(first.PoseOf(entity)), BitHash(resumed.PoseOf(entity)), "the first Frame after the restore poses the moment of the Snapshot");
        for (var frame = 1; frame <= 90; frame++)
        {
            StepAndMove(first);
            StepAndMove(resumed);
            Assert.Equal(BitHash(first.PoseOf(entity)), BitHash(resumed.PoseOf(entity)), $"the pose {frame} Frames after the Snapshot");
            Assert.Equal(first.World.Get<LocalTransform>(entity).Position, resumed.World.Get<LocalTransform>(entity).Position, $"the root motion {frame} Frames after the Snapshot");
            Assert.Equal(first.World.Get<Animator>(entity).Slot0.Time, resumed.World.Get<Animator>(entity).Slot0.Time, $"the playback time {frame} Frames after the Snapshot");
            Assert.Equal(WorldHash.Of(first.Game), WorldHash.Of(resumed.Game), $"the World hash {frame} Frames after the Snapshot");
        }
    }
}
