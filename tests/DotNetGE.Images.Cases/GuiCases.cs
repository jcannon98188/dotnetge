using DotNetGE.Testing.Cases;

namespace DotNetGE.Images.Cases;

/// <summary>
/// The retained GUI's scene (ADR 0012, ADR 0020), drawn through the RHI on the Vulkan Backend and read back: the whole picture against a golden the Vulkan reference Backend made, and the things the
/// picture is about against texels worked out from the scene's layout (see <see cref="GuiScene"/>), which no golden can drift away from. The target is not sRGB and the shader writes the Theme's
/// colours as they are, so a flat area reads back exactly.
/// </summary>
public static class GuiCases
{
    [Case(ImageCapabilities.Vulkan)]
    public static void The_GUI_scene_matches_its_golden()
    {
        using var context = ImageContext.Open();
        var pixels = Scenes.Gui.Render(context);

        Goldens.AssertMatches(Scenes.Gui, pixels, context, ImageTolerances.Load());
    }

    /// <summary>
    /// The root's panel colour is all around the padding (8 units) and in the gaps between rows and buttons; the three buttons are 44 wide and 6 apart at x 8, 58 and 108 and each takes the look of its
    /// state: idle, hovered, and focused with a 2 unit border inside its edge and the idle colour within.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void Buttons_take_the_look_of_their_state_where_layout_put_them()
    {
        using var context = ImageContext.Open();
        var pixels = Scenes.Gui.Render(context);
        var scene = Scenes.Gui;

        Probe.Is(pixels, scene, 2, 2, GuiScene.Panel, "the root's own background in the padding");
        Probe.Is(pixels, scene, 55, 20, GuiScene.Panel, "the gap between the first and the second button, x 52 to 58");
        Probe.Is(pixels, scene, 10, 10, GuiScene.Idle, "the idle button, in the corner the text does not reach");
        Probe.Is(pixels, scene, 7, 10, GuiScene.Panel, "just left of the first button");
        Probe.Is(pixels, scene, 60, 10, GuiScene.Hover, "the hovered button");
        Probe.Is(pixels, scene, 109, 20, GuiScene.Edge, "the focused button's border, x 108 to 110");
        Probe.Is(pixels, scene, 112, 10, GuiScene.Idle, "inside the focused button's border");
        Probe.Is(pixels, scene, 149, 29, GuiScene.Idle, "the focused button's last texel inside its border, x 149, y 29");
        Probe.Is(pixels, scene, 150, 31, GuiScene.Edge, "the focused button's border at its bottom right corner, y 30 to 32");
        Probe.Is(pixels, scene, 150, 32, GuiScene.Panel, "the row's bottom edge at y 32");
    }

    /// <summary>The progress bar is 144 wide at x 8 and at one half: its fill ends at x 80, where its track begins and runs to x 152.</summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void A_progress_bar_fills_by_its_value()
    {
        using var context = ImageContext.Open();
        var pixels = Scenes.Gui.Render(context);
        var scene = Scenes.Gui;

        Probe.Is(pixels, scene, 8, 40, GuiScene.Fill, "the fill's first texel, x 8, y 40");
        Probe.Is(pixels, scene, 79, 55, GuiScene.Fill, "the fill's last texel, x 79, y 55");
        Probe.Is(pixels, scene, 80, 48, GuiScene.Track, "the track from x 80");
        Probe.Is(pixels, scene, 151, 48, GuiScene.Track, "the track's last column, x 151");
        Probe.Is(pixels, scene, 40, 39, GuiScene.Panel, "above the bar");
        Probe.Is(pixels, scene, 40, 56, GuiScene.Panel, "below the bar");
    }

