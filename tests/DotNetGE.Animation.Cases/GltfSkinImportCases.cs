using System;
using System.Linq;
using DotNetGE.Content.Build;
using DotNetGE.Graphics;
using DotNetGE.Sampling;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Animation.Cases;

/// <summary>
/// The glTF importer's skins and animations (ADR 0028, ADR 0023): a hand-written model with a three-joint chain, a skin whose joint list is not parents-first and two animations is baked by the content
/// baker, and what the runtime loads is compared with what the model's numbers work out to on paper. The Cases cover the skeleton (order, names, rest pose, inverse binds), the clips (name-hashed tracks,
/// interpolation, channels that are not on a joint) and the skin (remapped joints, normalised weights, the vertex order of the mesh next to it), and what the importer refuses.
/// </summary>
public static class GltfSkinImportCases
{
    private static readonly double Tolerance = Tolerances.Of("keyframe-sample");

    private static float[] Sample(KeyframeTrack track, float time)
    {
        var result = new float[track.Components];
        track.Sample(time, result);
        return result;
    }

    private static void AssertVector(float[] expected, float[] actual, string what)
    {
        Assert.Equal(expected.Length, actual.Length, what + " length");
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.Near(expected[i], actual[i], Tolerance, $"{what}, element {i}");
        }
    }

    [Case]
    public static void A_skin_bakes_to_a_skeleton_with_parents_first_names_rest_pose_and_inverse_binds()
    {
        foreach (var glb in new[] { false, true })
        {
            var path = glb ? RigModels.GlbPath : RigModels.Path;
            var rig = GltfRig.Load(path, RigModels.Walker(glb: glb));
            var skeleton = rig.GetSkeleton("Walker");

            Assert.Equal(3, skeleton.JointCount, "the skin has three joints");
            var joints = skeleton.Joints.ToArray();
            Assert.SequenceEqual(new[] { "Hip", "Spine", "Head" }, joints.Select(j => j.Name), "a parent comes before its children although the skin lists Head first");
            Assert.SequenceEqual(new[] { -1, 0, 1 }, joints.Select(j => j.Parent), "the parents are the nodes' parents, as indices of the reordered joints");

            foreach (var joint in joints)
            {
                Assert.Near(0, joint.Position.X, Tolerance, joint.Name + " rest x");
                Assert.Near(1, joint.Position.Y, Tolerance, joint.Name + " rest y");
                Assert.Near(0, joint.Position.Z, Tolerance, joint.Name + " rest z");
                Assert.Near(1, joint.Scale.X, Tolerance, joint.Name + " rest scale");
            }

            Assert.Near(0, joints[0].Rotation.Z, Tolerance, "the hip rests unrotated");
            Assert.Near(1, joints[0].Rotation.W, Tolerance, "the hip rests unrotated");
            Assert.Near(0.38268343, joints[2].Rotation.Z, Tolerance, "the head rests turned 45 degrees about Z");
            Assert.Near(0.92387953, joints[2].Rotation.W, Tolerance, "the head rests turned 45 degrees about Z");

            // The skin lists the inverse binds as [Head, Hip, Spine] = translations of -3, -1 and -2 in y.
            Assert.Equal(-1f, joints[0].InverseBind.M42, "the hip's inverse bind is the one the skin gives the hip, not the first one");
            Assert.Equal(-2f, joints[1].InverseBind.M42, "the spine's inverse bind");
            Assert.Equal(-3f, joints[2].InverseBind.M42, "the head's inverse bind");
            Assert.Equal(1f, joints[0].InverseBind.M11, "the rest of an inverse bind matrix is the identity");
            Assert.Equal(1f, joints[0].InverseBind.M44, "the last element of an inverse bind matrix");
        }
    }

    [Case]
    public static void Nodes_above_the_first_joint_are_folded_into_the_rest_pose_of_the_root_joint()
    {
        // The Armature node (not a joint) is moved up 2 and scaled by 2, so the hip, one metre above it, rests 1 * 2 + 2 = 4 up with scale 2.
        var rig = GltfRig.Load(RigModels.Path, RigModels.Walker(armature: true));
        var joints = rig.GetSkeleton("Walker").Joints.ToArray();
        Assert.SequenceEqual(new[] { "Hip", "Spine", "Head" }, joints.Select(j => j.Name));
        Assert.Near(0, joints[0].Position.X, Tolerance, "hip x");
        Assert.Near(4, joints[0].Position.Y, Tolerance, "hip y includes the armature");
        Assert.Near(2, joints[0].Scale.X, Tolerance, "hip scale includes the armature");
        Assert.Near(2, joints[0].Scale.Y, Tolerance, "hip scale includes the armature");
        Assert.Near(1, joints[0].Rotation.W, Tolerance, "hip rotation");
        Assert.Near(1, joints[1].Position.Y, Tolerance, "the spine is still one metre above the hip: it is under a joint, not the armature");
        Assert.Near(1, joints[1].Scale.X, Tolerance, "the spine's own scale");

        // The hip's walk replaces its rest pose, so it has to carry the armature too: a key at (x, y, z) lands at (2x, 2y + 2, 2z), the armature scaling and then lifting it.
        var hip = GltfRig.TrackOf(rig.GetClip("Walk"), "Hip")!.Value.Position!;
        AssertVector([0, 4, 0], Sample(hip, 0f), "the hip's first key, under the armature");
        AssertVector([2, 4, 0], Sample(hip, 0.5f), "the hip at half a second, under the armature");
        AssertVector([8, 4, 0], Sample(hip, 2f), "the hip's last key, under the armature");

        // The spine's rotation track is not under the armature, so it stays as the file has it.
        AssertVector([0, 0, 0.70710678f, 0.70710678f], Sample(GltfRig.TrackOf(rig.GetClip("Walk"), "Spine")!.Value.Rotation!, 2f), "the spine's last key is the file's");
    }

    [Case]
    public static void Animations_bake_to_clips_with_name_hashed_tracks_that_sample_as_the_file_says()
    {
        var rig = GltfRig.Load(RigModels.Path, RigModels.Walker());
        var walk = rig.GetClip("Walk");

        Assert.Equal(3, walk.JointTracks.Length, "Walk animates three joints");
        Assert.Equal(0, walk.MorphTracks.Length, "Walk has no morph tracks");
        Assert.Near(2, walk.Duration, 1e-6, "the duration is the last key time");
        Assert.True(walk.Loops, "a glTF animation has no loop flag, so a clip loops");

        var hip = GltfRig.TrackOf(walk, "Hip")!.Value;
        Assert.True(hip.Position is not null && hip.Rotation is null && hip.Scale is null, "the hip has a translation track only");
        Assert.Equal(Interpolation.Linear, hip.Position!.Interpolation);
        Assert.SequenceEqual(new[] { 0f, 1f, 2f }, hip.Position.Times.ToArray());
        AssertVector([1, 1, 0], Sample(hip.Position, 0.5f), "the hip at half a second");
        AssertVector([3, 1, 0], Sample(hip.Position, 1.5f), "the hip at one and a half seconds");

        var spine = GltfRig.TrackOf(walk, "Spine")!.Value;
        Assert.True(spine.Rotation is not null && spine.Position is null, "the spine has a rotation track only");
        Assert.True(spine.Rotation!.IsRotation, "a four-component track is a rotation");
        AssertVector([0, 0, 0.38268343f, 0.92387953f], Sample(spine.Rotation, 1f), "the spine halfway through its quarter turn is at 45 degrees about Z");
        AssertVector([0, 0, 0.70710678f, 0.70710678f], Sample(spine.Rotation, 2f), "the spine at the end is at 90 degrees about Z");

        var head = GltfRig.TrackOf(walk, "Head")!.Value;
        Assert.Equal(Interpolation.Step, head.Scale!.Interpolation);
        AssertVector([1, 1, 1], Sample(head.Scale, 0.99f), "the head's scale holds until the next key");
        AssertVector([2, 2, 2], Sample(head.Scale, 1f), "the head's scale steps at the key");

        var bob = rig.GetClip("Bob");
        Assert.Equal(1, bob.JointTracks.Length, "Bob's channel on a node that is not a joint is left out");
        var bobSpine = GltfRig.TrackOf(bob, "Spine")!.Value.Position!;
        Assert.Equal(Interpolation.CubicSpline, bobSpine.Interpolation);
        Assert.Equal(18, bobSpine.Values.Length, "a cubic spline key carries an in-tangent, a value and an out-tangent");
        AssertVector([0, 1, 0], Sample(bobSpine, 0f), "Bob at the first key");
        AssertVector([0, 1.5f, 0], Sample(bobSpine, 0.5f), "Bob halfway: the Hermite curve of the keys and tangents of the file");
        AssertVector([0, 2, 0], Sample(bobSpine, 1f), "Bob at the last key");
        Assert.True(GltfRig.TrackOf(bob, "Body") is null, "the mesh node is not a joint");
    }

    [Case]
    public static void A_skin_bakes_remapped_joints_and_normalised_weights_for_byte_and_short_joint_indices()
    {
        foreach (var byteJoints in new[] { false, true })
        {
            var rig = GltfRig.Load(RigModels.Path, RigModels.Walker(byteJoints: byteJoints));
            var skin = rig.GetSkin("Body");

            Assert.Equal(4, skin.VertexCount, "one skin vertex for each vertex of the mesh");
            Assert.True(skin.HasJoints, "the vertices have joints");
            Assert.Equal(0, skin.MorphTargetCount, "no morph targets are imported");

            // The skin lists [Head, Hip, Spine]; the skeleton is [Hip, Spine, Head], so old 0, 1, 2 become 2, 0, 1.
            ushort[] expectedJoints =
            [
                0, 2, 2, 2,
                0, 1, 2, 2,
                1, 2, 2, 2,
                2, 1, 0, 2,
            ];
            Assert.SequenceEqual(expectedJoints, skin.Joints.ToArray(), $"joints follow the reordered skeleton (byte indices: {byteJoints})");

            float third = 1f / 3f;
            float[] expectedWeights =
            [
                1f, 0f, 0f, 0f,
                0.5f, 0.5f, 0f, 0f,
                0.25f, 0.75f, 0f, 0f,
                third, third, third, 0f,
            ];
            for (var i = 0; i < expectedWeights.Length; i++)
            {
                Assert.Near(expectedWeights[i], skin.Weights[i], 1e-6, $"weight {i}: each vertex's weights add up to one");
            }

            Assert.SequenceEqual(new ushort[] { 0, 1, 2 }, skin.UsedJoints.ToArray(), "the joints some vertex pulls on");
        }
    }

    [Case]
    public static void A_skinned_primitive_without_normals_is_flat_shaded_and_its_skin_follows_the_new_vertices()
    {
        var rig = GltfRig.Load(RigModels.Path, RigModels.Walker(noNormals: true));
        var skin = rig.GetSkin("Body");

        // The quad's indices are 0 1 2 0 2 3: flat shading gives every corner its own vertex, and each takes the influences of the vertex it came from.
        Assert.Equal(6, skin.VertexCount, "six corners, six vertices");
        int[] sources = [0, 1, 2, 0, 2, 3];
        ushort[] joints = [0, 2, 2, 2, 0, 1, 2, 2, 1, 2, 2, 2, 2, 1, 0, 2];
        for (var corner = 0; corner < sources.Length; corner++)
        {
            for (var k = 0; k < 4; k++)
            {
                var source = sources[corner];
                Assert.Equal(joints[(source * 4) + k], skin.Joints[(corner * 4) + k], $"corner {corner} influence {k} is vertex {source}'s");
            }
        }

        Assert.Near(0.5, skin.Weights[(1 * 4) + 1], 1e-6, "corner 1 is vertex 1");
        Assert.Near(1.0 / 3.0, skin.Weights[(5 * 4) + 2], 1e-6, "corner 5 is vertex 3");
    }

    [Case]
    public static void Baking_a_skinned_model_twice_gives_the_same_bytes_and_the_skin_has_its_own_asset_ids()
    {
        var first = GltfRig.Bake(RigModels.Path, RigModels.Walker(), new DotNetGE.Content.Cases.MemoryFiles());
        var second = GltfRig.Bake(RigModels.Path, RigModels.Walker(), new DotNetGE.Content.Cases.MemoryFiles());
        Assert.SequenceEqual(first.Keys.OrderBy(k => k, StringComparer.Ordinal), second.Keys.OrderBy(k => k, StringComparer.Ordinal), "the same files");
        foreach (var pair in first)
        {
            Assert.SequenceEqual(pair.Value, second[pair.Key], $"the baked file {pair.Key} is the same");
        }

        var withoutAnimations = GltfRig.Bake(RigModels.Path, RigModels.Walker(animations: false), new DotNetGE.Content.Cases.MemoryFiles());
        Assert.True(withoutAnimations.Values.Sum(b => b.Length) < first.Values.Sum(b => b.Length), "a model with no animations bakes no clips");
    }

    private static string Refusal(Action bake)
    {
        try
        {
            bake();
        }
        catch (GltfException exception)
        {
            return exception.Message;
        }
        catch (BakeException exception)
        {
            return exception.Message + " " + exception.InnerException?.Message;
        }

        throw new CaseAssertionException("the model should have been refused");
    }

    private static string Refusal(RigFault fault) => Refusal(() => GltfRig.Load(RigModels.Path, RigModels.Walker(fault: fault)).GetSkin("Body"));

    [Case]
    public static void The_importer_refuses_skins_and_animations_it_cannot_bake_and_says_why()
    {
        var outOfRange = Refusal(RigFault.JointOutOfRange);
        Assert.True(outOfRange.Contains("joint", StringComparison.OrdinalIgnoreCase), "the message names the joint: " + outOfRange);

        var noWeights = Refusal(RigFault.NoWeights);
        Assert.True(noWeights.Contains("weight", StringComparison.OrdinalIgnoreCase), "the message names the weights: " + noWeights);

        var unordered = Refusal(RigFault.UnorderedTimes);
        Assert.True(unordered.Contains("Walk", StringComparison.Ordinal), "the message names the animation: " + unordered);

        var sameNames = Refusal(RigFault.SameNames);
        Assert.True(sameNames.Contains("Hip", StringComparison.Ordinal), "the message names the joint that repeats: " + sameNames);

        var missing = Refusal(RigFault.MissingSkin);
        Assert.True(missing.Contains("skin", StringComparison.OrdinalIgnoreCase), "the message names the skin: " + missing);

        var unskinned = Refusal(RigFault.UnskinnedMesh);
        Assert.True(unskinned.Contains("JOINTS_0", StringComparison.Ordinal), "the message names the missing attribute: " + unskinned);
    }
}