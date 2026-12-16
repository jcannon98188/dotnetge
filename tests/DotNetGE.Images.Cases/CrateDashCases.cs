using System;
using System.Collections.Generic;
using CrateDash;
using DotNetGE.Rhi;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Images.Cases;

/// <summary>
/// The sample game's picture (ADR 0010, ADR 0012, ADR 0015, ADR 0020), drawn offline through the RHI on the Vulkan Backend and read back: the whole frame against a golden the Vulkan reference Backend made,
/// and the things the frame is about against texels worked out from the Game's own state and the geometry in <see cref="CrateDashScene"/>. The Game is the real one, played by the bot of the committed
/// Recording; where the Hero and the crates are is whatever the physics made of it, so the expected texels are placed from the <see cref="CrateDash.Visual"/>s the Game reports, by the documented rule that world point
/// (x, y) lands on column 220 + 20 x and row 260 - 20 y.
/// </summary>
public static class CrateDashCases
{
    // The art, as CrateDashArt draws it (the literals are the colours the art is made of).
    private static readonly Rgba Brick = new(150, 84, 52, 255);
    private static readonly Rgba Mortar = new(84, 48, 32, 255);
    private static readonly Rgba CrateEdge = new(110, 66, 20, 255);
    private static readonly Rgba CrateBrace = new(166, 104, 40, 255);
    private static readonly Rgba CratePlank = new(214, 150, 64, 255);
    private static readonly Rgba Cap = new(230, 50, 50, 255);
    private static readonly Rgba Face = new(250, 214, 170, 255);
    private static readonly Rgba Eye = new(20, 20, 20, 255);
    private static readonly Rgba Body = new(50, 110, 220, 255);
    private static readonly Rgba Gap = new(20, 30, 70, 255);

    // Colours worked out by hand through the sRGB transfer function (the Theme's and the camera's are linear values the sRGB target encodes): c <= 0.0031308 ? 12.92 c : 1.055 c^(1/2.4) - 0.055, times 255.
    // The camera clears to linear (0.05, 0.2, 0.5): 63.2, 123.6 and 187.5.
    private static readonly Rgba Sky = new(63, 124, 188, 255);

    // The dark Theme's raised colour, linear (0.20, 0.22, 0.28): 123.6, 129.1 and 144.3. It is the background of the button and of both bars.
    private static readonly Rgba Raised = new(124, 129, 144, 255);

    // The Theme's edge colour, linear (0.36, 0.40, 0.50): 161.7, 169.6 and 187.5. The 1 unit border of the button and the bars.
    private static readonly Rgba Edge = new(162, 170, 188, 255);

    // The Theme's accent, linear (0.25, 0.55, 0.95): 137.0, 195.7 and 249.3. The fill of a bar.
    private static readonly Rgba Accent = new(137, 196, 249, 255);

    private const int Hud = 40;

    [Case(ImageCapabilities.Vulkan)]
    public static void The_Crate_Dash_frame_matches_its_golden()
    {
        using var context = ImageContext.Open();
        var pixels = Scenes.CrateDash.Render(context);

        Goldens.AssertMatches(Scenes.CrateDash, pixels, context, ImageTolerances.Load());
    }

    /// <summary>
    /// The moment is the Game mid-round: the bot has collected crates (so there is a score), the clock has run, and crates are in the arena. A Case that finds the Game idle would be probing an empty picture.
    /// </summary>
    [Case]
    public static void The_moment_drawn_is_the_Game_mid_round()
    {
        using var moment = Scenes.CrateDash.Play();

        Assert.True(moment.Hero.Collected > 0, "the bot has collected crates by Frame " + CrateDashScene.Tick + ": " + moment.Hero.Collected);
        Assert.True(moment.Hero.Ticks >= CrateDashScene.Tick - 2 && moment.Hero.Ticks <= CrateDashScene.Tick, "the round clock is at the Frame: " + moment.Hero.Ticks);
        Assert.True(moment.Visuals.FindAll(v => v.Kind == VisualKind.Crate).Count >= 2, "crates are in the arena");
        Assert.Equal(3, moment.Visuals.FindAll(v => v.Kind == VisualKind.Wall).Count);
    }

