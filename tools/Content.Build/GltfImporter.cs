using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using DotNetGE.Assets;
using DotNetGE.Graphics;

namespace DotNetGE.Content.Build;

/// <summary>
/// The importer of <c>mesh</c> Assets (ADR 0023): a mesh is a sub-asset of a glTF model (<c>ship.glb#meshes/Hull</c>), baked into interleaved vertices with generated tangents and one submesh per primitive.
/// <see cref="GltfSources.Expand"/> makes the sources; the importer reads the buffers a <c>.gltf</c> keeps in separate files through <see cref="ISourceFiles"/>.
/// </summary>
public sealed class MeshImporter : IAssetImporter
{
    private readonly ISourceFiles _files;

    /// <summary>Creates the importer over the content folder the model's buffers are read from.</summary>
    public MeshImporter(ISourceFiles files)
    {
        _files = files ?? throw new ArgumentNullException(nameof(files));
    }

    /// <inheritdoc />
    public string Kind => "mesh";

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
        return MeshFormat.Write(GltfMeshBuilder.Build(document, document.FindMesh(context.Fragment)));
    }
}

/// <summary>The importer of <c>material</c> Assets: a sub-asset of a glTF model (<c>ship.glb#materials/Hull</c>), baked into the engine's PBR material with the Asset Ids of its textures.</summary>
public sealed class MaterialImporter : IAssetImporter
{
    /// <inheritdoc />
    public string Kind => "material";

    /// <inheritdoc />
    public int Version => 2;

    /// <inheritdoc />
    public byte[] Import(ImportContext context)
    {
        if (context is null)
        {
            throw new ArgumentNullException(nameof(context));
        }

        var document = GltfSources.Open(context, null);
        var index = document.FindMaterial(context.Fragment);
        var material = document.MaterialList[index];
        var name = document.Materials[index];
        var pbr = Js.Obj(material, "pbrMetallicRoughness");

        var alpha = MaterialAlphaKind.Opaque;
        switch (Js.Str(material, "alphaMode") ?? "OPAQUE")
        {
            case "OPAQUE":
                break;
            case "MASK":
                alpha = MaterialAlphaKind.Mask;
                break;
            case "BLEND":
                alpha = MaterialAlphaKind.Blend;
                break;
            default:
                throw new GltfException("The material '" + name + "' of '" + document.Path + "' has the alphaMode '" + Js.Str(material, "alphaMode") + "'; it must be OPAQUE, MASK or BLEND.");
        }

        var textures = new ulong[MaterialSlots.Count];
        var usages = GltfSources.ImageUsages(document);
        var slots = new[]
        {
            Tuple.Create(MaterialSlots.BaseColor, (object?)pbr, "baseColorTexture"),
            Tuple.Create(MaterialSlots.MetallicRoughness, (object?)pbr, "metallicRoughnessTexture"),
            Tuple.Create(MaterialSlots.Normal, (object?)material, "normalTexture"),
            Tuple.Create(MaterialSlots.Emissive, (object?)material, "emissiveTexture"),
            Tuple.Create(MaterialSlots.Occlusion, (object?)material, "occlusionTexture"),
        };
        var wraps = new MaterialWrapKind[MaterialSlots.Count * 2];
        foreach (var slot in slots)
        {
            var texture = document.TextureOf(slot.Item2, slot.Item3, name);
            if (texture is not null)
            {
                var image = document.ImageOfTexture(texture.Value);
                textures[slot.Item1] = AssetIdentity.Hash(document.Path, GltfSources.TextureFragment(image, usages[image]));
                document.WrapOfTexture(texture.Value, name, out wraps[slot.Item1 * 2], out wraps[(slot.Item1 * 2) + 1]);
            }
        }

        var data = new MaterialData(
            alpha,
            Js.Bool(material, "doubleSided") ?? false,
            (float)(Js.Num(material, "alphaCutoff") ?? 0.5),
            Js.Floats(pbr, "baseColorFactor", new[] { 1f, 1f, 1f, 1f }),
            (float)(Js.Num(pbr, "metallicFactor") ?? 1),
            (float)(Js.Num(pbr, "roughnessFactor") ?? 1),
            Js.Floats(material, "emissiveFactor", new[] { 0f, 0f, 0f }),
            (float)(Js.Num(Js.Obj(material, "normalTexture"), "scale") ?? 1),
            textures,
            (float)(Js.Num(Js.Obj(material, "occlusionTexture"), "strength") ?? 1),
            wraps);
        return MaterialFormat.Write(data);
    }
}