    /// <summary>
    /// The scroll area is 100 by 24 at (8, 64) and holds items 16 high: the first (gold) is y 64 to 80 and the second (teal) is cut at the area's bottom edge, y 88, though it runs to 96, where the root's
    /// panel shows; the third, at y 96, is out of the picture. The scroll bar is 4 wide at the area's right edge, x 104 to 108, and 12 high (24 of 48, at the top) over the first item.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void A_scroll_area_clips_what_it_holds_to_its_own_rectangle_and_draws_its_bar()
    {
        using var context = ImageContext.Open();
        var pixels = Scenes.Gui.Render(context);
        var scene = Scenes.Gui;

        Probe.Is(pixels, scene, 20, 64, GuiScene.Gold, "the first item's top row");
        Probe.Is(pixels, scene, 20, 79, GuiScene.Gold, "the first item's last row");
        Probe.Is(pixels, scene, 20, 80, GuiScene.Teal, "the second item's first row");
        Probe.Is(pixels, scene, 20, 87, GuiScene.Teal, "the second item's last visible row, the area's last row");
        Probe.Is(pixels, scene, 20, 88, GuiScene.Panel, "the second item is cut at y 88: it would run to y 96");
        Probe.Is(pixels, scene, 20, 94, GuiScene.Panel, "and nothing of it shows in the padding below");
        Probe.Is(pixels, scene, 7, 70, GuiScene.Panel, "the area does not reach left of x 8");
        Probe.Is(pixels, scene, 106, 70, GuiScene.Thumb, "the bar's thumb, x 104 to 108, y 64 to 76");
        Probe.Is(pixels, scene, 106, 76, GuiScene.Gold, "below the thumb the item shows");
        Probe.Is(pixels, scene, 103, 70, GuiScene.Gold, "left of the bar the item shows");
    }

    /// <summary>The image node is 36 by 24 at (116, 64) and shows the split image stretched over it: texels are 4.5 pixels wide, so the red half ends at x 134, half the way across.</summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void An_image_node_shows_its_sprite_stretched_over_its_rectangle()
    {
        using var context = ImageContext.Open();
        var pixels = Scenes.Gui.Render(context);
        var scene = Scenes.Gui;

        Probe.Is(pixels, scene, 116, 64, GuiScene.Red, "the image's first texel");
        Probe.Is(pixels, scene, 133, 80, GuiScene.Red, "the last column of the left half");
        Probe.Is(pixels, scene, 134, 80, GuiScene.Green, "the first column of the right half");
        Probe.Is(pixels, scene, 151, 87, GuiScene.Green, "the image's last texel");
        Probe.Is(pixels, scene, 112, 70, GuiScene.Panel, "the gap between the area and the image");
        Probe.Is(pixels, scene, 152, 70, GuiScene.Panel, "right of the image");
    }

    /// <summary>
    /// Each button carries a word in the Theme's ink, centred in it: texels in the box of the button, inside the corners the other Cases probe, are lighter than the button's colour and some reach
    /// toward the ink. Which texels and how much is the golden's business (the glyphs are Lato rasterized by the Text project).
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void Buttons_carry_their_text_in_the_ink_of_the_Theme()
    {
        using var context = ImageContext.Open();
        var pixels = Scenes.Gui.Render(context);
        var scene = Scenes.Gui;

        Inked(pixels, scene, 8, 8, 52, 32, GuiScene.Idle, "Idle");
        Inked(pixels, scene, 58, 8, 102, 32, GuiScene.Hover, "Hover");
        Inked(pixels, scene, 110, 10, 150, 30, GuiScene.Idle, "Focus");
    }

    private static void Inked(byte[] pixels, Scene scene, int left, int top, int right, int bottom, Rgba background, string word)
    {
        var lighter = 0;
        var brightest = 0;
        for (var y = top; y < bottom; y++)
        {
            for (var x = left; x < right; x++)
            {
                var texel = Probe.At(pixels, scene, x, y);
                if (texel.R > background.R + 60)
                {
                    lighter++;
                }

                brightest = System.Math.Max(brightest, texel.R);
            }
        }

        Assert.True(lighter >= 15, $"gui: the word '{word}' should light at least 15 texels of its button but lights {lighter}");
        Assert.True(brightest >= 150 && brightest <= GuiScene.Ink.R, $"gui: the brightest texel of '{word}' is {brightest}, but the ink is {GuiScene.Ink.R} and a glyph is at least partly covered somewhere");
    }
}