    /// <summary>
    /// The camera clears to the sky; the ground is a row of 22 brick tiles from column 0, each 20 by 20 pixels with mortar on its top row and its left column and, in the lower course, a half-brick shift at column 10;
    /// the walls are columns of the same tile at x -11 to -10 (columns 0 to 20) and 10 to 11 (columns 420 to 440), up to y 11 (row 40) where the HUD's strip begins. The tile's pixel (lx, ly) is mortar when ly is
    /// 0 or 10, or lx is 0 (upper course) or 10 (lower course).
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void The_arena_is_drawn_as_brick_tiles_on_a_sky()
    {
        using var context = ImageContext.Open();
        using var moment = Scenes.CrateDash.Play();
        var pixels = Scenes.CrateDash.Render(context, moment);
        var scene = Scenes.CrateDash;
        var tolerance = ImageTolerances.Load()["crate-dash-probe"];

        Probe.Near(pixels, scene, 430, 20, Sky, tolerance, "the sky right of the HUD's strip, above the right wall");
        Probe.Near(pixels, scene, 105, 265, Brick, tolerance, "a ground tile's brick, local (5, 5) of the tile at column 100");
        Probe.Near(pixels, scene, 100, 262, Mortar, tolerance, "the tile's left mortar column, local (0, 2)");
        Probe.Near(pixels, scene, 105, 260, Mortar, tolerance, "the ground's top row is mortar and its first row, y 0 at row 260");
        Probe.Near(pixels, scene, 105, 270, Mortar, tolerance, "the mortar between the two courses, local row 10");
        Probe.Near(pixels, scene, 110, 274, Mortar, tolerance, "the lower course's joint, local (10, 14)");
        Probe.Near(pixels, scene, 105, 274, Brick, tolerance, "the lower course's brick, local (5, 14)");
        Probe.Near(pixels, scene, 5, 105, Brick, tolerance, "the left wall's brick: local (5, 5) of the tile whose top is row 100");
        Probe.Near(pixels, scene, 0, 105, Mortar, tolerance, "the left wall's mortar column, column 0");
        Probe.Near(pixels, scene, 425, 105, Brick, tolerance, "the right wall's brick");
        Probe.Near(pixels, scene, 420, 105, Mortar, tolerance, "the right wall begins at column 420 (x 10)");
        Probe.Near(pixels, scene, 419, 105, Sky, tolerance, "just inside the arena, left of the right wall: sky or a crate, and none is there");
        Probe.Near(pixels, scene, 5, 40, Mortar, tolerance, "the walls stop at row 40 (y 11): the first row of the top tile is mortar");
        Probe.Near(pixels, scene, 5, 259, Brick, tolerance, "the left wall meets the ground at row 260 (y 0): brick above the ground's mortar");
    }

    /// <summary>
    /// The Hero's image is 16 by 20 pixels centred on its Visual, snapped to a whole pixel: a red cap in the top five rows, a face from row 5 with two-pixel eyes at columns 4 and 5 and 10 and 11 in rows 7 and
    /// 8, a blue body from row 11, and a dark gap between the legs at columns 7 and 8 from row 16.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void The_Hero_is_drawn_where_the_Game_says_it_is()
    {
        using var context = ImageContext.Open();
        using var moment = Scenes.CrateDash.Play();
        var pixels = Scenes.CrateDash.Render(context, moment);
        var scene = Scenes.CrateDash;
        var tolerance = ImageTolerances.Load()["crate-dash-probe"];
        var hero = moment.HeroVisual;
        var left = ColumnOf(hero.X) - 8;
        var top = RowOf(hero.Y) - 10;

        Probe.Near(pixels, scene, left + 8, top + 2, Cap, tolerance, "the cap");
        Probe.Near(pixels, scene, left + 8, top + 8, Face, tolerance, "the face between the eyes");
        Probe.Near(pixels, scene, left + 4, top + 7, Eye, tolerance, "the left eye");
        Probe.Near(pixels, scene, left + 11, top + 8, Eye, tolerance, "the right eye");
        Probe.Near(pixels, scene, left + 2, top + 13, Body, tolerance, "the body");
        Probe.Near(pixels, scene, left + 13, top + 19, Body, tolerance, "the right leg");
        Probe.Near(pixels, scene, left + 7, top + 17, Gap, tolerance, "the gap between the legs");
        Probe.Near(pixels, scene, left, top, Cap, tolerance, "the cap's top left corner pixel");
        Probe.Near(pixels, scene, left + 15, top + 19, Body, tolerance, "the body's bottom right corner pixel");
    }

