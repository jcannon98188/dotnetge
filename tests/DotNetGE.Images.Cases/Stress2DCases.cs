using System;
using DotNetGE.Rhi;
using DotNetGE.Testing.Cases;
using Stress2D;
using Stress2D.Cases;
using Stress2D.Presentation;

namespace DotNetGE.Images.Cases;

/// <summary>
/// The 2D stress demo's picture (ADR 0044, ADR 0020), drawn offline through the RHI on the Vulkan Backend and read back: the whole frame against a golden the Vulkan reference Backend made, and the things the frame is
/// about against texels worked out from the Game's own state and the geometry in <see cref="Stress2DScene"/>. The Game is the real one, on the small ladder of the Cases; where a swarmer or a ball is, is whatever the rules
/// and the physics made of it, so the expected texels are placed from the <see cref="DrawItem"/>s the Game reports, by the documented rule that world point (x, y) lands on column 320 + 20 x and row 180 - 20 y. The
/// counter's text is checked glyph pixel by glyph pixel, from the lines the Game's own <see cref="StressReadout"/> wrote and the font's own pixels.
/// </summary>
public static class Stress2DCases
{
    // Particles are drawn only in a step that has Emitters: the first step of the small ladder has none, so a picture of it holds the swarm, the pile and the counter and nothing else.
    private const int Quiet = Stress2DScene.QuietTick;

    // A moment just into the second step, where the first step has been held to its end and the meter has judged it.
    private const int Broken = 50;

    // The counter's panel in target pixels, with a margin: a probe inside it is over the backing.
    private const int PanelRight = 380;
    private const int PanelBottom = 70;

    [Case(ImageCapabilities.Vulkan)]
    public static void The_stress_2D_frame_matches_its_golden()
    {
        using var context = ImageContext.Open();
        var pixels = Scenes.Stress2D.Render(context);

        Goldens.AssertMatches(Scenes.Stress2D, pixels, context, ImageTolerances.Load());
    }

    /// <summary>
    /// The two moments are the Game on the ladder, not an idle World: the first has the first step's 40 sprites and 6 bodies and no Particles, the golden's has the last step's 300 sprites, 4,096 Particles (two Emitters) and 24
    /// bodies, settled and not yet finished. A Case that found the Game empty would be probing an empty picture.
    /// </summary>
    [Case]
    public static void The_moments_drawn_are_the_Game_on_the_ladder()
    {
        using var quiet = new Rig();
        quiet.StepQuietly(Quiet);
        var first = quiet.Host.Counts();
        Assert.Equal(0, first.Step);
        Assert.Equal(40, first.Sprites);
        Assert.Equal(0, first.Particles);
        Assert.Equal(6, first.Bodies);
        Assert.True(first.Settled && !first.Finished, "the first step has settled and the ladder is not done");

        using var golden = new Rig();
        golden.StepQuietly(Stress2DScene.Tick);
        var last = golden.Host.Counts();
        Assert.Equal(2, last.Step);
        Assert.Equal(300, last.Sprites);
        Assert.Equal(4_096, last.Particles);
        Assert.Equal(24, last.Bodies);
        Assert.True(last.Settled && !last.Finished, "the last step has settled and the ladder is not done");
    }

