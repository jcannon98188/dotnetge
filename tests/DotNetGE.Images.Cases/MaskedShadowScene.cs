using System;
using System.Numerics;
using DotNetGE.Content.Build;
using DotNetGE.Content.Cases;
using DotNetGE.Graphics;
using DotNetGE.Graphics.Cases;
using DotNetGE.Renderer3D;
using DotNetGE.Rhi;
using DotNetGE.Testing.Cases;
using DotNetGE.Transforms;

namespace DotNetGE.Images.Cases;

/// <summary>
/// The 3D Renderer's alpha-masked shadows (ADR 0038): a wall that is a checkerboard of two opaque cells and two cut-out cells, standing on a ground in a low sun, drawn by the <see cref="MeshRenderer"/> with the
/// PBR and shadow shaders compiled by our own Shader Compiler into a 160 by 120 sRGB target.
/// </summary>
/// <remarks>
/// <para>
/// The wall is a quad 4 metres wide and 3 high at z 0, facing the camera, with a material in alpha mask mode (cutoff 0.5) whose 8 by 8 base-colour texture is four cells of 4 by 4 texels: the top left and the
/// bottom right have alpha 1 and the other two alpha 0. The ground is the PBR scene's 8 by 8 metre grey square, which casts no shadow, and a post, a 0.4 by 1 metre quad at (3, 0, 3), is there to widen the sphere the
/// renderer fits the shadow map to (it bounds the casters and no more, so the wall alone would leave its shadow on the ground outside the map). The sun shines along (0.4, -0.7, 0.7), from above, behind and to the
/// left, so a point at height h casts its shadow on the ground 4/7 h to the right of it and h toward the camera. The wall faces away from the sun and gets the ambient light alone, so its opaque cells are the wall's
/// colour in ambient light; the sun's shadow of the two opaque cells is on the ground in front of the wall, and the cut-out cells cast none.
/// </para>
/// <para>
/// The scene has two pictures, <c>masked-shadow</c> with the alpha-masked wall and <c>masked-shadow-opaque</c> with the same wall in opaque mode, which is the only difference: the shadow of the second is the whole
/// wall's and holds the first to a shape.
/// </para>
/// </remarks>
internal sealed class MaskedShadowScene : Scene
{
    public const int TargetWidth = 160;
    public const int TargetHeight = 120;

    /// <summary>The sun's direction of travel.</summary>
    public static readonly Vector3 SunDirection = Vector3.Normalize(new Vector3(0.4f, -0.7f, 0.7f));

    /// <summary>The ambient light's colour: 0.2 of every channel.</summary>
    public const float Ambient = 0.2f;

    private const string ModelPath = "models/masked.gltf";
    private const string TexturePath = "models/wall.png";

    private static readonly Vector3 s_eye = new(0, 4, 8);
    private static readonly Vector3 s_target = new(0, 0.5f, 0);

    public MaskedShadowScene(string name, bool masked, int copies = 1)
        : base(name, "(the PBR shader)", TargetWidth, TargetHeight, new Rgba(0, 0, 255, 255))
    {
        Masked = masked;
        Copies = copies;
    }

    /// <summary>True when the wall's material is in alpha mask mode.</summary>
    public bool Masked { get; }

    /// <summary>
    /// How many instances of the wall mesh the scene draws. One is the wall of the golden. More than one is the wall of the instancing control (ADR 0037): that many identical instances of the one mesh,
    /// each shrunk to 0.4 and set 2.2 metres from the next along x, which the renderer batches into one instanced draw in the lit pass and in the shadow pass.
    /// </summary>
    public int Copies { get; }

    /// <summary>Where instance <paramref name="copy"/> of the wall stands: the identity for the one wall, and for several a 0.4 scale about the wall's lower middle, 2.2 metres from the next.</summary>
    public Matrix4x4 Place(int copy) =>
        Copies == 1 ? Matrix4x4.Identity : Matrix4x4.CreateScale(0.4f) * Matrix4x4.CreateTranslation((copy - ((Copies - 1) / 2f)) * 2.2f, 0, 0);

    /// <summary>The centre of cell (<paramref name="column"/>, <paramref name="row"/>) of instance <paramref name="copy"/> of the wall.</summary>
    public Vector3 CellOf(int copy, int column, int row) => Vector3.Transform(Cell(column, row), Place(copy));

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

    /// <summary>The point of the ground the sun's light through a point of the wall (z 0) lands on: along the sun's direction to the ground at height 0.</summary>
    public static Vector3 ShadowOf(Vector3 point) => point + (SunDirection * (point.Y / -SunDirection.Y));

    /// <summary>The centre of one of the wall's four cells: <paramref name="column"/> 0 is the left half and <paramref name="row"/> 0 the top half.</summary>
    public static Vector3 Cell(int column, int row) => new(-1 + (2 * column), 2.25f - (1.5f * row), 0);

    /// <summary>True when the wall's texture has alpha 1 in the cell: the top left and the bottom right.</summary>
    public static bool Opaque(int column, int row) => column == row;

    /// <inheritdoc />
    public override byte[] Render(ImageContext context) => Render(context, instancing: true).Pixels;

