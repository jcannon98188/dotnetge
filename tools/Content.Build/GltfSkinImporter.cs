using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using DotNetGE.Assets;

namespace DotNetGE.Content.Build;

/// <summary>
/// The importer of <c>skeleton</c> Assets (ADR 0028, ADR 0023): a sub-asset of a glTF model (<c>hero.glb#skeletons/Armature</c>) made from one of its skins. The joints are the skin's, put in an order where a
/// parent comes before its children (the order the skin lists them in is not one), with their rest pose, inverse bind matrices and names. Nodes between joints, and above the first joint of a chain, are not joints:
/// their transforms are folded into the rest pose of the joint under them. The byte layout is the one of the runtime's <c>SkeletonFormat</c>, which the Cases decode the baked bytes with.
/// </summary>
public sealed class SkeletonImporter : IAssetImporter
{
    private readonly ISourceFiles _files;

    /// <summary>Creates the importer over the content folder the model's buffers are read from.</summary>
    public SkeletonImporter(ISourceFiles files)
    {
        _files = files ?? throw new ArgumentNullException(nameof(files));
    }

    /// <inheritdoc />
    public string Kind => "skeleton";

    /// <inheritdoc />
    public int Version => 1;

    /// <inheritdoc />
    public byte[] Import(ImportContext context)
    {
        if (context is null)
        {
            throw new ArgumentNullException(nameof(context));
        }

        var document = GltfSources.Open(context, _files);
        var plan = GltfRigReader.PlanSkeleton(document, GltfRigReader.FindSkin(document, context.Fragment));
        return GltfRigReader.WriteSkeleton(plan);
    }
}

/// <summary>
/// The importer of <c>animation-clip</c> Assets: a sub-asset of a glTF model (<c>hero.glb#clips/Walk</c>) made from one of its animations. Every channel that moves a joint of any of the model's skins becomes a
/// track of that joint, addressed by the hash of the joint's name, so the clip plays on any skeleton whose joint names match. Channels on other nodes and morph target weight channels are left out.
/// </summary>
public sealed class AnimationClipImporter : IAssetImporter
{
    private readonly ISourceFiles _files;

    /// <summary>Creates the importer over the content folder the model's buffers are read from.</summary>
    public AnimationClipImporter(ISourceFiles files)
    {
        _files = files ?? throw new ArgumentNullException(nameof(files));
    }

    /// <inheritdoc />
    public string Kind => "animation-clip";

    /// <inheritdoc />
    public int Version => 1;

    /// <inheritdoc />
    public byte[] Import(ImportContext context)
    {
        if (context is null)
        {
            throw new ArgumentNullException(nameof(context));
        }

        var document = GltfSources.Open(context, _files);
        var clip = GltfRigReader.ReadClip(document, GltfRigReader.FindAnimation(document, context.Fragment), GltfSources.SettingsOf(context).RootMotion == RootMotionMode.Extract);
        return GltfRigReader.WriteClip(clip);
    }
}

/// <summary>
/// The importer of <c>skin</c> Assets: a sub-asset of a glTF model (<c>hero.glb#skins/Body</c>) made from a mesh whose node has a skin. Each vertex gets its four joints (as indices into the baked
/// skeleton, not into the order the glTF skin lists them in) and weights that add up to one, in the vertex order of the baked mesh next to it.
/// </summary>
public sealed class SkinImporter : IAssetImporter
{
    private readonly ISourceFiles _files;

    /// <summary>Creates the importer over the content folder the model's buffers are read from.</summary>
    public SkinImporter(ISourceFiles files)
    {
        _files = files ?? throw new ArgumentNullException(nameof(files));
    }

    /// <inheritdoc />
    public string Kind => "skin";

    /// <inheritdoc />
    public int Version => 1;

    /// <inheritdoc />
    public byte[] Import(ImportContext context)
    {
        if (context is null)
        {
            throw new ArgumentNullException(nameof(context));
        }

        var document = GltfSources.Open(context, _files);
        var mesh = GltfRigReader.FindSkinnedMesh(document, context.Fragment);
        var skin = GltfRigReader.SkinOfMesh(document, mesh) ?? throw new GltfException("The mesh '" + document.Meshes[mesh] + "' of '" + document.Path + "' is not placed by a node with a skin.");
        var plan = GltfRigReader.PlanSkeleton(document, skin);
        return GltfRigReader.WriteSkin(GltfRigReader.ReadSkin(document, mesh, plan));
    }
}

/// <summary>What a glTF skin becomes: its joints in an order that puts parents first.</summary>
internal sealed class SkeletonPlan
{
    public SkeletonPlan(string name, int skin, int[] nodes, int[] parents, string[] names, int[] newIndexOfSkinJoint, float[][] rest, float[][] inverseBind)
    {
        Name = name;
        Skin = skin;
        Nodes = nodes;
        Parents = parents;
        Names = names;
        NewIndexOfSkinJoint = newIndexOfSkinJoint;
        Rest = rest;
        InverseBind = inverseBind;
    }

    /// <summary>The sub-asset name of the skin.</summary>
    public string Name { get; }

    public int Skin { get; }

