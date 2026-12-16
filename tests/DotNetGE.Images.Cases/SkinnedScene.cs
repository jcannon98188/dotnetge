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
/// The 3D Renderer's skinned and morphed pictures (ADR 0028, ADR 0010, ADR 0020): a ribbon of two quads (six vertices in three rows of two) whose rows hang on two joints, drawn by the <see cref="MeshRenderer"/> with the skinned
/// variants of the PBR and shadow shaders compiled by our own Shader Compiler, into a 160 by 120 sRGB target. Where a deformed vertex ends up is worked out on the CPU by <see cref="Deformed"/>, from the bind positions, the morph deltas
/// and the palette, with System.Numerics' own matrix arithmetic; the Cases probe the texels that worked-out shape covers and the ones the bind pose would have covered.
/// </summary>
/// <remarks>
/// <para>
/// The skin has two joints: the bottom row hangs on joint 0 alone, the middle row on both by a half each and the top row on joint 1 alone, and the skeleton bends at the height of the middle row, joint 1 turned a quarter turn
/// clockwise about it (the palette's second matrix is the inverse bind matrix, the turn and the bind matrix). It has two morph targets: <i>rise</i> lifts the top row by half a metre and <i>slide</i> moves every vertex by two metres
/// along x. A morph target acts before the skin, as in glTF, so the lifted top row is bent too.
/// </para>
/// <para>
/// Two scenes share the ribbon: <c>skinned</c> looks at it from the front with only ambient light, two ribbons side by side: the left one bent and lifted by its palette and weight, the right one with no palette and half of the slide
/// target, so it is moved by its morph alone. <c>skinned-shadow</c> lays one bent ribbon flat, a metre above the ground, in the sun that casts shadows, so the shadow pass has to deform it too.
/// </para>
/// </remarks>
internal sealed class SkinnedScene : Scene
{
    public const int TargetWidth = 160;
    public const int TargetHeight = 120;

    /// <summary>The angle the second joint is turned by: a quarter turn clockwise seen from the front.</summary>
    public const float Bend = -MathF.PI / 2;

    /// <summary>The ribbon's vertices are numbered row by row, bottom to top, left to right: <c>row * 2 + column</c>.</summary>
    public const int Vertices = 6;

    /// <summary>The quads' triangles, counter-clockwise seen from the front.</summary>
    public static readonly (int A, int B, int C)[] Triangles = [(0, 1, 3), (0, 3, 2), (2, 3, 5), (2, 5, 4)];

    private const string ModelPath = "models/ribbon.gltf";

    private static readonly Vector3 s_frontEye = new(0, 1, 5);
    private static readonly Vector3 s_frontTarget = new(0, 1, 0);
    private static readonly Vector3 s_shadowEye = new(0, 4, 8);
    private static readonly Vector3 s_shadowTarget = new(0, 0.5f, 0);

    /// <summary>The ribbon's stone colour in linear light.</summary>
    public static readonly Vector3 StoneColor = new(0.8f, 0.3f, 0.2f);

    /// <summary>The second ribbon's green in linear light.</summary>
    public static readonly Vector3 GreenColor = new(0.05f, 0.9f, 0.05f);

    public SkinnedScene(string name, bool shadows)
        : base(name, "(the skinned PBR shader)", TargetWidth, TargetHeight, new Rgba(0, 0, 255, 255))
    {
        Shadows = shadows;
    }

    /// <summary>True for the scene with the flat ribbon in the sun's shadow.</summary>
    public bool Shadows { get; }

    /// <summary>The model matrix of the bent ribbon: to the left of the middle of the picture, or flat above the ground.</summary>
    public Matrix4x4 BentModel => Shadows
        ? Matrix4x4.CreateRotationX(-MathF.PI / 2) * Matrix4x4.CreateTranslation(-0.5f, 1, 0)
        : Matrix4x4.CreateTranslation(-1.5f, 0, 0);

    /// <summary>The model matrix of the ribbon that only morphs (the front scene's).</summary>
    public static Matrix4x4 MorphedModel => Matrix4x4.CreateTranslation(1.5f, 0, 0);

