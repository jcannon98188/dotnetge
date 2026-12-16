using DotNetGE.Testing.Cases;

namespace DotNetGE.Images.Cases;

/// <summary>
/// The 2D Renderer's tilemap scenes (ADR 0010, ADR 0020), one per projection, drawn through the RHI on the Vulkan Backend and read back: each picture against a golden the Vulkan reference Backend
/// made, and the things the picture is about against texels worked out from the map's geometry (see <see cref="TilemapScene"/>), which no golden can drift away from. Pixels are written as map
/// pixels plus the scene's offset, so each probe reads off the geometry in the Tiled map.
/// </summary>
public static class TilemapCases
{
    private static readonly Rgba White = TilemapScene.White;
    private static readonly Rgba Red = TilemapScene.Red;
    private static readonly Rgba Green = TilemapScene.Green;
    private static readonly Rgba Blue = TilemapScene.Blue;
    private static readonly Rgba Yellow = TilemapScene.Yellow;
    private static readonly Rgba Black = TilemapScene.Black;
    private static readonly Rgba Magenta = TilemapScene.Magenta;

    [Case(ImageCapabilities.Vulkan)]
    public static void The_orthogonal_tilemap_scene_matches_its_golden()
    {
        using var context = ImageContext.Open();
        var pixels = TilemapScene.Orthogonal.Render(context);

        Goldens.AssertMatches(TilemapScene.Orthogonal, pixels, context, ImageTolerances.Load());
    }

    [Case(ImageCapabilities.Vulkan)]
    public static void The_isometric_tilemap_scene_matches_its_golden()
    {
        using var context = ImageContext.Open();
        var pixels = TilemapScene.Isometric.Render(context);

        Goldens.AssertMatches(TilemapScene.Isometric, pixels, context, ImageTolerances.Load());
    }

    [Case(ImageCapabilities.Vulkan)]
    public static void The_hexagonal_tilemap_scene_matches_its_golden()
    {
        using var context = ImageContext.Open();
        var pixels = TilemapScene.Hexagonal.Render(context);

        Goldens.AssertMatches(TilemapScene.Hexagonal, pixels, context, ImageTolerances.Load());
    }

    /// <summary>
    /// The 64 by 48 map is drawn at x 0 to 64 and y 8 to 56 of the 64 by 64 target, 16 pixels to a cell, so row 0 covers y 8 to 24 and its four solid tiles are red, green, blue and yellow at x 0, 16, 32
    /// and 48. The target above and below the map is the camera's clear colour.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void An_orthogonal_map_puts_its_cells_on_a_grid_of_whole_pixels()
    {
        using var context = ImageContext.Open();
        var pixels = TilemapScene.Orthogonal.Render(context);
        var scene = TilemapScene.Orthogonal;

        Probe.Is(pixels, scene, 8, 16, Red, "cell (0, 0)");
        Probe.Is(pixels, scene, 24, 16, Green, "cell (1, 0)");
        Probe.Is(pixels, scene, 40, 16, Blue, "cell (2, 0)");
        Probe.Is(pixels, scene, 56, 16, Yellow, "cell (3, 0)");
        Probe.Is(pixels, scene, 15, 16, Red, "the last pixel of cell (0, 0)");
        Probe.Is(pixels, scene, 16, 16, Green, "the first pixel of cell (1, 0)");
        Probe.Is(pixels, scene, 4, 8, Red, "the top row of the map, y 8");
        Probe.Is(pixels, scene, 4, 7, Magenta, "just above the map");
        Probe.Is(pixels, scene, 4, 23, Red, "the last row of cell (0, 0), y 23");
        Probe.Is(pixels, scene, 4, 24, White, "the first row of the quadrant tile below it, whose top-left quadrant is white");
        Probe.Is(pixels, scene, 12, 55, Black, "the last row of the map, y 55, in the bottom-right quadrant of the first diagonally flipped tile");
        Probe.Is(pixels, scene, 32, 56, Magenta, "just below the map, which ends at y 56");
    }

