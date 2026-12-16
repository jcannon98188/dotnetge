using DotNetGE.Testing.Cases;

namespace DotNetGE.Images.Cases;

/// <summary>
/// The Debug UI's scene (ADR 0012, ADR 0020), drawn by the GUI Renderer through the RHI on the Vulkan Backend and read back: the whole picture against a golden, and the things the picture is about
/// against texels worked out by hand from the colours and the layout of the windows (see <see cref="DebugUiScene"/>). A texel that was blended is compared in red, green and blue within the
/// <c>debugui-probe</c> tolerance.
/// </summary>
public static class DebugUiCases
{
    [Case(ImageCapabilities.Vulkan)]
    public static void The_Debug_UI_scene_matches_its_golden()
    {
        using var context = ImageContext.Open();
        var pixels = Scenes.DebugUi.Render(context);

        Goldens.AssertMatches(Scenes.DebugUi, pixels, context, ImageTolerances.Load());
    }

    /// <summary>
    /// The Frame time window is 220 by 136 at (8, 8): its title bar is the first 20 rows (y 8 to 28), then the window's own colour to the bottom edge at y 144, and outside the windows the target is as it was cleared.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void The_windows_are_where_the_service_puts_them_and_as_tall_as_their_rows()
    {
        using var context = ImageContext.Open();
        var pixels = Scenes.DebugUi.Render(context);
        var scene = Scenes.DebugUi;
        var tolerance = ImageTolerances.Load()["debugui-probe"];

        Probe.NearRgb(pixels, scene, 200, 18, DebugUiScene.TitleBar, tolerance, "the Frame time window's title bar");
        Probe.NearRgb(pixels, scene, 200, 27, DebugUiScene.TitleBar, tolerance, "the last row of its title bar, y 27");
        Probe.NearRgb(pixels, scene, 200, 28, DebugUiScene.Window, tolerance, "the first row under its title bar");
        Probe.NearRgb(pixels, scene, 224, 40, DebugUiScene.Window, tolerance, "the window's colour, right of the text");
        Probe.NearRgb(pixels, scene, 100, 143, DebugUiScene.Window, tolerance, "the last row of the window, y 143");
        Probe.Is(pixels, scene, 100, 144, DebugUiScene.Black, "under the window, y 144, the target as it was cleared");
        Probe.Is(pixels, scene, 230, 100, DebugUiScene.Black, "between the Frame time window and the Entities window");
        Probe.Is(pixels, scene, 7, 100, DebugUiScene.Black, "left of the window, x 7");

        Probe.NearRgb(pixels, scene, 100, 295, DebugUiScene.Window, tolerance, "the World window's last row, y 295: its 7 rows of 16 under the title bar, between paddings of 6, make it 144 tall from y 152");
        Probe.Is(pixels, scene, 100, 296, DebugUiScene.Black, "under the World window, y 296");
        Probe.NearRgb(pixels, scene, 500, 200, DebugUiScene.Window, tolerance, "inside the Entities window");
        Probe.NearRgb(pixels, scene, 500, 263, DebugUiScene.Window, tolerance, "the Entities window's last row, y 263: its 14 rows of 16 (the page line, two buttons for paging and two for the Entities, the selected Entity's heading, its two Components' headings and their six fields) make it 256 tall from y 8");
        Probe.Is(pixels, scene, 500, 264, DebugUiScene.Black, "under the Entities window");
    }

    /// <summary>
    /// The graph is the box x 14 to 222, y 98 to 138, eight bars of 26. Its tallest bar, the fourth (x 92 to 118) for the Frame of 33 ms, is 33 over the 33.3 ms the full height stands for, so 39.6 of 40
    /// high, its top at y 98.4; a Frame of 16 ms is 19.2 high, its top at y 118.8.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void The_graph_draws_a_bar_for_each_Frame_as_tall_as_its_time()
    {
        using var context = ImageContext.Open();
        var pixels = Scenes.DebugUi.Render(context);
        var scene = Scenes.DebugUi;
        var tolerance = ImageTolerances.Load()["debugui-probe"];

        Probe.NearRgb(pixels, scene, 100, 100, DebugUiScene.Bar, tolerance, "the 33 ms Frame's bar, near its top");
        Probe.NearRgb(pixels, scene, 20, 130, DebugUiScene.Bar, tolerance, "the first bar, the Frame of 16 ms");
        Probe.NearRgb(pixels, scene, 20, 118, DebugUiScene.GraphBack, tolerance, "the first bar's top is at y 118.8, so the centre of the texel at y 118, 118.5, is above it");
        Probe.NearRgb(pixels, scene, 20, 119, DebugUiScene.Bar, tolerance, "and the centre of the texel at y 119, 119.5, is inside it");
        Probe.NearRgb(pixels, scene, 20, 105, DebugUiScene.GraphBack, tolerance, "above the first bar, whose top is at y 118.8");
        Probe.NearRgb(pixels, scene, 80, 105, DebugUiScene.GraphBack, tolerance, "above the third bar, the Frame of 16 ms");
        Probe.NearRgb(pixels, scene, 80, 130, DebugUiScene.Bar, tolerance, "the third bar");
    }

    /// <summary>The Entity browser's rows are 16 high from y 34: the page line, Previous, Next, then a button for each Entity; the selected Entity's is highlighted and the other's is not.</summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void The_Entity_browser_highlights_the_selected_Entity()
    {
        using var context = ImageContext.Open();
        var pixels = Scenes.DebugUi.Render(context);
        var scene = Scenes.DebugUi;
        var tolerance = ImageTolerances.Load()["debugui-probe"];

        Probe.NearRgb(pixels, scene, 500, 58, DebugUiScene.Button, tolerance, "the Previous button, y 50 to 66");
        Probe.NearRgb(pixels, scene, 500, 74, DebugUiScene.Button, tolerance, "the Next button, y 66 to 82");
        Probe.NearRgb(pixels, scene, 500, 90, DebugUiScene.Highlight, tolerance, "the selected Entity's button, y 82 to 98");
        Probe.NearRgb(pixels, scene, 500, 106, DebugUiScene.Button, tolerance, "the other Entity's button, y 98 to 114");
    }
}
