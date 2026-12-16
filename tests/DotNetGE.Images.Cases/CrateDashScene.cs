using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using CrateDash;
using CrateDash.Cases;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Content.Cases;
using DotNetGE.Graphics;
using DotNetGE.Graphics.Cases;
using DotNetGE.Gui;
using DotNetGE.Gui.Renderer;
using DotNetGE.Renderer2D;
using DotNetGE.Rhi;
using DotNetGE.Testing.Cases;
using DotNetGE.Transforms;
using TextureUsage = DotNetGE.Rhi.TextureUsage;

namespace DotNetGE.Images.Cases;

/// <summary>
/// A moment of a Crate Dash session: the Game as the Recording's bot has played it for <see cref="CrateDashScene.Tick"/> Frames on the headless layer's virtual clock, with what the picture is drawn
/// from (the <see cref="CrateDash.Visual"/>s and the Hero's score) read once, so a Case can look for each of them in the picture. It holds the Game open for the GUI to be drawn from its World.
/// </summary>
internal sealed class CrateDashMoment : IDisposable
{
    public CrateDashMoment(Rig rig)
    {
        Rig = rig;
        Visuals = rig.Host.Visuals();
        Hero = rig.World.Get<Hero>(rig.Host.FindHero());
    }

    public Rig Rig { get; }

    public CrateDashHost Host => Rig.Host;

    /// <summary>What there is to draw, in the order the Game keeps it.</summary>
    public List<Visual> Visuals { get; }

    /// <summary>The Hero's round clock and score.</summary>
    public Hero Hero { get; }

    /// <summary>The Hero's Visual.</summary>
    public Visual HeroVisual => Visuals.Find(v => v.Kind == VisualKind.Hero);

    public void Dispose() => Rig.Dispose();
}

/// <summary>
/// Crate Dash's picture (ADR 0010, ADR 0012, ADR 0015, ADR 0020): the real Game, played by the bot of the committed Recording for 250 Frames (five seconds) on the headless layer's virtual clock, drawn offline
/// through the RHI on the Vulkan Backend into a 440 by 280 sRGB target and read back. The world is one <see cref="SpriteRenderer"/> sprite for each <see cref="Visual"/> of the Game's World (a wall is a row
/// or column of one-unit brick tiles) from an atlas the Content Build bakes from <see cref="CrateDashArt"/>; the HUD is the Game's own GUI tree (its restart button and two bars, with a Lato label on the
/// button), laid out by the real layout pass, styled by the Game's GUI Service's built-in dark Theme and drawn by the <see cref="GuiRenderer"/> over the world.
/// </summary>
/// <remarks>
/// The camera shows 22 by 14 world units at 20 pixels to a unit, centred on x 0 and y 6, so the arena (x -11 to 11, y -1 to 11) fills the bottom 240 rows and the top 40 rows are the HUD's strip over the sky: a
/// world point (x, y) lands on column 220 + 20 x and row 260 - 20 y. Every sprite is placed with its centre on a whole pixel and drawn one image pixel to a screen pixel, so each edge falls on a pixel boundary
/// and the picture is the same on every rasterizer. The target is sRGB: the sprites' texels are decoded and re-encoded unchanged, and the Theme's colours (which the GUI shader writes as linear values) come out
/// through the sRGB transfer function, which the Cases' expected texels apply by hand.
/// </remarks>
internal sealed class CrateDashScene : Scene
{
    /// <summary>The Frame of the session the picture is taken at: the bot has collected crates and the round is about a sixth over, so the score bar and the clock bar both show something.</summary>
    public const int Tick = 250;

    /// <summary>Pixels to a world unit.</summary>
    public const int Ppu = CrateDashArt.PixelsPerUnit;

    /// <summary>The column of world x 0.</summary>
    public const int OriginColumn = 220;

    /// <summary>The row of world y 0, which is the ground's top edge.</summary>
    public const int GroundRow = 260;

    /// <summary>The camera's clear color as linear floats: a sky blue that the sRGB target stores as (63, 124, 188).</summary>
    public static readonly Vector4 Sky = new(0.05f, 0.2f, 0.5f, 1f);

    public CrateDashScene()
        : base("crate-dash", "(the sprite and GUI shaders)", 440, 280, new Rgba(63, 124, 188, 255))
    {
    }

    /// <summary>The column of world x, as a whole pixel (half a pixel rounds up).</summary>
    public static int ColumnOf(float x) => OriginColumn + (int)MathF.Floor((x * Ppu) + 0.5f);

    /// <summary>The row of world y, as a whole pixel (half a pixel rounds up in world y, so down in rows).</summary>
    public static int RowOf(float y) => GroundRow - (int)MathF.Floor((y * Ppu) + 0.5f);

    /// <summary>Plays the first <see cref="Tick"/> Frames of the Recording's session and returns the moment.</summary>
    public CrateDashMoment Play()
    {
        var rig = new Rig();
        try
        {
            Session.Run(rig.Host, rig.Layer, rig.Frame, Tick);
            return new CrateDashMoment(rig);
        }
        catch
        {
            rig.Dispose();
            throw;
        }
    }

    /// <inheritdoc />
    public override byte[] Render(ImageContext context)
    {
        using var moment = Play();
        return Render(context, moment);
    }

