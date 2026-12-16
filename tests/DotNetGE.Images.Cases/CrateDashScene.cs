using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using CrateDash;
using CrateDash.Cases;
using CrateDash.Presentation;
using DotNetGE.Content.Cases;
using DotNetGE.Graphics;
using DotNetGE.Gui;
using DotNetGE.Rhi;
using DotNetGE.Testing.Cases;
using TextureUsage = DotNetGE.Rhi.TextureUsage;

namespace DotNetGE.Images.Cases;

/// <summary>
/// A moment of a Crate Dash session: the Game as the Recording's bot has played it for <see cref="CrateDashScene.Tick"/> Frames on the headless layer's virtual clock, with what the picture is drawn
/// from (the <see cref="CrateDash.Visual"/>s and the Hero's score) read once, so a Case can look for each of them in the picture. It holds the Game open for the GUI to be drawn from its World, and the
/// <see cref="CrateDashEffects"/> that watched the session (a burst of sparks for each crate the bot collected).
/// </summary>
internal sealed class CrateDashMoment : IDisposable
{
    public CrateDashMoment(Rig rig, CrateDashEffects effects)
    {
        Rig = rig;
        Effects = effects;
        Visuals = rig.Host.Visuals();
        Hero = rig.World.Get<Hero>(rig.Host.FindHero());
    }

    public Rig Rig { get; }

    public CrateDashHost Host => Rig.Host;

    /// <summary>The Particles of the session as of this moment.</summary>
    public CrateDashEffects Effects { get; }

    /// <summary>What there is to draw, in the order the Game keeps it.</summary>
    public List<Visual> Visuals { get; }

    /// <summary>The Hero's round clock and score.</summary>
    public Hero Hero { get; }

    /// <summary>The Hero's Visual.</summary>
    public Visual HeroVisual => Visuals.Find(v => v.Kind == VisualKind.Hero);

    public void Dispose()
    {
        Effects.Dispose();
        Rig.Dispose();
    }
}

/// <summary>
/// Crate Dash's picture (ADR 0010, ADR 0012, ADR 0015, ADR 0020): the real Game, played by the bot of the committed Recording for <see cref="Tick"/> Frames on the headless layer's virtual clock, drawn
/// offline through the RHI on the Vulkan Backend into a 440 by 280 sRGB target and read back. The drawing is the <see cref="CrateDashPresenter"/> every Launcher uses (engine-v1-build/59): one
/// <see cref="DotNetGE.Renderer2D.SpriteRenderer"/> sprite for each <see cref="Visual"/> of the Game's World (a wall is a row or column of one-unit brick tiles) from the atlas the Content Build bakes from
/// <see cref="CrateDashArt"/>, the gold sparks of the <see cref="CrateDashEffects"/> over them, and the Game's own GUI tree (its restart button and two bars, with a Lato label on the button) laid out by the real
/// layout pass, styled by the Game's GUI Service's built-in dark Theme and drawn by the GUI Renderer over the world.
/// </summary>
/// <remarks>
/// The camera shows 22 by 14 world units at 20 pixels to a unit, centred on x 0 and y 6, so the arena (x -11 to 11, y -1 to 11) fills the bottom 240 rows and the top 40 rows are the HUD's strip over the sky: a
/// world point (x, y) lands on column 220 + 20 x and row 260 - 20 y. Every sprite is placed with its centre on a whole pixel and drawn one image pixel to a screen pixel, so each edge falls on a pixel boundary
/// and the picture is the same on every rasterizer. The target is sRGB: the sprites' texels are decoded and re-encoded unchanged, and the Theme's colours (which the GUI shader writes as linear values) come out
/// through the sRGB transfer function, which the Cases' expected texels apply by hand.
/// </remarks>
internal sealed class CrateDashScene : Scene
{
    /// <summary>
    /// The Frame of the session the picture is taken at: the bot has collected crates and the round is about a sixth over, so the score bar and the clock bar both show something, and it collected one at Frame
    /// 247, so the gold sparks of that burst (eleven Frames old, a fifth of a second) are mid-air round the Hero.
    /// </summary>
    public const int Tick = 258;

    /// <summary>Pixels to a world unit.</summary>
    public const int Ppu = CrateDashArt.PixelsPerUnit;

