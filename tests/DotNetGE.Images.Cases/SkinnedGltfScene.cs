using System;
using System.Numerics;
using DotNetGE.Animation;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Content.Cases;
using DotNetGE.Graphics;
using DotNetGE.Graphics.Cases;
using DotNetGE.Renderer3D;
using DotNetGE.Rhi;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Images.Cases;

/// <summary>
/// A skinned and animated glTF model, imported, baked, loaded and posed the way a Game does it, and drawn by the 3D Renderer (ADR 0028, ADR 0036, ADR 0023): the Content Build's glTF importers bake the ribbon's mesh, its
/// two-joint skeleton, its skin and its one clip, the runtime loaders load them, a <see cref="SkeletonPose"/> evaluates the clip at three times, and the renderer draws three instances of the one mesh, each in the Skin Palette of
/// its own time. The picture is 160 by 120 sRGB, ambient light alone, the ribbon of <see cref="SkinnedScene"/> seen from the front.
/// </summary>
/// <remarks>
/// <para>
/// The model is the ribbon of <see cref="SkinnedScene"/> (three rows of two vertices, the bottom row on the <i>Base</i> joint, the top row on the <i>Arm</i> joint, the middle row half on each) with one animation, <i>Bend</i>: the
/// arm turns from the rest pose to a quarter turn clockwise about the Z axis in one second, linearly. Where the joints are and how the clip moves them is therefore the closed form of <see cref="Palette"/>, which the Cases hold the
/// loaded clip and the pose to, and from it <see cref="SkinnedScene.Deformed"/> gives every vertex of every instance, which they hold the picture to.
/// </para>
/// </remarks>
internal sealed class SkinnedGltfScene : Scene
{
    public const int TargetWidth = 160;
    public const int TargetHeight = 120;

    /// <summary>The playback times of the three instances, left to right, in seconds.</summary>
    public static readonly double[] Times = [0.25, 0.5, 0.75];

    /// <summary>How far apart the instances stand, in metres.</summary>
    public const float Spacing = 2.2f;

    private const string ModelPath = "models/arm.gltf";
    private const string SkeletonName = "Arm";
    private const string MeshName = "Ribbon";
    private const string ClipName = "Bend";

    public SkinnedGltfScene()
        : base("skinned-gltf", "(the skinned PBR shader)", TargetWidth, TargetHeight, new Rgba(0, 0, 255, 255))
    {
    }

    /// <summary>The model matrix of instance <paramref name="index"/>: the middle one stands at the origin.</summary>
    public static Matrix4x4 Model(int index) => Matrix4x4.CreateTranslation((index - 1) * Spacing, 0, 0);

    /// <summary>The angle the arm joint is turned by at a playback time: a quarter turn clockwise over the clip's one second.</summary>
    public static float Angle(double time) => (float)(-Math.PI / 2 * time);

    /// <summary>
    /// The Skin Palette of the clip at a playback time worked out on paper: the base joint stays and the arm joint, which rests a metre up, turns about that height, so its skin matrix is the inverse bind (down a metre), the turn
    /// and the rest place (up a metre again).
    /// </summary>
    public static Matrix4x4[] Palette(double time) =>
    [
        Matrix4x4.Identity,
        Matrix4x4.CreateTranslation(0, -1, 0) * Matrix4x4.CreateRotationZ(Angle(time)) * Matrix4x4.CreateTranslation(0, 1, 0),
    ];

    /// <summary>Where a vertex of an instance is in the world at its playback time.</summary>
    public static Vector3 Placed(int instance, int vertex) => Vector3.Transform(SkinnedScene.Deformed(vertex, default, Palette(Times[instance])), Model(instance));

    /// <summary>The model: <see cref="SkinnedScene"/>'s ribbon on a skin of two joints, and the clip.</summary>
    public static byte[] ModelFile()
    {
        var b = new GltfBuilder();
        var position = new float[SkinnedScene.Vertices * 3];
        var normal = new float[SkinnedScene.Vertices * 3];
        var joints = new ushort[SkinnedScene.Vertices * 4];
        var weights = new float[SkinnedScene.Vertices * 4];
        for (var v = 0; v < SkinnedScene.Vertices; v++)
        {
            var p = SkinnedScene.Bind(v);
            position[(v * 3) + 0] = p.X;
            position[(v * 3) + 1] = p.Y;
            position[(v * 3) + 2] = p.Z;
            normal[(v * 3) + 2] = 1;
            var (j, w) = SkinnedScene.Influences(v);
            for (var i = 0; i < 4; i++)
            {
                joints[(v * 4) + i] = j[i];
                weights[(v * 4) + i] = w[i];
            }
        }

        var positionAccessor = b.Floats(position, "VEC3");
        var normalAccessor = b.Floats(normal, "VEC3");
        var indices = b.Indices16([0, 1, 3, 0, 3, 2, 2, 3, 5, 2, 5, 4]);
        var jointAccessor = b.Joints16(joints);
        var weightAccessor = b.Floats(weights, "VEC4");
        var stone = b.Material("Stone", "\"pbrMetallicRoughness\":{\"baseColorFactor\":[0.8,0.3,0.2,1],\"metallicFactor\":0,\"roughnessFactor\":0.8}");
        var mesh = b.Mesh(MeshName, GltfBuilder.Primitive(positionAccessor, normalAccessor, indices: indices, material: stone, joints: jointAccessor, weights: weightAccessor));

        // Node 0 is the skinned mesh, 1 the base joint and 2 the arm joint, which rests a metre above the base. The inverse binds are the places the joints rest at, undone.
        var inverseBind = b.Matrices([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, -1, 0, 1]);
        b.Node($"\"name\":\"{MeshName}\",\"mesh\":{mesh},\"skin\":0");
        b.Node("\"name\":\"Base\",\"children\":[2]");
        b.Node("\"name\":\"Arm\",\"translation\":[0,1,0]");
        b.Skin(SkeletonName, [1, 2], inverseBind);
        b.Scene(0, 1);
        b.Animation(ClipName, new GltfChannel(2, "rotation", "LINEAR", [0f, 1f], [0, 0, 0, 1, 0, 0, -0.70710678f, 0.70710678f]));
        return b.ToGltf();
    }