    /// <summary>
    /// Each crate is 12 by 12 pixels centred on its Visual: a dark edge round the outside, braces along both diagonals, planks between. Only a crate no other sprite touches is probed, because a crate on a crate
    /// is drawn over by its neighbour; there are at least two such crates in the moment.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void Crates_are_drawn_where_the_Game_says_they_are()
    {
        using var context = ImageContext.Open();
        using var moment = Scenes.CrateDash.Play();
        var pixels = Scenes.CrateDash.Render(context, moment);
        var scene = Scenes.CrateDash;
        var tolerance = ImageTolerances.Load()["crate-dash-probe"];

        var rects = new List<(int Left, int Top, int Width, int Height, bool IsCrate)>();
        foreach (var visual in moment.Visuals)
        {
            if (visual.Kind == VisualKind.Crate)
            {
                rects.Add((ColumnOf(visual.X) - 6, RowOf(visual.Y) - 6, 12, 12, true));
            }
            else if (visual.Kind == VisualKind.Hero)
            {
                rects.Add((ColumnOf(visual.X) - 8, RowOf(visual.Y) - 10, 16, 20, false));
            }
        }

        var probed = 0;
        for (var i = 0; i < rects.Count; i++)
        {
            var (left, top, _, _, isCrate) = rects[i];
            if (!isCrate || Touches(rects, i))
            {
                continue;
            }

            Probe.Near(pixels, scene, left, top, CrateEdge, tolerance, "the crate's top left corner pixel, the edge");
            Probe.Near(pixels, scene, left + 11, top + 11, CrateEdge, tolerance, "the crate's bottom right corner pixel");
            Probe.Near(pixels, scene, left + 3, top + 3, CrateBrace, tolerance, "the brace along the main diagonal, local (3, 3)");
            Probe.Near(pixels, scene, left + 8, top + 3, CrateBrace, tolerance, "the brace along the other diagonal, local (8, 3)");
            Probe.Near(pixels, scene, left + 3, top + 6, CratePlank, tolerance, "a plank, local (3, 6)");
            probed++;
        }

        Assert.True(probed >= 2, "at least two crates stand clear of every other sprite, but " + probed + " do");
    }

    /// <summary>
    /// The HUD is the Game's own tree: a root 420 by 40 at the top left holding the restart button (columns 0 to 100), the score bar (100 to 260) and the clock bar (260 to 420). The dark Theme gives each a raised
    /// background and a 1 unit edge; a bar's accent fill runs inside the edge from its left, by the fraction its value is of its maximum (the score of 300, the round clock of 1500 Fixed Updates). The fill's end is
    /// worked out from the Hero's score and clock, which the Game reports.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void The_HUD_shows_the_score_and_the_round_clock_from_the_Game()
    {
        using var context = ImageContext.Open();
        using var moment = Scenes.CrateDash.Play();
        var pixels = Scenes.CrateDash.Render(context, moment);
        var scene = Scenes.CrateDash;
        var tolerance = ImageTolerances.Load()["crate-dash-probe"];

        Probe.Near(pixels, scene, 0, 20, Edge, tolerance, "the restart button's left edge");
        Probe.Near(pixels, scene, 99, 20, Edge, tolerance, "the restart button's right edge, column 99");
        Probe.Near(pixels, scene, 5, 5, Raised, tolerance, "the restart button's background, clear of its label");
        Probe.Near(pixels, scene, 50, 0, Edge, tolerance, "the button's top edge, row 0");
        Probe.Near(pixels, scene, 50, 39, Edge, tolerance, "the button's bottom edge, row 39");

        // The score bar: columns 100 to 260, its edge 1 unit wide, its fill from column 101 across 158 units of its 300.
        var scoreEnd = 101 + (158.0 * moment.Hero.Collected / CrateDashHost.ScoreBarMaximum);
        Probe.Near(pixels, scene, 100, 20, Edge, tolerance, "the score bar's left edge");
        Probe.Near(pixels, scene, 259, 20, Edge, tolerance, "the score bar's right edge");
        Probe.Near(pixels, scene, (int)Math.Floor(scoreEnd) - 3, 20, Accent, tolerance, "the score's fill, just inside where it ends at " + scoreEnd);
        Probe.Near(pixels, scene, (int)Math.Ceiling(scoreEnd) + 3, 20, Raised, tolerance, "the score bar's track, just beyond the fill");
        Probe.Near(pixels, scene, 240, 1, Raised, tolerance, "the track just under the bar's top edge, far beyond the fill");

        // The clock bar: columns 260 to 420, its fill from column 261 across 158 units of the 1500 Fixed Updates of a round.
        var clockEnd = 261 + (158.0 * moment.Hero.Ticks / CrateRules.RoundTicks);
        Probe.Near(pixels, scene, 260, 20, Edge, tolerance, "the clock bar's left edge");
        Probe.Near(pixels, scene, 419, 20, Edge, tolerance, "the clock bar's right edge");
        Probe.Near(pixels, scene, (int)Math.Floor(clockEnd) - 3, 20, Accent, tolerance, "the clock's fill, just inside where it ends at " + clockEnd);
        Probe.Near(pixels, scene, (int)Math.Ceiling(clockEnd) + 3, 20, Raised, tolerance, "the clock bar's track, just beyond the fill");
        Probe.Near(pixels, scene, 410, 20, Raised, tolerance, "the clock bar's far end is track: the round is far from over");

        // Right of the HUD the strip is the camera's sky.
        Probe.Near(pixels, scene, 420, 20, Sky, tolerance, "right of the root's 420 units");
        Probe.Near(pixels, scene, 430, 5, Sky, tolerance, "the sky above the right wall");
    }