    /// <summary>The node of each joint, in baked order.</summary>
    public int[] Nodes { get; }

    /// <summary>The parent of each joint (a baked index before its own), or -1.</summary>
    public int[] Parents { get; }

    public string[] Names { get; }

    /// <summary>For each joint in the order the glTF skin lists them, where it is in the baked skeleton.</summary>
    public int[] NewIndexOfSkinJoint { get; }

    /// <summary>For each joint in baked order, ten floats: translation, rotation (x, y, z, w) and scale.</summary>
    public float[][] Rest { get; }

    /// <summary>For each joint in baked order, the 16 floats of its inverse bind matrix in the engine's row-vector order.</summary>
    public float[][] InverseBind { get; }
}

/// <summary>A baked clip: the tracks of each joint, by the hash of its name.</summary>
internal sealed class ClipPlan
{
    public ClipPlan(List<ClipJoint> joints)
    {
        Joints = joints;
    }

    public List<ClipJoint> Joints { get; }

    /// <summary>The translation of the root joint, taken out of its track, when root motion is extracted.</summary>
    public ClipTrack? RootPosition { get; set; }

    /// <summary>The rotation of the root joint, taken out of its track, when root motion is extracted.</summary>
    public ClipTrack? RootRotation { get; set; }
}

internal sealed class ClipJoint
{
    public ClipJoint(ulong hash)
    {
        Hash = hash;
    }

    public ulong Hash { get; }

    public ClipTrack? Position { get; set; }

    public ClipTrack? Rotation { get; set; }

    public ClipTrack? Scale { get; set; }
}

internal sealed class ClipTrack
{
    public ClipTrack(byte interpolation, int components, float[] times, float[] values)
    {
        Interpolation = interpolation;
        Components = components;
        Times = times;
        Values = values;
    }

    public byte Interpolation { get; }

    public int Components { get; }

    public float[] Times { get; }

    public float[] Values { get; }
}

/// <summary>The per-vertex joints and weights of a mesh.</summary>
internal sealed class SkinPlan
{
    public SkinPlan(int vertexCount, ushort[] joints, float[] weights)
    {
        VertexCount = vertexCount;
        Joints = joints;
        Weights = weights;
    }

    public int VertexCount { get; }

    public ushort[] Joints { get; }

    public float[] Weights { get; }
}

/// <summary>Reads the skins and animations of a glTF and writes the baked forms of the Animation and Graphics packages (their byte layouts are duplicated here because the baker cannot reference them).</summary>
internal static class GltfRigReader
{
    private const int MaxJoints = 1024;

    public static string SkeletonFragment(GltfDocument document, int skin) => "skeletons/" + document.Skins[skin];

    public static string ClipFragment(GltfDocument document, int animation) => "clips/" + document.Animations[animation];

    public static string SkinFragment(GltfDocument document, int mesh) => "skins/" + document.Meshes[mesh];

    public static int FindSkin(GltfDocument document, string? fragment) => Find(document, document.Skins, "skeletons/", fragment, "skin");

    public static int FindAnimation(GltfDocument document, string? fragment) => Find(document, document.Animations, "clips/", fragment, "animation");

    public static int FindSkinnedMesh(GltfDocument document, string? fragment) => Find(document, document.Meshes, "skins/", fragment, "mesh");

    private static int Find(GltfDocument document, IReadOnlyList<string> names, string prefix, string? fragment, string what)
    {
        if (fragment is null || !fragment.StartsWith(prefix, StringComparison.Ordinal))
        {
            throw new GltfException("The source of '" + document.Path + "' names '" + fragment + "', which is not a " + what + " sub-asset (" + prefix + "Name).");
        }

        var name = fragment.Substring(prefix.Length);
        for (var i = 0; i < names.Count; i++)
        {
            if (names[i] == name)
            {
                return i;
            }
        }

        throw new GltfException("The model '" + document.Path + "' has no " + what + " '" + name + "'.");
    }

    /// <summary>The skin of the first node that places mesh <paramref name="mesh"/> and has one, or null. Two nodes that place the mesh with different skins cannot share the baked skin.</summary>
    public static int? SkinOfMesh(GltfDocument document, int mesh)
    {
        var nodes = document.NodeList;
        var skins = document.SkinList;
        int? found = null;
        for (var i = 0; i < nodes.Count; i++)
        {
            if (Js.Int(nodes[i], "mesh") != mesh)
            {
                continue;
            }

            var skin = Js.Int(nodes[i], "skin");
            if (skin is null)
            {
                continue;
            }

            if (skin.Value >= skins.Count)
            {
                throw new GltfException("The node " + i + " of '" + document.Path + "' uses skin " + skin.Value + " and the model has " + skins.Count + ".");
            }

            if (found is not null && found.Value != skin.Value)
            {
                throw new GltfException("The mesh '" + document.Meshes[mesh] + "' of '" + document.Path + "' is placed with the skins " + found.Value + " and " + skin.Value + "; a mesh bakes one skin, so give each skin its own mesh.");
            }

            found = skin.Value;
        }

        return found;
    }