    /// <summary>Renders the scene and returns the picture and what the renderer says it drew, with instancing on or off.</summary>
    public (byte[] Pixels, MeshRenderStats Stats) Render(ImageContext context, bool instancing)
    {
        var device = context.Device;
        var files = new MemoryFiles().AddRgba(TexturePath, 8, 8, Texture());
        var models = BakedModels.Load(device, null, ModelPath, Model(Masked), files, TextureCompression.None);
        var pbr = Shaders.Descriptor(device, "pbr", PbrShader.Wgsl, "pbr");
        var shadow = Shaders.Descriptor(device, "pbr-shadow", ShadowShader.Wgsl, "pbr shadow");
        var toneMap = Shaders.Descriptor(device, "tone-map", ToneMapShader.Wgsl, "tone map");
        using var graphics = BeginFrame(device, TextureFormat.Rgba8UnormSrgb);
        using var renderer = new MeshRenderer(device, pbr, shadow, toneMap, TextureFormat.Rgba8UnormSrgb, graphics.TransientTextures, 1024)
        {
            InstancingEnabled = instancing,
        };
        var target = graphics.Backbuffer;

        var meshes = new MeshCandidate[Copies + 2];
        meshes[0] = new MeshCandidate(1, Matrix4x4.Identity, models.GetMesh("Ground"), null, 0, MeshInstanceFlags.NoCastShadows);
        for (var copy = 0; copy < Copies; copy++)
        {
            meshes[copy + 1] = new MeshCandidate((ulong)(copy + 2), Place(copy), models.GetMesh("Wall"), null, 0, MeshInstanceFlags.None);
        }

        meshes[Copies + 1] = new MeshCandidate((ulong)(Copies + 2), Matrix4x4.Identity, models.GetMesh("Post"), null, 0, MeshInstanceFlags.None);

        MeshLight[] lights =
        [
            new(MeshLightKind.Ambient, Vector3.Zero, Vector3.Zero, new Vector3(Ambient), 0, false),
            new(MeshLightKind.Directional, Vector3.Zero, SunDirection, Vector3.One, 0, true),
        ];

        var encoder = graphics.CreateCommandEncoder("masked shadow scene");
        var stats = renderer.Record(encoder, new MeshRenderTarget(target, (uint)Width, (uint)Height), [new MeshCameraInput(Camera(), CameraTransform(), 1)], meshes, lights);
        encoder.Finish();
        Assert.True(stats.Passes == 3, $"{Name}: the renderer made {stats.Passes} passes but should have made 3: the shadow map, the meshes into the floating-point target and the resolve");
        return (ReadBack(graphics), stats);
    }

    /// <summary>The wall's texture: white, with the alpha of <see cref="Opaque"/> in each 4 by 4 cell.</summary>
    private static byte[] Texture()
    {
        var rgba = new byte[8 * 8 * 4];
        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < 8; x++)
            {
                var at = ((y * 8) + x) * 4;
                rgba[at] = rgba[at + 1] = rgba[at + 2] = 255;
                rgba[at + 3] = Opaque(x / 4, y / 4) ? (byte)255 : (byte)0;
            }
        }

        return rgba;
    }

    /// <summary>The model: see the class remarks.</summary>
    private static byte[] Model(bool masked)
    {
        var b = new GltfBuilder();
        var indices = b.Indices16(GltfBuilder.QuadIndices);
        var groundPosition = b.Floats([-4, 0, 4, 4, 0, 4, 4, 0, -4, -4, 0, -4], "VEC3");
        var groundNormal = b.Floats([0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1, 0], "VEC3");
        var wallPosition = b.Floats([-2, 0, 0, 2, 0, 0, 2, 3, 0, -2, 3, 0], "VEC3");
        var wallNormal = b.Floats(GltfBuilder.QuadNormals, "VEC3");
        var wallUv = b.Floats(GltfBuilder.QuadUvs, "VEC2");

        var ground = b.Material("Ground", "\"pbrMetallicRoughness\":{\"baseColorFactor\":[0.5,0.5,0.5,1],\"metallicFactor\":0,\"roughnessFactor\":1}");
        var texture = b.Texture(b.ImageFile("wall.png"));
        var mode = masked ? ",\"alphaMode\":\"MASK\",\"alphaCutoff\":0.5" : string.Empty;
        var wall = b.Material("Wall", $"\"pbrMetallicRoughness\":{{\"baseColorFactor\":[0.9,0.1,0.1,1],\"baseColorTexture\":{{\"index\":{texture}}},\"metallicFactor\":0,\"roughnessFactor\":1}}{mode}");

        var postPosition = b.Floats([2.8f, 0, 3, 3.2f, 0, 3, 3.2f, 1, 3, 2.8f, 1, 3], "VEC3");
        var post = b.Material("Post", "\"pbrMetallicRoughness\":{\"baseColorFactor\":[0.2,0.2,0.9,1],\"metallicFactor\":0,\"roughnessFactor\":1}");

        b.Mesh("Ground", GltfBuilder.Primitive(groundPosition, groundNormal, indices: indices, material: ground));
        b.Mesh("Wall", GltfBuilder.Primitive(wallPosition, wallNormal, wallUv, indices: indices, material: wall));
        b.Mesh("Post", GltfBuilder.Primitive(postPosition, wallNormal, indices: indices, material: post));
        return b.ToGltf();
    }
}
