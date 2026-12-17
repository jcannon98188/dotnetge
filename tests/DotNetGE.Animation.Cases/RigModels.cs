using System;
using DotNetGE.Content.Cases;

namespace DotNetGE.Animation.Cases;

/// <summary>What <see cref="RigModels.Walker"/> can do wrong, so a Case can check the importer refuses it.</summary>
internal enum RigFault
{
    None,

    /// <summary>A vertex names a joint the skin does not have.</summary>
    JointOutOfRange,

    /// <summary>A vertex has no weight on any joint.</summary>
    NoWeights,

    /// <summary>A sampler's key times do not increase.</summary>
    UnorderedTimes,

    /// <summary>Two joints of the skin have the same name.</summary>
    SameNames,

    /// <summary>The node that places the skinned mesh names a skin the model does not have.</summary>
    MissingSkin,

    /// <summary>The mesh has no <c>JOINTS_0</c> and <c>WEIGHTS_0</c> although its node has a skin.</summary>
    UnskinnedMesh,
}

/// <summary>
/// Small skinned and animated glTF models written by hand for the importer's Cases: a three-joint chain (Hip, Spine, Head, each one metre above the last) with a skin whose joint list is deliberately not parents-first,
/// a mesh weighted onto it, and two animations. The numbers are small enough to work out on paper, which is how the Cases know what the bake must give.
/// </summary>
internal static class RigModels
{
    public const string Path = "models/walker.gltf";

    public const string GlbPath = "models/walker.glb";

    /// <summary>The node index of each part of <see cref="Walker"/>.</summary>
    public const int BodyNode = 0;

    public const int HipNode = 1;

    public const int SpineNode = 2;

    public const int HeadNode = 3;

    /// <summary>The weights <see cref="Walker"/>'s mesh is given: four per vertex, the last vertex's not adding up to one.</summary>
    public static readonly float[] Weights =
    [
        1f, 0f, 0f, 0f,
        0.5f, 0.5f, 0f, 0f,
        0.25f, 0.75f, 0f, 0f,
        0.2f, 0.2f, 0.2f, 0f,
    ];

    /// <summary>The joints <see cref="Walker"/>'s mesh is given, as indices into the skin's joint list [Head, Hip, Spine].</summary>
    public static readonly ushort[] SkinJoints =
    [
        1, 0, 0, 0,
        1, 2, 0, 0,
        2, 0, 0, 0,
        0, 2, 1, 0,
    ];

    /// <summary>Where each of those joints ends up when the importer puts parents before children: Head 2, Hip 0, Spine 1.</summary>
    public static readonly int[] ReorderedJoint = [2, 0, 1];

    /// <summary>A column-major translation, as glTF stores a matrix.</summary>
    public static float[] Translate(float x, float y, float z) => [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, x, y, z, 1];

    /// <summary>The walker as a <c>.gltf</c> (or a <c>.glb</c>), optionally standing in an Armature node (not a joint) that moves and scales it, with joint indices stored as bytes or as 16-bit integers, and with or without normals on its one primitive.</summary>
    public static byte[] Walker(bool byteJoints = false, bool noNormals = false, bool glb = false, bool animations = true, bool armature = false, RigFault fault = RigFault.None, GltfBuilder? into = null, bool drive = false)
    {
        var b = into ?? new GltfBuilder();
        var position = b.Floats([0, 0, 0, 1, 0, 0, 1, 3, 0, 0, 3, 0], "VEC3");
        int? normal = noNormals ? null : b.Floats(GltfBuilder.QuadNormals, "VEC3");
        var uv = b.Floats(GltfBuilder.QuadUvs, "VEC2");
        var indices = b.Indices16(GltfBuilder.QuadIndices);
        var jointValues = (ushort[])SkinJoints.Clone();
        if (fault == RigFault.JointOutOfRange)
        {
            jointValues[0] = 7;
        }

        var weightValues = (float[])Weights.Clone();
        if (fault == RigFault.NoWeights)
        {
            Array.Clear(weightValues, 0, 4);
        }

        int joints;
        if (byteJoints)
        {
            var bytes = new byte[jointValues.Length];
            for (var i = 0; i < bytes.Length; i++)
            {
                bytes[i] = (byte)jointValues[i];
            }

            joints = b.Joints8(bytes);
        }
        else
        {
            joints = b.Joints16(jointValues);
        }

        var weights = b.Floats(weightValues, "VEC4");
        var primitive = fault == RigFault.UnskinnedMesh
            ? GltfBuilder.Primitive(position, normal, uv, indices: indices)
            : GltfBuilder.Primitive(position, normal, uv, indices: indices, joints: joints, weights: weights);
        var mesh = b.Mesh("Body", primitive);
        var inverseBind = b.Matrices([.. Translate(0, -3, 0), .. Translate(0, -1, 0), .. Translate(0, -2, 0)]);
        b.Node($"\"name\":\"Body\",\"mesh\":{mesh},\"skin\":{(fault == RigFault.MissingSkin ? 4 : 0)}");
        b.Node("\"name\":\"Hip\",\"children\":[2],\"translation\":[0,1,0]");
        b.Node($"\"name\":\"{(fault == RigFault.SameNames ? "Hip" : "Spine")}\",\"children\":[3],\"translation\":[0,1,0]");
        b.Node("\"name\":\"Head\",\"translation\":[0,1,0],\"rotation\":[0,0,0.38268343,0.92387953]");
        b.Skin("Walker", [HeadNode, HipNode, SpineNode], inverseBind);
        if (armature)
        {
            b.Node("\"name\":\"Armature\",\"children\":[1],\"translation\":[0,2,0],\"scale\":[2,2,2]");
            b.Scene(BodyNode, 4);
        }
        else
        {
            b.Scene(BodyNode, HipNode);
        }

        if (animations)
        {
            b.Animation(
                "Walk",
                new GltfChannel(HipNode, "translation", "LINEAR", fault == RigFault.UnorderedTimes ? [0f, 2f, 1f] : [0f, 1f, 2f], [0, 1, 0, 2, 1, 0, 4, 1, 0]),
                new GltfChannel(SpineNode, "rotation", "LINEAR", [0f, 2f], [0, 0, 0, 1, 0, 0, 0.70710678f, 0.70710678f]),
                new GltfChannel(HeadNode, "scale", "STEP", [0f, 1f], [1, 1, 1, 2, 2, 2]));
            b.Animation(
                "Bob",
                new GltfChannel(SpineNode, "translation", "CUBICSPLINE", [0f, 1f], [0, 0, 0, 0, 1, 0, 0, 2, 0, 0, 2, 0, 0, 2, 0, 0, 0, 0]),
                new GltfChannel(BodyNode, "translation", "LINEAR", [0f, 1f], [0, 0, 0, 1, 0, 0]));
        }

        if (drive)
        {
            // The hip drives two metres along x and two along z while it turns a quarter turn about y; the spine bends meanwhile, which is not root motion.
            b.Animation(
                "Drive",
                new GltfChannel(HipNode, "translation", "LINEAR", [0f, 1f, 2f], [0, 1, 0, 2, 1, 0, 2, 1, 2]),
                new GltfChannel(HipNode, "rotation", "LINEAR", [0f, 2f], [0, 0, 0, 1, 0, 0.70710678f, 0, 0.70710678f]),
                new GltfChannel(SpineNode, "rotation", "LINEAR", [0f, 2f], [0, 0, 0, 1, 0.70710678f, 0, 0, 0.70710678f]));
        }

        return glb ? b.ToGlb() : b.ToGltf();
    }
}
