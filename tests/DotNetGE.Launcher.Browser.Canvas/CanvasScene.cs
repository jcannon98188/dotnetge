using System;
using System.Collections.Generic;
using System.Numerics;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Content.Cases;
using DotNetGE.Ecs;
using DotNetGE.EngineShaders;
using DotNetGE.Graphics;
using DotNetGE.Graphics.Cases;
using DotNetGE.Gui;
using DotNetGE.Gui.Layout;
using DotNetGE.Gui.Renderer;
using DotNetGE.Platform.Headless;
using DotNetGE.Renderer2D;
using DotNetGE.Renderer3D;
using DotNetGE.Rhi;
using DotNetGE.Transforms;

namespace DotNetGE.Launcher.Browser.Canvas;

/// <summary>What one drawn Frame put in the backbuffer: the passes each Renderer made.</summary>
internal readonly record struct CanvasDraw(int MeshPasses, int SpritePasses, int GuiQuads)
{
    /// <summary>True when every Renderer drew something.</summary>
    public bool All => MeshPasses > 0 && SpritePasses > 0 && GuiQuads > 0;
}

/// <summary>
/// The picture the browser Canvas Launcher draws (ADR 0010, ADR 0012): a lit 3D scene by the <see cref="MeshRenderer"/> (a ground, a box that turns and a flat plate), sprites over it by the
/// <see cref="SpriteRenderer"/> (two images of a pixel-art atlas, one of them half transparent) and a small GUI over that by the <see cref="GuiRenderer"/> (three buttons and a progress bar). All
/// three draw into the backbuffer the Graphics Service owns, which the WebGPU Backend presents to the page's canvas. The assets are written, baked and loaded here, so the Launcher needs no content
/// folder. The motion is a function of the Frame number that stops at <see cref="AnimationFrames"/>, so the picture is the same from then on, which a golden can be compared to.
/// </summary>
internal sealed class CanvasScene : IDisposable
{
    /// <summary>The Frame the motion stops at.</summary>
    public const int AnimationFrames = 60;

    private const float PixelsPerUnit = 4f;
    private const string ModelPath = "models/scene.gltf";
    private static readonly Vector4 s_sky = new(0.05f, 0.09f, 0.2f, 1f);

    private readonly SpriteRenderer _sprites;
    private readonly MeshRenderer _meshes;
    private readonly GuiRenderer _gui;
    private readonly AssetService _spriteAssets;
    private readonly AssetService _modelAssets;
    private readonly GuiThemeSet _themes;
    private readonly World _guiWorld = new();
    private readonly Entity _progress;
    private readonly List<GuiDrawCommand> _commands = [];
    private readonly Dictionary<string, SpriteAsset> _spriteByName = [];
    private readonly Dictionary<string, MeshAsset> _meshByName = [];

    private CanvasScene(SpriteRenderer sprites, MeshRenderer meshes, GuiRenderer gui, AssetService spriteAssets, AssetService modelAssets)
    {
        _sprites = sprites;
        _meshes = meshes;
        _gui = gui;
        _spriteAssets = spriteAssets;
        _modelAssets = modelAssets;
        _themes = Themes();
        foreach (var name in new[] { "sprites/split", "sprites/white", "sprites/magenta" })
        {
            _spriteByName[name] = spriteAssets.TryGet(BakedSprites.Sprite(name), out var asset) && asset is not null
                ? asset
                : throw new InvalidOperationException($"the sprite '{name}' did not load: {spriteAssets.GetStatus(AssetId.FromPath(BakedSprites.AtlasPath, name)).Message}");
        }

        foreach (var name in new[] { "Ground", "Box", "Red" })
        {
            var id = new AssetRef<MeshAsset>(AssetId.FromPath(ModelPath, "meshes/" + name));
            _meshByName[name] = modelAssets.TryGet(id, out var mesh) && mesh is not null
                ? mesh
                : throw new InvalidOperationException($"the mesh '{name}' did not load: {modelAssets.GetStatus(id.Id).Message}");
        }

        _progress = BuildGui(_guiWorld);
    }

