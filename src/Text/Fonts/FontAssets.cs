using System;
using System.Collections.Generic;
using System.IO;
using DotNetGE.Assets;

namespace DotNetGE.Text.Fonts;

/// <summary>One face of a <see cref="FontFamily"/>: the font Asset and the weight and slant it stands for.</summary>
[UnstableApi]
public readonly struct FontFamilyFace : IEquatable<FontFamilyFace>
{
    /// <summary>Creates a face.</summary>
    public FontFamilyFace(AssetRef<FontAsset> font, int weight, bool italic)
    {
        Font = font;
        Weight = weight;
        Italic = italic;
    }

    /// <summary>The font of this face.</summary>
    public AssetRef<FontAsset> Font { get; }

    /// <summary>The weight, 1 to 1000 (400 is regular, 700 is bold).</summary>
    public int Weight { get; }

    /// <summary>Whether the face is italic.</summary>
    public bool Italic { get; }

    /// <inheritdoc />
    public bool Equals(FontFamilyFace other) => Font == other.Font && Weight == other.Weight && Italic == other.Italic;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is FontFamilyFace other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Font, Weight, Italic);
}

/// <summary>
/// A Font Family (ADR 0024): the faces of one typeface, each with a weight and an italic flag. Variable fonts are not in V1, so weights and italics are
/// separate faces; the engine picks the nearest face and never synthesises bold or italic.
/// </summary>
[UnstableApi]
public sealed class FontFamily
{
    internal FontFamily(FontFamilyFace[] faces)
    {
        Faces = faces;
    }

    /// <summary>The faces in the order the <c>.fontfamily</c> file lists them.</summary>
    public IReadOnlyList<FontFamilyFace> Faces { get; }

    /// <summary>
    /// The face that best matches <paramref name="weight"/> and <paramref name="italic"/>. The slant comes first: an italic request takes an italic face when
    /// the family has one, and an upright request an upright face; then the weight follows the CSS font matching rule (a request from 400 to 500 tries up to 500,
    /// then lighter, then heavier; a lighter request tries lighter first; a heavier request tries heavier first). A family always has a face to give.
    /// </summary>
    public FontFamilyFace Pick(int weight, bool italic)
    {
        var anyOfSlant = false;
        foreach (var face in Faces)
        {
            if (face.Italic == italic)
            {
                anyOfSlant = true;
                break;
            }
        }

        FontFamilyFace best = default;
        var bestRank = long.MaxValue;
        foreach (var face in Faces)
        {
            if (anyOfSlant && face.Italic != italic)
            {
                continue;
            }

            var rank = Rank(face.Weight, weight);
            if (rank < bestRank)
            {
                best = face;
                bestRank = rank;
            }
        }

        return best;
    }

    // Lower is nearer. The rank orders candidates the way CSS Fonts level 4 section 5.2 does.
    private static long Rank(int candidate, int wanted)
    {
        var distance = Math.Abs(candidate - wanted);
        if (candidate == wanted)
        {
            return 0;
        }

        if (wanted >= 400 && wanted <= 500)
        {
            if (candidate > wanted && candidate <= 500)
            {
                return 1_000L + distance;
            }

            if (candidate < wanted)
            {
                return 10_000L + distance;
            }

            return 100_000L + distance;
        }

        if (wanted < 400)
        {
            return candidate < wanted ? 1_000L + distance : 10_000L + distance;
        }

        return candidate > wanted ? 1_000L + distance : 10_000L + distance;
    }
}

