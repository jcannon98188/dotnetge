using System;
using System.Numerics;
using DotNetGE.Content.Cases;
using DotNetGE.Graphics;
using DotNetGE.Graphics.Cases;
using DotNetGE.Transforms;

namespace DotNetGE.Renderer3D.Cases;

/// <summary>The models and cameras the 3D Renderer Cases look at.</summary>
internal static class Fixtures
{
    private const string Path = "models/scene.gltf";

    /// <summary>
    /// A model of four meshes that are each the unit quad (x and y from 0 to 1, facing +Z): "Copper" and "Steel" are opaque with a material of their own name, "Glass" blends with its material,
    /// and "Pair" has two submeshes, the first copper and the second steel.
    /// </summary>
    public static BakedModels Scene()
    {
        var b = new GltfBuilder();
        var position = b.Floats(GltfBuilder.QuadPositions, "VEC3");
        var normal = b.Floats(GltfBuilder.QuadNormals, "VEC3");
        var indices = b.Indices16(GltfBuilder.QuadIndices);
        var copper = b.Material("Copper", "\"pbrMetallicRoughness\":{\"baseColorFactor\":[0.9,0.4,0.2,1]}");
        var steel = b.Material("Steel", "\"pbrMetallicRoughness\":{\"baseColorFactor\":[0.6,0.6,0.7,1],\"metallicFactor\":1,\"roughnessFactor\":0.3}");
        var glass = b.Material("Glass", "\"pbrMetallicRoughness\":{\"baseColorFactor\":[0.2,0.4,0.9,0.5]},\"alphaMode\":\"BLEND\"");
        string Quad(int material) => GltfBuilder.Primitive(position, normal, indices: indices, material: material);
        b.Mesh("Copper", Quad(copper));
        b.Mesh("Steel", Quad(steel));
        b.Mesh("Glass", Quad(glass));
        b.Mesh("Pair", Quad(copper), Quad(steel));
        return BakedModels.Load(Path, b.ToGltf(), new MemoryFiles());
    }

    public static WorldTransform Identity => new() { Matrix = Matrix4x4.Identity };

    public static WorldTransform At(float x, float y, float z) => new() { Matrix = Matrix4x4.CreateTranslation(x, y, z) };

    /// <summary>The mesh of the model placed with its lower-left corner at (<paramref name="x"/>, <paramref name="y"/>, <paramref name="z"/>).</summary>
    public static MeshCandidate Candidate(BakedModels models, string mesh, ulong entity, float x, float y, float z, byte layer = 0, MeshInstanceFlags flags = MeshInstanceFlags.None, MaterialAsset? material = null) =>
        new(entity, Matrix4x4.CreateTranslation(x, y, z), models.GetMesh(mesh), material, layer, flags);

    /// <summary>A perspective camera 60 degrees tall at the origin looking down -Z, over a target 200 by 100.</summary>
    public static Camera Looking() => Camera.Perspective(MathF.PI / 3);

    public static MeshCameraView View(Camera camera) => MeshCameraView.Create(camera, Identity, 200, 100);

    public static MeshCameraInput Input(Camera camera, ulong entity = 1) => new(camera, Identity, entity);

    public static MeshLight Sun(Vector3 direction, bool shadows = true, float intensity = 1) =>
        new(MeshLightKind.Directional, Vector3.Zero, Vector3.Normalize(direction), new Vector3(intensity), 0, shadows);
}