    /// <summary>Bakes the assets, loads them onto the Device and makes the three Renderers for the backbuffer format of <paramref name="graphics"/>.</summary>
    public static CanvasScene Create(Device device, GraphicsService graphics)
    {
        var format = graphics.BackbufferFormat;
        var sprites = new SpriteRenderer(device, EngineShaderModules.Get(EngineShader.Sprite, device), EngineShaderModules.Get(EngineShader.LitSprite, device), format);
        var meshes = new MeshRenderer(
            device,
            EngineShaderModules.Get(EngineShader.Pbr, device),
            EngineShaderModules.Get(EngineShader.Shadow, device),
            format,
            graphics.TransientTextures,
            skinnedPbrShader: EngineShaderModules.Get(EngineShader.PbrSkinned, device),
            skinnedShadowShader: EngineShaderModules.Get(EngineShader.ShadowSkinned, device));
        var gui = new GuiRenderer(device, EngineShaderModules.Get(EngineShader.Gui, device), format, new GuiFonts());
        return new CanvasScene(sprites, meshes, gui, LoadSprites(device), LoadModel(device));
    }

    /// <summary>
    /// Draws Frame <paramref name="frame"/> into the backbuffer of <paramref name="graphics"/>: the 3D scene first, the sprites over it and the GUI over them, in one Command Encoder. Returns what each
    /// Renderer drew.
    /// </summary>
    public CanvasDraw Render(GraphicsService graphics, int frame)
    {
        var width = graphics.BackbufferWidth;
        var height = graphics.BackbufferHeight;
        var scale = graphics.Request.Surface.DisplayScale > 0f ? graphics.Request.Surface.DisplayScale : 1f;
        var t = Math.Min(frame, AnimationFrames) / (float)AnimationFrames;

        var eye = new Vector3(0, 3.5f, 7);
        Matrix4x4.Invert(Matrix4x4.CreateLookAt(eye, new Vector3(0, 0.5f, 0), Vector3.UnitY), out var cameraWorld);
        var camera3D = Camera.Perspective(MathF.PI / 3);
        camera3D.ClearColor = s_sky;
        var turn = Matrix4x4.CreateRotationY(t * MathF.PI * 0.5f);
        MeshCandidate[] meshes =
        [
            new(1, Matrix4x4.Identity, _meshByName["Ground"], null, 0, MeshInstanceFlags.NoCastShadows),
            new(2, turn * Matrix4x4.CreateTranslation(-1, 0, 0), _meshByName["Box"], null, 0, MeshInstanceFlags.None),
            new(3, Matrix4x4.CreateTranslation(0.5f, 0, 1.5f), _meshByName["Red"], null, 0, MeshInstanceFlags.None),
        ];
        MeshLight[] lights =
        [
            new(MeshLightKind.Ambient, Vector3.Zero, Vector3.Zero, new Vector3(0.25f), 0, false),
            new(MeshLightKind.Directional, Vector3.Zero, Vector3.Normalize(new Vector3(0.5f, -1, 0.25f)), Vector3.One, 0, false),
        ];

        var camera2D = Camera.Orthographic(4);
        camera2D.Flags = CameraFlags.None;
        camera2D.Order = 1;
        var identity = new WorldTransform { Matrix = Matrix4x4.Identity };
        var white = Vector4.One;
        SpriteCandidate Place(ulong entity, string name, float x, float y, Vector4 tint, int sortLayer) =>
            new(entity, Matrix4x4.CreateTranslation(x, y, 0), _spriteByName[name], tint, sortLayer, 0, SpriteFlags.None, PixelsPerUnit);
        SpriteCandidate[] sprites =
        [
            Place(10, "sprites/split", 3f + (t * 1.5f), 1f, white, 0),
            Place(11, "sprites/white", 4f + (t * 1.5f), 1.5f, new Vector4(1, 1, 1, 0.5f), 1),
            Place(12, "sprites/magenta", 5.5f, -2f, white, 0),
        ];

        _guiWorld.Get<GuiValue>(_progress) = new GuiValue { Value = t, Min = 0f, Max = 1f };
        GuiLayoutPass.Compute(_guiWorld, width / scale, height / scale);
        _commands.Clear();
        GuiDrawList.Build(_guiWorld, _themes, scale, _commands);

        var encoder = graphics.CreateCommandEncoder("canvas scene");
        var backbuffer = graphics.Backbuffer;
        var m = _meshes.Record(encoder, new MeshRenderTarget(backbuffer, width, height), [new MeshCameraInput(camera3D, new WorldTransform { Matrix = cameraWorld }, 1)], meshes, lights);
        var s = _sprites.Record(encoder, new SpriteRenderTarget(backbuffer, width, height), [new SpriteCameraInput(camera2D, identity, 2)], sprites);
        var g = _gui.Record(encoder, new GuiRenderTarget(backbuffer, width, height), _commands.ToArray(), _guiWorld, _spriteAssets);
        encoder.Finish();
        return new CanvasDraw(m.Passes, s.Passes, g.Quads);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _gui.Dispose();
        _meshes.Dispose();
        _sprites.Dispose();
        _guiWorld.Dispose();
    }

