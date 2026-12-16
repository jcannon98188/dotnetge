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
/// The 2D Renderer's picture (ADR 0010, ADR 0020): real PNGs packed and baked into a pixel-art atlas by the Content Build, loaded by the sprite loaders onto the Vulkan Device, and drawn by
/// the <see cref="SpriteRenderer"/> with the sprite shader compiled by our own Shader Compiler, into a 128 by 64 sRGB target.
/// </summary>
/// <remarks>
/// Everything is placed so that its edges fall on whole pixels and a texel is two screen pixels, which keeps the picture the same on every rasterizer; the expected texels in the Cases are worked
/// out from the geometry below, not read from the picture.
/// The main camera is 8 world units tall over 64 pixels (8 pixels to a unit) and shows render layer 0; the images are 8 by 8 pixels at 4 pixels to a unit, so each is 2 by 2 units, 16 by 16 pixels.
/// <list type="bullet">
/// <item><description>Split, at (-4, 0), covers x 24 to 40 and y 24 to 40: its left half is red, its right half green.</description></item>
/// <item><description>Split again, at (4, 2.5) and mirrored: covers x 88 to 104 and y 4 to 20; its left half is green and its right half red.</description></item>
/// <item><description>White with a tint of half opacity, at (-3, 1.5) on sort layer 1: covers x 32 to 48 and y 12 to 28, over the blue background and over the top of the first Split's green half.</description></item>
/// <item><description>A second camera, on layers 1, over the bottom right quarter of the target (x 64 to 128, y 32 to 64, 4 pixels to a unit, no clear): magenta at (0, 0) covers x 92 to 100 and y 44 to 52; cyan at (0, 3.5) reaches above the viewport and must be cut at y 32.</description></item>
/// </list>
/// </remarks>
internal sealed class SpriteScene : Scene
{
    public const int PixelsPerUnit = 4;

    public SpriteScene()
        : base("sprites", "(the sprite shader)", 128, 64, new Rgba(0, 0, 255, 255))
    {
    }

    /// <summary>The clear color the main camera clears to, as linear floats: blue, which an sRGB target stores as (0, 0, 255).</summary>
    public static readonly Vector4 Clear = new(0, 0, 1, 1);

    /// <inheritdoc />
    public override byte[] Render(ImageContext context)
    {
        var device = context.Device;
        var assets = LoadAtlas(device);
        SpriteAsset Sprite(string name) =>
            assets.TryGet(BakedSprites.Sprite(name), out var asset) && asset is not null
                ? asset
                : throw new CaseAssertionException($"{Name}: the sprite '{name}' did not load: {assets.GetStatus(AssetId.FromPath(BakedSprites.AtlasPath, name)).Message}");

        var shader = new ShaderModuleDescriptor(ShaderFormat.SpirV, Shaders.SpirvOf("sprites", SpriteShader.Wgsl), "sprites");
        using var renderer = new SpriteRenderer(device, shader, TextureFormat.Rgba8UnormSrgb);
        var target = device.CreateTexture(new TextureDescriptor((uint)Width, (uint)Height, TextureFormat.Rgba8UnormSrgb, TextureUsage.RenderAttachment | TextureUsage.CopySrc, Label: "sprite scene"));

        var main = Camera.Orthographic(4);
        main.ClearColor = Clear;
        main.LayerMask = 1u << 0;
        var inset = Camera.Orthographic(4);
        inset.Order = 1;
        inset.Flags = CameraFlags.None;
        inset.LayerMask = 1u << 1;
        inset.ViewportX = 0.5f;
        inset.ViewportY = 0.5f;
        inset.ViewportWidth = 0.5f;
        inset.ViewportHeight = 0.5f;
        var identity = new WorldTransform { Matrix = Matrix4x4.Identity };

        var white = new Vector4(1, 1, 1, 1);
        var halfWhite = new Vector4(1, 1, 1, 0.5f);
        SpriteCandidate Place(ulong entity, string name, float x, float y, Vector4 tint, int sortLayer = 0, byte renderLayer = 0, SpriteFlags flags = SpriteFlags.None) =>
            new(entity, Matrix4x4.CreateTranslation(x, y, 0), Sprite(name), tint, sortLayer, renderLayer, flags, PixelsPerUnit);

        // Entities are listed out of drawing order on purpose: the sort layer has to put the translucent white over the split.
        SpriteCandidate[] sprites =
        [
            Place(1, "sprites/white", -3, 1.5f, halfWhite, sortLayer: 1),
            Place(2, "sprites/split", -4, 0, white),
            Place(3, "sprites/split", 4, 2.5f, white, flags: SpriteFlags.FlipX),
            Place(4, "sprites/magenta", 0, 0, white, renderLayer: 1),
            Place(5, "sprites/cyan", 0, 3.5f, white, renderLayer: 1),
        ];

        var encoder = device.CreateCommandEncoder("sprite scene");
        var stats = renderer.Record(encoder, new SpriteRenderTarget(target, (uint)Width, (uint)Height), [new SpriteCameraInput(inset, identity, 2), new SpriteCameraInput(main, identity, 1)], sprites);
        encoder.Finish();
        device.Queue.Submit(encoder);
        Assert.True(stats.Passes == 2 && stats.Sprites == 5, $"{Name}: the renderer drew {stats} but should have made 2 passes over 5 sprites");
        return ReadBack(device, target);
    }

    /// <summary>Bakes the scene's four images into a pixel-art atlas and loads it onto the Device; the GUI scene draws the split image from it too.</summary>
    internal static AssetService LoadAtlas(Device device)
    {
        var files = new MemoryFiles()
            .AddRgba("sprites/split.png", 8, 8, Split())
            .AddRgba("sprites/white.png", 8, 8, Solid(255, 255, 255))
            .AddRgba("sprites/magenta.png", 8, 8, Solid(255, 0, 255))
            .AddRgba("sprites/cyan.png", 8, 8, Solid(0, 255, 255));
        var area = BakedSprites.Bake("{ \"preset\": \"pixel\", \"images\": [\"sprites/\"] }", TextureCompression.None, files);
        var assets = new AssetService(area);
        assets.RegisterLoader(new SpriteAtlasLoader(device));
        assets.RegisterLoader(new SpriteLoader());
        assets.Mount();
        assets.Load(BakedSprites.Everything);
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
}