    /// <summary>
    /// The restart button carries "Restart" in Lato, in the Theme's ink (linear 0.92, 0.94, 0.98: 245.8, 248.2 and 252.7 through the sRGB transfer function), centred in it: texels well inside the button's box are
    /// close to the ink and more than a few dozen of them are. Which texels is the golden's business (the glyphs are Lato rasterized by the Text project).
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void The_restart_button_carries_its_label_in_Lato()
    {
        using var context = ImageContext.Open();
        using var moment = Scenes.CrateDash.Play();
        var pixels = Scenes.CrateDash.Render(context, moment);
        var scene = Scenes.CrateDash;

        var inked = 0;
        var brightest = 0;
        var leftmost = int.MaxValue;
        var rightmost = int.MinValue;
        for (var y = 6; y < Hud - 6; y++)
        {
            for (var x = 4; x < 96; x++)
            {
                var texel = Probe.At(pixels, scene, x, y);
                if (texel.R > 200)
                {
                    inked++;
                    leftmost = Math.Min(leftmost, x);
                    rightmost = Math.Max(rightmost, x);
                }

                brightest = Math.Max(brightest, texel.R);
            }
        }

        Assert.True(inked >= 40, "crate-dash: the word 'Restart' lights at least 40 texels of its button but lights " + inked);
        Assert.True(brightest >= 240 && brightest <= 253, "crate-dash: the brightest texel of the label is " + brightest + ", but the ink is 246 and a stem of a glyph is covered through");
        Assert.True(Math.Abs(((leftmost + rightmost) / 2) - 50) <= 3, "crate-dash: the label is centred in the 100 wide button: it spans " + leftmost + " to " + rightmost);
    }

    /// <summary>
    /// The sparks (engine-v1-build/59): the Hero collected a crate eleven Frames before the moment, so a burst of gold sparks is in the air round where the Hero was, over the world and under the HUD; sixty Frames
    /// on there are none left. A spark is a gold the art does not use (a red channel of 240 or more with a green of 225 or more; the face is
    /// 250, 214, 170 and the brightest plank 214, 150, 64), so the count of them is the sparks that are on the screen, wherever the rasterizer put their edges.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void A_collected_crate_throws_gold_sparks_that_are_gone_when_they_have_died()
    {
        using var context = ImageContext.Open();
        var scene = Scenes.CrateDash;
        using var moment = scene.Play();
        var pixels = scene.Render(context, moment);
        Assert.True(moment.Effects.ActiveBursts == 1, "crate-dash: a burst is in the air at Frame " + CrateDashScene.Tick + ": " + moment.Effects.ActiveBursts);

        var hero = moment.HeroVisual;
        var near = CountSparks(pixels, scene, ColumnOf(hero.X) - 80, RowOf(hero.Y) - 100, 160, 140);
        Assert.True(near >= 12, "crate-dash: a burst's sparks light at least a dozen texels round the Hero but light " + near);

        // The bot collects nothing between Frames 247 and 352 (and clicks restart at 300), so a moment 60 Frames on has no burst alive and nothing gold in the arena.
        using var later = scene.Play(CrateDashScene.Tick + 60);
        Assert.True(later.Effects.ActiveBursts == 0, "crate-dash: the burst is over 60 Frames later: " + later.Effects.ActiveBursts);
        var afterwards = CountSparks(scene.Render(context, later), scene, 0, Hud, scene.Width, scene.Height - Hud);
        Assert.True(afterwards == 0, "crate-dash: no sparks are left 60 Frames after the burst, but " + afterwards + " texels are gold");
    }