    // The assets ---------------------------------------------------------------------------------------------------------------------------------------------------------

    private static AssetService LoadSprites(Device device)
    {
        var files = new MemoryFiles()
            .AddRgba("sprites/split.png", 8, 8, Split())
            .AddRgba("sprites/white.png", 8, 8, Solid(255, 255, 255))
            .AddRgba("sprites/magenta.png", 8, 8, Solid(255, 0, 255));
        var area = BakedSprites.Bake("{ \"preset\": \"pixel\", \"images\": [\"sprites/\"] }", TextureCompression.None, files);
        var assets = new AssetService(area);
        assets.RegisterLoader(new SpriteAtlasLoader(device));
        assets.RegisterLoader(new SpriteLoader());
        assets.Mount();
        assets.Load(BakedSprites.Everything);
        BakedSprites.Settle(assets);
        return assets;
    }

    private static AssetService LoadModel(Device device)
    {
        var request = new BakeRequest { TargetProfile = "browser-wasm", EngineVersion = "0.1.0", TextureCompression = TextureCompression.None };
        var model = Model();
        var files = new MemoryFiles();
        foreach (var source in GltfSources.Expand(ModelPath, model, files))
        {
            request.Sources.Add(source);
        }

        request.Sets.Add(new AssetSetSource("all.set", ModelPath + "\n"));
        request.Importers.Add(new ModelImporter());
        request.Importers.Add(new MeshImporter(files));
        request.Importers.Add(new MaterialImporter());
        request.Importers.Add(new TextureImporter(GltfSources.TextureSettings));
        var baked = ContentBaker.Bake(request);
        var area = new MemoryContentArea(0);
        foreach (var file in baked.Files)
        {
            area.Add(file.Key, file.Value);
        }

        var assets = new AssetService(area);
        assets.RegisterLoader(new TextureLoader(device));
        assets.RegisterLoader(new MaterialLoader());
        assets.RegisterLoader(new MeshLoader(device));
        assets.RegisterLoader(new ModelLoader());
        assets.Mount();
        assets.Load(new AssetSetRef(AssetId.FromPath("all.set")));
        BakedSprites.Settle(assets);
        return assets;
    }

    private static byte[] Solid(byte r, byte g, byte b)
    {
        var pixels = new byte[8 * 8 * 4];
        for (var i = 0; i < 64; i++)
        {
            pixels[i * 4] = r;
            pixels[(i * 4) + 1] = g;
            pixels[(i * 4) + 2] = b;
            pixels[(i * 4) + 3] = 255;
        }

        return pixels;
    }

