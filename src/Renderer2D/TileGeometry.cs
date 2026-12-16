using System;
using System.Numerics;
using DotNetGE.Graphics;

namespace DotNetGE.Renderer2D;

/// <summary>
/// The shape of a tile grid in the map's own pixels, which run right and down from the map's top-left corner like Tiled's (ADR 0010, ADR 0023): where each cell sits and how big the whole map is, for the
/// orthogonal, isometric and hexagonal projections.
/// </summary>
/// <param name="Orientation">The projection.</param>
/// <param name="StaggerAxis">Hexagonal grids only: the axis whose alternate lines are shifted.</param>
/// <param name="StaggerIndex">Hexagonal grids only: which of the alternate lines are shifted.</param>
/// <param name="Width">Cells across.</param>
/// <param name="Height">Cells down.</param>
/// <param name="TileWidth">The width of a cell in pixels.</param>
/// <param name="TileHeight">The height of a cell in pixels.</param>
/// <param name="HexSideLength">Hexagonal grids only: the length of the side of a hexagon that is parallel to the staggered axis, which sets how far lines are packed together.</param>
[UnstableApi]
public readonly record struct TileGrid(
    TilemapOrientation Orientation,
    TilemapStaggerAxis StaggerAxis,
    TilemapStaggerIndex StaggerIndex,
    int Width,
    int Height,
    int TileWidth,
    int TileHeight,
    int HexSideLength)
{
    /// <summary>The top-left corner of the box a cell is laid out in, which is where the cell's tile is anchored by its bottom-left (the tile is drawn upward from the bottom of the box).</summary>
    public Vector2 CellOrigin(int column, int row)
    {
        var (left, top) = Origin(column, row);
        return new Vector2((float)left, (float)top);
    }

    /// <summary>The width and height of the box that holds every cell.</summary>
    public Vector2 Size
    {
        get
        {
            switch (Orientation)
            {
                case TilemapOrientation.Isometric:
                    return new Vector2((Width + Height) * (TileWidth / 2f), (Width + Height) * (TileHeight / 2f));
                case TilemapOrientation.Hexagonal when StaggerAxis == TilemapStaggerAxis.Y:
                    return new Vector2((Width * TileWidth) + (HasShiftedLine(Height) ? TileWidth / 2f : 0), TileHeight + ((Height - 1) * (TileHeight + HexSideLength) / 2f));
                case TilemapOrientation.Hexagonal:
                    return new Vector2(TileWidth + ((Width - 1) * (TileWidth + HexSideLength) / 2f), (Height * TileHeight) + (HasShiftedLine(Width) ? TileHeight / 2f : 0));
                default:
                    return new Vector2(Width * TileWidth, Height * TileHeight);
            }
        }
    }

    internal bool IsShifted(int line) => (line % 2 == 1) == (StaggerIndex == TilemapStaggerIndex.Odd);

    private bool HasShiftedLine(int lines) => StaggerIndex == TilemapStaggerIndex.Even || lines > 1;

    private (double Left, double Top) Origin(int column, int row)
    {
        double tw = TileWidth;
        double th = TileHeight;
        switch (Orientation)
        {
            case TilemapOrientation.Isometric:
                return ((column - row + Height - 1) * tw / 2, (column + row) * th / 2);
            case TilemapOrientation.Hexagonal when StaggerAxis == TilemapStaggerAxis.Y:
                return ((column * tw) + (IsShifted(row) ? tw / 2 : 0), row * (th + HexSideLength) / 2);
            case TilemapOrientation.Hexagonal:
                return (column * (tw + HexSideLength) / 2, (row * th) + (IsShifted(column) ? th / 2 : 0));
            default:
                return (column * tw, row * th);
        }
    }

    /// <summary>
    /// The cell origin as an affine function of the column along one row: <c>Left0 + (LeftStep * column)</c> and <c>Top0 + (TopStep * column)</c>, with the top allowed to be anywhere up to
    /// <c>TopSlack</c> lower because a flat-topped hexagonal grid shifts every other column.
    /// </summary>
    internal (double Left0, double LeftStep, double Top0, double TopStep, double TopSlack) Row(int row)
    {
        double tw = TileWidth;
        double th = TileHeight;
        switch (Orientation)
        {
            case TilemapOrientation.Isometric:
                return ((Height - 1 - row) * tw / 2, tw / 2, row * th / 2, th / 2, 0);
            case TilemapOrientation.Hexagonal when StaggerAxis == TilemapStaggerAxis.Y:
                return (IsShifted(row) ? tw / 2 : 0, tw, row * (th + HexSideLength) / 2, 0, 0);
            case TilemapOrientation.Hexagonal:
                return (0, (tw + HexSideLength) / 2, row * th, 0, th / 2);
            default:
                return (0, tw, row * th, 0, 0);
        }
    }
}

