namespace CrateDash;

/// <summary>An image as pixels: <see cref="Rgba"/> holds <see cref="Width"/> by <see cref="Height"/> texels of four bytes each, the first row at the top.</summary>
public readonly record struct CrateDashImage(int Width, int Height, byte[] Rgba);

/// <summary>
/// The pictures of Crate Dash, made in code so the sample ships no binary art: a wall tile, a crate and the Hero, each drawn at <see cref="PixelsPerUnit"/> pixels to a world unit, so that a
/// <see cref="Visual"/> of the rules (a crate is 0.6 units across, the Hero 0.8 by 1.0, a wall a whole number of units) is a whole number of pixels, and a renderer that draws an image one pixel
/// to a texel puts every edge on a pixel boundary. A Launcher or a Case packs these into an atlas with the Content Build (they go in as PNGs, like any art) and draws one sprite per
/// <see cref="Visual"/>; see <c>CrateDashHost.Visuals</c>.
/// </summary>
public static class CrateDashArt
{
    /// <summary>How many pixels of art make one world unit.</summary>
    public const int PixelsPerUnit = 20;

    /// <summary>The side of a wall tile in pixels: one world unit.</summary>
    public const int TileSize = PixelsPerUnit;

    /// <summary>The width and height of the crate image in pixels: 0.6 units.</summary>
    public const int CrateSize = 12;

    /// <summary>The width of the Hero image in pixels: 0.8 units.</summary>
    public const int HeroWidth = 16;

    /// <summary>The height of the Hero image in pixels: 1.0 unit.</summary>
    public const int HeroHeight = 20;

    private static readonly byte[] Brick = [150, 84, 52];
    private static readonly byte[] Mortar = [84, 48, 32];
    private static readonly byte[] CrateEdge = [110, 66, 20];
    private static readonly byte[] CrateBrace = [166, 104, 40];
    private static readonly byte[] CratePlank = [214, 150, 64];
    private static readonly byte[] Cap = [230, 50, 50];
    private static readonly byte[] Face = [250, 214, 170];
    private static readonly byte[] Eye = [20, 20, 20];
    private static readonly byte[] Body = [50, 110, 220];
    private static readonly byte[] Gap = [20, 30, 70];

    /// <summary>A brick wall tile: two courses with mortar between them, the lower course shifted by half a brick.</summary>
    public static CrateDashImage Wall() => Paint(TileSize, TileSize, (x, y) => y % 10 == 0 || x == (y < 10 ? 0 : 10) ? Mortar : Brick);

    /// <summary>A wooden crate: a dark edge, two braces across the planks.</summary>
    public static CrateDashImage Crate() =>
        Paint(CrateSize, CrateSize, (x, y) => x == 0 || y == 0 || x == CrateSize - 1 || y == CrateSize - 1 ? CrateEdge : x == y || x == CrateSize - 1 - y ? CrateBrace : CratePlank);

    /// <summary>The Hero: a red cap, a face with two eyes, a blue body and a gap between the legs.</summary>
    public static CrateDashImage Hero() =>
        Paint(HeroWidth, HeroHeight, (x, y) =>
            y < 5 ? Cap :
            y < 11 ? (y is 7 or 8) && (x is 4 or 5 or 10 or 11) ? Eye : Face :
            y >= 16 && x is 7 or 8 ? Gap : Body);

    private static CrateDashImage Paint(int width, int height, global::System.Func<int, int, byte[]> colourAt)
    {
        var rgba = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var colour = colourAt(x, y);
                var at = ((y * width) + x) * 4;
                rgba[at] = colour[0];
                rgba[at + 1] = colour[1];
                rgba[at + 2] = colour[2];
                rgba[at + 3] = 255;
            }
        }

        return new CrateDashImage(width, height, rgba);
    }
}
