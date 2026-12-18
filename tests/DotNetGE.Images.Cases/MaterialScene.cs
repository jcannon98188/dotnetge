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
/// What a glTF material says about how its textures are read, drawn (ADR 0023, ADR 0036): a model of seven one-metre quads facing the camera, each with a material of its own, imported and baked by the
/// Content Build, loaded onto the Device and drawn by the <see cref="MeshRenderer"/> with the PBR shader compiled by our Shader Compiler, in a 240 by 120 sRGB target.
/// </summary>
/// <remarks>
/// <para>
/// Light is the ambient colour white and nothing else, and every surface is white and not metallic where it is not textured, so a surface's colour is its base colour texture times the occlusion
/// texture's factor, which a probe can work out. The top row reads one image, eight texels square in four flat quadrants (red, green over blue, yellow), through the four wrap modes at
/// the sampler's two axes: the quad's texture coordinates run from 0 to 2 across and down, so each quad shows the picture twice over, and what the second showing is (the same again, held at the
/// edge, or mirrored) is the wrap mode. The bottom row reads an occlusion image whose left half is white and whose right half is a half grey, with the occlusion strength 1, a half and 0.
/// </para>
/// </remarks>
internal sealed class MaterialScene : Scene
{
    public const int TargetWidth = 240;
    public const int TargetHeight = 120;

    /// <summary>The quadrant colours of the wrap image: top left, top right, bottom left, bottom right.</summary>
    public static readonly Rgba[] Quadrants = [new(255, 0, 0, 255), new(0, 255, 0, 255), new(0, 0, 255, 255), new(255, 255, 0, 255)];

    /// <summary>The occlusion image's value on its right half, as a byte; the left half is 255.</summary>
    public const byte DarkOcclusion = 128;

    /// <summary>The wrap quads, left to right: their material names and the wrap mode of each axis as glTF's sampler numbers it.</summary>
    public static readonly (string Name, int WrapS, int WrapT)[] WrapQuads =
    [
        ("Repeat", 10497, 10497),
        ("Clamp", 33071, 33071),
        ("Mirror", 33648, 33648),
        ("RepeatClamp", 10497, 33071),
    ];

    /// <summary>The occlusion quads, left to right: their material names and the strength each names.</summary>
    public static readonly (string Name, float Strength)[] OcclusionQuads = [("Full", 1f), ("Half", 0.5f), ("None", 0f)];

    private const string ModelPath = "models/materials.gltf";
    private const float Gap = 1.25f;

    private static readonly Vector3 s_eye = new(2.375f, -0.125f, 2.3f);
    private static readonly Vector3 s_target = new(2.375f, -0.125f, 0);

    public MaterialScene()
        : base("pbr-materials", "(the PBR shader)", TargetWidth, TargetHeight, new Rgba(0, 0, 0, 255))
    {
    }