/// <summary>How far the tiles of a layer reach from the origin of their cell, in the map's pixels with y down, in every flip: the box that holds them all. Used to decide which cells a view can see.</summary>
/// <param name="Left">The smallest x relative to the cell origin.</param>
/// <param name="Top">The smallest y relative to the cell origin.</param>
/// <param name="Right">The largest x relative to the cell origin.</param>
/// <param name="Bottom">The largest y relative to the cell origin.</param>
[UnstableApi]
public readonly record struct TileReach(float Left, float Top, float Right, float Bottom)
{
    /// <summary>The box that holds both.</summary>
    public TileReach Union(TileReach other) =>
        new(MathF.Min(Left, other.Left), MathF.Min(Top, other.Top), MathF.Max(Right, other.Right), MathF.Max(Bottom, other.Bottom));
}

/// <summary>The pure arithmetic of drawing a tile layer: how a flip turns a tile, which tiles a view can see (ADR 0010).</summary>
[UnstableApi]
public static class TileGeometry
{
    /// <summary>
    /// The matrix that turns a tile image of <paramref name="width"/> by <paramref name="height"/> pixels, laid out with its bottom-left corner at the origin and y up, as its flip flags say: the diagonal
    /// flip first (which swaps the width and the height), then the horizontal, then the vertical. The result sits at the origin too. Row-vector convention, like <see cref="Matrix3x2"/>.
    /// </summary>
    public static Matrix3x2 FlipMatrix(TileFlip flip, float width, float height)
    {
        var matrix = Matrix3x2.Identity;
        var w = width;
        var h = height;
        if ((flip & TileFlip.Diagonal) != 0)
        {
            matrix = new Matrix3x2(0, -1, -1, 0, h, w);
            (w, h) = (h, w);
        }

        if ((flip & TileFlip.Horizontal) != 0)
        {
            matrix *= new Matrix3x2(-1, 0, 0, 1, w, 0);
        }

        if ((flip & TileFlip.Vertical) != 0)
        {
            matrix *= new Matrix3x2(1, 0, 0, -1, 0, h);
        }

        return matrix;
    }

    /// <summary>
    /// The box a tile of <paramref name="width"/> by <paramref name="height"/> pixels can cover, whatever its flip, relative to the origin of its cell: it hangs from the bottom of the cell
    /// (<paramref name="cellHeight"/> down) and is moved by the tileset's offset.
    /// </summary>
    public static TileReach Reach(int cellHeight, int width, int height, int offsetX, int offsetY)
    {
        var side = Math.Max(width, height);
        return new TileReach(offsetX, cellHeight + offsetY - side, offsetX + side, cellHeight + offsetY);
    }

    /// <summary>
    /// The columns of a row whose tiles can overlap the view, as the first and the last of a range that may include a few that do not (and, in a flat-topped hexagonal grid, the other parity of column)
    /// but never leaves out one that does.
    /// </summary>
    /// <param name="grid">The grid.</param>
    /// <param name="row">The row.</param>
    /// <param name="reach">How far tiles reach from their cells.</param>
    /// <param name="view">The visible box in the map's pixels: left, top, right, bottom.</param>
    /// <param name="first">The first column.</param>
    /// <param name="last">The last column.</param>
    /// <returns>False when no cell of the row can be seen.</returns>
    public static bool VisibleColumns(in TileGrid grid, int row, TileReach reach, Vector4 view, out int first, out int last)
    {
        first = 0;
        last = grid.Width - 1;
        if (grid.Width <= 0)
        {
            return false;
        }

        if (!float.IsFinite(view.X) || !float.IsFinite(view.Y) || !float.IsFinite(view.Z) || !float.IsFinite(view.W))
        {
            return true;
        }

        var (left0, leftStep, top0, topStep, topSlack) = grid.Row(row);
        double lo = 0;
        double hi = grid.Width - 1;

        // The cell is seen when its box overlaps the view on both axes: each overlap is a pair of inequalities that are linear in the column, so each is an interval of columns.
        // A little is added to either end so that rounding never costs a column.
        const double Epsilon = 1e-4;
        lo = Math.Max(lo, ((view.X - reach.Right - left0) / leftStep) - Epsilon);
        hi = Math.Min(hi, ((view.Z - reach.Left - left0) / leftStep) + Epsilon);

        var bottom = top0 + topSlack + reach.Bottom;
        var top = top0 + reach.Top;
        if (topStep > 0)
        {
            lo = Math.Max(lo, ((view.Y - reach.Bottom - top0) / topStep) - Epsilon);
            hi = Math.Min(hi, ((view.W - reach.Top - top0) / topStep) + Epsilon);
        }
        else if (bottom < view.Y || top > view.W)
        {
            return false;
        }

        if (!(lo <= hi))
        {
            return false;
        }

        first = (int)Math.Max(0, Math.Ceiling(lo));
        last = (int)Math.Min(grid.Width - 1, Math.Floor(hi));
        return first <= last;
    }
}