    /// <summary>Red in the left four columns, green in the right four.</summary>
    private static byte[] Split()
    {
        var pixels = new byte[8 * 8 * 4];
        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < 8; x++)
            {
                var at = ((y * 8) + x) * 4;
                pixels[at] = (byte)(x < 4 ? 255 : 0);
                pixels[at + 1] = (byte)(x < 4 ? 0 : 255);
                pixels[at + 3] = 255;
            }
        }

        return pixels;
    }

    /// <summary>The model: a ground, a box one metre on a side standing on it and a flat red plate, each a mesh.</summary>
    private static byte[] Model()
    {
        var b = new GltfBuilder();
        var groundPosition = b.Floats([-4, 0, 4, 4, 0, 4, 4, 0, -4, -4, 0, -4], "VEC3");
        var groundNormal = b.Floats([0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1, 0], "VEC3");
        var quadIndices = b.Indices16(GltfBuilder.QuadIndices);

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

        var ground = b.Material("Ground", "\"pbrMetallicRoughness\":{\"baseColorFactor\":[0.35,0.4,0.35,1],\"metallicFactor\":0,\"roughnessFactor\":1}");
        var stone = b.Material("Stone", "\"pbrMetallicRoughness\":{\"baseColorFactor\":[0.8,0.45,0.2,1],\"metallicFactor\":0,\"roughnessFactor\":0.8}");
        var red = b.Material("Red", "\"pbrMetallicRoughness\":{\"baseColorFactor\":[0.9,0.05,0.05,1],\"metallicFactor\":0,\"roughnessFactor\":1},\"doubleSided\":true");

        b.Mesh("Ground", GltfBuilder.Primitive(groundPosition, groundNormal, indices: quadIndices, material: ground));
        b.Mesh("Box", GltfBuilder.Primitive(boxPosition, boxNormal, indices: boxIndex, material: stone));
        b.Mesh("Red", GltfBuilder.Primitive(quadPosition, quadNormal, indices: quadIndices, material: red));
        return b.ToGltf();
    }

    // The GUI ------------------------------------------------------------------------------------------------------------------------------------------------------------

    private static Vector4 Of(byte r, byte g, byte b) => new(r / 255f, g / 255f, b / 255f, 1f);

    private static GuiVisual Look(Vector4 background, Vector4 border, float borderWidth) => new(background, border, borderWidth, new Vector4(0.94f, 0.94f, 0.94f, 1f), Of(64, 224, 128));

    private static GuiThemeSet Themes()
    {
        // The containers (the root and the row) paint nothing, so the 3D scene and the sprites show through the GUI laid over them.
        var panel = new GuiStyle(10, Look(Vector4.Zero, Vector4.Zero, 0f)) { FontSize = 12f, Padding = 4f };
        var button = new GuiStyle(11, Look(Of(70, 90, 170), Of(70, 90, 170), 0f)) { FontSize = 12f, Padding = 4f };
        var progress = new GuiStyle(12, Look(Of(50, 50, 60), Of(50, 50, 60), 0f)) { FontSize = 12f, Padding = 4f };
        var theme = new GuiTheme(0, panel).Add(button).Add(progress);
        theme.SetDefault(GuiRole.Button, button).SetDefault(GuiRole.ProgressBar, progress);
        return new GuiThemeSet { Default = theme };
    }

    private static LayoutStyle Box(float width, float height, FlexDirection direction = FlexDirection.Row)
    {
        var style = LayoutStyle.Default;
        style.Width = Length.Px(width);
        style.Height = Length.Px(height);
        style.FlexDirection = direction;
        style.FlexShrink = 0f;
        return style;
    }

    /// <summary>Builds the GUI tree: a column holding a row of three buttons and a progress bar, which the Frame moves. Returns the progress bar.</summary>
    private static Entity BuildGui(World world)
    {
        var rootStyle = LayoutStyle.Default;
        rootStyle.FlexDirection = FlexDirection.Column;
        rootStyle.Padding.SetAll(Length.Px(8f));
        rootStyle.RowGap = Length.Px(8f);
        var root = GuiNodes.CreateRoot(world, 0f, 0f, rootStyle);

        var row = Box(144f, 24f);
        row.ColumnGap = Length.Px(6f);
        var buttons = GuiNodes.Create(world, root, GuiRole.Container, row);
        GuiNodes.Create(world, buttons, GuiRole.Button, Box(44f, 24f));
        GuiNodes.Create(world, buttons, GuiRole.Button, Box(44f, 24f));
        GuiNodes.Create(world, buttons, GuiRole.Button, Box(44f, 24f));
        return GuiNodes.Create(world, root, GuiRole.ProgressBar, Box(144f, 16f));
    }
}
