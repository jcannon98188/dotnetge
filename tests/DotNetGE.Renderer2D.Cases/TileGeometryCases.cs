using System;
using System.Collections.Generic;
using System.Numerics;
using DotNetGE.Graphics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Renderer2D.Cases;

/// <summary>
/// Where the cells of a tile grid sit and how a flipped tile turns (ADR 0010, ADR 0023). The oracles are cells and corners worked out by hand from Tiled's documented layouts, the step
/// from a cell to its neighbours (which is what a projection is), the hexagon property that a cell's six neighbours are one distance away, and a brute-force test of every cell against the
/// view for the column ranges the renderer narrows to.
/// </summary>
public static class TileGeometryCases
{
    private static TileGrid Ortho(int width, int height, int tw, int th) =>
        new(TilemapOrientation.Orthogonal, TilemapStaggerAxis.Y, TilemapStaggerIndex.Odd, width, height, tw, th, 0);

    private static TileGrid Iso(int width, int height, int tw, int th) =>
        new(TilemapOrientation.Isometric, TilemapStaggerAxis.Y, TilemapStaggerIndex.Odd, width, height, tw, th, 0);

    private static TileGrid Hex(TilemapStaggerAxis axis, TilemapStaggerIndex index, int width, int height, int tw, int th, int side) =>
        new(TilemapOrientation.Hexagonal, axis, index, width, height, tw, th, side);

    [Case]
    public static void An_orthogonal_grid_puts_cell_c_r_at_c_tile_widths_across_and_r_tile_heights_down()
    {
        var grid = Ortho(5, 4, 16, 8);

        Assert.Equal(new Vector2(0, 0), grid.CellOrigin(0, 0));
        Assert.Equal(new Vector2(48, 16), grid.CellOrigin(3, 2));
        Assert.Equal(new Vector2(64, 24), grid.CellOrigin(4, 3));
        Assert.Equal(new Vector2(80, 32), grid.Size);
    }

    [Case]
    public static void An_isometric_grid_runs_columns_down_to_the_right_and_rows_down_to_the_left()
    {
        // Tiled draws an isometric map of 4 by 3 cells of 32 by 16 pixels in a box 112 by 56: the cell at column 0, row 0 is the top of the diamond, at the box's top, with the box's
        // left edge 2 cells (the map height less one) of half a tile width to its left.
        var grid = Iso(4, 3, 32, 16);

        Assert.Equal(new Vector2(32, 0), grid.CellOrigin(0, 0));
        Assert.Equal(new Vector2(80, 24), grid.CellOrigin(3, 0));
        Assert.Equal(new Vector2(0, 16), grid.CellOrigin(0, 2));
        Assert.Equal(new Vector2(48, 40), grid.CellOrigin(3, 2));
        Assert.Equal(new Vector2(112, 56), grid.Size);
    }

    [Case]
    public static void A_pointy_hexagonal_grid_shifts_alternate_rows_right_by_half_a_tile_and_packs_rows_closer()
    {
        // Pointy hexagons 26 wide and 30 tall with a side of 15 (a regular hexagon of radius 15): rows are (30 + 15) / 2 = 22.5 apart, the shifted rows half of 26 to the right.
        var odd = Hex(TilemapStaggerAxis.Y, TilemapStaggerIndex.Odd, 4, 3, 26, 30, 15);
        var even = Hex(TilemapStaggerAxis.Y, TilemapStaggerIndex.Even, 4, 3, 26, 30, 15);

        Assert.Equal(new Vector2(0, 0), odd.CellOrigin(0, 0));
        Assert.Equal(new Vector2(13, 22.5f), odd.CellOrigin(0, 1));
        Assert.Equal(new Vector2(52, 45), odd.CellOrigin(2, 2));
        Assert.Equal(new Vector2(13, 0), even.CellOrigin(0, 0));
        Assert.Equal(new Vector2(0, 22.5f), even.CellOrigin(0, 1));
        Assert.Equal(new Vector2(65, 45), even.CellOrigin(2, 2));
        Assert.Equal(new Vector2((4 * 26) + 13, 30 + (2 * 22.5f)), odd.Size);
    }