    /// <summary>The weights the bent ribbon is drawn with: the top row lifted by its whole delta.</summary>
    public static MorphWeights BentWeights => new() { W0 = 1 };

    /// <summary>The weights of the shadow scene's ribbon: none, so it is bent and no more.</summary>
    public MorphWeights BentWeightsOfScene => Shadows ? default : BentWeights;

    /// <summary>The weights the morph-only ribbon is drawn with: half of the slide target.</summary>
    public static MorphWeights SlideWeights => new() { W1 = 0.5f };

    /// <summary>The bind position of a vertex of the ribbon.</summary>
    public static Vector3 Bind(int vertex) => new(vertex % 2 == 0 ? -0.5f : 0.5f, vertex / 2, 0);

    /// <summary>The joints a vertex hangs on and the weights of them.</summary>
    public static (ushort[] Joints, float[] Weights) Influences(int vertex) => (vertex / 2) switch
    {
        0 => ([0, 0, 0, 0], [1, 0, 0, 0]),
        1 => ([0, 1, 0, 0], [0.5f, 0.5f, 0, 0]),
        _ => ([1, 0, 0, 0], [1, 0, 0, 0]),
    };

    /// <summary>The position delta of a morph target at a vertex: <i>rise</i> (0) lifts the top row, <i>slide</i> (1) moves everything along x.</summary>
    public static Vector3 Delta(int target, int vertex) => target == 0 ? (vertex >= 4 ? new Vector3(0, 0.5f, 0) : Vector3.Zero) : new Vector3(2, 0, 0);

    /// <summary>The skin matrices of the pose: joint 0 stays and joint 1 turns by <see cref="Bend"/> about the height of the bind pose's second joint (1).</summary>
    public static Matrix4x4[] Palette() =>
    [
        Matrix4x4.Identity,
        Matrix4x4.CreateTranslation(0, -1, 0) * Matrix4x4.CreateRotationZ(Bend) * Matrix4x4.CreateTranslation(0, 1, 0),
    ];

    /// <summary>
    /// Where a vertex ends up in the ribbon's own space: its bind position moved by each morph target's delta times its weight, and then blended by its weights over the joints' matrices (the palette is <c>null</c> for a mesh that
    /// is not skinned this frame).
    /// </summary>
    public static Vector3 Deformed(int vertex, MorphWeights morph, Matrix4x4[]? palette)
    {
        var position = Bind(vertex);
        for (var t = 0; t < 2; t++)
        {
            position += morph[t] * Delta(t, vertex);
        }

        if (palette is null)
        {
            return position;
        }

        var (joints, weights) = Influences(vertex);
        var skinned = Vector3.Zero;
        for (var i = 0; i < 4; i++)
        {
            if (weights[i] > 0)
            {
                skinned += weights[i] * Vector3.Transform(position, palette[joints[i]]);
            }
        }

        return skinned;
    }

    /// <summary>The centre of a triangle of the ribbon, deformed, in the world.</summary>
    public static Vector3 Centre(int triangle, Matrix4x4 model, MorphWeights morph, Matrix4x4[]? palette)
    {
        var (a, b, c) = Triangles[triangle];
        var local = (Deformed(a, morph, palette) + Deformed(b, morph, palette) + Deformed(c, morph, palette)) / 3;
        return Vector3.Transform(local, model);
    }

    /// <summary>The camera the scene is looked at with.</summary>
    public Camera Camera()
    {
        var camera = DotNetGE.Graphics.Camera.Perspective(MathF.PI / 3);
        camera.ClearColor = new Vector4(0, 0, 1, 1);
        return camera;
    }

    /// <summary>Where the camera stands: the inverse of the view.</summary>
    public WorldTransform CameraTransform()
    {
        Matrix4x4.Invert(Matrix4x4.CreateLookAt(Shadows ? s_shadowEye : s_frontEye, Shadows ? s_shadowTarget : s_frontTarget, Vector3.UnitY), out var world);
        return new WorldTransform { Matrix = world };
    }

