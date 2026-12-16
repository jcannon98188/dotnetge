using System;
using System.Collections.Generic;
using System.Numerics;
using DotNetGE.Content.Build;
using DotNetGE.Content.Cases;
using DotNetGE.Graphics;
using DotNetGE.Graphics.Cases;
using DotNetGE.Renderer3D;
using DotNetGE.Rhi;
using DotNetGE.Testing.Cases;
using DotNetGE.Transforms;
using TextureUsage = DotNetGE.Rhi.TextureUsage;

namespace DotNetGE.Images.Cases;

/// <summary>
/// The 3D Renderer's picture (ADR 0010, ADR 0020, ADR 0023): a small glTF model written, imported and baked by the Content Build, loaded onto the Vulkan Device by the model loaders and drawn by
/// the <see cref="MeshRenderer"/> with the PBR and shadow shaders compiled by our own Shader Compiler, into a 160 by 120 sRGB target, with the sun's shadow or without it.
/// </summary>
/// <remarks>
/// <para>
/// The model holds a ground (an 8 by 8 metre square of grey, which casts no shadow), a box one metre on a side standing on it, a flat red plate, a flat green plate with a double-sided material,
/// and a pane of glass. The camera is 4 metres up and 8 metres back from the middle of the ground, looking at the box. The sun shines along (0.5, -1, 0.25), from above, to the left and behind, so the
/// box's shadow falls on the ground to the right of it, from x -0.5 to 0 at the middle of the box's depth, and toward the camera; the surfaces that face the camera, the plates, the glass and the
/// front of the box, face away from the sun and get the ambient light only. The sky above the ground is the camera's clear colour. Where a probe stands in the picture is worked out by projecting
/// a point of the scene with the same camera, not read from the picture.
/// </para>
/// <para>
/// Two scenes share it: <c>pbr</c> with a sun that casts no shadow and <c>pbr-shadow</c> with one that does.
/// </para>
/// </remarks>
internal sealed class PbrScene : Scene
{
    public const int TargetWidth = 160;
    public const int TargetHeight = 120;

    /// <summary>The sun's direction of travel.</summary>
    public static readonly Vector3 SunDirection = Vector3.Normalize(new Vector3(0.5f, -1, 0.25f));

    /// <summary>The ambient light's colour: 0.2 of every channel.</summary>
    public const float Ambient = 0.2f;

    /// <summary>The ground's base colour: 0.5 of every channel.</summary>
    public const float Ground = 0.5f;

    private const string ModelPath = "models/scene.gltf";

    private static readonly Vector3 s_eye = new(0, 4, 8);
    private static readonly Vector3 s_target = new(0, 0.5f, 0);

    public PbrScene(string name, bool shadows)
        : base(name, "(the PBR shader)", TargetWidth, TargetHeight, new Rgba(0, 0, 255, 255))
    {
        Shadows = shadows;
    }

    /// <summary>True when the sun casts shadows.</summary>
    public bool Shadows { get; }

    /// <summary>The camera the scene is looked at with.</summary>
    public static Camera Camera()
    {
        var camera = DotNetGE.Graphics.Camera.Perspective(MathF.PI / 3);
        camera.ClearColor = new Vector4(0, 0, 1, 1);
        return camera;
    }

    /// <summary>Where the camera stands: the inverse of the view.</summary>
    public static WorldTransform CameraTransform()
    {
        Matrix4x4.Invert(Matrix4x4.CreateLookAt(s_eye, s_target, Vector3.UnitY), out var world);
        return new WorldTransform { Matrix = world };
    }

    /// <summary>The texel a point of the world lands on, by the camera's own matrices.</summary>
    public static (int X, int Y) Project(Vector3 point)
    {
        var view = MeshCameraView.Create(Camera(), CameraTransform(), TargetWidth, TargetHeight);
        var clip = Vector4.Transform(new Vector4(point, 1), view.Clip);
        var x = ((clip.X / clip.W) + 1) / 2 * TargetWidth;
        var y = (1 - (clip.Y / clip.W)) / 2 * TargetHeight;
        return ((int)MathF.Floor(x), (int)MathF.Floor(y));
    }

