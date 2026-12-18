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
/// The 3D Renderer's instancing picture (ADR 0037): a grid of 100 by 100 small quads, ten thousand mesh instances of three meshes (a red, a green and a blue one, dealt out by <c>(column + row) % 3</c> so every
/// run of the list is a different mesh), each standing at its own depth on a gentle wave, in front of a grey wall that the sun's shadow of the grid falls on. Drawn by the <see cref="MeshRenderer"/> with the PBR and
/// shadow shaders compiled by our Shader Compiler into a 400 by 400 sRGB target, either batched (one instanced draw for the camera and one for the shadow map for each mesh, which is what the renderer does) or
/// with <see cref="MeshRenderer.InstancingEnabled"/> off (one draw for each instance, in the order of the list), so the two pictures can be held against each other.
/// </summary>
/// <remarks>
/// The camera looks straight down the z axis from 9 metres out at the middle of the grid, which is 9.9 metres across: a cell is 3.8 texels and a quad 2.7, so no two quads of the same depth touch and where
/// a quad's depth makes it overlap its neighbours' perspective the depth test, not the drawing order, says which is in front. That is what makes the batched and the unbatched picture the same picture.
/// </remarks>
internal sealed class InstancingScene : Scene
{
    public const int TargetWidth = 400;
    public const int TargetHeight = 400;

    /// <summary>The grid's size in each direction: <c>Side * Side</c> is ten thousand instances.</summary>
    public const int Side = 100;

    /// <summary>The distance between the centres of two neighbouring quads, in metres.</summary>
    public const float Cell = 0.1f;

    /// <summary>The side of one quad, in metres.</summary>
    public const float QuadSize = 0.07f;

    /// <summary>The ambient light's colour: 0.2 of every channel.</summary>
    public const float Ambient = 0.2f;

    private static readonly string[] s_meshes = ["Red", "Green", "Blue"];

    private static readonly Vector3 s_eye = new(0, 0, 9);

    /// <summary>The sun's direction of travel: into the scene, down and to the left, so the quads' shadows fall to the right and up on the wall.</summary>
    public static readonly Vector3 SunDirection = Vector3.Normalize(new Vector3(0.3f, -0.4f, -1));

    private const string ModelPath = "models/scene.gltf";

    public InstancingScene(string name = "instancing")
        : base(name, "(the PBR shader)", TargetWidth, TargetHeight, new Rgba(0, 0, 255, 255))
    {
    }

    /// <summary>The number of instances the grid has.</summary>
    public static int Count => Side * Side;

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
        Matrix4x4.Invert(Matrix4x4.CreateLookAt(s_eye, Vector3.Zero, Vector3.UnitY), out var world);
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

    /// <summary>The mesh of the instance at <paramref name="column"/>, <paramref name="row"/>: 0 red, 1 green, 2 blue.</summary>
    public static int MeshOf(int column, int row) => (column + row) % 3;

    /// <summary>The centre of the instance at <paramref name="column"/>, <paramref name="row"/> in the world: on the grid, at the depth of the wave.</summary>
    public static Vector3 CentreOf(int column, int row) => new(
        (column - ((Side - 1) / 2f)) * Cell,
        (row - ((Side - 1) / 2f)) * Cell,
        0.25f * MathF.Sin(column * 0.3f) * MathF.Cos(row * 0.25f));

    /// <summary>Renders the scene batched, as the renderer does by default.</summary>
    public override byte[] Render(ImageContext context) => Render(context, instancing: true).Pixels;