    /// <summary>
    /// The counter is the Game's own text in the font's own pixels: each character of the four lines is a 3 by 5 glyph of 2 by 2 texel blocks from column 8 + 8 c and row 8 + 14 line, a lit glyph pixel in the line's ink
    /// (the plain white-blue of a line with nothing to flag, the green of a frame time inside the budget) and an unlit one the dark backing the panel lays over the sky. Blocks near a sprite, which would show through the
    /// backing, are left out. The words are the ones the Game wrote for what the Game carried.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void The_counter_shows_the_Games_counts_in_its_glyphs()
    {
        using var context = ImageContext.Open();
        var scene = Scenes.Stress2D;
        var picture = scene.Draw(context, Quiet);
        var tolerance = ImageTolerances.Load()["stress-2d-probe"];

        Assert.Equal("SPRITES 40  PARTICLES 0  BODIES 6", picture.Lines[0]);
        Assert.Equal("FRAME 12.3 MS  BUDGET 16.7 MS  OK", picture.Lines[1]);
        Assert.Equal("STEP 1/3  HOLDING", picture.Lines[2]);
        Assert.Equal(string.Empty, picture.Lines[3]);
        Assert.True(!picture.FrameOver, "12.3 ms is inside the 16.7 ms budget");
        Assert.True(picture.Outcome == ReadoutOutcome.None, "the ladder is not done, so the counter says nothing of the target");

        var (lit, unlit) = ProbeCounter(picture, scene, [Stress2DScene.Plain, Stress2DScene.Good, Stress2DScene.Plain, Stress2DScene.Plain], tolerance);
        Assert.True(lit >= 150, "stress-2d: at least 150 lit glyph pixels were probed, but " + lit + " were");
        Assert.True(unlit >= 150, "stress-2d: at least 150 unlit glyph pixels were probed, but " + unlit + " were");
        var glyphs = 0;
        foreach (var line in picture.Lines)
        {
            foreach (var c in line)
            {
                if (c != ' ')
                {
                    glyphs++;
                }
            }
        }

        Assert.Equal(glyphs, picture.Stats.Glyphs);
        Assert.Equal(picture.Items.Length + 1 + glyphs, picture.Stats.Sprites);
    }

    /// <summary>
    /// The counter says what it means in colour: a frame time over the budget turns its line the red of "over", and a ladder that finished without reaching the target turns the last line amber, with the step the budget broke
    /// at on the third line. The frame time is the one the Case gives it (40 ms against 16.7), so the colours do not depend on a machine.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void A_broken_budget_and_a_missed_target_are_coloured_to_say_so()
    {
        using var context = ImageContext.Open();
        var scene = Scenes.Stress2D;
        var tolerance = ImageTolerances.Load()["stress-2d-probe"];

        // The meter judges a step once the step has been held to its end, so the break is on the counter from the second step on: 40 Fixed Updates of the first step have passed by tick 50.
        var over = scene.Draw(context, Broken, Stress2DScene.OverMs);
        Assert.Equal("FRAME 40.0 MS  BUDGET 16.7 MS  OVER", over.Lines[1]);
        Assert.True(over.FrameOver, "40 ms is over the 16.7 ms budget");
        Assert.True(over.Lines[2].Contains("BROKE AT 40 SPRITES", StringComparison.Ordinal), "the budget broke on the first step: " + over.Lines[2]);
        var overLit = ProbeLine(over, scene, 0, Stress2DScene.Plain, tolerance) + ProbeLine(over, scene, 1, Stress2DScene.Bad, tolerance) + ProbeLine(over, scene, 2, Stress2DScene.Plain, tolerance);
        Assert.True(overLit >= 150, "stress-2d: at least 150 lit glyph pixels were probed in the over-budget picture, but " + overLit + " were");

        var finished = scene.Draw(context, Stress2DScene.FinishedTick);
        Assert.True(finished.Counts.Finished, "the ladder is done " + Stress2DScene.FinishedTick + " Fixed Updates in");
        Assert.True(finished.Outcome == ReadoutOutcome.NotReached, "the small ladder never carries the 50,000 sprite target: " + finished.Outcome);
        Assert.True(finished.Lines[3].EndsWith("NOT REACHED", StringComparison.Ordinal), "the last line says the target was not reached: " + finished.Lines[3]);
        var amber = ProbeLine(finished, scene, 3, Stress2DScene.Amber, tolerance);
        Assert.True(amber >= 50, "stress-2d: at least 50 lit glyph pixels of the last line were probed amber, but " + amber + " were");
    }