/// <summary>
/// The importer of <c>model</c> Assets: the glTF file itself, baked into the meshes its scene places and where. A Set that names the model holds all its meshes, materials and textures; loading it
/// waits for the meshes.
/// </summary>
public sealed class ModelImporter : IAssetImporter
{
    /// <inheritdoc />
    public string Kind => "model";

    /// <inheritdoc />
    public int Version => 1;

    /// <inheritdoc />
    public byte[] Import(ImportContext context)
    {
        if (context is null)
        {
            throw new ArgumentNullException(nameof(context));
        }

        var document = GltfSources.Open(context, null);
        var instances = new List<ModelInstanceData>();
        var nodes = Js.Arr(document.Root, "nodes");
        if (nodes.Count == 0)
        {
            // A model with no scene graph is a bag of meshes: each is placed where it was modelled.
            for (var m = 0; m < document.Meshes.Count; m++)
            {
                instances.Add(new ModelInstanceData(AssetIdentity.Hash(document.Path, document.MeshFragment(m)), Identity()));
            }
        }
        else
        {
            foreach (var root in Roots(document, nodes))
            {
                Visit(document, nodes, root, Identity(), 0, instances);
            }
        }

        return ModelFormat.Write(new ModelData(instances));
    }

    private static List<int> Roots(GltfDocument document, List<object?> nodes)
    {
        var scenes = Js.Arr(document.Root, "scenes");
        var roots = new List<int>();
        if (scenes.Count > 0)
        {
            var scene = Js.Int(document.Root, "scene") ?? 0;
            if (scene >= scenes.Count)
            {
                throw new GltfException("The model '" + document.Path + "' names scene " + scene + " and has " + scenes.Count + ".");
            }

            foreach (var node in Js.Arr(scenes[scene], "nodes"))
            {
                roots.Add(NodeIndex(document, node, nodes.Count));
            }

            return roots;
        }

        var children = new HashSet<int>();
        foreach (var node in nodes)
        {
            foreach (var child in Js.Arr(node, "children"))
            {
                children.Add(NodeIndex(document, child, nodes.Count));
            }
        }

        for (var i = 0; i < nodes.Count; i++)
        {
            if (!children.Contains(i))
            {
                roots.Add(i);
            }
        }

        return roots;
    }

    private static int NodeIndex(GltfDocument document, object? value, int count)
    {
        if (!(value is double number) || number != Math.Floor(number) || number < 0 || number >= count)
        {
            throw new GltfException("The model '" + document.Path + "' refers to a node that does not exist (" + value + "); it has " + count + ".");
        }

        return (int)number;
    }

    private static void Visit(GltfDocument document, List<object?> nodes, int index, float[] parent, int depth, List<ModelInstanceData> instances)
    {
        if (depth > nodes.Count)
        {
            throw new GltfException("The nodes of '" + document.Path + "' contain themselves: a node is its own descendant.");
        }

        var node = nodes[index];
        var world = Multiply(Local(document, node, index), parent);
        var mesh = Js.Int(node, "mesh");
        if (mesh is not null)
        {
            if (mesh.Value >= document.Meshes.Count)
            {
                throw new GltfException("The node " + index + " of '" + document.Path + "' places mesh " + mesh.Value + " and the model has " + document.Meshes.Count + ".");
            }

            instances.Add(new ModelInstanceData(AssetIdentity.Hash(document.Path, document.MeshFragment(mesh.Value)), world));
        }

        foreach (var child in Js.Arr(node, "children"))
        {
            Visit(document, nodes, NodeIndex(document, child, nodes.Count), world, depth + 1, instances);
        }
    }