    /// <summary>Draws the moment: the world's sprites, then the HUD over them.</summary>
    public byte[] Render(ImageContext context, CrateDashMoment moment)
    {
        var device = context.Device;
        var assets = LoadAtlas(device);
        SpriteAsset Sprite(string name) =>
            assets.TryGet(BakedSprites.Sprite(name), out var asset) && asset is not null
                ? asset
                : throw new CaseAssertionException($"{Name}: the sprite '{name}' did not load: {assets.GetStatus(AssetId.FromPath(BakedSprites.AtlasPath, name)).Message}");
        var wall = Sprite("sprites/wall");
        var crate = Sprite("sprites/crate");
        var hero = Sprite("sprites/hero");

        var sprites = new List<SpriteCandidate>();
        ulong entity = 1;
        void Place(SpriteAsset asset, float x, float y, int sortLayer) =>
            sprites.Add(new SpriteCandidate(entity++, Matrix4x4.CreateTranslation(x, y, 0), asset, Vector4.One, sortLayer, 0, SpriteFlags.None, Ppu));

        foreach (var visual in moment.Visuals)
        {
            switch (visual.Kind)
            {
                case VisualKind.Wall:
                    // A wall is a block of one-unit tiles: the Visual's rectangle is a whole number of units on each side.
                    var columns = (int)MathF.Round(visual.HalfWidth * 2);
                    var rows = (int)MathF.Round(visual.HalfHeight * 2);
                    for (var j = 0; j < rows; j++)
                    {
                        for (var i = 0; i < columns; i++)
                        {
                            Place(wall, visual.X - visual.HalfWidth + 0.5f + i, visual.Y - visual.HalfHeight + 0.5f + j, 0);
                        }
                    }

                    break;
                case VisualKind.Crate:
                    Place(crate, (ColumnOf(visual.X) - OriginColumn) / (float)Ppu, (GroundRow - RowOf(visual.Y)) / (float)Ppu, 1);
                    break;
                default:
                    Place(hero, (ColumnOf(visual.X) - OriginColumn) / (float)Ppu, (GroundRow - RowOf(visual.Y)) / (float)Ppu, 2);
                    break;
            }
        }

        var spriteShader = new ShaderModuleDescriptor(ShaderFormat.SpirV, Shaders.SpirvOf("sprites", SpriteShader.Wgsl), "sprites");
        var guiShader = new ShaderModuleDescriptor(ShaderFormat.SpirV, Shaders.SpirvOf("gui", GuiShader.Wgsl), "gui");
        var fonts = new GuiFonts();
        fonts.Add(0, File.ReadAllBytes(Path.Combine(OracleCache.Require("font-lato-regular"), "Lato-Regular.ttf")));

        // The restart button's label is presentation, added here and not by the Game, so the World the Recording hashes is unchanged.
        var world = moment.Rig.World;
        world.Add(moment.Host.RestartButton, new GuiText { Text = world.Text.Create("Restart") });
        GuiLayoutPass.Compute(world, Width, Height);
        var commands = new List<GuiDrawCommand>();
        GuiDrawList.Build(world, moment.Host.Gui.Themes, 1f, commands);

        using var spriteRenderer = new SpriteRenderer(device, spriteShader, TextureFormat.Rgba8UnormSrgb);
        using var guiRenderer = new GuiRenderer(device, guiShader, TextureFormat.Rgba8UnormSrgb, fonts, 1 << 22);
        var target = device.CreateTexture(new TextureDescriptor((uint)Width, (uint)Height, TextureFormat.Rgba8UnormSrgb, TextureUsage.RenderAttachment | TextureUsage.CopySrc, Label: "crate dash scene"));

        var camera = Camera.Orthographic(7);
        camera.ClearColor = Sky;
        camera.LayerMask = 1u << 0;
        var cameraTransform = new WorldTransform { Matrix = Matrix4x4.CreateTranslation(0, 6, 0) };

        var encoder = device.CreateCommandEncoder("crate dash scene");
        var spriteStats = spriteRenderer.Record(encoder, new SpriteRenderTarget(target, (uint)Width, (uint)Height), [new SpriteCameraInput(camera, cameraTransform, 1)], sprites.ToArray());
        var guiStats = guiRenderer.Record(encoder, new GuiRenderTarget(target, (uint)Width, (uint)Height), commands.ToArray(), world, assets);
        encoder.Finish();
        device.Queue.Submit(encoder);
        Assert.True(spriteStats.Passes == 1 && spriteStats.Sprites == sprites.Count, $"{Name}: the sprite renderer drew {spriteStats} but should have made 1 pass over {sprites.Count} sprites");
        Assert.True(guiStats.MissingGlyphs == 0, $"{Name}: the GUI renderer drew {guiStats} but should have every glyph in its first frame");
        return ReadBack(device, target);
    }

    /// <summary>Bakes the Game's three images into a pixel-art atlas the way a Game's build does and loads it onto the Device.</summary>
    private static AssetService LoadAtlas(Device device)
    {
        var wall = CrateDashArt.Wall();
        var crate = CrateDashArt.Crate();
        var hero = CrateDashArt.Hero();
        var files = new MemoryFiles()
            .AddRgba("sprites/wall.png", wall.Width, wall.Height, wall.Rgba)
            .AddRgba("sprites/crate.png", crate.Width, crate.Height, crate.Rgba)
            .AddRgba("sprites/hero.png", hero.Width, hero.Height, hero.Rgba);
        var area = BakedSprites.Bake("{ \"preset\": \"pixel\", \"images\": [\"sprites/\"] }", TextureCompression.None, files);
        var assets = new AssetService(area);
        assets.RegisterLoader(new SpriteAtlasLoader(device));
        assets.RegisterLoader(new SpriteLoader());
        assets.Mount();
        assets.Load(BakedSprites.Everything);
        BakedSprites.Settle(assets);
        return assets;
    }
}
