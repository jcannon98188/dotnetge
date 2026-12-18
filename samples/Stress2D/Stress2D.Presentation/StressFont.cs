using System;

namespace Stress2D.Presentation;

/// <summary>
/// The font of the on-screen counter (ADR 0045): 3 by 5 pixel glyphs for exactly the characters <see cref="Stress2D.StressReadout"/> writes, each baked as an image of the atlas and drawn as one sprite. A font file
/// would make the demo carry data and a text renderer, and the browser Launcher has no font to give; a bitmap font in the source draws the same on every Backend. A character the font lacks draws as nothing.
/// </summary>
public static class StressFont
{
    /// <summary>The width of a glyph in pixels.</summary>
    public const int GlyphWidth = 3;

    /// <summary>The height of a glyph in pixels.</summary>
    public const int GlyphHeight = 5;

    /// <summary>The characters the font draws, in the order of <see cref="Rows"/>: the digits, the capital letters of the counter's words, the space, the point, the colon, the slash and the hyphen.</summary>
    public const string Characters = "0123456789ABCDEFGHIKLMNOPRSTUVY .:/-";

    private static readonly string[][] Rows = Build();

    /// <summary>The index of <paramref name="c"/> in <see cref="Characters"/>, or -1.</summary>
    public static int IndexOf(char c) => Characters.IndexOf(c, StringComparison.Ordinal);

    /// <summary>True when the font draws <paramref name="c"/> (the space is drawn, as nothing).</summary>
    public static bool Draws(char c) => IndexOf(c) >= 0;

    /// <summary>True when the glyph at <paramref name="index"/> has its pixel at column <paramref name="x"/>, row <paramref name="y"/> (row 0 on top) lit.</summary>
    public static bool Pixel(int index, int x, int y) => Rows[index][y][x] == '#';

    /// <summary>True when the glyph at <paramref name="index"/> lights any pixel (a space does not).</summary>
    public static bool HasInk(int index)
    {
        foreach (var row in Rows[index])
        {
            if (row.Contains('#', StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string[][] Build()
    {
        string[][] rows =
        [
            ["###", "#.#", "#.#", "#.#", "###"],
            [".#.", "##.", ".#.", ".#.", "###"],
            ["###", "..#", "###", "#..", "###"],
            ["###", "..#", "###", "..#", "###"],
            ["#.#", "#.#", "###", "..#", "..#"],
            ["###", "#..", "###", "..#", "###"],
            ["###", "#..", "###", "#.#", "###"],
            ["###", "..#", "..#", ".#.", ".#."],
            ["###", "#.#", "###", "#.#", "###"],
            ["###", "#.#", "###", "..#", "###"],
            [".#.", "#.#", "###", "#.#", "#.#"],
            ["##.", "#.#", "##.", "#.#", "##."],
            [".##", "#..", "#..", "#..", ".##"],
            ["##.", "#.#", "#.#", "#.#", "##."],
            ["###", "#..", "##.", "#..", "###"],
            ["###", "#..", "##.", "#..", "#.."],
            [".##", "#..", "#.#", "#.#", ".##"],
            ["#.#", "#.#", "###", "#.#", "#.#"],
            ["###", ".#.", ".#.", ".#.", "###"],
            ["#.#", "#.#", "##.", "#.#", "#.#"],
            ["#..", "#..", "#..", "#..", "###"],
            ["#.#", "###", "###", "#.#", "#.#"],
            ["###", "#.#", "#.#", "#.#", "#.#"],
            [".#.", "#.#", "#.#", "#.#", ".#."],
            ["##.", "#.#", "##.", "#..", "#.."],
            ["##.", "#.#", "##.", "#.#", "#.#"],
            [".##", "#..", ".#.", "..#", "##."],
            ["###", ".#.", ".#.", ".#.", ".#."],
            ["#.#", "#.#", "#.#", "#.#", "###"],
            ["#.#", "#.#", "#.#", "#.#", ".#."],
            ["#.#", "#.#", ".#.", ".#.", ".#."],
            ["...", "...", "...", "...", "..."],
            ["...", "...", "...", "...", ".#."],
            ["...", ".#.", "...", ".#.", "..."],
            ["..#", "..#", ".#.", "#..", "#.."],
            ["...", "...", "###", "...", "..."],
        ];
        if (rows.Length != Characters.Length)
        {
            throw new InvalidOperationException("The font has " + rows.Length + " glyphs for " + Characters.Length + " characters.");
        }

        return rows;
    }
}
