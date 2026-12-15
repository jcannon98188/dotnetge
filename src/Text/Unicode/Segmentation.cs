using System;

namespace DotNetGE.Text.Unicode;

/// <summary>
/// Text segmentation by the Unicode algorithms (UAX #29 graphemes and words, UAX #14 line breaking), in managed code over our own generated
/// Unicode 17 data (ADR 0015), so the results are the same on CoreCLR, NativeAOT and Mono WASM.
/// </summary>
/// <remarks>
/// Each method fills a span of <c>text.Length + 1</c> entries, one per UTF-16 position <c>0..Length</c>, that says whether a boundary sits
/// before the character at that position (position <c>Length</c> is the end of the text). Positions inside a surrogate pair are never
/// boundaries. The three algorithms are exact against the Unicode conformance files (<c>GraphemeBreakTest</c>, <c>WordBreakTest</c>,
/// <c>LineBreakTest</c>).
/// </remarks>
public static class Segmentation
{
    /// <summary>
    /// Finds extended grapheme cluster boundaries. For non-empty text positions 0 and <c>Length</c> are boundaries; for empty text there are none.
    /// </summary>
    /// <param name="text">The UTF-16 text.</param>
    /// <param name="boundaries">At least <c>text.Length + 1</c> entries; the first <c>text.Length + 1</c> are overwritten.</param>
    public static void GraphemeBoundaries(ReadOnlySpan<char> text, Span<bool> boundaries)
    {
        RequireLength(text, boundaries.Length, nameof(boundaries));
        GraphemeBreaker.Find(text, boundaries);
    }

    /// <summary>
    /// Finds word boundaries by the UAX #29 default rules. For non-empty text positions 0 and <c>Length</c> are boundaries; for empty text there are none.
    /// Dictionary-based segmentation (Thai, Khmer and so on) is not part of V1 (ADR 0026).
    /// </summary>
    /// <param name="text">The UTF-16 text.</param>
    /// <param name="boundaries">At least <c>text.Length + 1</c> entries; the first <c>text.Length + 1</c> are overwritten.</param>
    public static void WordBoundaries(ReadOnlySpan<char> text, Span<bool> boundaries)
    {
        RequireLength(text, boundaries.Length, nameof(boundaries));
        WordBreaker.Find(text, boundaries);
    }

    /// <summary>
    /// Finds line break opportunities by the UAX #14 default rules. Position 0 is never a break; the position at <c>Length</c> is always
    /// <see cref="LineBreakOpportunity.Mandatory"/> for non-empty text (rule LB3). For empty text the single entry is <see cref="LineBreakOpportunity.None"/>.
    /// </summary>
    /// <param name="text">The UTF-16 text.</param>
    /// <param name="opportunities">At least <c>text.Length + 1</c> entries; the first <c>text.Length + 1</c> are overwritten.</param>
    public static void LineBreaks(ReadOnlySpan<char> text, Span<LineBreakOpportunity> opportunities)
    {
        RequireLength(text, opportunities.Length, nameof(opportunities));
        LineBreaker.Find(text, opportunities);
    }

    private static void RequireLength(ReadOnlySpan<char> text, int length, string parameterName)
    {
        if (length < text.Length + 1)
        {
            throw new ArgumentException("The result span needs text.Length + 1 entries.", parameterName);
        }
    }
}
