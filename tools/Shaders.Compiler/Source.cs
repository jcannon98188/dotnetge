using System;
using System.Collections.Generic;
using System.Globalization;

namespace DotNetGE.Shaders.Compiler;

/// <summary>A range of the Shader source with its one-based line and column (UTF-16 code units) of the first character.</summary>
public readonly record struct SourceSpan(int Start, int Length, int Line, int Column)
{
    /// <summary>The end offset of the span.</summary>
    public int End => Start + Length;

    /// <summary>The smallest span that covers both spans.</summary>
    public SourceSpan To(SourceSpan other)
    {
        var start = Math.Min(Start, other.Start);
        var end = Math.Max(End, other.End);
        var first = Start <= other.Start ? this : other;
        return new SourceSpan(start, end - start, first.Line, first.Column);
    }

    /// <inheritdoc/>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Line}:{Column}");
}

/// <summary>The text of one Shader with a line table, so offsets map to lines and columns.</summary>
internal sealed class SourceText
{
    private readonly List<int> _lineStarts = [0];

    public SourceText(string text)
    {
        Text = text;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
            {
                i++;
                _lineStarts.Add(i + 1);
            }
            else if (IsLineBreak(c))
            {
                _lineStarts.Add(i + 1);
            }
        }
    }

    public string Text { get; }

    public int Length => Text.Length;

    public static bool IsLineBreak(char c) => c is '\n' or '\v' or '\f' or '\r' or '\u0085' or '\u2028' or '\u2029';

    public SourceSpan Span(int start, int length)
    {
        start = Math.Clamp(start, 0, Text.Length);
        var index = _lineStarts.BinarySearch(start);
        if (index < 0)
        {
            index = ~index - 1;
        }

        return new SourceSpan(start, Math.Max(0, length), index + 1, start - _lineStarts[index] + 1);
    }
}