    /// <summary>
    /// The swarm is drawn where the Game says it is: each swarmer is an 8 by 8 diamond at 32 pixels to a unit, so 5 texels across, with one quarter gold and the rest blue, which leaves the texel its centre falls in blue
    /// or gold; each ball is 8 texels across and draws something that is not the sky. Everywhere no sprite is, under the margin of a sprite's reach, is the camera's sky. Items under the counter's panel are left out.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void The_swarm_and_the_pile_are_drawn_where_the_Game_says_they_are()
    {
        using var context = ImageContext.Open();
        var scene = Scenes.Stress2D;
        var picture = scene.Draw(context, Quiet);
        var tolerance = ImageTolerances.Load()["stress-2d-probe"];

        var swarmers = 0;
        var balls = 0;
        foreach (var item in picture.Items)
        {
            var column = Stress2DScene.ColumnOf(item.X);
            var row = Stress2DScene.RowOf(item.Y);
            if (column < 12 || column > scene.Width - 12 || row < 12 || row > scene.Height - 12 || InPanel(column, row, 12))
            {
                continue;
            }

            // A swarmer's middle is its own colour only when nothing else is drawn over it.
            if (item.Kind != DrawKind.Swarmer || !Alone(picture, item, 12))
            {
                continue;
            }

            var texel = Probe.At(picture.Pixels, scene, (int)Math.Floor(column), (int)Math.Floor(row));
            var blue = Near(texel, Stress2DScene.Blue, tolerance);
            var lit = Near(texel, Stress2DScene.Lit, tolerance);
            Assert.True(blue || lit, "stress-2d: the swarmer at (" + column + ", " + row + ") should be blue " + Stress2DScene.Blue + " or gold " + Stress2DScene.Lit + " at its centre but is " + texel);
            swarmers++;
        }

        // The balls have landed in a pile by the golden's moment. A ball has an opaque middle, so whatever lies over it (another ball, a Particle), the middle is not the sky.
        var pile = scene.Draw(context);
        foreach (var item in pile.Items)
        {
            var column = Stress2DScene.ColumnOf(item.X);
            var row = Stress2DScene.RowOf(item.Y);
            if (item.Kind != DrawKind.Ball || column < 4 || column > scene.Width - 4 || row < 4 || row >= scene.Height || InPanel(column, row, 4))
            {
                continue;
            }

            var texel = Probe.At(pile.Pixels, scene, (int)Math.Floor(column), (int)Math.Floor(row));
            Assert.True(!Near(texel, Stress2DScene.Sky, 20), "stress-2d: the ball at (" + column + ", " + row + ") should not be the sky at its centre but is " + texel);
            balls++;
        }

        Assert.True(swarmers >= 10, "stress-2d: at least ten swarmers stand clear of the others and the counter, but " + swarmers + " do");
        Assert.True(balls >= 5, "stress-2d: at least five balls of the pile are clear of the counter and the edges, but " + balls + " are");

        var skies = 0;
        for (var y = PanelBottom; y < scene.Height; y += 7)
        {
            for (var x = 3; x < scene.Width; x += 7)
            {
                if (!Clear(picture, x, y, 12))
                {
                    continue;
                }

                Probe.Near(picture.Pixels, scene, x, y, Stress2DScene.Sky, tolerance, "nothing is near, so it is the camera's sky");
                skies++;
            }
        }

        Assert.True(skies >= 200, "stress-2d: at least 200 texels clear of every sprite were probed for sky, but " + skies + " were");
    }

    /// <summary>
    /// The Particles come with the Emitters of the step: the first step has none and the picture of it has no Particle draw and no texel of open sky (outside the counter, clear of every sprite) lit by one; the last step has
    /// two Emitters of 2,048 Particles each, drawn over the world with additive blending, so that open sky has a good many texels brighter than the sky it clears to.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void Particles_are_drawn_over_the_world_when_a_step_has_Emitters()
    {
        using var context = ImageContext.Open();
        var scene = Scenes.Stress2D;
        var quiet = scene.Draw(context, Quiet);
        var busy = scene.Draw(context);

        Assert.Equal(0, quiet.Emitters);
        Assert.Equal(0, quiet.Stats.ParticleDraws);
        Assert.Equal(2, busy.Emitters);
        Assert.True(busy.Stats.ParticleDraws > 0, "stress-2d: the Particles of two Emitters are drawn");

        var before = CountLit(quiet, scene);
        var after = CountLit(busy, scene);
        Assert.Equal(0, before);
        Assert.True(after >= 100, "stress-2d: at least 100 texels of open sky are lit by Particles with two Emitters running, but " + after + " are");
    }