    /// <summary>
    /// The quadrant tile is white at the top left, red at the top right, blue at the bottom left and black at the bottom right. Each of the eight flip combinations of Tiled's flags (the diagonal flip is
    /// done first, then the horizontal one, then the vertical one) moves the quadrants as worked out here, top-left, top-right, bottom-left, bottom-right: no flip WRBK; horizontal RWKB; vertical BKWR;
    /// both KBRW; diagonal WBRK; diagonal and horizontal BWKR; diagonal and vertical RKWB; all three KRBW. Row 1 of the map (y 24 to 40) has the first four and row 2 (y 40 to 56) the others.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void The_eight_flip_combinations_move_the_quadrants_of_a_tile_as_tiled_says()
    {
        using var context = ImageContext.Open();
        var pixels = TilemapScene.Orthogonal.Render(context);
        var scene = TilemapScene.Orthogonal;
        var expected = new (string Name, Rgba TopLeft, Rgba TopRight, Rgba BottomLeft, Rgba BottomRight)[]
        {
            ("no flip", White, Red, Blue, Black),
            ("horizontal", Red, White, Black, Blue),
            ("vertical", Blue, Black, White, Red),
            ("horizontal and vertical", Black, Blue, Red, White),
            ("diagonal", White, Blue, Red, Black),
            ("diagonal and horizontal", Blue, White, Black, Red),
            ("diagonal and vertical", Red, Black, White, Blue),
            ("diagonal, horizontal and vertical", Black, Red, Blue, White),
        };

        for (var i = 0; i < expected.Length; i++)
        {
            var left = (i % 4) * 16;
            var top = 24 + ((i / 4) * 16);
            var (name, topLeft, topRight, bottomLeft, bottomRight) = expected[i];
            Probe.Is(pixels, scene, left + 4, top + 4, topLeft, name + ", top left");
            Probe.Is(pixels, scene, left + 12, top + 4, topRight, name + ", top right");
            Probe.Is(pixels, scene, left + 4, top + 12, bottomLeft, name + ", bottom left");
            Probe.Is(pixels, scene, left + 12, top + 12, bottomRight, name + ", bottom right");
        }
    }

    /// <summary>
    /// In an isometric map of 3 by 3 cells of 32 by 16 the cell (column, row) is a 32 by 16 rectangle at x (column - row + 2) * 16 and y (column + row) * 8 of the map, which is drawn at y 8 of the 96 by 64
    /// target; the rectangles overlap and the later cells (rows in order, then columns) are on top. The cells' tiles are, by row, red green blue, green blue yellow, blue yellow red. The top-left area of a
    /// rectangle is covered by no later cell and shows its own tile; the bottom-left area is covered by the cell below it to the left, and the right half by the cell to its right.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void An_isometric_map_places_overlapping_cells_along_the_diagonals_later_ones_on_top()
    {
        using var context = ImageContext.Open();
        var pixels = TilemapScene.Isometric.Render(context);
        var scene = TilemapScene.Isometric;

        var (dx, dy) = (scene.OffsetX, scene.OffsetY);

        // The top-left area of each rectangle, (x + 8, y + 4) of the map, which no later cell covers.
        Probe.Is(pixels, scene, 40 + dx, 4 + dy, Red, "cell (0, 0) at x 32, y 0");
        Probe.Is(pixels, scene, 56 + dx, 12 + dy, Green, "cell (1, 0) at x 48, y 8");
        Probe.Is(pixels, scene, 72 + dx, 20 + dy, Blue, "cell (2, 0) at x 64, y 16");
        Probe.Is(pixels, scene, 24 + dx, 12 + dy, Green, "cell (0, 1) at x 16, y 8");
        Probe.Is(pixels, scene, 40 + dx, 20 + dy, Blue, "cell (1, 1) at x 32, y 16");
        Probe.Is(pixels, scene, 56 + dx, 28 + dy, Yellow, "cell (2, 1) at x 48, y 24");
        Probe.Is(pixels, scene, 8 + dx, 20 + dy, Blue, "cell (0, 2) at x 0, y 16");
        Probe.Is(pixels, scene, 24 + dx, 28 + dy, Yellow, "cell (1, 2) at x 16, y 24");
        Probe.Is(pixels, scene, 40 + dx, 36 + dy, Red, "cell (2, 2) at x 32, y 32");

        // The bottom-left area of a rectangle, (x + 8, y + 12) of the map, is under the cell below-left of it, which comes later.
        Probe.Is(pixels, scene, 40 + dx, 12 + dy, Green, "the bottom-left of cell (0, 0) is covered by cell (0, 1)");
        Probe.Is(pixels, scene, 56 + dx, 20 + dy, Blue, "the bottom-left of cell (1, 0) is covered by cell (1, 1)");
        Probe.Is(pixels, scene, 4 + dx, 4 + dy, Magenta, "the map's empty top-left corner");
        Probe.Is(pixels, scene, 92 + dx, 40 + dy, Magenta, "the map's empty bottom-right corner");
    }