    /// <summary>
    /// The surface a window presents to is a UNORM format that stores what the shaders write as it is (every Backend's <c>Bgra8Unorm</c>), not the sRGB target of the golden. The picture drawn for it has the colours the
    /// golden has: the art's exact colours, the sky, the HUD's Theme and the sparks are the same texels (within the probe tolerance), where drawn for an sRGB target as it was they would come out dark (the first
    /// version of the window showed a sky of 13, 51, 127).
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void A_target_that_does_not_encode_gets_the_same_colours_as_the_sRGB_one()
    {
        using var context = ImageContext.Open();
        var scene = Scenes.CrateDash;
        using var moment = scene.Play(CrateDashScene.Tick, encodedColors: true);
        var pixels = scene.Render(context, moment, TextureFormat.Rgba8Unorm);
        var tolerance = ImageTolerances.Load()["crate-dash-probe"];
        var hero = moment.HeroVisual;
        var left = ColumnOf(hero.X) - 8;
        var top = RowOf(hero.Y) - 10;

        Probe.Near(pixels, scene, 430, 20, Sky, tolerance, "the sky");
        Probe.Near(pixels, scene, 105, 265, Brick, tolerance, "a ground tile's brick");
        Probe.Near(pixels, scene, 100, 262, Mortar, tolerance, "the mortar");
        Probe.Near(pixels, scene, left + 8, top + 2, Cap, tolerance, "the Hero's cap");
        Probe.Near(pixels, scene, left + 8, top + 8, Face, tolerance, "the Hero's face");
        Probe.Near(pixels, scene, left + 4, top + 7, Eye, tolerance, "the Hero's eye");
        Probe.Near(pixels, scene, left + 2, top + 13, Body, tolerance, "the Hero's body");
        Probe.Near(pixels, scene, left + 7, top + 17, Gap, tolerance, "the gap between the Hero's legs");
        Probe.Near(pixels, scene, 5, 5, Raised, tolerance, "the restart button's background");
        Probe.Near(pixels, scene, 0, 20, Edge, tolerance, "the restart button's edge");
        var scoreEnd = 101 + (158.0 * moment.Hero.Collected / CrateDashHost.ScoreBarMaximum);
        Probe.Near(pixels, scene, (int)Math.Floor(scoreEnd) - 3, 20, Accent, tolerance, "the score's fill");
        Assert.True(CountSparks(pixels, scene, ColumnOf(hero.X) - 80, RowOf(hero.Y) - 100, 160, 140) >= 12, "crate-dash: the sparks are the same gold");
    }

    private static int CountSparks(byte[] pixels, Scene scene, int left, int top, int width, int height)
    {
        var count = 0;
        for (var y = Math.Max(top, Hud); y < Math.Min(top + height, scene.Height); y++)
        {
            for (var x = Math.Max(left, 0); x < Math.Min(left + width, scene.Width); x++)
            {
                var texel = Probe.At(pixels, scene, x, y);
                if (texel.R >= 240 && texel.G >= 225 && texel.B <= 230)
                {
                    count++;
                }
            }
        }

        return count;
    }

    private static int ColumnOf(float x) => CrateDashScene.ColumnOf(x);

    private static int RowOf(float y) => CrateDashScene.RowOf(y);

    private static bool Touches(List<(int Left, int Top, int Width, int Height, bool IsCrate)> rects, int index)
    {
        var (left, top, width, height, _) = rects[index];
        for (var other = 0; other < rects.Count; other++)
        {
            if (other == index)
            {
                continue;
            }

            var (l, t, w, h, _) = rects[other];
            if (l < left + width + 1 && left < l + w + 1 && t < top + height + 1 && top < t + h + 1)
            {
                return true;
            }
        }

        return false;
    }
}
