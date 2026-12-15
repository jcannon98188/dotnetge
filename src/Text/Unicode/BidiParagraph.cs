using System;

namespace DotNetGE.Text.Unicode;

/// <summary>
/// One paragraph resolved by the Unicode Bidirectional Algorithm (UAX #9, Unicode 17) in managed code over our own generated Unicode data
/// (ADR 0015): the embedding level of every character, then per line the levels after rule L1 and the visual order of rule L2.
/// </summary>
/// <remarks>
/// <para>
/// A paragraph is one run of text with no paragraph separator inside (rule P1 is the caller's job). Positions are UTF-16 units; a surrogate
/// pair is one character and both its units have the same level. Rules L3 (combining marks) and L4 (mirroring) are for the shaper and the
/// renderer, not here.
/// </para>
/// <para>
/// Characters removed by rule X9 (the embedding and override controls and boundary neutrals, see <see cref="IsRemoved"/>) take part in
/// nothing; their levels are only there so that every position has one.
/// </para>
/// </remarks>
public sealed class BidiParagraph
{
    private readonly byte[] _levels;
    private readonly BidiClass[] _classes;
    private readonly int[]? _elementStarts;

    private BidiParagraph(byte paragraphLevel, byte[] levels, BidiClass[] classes, int[]? elementStarts)
    {
        ParagraphLevel = paragraphLevel;
        _levels = levels;
        _classes = classes;
        _elementStarts = elementStarts;
    }

    /// <summary>The paragraph embedding level: 0 for left to right, 1 for right to left.</summary>
    public byte ParagraphLevel { get; }

    /// <summary>The number of UTF-16 units (or bidirectional classes) in the paragraph.</summary>
    public int Length => _levels.Length;

    /// <summary>The resolved embedding level of each unit before rule L1 (as if the paragraph were laid out on one line, trailing whitespace not yet reset).</summary>
    public ReadOnlySpan<byte> Levels => _levels;

    /// <summary>Resolves the paragraph of <paramref name="text"/>, with brackets paired by their code points.</summary>
    public static BidiParagraph Create(ReadOnlySpan<char> text, BidiDirection direction = BidiDirection.Auto)
    {
        var classes = new BidiClass[text.Length];
        var codePoints = new int[text.Length];
        var starts = new int[text.Length + 1];
        var count = 0;
        var index = 0;
        while (index < text.Length)
        {
            var codePoint = CodePoints.Decode(text, index, out var length);
            starts[count] = index;
            codePoints[count] = codePoint;
            classes[count] = UnicodeData.GetBidiClass(codePoint);
            count++;
            index += length;
        }

        starts[count] = text.Length;
        var hasPairs = count < text.Length;
        Array.Resize(ref classes, count);
        Array.Resize(ref codePoints, count);
        var elementLevels = BidiResolver.Resolve(classes, codePoints, direction, out var paragraphLevel);
        if (!hasPairs)
        {
            return new BidiParagraph(paragraphLevel, elementLevels, classes, null);
        }

        Array.Resize(ref starts, count + 1);
        var unitLevels = new byte[text.Length];
        var unitClasses = new BidiClass[text.Length];
        for (var e = 0; e < count; e++)
        {
            for (var u = starts[e]; u < starts[e + 1]; u++)
            {
                unitLevels[u] = elementLevels[e];
                unitClasses[u] = classes[e];
            }
        }

        return new BidiParagraph(paragraphLevel, unitLevels, unitClasses, starts);
    }

    /// <summary>
    /// Resolves a paragraph given as one bidirectional class per position, for text whose classes come from elsewhere. There are no code
    /// points, so no brackets are paired (rule N0 is skipped).
    /// </summary>
    public static BidiParagraph Create(ReadOnlySpan<BidiClass> classes, BidiDirection direction = BidiDirection.Auto)
    {
        var copy = classes.ToArray();
        var levels = BidiResolver.Resolve(copy, null, direction, out var paragraphLevel);
        return new BidiParagraph(paragraphLevel, levels, copy, null);
    }

    /// <summary>True when rule X9 removes the character at <paramref name="index"/>: LRE, RLE, LRO, RLO, PDF and boundary neutrals (BN).</summary>
    public bool IsRemoved(int index) => BidiResolver.IsRemoved(_classes[index]);