    /// <summary>
    /// In a pointy-top hexagonal map with odd rows shifted, 3 by 3 cells of 32 by 24 with a side of 8, the cell (column, row) is a 32 by 24 rectangle at x column * 32, plus 16 in odd rows, and y row * 16: each
    /// row overlaps the one above by 8 pixels and is drawn on top. The map is drawn at (8, 4) of the 128 by 64 target. The tiles are, by row, red green blue, green blue yellow, blue yellow red.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void A_hexagonal_map_staggers_its_odd_rows_and_draws_later_rows_on_top()
    {
        using var context = ImageContext.Open();
        var pixels = TilemapScene.Hexagonal.Render(context);
        var scene = TilemapScene.Hexagonal;
        var (dx, dy) = (scene.OffsetX, scene.OffsetY);

        Probe.Is(pixels, scene, 16 + dx, 4 + dy, Red, "cell (0, 0)");
        Probe.Is(pixels, scene, 48 + dx, 4 + dy, Green, "cell (1, 0)");
        Probe.Is(pixels, scene, 80 + dx, 4 + dy, Blue, "cell (2, 0)");
        Probe.Is(pixels, scene, 8 + dx, 20 + dy, Red, "the part of cell (0, 0) left of the odd row, which nothing covers");
        Probe.Is(pixels, scene, 24 + dx, 20 + dy, Green, "the overlap of cell (0, 0) and the odd row's cell (0, 1), which starts at x 16: the later row is on top");
        Probe.Is(pixels, scene, 56 + dx, 20 + dy, Blue, "the overlap of cell (1, 0) and cell (1, 1), which starts at x 48");
        Probe.Is(pixels, scene, 32 + dx, 24 + dy, Green, "below row 0, which ends at y 24, the odd row's first cell alone");
        Probe.Is(pixels, scene, 24 + dx, 36 + dy, Blue, "the overlap of cell (0, 1) and the third row's cell (0, 2)");
        Probe.Is(pixels, scene, 40 + dx, 36 + dy, Yellow, "the overlap of cell (0, 1) and the third row's cell (1, 2)");
        Probe.Is(pixels, scene, 100 + dx, 20 + dy, Yellow, "the odd row reaches x 112, 16 pixels past the first row's right edge");
        Probe.Is(pixels, scene, 100 + dx, 4 + dy, Magenta, "and the first row ends at x 96");
        Probe.Is(pixels, scene, 4 + dx, 28 + dy, Magenta, "the odd row's missing half cell, between the rows, is empty");
        Probe.Is(pixels, scene, 104 + dx, 44 + dy, Magenta, "below the odd row, right of the last row");
    }
}