    private static float[] Identity() => new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };

    /// <summary>A node's own transform in the engine's row-vector order. glTF stores a matrix column-major for column vectors, which is the same 16 floats read as rows for row vectors.</summary>
    internal static float[] Local(GltfDocument document, object? node, int index)
    {
        if (node is Dictionary<string, object?> fields && fields.TryGetValue("matrix", out var raw) && raw is not null)
        {
            if (!(raw is List<object?> list) || list.Count != 16)
            {
                throw new GltfException("The matrix of node " + index + " in '" + document.Path + "' must be 16 numbers.");
            }

            var result = new float[16];
            for (var i = 0; i < 16; i++)
            {
                result[i] = list[i] is double number ? (float)number : throw new GltfException("The matrix of node " + index + " in '" + document.Path + "' must be numbers.");
            }

            return result;
        }

        var t = Js.Floats(node, "translation", new[] { 0f, 0f, 0f });
        var r = Js.Floats(node, "rotation", new[] { 0f, 0f, 0f, 1f });
        var s = Js.Floats(node, "scale", new[] { 1f, 1f, 1f });
        double x = r[0];
        double y = r[1];
        double z = r[2];
        double w = r[3];
        var length = Math.Sqrt((x * x) + (y * y) + (z * z) + (w * w));
        if (length < 1e-12)
        {
            throw new GltfException("The rotation of node " + index + " in '" + document.Path + "' is the zero quaternion.");
        }

        x /= length;
        y /= length;
        z /= length;
        w /= length;
        var rotation = new[]
        {
            1 - (2 * ((y * y) + (z * z))), 2 * ((x * y) + (z * w)), 2 * ((x * z) - (y * w)),
            2 * ((x * y) - (z * w)), 1 - (2 * ((x * x) + (z * z))), 2 * ((y * z) + (x * w)),
            2 * ((x * z) + (y * w)), 2 * ((y * z) - (x * w)), 1 - (2 * ((x * x) + (y * y))),
        };
        var local = new float[16];
        for (var row = 0; row < 3; row++)
        {
            for (var column = 0; column < 3; column++)
            {
                local[(row * 4) + column] = (float)(rotation[(row * 3) + column] * s[row]);
            }
        }

        local[12] = t[0];
        local[13] = t[1];
        local[14] = t[2];
        local[15] = 1;
        return local;
    }

    /// <summary>Row-vector product: <paramref name="a"/> applied first, then <paramref name="b"/>.</summary>
    internal static float[] Multiply(float[] a, float[] b)
    {
        var result = new float[16];
        for (var row = 0; row < 4; row++)
        {
            for (var column = 0; column < 4; column++)
            {
                double sum = 0;
                for (var k = 0; k < 4; k++)
                {
                    sum += (double)a[(row * 4) + k] * b[(k * 4) + column];
                }

                result[(row * 4) + column] = (float)sum;
            }
        }

        return result;
    }
}

/// <summary>What the importer does with the motion of a skeleton's root joint.</summary>
public enum RootMotionMode
{
    /// <summary>The root joint's tracks stay in the clip, so the root joint moves the model's skin and the Entity stays where it is.</summary>
    Keep,

    /// <summary>The root joint's translation and rotation tracks are taken out of the pose and baked as the clip's root motion, which the Animator exposes each Frame for the game to apply to the Entity (see <c>AnimationClip.RootDelta</c>); the pose holds the root joint where the clip starts.</summary>
    Extract,
}

/// <summary>Choices a model's import can be given through <see cref="GltfSources.Expand(string, byte[], ISourceFiles, GltfImportSettings)"/>.</summary>
public sealed class GltfImportSettings
{
    /// <summary>What happens to the motion of the first joint of the model's first skin in each clip. The default keeps it in the pose.</summary>
    public RootMotionMode RootMotion { get; set; }
}

