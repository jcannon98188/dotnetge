using System;
using System.Numerics;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Content.Cases;
using DotNetGE.Graphics;
using DotNetGE.Graphics.Cases;
using DotNetGE.Renderer2D;
using DotNetGE.Rhi;
using DotNetGE.Testing.Cases;
using DotNetGE.Transforms;
using TextureUsage = DotNetGE.Rhi.TextureUsage;

namespace DotNetGE.Images.Cases;

/// <summary>
/// The 2D Renderer's lit picture (ADR 0010, ADR 0020): two sprites lit by an ambient colour and three lights, one of them behind a shadow caster, drawn with the lit sprite shader compiled by our own
/// Shader Compiler into a 64 by 64 sRGB target, 8 pixels to a world unit, the camera at the origin (so pixel (x, y) is the world point ((x + 0.5 - 32) / 8, (32 - y - 0.5) / 8)).
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><description>The floor, a white 8 by 8 unit sprite, covers the whole target; the crate, an orange 1 by 0.5 unit sprite on sort layer 1, is at (0, -1) and has a shadow caster the same size.</description></item>
/// <item><description>The ambient colour is a grey of 0.1 in linear light.</description></item>
/// <item><description>L1 is a red point light at (-2.5, 2.5) with radius 2.5; L2 a blue spot light at (2.5, 3.5) pointing down, radius 4, full strength within 0.2 radians and none beyond 0.6;
/// L3 a green point light at (0, -2.5), intensity 1.5, radius 2.5, which casts shadows. No two lights reach the same pixel, so each probe has one light to work out.</description></item>
/// </list>
/// The expected colours in <see cref="LitCases"/> are worked out from the model in ADR 0010 (a light adds its colour times its intensity times (1 - d²/r²)² and a spot's linear cone factor, the
/// ambient colour is added, and the result multiplies the texel), evaluated in double precision with the sRGB transfer function, not read from the picture.
/// </remarks>
internal sealed class LitScene : Scene
{
    public const int PixelsPerUnit = 8;

    public LitScene()
        : base("lit", "(the lit sprite shader)", 64, 64, new Rgba(0, 0, 0, 255))
    {
    }

    /// <summary>The picture with the lights and the shadow caster.</summary>
    public override byte[] Render(ImageContext context) => Render(context, lit: true, casters: true);

    /// <summary>The picture with lights, without the shadow caster (<paramref name="casters"/> false), or without any lighting at all (<paramref name="lit"/> false: the sprites' own colours).</summary>
    public byte[] Render(ImageContext context, bool lit, bool casters)
    {
        var device = context.Device;
        var assets = LoadAtlas(device);
        SpriteAsset Sprite(string name) =>
            assets.TryGet(BakedSprites.Sprite(name), out var asset) && asset is not null
                ? asset
                : throw new CaseAssertionException($"{Name}: the sprite '{name}' did not load: {assets.GetStatus(AssetId.FromPath(BakedSprites.AtlasPath, name)).Message}");

        var shader = new ShaderModuleDescriptor(ShaderFormat.SpirV, Shaders.SpirvOf("sprites", SpriteShader.Wgsl), "sprites");
        var litShader = new ShaderModuleDescriptor(ShaderFormat.SpirV, Shaders.SpirvOf("lit-sprites", LitSpriteShader.Wgsl), "lit sprites");
        using var renderer = new SpriteRenderer(device, shader, litShader, TextureFormat.Rgba8UnormSrgb);
        var target = device.CreateTexture(new TextureDescriptor((uint)Width, (uint)Height, TextureFormat.Rgba8UnormSrgb, TextureUsage.RenderAttachment | TextureUsage.CopySrc, Label: "lit scene"));

        var camera = Camera.Orthographic(4);
        camera.ClearColor = new Vector4(0, 0, 0, 1);
        var identity = new WorldTransform { Matrix = Matrix4x4.Identity };
        var white = new Vector4(1, 1, 1, 1);
        SpriteCandidate[] sprites =
        [
            new(1, Matrix4x4.CreateTranslation(0, 0, 0), Sprite("sprites/floor"), white, 0, 0, SpriteFlags.None, PixelsPerUnit),
            new(2, Matrix4x4.CreateTranslation(0, -1, 0), Sprite("sprites/crate"), white, 1, 0, SpriteFlags.None, PixelsPerUnit),
        ];

        SpriteLighting? lighting = null;
        if (lit)
        {
            lighting = new SpriteLighting { Ambient = new Vector3(0.1f, 0.1f, 0.1f) };
            lighting.Lights.Add(new LightCandidate(10, new Vector2(-2.5f, 2.5f), Vector2.UnitX, new Vector3(1, 0, 0), 1, 2.5f, 0, 0, LightKind.Point, false));
            lighting.Lights.Add(new LightCandidate(11, new Vector2(2.5f, 3.5f), new Vector2(0, -1), new Vector3(0, 0, 1), 1, 4, 0.2f, 0.6f, LightKind.Spot, false));
            lighting.Lights.Add(new LightCandidate(12, new Vector2(0, -2.5f), Vector2.UnitX, new Vector3(0, 1, 0), 1.5f, 2.5f, 0, 0, LightKind.Point, true));
            if (casters)
            {
                var status = LightHullBuilder.Build([new Vector2(-0.5f, -1.25f), new Vector2(0.5f, -1.25f), new Vector2(0.5f, -0.75f), new Vector2(-0.5f, -0.75f)], out var hull);
                Assert.True(status == LightHullStatus.Built && hull is not null, $"{Name}: the crate's hull was not built: {status}");
                lighting.Hulls.Add(hull!);
            }
        }

        var encoder = device.CreateCommandEncoder("lit scene");
        var stats = renderer.Record(encoder, new SpriteRenderTarget(target, (uint)Width, (uint)Height), [new SpriteCameraInput(camera, identity, 1)], sprites, [], lighting);
        encoder.Finish();
        device.Queue.Submit(encoder);
        Assert.True(stats.Passes == 1 && stats.Sprites == 2, $"{Name}: the renderer drew {stats} but should have made 1 pass over 2 sprites");
        return ReadBack(device, target);
    }

    private static AssetService LoadAtlas(Device device)
    {
        var files = new MemoryFiles()
            .AddRgba("sprites/floor.png", 64, 64, Solid(64, 64, 255, 255, 255))
            .AddRgba("sprites/crate.png", 8, 4, Solid(8, 4, 255, 128, 0));
        var area = BakedSprites.Bake("{ \"preset\": \"pixel\", \"images\": [\"sprites/\"] }", TextureCompression.None, files);
        var assets = new AssetService(area);
        assets.RegisterLoader(new SpriteAtlasLoader(device));
        assets.RegisterLoader(new SpriteLoader());
        assets.Mount();
        assets.Load(BakedSprites.Everything);
        BakedSprites.Settle(assets);
        return assets;
    }

    private static byte[] Solid(int width, int height, byte r, byte g, byte b)
    {
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < width * height; i++)
        {
            pixels[i * 4] = r;
            pixels[(i * 4) + 1] = g;
            pixels[(i * 4) + 2] = b;
            pixels[(i * 4) + 3] = 255;
        }

        return pixels;
    }
}
