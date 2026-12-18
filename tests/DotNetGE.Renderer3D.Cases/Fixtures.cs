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
    /// A model of six meshes that are each the unit quad (x and y from 0 to 1, facing +Z): "Copper" and "Steel" are opaque with a material of their own name, "Glass" blends with its material,
    /// "Sheet" is opaque and double sided, "Leaf" is alpha masked, and "Pair" has two submeshes, the first copper and the second steel.
    /// </summary>
    public static BakedModels Scene() => Scene(null);

    /// <summary>The scene, and a skin for the quad (<see cref="Skin"/>) baked beside it and loaded as <see cref="BakedModels.Skin"/>.</summary>
    public static BakedModels SkinnedScene() => Scene(BakedModels.WithSkin(Skin()));

    /// <summary>
    /// A skin for the unit quad's four vertices with three joints and two morph targets: the vertices follow joints (0, 1), (1, 2), (2) and (0, 2, 1) with weights that sum to one, target 0 moves every vertex by
    /// (0.1, 0.2, 0.3) times its vertex number plus one and target 1 moves it by (0, 0, -1), and the normal deltas are the position deltas times ten.
    /// </summary>
    public static SkinAsset Skin()
    {
        ushort[] joints = [0, 1, 0, 0, 1, 2, 0, 0, 2, 0, 0, 0, 0, 2, 1, 0];
        float[] weights = [0.75f, 0.25f, 0, 0, 0.5f, 0.5f, 0, 0, 1, 0, 0, 0, 0.5f, 0.25f, 0.25f, 0];
        var positions = new float[2 * 4 * 3];
        for (var v = 0; v < 4; v++)
        {
            positions[(v * 3) + 0] = 0.1f * (v + 1);
            positions[(v * 3) + 1] = 0.2f * (v + 1);
            positions[(v * 3) + 2] = 0.3f * (v + 1);
            positions[(4 * 3) + (v * 3) + 2] = -1;
        }

        var normals = new float[positions.Length];
        for (var i = 0; i < normals.Length; i++)
        {
            normals[i] = positions[i] * 10;
        }

        return new SkinAsset(4, joints, weights, 2, positions, normals);
    }

    /// <summary>Three joint matrices that differ in every element a Case could confuse.</summary>
    public static Matrix4x4[] Palette() =>
    [
        Matrix4x4.CreateTranslation(1, 2, 3),
        Matrix4x4.CreateRotationY(0.5f) * Matrix4x4.CreateTranslation(4, 5, 6),
        Matrix4x4.CreateScale(2, 3, 4) * Matrix4x4.CreateTranslation(7, 8, 9),
    ];

    private static BakedModels Scene(Action<DotNetGE.Content.Build.BakeRequest>? configure)
    {
        var b = new GltfBuilder();
        var position = b.Floats(GltfBuilder.QuadPositions, "VEC3");
        var normal = b.Floats(GltfBuilder.QuadNormals, "VEC3");
        var indices = b.Indices16(GltfBuilder.QuadIndices);
        var copper = b.Material("Copper", "\"pbrMetallicRoughness\":{\"baseColorFactor\":[0.9,0.4,0.2,1]}");
        var steel = b.Material("Steel", "\"pbrMetallicRoughness\":{\"baseColorFactor\":[0.6,0.6,0.7,1],\"metallicFactor\":1,\"roughnessFactor\":0.3}");
        var glass = b.Material("Glass", "\"pbrMetallicRoughness\":{\"baseColorFactor\":[0.2,0.4,0.9,0.5]},\"alphaMode\":\"BLEND\"");
        var sheet = b.Material("Sheet", "\"pbrMetallicRoughness\":{\"baseColorFactor\":[0.8,0.8,0.8,1]},\"doubleSided\":true");
        var leaf = b.Material("Leaf", "\"pbrMetallicRoughness\":{\"baseColorFactor\":[0.2,0.7,0.2,1]},\"alphaMode\":\"MASK\",\"alphaCutoff\":0.4");
        string Quad(int material) => GltfBuilder.Primitive(position, normal, indices: indices, material: material);
        b.Mesh("Copper", Quad(copper));
        b.Mesh("Steel", Quad(steel));
        b.Mesh("Glass", Quad(glass));
        b.Mesh("Pair", Quad(copper), Quad(steel));
        b.Mesh("Sheet", Quad(sheet));
        b.Mesh("Leaf", Quad(leaf));
        return BakedModels.Load(Path, b.ToGltf(), new MemoryFiles(), null, configure);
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