/// <summary>Turns a glTF or glb file into the Assets it bakes to: the model, its meshes, its materials, the textures the materials use, and the skeletons, skins and animation clips it holds.</summary>
public static class GltfSources
{
    /// <summary>
    /// The sources of a model: a <c>model</c> Asset at <paramref name="modelPath"/> that refers to everything below, a <c>mesh</c> (<c>path#meshes/Name</c>) for each mesh depending on its materials, a
    /// <c>material</c> (<c>path#materials/Name</c>) for each material depending on its textures, and a <c>texture</c> (<c>path#images/N-usage</c>) for each image a material uses, baked as a colour,
    /// normal or linear-data texture by what the material uses it for, a <c>skeleton</c> (<c>path#skeletons/Name</c>) for each skin, a <c>clip</c> (<c>path#clips/Name</c>) for each animation, and a <c>skin</c> (<c>path#skins/MeshName</c>) for each mesh a node places with a skin (ADR 0036). A mesh or material with no name, a name another has or a name that is not a valid path segment is named by its index.
    /// Add them all to <see cref="BakeRequest.Sources"/> with a <see cref="ModelImporter"/>, a <see cref="MeshImporter"/>, a <see cref="MaterialImporter"/> and a
    /// <see cref="TextureImporter"/> given <see cref="TextureSettings"/>. The sources end with a digest of the files the model's buffers live in, so changing one changes the build.
    /// </summary>
    /// <exception cref="GltfException">The model is malformed, needs something the importer does not support, or refers to a file that is missing.</exception>
    public static IReadOnlyList<ContentSource> Expand(string modelPath, byte[] modelBytes, ISourceFiles files) => Expand(modelPath, modelBytes, files, new GltfImportSettings());

