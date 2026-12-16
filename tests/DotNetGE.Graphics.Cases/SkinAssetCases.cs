using System;
using System.Numerics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Graphics.Cases;

/// <summary>
/// The skin Asset kind (ADR 0028, ADR 0023): its baked form reads back as what was written, damaged bytes are refused with the Asset's own exception, and the facts the renderers take from it (which joints a vertex
/// really hangs on, how far a morph target can move a vertex) are the ones written into the hand-made skins here.
/// </summary>
public static class SkinAssetCases
{
    private static SkinAsset Two()
    {
        // Three vertices; the third has a weight of 0 on joint 9, which pulls nothing and so is not a joint the vertex needs; two morph targets.
        ushort[] joints = [4, 2, 0, 0, 2, 0, 0, 0, 2, 9, 0, 0];
        float[] weights = [0.25f, 0.75f, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0];
        float[] deltas = [0, 1, 0, -0.5f, 0, 0, 0, 0, 0, 0, 0, 2, 0.5f, -3, 0, 0, 0, 0];
        float[] normals = [0, 0, 1, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0, 0, 1, 0, 0];
        return new SkinAsset(3, joints, weights, 2, deltas, normals);
    }

    [Case]
    public static void A_skin_reads_back_from_its_baked_bytes_as_it_was_written()
    {
        var skin = Two();

        var read = SkinFormat.Decode(SkinFormat.Encode(skin));

        Assert.Equal(3, read.VertexCount);
        Assert.Equal(2, read.MorphTargetCount);
        Assert.True(read.HasJoints && read.HasMorphNormals, "joints and morph normals are both there");
        Assert.SequenceEqual(skin.Joints.ToArray(), read.Joints.ToArray());
        Assert.SequenceEqual(skin.Weights.ToArray(), read.Weights.ToArray());
        Assert.SequenceEqual(skin.PositionDeltas.ToArray(), read.PositionDeltas.ToArray());
        Assert.SequenceEqual(skin.NormalDeltas.ToArray(), read.NormalDeltas.ToArray());
    }

    [Case]
    public static void A_skin_with_only_joints_or_only_morph_targets_keeps_only_that_half()
    {
        var onlyJoints = SkinFormat.Decode(SkinFormat.Encode(new SkinAsset(1, [0, 0, 0, 0], [1, 0, 0, 0])));
        var onlyMorph = SkinFormat.Decode(SkinFormat.Encode(new SkinAsset(1, default, default, 1, [1, 2, 3])));

        Assert.True(onlyJoints.HasJoints && onlyJoints.MorphTargetCount == 0 && !onlyJoints.HasMorphNormals, "joints and nothing else");
        Assert.True(!onlyMorph.HasJoints && onlyMorph.MorphTargetCount == 1 && !onlyMorph.HasMorphNormals, "a morph target and nothing else");
        Assert.SequenceEqual(new float[] { 1, 2, 3 }, onlyMorph.PositionDeltas.ToArray());
    }

    [Case]
    public static void Bytes_that_are_not_a_skin_or_do_not_match_their_counts_are_refused()
    {
        var good = SkinFormat.Encode(Two());

        Assert.Throws<SkinDataException>(() => SkinFormat.Decode(new byte[] { 1, 2, 3 }));
        Assert.Throws<SkinDataException>(() => SkinFormat.Decode(good.AsSpan(0, good.Length - 1)));
        var wrongMagic = (byte[])good.Clone();
        wrongMagic[0] ^= 0xFF;
        Assert.Throws<SkinDataException>(() => SkinFormat.Decode(wrongMagic));
    }

    [Case]
    public static void The_joints_a_skin_uses_are_those_with_a_weight_above_zero_in_order_without_repeats()
    {
        var skin = Two();

        Assert.SequenceEqual(new ushort[] { 2, 4 }, skin.UsedJoints.ToArray());
        Assert.Equal(0, new SkinAsset(1, default, default, 1, [1, 2, 3]).UsedJoints.Length, "a skin with no joints uses none");
    }

    [Case]
    public static void A_morph_targets_reach_is_the_largest_move_on_each_axis_whatever_its_sign()
    {
        var skin = Two();

        Assert.Equal(new Vector3(0.5f, 1, 0), skin.MorphReach(0));
        Assert.Equal(new Vector3(0.5f, 3, 2), skin.MorphReach(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => skin.MorphReach(2));
    }
}
