using System;

namespace DotNetGE.Text.Unicode;

internal static class CodePoints
{
    /// <summary>
    /// Reads the code point that starts at <paramref name="index"/> in UTF-16 text. A lone surrogate is returned as itself (length 1),
    /// so malformed text still segments.
    /// </summary>
    public static int Decode(ReadOnlySpan<char> text, int index, out int length)
    {
        var first = text[index];
        if (char.IsHighSurrogate(first) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
        {
            length = 2;
            return char.ConvertToUtf32(first, text[index + 1]);
        }

        length = 1;
        return first;
    }
}
