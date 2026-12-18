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
/// A mirrored instance in the 3D Renderer: one red quad, a metre square, facing the camera in ambient light, drawn by the <see cref="MeshRenderer"/> into a 64 by 64 sRGB target either as it is or with a transform
/// that mirrors it about its own middle (a scale of -1 along x, which reverses the winding of its triangles). It is a control for the Cases and has no golden: the two pictures are held against each other, and a
/// mirrored quad that the renderer culls as a back face is a picture of nothing.
/// </summary>
internal sealed class MirroredScene : Scene
{
    public const int TargetWidth = 64;
    public const int TargetHeight = 64;

    /// <summary>The ambient light's colour: 0.2 of every channel.</summary>
    public const float Ambient = 0.2f;

    private const string ModelPath = "models/mirrored.gltf";

    private static readonly Vector3 s_eye = new(0, 0, 2);

    public MirroredScene(string name = "mirrored")
        : base(name, "(the PBR shader)", TargetWidth, TargetHeight, new Rgba(0, 0, 255, 255))
    {
    }

    /// <summary>The camera the scene is looked at with.</summary>
    public static Camera Camera()
    {
        var camera = DotNetGE.Graphics.Camera.Perspective(MathF.PI / 2);
        camera.ClearColor = new Vector4(0, 0, 1, 1);
        return camera;
    }

    /// <summary>Where the camera stands: the inverse of the view.</summary>
    public static WorldTransform CameraTransform()
    {
        Matrix4x4.Invert(Matrix4x4.CreateLookAt(s_eye, new Vector3(0, 0, 0), Vector3.UnitY), out var world);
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

    /// <summary>The quad's centre in the world.</summary>
    public static Vector3 Centre => Vector3.Zero;

    /// <summary>Renders the quad as it is.</summary>
    public override byte[] Render(ImageContext context) => Render(context, mirrored: false).Pixels;

    /// <summary>Renders the quad, mirrored or not, and returns the picture and what the renderer says it drew.</summary>
    public (byte[] Pixels, MeshRenderStats Stats) Render(ImageContext context, bool mirrored)
    {
        var device = context.Device;
        var models = BakedModels.Load(device, null, ModelPath, Model(), new MemoryFiles(), TextureCompression.None);
        var pbr = Shaders.Descriptor(device, "pbr", PbrShader.Wgsl, "pbr");
        var shadow = Shaders.Descriptor(device, "pbr-shadow", ShadowShader.Wgsl, "pbr shadow");
        var toneMap = Shaders.Descriptor(device, "tone-map", ToneMapShader.Wgsl, "tone map");
        using var graphics = BeginFrame(device, TextureFormat.Rgba8UnormSrgb);
        using var renderer = new MeshRenderer(device, pbr, shadow, toneMap, TextureFormat.Rgba8UnormSrgb, graphics.TransientTextures, 1024);
        var target = graphics.Backbuffer;

        // The quad spans (0, 0) to (1, 1); both placements put it on (-0.5, -0.5) to (0.5, 0.5). The mirrored one scales x by -1 first and then moves the quad back over the middle.
        var world = mirrored
            ? Matrix4x4.CreateScale(-1, 1, 1) * Matrix4x4.CreateTranslation(0.5f, -0.5f, 0)
            : Matrix4x4.CreateTranslation(-0.5f, -0.5f, 0);
        MeshCandidate[] meshes = [new MeshCandidate(1, world, models.GetMesh("Quad"), null, 0, MeshInstanceFlags.None)];
        MeshLight[] lights = [new(MeshLightKind.Ambient, Vector3.Zero, Vector3.Zero, new Vector3(Ambient), 0, false)];

        var encoder = graphics.CreateCommandEncoder("mirrored scene");
        var stats = renderer.Record(encoder, new MeshRenderTarget(target, (uint)Width, (uint)Height), [new MeshCameraInput(Camera(), CameraTransform(), 1)], meshes, lights);
        encoder.Finish();
        return (ReadBack(graphics), stats);
    }

    /// <summary>The model: a one metre quad of a red material.</summary>
    private static byte[] Model()
    {
        var b = new GltfBuilder();
        var indices = b.Indices16(GltfBuilder.QuadIndices);
        var position = b.Floats(GltfBuilder.QuadPositions, "VEC3");
        var normal = b.Floats(GltfBuilder.QuadNormals, "VEC3");
        var red = b.Material("Red", "\"pbrMetallicRoughness\":{\"baseColorFactor\":[0.9,0.1,0.1,1],\"metallicFactor\":0,\"roughnessFactor\":1}");
        b.Mesh("Quad", GltfBuilder.Primitive(position, normal, indices: indices, material: red));
        return b.ToGltf();
    }
}