    [Case]
    public static void A_flat_hexagonal_grid_shifts_alternate_columns_down_by_half_a_tile_and_packs_columns_closer()
    {
        // Flat hexagons 30 wide and 26 tall with a side of 15: columns are 22.5 apart, the shifted columns half of 26 down.
        var odd = Hex(TilemapStaggerAxis.X, TilemapStaggerIndex.Odd, 3, 4, 30, 26, 15);
        var even = Hex(TilemapStaggerAxis.X, TilemapStaggerIndex.Even, 3, 4, 30, 26, 15);

        Assert.Equal(new Vector2(0, 0), odd.CellOrigin(0, 0));
        Assert.Equal(new Vector2(22.5f, 13), odd.CellOrigin(1, 0));
        Assert.Equal(new Vector2(45, 52), odd.CellOrigin(2, 2));
        Assert.Equal(new Vector2(0, 13), even.CellOrigin(0, 0));
        Assert.Equal(new Vector2(22.5f, 0), even.CellOrigin(1, 0));
        Assert.Equal(new Vector2(45, 65), even.CellOrigin(2, 2));
        Assert.Equal(new Vector2(30 + (2 * 22.5f), (4 * 26) + 13), odd.Size);
    }

    [Case]
    public static void Every_interior_hexagon_has_six_neighbours_one_tile_width_away_in_all_four_staggers()
    {
        // The defining property of a hexagonal grid, which a wrong stagger rule breaks: the six cells that share an edge with a cell have their centres one distance away, the distance between
        // the centres of two regular hexagons side by side. 26 by 30 with a side of 15 is a regular hexagon to within 0.02 (26 is the whole-number width of one 25.98 wide).
        var tolerance = Renderer2DTolerances.Get("hex-neighbour-distance");
        foreach (var axis in new[] { TilemapStaggerAxis.Y, TilemapStaggerAxis.X })
        {
            foreach (var index in new[] { TilemapStaggerIndex.Odd, TilemapStaggerIndex.Even })
            {
                var (tw, th) = axis == TilemapStaggerAxis.Y ? (26, 30) : (30, 26);
                var grid = Hex(axis, index, 8, 8, tw, th, 15);
                var across = 26f;
                for (var row = 2; row < 6; row++)
                {
                    for (var column = 2; column < 6; column++)
                    {
                        var centre = Centre(grid, column, row);
                        foreach (var (nc, nr) in NeighboursOf(axis, index, column, row))
                        {
                            Assert.Near(across, Vector2.Distance(centre, Centre(grid, nc, nr)), tolerance, $"{axis} {index} cell {column},{row} to {nc},{nr}");
                        }
                    }
                }
            }
        }
    }

    /// <summary>The six cells that share an edge with (column, row): the offset coordinates the stagger gives them, which the picture of the grid fixes without any formula.</summary>
    private static IEnumerable<(int Column, int Row)> NeighboursOf(TilemapStaggerAxis axis, TilemapStaggerIndex index, int column, int row)
    {
        var oddIsShifted = index == TilemapStaggerIndex.Odd;
        if (axis == TilemapStaggerAxis.Y)
        {
            // Rows are shifted right; a cell in a shifted row touches the columns c and c + 1 of the rows above and below, and one in an unshifted row touches c - 1 and c.
            var shifted = (row % 2 == 1) == oddIsShifted;
            var (left, right) = shifted ? (column, column + 1) : (column - 1, column);
            return [(column - 1, row), (column + 1, row), (left, row - 1), (right, row - 1), (left, row + 1), (right, row + 1)];
        }
        else
        {
            var shifted = (column % 2 == 1) == oddIsShifted;
            var (up, down) = shifted ? (row, row + 1) : (row - 1, row);
            return [(column, row - 1), (column, row + 1), (column - 1, up), (column - 1, down), (column + 1, up), (column + 1, down)];
        }
    }

    private static Vector2 Centre(in TileGrid grid, int column, int row) => grid.CellOrigin(column, row) + new Vector2(grid.TileWidth / 2f, grid.TileHeight / 2f);