/// <summary>One entry of a <see cref="FontStack"/>.</summary>
[UnstableApi]
public readonly struct FontStackEntry
{
    internal FontStackEntry(AssetId asset, bool bareFont, string[] locales)
    {
        Asset = asset;
        IsBareFont = bareFont;
        Locales = locales;
    }

    /// <summary>The Asset Id of the Font Family, or of the font file when <see cref="IsBareFont"/>.</summary>
    public AssetId Asset { get; }

    /// <summary>True when the entry is a font file listed directly, which stands for a one-face family of regular weight.</summary>
    public bool IsBareFont { get; }

    /// <summary>The locales the entry is limited to; empty means every locale.</summary>
    public IReadOnlyList<string> Locales { get; }

    /// <summary>The entry as a family reference; meaningful when <see cref="IsBareFont"/> is false.</summary>
    public AssetRef<FontFamily> Family => new(Asset);

    /// <summary>The entry as a font reference; meaningful when <see cref="IsBareFont"/> is true.</summary>
    public AssetRef<FontAsset> Font => new(Asset);

    /// <summary>
    /// Whether the entry applies under <paramref name="locale"/>. An entry without a filter always does. A filter matches the way the Locale lookup does: the
    /// whole tag, or the tag cut back one subtag at a time, so <c>ja</c> matches <c>ja-JP</c> and <c>zh-Hant</c> matches <c>zh-Hant-TW</c> but not <c>zh-Hans</c>.
    /// Case and the difference between <c>-</c> and <c>_</c> are ignored.
    /// </summary>
    public bool AppliesTo(string locale)
    {
        if (Locales.Count == 0)
        {
            return true;
        }

        var tag = locale.Replace('_', '-');
        while (tag.Length > 0)
        {
            foreach (var filter in Locales)
            {
                if (string.Equals(filter.Replace('_', '-'), tag, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            var cut = tag.LastIndexOf('-');
            tag = cut < 0 ? string.Empty : tag.Substring(0, cut);
        }

        return false;
    }
}

/// <summary>A Font Stack (ADR 0024): Font Families, or bare fonts, in fallback order. A glyph the first does not have comes from the next, and then from <c>.notdef</c>.</summary>
[UnstableApi]
public sealed class FontStack
{
    internal FontStack(FontStackEntry[] entries)
    {
        Entries = entries;
    }

    /// <summary>The entries in fallback order, whatever their locale filters.</summary>
    public IReadOnlyList<FontStackEntry> Entries { get; }

    /// <summary>The entries that apply under <paramref name="locale"/>, in fallback order.</summary>
    public List<FontStackEntry> ForLocale(string locale)
    {
        var result = new List<FontStackEntry>(Entries.Count);
        foreach (var entry in Entries)
        {
            if (entry.AppliesTo(locale))
            {
                result.Add(entry);
            }
        }

        return result;
    }
}

/// <summary>A loaded font (ADR 0024): the baked, possibly subset, TrueType or OpenType data the shaper and rasteriser read.</summary>
[UnstableApi]
public sealed class FontAsset
{
    internal FontAsset(FontFace face)
    {
        Face = face;
    }

    internal FontFace Face { get; }

    /// <summary>The number of glyphs the font declares, including those a subset left empty.</summary>
    public int NumGlyphs => Face.NumGlyphs;

    /// <summary>The design units per em.</summary>
    public int UnitsPerEm => Face.UnitsPerEm;

    /// <summary>Whether the font's character map has a glyph for <paramref name="codePoint"/>. A subset keeps only the characters of its coverage.</summary>
    public bool HasGlyph(int codePoint) => codePoint >= 0 && Face.TryGetNominalGlyph((uint)codePoint, out var glyph) && glyph != 0;
}

/// <summary>The loader of <c>font</c> Assets.</summary>
[UnstableApi]
public sealed class FontLoader : AssetLoader<FontAsset>
{
    /// <inheritdoc />
    public override string Kind => "font";

    /// <inheritdoc />
    public override FontAsset Decode(AssetDecodeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var data = context.Data.ToArray();
        try
        {
            return new FontAsset(FontFace.Parse(data));
        }
        catch (FormatException exception)
        {
            throw new InvalidDataException(exception.Message);
        }
    }
}

/// <summary>The loader of <c>fontfamily</c> Assets.</summary>
[UnstableApi]
public sealed class FontFamilyLoader : AssetLoader<FontFamily>
{
    /// <inheritdoc />
    public override string Kind => "fontfamily";

    /// <inheritdoc />
    public override FontFamily Decode(AssetDecodeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var entries = FontAssetFormat.ReadFamily(context.Data.ToArray());
        var faces = new FontFamilyFace[entries.Length];
        for (var i = 0; i < faces.Length; i++)
        {
            faces[i] = new FontFamilyFace(new AssetRef<FontAsset>(new AssetId(entries[i].Font)), entries[i].Weight, entries[i].Italic);
        }

        return new FontFamily(faces);
    }
}

/// <summary>The loader of <c>fontstack</c> Assets.</summary>
[UnstableApi]
public sealed class FontStackLoader : AssetLoader<FontStack>
{
    /// <inheritdoc />
    public override string Kind => "fontstack";

    /// <inheritdoc />
    public override FontStack Decode(AssetDecodeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var items = FontAssetFormat.ReadStack(context.Data.ToArray());
        var entries = new FontStackEntry[items.Length];
        for (var i = 0; i < entries.Length; i++)
        {
            entries[i] = new FontStackEntry(new AssetId(items[i].Asset), items[i].BareFont, items[i].Locales);
        }

        return new FontStack(entries);
    }
}
