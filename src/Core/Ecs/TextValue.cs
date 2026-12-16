using System;

namespace DotNetGE.Ecs;

/// <summary>
/// A styled run of a text value: plain data only (colour, size, weight and an Asset Id), so a span holds no handles and a Reload migrates
/// nothing in the store (ADR 0018). A zero colour, size, weight or font means "inherit".
/// </summary>
public readonly struct TextSpan : IEquatable<TextSpan>
{
    /// <summary>Creates a span covering <paramref name="length"/> UTF-16 code units from <paramref name="start"/>.</summary>
    public TextSpan(int start, int length, uint color, float size, ushort weight, ulong font)
        : this(start, length, color, size, weight, font, TextSpanStyle.None, 0f, 0UL, 0UL, 0UL)
    {
    }

    /// <summary>
    /// Creates a span with the whole closed attribute set of ADR 0024: colour, size, size multiplier, font, weight, italic, underline, strikethrough
    /// (<paramref name="style"/>), language, an inline image and a link tag. Language and link are tag ids (see <see cref="TagId"/>), so a span stays plain data.
    /// </summary>
    public TextSpan(int start, int length, uint color, float size, ushort weight, ulong font, TextSpanStyle style, float sizeMultiplier, ulong language, ulong image, ulong link)
    {
        Start = start;
        Length = length;
        Color = color;
        Size = size;
        Weight = weight;
        Font = font;
        Style = style;
        SizeMultiplier = sizeMultiplier;
        Language = language;
        Image = image;
        Link = link;
    }

    /// <summary>The style flags: italic, underline and strikethrough.</summary>
    public TextSpanStyle Style { get; }

    /// <summary>A factor applied to the inherited size, or 0 for none (1 means the same size). It combines with <see cref="Size"/> by multiplying.</summary>
    public float SizeMultiplier { get; }

    /// <summary>The tag id of the span's language (a BCP 47 tag, see <see cref="TagId"/>) that picks the font's language system, or 0 to inherit.</summary>
    public ulong Language { get; }

    /// <summary>The Asset Id of an inline image the span's text stands for, or 0 for none.</summary>
    public ulong Image { get; }

    /// <summary>The tag id of the link the span carries (see <see cref="TagId"/>), or 0 for none. The Game maps the tag back to its own data.</summary>
    public ulong Link { get; }

    /// <summary>The 64-bit id of a tag (a language tag or a link tag): the FNV-1a hash of its UTF-8 bytes, never 0.</summary>
    public static ulong TagId(string tag)
    {
        ArgumentNullException.ThrowIfNull(tag);
        var hash = 0xcbf29ce484222325UL;
        foreach (var b in System.Text.Encoding.UTF8.GetBytes(tag))
        {
            hash ^= b;
            hash *= 0x100000001b3UL;
        }

        return hash == 0 ? 1UL : hash;
    }

    /// <summary>The index of the first UTF-16 code unit.</summary>
    public int Start { get; }

    /// <summary>The number of UTF-16 code units.</summary>
    public int Length { get; }

    /// <summary>The colour as 0xRRGGBBAA, or 0 to inherit.</summary>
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
        && Weight == other.Weight && Font == other.Font && Style == other.Style && BitConverter.SingleToUInt32Bits(SizeMultiplier) == BitConverter.SingleToUInt32Bits(other.SizeMultiplier)
        && Language == other.Language && Image == other.Image && Link == other.Link;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is TextSpan other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Start, Length, Color, BitConverter.SingleToUInt32Bits(Size), Weight, Font);

    /// <summary>True when every field is equal.</summary>
    public static bool operator ==(TextSpan left, TextSpan right) => left.Equals(right);

    /// <summary>True when any field differs.</summary>
    public static bool operator !=(TextSpan left, TextSpan right) => !left.Equals(right);
}

/// <summary>The style flags of a <see cref="TextSpan"/> (ADR 0024). The colour, size, weight, font, language, image and link are fields of the span.</summary>
[Flags]
public enum TextSpanStyle : byte
{
    /// <summary>No flag: the style is inherited.</summary>
    None = 0,

    /// <summary>Italic.</summary>
    Italic = 1,

    /// <summary>Underlined.</summary>
    Underline = 2,

    /// <summary>Struck through.</summary>
    Strikethrough = 4,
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