    [Case]
    public static void Neighbouring_isometric_and_orthogonal_cells_are_one_step_apart_everywhere()
    {
        // An orthogonal cell's right neighbour is (tw, 0) away and the one below (0, th); an isometric one's right neighbour is (tw/2, th/2) away and the one below (-tw/2, th/2).
        var rng = new SeededRandom(CaseSeed.Use());
        for (var trial = 0; trial < 50; trial++)
        {
            var width = 2 + rng.NextInt(20);
            var height = 2 + rng.NextInt(20);
            var tw = 2 * (2 + rng.NextInt(30));
            var th = 2 * (2 + rng.NextInt(30));
            var ortho = Ortho(width, height, tw, th);
            var iso = Iso(width, height, tw, th);
            var c = rng.NextInt(width - 1);
            var r = rng.NextInt(height - 1);

            Assert.Equal(new Vector2(tw, 0), ortho.CellOrigin(c + 1, r) - ortho.CellOrigin(c, r), $"orthogonal right {c},{r}");
            Assert.Equal(new Vector2(0, th), ortho.CellOrigin(c, r + 1) - ortho.CellOrigin(c, r), $"orthogonal down {c},{r}");
            Assert.Equal(new Vector2(tw / 2f, th / 2f), iso.CellOrigin(c + 1, r) - iso.CellOrigin(c, r), $"isometric right {c},{r}");
            Assert.Equal(new Vector2(-tw / 2f, th / 2f), iso.CellOrigin(c, r + 1) - iso.CellOrigin(c, r), $"isometric down {c},{r}");

            // Every cell lies inside the map's box, and the box is no larger than the cells need.
            foreach (var grid in new[] { ortho, iso })
            {
                var size = grid.Size;
                float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
                for (var row = 0; row < height; row++)
                {
                    for (var column = 0; column < width; column++)
                    {
                        var origin = grid.CellOrigin(column, row);
                        minX = Math.Min(minX, origin.X);
                        minY = Math.Min(minY, origin.Y);
                        maxX = Math.Max(maxX, origin.X + tw);
                        maxY = Math.Max(maxY, origin.Y + th);
                    }
                }

                Assert.Equal(new Vector4(0, 0, size.X, size.Y), new Vector4(minX, minY, maxX, maxY), $"{grid.Orientation} box of {width}x{height}");
            }
        }
    }

    [Case]
    public static void A_flipped_tile_sends_each_corner_of_its_image_where_the_Tiled_flags_say()
    {
        // A 4 wide, 2 tall image, corners named by where they are in the image, as (x, y) with y up from the bottom left. The diagonal flip goes first (a transpose about the diagonal from the
        // top left to the bottom right, which makes the image 2 wide and 4 tall), then the horizontal, then the vertical. Worked by hand; the three quarter turns are the check on them:
        // the diagonal and horizontal flips together turn the image a quarter clockwise, which takes its top left corner to the top right, and so on.
        var corners = new Vector2[] { new(0, 0), new(4, 0), new(0, 2), new(4, 2) };
        var expected = new Dictionary<TileFlip, Vector2[]>
        {
            [TileFlip.None] = [new(0, 0), new(4, 0), new(0, 2), new(4, 2)],
            [TileFlip.Horizontal] = [new(4, 0), new(0, 0), new(4, 2), new(0, 2)],
            [TileFlip.Vertical] = [new(0, 2), new(4, 2), new(0, 0), new(4, 0)],
            [TileFlip.Horizontal | TileFlip.Vertical] = [new(4, 2), new(0, 2), new(4, 0), new(0, 0)],
            [TileFlip.Diagonal] = [new(2, 4), new(2, 0), new(0, 4), new(0, 0)],
            [TileFlip.Diagonal | TileFlip.Horizontal] = [new(0, 4), new(0, 0), new(2, 4), new(2, 0)],
            [TileFlip.Diagonal | TileFlip.Vertical] = [new(2, 0), new(2, 4), new(0, 0), new(0, 4)],
            [TileFlip.Diagonal | TileFlip.Horizontal | TileFlip.Vertical] = [new(0, 0), new(0, 4), new(2, 0), new(2, 4)],
        };

        foreach (var (flip, destinations) in expected)
        {
            var matrix = TileGeometry.FlipMatrix(flip, 4, 2);
            for (var i = 0; i < corners.Length; i++)
            {
                Assert.Equal(destinations[i], Vector2.Transform(corners[i], matrix), $"{flip}: corner {corners[i]}");
            }
        }
    }