    /// <summary>The column of world x 0.</summary>
    public const int OriginColumn = 220;

    /// <summary>The row of world y 0, which is the ground's top edge.</summary>
    public const int GroundRow = 260;

    /// <summary>The camera's clear color as linear floats: a sky blue that the sRGB target stores as (63, 124, 188).</summary>
    public static readonly Vector4 Sky = CrateDashPresenter.Sky;

    public CrateDashScene()
        : base("crate-dash", "(the sprite, particle and GUI shaders)", 440, 280, new Rgba(63, 124, 188, 255))
    {
    }

    /// <summary>The column of world x, as a whole pixel (half a pixel rounds up).</summary>
    public static int ColumnOf(float x) => OriginColumn + (int)MathF.Floor((x * Ppu) + 0.5f);

    /// <summary>The row of world y, as a whole pixel (half a pixel rounds up in world y, so down in rows).</summary>
    public static int RowOf(float y) => GroundRow - (int)MathF.Floor((y * Ppu) + 0.5f);

    /// <summary>Plays the first <see cref="Tick"/> Frames of the Recording's session and returns the moment.</summary>
    public CrateDashMoment Play() => Play(Tick);

    /// <summary>Plays the first <paramref name="frames"/> Frames of the Recording's session, letting the Effects watch each, and returns the moment.</summary>
    public CrateDashMoment Play(int frames, bool encodedColors = false)
    {
        var rig = new Rig();
        var effects = new CrateDashEffects(keepHistory: true, encodedColors: encodedColors);
        try
        {
            long number = 0;
            Session.Run(rig.Host, rig.Layer, operation =>
            {
                rig.Frame(operation);
                effects.Observe(rig.Host);
                effects.Advance(1.0 / CrateDashHost.Hz, number++);
            }, frames);
            return new CrateDashMoment(rig, effects);
        }
        catch
        {
            effects.Dispose();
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

    /// <summary>Draws the moment through the Presenter every Launcher uses: the world's sprites, the sparks of the Effects, then the HUD over them.</summary>
    public byte[] Render(ImageContext context, CrateDashMoment moment) => Render(context, moment, TextureFormat.Rgba8UnormSrgb);

    /// <summary>Draws the moment into a target of <paramref name="format"/>: the golden's sRGB one, or one that does not encode like the surface a window presents to.</summary>
    public byte[] Render(ImageContext context, CrateDashMoment moment, TextureFormat format)
    {
        var device = context.Device;
        var content = CrateDashContent.Load(device, preEncode: !CrateDashColors.Encodes(format));
        var font = File.ReadAllBytes(Path.Combine(OracleCache.Require("font-lato-regular"), "Lato-Regular.ttf"));
        using var presenter = new CrateDashPresenter(device, format, content, moment.Effects, font);

        // The GPU pool is integrated a Frame at a time: replay the Frames the moment's bursts have been through (each in a Device Frame of its own) so the sparks are where a window that drew every Frame would have them.
        foreach (var emitters in moment.Effects.History)
        {
            var step = device.CreateCommandEncoder("crate dash sparks");
            presenter.Simulate(step, emitters);
            step.Finish();
            device.Queue.Submit(step);
            device.EndFrame();
        }

        GuiLayoutPass.Compute(moment.Rig.World, Width, Height);
        using var graphics = BeginFrame(device, format);
        var encoder = graphics.CreateCommandEncoder("crate dash scene");
        var stats = presenter.Record(encoder, graphics.Backbuffer, (uint)Width, (uint)Height, 1f, moment.Host);
        encoder.Finish();
        var expected = moment.Visuals.Sum(v => v.Kind == VisualKind.Wall ? (int)MathF.Round(v.HalfWidth * 2) * (int)MathF.Round(v.HalfHeight * 2) : 1);
        Assert.True(stats.Sprites == expected, $"{Name}: the presenter drew {stats.Sprites} sprites but the Game's Visuals need {expected}");
        Assert.True(stats.MissingGlyphs == 0, $"{Name}: the GUI renderer had {stats.MissingGlyphs} glyphs missing in its first frame");
        return ReadBack(graphics);
    }
}
