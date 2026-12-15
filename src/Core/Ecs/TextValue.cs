using System;

namespace DotNetGE.Ecs;

/// <summary>
/// A styled run of a text value: plain data only (colour, size, weight and an Asset Id), so a span holds no handles and a Reload migrates
/// nothing in the store (ADR 0018). A zero size, weight or font means "inherit".
/// </summary>
public readonly struct TextSpan : IEquatable<TextSpan>
{
    /// <summary>Creates a span covering <paramref name="length"/> UTF-16 code units from <paramref name="start"/>.</summary>
    public TextSpan(int start, int length, uint color, float size, ushort weight, ulong font)
    {
        Start = start;
        Length = length;
        Color = color;
        Size = size;
        Weight = weight;
        Font = font;
    }

    /// <summary>The index of the first UTF-16 code unit.</summary>
    public int Start { get; }

    /// <summary>The number of UTF-16 code units.</summary>
    public int Length { get; }

    /// <summary>The colour as 0xRRGGBBAA.</summary>
    public uint Color { get; }

    /// <summary>The font size, or 0 to inherit.</summary>
    public float Size { get; }

    /// <summary>The font weight (1 to 1000), or 0 to inherit.</summary>
    public ushort Weight { get; }

    /// <summary>The Asset Id of the font family, or 0 to inherit.</summary>
    public ulong Font { get; }

    /// <inheritdoc />
    public bool Equals(TextSpan other) =>
        Start == other.Start && Length == other.Length && Color == other.Color && BitConverter.SingleToUInt32Bits(Size) == BitConverter.SingleToUInt32Bits(other.Size)
        && Weight == other.Weight && Font == other.Font;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is TextSpan other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Start, Length, Color, BitConverter.SingleToUInt32Bits(Size), Weight, Font);

    /// <summary>True when every field is equal.</summary>
    public static bool operator ==(TextSpan left, TextSpan right) => left.Equals(right);

    /// <summary>True when any field differs.</summary>
    public static bool operator !=(TextSpan left, TextSpan right) => !left.Equals(right);
}

/// <summary>An immutable text value of the <see cref="TextStore"/>: a UTF-16 string and its styled spans. Two values with the same content are equal.</summary>
public sealed class TextValue : IEquatable<TextValue>
{
    private readonly TextSpan[] _spans;

    /// <summary>Creates a value, copying <paramref name="spans"/>.</summary>
    /// <exception cref="ArgumentException">A span lies outside the text.</exception>
    public TextValue(string text, ReadOnlySpan<TextSpan> spans = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        foreach (var span in spans)
        {
            if (span.Start < 0 || span.Length < 0 || span.Start > text.Length - span.Length)
            {
                throw new ArgumentException($"The span {span.Start}+{span.Length} lies outside the {text.Length}-character text.", nameof(spans));
            }
        }

        Text = text;
        _spans = spans.ToArray();
    }

    /// <summary>The characters.</summary>
    public string Text { get; }

    /// <summary>The styled runs, in the order they were given.</summary>
    public ReadOnlySpan<TextSpan> Spans => _spans;

    /// <inheritdoc />
    public bool Equals(TextValue? other) => other is not null && string.Equals(Text, other.Text, StringComparison.Ordinal) && _spans.AsSpan().SequenceEqual(other._spans);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as TextValue);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Text, _spans.Length);

    /// <inheritdoc />
    public override string ToString() => Text;
}