    [Case]
    public static void A_tiles_reach_is_the_box_its_image_can_cover_in_any_flip()
    {
        // A 24 wide, 32 tall tile in 16 by 16 cells, drawn 3 pixels right and 2 up from the bottom left of its cell: unflipped it covers x 3 to 27 and y -18 to 14 of the cell (which is 16
        // tall, so the bottom is at 16 - 2); turned a quarter it is 32 wide and 24 tall and would reach x 3 to 35 and y -10 to 14. The reach holds both.
        var reach = TileGeometry.Reach(16, 24, 32, 3, -2);

        Assert.Equal(new TileReach(3, -18, 35, 14), reach);
        Assert.Equal(new TileReach(-2, -18, 35, 16), reach.Union(TileGeometry.Reach(16, 16, 16, -2, 0)));
    }

    [Case]
    public static void The_columns_a_row_narrows_to_hold_every_cell_whose_tile_is_in_view_and_not_many_more()
    {
        var rng = new SeededRandom(CaseSeed.Use());
        var narrowable = 0;
        var wholeRows = 0;
        for (var trial = 0; trial < 300; trial++)
        {
            var grid = RandomGrid(ref rng);
            var tileWidth = (grid.TileWidth / 2) + rng.NextInt(grid.TileWidth);
            var tileHeight = (grid.TileHeight / 2) + rng.NextInt(grid.TileHeight);
            var reach = TileGeometry.Reach(grid.TileHeight, tileWidth, tileHeight, rng.NextInt(9) - 4, rng.NextInt(9) - 4);
            var size = grid.Size;
            var x0 = ((float)rng.NextDouble() * (size.X + 80)) - 40;
            var y0 = ((float)rng.NextDouble() * (size.Y + 80)) - 40;
            var view = new Vector4(x0, y0, x0 + ((float)rng.NextDouble() * size.X * 0.6f), y0 + ((float)rng.NextDouble() * size.Y * 0.6f));

            for (var row = 0; row < grid.Height; row++)
            {
                var inView = new List<int>();
                for (var column = 0; column < grid.Width; column++)
                {
                    var origin = grid.CellOrigin(column, row);
                    var overlaps = origin.X + reach.Right >= view.X && origin.X + reach.Left <= view.Z && origin.Y + reach.Bottom >= view.Y && origin.Y + reach.Top <= view.W;
                    if (overlaps)
                    {
                        inView.Add(column);
                    }
                }

                var any = TileGeometry.VisibleColumns(grid, row, reach, view, out var first, out var last);
                var context = $"{grid.Orientation}/{grid.StaggerAxis}/{grid.StaggerIndex} {grid.Width}x{grid.Height} row {row} view {view}";
                if (!any)
                {
                    Assert.Equal(0, inView.Count, "no columns reported but cells are in view: " + context);
                    continue;
                }

                Assert.True(first >= 0 && last < grid.Width && first <= last, $"the range {first}..{last} is outside the grid: {context}");
                foreach (var column in inView)
                {
                    Assert.True(column >= first && column <= last, $"column {column} is in view but not in {first}..{last}: {context}");
                }

                var count = last - first + 1;
                Assert.True(count <= (2 * inView.Count) + 2, $"{count} columns for {inView.Count} in view: {context}");
                if (grid.Width >= 8)
                {
                    narrowable++;
                    if (count == grid.Width)
                    {
                        wholeRows++;
                    }
                }
            }
        }

        // The Case's own guard against passing by never narrowing: most rows of a wide map seen through a view of a fraction of it must be cut short.
        Assert.True(narrowable > 100 && wholeRows * 4 < narrowable, $"{wholeRows} of {narrowable} rows were not narrowed at all");
    }

    private static TileGrid RandomGrid(ref SeededRandom rng)
    {
        var width = 1 + rng.NextInt(30);
        var height = 1 + rng.NextInt(30);
        var tw = 2 * (4 + rng.NextInt(16));
        var th = 2 * (4 + rng.NextInt(16));
        switch (rng.NextInt(4))
        {
            case 0:
                return Ortho(width, height, tw, th);
            case 1:
                return Iso(width, height, tw, th);
            case 2:
                return Hex(TilemapStaggerAxis.Y, rng.NextInt(2) == 0 ? TilemapStaggerIndex.Odd : TilemapStaggerIndex.Even, width, height, tw, th, 2 * (1 + rng.NextInt(th / 2 - 1)));
            default:
                return Hex(TilemapStaggerAxis.X, rng.NextInt(2) == 0 ? TilemapStaggerIndex.Odd : TilemapStaggerIndex.Even, width, height, tw, th, 2 * (1 + rng.NextInt(tw / 2 - 1)));
        }
    }
}