    /// <summary>
    /// Fills <paramref name="levels"/> with the levels of one line after rule L1: segment and paragraph separators, and the whitespace and
    /// isolate formatting characters before them or at the end of the line, take the paragraph level.
    /// </summary>
    /// <param name="start">The first unit of the line.</param>
    /// <param name="length">The number of units in the line.</param>
    /// <param name="levels">At least <paramref name="length"/> entries.</param>
    public void GetLineLevels(int start, int length, Span<byte> levels)
    {
        RequireLine(start, length);
        if (levels.Length < length)
        {
            throw new ArgumentException("The levels span needs one entry per unit of the line.", nameof(levels));
        }

        _levels.AsSpan(start, length).CopyTo(levels);
        var reset = true;
        for (var i = length - 1; i >= 0; i--)
        {
            var value = _classes[start + i];
            if (value is BidiClass.S or BidiClass.B)
            {
                levels[i] = ParagraphLevel;
                reset = true;
            }
            else if (value is BidiClass.WS or BidiClass.LRI or BidiClass.RLI or BidiClass.FSI or BidiClass.PDI || BidiResolver.IsRemoved(value))
            {
                if (reset)
                {
                    levels[i] = ParagraphLevel;
                }
            }
            else
            {
                reset = false;
            }
        }
    }

    /// <summary>
    /// Fills <paramref name="visualToLogical"/> with the units of one line in visual order from left to right (rule L2). A surrogate pair stays
    /// in logical order. Characters removed by X9 are included; skip them with <see cref="IsRemoved"/>.
    /// </summary>
    /// <param name="start">The first unit of the line; not inside a surrogate pair.</param>
    /// <param name="length">The number of units in the line; the end must not be inside a surrogate pair.</param>
    /// <param name="visualToLogical">At least <paramref name="length"/> entries; receives absolute unit indices.</param>
    public void GetVisualOrder(int start, int length, Span<int> visualToLogical)
    {
        RequireLine(start, length);
        if (visualToLogical.Length < length)
        {
            throw new ArgumentException("The order span needs one entry per unit of the line.", nameof(visualToLogical));
        }

        var lineLevels = new byte[length];
        GetLineLevels(start, length, lineLevels);

        int firstElement;
        int count;
        if (_elementStarts is null)
        {
            firstElement = start;
            count = length;
        }
        else
        {
            firstElement = ElementAt(start);
            count = ElementAt(start + length) - firstElement;
        }

        var order = new int[count];
        var elementLevels = new byte[count];
        var highest = 0;
        var lowestOdd = int.MaxValue;
        for (var e = 0; e < count; e++)
        {
            order[e] = e;
            var unit = (_elementStarts is null ? firstElement + e : _elementStarts[firstElement + e]) - start;
            var level = lineLevels[unit];
            elementLevels[e] = level;
            highest = Math.Max(highest, level);
            if ((level & 1) == 1)
            {
                lowestOdd = Math.Min(lowestOdd, level);
            }
        }

        for (var level = highest; level >= lowestOdd; level--)
        {
            for (var i = 0; i < count;)
            {
                if (elementLevels[order[i]] < level)
                {
                    i++;
                    continue;
                }

                var end = i;
                while (end < count && elementLevels[order[end]] >= level)
                {
                    end++;
                }

                Array.Reverse(order, i, end - i);
                i = end;
            }
        }

        var position = 0;
        for (var i = 0; i < count; i++)
        {
            var element = firstElement + order[i];
            if (_elementStarts is null)
            {
                visualToLogical[position++] = element;
            }
            else
            {
                for (var unit = _elementStarts[element]; unit < _elementStarts[element + 1]; unit++)
                {
                    visualToLogical[position++] = unit;
                }
            }
        }
    }

    private int ElementAt(int unit)
    {
        var found = Array.BinarySearch(_elementStarts!, unit);
        if (found < 0)
        {
            throw new ArgumentException("A line must start and end between characters, not inside a surrogate pair.");
        }

        return found;
    }

    private void RequireLine(int start, int length)
    {
        if (start < 0 || length < 0 || start > _levels.Length - length)
        {
            throw new ArgumentOutOfRangeException(nameof(start), "The line must lie inside the paragraph.");
        }
    }
}