    /// <summary>
    /// The surface a window presents to is a UNORM format that stores what the shaders write as it is (every Backend's <c>Bgra8Unorm</c>), not the sRGB target of the golden. The picture drawn for it has the colours the
    /// golden has: the sky, the counter's ink and the swarm are the same texels (within the probe tolerance), where drawn for an sRGB target as it was they would come out dark. The panel's backing is not: black at 0.65 over the sky is
    /// blended in the stored values here and in linear light there, so it is <see cref="Stress2DScene.BackingUnorm"/> and not <see cref="Stress2DScene.Backing"/>.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void A_target_that_does_not_encode_gets_the_same_colours_as_the_sRGB_one()
    {
        using var context = ImageContext.Open();
        var scene = Scenes.Stress2D;
        var picture = scene.Draw(context, Quiet, format: TextureFormat.Rgba8Unorm);
        var tolerance = ImageTolerances.Load()["stress-2d-probe"];

        var (lit, unlit) = ProbeCounter(picture, scene, [Stress2DScene.Plain, Stress2DScene.Good, Stress2DScene.Plain, Stress2DScene.Plain], tolerance, Stress2DScene.BackingUnorm);
        Assert.True(lit >= 150 && unlit >= 150, "stress-2d: the counter's pixels were probed, " + lit + " lit and " + unlit + " unlit");

        var swarmers = 0;
        foreach (var item in picture.Items)
        {
            var column = Stress2DScene.ColumnOf(item.X);
            var row = Stress2DScene.RowOf(item.Y);
            if (item.Kind != DrawKind.Swarmer || column < 12 || column > scene.Width - 12 || row < 12 || row > scene.Height - 12 || InPanel(column, row, 12) || !Alone(picture, item, 12))
            {
                continue;
            }

            var texel = Probe.At(picture.Pixels, scene, (int)Math.Floor(column), (int)Math.Floor(row));
            Assert.True(Near(texel, Stress2DScene.Blue, tolerance) || Near(texel, Stress2DScene.Lit, tolerance), "stress-2d: the swarmer at (" + column + ", " + row + ") keeps its colour on a target that does not encode but is " + texel);
            swarmers++;
        }

        Assert.True(swarmers >= 10, "stress-2d: at least ten swarmers were probed, but " + swarmers + " were");
        var skies = 0;
        for (var y = PanelBottom; y < scene.Height; y += 11)
        {
            for (var x = 3; x < scene.Width; x += 11)
            {
                if (Clear(picture, x, y, 12))
                {
                    Probe.Near(picture.Pixels, scene, x, y, Stress2DScene.Sky, tolerance, "the camera's sky on a target that does not encode");
                    skies++;
                }
            }
        }

        Assert.True(skies >= 100, "stress-2d: at least 100 sky texels were probed, but " + skies + " were");
    }

    /// <summary>Probes every glyph pixel of every line that no sprite is near: a lit pixel is the line's ink, an unlit one the backing. Returns how many of each were probed.</summary>
    private static (int Lit, int Unlit) ProbeCounter(Stress2DPicture picture, Scene scene, Rgba[] ink, double tolerance, Rgba? backing = null)
    {
        var unlitColour = backing ?? Stress2DScene.Backing;
        var lit = 0;
        var unlit = 0;
        for (var line = 0; line < picture.Lines.Length; line++)
        {
            var text = picture.Lines[line];
            for (var column = 0; column < text.Length; column++)
            {
                var index = StressFont.IndexOf(text[column]);
                Assert.True(index >= 0, "stress-2d: the font draws '" + text[column] + "'");
                for (var gy = 0; gy < StressFont.GlyphHeight; gy++)
                {
                    for (var gx = 0; gx < StressFont.GlyphWidth; gx++)
                    {
                        var x = Stress2DScene.TextLeft + (Stress2DScene.Advance * column) + (Stress2DScene.GlyphScale * gx);
                        var y = Stress2DScene.TextTop + (Stress2DScene.LineHeight * line) + (Stress2DScene.GlyphScale * gy);
                        if (!Clear(picture, x + 1, y + 1, 10))
                        {
                            continue;
                        }

                        var isLit = StressFont.Pixel(index, gx, gy);
                        var expected = isLit ? ink[line] : unlitColour;
                        var what = (isLit ? "the lit" : "the unlit") + " pixel (" + gx + ", " + gy + ") of '" + text[column] + "' at column " + column + " of line " + line;
                        Probe.Near(picture.Pixels, scene, x, y, expected, tolerance, what);
                        Probe.Near(picture.Pixels, scene, x + 1, y, expected, tolerance, what);
                        Probe.Near(picture.Pixels, scene, x, y + 1, expected, tolerance, what);
                        Probe.Near(picture.Pixels, scene, x + 1, y + 1, expected, tolerance, what);
                        if (isLit)
                        {
                            lit++;
                        }
                        else
                        {
                            unlit++;
                        }
                    }
                }
            }
        }

        return (lit, unlit);
    }

