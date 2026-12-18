using System;
using Stress2D;
using Stress2D.Cases;
using Stress2D.Presentation;
using DotNetGE.Rhi;

namespace DotNetGE.Images.Cases;

/// <summary>A moment of a stress demo session as the Cases look at it: the picture and what it was drawn from, read once.</summary>
/// <param name="Pixels">The picture, tightly packed Rgba8, the first row at the top.</param>
/// <param name="Counts">What the Game carried at the moment.</param>
/// <param name="Items">What the Game reported to draw, in the order it keeps it.</param>
/// <param name="Lines">The counter's four lines of text.</param>
/// <param name="FrameOver">Whether the counter said the frame time was over the budget.</param>
/// <param name="Outcome">What the counter said about the target.</param>
/// <param name="Stats">What the Presenter drew in the last Frame.</param>
/// <param name="Emitters">How many Particle Emitters were running.</param>
internal sealed record Stress2DPicture(byte[] Pixels, StressCounts Counts, DrawItem[] Items, string[] Lines, bool FrameOver, ReadoutOutcome Outcome, StressFrameStats Stats, int Emitters);

/// <summary>
/// The 2D stress demo's picture (ADR 0045, ADR 0020): the real Game, played on the headless layer's virtual clock for a number of Fixed Updates on the small ladder of the Cases (<see cref="StressLadder.Scripted"/>),
/// drawn through the <see cref="StressPresenter"/> every Launcher uses into a 640 by 360 sRGB target and read back. The Particles are advanced every Fixed Update, as a window that drew every Frame would have them, and the
/// last Frame is the one drawn; the counter reads the frame time that the Case gives it, not a clock, so the picture is the same on every run.
/// </summary>
/// <remarks>
/// The camera shows 18 world units from top to bottom, centred on the origin, at 20 pixels to a unit: a world point (x, y) lands on column 320 + 20 x and row 180 - 20 y. The counter's glyphs are 3 by 5 image pixels at 10 to
/// a unit, so each is a 2 by 2 block of target pixels, and its characters are 8 columns and its lines 14 rows apart from the top left at column 8, row 8: every glyph pixel falls on whole target pixels and the picture of the text
/// is the same on every rasterizer. The target is sRGB, so the colours the Cases expect are the sRGB encodings of the linear values the Presenter draws with, worked out by hand.
/// </remarks>
internal sealed class Stress2DScene : Scene
{
    /// <summary>The Fixed Updates played for the golden's moment: into the ladder's last step, which has settled, with two Emitters running and the pile landed.</summary>
    public const int Tick = 110;

    /// <summary>The Fixed Updates played for a moment with no Particles in it: into the ladder's first step, which has settled.</summary>
    public const int QuietTick = 30;

    /// <summary>The Fixed Updates after which the small ladder has run its last step to its end.</summary>
    public const int FinishedTick = 125;

    /// <summary>The frame time the counter reads for the golden's moment, in milliseconds: under the budget.</summary>
    public const double FrameMs = 12.3;

    /// <summary>A frame time over the 16.7 ms budget.</summary>
    public const double OverMs = 40.0;

    /// <summary>Pixels to a world unit.</summary>
    public const float Ppu = 20f;

    /// <summary>The column of world x 0.</summary>
    public const float OriginColumn = 320f;

    /// <summary>The row of world y 0.</summary>
    public const float OriginRow = 180f;

    /// <summary>The column of the counter's first character's left edge.</summary>
    public const int TextLeft = 8;

    /// <summary>The row of the counter's first line's top edge.</summary>
    public const int TextTop = 8;

    /// <summary>The distance from one character to the next, in target pixels.</summary>
    public const int Advance = 8;

    /// <summary>The distance from one line to the next, in target pixels.</summary>
    public const int LineHeight = 14;

    /// <summary>Target pixels to a pixel of a glyph.</summary>
    public const int GlyphScale = 2;

    // Colours worked out by hand through the sRGB transfer function (the Presenter draws with linear values the sRGB target encodes): c <= 0.0031308 ? 12.92 c : 1.055 c^(1/2.4) - 0.055, times 255.

    /// <summary>The camera's clear colour, linear (0.02, 0.02, 0.06): 38.7, 38.7 and 69.3.</summary>
    public static readonly Rgba Sky = new(39, 39, 69, 255);

    /// <summary>The counter's backing, black at alpha 0.65 over the sky, blended in linear light (0.35 of the sky: 0.007, 0.007, 0.021): 20.0, 20.0 and 39.8.</summary>
    public static readonly Rgba Backing = new(20, 20, 40, 255);