    /// <summary>What the Content Build made of <see cref="ModelFile"/> and the runtime loaded: the mesh, the skin, the skeleton and the clip.</summary>
    internal sealed record Imported(MeshAsset Mesh, SkinAsset Skin, Skeleton Skeleton, AnimationClip Clip);

    /// <summary>Bakes the model with the glTF importers and loads what it holds onto <paramref name="device"/>.</summary>
    public static Imported Import(Device device)
    {
        var files = new MemoryFiles();
        var area = BakedModels.Bake(
            ModelPath,
            ModelFile(),
            files,
            TextureCompression.None,
            request =>
            {
                request.Importers.Add(new SkeletonImporter(files));
                request.Importers.Add(new AnimationClipImporter(files));
                request.Importers.Add(new SkinImporter(files));
            });
        var assets = new AssetService(area);
        assets.RegisterLoader(new TextureLoader(device));
        assets.RegisterLoader(new MaterialLoader());
        assets.RegisterLoader(new MeshLoader(device));
        assets.RegisterLoader(new ModelLoader());
        assets.RegisterLoader(new SkinLoader());
        assets.RegisterLoader(new SkeletonLoader());
        assets.RegisterLoader(new AnimationClipLoader());
        assets.Mount();

        var meshRef = new AssetRef<MeshAsset>(AssetId.FromPath(ModelPath, "meshes/" + MeshName));
        var skinRef = new AssetRef<SkinAsset>(AssetId.FromPath(ModelPath, "skins/" + MeshName));
        var skeletonRef = new AssetRef<Skeleton>(AssetId.FromPath(ModelPath, "skeletons/" + SkeletonName));
        var clipRef = new AssetRef<AnimationClip>(AssetId.FromPath(ModelPath, "clips/" + ClipName));
        assets.Load(BakedModels.Everything);
        assets.Load(skinRef);
        assets.Load(skeletonRef);
        assets.Load(clipRef);
        BakedSprites.Settle(assets);

        T Get<T>(AssetRef<T> reference)
            where T : class => assets.TryGet(reference, out var value) && value is not null
                ? value
                : throw new CaseAssertionException($"skinned-gltf: the asset {reference.Id} did not load: {assets.GetStatus(reference.Id).Message}");

        return new Imported(Get(meshRef), Get(skinRef), Get(skeletonRef), Get(clipRef));
    }

    /// <summary>The Skin Palette the imported clip gives at a playback time: the clip sampled, the skeleton posed.</summary>
    public static Matrix4x4[] Posed(Imported imported, double time)
    {
        var pose = new SkeletonPose(imported.Skeleton);
        pose.Evaluate([new PoseLayer(imported.Clip, time, 1)]);
        return pose.Skin;
    }

    /// <inheritdoc />
    public override byte[] Render(ImageContext context)
    {
        var device = context.Device;
        var imported = Import(device);
        var pbr = Shaders.Descriptor(device, "pbr", PbrShader.Wgsl, "pbr");
        var shadow = Shaders.Descriptor(device, "pbr-shadow", ShadowShader.Wgsl, "pbr shadow");
        var skinnedPbr = Shaders.Descriptor(device, "pbr-skinned", PbrShader.SkinnedWgsl, "pbr skinned");
        var skinnedShadow = Shaders.Descriptor(device, "pbr-shadow-skinned", ShadowShader.SkinnedWgsl, "pbr shadow skinned");
        using var graphics = BeginFrame(device, TextureFormat.Rgba8UnormSrgb);
        var toneMap = Shaders.Descriptor(device, "tone-map", ToneMapShader.Wgsl, "tone map");
        using var renderer = new MeshRenderer(device, pbr, shadow, toneMap, TextureFormat.Rgba8UnormSrgb, graphics.TransientTextures, 64, skinnedPbr, skinnedShadow);
        var target = graphics.Backbuffer;

        var meshes = new MeshCandidate[Times.Length];
        for (var i = 0; i < Times.Length; i++)
        {
            meshes[i] = new MeshCandidate((ulong)(i + 1), Model(i), imported.Mesh, null, 0, MeshInstanceFlags.None, new MeshDeformation(imported.Skin, Posed(imported, Times[i]), default));
        }

        MeshLight[] lights = [new(MeshLightKind.Ambient, Vector3.Zero, Vector3.Zero, Vector3.One, 0, false)];
        var scene = Scenes.Skinned;
        var encoder = graphics.CreateCommandEncoder("skinned gltf scene");
        renderer.Record(encoder, new MeshRenderTarget(target, (uint)Width, (uint)Height), [new MeshCameraInput(scene.Camera(), scene.CameraTransform(), 1)], meshes, lights);
        encoder.Finish();
        return ReadBack(graphics);
    }
}