    /// <summary>The texel a point of the world lands on, by the camera's own matrices.</summary>
    public (int X, int Y) Project(Vector3 point)
    {
        var view = MeshCameraView.Create(Camera(), CameraTransform(), TargetWidth, TargetHeight);
        var clip = Vector4.Transform(new Vector4(point, 1), view.Clip);
        var x = ((clip.X / clip.W) + 1) / 2 * TargetWidth;
        var y = (1 - (clip.Y / clip.W)) / 2 * TargetHeight;
        return ((int)MathF.Floor(x), (int)MathF.Floor(y));
    }

    /// <summary>The colour a surface of linear colour <paramref name="linear"/> lit by ambient light alone of strength 1 is stored as on the sRGB target.</summary>
    public static Rgba Stored(Vector3 linear) => new(Encode(linear.X), Encode(linear.Y), Encode(linear.Z), 255);

    private static byte Encode(float linear)
    {
        var srgb = linear <= 0.0031308f ? 12.92f * linear : (1.055f * MathF.Pow(linear, 1 / 2.4f)) - 0.055f;
        return (byte)MathF.Round(srgb * 255);
    }

    /// <summary>The skin the ribbons share: the influences of <see cref="Influences"/> and the two morph targets of <see cref="Delta"/>.</summary>
    public static SkinAsset Skin()
    {
        var joints = new ushort[Vertices * 4];
        var weights = new float[Vertices * 4];
        var deltas = new float[2 * Vertices * 3];
        for (var v = 0; v < Vertices; v++)
        {
            var (j, w) = Influences(v);
            j.CopyTo(joints, v * 4);
            w.CopyTo(weights, v * 4);
            for (var t = 0; t < 2; t++)
            {
                var d = Delta(t, v);
                deltas[(((t * Vertices) + v) * 3) + 0] = d.X;
                deltas[(((t * Vertices) + v) * 3) + 1] = d.Y;
                deltas[(((t * Vertices) + v) * 3) + 2] = d.Z;
            }
        }

        return new SkinAsset(Vertices, joints, weights, 2, deltas);
    }

    /// <inheritdoc />
    public override byte[] Render(ImageContext context)
    {
        var device = context.Device;
        var models = BakedModels.Load(device, null, ModelPath, Model(), new MemoryFiles(), TextureCompression.None, BakedModels.WithSkin(Skin()));
        var skin = models.Assets.TryGet(BakedModels.Skin, out var loaded) && loaded is not null ? loaded : throw new CaseAssertionException($"{Name}: the skin did not load");
        var pbr = new ShaderModuleDescriptor(ShaderFormat.SpirV, Shaders.SpirvOf("pbr", PbrShader.Wgsl), "pbr");
        var shadow = new ShaderModuleDescriptor(ShaderFormat.SpirV, Shaders.SpirvOf("pbr-shadow", ShadowShader.Wgsl), "pbr shadow");
        var skinnedPbr = new ShaderModuleDescriptor(ShaderFormat.SpirV, Shaders.SpirvOf("pbr-skinned", PbrShader.SkinnedWgsl), "pbr skinned");
        var skinnedShadow = new ShaderModuleDescriptor(ShaderFormat.SpirV, Shaders.SpirvOf("pbr-shadow-skinned", ShadowShader.SkinnedWgsl), "pbr shadow skinned");
        using var pool = new TransientTexturePool(device);
        using var renderer = new MeshRenderer(device, pbr, shadow, TextureFormat.Rgba8UnormSrgb, pool, 1024, skinnedPbr, skinnedShadow);
        var target = device.CreateTexture(new TextureDescriptor((uint)Width, (uint)Height, TextureFormat.Rgba8UnormSrgb, TextureUsage.RenderAttachment | TextureUsage.CopySrc, Label: "skinned scene"));

        MeshCandidate Place(ulong entity, string mesh, Matrix4x4 world, MeshInstanceFlags flags = MeshInstanceFlags.None, MeshDeformation? deformation = null) =>
            new(entity, world, models.GetMesh(mesh), null, 0, flags, deformation);

        var meshes = new List<MeshCandidate>();
        MeshLight[] lights;
        if (Shadows)
        {
            meshes.Add(Place(1, "Ground", Matrix4x4.Identity, MeshInstanceFlags.NoCastShadows));
            meshes.Add(Place(2, "RibbonA", BentModel, deformation: new MeshDeformation(skin, Palette(), BentWeightsOfScene)));
            lights =
            [
                new(MeshLightKind.Ambient, Vector3.Zero, Vector3.Zero, new Vector3(PbrScene.Ambient), 0, false),
                new(MeshLightKind.Directional, Vector3.Zero, PbrScene.SunDirection, Vector3.One, 0, true),
            ];
        }
        else
        {
            meshes.Add(Place(1, "RibbonA", BentModel, deformation: new MeshDeformation(skin, Palette(), BentWeights)));
            meshes.Add(Place(2, "RibbonB", MorphedModel, deformation: new MeshDeformation(skin, null, SlideWeights)));
            lights = [new(MeshLightKind.Ambient, Vector3.Zero, Vector3.Zero, Vector3.One, 0, false)];
        }

        var encoder = device.CreateCommandEncoder("skinned scene");
        var stats = renderer.Record(encoder, new MeshRenderTarget(target, (uint)Width, (uint)Height), [new MeshCameraInput(Camera(), CameraTransform(), 1)], meshes.ToArray(), lights);
        encoder.Finish();
        device.Queue.Submit(encoder);
        Assert.True(stats.Passes == (Shadows ? 2 : 1), $"{Name}: the renderer made {stats.Passes} passes but should have made {(Shadows ? 2 : 1)}");
        return ReadBack(device, target);
    }