    /// <summary>
    /// The same backing on a target that does not encode (a window's surface): the sky is stored as it is written, 39, 39 and 69, and black at 0.65 leaves 0.35 of that, blended in the encoded values (0.35 of 39 and 69:
    /// 13.65, 13.65 and 24.15), so the panel is darker than the sRGB target's, where the blend is in linear light.
    /// </summary>
    public static readonly Rgba BackingUnorm = new(14, 14, 24, 255);

    /// <summary>A line of text with nothing to flag, linear (0.9, 0.95, 1): 243.4, 249.3 and 255.</summary>
    public static readonly Rgba Plain = new(243, 249, 255, 255);

    /// <summary>What is within the budget, linear (0.5, 1, 0.6): 187.5, 255 and 203.4.</summary>
    public static readonly Rgba Good = new(188, 255, 203, 255);

    /// <summary>What is over the budget, linear (1, 0.4, 0.35): 255, 169.6 and 159.7.</summary>
    public static readonly Rgba Bad = new(255, 170, 160, 255);

    /// <summary>A target the run did not reach, linear (1, 0.8, 0.3): 255, 231.1 and 148.9.</summary>
    public static readonly Rgba Amber = new(255, 231, 149, 255);

    /// <summary>The swarm's lit quarter, as <see cref="StressArt"/> draws it.</summary>
    public static readonly Rgba Lit = new(255, 215, 90, 255);

    /// <summary>The rest of a swarmer's diamond.</summary>
    public static readonly Rgba Blue = new(70, 170, 255, 255);

    public Stress2DScene()
        : base("stress-2d", "(the sprite and particle shaders)", 640, 360, Sky)
    {
    }

    /// <summary>The column of world x, as a float.</summary>
    public static float ColumnOf(float x) => OriginColumn + (x * Ppu);

    /// <summary>The row of world y, as a float.</summary>
    public static float RowOf(float y) => OriginRow - (y * Ppu);

    /// <inheritdoc />
    public override byte[] Render(ImageContext context) => Draw(context).Pixels;

    /// <summary>Plays <paramref name="frames"/> Fixed Updates and draws the last Frame, returning the picture with what it was drawn from.</summary>
    /// <param name="context">The Device to draw on.</param>
    /// <param name="frames">How many Fixed Updates to play.</param>
    /// <param name="frameMs">The frame time the counter is told every Frame took, in milliseconds.</param>
    /// <param name="format">The target's format: the golden's sRGB one, or a UNORM one like a window's surface.</param>
    public Stress2DPicture Draw(ImageContext context, int frames = Tick, double frameMs = FrameMs, TextureFormat format = TextureFormat.Rgba8UnormSrgb)
    {
        var device = context.Device;
        var encodes = StressColors.Encodes(format);
        using var rig = new Rig();
        using var effects = new StressEffects(encodedColors: !encodes);
        var host = rig.Host;
        var meter = new FrameBudget(host.Steps.Count, StressLadder.Target.BudgetMs);
        var readout = new StressReadout();
        var list = new DrawList();
        var counts = host.Counts();
        for (var tick = 0; tick < frames; tick++)
        {
            rig.StepQuietly();
            counts = host.Counts();
            meter.Observe(counts.Step, counts.Settled && !counts.Finished, frameMs);
            readout.Update(counts, meter, host.Steps, StressLadder.Target);
            effects.Run(counts.Particles / StressLadder.ParticlesPerEmitter);
            effects.Advance(1.0 / StressHost.Hz, tick);
        }

        host.Fill(list);
        var content = StressContent.Load(device, preEncode: !encodes);
        using var presenter = new StressPresenter(device, format, content, effects);
        using var graphics = BeginFrame(device, format);
        var encoder = graphics.CreateCommandEncoder("stress 2d scene");
        var stats = presenter.Record(encoder, graphics.Backbuffer, (uint)Width, (uint)Height, list, readout);
        encoder.Finish();
        var pixels = ReadBack(graphics);
        device.WaitIdle();
        var lines = new string[StressReadout.LineCount];
        for (var i = 0; i < lines.Length; i++)
        {
            lines[i] = readout.Line(i).ToString();
        }

        return new Stress2DPicture(pixels, counts, list.Items.ToArray(), lines, readout.FrameOver, readout.Outcome, stats, effects.Emitters);
    }
}