    /// <summary>Renders the scene and returns the picture and what the renderer says it drew, with instancing on or off.</summary>
    public (byte[] Pixels, MeshRenderStats Stats) Render(ImageContext context, bool instancing)
    {
        var device = context.Device;
        var models = BakedModels.Load(device, null, ModelPath, Model(), new MemoryFiles(), TextureCompression.None);
        var pbr = Shaders.Descriptor(device, "pbr", PbrShader.Wgsl, "pbr");
        var shadow = Shaders.Descriptor(device, "pbr-shadow", ShadowShader.Wgsl, "pbr shadow");
        var toneMap = Shaders.Descriptor(device, "tone-map", ToneMapShader.Wgsl, "tone map");
        using var graphics = BeginFrame(device, TextureFormat.Rgba8UnormSrgb);
        using var renderer = new MeshRenderer(device, pbr, shadow, toneMap, TextureFormat.Rgba8UnormSrgb, graphics.TransientTextures, 1024)
        {
            InstancingEnabled = instancing,
        };
        var target = graphics.Backbuffer;

        var meshes = new MeshCandidate[Count + 1];
        for (var row = 0; row < Side; row++)
        {
            for (var column = 0; column < Side; column++)
            {
                var centre = CentreOf(column, row);
                var world = Matrix4x4.CreateScale(QuadSize, QuadSize, 1) * Matrix4x4.CreateTranslation(centre - new Vector3(QuadSize / 2, QuadSize / 2, 0));
                var index = (row * Side) + column;
                meshes[index] = new MeshCandidate((ulong)(index + 1), world, models.GetMesh(s_meshes[MeshOf(column, row)]), null, 0, MeshInstanceFlags.None);
            }
        }

        // The wall: a 14 metre square a metre and a half behind the grid, which casts no shadow itself.
        var wall = Matrix4x4.CreateScale(14, 14, 1) * Matrix4x4.CreateTranslation(-7, -7, -1.5f);
        meshes[Count] = new MeshCandidate((ulong)(Count + 1), wall, models.GetMesh("Wall"), null, 0, MeshInstanceFlags.NoCastShadows);

        MeshLight[] lights =
        [
            new(MeshLightKind.Ambient, Vector3.Zero, Vector3.Zero, new Vector3(Ambient), 0, false),
            new(MeshLightKind.Directional, Vector3.Zero, SunDirection, Vector3.One, 0, true),
        ];

        var encoder = graphics.CreateCommandEncoder("instancing scene");
        var stats = renderer.Record(encoder, new MeshRenderTarget(target, (uint)Width, (uint)Height), [new MeshCameraInput(Camera(), CameraTransform(), 1)], meshes, lights);
        encoder.Finish();
        Assert.True(stats.Passes == 3, $"{Name}: the renderer made {stats.Passes} passes but should have made 3: the shadow map, the meshes into the floating-point target and the resolve");
        return (ReadBack(graphics), stats);
    }

    /// <summary>The model: a one-metre quad for each of the three materials, and the wall's.</summary>
    private static byte[] Model()
    {
        var b = new GltfBuilder();
        var quadIndices = b.Indices16(GltfBuilder.QuadIndices);
        var quadPosition = b.Floats(GltfBuilder.QuadPositions, "VEC3");
        var quadNormal = b.Floats(GltfBuilder.QuadNormals, "VEC3");

        var red = b.Material("Red", "\"pbrMetallicRoughness\":{\"baseColorFactor\":[0.9,0.1,0.1,1],\"metallicFactor\":0,\"roughnessFactor\":1}");
        var green = b.Material("Green", "\"pbrMetallicRoughness\":{\"baseColorFactor\":[0.1,0.9,0.1,1],\"metallicFactor\":0,\"roughnessFactor\":1}");
        var blue = b.Material("Blue", "\"pbrMetallicRoughness\":{\"baseColorFactor\":[0.1,0.1,0.9,1],\"metallicFactor\":0,\"roughnessFactor\":1}");
        var wall = b.Material("Wall", "\"pbrMetallicRoughness\":{\"baseColorFactor\":[0.5,0.5,0.5,1],\"metallicFactor\":0,\"roughnessFactor\":1}");

        b.Mesh("Red", GltfBuilder.Primitive(quadPosition, quadNormal, indices: quadIndices, material: red));
        b.Mesh("Green", GltfBuilder.Primitive(quadPosition, quadNormal, indices: quadIndices, material: green));
        b.Mesh("Blue", GltfBuilder.Primitive(quadPosition, quadNormal, indices: quadIndices, material: blue));
        b.Mesh("Wall", GltfBuilder.Primitive(quadPosition, quadNormal, indices: quadIndices, material: wall));
        return b.ToGltf();
    }
}