    private static int[] ParentsOfNodes(GltfDocument document)
    {
        var nodes = document.NodeList;
        var parents = new int[nodes.Count];
        for (var i = 0; i < parents.Length; i++)
        {
            parents[i] = -1;
        }

        for (var i = 0; i < nodes.Count; i++)
        {
            foreach (var child in Js.Arr(nodes[i], "children"))
            {
                if (!(child is double number) || number != Math.Floor(number) || number < 0 || number >= nodes.Count)
                {
                    throw new GltfException("The node " + i + " of '" + document.Path + "' has a child that does not exist (" + child + ").");
                }

                parents[(int)number] = i;
            }
        }

        return parents;
    }

    public static string JointName(GltfDocument document, int node)
    {
        var name = Js.Str(document.NodeList[node], "name");
        return string.IsNullOrEmpty(name) ? "node" + node.ToString(CultureInfo.InvariantCulture) : name!;
    }

    public static ulong NameHash(string name)
    {
        var hash = 14695981039346656037UL;
        foreach (var b in Encoding.UTF8.GetBytes(name))
        {
            hash = (hash ^ b) * 1099511628211UL;
        }

        return hash;
    }

    /// <summary>Works out the baked skeleton of a skin: parents first, rest poses relative to the nearest joint above, and inverse binds.</summary>
    public static SkeletonPlan PlanSkeleton(GltfDocument document, int skinIndex)
    {
        var skin = document.SkinList[skinIndex];
        var skinName = document.Skins[skinIndex];
        var jointNodes = new List<int>();
        var nodeCount = document.NodeList.Count;
        foreach (var joint in Js.Arr(skin, "joints"))
        {
            if (!(joint is double number) || number != Math.Floor(number) || number < 0 || number >= nodeCount)
            {
                throw new GltfException("The skin '" + skinName + "' of '" + document.Path + "' has a joint that is not a node (" + joint + "); the model has " + nodeCount + " nodes.");
            }

            jointNodes.Add((int)number);
        }

        if (jointNodes.Count == 0 || jointNodes.Count > MaxJoints)
        {
            throw new GltfException("The skin '" + skinName + "' of '" + document.Path + "' has " + jointNodes.Count + " joints; a skeleton has 1 to " + MaxJoints + ".");
        }

        var skinIndexOfNode = new Dictionary<int, int>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (var k = 0; k < jointNodes.Count; k++)
        {
            if (skinIndexOfNode.ContainsKey(jointNodes[k]))
            {
                throw new GltfException("The skin '" + skinName + "' of '" + document.Path + "' lists the node " + jointNodes[k] + " twice.");
            }

            skinIndexOfNode[jointNodes[k]] = k;
            var name = JointName(document, jointNodes[k]);
            if (!names.Add(name))
            {
                throw new GltfException("The skin '" + skinName + "' of '" + document.Path + "' has two joints called '" + name + "'; clips find joints by name, so every joint of a skin needs a name of its own.");
            }
        }

        var nodeParents = ParentsOfNodes(document);

        // The nearest ancestor of each joint that is a joint of the same skin, in skin order.
        var parentOfSkinJoint = new int[jointNodes.Count];
        for (var k = 0; k < jointNodes.Count; k++)
        {
            parentOfSkinJoint[k] = -1;
            var node = nodeParents[jointNodes[k]];
            var steps = 0;
            while (node >= 0)
            {
                if (steps++ > nodeCount)
                {
                    throw new GltfException("The nodes of '" + document.Path + "' contain themselves: a node is its own descendant.");
                }

                if (skinIndexOfNode.TryGetValue(node, out var found))
                {
                    parentOfSkinJoint[k] = found;
                    break;
                }

                node = nodeParents[node];
            }
        }

        // Parents first: each root in skin order, then its children in skin order, depth first.
        var order = new List<int>(jointNodes.Count);
        for (var k = 0; k < jointNodes.Count; k++)
        {
            if (parentOfSkinJoint[k] < 0)
            {
                Emit(k, parentOfSkinJoint, order);
            }
        }

        var newIndex = new int[jointNodes.Count];
        for (var i = 0; i < order.Count; i++)
        {
            newIndex[order[i]] = i;
        }

        var inverseBind = ReadInverseBinds(document, skin, skinName, jointNodes.Count);
        var plan = new SkeletonPlan(
            skinName,
            skinIndex,
            new int[order.Count],
            new int[order.Count],
            new string[order.Count],
            newIndex,
            new float[order.Count][],
            new float[order.Count][]);
        for (var i = 0; i < order.Count; i++)
        {
            var k = order[i];
            var node = jointNodes[k];
            plan.Nodes[i] = node;
            plan.Parents[i] = parentOfSkinJoint[k] < 0 ? -1 : newIndex[parentOfSkinJoint[k]];
            plan.Names[i] = JointName(document, node);
            plan.Rest[i] = RestPose(document, node, nodeParents, skinIndexOfNode);
            plan.InverseBind[i] = inverseBind[k];
        }

        return plan;
    }

    private static void Emit(int joint, int[] parents, List<int> order)
    {
        order.Add(joint);
        for (var k = 0; k < parents.Length; k++)
        {
            if (parents[k] == joint)
            {
                Emit(k, parents, order);
            }
        }
    }