    /// <inheritdoc />
    public override byte[] Render(ImageContext context)
    {
        var device = context.Device;
        var models = BakedModels.Load(device, null, ModelPath, Model(), new MemoryFiles(), TextureCompression.None);
        var pbr = new ShaderModuleDescriptor(ShaderFormat.SpirV, Shaders.SpirvOf("pbr", PbrShader.Wgsl), "pbr");
        var shadow = new ShaderModuleDescriptor(ShaderFormat.SpirV, Shaders.SpirvOf("pbr-shadow", ShadowShader.Wgsl), "pbr shadow");
        using var pool = new TransientTexturePool(device);
        using var renderer = new MeshRenderer(device, pbr, shadow, TextureFormat.Rgba8UnormSrgb, pool, 1024);
        var target = device.CreateTexture(new TextureDescriptor((uint)Width, (uint)Height, TextureFormat.Rgba8UnormSrgb, TextureUsage.RenderAttachment | TextureUsage.CopySrc, Label: "pbr scene"));

        MeshCandidate Place(ulong entity, string mesh, Matrix4x4 world, MeshInstanceFlags flags = MeshInstanceFlags.None) =>
            new(entity, world, models.GetMesh(mesh), null, 0, flags);

        // A one-metre quad's corner is at its origin: centre it on x and turn it about the y axis by a half turn to face it away from the camera.
        var centred = Matrix4x4.CreateTranslation(-0.5f, 0, 0);
        MeshCandidate[] meshes =
        [
            Place(1, "Ground", Matrix4x4.Identity, MeshInstanceFlags.NoCastShadows),
            Place(2, "Box", Matrix4x4.CreateTranslation(-1, 0, 0)),
            Place(3, "Red", centred * Matrix4x4.CreateTranslation(1, 0, 2)),
            Place(4, "Red", centred * Matrix4x4.CreateRotationY(MathF.PI) * Matrix4x4.CreateTranslation(2.7f, 0, 2)),
            Place(5, "Green", centred * Matrix4x4.CreateRotationY(MathF.PI) * Matrix4x4.CreateTranslation(-3, 0, 2)),
            Place(6, "Glass", centred * Matrix4x4.CreateTranslation(-1, 0, 3)),
        ];

        MeshLight[] lights =
        [
            new(MeshLightKind.Ambient, Vector3.Zero, Vector3.Zero, new Vector3(Ambient), 0, false),
            new(MeshLightKind.Directional, Vector3.Zero, SunDirection, Vector3.One, 0, Shadows),
        ];

        var encoder = device.CreateCommandEncoder("pbr scene");
        var stats = renderer.Record(encoder, new MeshRenderTarget(target, (uint)Width, (uint)Height), [new MeshCameraInput(Camera(), CameraTransform(), 1)], meshes, lights);
        encoder.Finish();
        device.Queue.Submit(encoder);
        Assert.True(stats.Passes == (Shadows ? 2 : 1), $"{Name}: the renderer made {stats.Passes} passes but should have made {(Shadows ? 2 : 1)}");
        return ReadBack(device, target);
    }

    /// <summary>The model: see the class remarks.</summary>
    private static byte[] Model()
    {
        var b = new GltfBuilder();

        // The ground: counter-clockwise seen from above.
        var groundPosition = b.Floats([-4, 0, 4, 4, 0, 4, 4, 0, -4, -4, 0, -4], "VEC3");
        var groundNormal = b.Floats([0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1, 0], "VEC3");
        var quadIndices = b.Indices16(GltfBuilder.QuadIndices);

        // The box: six faces of four vertices each, a face's corners in the order that is counter-clockwise seen from outside.
        var boxPositions = new List<float>();
        var boxNormals = new List<float>();
        var boxIndices = new List<ushort>();
        (Vector3 N, Vector3 U, Vector3 V)[] faces =
        [
            (Vector3.UnitX, -Vector3.UnitZ, Vector3.UnitY),
            (-Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY),
            (Vector3.UnitY, Vector3.UnitX, -Vector3.UnitZ),
            (-Vector3.UnitY, Vector3.UnitX, Vector3.UnitZ),
            (Vector3.UnitZ, Vector3.UnitX, Vector3.UnitY),
            (-Vector3.UnitZ, -Vector3.UnitX, Vector3.UnitY),
        ];
        foreach (var (n, u, v) in faces)
        {
            var first = (ushort)(boxPositions.Count / 3);
            foreach (var (su, sv) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) })
            {
                var corner = new Vector3(0, 0.5f, 0) + (n * 0.5f) + (u * (su * 0.5f)) + (v * (sv * 0.5f));
                boxPositions.AddRange([corner.X, corner.Y, corner.Z]);
                boxNormals.AddRange([n.X, n.Y, n.Z]);
            }

            boxIndices.AddRange([first, (ushort)(first + 1), (ushort)(first + 2), first, (ushort)(first + 2), (ushort)(first + 3)]);
        }

        var boxPosition = b.Floats([.. boxPositions], "VEC3");
        var boxNormal = b.Floats([.. boxNormals], "VEC3");
        var boxIndex = b.Indices16([.. boxIndices]);

        var quadPosition = b.Floats(GltfBuilder.QuadPositions, "VEC3");
        var quadNormal = b.Floats(GltfBuilder.QuadNormals, "VEC3");

        var ground = b.Material("Ground", "\"pbrMetallicRoughness\":{\"baseColorFactor\":[0.5,0.5,0.5,1],\"metallicFactor\":0,\"roughnessFactor\":1}");
        var stone = b.Material("Stone", "\"pbrMetallicRoughness\":{\"baseColorFactor\":[0.8,0.3,0.2,1],\"metallicFactor\":0,\"roughnessFactor\":0.8}");
        var red = b.Material("Red", "\"pbrMetallicRoughness\":{\"baseColorFactor\":[0.9,0.05,0.05,1],\"metallicFactor\":0,\"roughnessFactor\":1}");
        var green = b.Material("Green", "\"pbrMetallicRoughness\":{\"baseColorFactor\":[0.05,0.9,0.05,1],\"metallicFactor\":0,\"roughnessFactor\":1},\"doubleSided\":true");
        var glass = b.Material("Glass", "\"pbrMetallicRoughness\":{\"baseColorFactor\":[0.1,0.2,0.9,0.5],\"metallicFactor\":0,\"roughnessFactor\":1},\"alphaMode\":\"BLEND\"");

        b.Mesh("Ground", GltfBuilder.Primitive(groundPosition, groundNormal, indices: quadIndices, material: ground));
        b.Mesh("Box", GltfBuilder.Primitive(boxPosition, boxNormal, indices: boxIndex, material: stone));
        b.Mesh("Red", GltfBuilder.Primitive(quadPosition, quadNormal, indices: quadIndices, material: red));
        b.Mesh("Green", GltfBuilder.Primitive(quadPosition, quadNormal, indices: quadIndices, material: green));
        b.Mesh("Glass", GltfBuilder.Primitive(quadPosition, quadNormal, indices: quadIndices, material: glass));
        return b.ToGltf();
    }
}