    /// <summary>The camera the scene is looked at with.</summary>
    public static Camera Camera()
    {
        var camera = DotNetGE.Graphics.Camera.Perspective(MathF.PI / 3);
        camera.ClearColor = new Vector4(0, 0, 0, 1);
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

    /// <summary>Where the lower-left corner of a wrap quad is.</summary>
    public static Vector3 WrapOrigin(int index) => new(index * Gap, 0, 0);

    /// <summary>Where the lower-left corner of an occlusion quad is.</summary>
    public static Vector3 OcclusionOrigin(int index) => new(index * Gap, -Gap, 0);

    /// <inheritdoc />
    public override byte[] Render(ImageContext context)
    {
        var device = context.Device;
        var (model, files) = Model();
        var models = BakedModels.Load(device, null, ModelPath, model, files, TextureCompression.None);
        var pbr = Shaders.Descriptor(device, "pbr", PbrShader.Wgsl, "pbr");
        var shadow = Shaders.Descriptor(device, "pbr-shadow", ShadowShader.Wgsl, "pbr shadow");
        using var graphics = BeginFrame(device, TextureFormat.Rgba8UnormSrgb);
        var toneMap = Shaders.Descriptor(device, "tone-map", ToneMapShader.Wgsl, "tone map");
        using var renderer = new MeshRenderer(device, pbr, shadow, toneMap, TextureFormat.Rgba8UnormSrgb, graphics.TransientTextures, 64);
        var target = graphics.Backbuffer;

        var meshes = new MeshCandidate[WrapQuads.Length + OcclusionQuads.Length];
        for (var i = 0; i < WrapQuads.Length; i++)
        {
            meshes[i] = new MeshCandidate((ulong)(i + 1), Matrix4x4.CreateTranslation(WrapOrigin(i)), models.GetMesh(WrapQuads[i].Name), null, 0, MeshInstanceFlags.None);
        }

        for (var i = 0; i < OcclusionQuads.Length; i++)
        {
            meshes[WrapQuads.Length + i] = new MeshCandidate((ulong)(100 + i), Matrix4x4.CreateTranslation(OcclusionOrigin(i)), models.GetMesh(OcclusionQuads[i].Name), null, 0, MeshInstanceFlags.None);
        }

        MeshLight[] lights = [new(MeshLightKind.Ambient, Vector3.Zero, Vector3.Zero, Vector3.One, 0, false)];
        var encoder = graphics.CreateCommandEncoder("pbr materials scene");
        renderer.Record(encoder, new MeshRenderTarget(target, (uint)Width, (uint)Height), [new MeshCameraInput(Camera(), CameraTransform(), 1)], meshes, lights);
        encoder.Finish();
        return ReadBack(graphics);
    }

    /// <summary>The model and the images it names: see the class remarks.</summary>
    private static (byte[] Model, MemoryFiles Files) Model()
    {
        // The wrap image: eight texels square, each quadrant four by four and flat.
        var wrapPixels = new byte[8 * 8 * 4];
        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < 8; x++)
            {
                var color = Quadrants[((y / 4) * 2) + (x / 4)];
                var at = ((y * 8) + x) * 4;
                wrapPixels[at] = color.R;
                wrapPixels[at + 1] = color.G;
                wrapPixels[at + 2] = color.B;
                wrapPixels[at + 3] = 255;
            }
        }

        // The occlusion image: the red channel is what is read, 255 on the left half and DarkOcclusion on the right.
        var occlusionPixels = new byte[8 * 8 * 4];
        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < 8; x++)
            {
                var value = x < 4 ? (byte)255 : DarkOcclusion;
                var at = ((y * 8) + x) * 4;
                occlusionPixels[at] = value;
                occlusionPixels[at + 1] = value;
                occlusionPixels[at + 2] = value;
                occlusionPixels[at + 3] = 255;
            }
        }

        var files = new MemoryFiles().AddRgba("models/wrap.png", 8, 8, wrapPixels).AddRgba("models/occlusion.png", 8, 8, occlusionPixels);
        var b = new GltfBuilder();
        var position = b.Floats([0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0], "VEC3");
        var normal = b.Floats(GltfBuilder.QuadNormals, "VEC3");
        var indices = b.Indices16(GltfBuilder.QuadIndices);

        // The wrap quads' coordinates run from 0 to 2 across and down, the top of the quad at the top of the image (v 0).
        var wrapUv = b.Floats([0, 2, 2, 2, 2, 0, 0, 0], "VEC2");
        var occlusionUv = b.Floats([0, 1, 1, 1, 1, 0, 0, 0], "VEC2");
        var wrapImage = b.ImageFile("wrap.png");
        var occlusionImage = b.Texture(b.ImageFile("occlusion.png"));
        foreach (var (name, wrapS, wrapT) in WrapQuads)
        {
            var texture = b.Texture(wrapImage, b.Sampler($"\"wrapS\":{wrapS},\"wrapT\":{wrapT}"));
            var material = b.Material(name, $"\"pbrMetallicRoughness\":{{\"baseColorTexture\":{{\"index\":{texture}}},\"metallicFactor\":0,\"roughnessFactor\":1}}");
            b.Mesh(name, GltfBuilder.Primitive(position, normal, uv: wrapUv, indices: indices, material: material));
        }

        foreach (var (name, strength) in OcclusionQuads)
        {
            var material = b.Material(
                name,
                $"\"pbrMetallicRoughness\":{{\"metallicFactor\":0,\"roughnessFactor\":1}},\"occlusionTexture\":{{\"index\":{occlusionImage},\"strength\":{strength.ToString(System.Globalization.CultureInfo.InvariantCulture)}}}");
            b.Mesh(name, GltfBuilder.Primitive(position, normal, uv: occlusionUv, indices: indices, material: material));
        }

        return (b.ToGltf(), files);
    }
}