    private static float[][] ReadInverseBinds(GltfDocument document, object? skin, string skinName, int count)
    {
        var result = new float[count][];
        var accessor = Js.Int(skin, "inverseBindMatrices");
        if (accessor is null)
        {
            for (var k = 0; k < count; k++)
            {
                result[k] = new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };
            }

            return result;
        }

        var what = "inverse bind matrices of the skin '" + skinName + "'";
        var data = GltfDocument.ReadFloats(document.Accessor(accessor.Value, 16, what), what, document.Path);
        if (data.Length / 16 < count)
        {
            throw new GltfException("The skin '" + skinName + "' of '" + document.Path + "' has " + count + " joints and " + (data.Length / 16) + " inverse bind matrices.");
        }

        for (var k = 0; k < count; k++)
        {
            result[k] = new float[16];
            Array.Copy(data, k * 16, result[k], 0, 16);
        }

        return result;
    }

    /// <summary>
    /// The rest pose of a joint node relative to its parent joint: the node's own translation, rotation and scale, with the transforms of the nodes between it and its parent joint (or the scene root) folded
    /// in. A node with a matrix, or with such ancestors, is decomposed from the product.
    /// </summary>
    private static float[] RestPose(GltfDocument document, int node, int[] nodeParents, Dictionary<int, int> skinIndexOfNode)
    {
        var nodes = document.NodeList;
        var above = nodeParents[node];
        var fold = above >= 0 && !skinIndexOfNode.ContainsKey(above);
        var raw = nodes[node] as Dictionary<string, object?>;
        var hasMatrix = raw is not null && raw.TryGetValue("matrix", out var matrix) && matrix is not null;
        if (!fold && !hasMatrix)
        {
            var t = Js.Floats(nodes[node], "translation", new[] { 0f, 0f, 0f });
            var r = Js.Floats(nodes[node], "rotation", new[] { 0f, 0f, 0f, 1f });
            var s = Js.Floats(nodes[node], "scale", new[] { 1f, 1f, 1f });
            var length = Math.Sqrt(((double)r[0] * r[0]) + ((double)r[1] * r[1]) + ((double)r[2] * r[2]) + ((double)r[3] * r[3]));
            if (length < 1e-12)
            {
                throw new GltfException("The rotation of node " + node + " in '" + document.Path + "' is the zero quaternion.");
            }

            return new[] { t[0], t[1], t[2], (float)(r[0] / length), (float)(r[1] / length), (float)(r[2] / length), (float)(r[3] / length), s[0], s[1], s[2] };
        }

        var product = ModelImporter.Local(document, nodes[node], node);
        var parent = above;
        var steps = 0;
        while (parent >= 0 && !skinIndexOfNode.ContainsKey(parent))
        {
            if (steps++ > nodes.Count)
            {
                throw new GltfException("The nodes of '" + document.Path + "' contain themselves: a node is its own descendant.");
            }

            product = ModelImporter.Multiply(product, ModelImporter.Local(document, nodes[parent], parent));
            parent = nodeParents[parent];
        }

        return Decompose(document, node, product);
    }

    /// <summary>Translation, rotation and scale of a row-vector matrix: rows 0 to 2 are the scaled axes, row 3 the translation.</summary>
    private static float[] Decompose(GltfDocument document, int node, float[] m)
    {
        double[] scale = new double[3];
        for (var row = 0; row < 3; row++)
        {
            double sum = 0;
            for (var c = 0; c < 3; c++)
            {
                sum += (double)m[(row * 4) + c] * m[(row * 4) + c];
            }

            scale[row] = Math.Sqrt(sum);
            if (scale[row] < 1e-12)
            {
                throw new GltfException("The transform of the joint node " + node + " in '" + document.Path + "' has a zero scale, so its rest pose has no direction.");
            }
        }

        var determinant =
            ((double)m[0] * ((m[5] * m[10]) - (m[6] * m[9]))) -
            ((double)m[1] * ((m[4] * m[10]) - (m[6] * m[8]))) +
            ((double)m[2] * ((m[4] * m[9]) - (m[5] * m[8])));
        if (determinant < 0)
        {
            scale[0] = -scale[0];
        }

        var r = new double[9];
        for (var row = 0; row < 3; row++)
        {
            for (var c = 0; c < 3; c++)
            {
                r[(row * 3) + c] = m[(row * 4) + c] / scale[row];
            }
        }

        double x;
        double y;
        double z;
        double w;
        var trace = r[0] + r[4] + r[8];
        if (trace > 0)
        {
            var s = Math.Sqrt(trace + 1);
            w = s * 0.5;
            s = 0.5 / s;
            x = (r[5] - r[7]) * s;
            y = (r[6] - r[2]) * s;
            z = (r[1] - r[3]) * s;
        }
        else if (r[0] >= r[4] && r[0] >= r[8])
        {
            var s = Math.Sqrt(1 + r[0] - r[4] - r[8]);
            var inverse = 0.5 / s;
            x = 0.5 * s;
            y = (r[1] + r[3]) * inverse;
            z = (r[2] + r[6]) * inverse;
            w = (r[5] - r[7]) * inverse;
        }
        else if (r[4] > r[8])
        {
            var s = Math.Sqrt(1 + r[4] - r[0] - r[8]);
            var inverse = 0.5 / s;
            x = (r[3] + r[1]) * inverse;
            y = 0.5 * s;
            z = (r[7] + r[5]) * inverse;
            w = (r[6] - r[2]) * inverse;
        }
        else
        {
            var s = Math.Sqrt(1 + r[8] - r[0] - r[4]);
            var inverse = 0.5 / s;
            x = (r[6] + r[2]) * inverse;
            y = (r[7] + r[5]) * inverse;
            z = 0.5 * s;
            w = (r[1] - r[3]) * inverse;
        }

        var length = Math.Sqrt((x * x) + (y * y) + (z * z) + (w * w));
        return new[] { m[12], m[13], m[14], (float)(x / length), (float)(y / length), (float)(z / length), (float)(w / length), (float)scale[0], (float)scale[1], (float)scale[2] };
    }

    // ---- clips ----

    public static ClipPlan ReadClip(GltfDocument document, int animation, bool extractRootMotion = false)
    {
        var name = document.Animations[animation];
        var channels = Js.Arr(document.AnimationList[animation], "channels");
        var samplers = Js.Arr(document.AnimationList[animation], "samplers");
        var jointNames = JointNamesOfModel(document);
        var byNode = new SortedDictionary<int, ClipJoint>();
        foreach (var channel in channels)
        {
            var target = Js.Obj(channel, "target");
            var node = Js.Int(target, "node");
            var path = Js.Str(target, "path");
            if (node is null || path is null || !jointNames.TryGetValue(node.Value, out var joint))
            {
                continue;
            }

            if (path == "weights")
            {
                continue;
            }

            if (path != "translation" && path != "rotation" && path != "scale")
            {
                throw new GltfException("The animation '" + name + "' of '" + document.Path + "' animates '" + path + "'; the importer reads translation, rotation and scale.");
            }

            var samplerIndex = Js.Int(channel, "sampler") ?? throw new GltfException("A channel of the animation '" + name + "' of '" + document.Path + "' names no sampler.");
            if (samplerIndex >= samplers.Count)
            {
                throw new GltfException("A channel of the animation '" + name + "' of '" + document.Path + "' uses sampler " + samplerIndex + " and the animation has " + samplers.Count + ".");
            }

            if (!byNode.TryGetValue(node.Value, out var clipJoint))
            {
                clipJoint = new ClipJoint(NameHash(joint));
                byNode[node.Value] = clipJoint;
            }

            var track = ReadTrack(document, name, joint, path, samplers[samplerIndex]);
            ClipTrack? existing = path == "translation" ? clipJoint.Position : path == "rotation" ? clipJoint.Rotation : clipJoint.Scale;
            if (existing is not null)
            {
                throw new GltfException("The animation '" + name + "' of '" + document.Path + "' has two channels that animate the " + path + " of '" + joint + "'.");
            }

            switch (path)
            {
                case "translation":
                    clipJoint.Position = track;
                    break;
                case "rotation":
                    clipJoint.Rotation = track;
                    break;
                default:
                    clipJoint.Scale = track;
                    break;
            }
        }

        var nodeParents = ParentsOfNodes(document);
        var seen = new Dictionary<ulong, int>();
        var joints = new List<ClipJoint>();
        foreach (var pair in byNode)
        {
            var fold = FoldOf(document, pair.Key, nodeParents, jointNames.Keys);
            if (fold is not null)
            {
                ApplyFold(document, pair.Key, name, jointNames[pair.Key], pair.Value, fold);
            }

            if (seen.ContainsKey(pair.Value.Hash))
            {
                throw new GltfException("The animation '" + name + "' of '" + document.Path + "' moves two joints called '" + jointNames[pair.Key] + "'; clips find joints by name.");
            }

            seen[pair.Value.Hash] = pair.Key;
            joints.Add(pair.Value);
        }

        var plan = new ClipPlan(joints);
        if (extractRootMotion && document.Skins.Count > 0)
        {
            ExtractRootMotion(plan, NameHash(PlanSkeleton(document, 0).Names[0]));
        }

        return plan;
    }

    /// <summary>
    /// Takes the translation and rotation tracks of the root joint out of the pose: the clip keeps the whole tracks as its root motion and the joint gets a track that stays at the first key, so the pose holds the
    /// root where the clip starts (the duration of a clip is that of its longest track, root motion included, so it does not change). A scale track stays where it is.
    /// </summary>
    private static void ExtractRootMotion(ClipPlan plan, ulong root)
    {
        foreach (var joint in plan.Joints)
        {
            if (joint.Hash != root)
            {
                continue;
            }

            plan.RootPosition = joint.Position;
            plan.RootRotation = joint.Rotation;
            joint.Position = Held(joint.Position);
            joint.Rotation = Held(joint.Rotation);
        }
    }

    /// <summary>A track of one key: the first value of <paramref name="track"/> (the value of the first key, not its tangents, for a cubic spline), held for ever.</summary>
    private static ClipTrack? Held(ClipTrack? track)
    {
        if (track is null)
        {
            return null;
        }

        var first = new float[track.Components];
        Array.Copy(track.Values, track.Interpolation == 2 ? track.Components : 0, first, 0, track.Components);
        return new ClipTrack(1, track.Components, new[] { track.Times[0] }, first);
    }

    /// <summary>The name of every node that is a joint of some skin.</summary>
    private static Dictionary<int, string> JointNamesOfModel(GltfDocument document)
    {
        var result = new Dictionary<int, string>();
        foreach (var skin in document.SkinList)
        {
            foreach (var joint in Js.Arr(skin, "joints"))
            {
                if (joint is double number && number == Math.Floor(number) && number >= 0 && number < document.NodeList.Count)
                {
                    result[(int)number] = JointName(document, (int)number);
                }
            }
        }

        return result;
    }

    private static ClipTrack ReadTrack(GltfDocument document, string animation, string joint, string path, object? sampler)
    {
        var where = "the " + path + " of '" + joint + "' in the animation '" + animation + "'";
        var input = Js.Int(sampler, "input") ?? throw new GltfException("The sampler of " + where + " has no input.");
        var output = Js.Int(sampler, "output") ?? throw new GltfException("The sampler of " + where + " has no output.");
        byte interpolation;
        switch (Js.Str(sampler, "interpolation") ?? "LINEAR")
        {
            case "STEP":
                interpolation = 0;
                break;
            case "LINEAR":
                interpolation = 1;
                break;
            case "CUBICSPLINE":
                interpolation = 2;
                break;
            default:
                throw new GltfException("The sampler of " + where + " has the interpolation '" + Js.Str(sampler, "interpolation") + "'; it must be STEP, LINEAR or CUBICSPLINE.");
        }

        var components = path == "rotation" ? 4 : 3;
        var times = GltfDocument.ReadFloats(document.Accessor(input, 1, "key times of " + where), "key times of " + where, document.Path);
        var values = GltfDocument.ReadFloats(document.Accessor(output, components, "key values of " + where), "key values of " + where, document.Path);
        if (times.Length == 0)
        {
            throw new GltfException("The sampler of " + where + " has no keys of '" + document.Path + "'.");
        }

        var expected = times.Length * components * (interpolation == 2 ? 3 : 1);
        if (values.Length != expected)
        {
            throw new GltfException("The sampler of " + where + " in '" + document.Path + "' has " + times.Length + " key times and " + values.Length + " values; it needs " + expected + ".");
        }

        for (var i = 0; i < times.Length; i++)
        {
            if (float.IsNaN(times[i]) || float.IsInfinity(times[i]) || (i > 0 && times[i] <= times[i - 1]))
            {
                throw new GltfException("The key times of " + where + " in '" + document.Path + "' must increase, and key " + i + " does not.");
            }
        }

        foreach (var value in values)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                throw new GltfException("The key values of " + where + " in '" + document.Path + "' are not all finite numbers.");
            }
        }

        if (path == "rotation" && interpolation != 2)
        {
            for (var k = 0; k < times.Length; k++)
            {
                double sum = 0;
                for (var c = 0; c < 4; c++)
                {
                    sum += (double)values[(k * 4) + c] * values[(k * 4) + c];
                }

                var length = Math.Sqrt(sum);
                if (length < 1e-12)
                {
                    throw new GltfException("Key " + k + " of " + where + " in '" + document.Path + "' is the zero quaternion.");
                }

                for (var c = 0; c < 4; c++)
                {
                    values[(k * 4) + c] = (float)(values[(k * 4) + c] / length);
                }
            }
        }

        return new ClipTrack(interpolation, components, times, values);
    }

    /// <summary>The product of the transforms of the nodes between a joint node and the joint or scene root above it (the nodes <see cref="RestPose"/> folds into the rest), or null when there are none.</summary>
    private static float[]? FoldOf(GltfDocument document, int node, int[] nodeParents, IEnumerable<int> jointNodes)
    {
        var joints = new HashSet<int>(jointNodes);
        var above = nodeParents[node];
        if (above < 0 || joints.Contains(above))
        {
            return null;
        }

        var nodes = document.NodeList;
        float[]? product = null;
        var steps = 0;
        while (above >= 0 && !joints.Contains(above))
        {
            if (steps++ > nodes.Count)
            {
                throw new GltfException("The nodes of '" + document.Path + "' contain themselves: a node is its own descendant.");
            }

            var local = ModelImporter.Local(document, nodes[above], above);
            product = product is null ? local : ModelImporter.Multiply(product, local);
            above = nodeParents[above];
        }

        return product;
    }

    /// <summary>
    /// Re-expresses the tracks of a root joint under nodes that are not joints, so they replace the rest pose the baked skeleton gives that joint (which has those nodes folded in) the way the file means:
    /// the joint's own translation, rotation and scale followed by the nodes' transform. That stays a translation, a rotation and a scale only when the nodes scale evenly.
    /// </summary>
    private static void ApplyFold(GltfDocument document, int node, string animation, string joint, ClipJoint clip, float[] fold)
    {
        var parts = Decompose(document, node, fold);
        var scale = parts[7];
        if (parts[8] < 0 || parts[9] < 0 || scale < 0 || Math.Abs(parts[8] - scale) > 1e-4f * Math.Max(1f, scale) || Math.Abs(parts[9] - scale) > 1e-4f * Math.Max(1f, scale))
        {
            throw new GltfException("The animation '" + animation + "' of '" + document.Path + "' moves the joint '" + joint + "', which stands under nodes that scale unevenly or mirror it; fold them into the joint or scale them evenly.");
        }

        if (clip.Position is not null)
        {
            var track = clip.Position;
            var group = track.Interpolation == 2 ? 3 : 1;
            for (var key = 0; key < track.Times.Length; key++)
            {
                for (var g = 0; g < group; g++)
                {
                    var at = ((key * group) + g) * 3;
                    var isValue = group == 1 || g == 1;
                    var p = new[] { track.Values[at], track.Values[at + 1], track.Values[at + 2] };
                    for (var c = 0; c < 3; c++)
                    {
                        double sum = isValue ? fold[12 + c] : 0;
                        for (var r = 0; r < 3; r++)
                        {
                            sum += (double)p[r] * fold[(r * 4) + c];
                        }

                        track.Values[at + c] = (float)sum;
                    }
                }
            }
        }

        if (clip.Rotation is not null)
        {
            var track = clip.Rotation;
            double ax = parts[3];
            double ay = parts[4];
            double az = parts[5];
            double aw = parts[6];
            for (var i = 0; i < track.Times.Length * (track.Interpolation == 2 ? 3 : 1); i++)
            {
                var at = i * 4;
                double x = track.Values[at];
                double y = track.Values[at + 1];
                double z = track.Values[at + 2];
                double w = track.Values[at + 3];

                // The joint's rotation first, then the nodes': the Hamilton product with the nodes' rotation on the left.
                track.Values[at] = (float)((aw * x) + (ax * w) + ((ay * z) - (az * y)));
                track.Values[at + 1] = (float)((aw * y) + (ay * w) + ((az * x) - (ax * z)));
                track.Values[at + 2] = (float)((aw * z) + (az * w) + ((ax * y) - (ay * x)));
                track.Values[at + 3] = (float)((aw * w) - (ax * x) - (ay * y) - (az * z));
            }
        }

        if (clip.Scale is not null)
        {
            for (var i = 0; i < clip.Scale.Values.Length; i++)
            {
                clip.Scale.Values[i] *= scale;
            }
        }
    }

    // ---- skins ----

    public static SkinPlan ReadSkin(GltfDocument document, int mesh, SkeletonPlan skeleton)
    {
        var meshName = document.Meshes[mesh];
        var joints = new List<ushort>();
        var weights = new List<float>();
        var primitives = Js.Arr(document.MeshList[mesh], "primitives");
        foreach (var primitive in primitives)
        {
            document.CheckPrimitive(primitive, meshName);
            var attributes = Js.Obj(primitive, "attributes")!;
            var jointAccessor = Js.Int(attributes, "JOINTS_0");
            var weightAccessor = Js.Int(attributes, "WEIGHTS_0");
            if (jointAccessor is null || weightAccessor is null)
            {
                throw new GltfException("The mesh '" + meshName + "' of '" + document.Path + "' is placed by a node with a skin, and a primitive has no " + (jointAccessor is null ? "JOINTS_0" : "WEIGHTS_0") + ".");
            }

            if (Js.Int(attributes, "JOINTS_1") is not null || Js.Int(attributes, "WEIGHTS_1") is not null)
            {
                RefuseExtraInfluences(document, attributes, meshName);
            }

            var jointWhat = "JOINTS_0 of the mesh '" + meshName + "'";
            var weightWhat = "WEIGHTS_0 of the mesh '" + meshName + "'";
            var rawJoints = ReadJoints(document, document.Accessor(jointAccessor.Value, 4, jointWhat), jointWhat);
            var rawWeights = GltfDocument.ReadFloats(document.Accessor(weightAccessor.Value, 4, weightWhat), weightWhat, document.Path);
            var count = rawJoints.Length / 4;
            if (rawWeights.Length / 4 != count)
            {
                throw new GltfException("The mesh '" + meshName + "' of '" + document.Path + "' has " + count + " JOINTS_0 values and " + (rawWeights.Length / 4) + " WEIGHTS_0 values; they must match.");
            }

            var sources = GltfMeshBuilder.VertexSources(document, primitive, meshName);
            foreach (var source in sources)
            {
                if (source >= count)
                {
                    throw new GltfException("The mesh '" + meshName + "' of '" + document.Path + "' has " + count + " JOINTS_0 values for a vertex " + source + ".");
                }

                double sum = 0;
                for (var k = 0; k < 4; k++)
                {
                    var weight = rawWeights[(source * 4) + k];
                    if (float.IsNaN(weight) || float.IsInfinity(weight) || weight < 0)
                    {
                        throw new GltfException("Vertex " + source + " of the mesh '" + meshName + "' of '" + document.Path + "' has a joint weight that is negative or not a number.");
                    }

                    sum += weight;
                    var skinJoint = rawJoints[(source * 4) + k];
                    if (skinJoint >= skeleton.NewIndexOfSkinJoint.Length)
                    {
                        throw new GltfException("Vertex " + source + " of the mesh '" + meshName + "' of '" + document.Path + "' names joint " + skinJoint + " and the skin '" + skeleton.Name + "' has " + skeleton.NewIndexOfSkinJoint.Length + ".");
                    }
                }

                if (sum <= 0)
                {
                    throw new GltfException("Vertex " + source + " of the mesh '" + meshName + "' of '" + document.Path + "' has no weight on any joint; every vertex of a skinned mesh needs at least one joint to follow.");
                }

                for (var k = 0; k < 4; k++)
                {
                    joints.Add((ushort)skeleton.NewIndexOfSkinJoint[rawJoints[(source * 4) + k]]);
                    weights.Add((float)(rawWeights[(source * 4) + k] / sum));
                }
            }
        }

        return new SkinPlan(joints.Count / 4, joints.ToArray(), weights.ToArray());
    }

    private static void RefuseExtraInfluences(GltfDocument document, Dictionary<string, object?> attributes, string meshName)
    {
        var weightAccessor = Js.Int(attributes, "WEIGHTS_1");
        if (weightAccessor is null)
        {
            return;
        }

        var what = "WEIGHTS_1 of the mesh '" + meshName + "'";
        foreach (var weight in GltfDocument.ReadFloats(document.Accessor(weightAccessor.Value, 4, what), what, document.Path))
        {
            if (weight > 0)
            {
                throw new GltfException("The mesh '" + meshName + "' of '" + document.Path + "' has vertices pulled by more than four joints (WEIGHTS_1); the engine skins with four influences per vertex.");
            }
        }
    }

    private static ushort[] ReadJoints(GltfDocument document, GltfAccessor accessor, string what)
    {
        var result = new ushort[accessor.Count * 4];
        if (accessor.Data is null)
        {
            return result;
        }

        var size = accessor.ComponentType == 5121 ? 1 : accessor.ComponentType == 5123 ? 2 : 0;
        if (size == 0)
        {
            throw new GltfException("The " + what + " of '" + document.Path + "' is stored as component type " + accessor.ComponentType + "; joint indices are unsigned 8 or 16-bit integers.");
        }

        for (var i = 0; i < accessor.Count; i++)
        {
            for (var c = 0; c < 4; c++)
            {
                var at = accessor.Offset + (i * accessor.Stride) + (c * size);
                result[(i * 4) + c] = size == 1 ? accessor.Data[at] : BitConverter.ToUInt16(accessor.Data, at);
            }
        }

        return result;
    }

    // ---- writers (the layouts of SkeletonFormat, AnimationClipFormat and SkinFormat) ----

    public static byte[] WriteSkeleton(SkeletonPlan plan)
    {
        using (var stream = new MemoryStream())
        {
            using (var writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                writer.Write(Encoding.ASCII.GetBytes("DNGESKL1"));
                writer.Write(plan.Names.Length);
                for (var i = 0; i < plan.Names.Length; i++)
                {
                    writer.Write(plan.Names[i]);
                    writer.Write(plan.Parents[i]);
                    foreach (var value in plan.Rest[i])
                    {
                        writer.Write(value);
                    }

                    foreach (var value in plan.InverseBind[i])
                    {
                        writer.Write(value);
                    }
                }

                writer.Write(0);
                writer.Write(0);
            }

            return stream.ToArray();
        }
    }

    public static byte[] WriteClip(ClipPlan plan)
    {
        using (var stream = new MemoryStream())
        {
            using (var writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                writer.Write(Encoding.ASCII.GetBytes("DNGEACL1"));
                writer.Write((byte)1);
                writer.Write(plan.Joints.Count);
                foreach (var joint in plan.Joints)
                {
                    writer.Write(joint.Hash);
                    WriteTrack(writer, joint.Position);
                    WriteTrack(writer, joint.Rotation);
                    WriteTrack(writer, joint.Scale);
                }

                writer.Write(0);
                if (plan.RootPosition is not null || plan.RootRotation is not null)
                {
                    writer.Write((byte)1);
                    WriteTrack(writer, plan.RootPosition);
                    WriteTrack(writer, plan.RootRotation);
                }
            }

            return stream.ToArray();
        }
    }

    private static void WriteTrack(BinaryWriter writer, ClipTrack? track)
    {
        writer.Write(track is null ? (byte)0 : (byte)1);
        if (track is null)
        {
            return;
        }

        writer.Write(track.Interpolation);
        writer.Write(track.Components);
        writer.Write(track.Times.Length);
        foreach (var time in track.Times)
        {
            writer.Write(time);
        }

        foreach (var value in track.Values)
        {
            writer.Write(value);
        }
    }

    public static byte[] WriteSkin(SkinPlan plan)
    {
        using (var stream = new MemoryStream())
        {
            using (var writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                writer.Write(Encoding.ASCII.GetBytes("DNGESKN1"));
                writer.Write(plan.VertexCount);
                writer.Write(0);
                writer.Write((byte)1);
                foreach (var joint in plan.Joints)
                {
                    writer.Write(joint);
                }

                foreach (var weight in plan.Weights)
                {
                    writer.Write(weight);
                }
            }

            return stream.ToArray();
        }
    }
}