    /// <summary>The sources of a model (see <see cref="Expand(string, byte[], ISourceFiles)"/>) imported with <paramref name="settings"/>. Settings that are not the defaults are part of the clips' sources, so changing one rebuilds them.</summary>
    /// <exception cref="GltfException">The model is malformed, needs something the importer does not support, or refers to a file that is missing.</exception>
    public static IReadOnlyList<ContentSource> Expand(string modelPath, byte[] modelBytes, ISourceFiles files, GltfImportSettings settings)
    {
        if (settings is null)
        {
            throw new ArgumentNullException(nameof(settings));
        }

        if (modelPath is null)
        {
            throw new ArgumentNullException(nameof(modelPath));
        }

        if (modelBytes is null)
        {
            throw new ArgumentNullException(nameof(modelBytes));
        }

        if (files is null)
        {
            throw new ArgumentNullException(nameof(files));
        }

        var path = AssetIdentity.Normalize(modelPath);
        var document = GltfDocument.Parse(path, modelBytes, files);
        var wrapped = Wrap(modelBytes, document.ExternalDigest());

        // Clips are the only sources the settings change, and a default setting adds nothing, so a model imported with the defaults bakes the bytes it always did.
        var clipSource = settings.RootMotion == RootMotionMode.Keep ? wrapped : Wrap(modelBytes, document.ExternalDigest() + "\nrootMotion=extract");
        var usages = ImageUsages(document);

        var meshRefs = new List<string>();
        var meshes = new List<ContentSource>();
        for (var m = 0; m < document.Meshes.Count; m++)
        {
            var materials = new List<string>();
            foreach (var primitive in Js.Arr(document.MeshList[m], "primitives"))
            {
                document.CheckPrimitive(primitive, document.Meshes[m]);
                var material = Js.Int(primitive, "material");
                if (material is not null)
                {
                    if (material.Value >= document.Materials.Count)
                    {
                        throw new GltfException("The mesh '" + document.Meshes[m] + "' of '" + path + "' uses material " + material.Value + " and the model has " + document.Materials.Count + ".");
                    }

                    materials.Add(Reference(path, document.MaterialFragment(material.Value)));
                }
            }

            var fragment = document.MeshFragment(m);
            meshRefs.Add(Reference(path, fragment));
            meshes.Add(new ContentSource(path, wrapped, "mesh", dataDependencies: materials, fragment: fragment));
        }

        var references = new List<string>();
        var materialSources = new List<ContentSource>();
        for (var m = 0; m < document.Materials.Count; m++)
        {
            var fragment = document.MaterialFragment(m);
            var textures = new List<string>();
            var material = document.MaterialList[m];
            var pbr = Js.Obj(material, "pbrMetallicRoughness");
            foreach (var texture in new[]
            {
                document.TextureOf(pbr, "baseColorTexture", document.Materials[m]),
                document.TextureOf(pbr, "metallicRoughnessTexture", document.Materials[m]),
                document.TextureOf(material, "normalTexture", document.Materials[m]),
                document.TextureOf(material, "emissiveTexture", document.Materials[m]),
                document.TextureOf(material, "occlusionTexture", document.Materials[m]),
            })
            {
                if (texture is not null)
                {
                    // An image read for two slots (roughness and occlusion of one ORM picture) is one dependency.
                    var reference = Reference(path, TextureFragment(document.ImageOfTexture(texture.Value), usages[document.ImageOfTexture(texture.Value)]));
                    if (!textures.Contains(reference))
                    {
                        textures.Add(reference);
                    }
                }
            }

            references.Add(Reference(path, fragment));
            materialSources.Add(new ContentSource(path, wrapped, "material", dataDependencies: textures, fragment: fragment));
        }

        var textureSources = new List<ContentSource>();
        var used = new List<int>(usages.Keys);
        used.Sort();
        foreach (var image in used)
        {
            var fragment = TextureFragment(image, usages[image]);
            references.Add(Reference(path, fragment));
            textureSources.Add(new ContentSource(path, document.ImageBytes(image), "texture", fragment: fragment));
        }

        // Skins, skeletons and clips: a skin for each mesh a node places with a skin, a skeleton for each glTF skin and a clip for each animation.
        var rigSources = new List<ContentSource>();
        for (var m = 0; m < document.Meshes.Count; m++)
        {
            if (GltfRigReader.SkinOfMesh(document, m) is not null)
            {
                var fragment = GltfRigReader.SkinFragment(document, m);
                references.Add(Reference(path, fragment));
                rigSources.Add(new ContentSource(path, wrapped, "skin", fragment: fragment));
            }
        }

        for (var s = 0; s < document.Skins.Count; s++)
        {
            var fragment = GltfRigReader.SkeletonFragment(document, s);
            references.Add(Reference(path, fragment));
            rigSources.Add(new ContentSource(path, wrapped, "skeleton", fragment: fragment));
        }

        for (var a = 0; a < document.Animations.Count; a++)
        {
            var fragment = GltfRigReader.ClipFragment(document, a);
            references.Add(Reference(path, fragment));
            rigSources.Add(new ContentSource(path, clipSource, "animation-clip", fragment: fragment));
        }

        var result = new List<ContentSource> { new ContentSource(path, wrapped, "model", dataDependencies: meshRefs, referenceDependencies: references) };
        result.AddRange(meshes);
        result.AddRange(materialSources);
        result.AddRange(textureSources);
        result.AddRange(rigSources);
        return result;
    }

    /// <summary>
    /// The import settings of a texture the model's sources name: colour textures are sRGB, normal maps are two-channel linear data and the rest (metalness and roughness) are linear colour data.
    /// A texture of another path gets the defaults of a colour texture.
    /// </summary>
    public static TextureImportSettings TextureSettings(ImportContext context)
    {
        if (context is null)
        {
            throw new ArgumentNullException(nameof(context));
        }

        var fragment = context.Fragment;
        if (fragment is not null && fragment.StartsWith("images/", StringComparison.Ordinal))
        {
            if (fragment.EndsWith("-normal", StringComparison.Ordinal))
            {
                return new TextureImportSettings { Usage = TextureUsage.Normal, Srgb = false };
            }

            if (fragment.EndsWith("-linear", StringComparison.Ordinal))
            {
                return new TextureImportSettings { Usage = TextureUsage.Color, Srgb = false };
            }

            if (fragment.EndsWith("-color", StringComparison.Ordinal))
            {
                return new TextureImportSettings { Usage = TextureUsage.Color, Srgb = true };
            }
        }

        return new TextureImportSettings();
    }