    /// <summary>Probes the lit glyph pixels of one line that no sprite is near against <paramref name="ink"/> and returns how many there were.</summary>
    private static int ProbeLine(Stress2DPicture picture, Scene scene, int line, Rgba ink, double tolerance)
    {
        var count = 0;
        var text = picture.Lines[line];
        for (var column = 0; column < text.Length; column++)
        {
            var index = StressFont.IndexOf(text[column]);
            for (var gy = 0; gy < StressFont.GlyphHeight; gy++)
            {
                for (var gx = 0; gx < StressFont.GlyphWidth; gx++)
                {
                    var x = Stress2DScene.TextLeft + (Stress2DScene.Advance * column) + (Stress2DScene.GlyphScale * gx);
                    var y = Stress2DScene.TextTop + (Stress2DScene.LineHeight * line) + (Stress2DScene.GlyphScale * gy);
                    if (index >= 0 && StressFont.Pixel(index, gx, gy) && Clear(picture, x + 1, y + 1, 10))
                    {
                        Probe.Near(picture.Pixels, scene, x, y, ink, tolerance, "a lit pixel of '" + text[column] + "' at column " + column + " of line " + line);
                        count++;
                    }
                }
            }
        }

        return count;
    }

    /// <summary>Counts the texels outside the counter and clear of every sprite that are brighter than the sky in some channel: Particles lit them.</summary>
    private static int CountLit(Stress2DPicture picture, Scene scene)
    {
        var count = 0;
        for (var y = 0; y < scene.Height; y++)
        {
            for (var x = 0; x < scene.Width; x++)
            {
                if (InPanel(x, y, 2) || !Clear(picture, x, y, 10))
                {
                    continue;
                }

                var texel = Probe.At(picture.Pixels, scene, x, y);
                if (texel.R > Stress2DScene.Sky.R + 8 || texel.G > Stress2DScene.Sky.G + 8 || texel.B > Stress2DScene.Sky.B + 8)
                {
                    count++;
                }
            }
        }

        return count;
    }

    private static bool Near(Rgba actual, Rgba expected, double tolerance) =>
        Math.Abs(actual.R - expected.R) <= tolerance && Math.Abs(actual.G - expected.G) <= tolerance && Math.Abs(actual.B - expected.B) <= tolerance;

    private static bool InPanel(float column, float row, float margin) => column < PanelRight + margin && row < PanelBottom + margin;

    /// <summary>True when no sprite of the world reaches within <paramref name="margin"/> texels of (<paramref name="x"/>, <paramref name="y"/>).</summary>
    private static bool Clear(Stress2DPicture picture, float x, float y, float margin)
    {
        foreach (var item in picture.Items)
        {
            if (Math.Abs(Stress2DScene.ColumnOf(item.X) - x) <= margin && Math.Abs(Stress2DScene.RowOf(item.Y) - y) <= margin)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>True when no other item of the picture reaches within <paramref name="margin"/> texels of <paramref name="of"/>.</summary>
    private static bool Alone(Stress2DPicture picture, DrawItem of, float margin)
    {
        var column = Stress2DScene.ColumnOf(of.X);
        var row = Stress2DScene.RowOf(of.Y);
        var seen = 0;
        foreach (var item in picture.Items)
        {
            if (Math.Abs(Stress2DScene.ColumnOf(item.X) - column) <= margin && Math.Abs(Stress2DScene.RowOf(item.Y) - row) <= margin)
            {
                seen++;
            }
        }

        return seen == 1;
    }
}