    /// <summary>The model: the two ribbons, and the ground of the shadow scene.</summary>
    private static byte[] Model()
    {
        var b = new GltfBuilder();
        var ribbon = new float[Vertices * 3];
        var ribbonNormal = new float[Vertices * 3];
        for (var v = 0; v < Vertices; v++)
        {
            var p = Bind(v);
            ribbon[(v * 3) + 0] = p.X;
            ribbon[(v * 3) + 1] = p.Y;
            ribbon[(v * 3) + 2] = p.Z;
            ribbonNormal[(v * 3) + 2] = 1;
        }

        var ribbonPosition = b.Floats(ribbon, "VEC3");
        var ribbonNormals = b.Floats(ribbonNormal, "VEC3");
        var ribbonIndices = b.Indices16([0, 1, 3, 0, 3, 2, 2, 3, 5, 2, 5, 4]);

        var groundPosition = b.Floats([-4, 0, 4, 4, 0, 4, 4, 0, -4, -4, 0, -4], "VEC3");
        var groundNormal = b.Floats([0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1, 0], "VEC3");
        var groundIndices = b.Indices16(GltfBuilder.QuadIndices);

        var stone = b.Material("Stone", "\"pbrMetallicRoughness\":{\"baseColorFactor\":[0.8,0.3,0.2,1],\"metallicFactor\":0,\"roughnessFactor\":0.8}");
        var green = b.Material("Green", "\"pbrMetallicRoughness\":{\"baseColorFactor\":[0.05,0.9,0.05,1],\"metallicFactor\":0,\"roughnessFactor\":0.8}");
        var ground = b.Material("Ground", "\"pbrMetallicRoughness\":{\"baseColorFactor\":[0.5,0.5,0.5,1],\"metallicFactor\":0,\"roughnessFactor\":1}");

        b.Mesh("RibbonA", GltfBuilder.Primitive(ribbonPosition, ribbonNormals, indices: ribbonIndices, material: stone));
        b.Mesh("RibbonB", GltfBuilder.Primitive(ribbonPosition, ribbonNormals, indices: ribbonIndices, material: green));
        b.Mesh("Ground", GltfBuilder.Primitive(groundPosition, groundNormal, indices: groundIndices, material: ground));
        return b.ToGltf();
    }
}