    internal static string TextureFragment(int image, string usage) => "images/" + image.ToString(CultureInfo.InvariantCulture) + "-" + usage;

    private static string Reference(string path, string fragment) => path + AssetIdentity.FragmentSeparator + fragment;

    /// <summary>What each image a material uses is used for: <c>color</c> (base colour and emissive), <c>normal</c> or <c>linear</c> (metalness and roughness). An image used for two purposes cannot be baked once.</summary>
    internal static Dictionary<int, string> ImageUsages(GltfDocument document)
    {
        var usages = new Dictionary<int, string>();
        var materials = document.MaterialList;
        for (var m = 0; m < materials.Count; m++)
        {
            var name = document.Materials[m];
            var pbr = Js.Obj(materials[m], "pbrMetallicRoughness");
            Note(document, usages, document.TextureOf(pbr, "baseColorTexture", name), "color", name);
            Note(document, usages, document.TextureOf(pbr, "metallicRoughnessTexture", name), "linear", name);
            Note(document, usages, document.TextureOf(materials[m], "normalTexture", name), "normal", name);
            Note(document, usages, document.TextureOf(materials[m], "emissiveTexture", name), "color", name);
            Note(document, usages, document.TextureOf(materials[m], "occlusionTexture", name), "linear", name);
        }

        return usages;
    }

    private static void Note(GltfDocument document, Dictionary<int, string> usages, int? texture, string usage, string material)
    {
        if (texture is null)
        {
            return;
        }

        var image = document.ImageOfTexture(texture.Value);
        if (usages.TryGetValue(image, out var existing) && existing != usage)
        {
            throw new GltfException("The image " + image + " of '" + document.Path + "' is used as " + existing + " data and, by the material '" + material + "', as " + usage + " data; a texture bakes one way, so give each use its own image.");
        }

        usages[image] = usage;
    }

    /// <summary>The model, its external-file digest and nothing else, framed so an importer can split them: a u32 length, the model bytes, then the digest as ASCII.</summary>
    private static byte[] Wrap(byte[] model, string digest)
    {
        var tail = Encoding.ASCII.GetBytes(digest);
        var result = new byte[4 + model.Length + tail.Length];
        Array.Copy(BitConverter.GetBytes((uint)model.Length), 0, result, 0, 4);
        Array.Copy(model, 0, result, 4, model.Length);
        Array.Copy(tail, 0, result, 4 + model.Length, tail.Length);
        return result;
    }

    /// <summary>The import settings framed into a source by <see cref="Expand(string, byte[], ISourceFiles, GltfImportSettings)"/>: the lines after the digest.</summary>
    internal static GltfImportSettings SettingsOf(ImportContext context)
    {
        var source = context.Source;
        var length = source.Length >= 4 ? BitConverter.ToUInt32(source, 0) : 0;
        var settings = new GltfImportSettings();
        if (source.Length < 4 || length > source.Length - 4)
        {
            return settings;
        }

        var tail = Encoding.ASCII.GetString(source, 4 + (int)length, source.Length - 4 - (int)length);
        foreach (var line in tail.Split('\n').Skip(1))
        {
            if (line == "rootMotion=extract")
            {
                settings.RootMotion = RootMotionMode.Extract;
            }
        }

        return settings;
    }

    internal static GltfDocument Open(ImportContext context, ISourceFiles? files)
    {
        var source = context.Source;
        if (source.Length < 4)
        {
            throw new GltfException("The source of '" + context.Path + "' is not a glTF model made by GltfSources.Expand.");
        }

        var length = BitConverter.ToUInt32(source, 0);
        if (length > source.Length - 4)
        {
            throw new GltfException("The source of '" + context.Path + "' is not a glTF model made by GltfSources.Expand.");
        }

        var model = new byte[length];
        Array.Copy(source, 4, model, 0, model.Length);
        return GltfDocument.Parse(context.Path, model, files);
    }
}
