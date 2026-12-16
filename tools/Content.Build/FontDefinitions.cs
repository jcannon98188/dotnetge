using System;
using System.Collections.Generic;
using System.Globalization;
using DotNetGE.Assets;
using DotNetGE.Text.Fonts;

namespace DotNetGE.Content.Build;

/// <summary>One face a <c>.fontfamily</c> file lists.</summary>
public sealed class FontFaceDefinition
{
    internal FontFaceDefinition(string path, string? fragment, int weight, bool italic)
    {
        Path = path;
        Fragment = fragment;
        Weight = weight;
        Italic = italic;
    }

    /// <summary>The path of the font file, relative to the content folder and normalised.</summary>
    public string Path { get; }

    /// <summary>The face of a TrueType collection (<c>noto.ttc#NotoSansJP-Regular</c>), or null.</summary>
    public string? Fragment { get; }

    /// <summary>The weight, 1 to 1000.</summary>
    public int Weight { get; }

    /// <summary>Whether the face is italic.</summary>
    public bool Italic { get; }

    /// <summary>The Asset key of the font: its path, and <c>#face</c> when it names one.</summary>
    public string Key => Fragment is null ? Path : Path + "#" + Fragment;
}

/// <summary>
/// A <c>.fontfamily</c> file (ADR 0024): the faces of one typeface. It is JSON that allows comments and trailing commas, an object with a <c>faces</c> list;
/// each face is <c>{ "font": "fonts/Lato-Bold.ttf", "weight": 700, "italic": false }</c>. <c>weight</c> is 1 to 1000 and is 400 when left out, and <c>italic</c> is
/// false when left out. A face of a collection is named <c>"fonts/noto.ttc#NotoSansJP-Regular"</c>.
/// </summary>
public sealed class FontFamilyDefinition
{
    private FontFamilyDefinition(IReadOnlyList<FontFaceDefinition> faces)
    {
        Faces = faces;
    }

    /// <summary>The faces in the order the file lists them.</summary>
    public IReadOnlyList<FontFaceDefinition> Faces { get; }

    /// <summary>Reads a <c>.fontfamily</c> file.</summary>
    /// <exception cref="FormatException">The text is not a valid family; the message names the problem.</exception>
    public static FontFamilyDefinition Parse(string text)
    {
        var root = FontJson.Root(text, "A Font Family");
        FontJson.OnlyKeys(root, "A Font Family", "faces");
        if (!root.TryGetValue("faces", out var value) || value is not List<object?> list || list.Count == 0)
        {
            throw new FormatException("A Font Family needs a non-empty \"faces\" list.");
        }

        var faces = new List<FontFaceDefinition>(list.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in list)
        {
            if (item is not Dictionary<string, object?> face)
            {
                throw new FormatException("Every entry of a Font Family's \"faces\" is an object with font, weight and italic.");
            }

            FontJson.OnlyKeys(face, "A face of a Font Family", "font", "weight", "italic");
            if (!face.TryGetValue("font", out var fontValue) || fontValue is not string font || font.Length == 0)
            {
                throw new FormatException("A face of a Font Family needs a \"font\" path.");
            }

            FontJson.SplitFont(font, out var path, out var fragment);
            var weight = 400;
            if (face.TryGetValue("weight", out var weightValue))
            {
                if (weightValue is not double number || number != Math.Floor(number) || number < 1 || number > 1000)
                {
                    throw new FormatException("The weight of '" + font + "' must be a whole number from 1 to 1000.");
                }

                weight = (int)number;
            }

            var italic = false;
            if (face.TryGetValue("italic", out var italicValue))
            {
                italic = italicValue as bool? ?? throw new FormatException("The \"italic\" of '" + font + "' must be true or false.");
            }

            var definition = new FontFaceDefinition(path, fragment, weight, italic);
            if (!seen.Add(weight.ToString(CultureInfo.InvariantCulture) + (italic ? "i" : "u") + ":" + definition.Key))
            {
                throw new FormatException("The face '" + font + "' is listed twice with the same weight and slant.");
            }

            faces.Add(definition);
        }

        // Two faces with the same weight and slant make the choice depend on file order, which a typeface never means.
        var slots = new HashSet<string>(StringComparer.Ordinal);
        foreach (var face in faces)
        {
            if (!slots.Add(face.Weight.ToString(CultureInfo.InvariantCulture) + (face.Italic ? "i" : "u")))
            {
                throw new FormatException("Two faces of the Font Family have weight " + face.Weight + " and the same slant; a family has one face for each.");
            }
        }

        return new FontFamilyDefinition(faces);
    }
}

/// <summary>One entry a <c>.fontstack</c> file lists.</summary>
public sealed class FontStackEntryDefinition
{
    internal FontStackEntryDefinition(string path, string? fragment, bool bareFont, IReadOnlyList<string> locales)
    {
        Path = path;
        Fragment = fragment;
        BareFont = bareFont;
        Locales = locales;
    }

    /// <summary>The path of the Font Family or of the font file, normalised.</summary>
    public string Path { get; }

    /// <summary>The face of a collection when the entry is a bare font, or null.</summary>
    public string? Fragment { get; }

    /// <summary>True when the entry is a font file rather than a <c>.fontfamily</c>.</summary>
    public bool BareFont { get; }

    /// <summary>The locales the entry is limited to; empty means every locale.</summary>
    public IReadOnlyList<string> Locales { get; }

    /// <summary>The Asset key of the entry.</summary>
    public string Key => Fragment is null ? Path : Path + "#" + Fragment;
}

/// <summary>
/// A <c>.fontstack</c> file (ADR 0024): Font Families in fallback order. It is JSON that allows comments and trailing commas, an object with a <c>fonts</c>
/// list. An entry is a path as a string, or <c>{ "path": "fonts/jp.fontfamily", "locales": ["ja"] }</c>. A path ending in <c>.fontfamily</c> is a Font Family; one
/// ending in <c>.ttf</c>, <c>.otf</c> or <c>.ttc</c> (with <c>#face</c> for a collection) is a bare font, an implicit one-face family. <c>locales</c> limits the
/// entry to those locales, matched like the Locale lookup (<c>ja</c> covers <c>ja-JP</c>).
/// </summary>
public sealed class FontStackDefinition
{
    private FontStackDefinition(IReadOnlyList<FontStackEntryDefinition> entries)
    {
        Entries = entries;
    }

    /// <summary>The entries in fallback order.</summary>
    public IReadOnlyList<FontStackEntryDefinition> Entries { get; }

    /// <summary>Reads a <c>.fontstack</c> file.</summary>
    /// <exception cref="FormatException">The text is not a valid stack; the message names the problem.</exception>
    public static FontStackDefinition Parse(string text)
    {
        var root = FontJson.Root(text, "A Font Stack");
        FontJson.OnlyKeys(root, "A Font Stack", "fonts");
        if (!root.TryGetValue("fonts", out var value) || value is not List<object?> list || list.Count == 0)
        {
            throw new FormatException("A Font Stack needs a non-empty \"fonts\" list.");
        }

        var entries = new List<FontStackEntryDefinition>(list.Count);
        foreach (var item in list)
        {
            string? written;
            var locales = new List<string>();
            if (item is string simple)
            {
                written = simple;
            }
            else if (item is Dictionary<string, object?> map)
            {
                FontJson.OnlyKeys(map, "An entry of a Font Stack", "path", "locales");
                written = map.TryGetValue("path", out var pathValue) ? pathValue as string : null;
                if (map.TryGetValue("locales", out var localeValue))
                {
                    if (localeValue is not List<object?> localeList || localeList.Count == 0)
                    {
                        throw new FormatException("The \"locales\" of a Font Stack entry is a non-empty list of locale tags.");
                    }

                    foreach (var locale in localeList)
                    {
                        if (locale is not string tag || !IsTag(tag))
                        {
                            throw new FormatException("The locale " + (locale as string ?? "(not a string)") + " in a Font Stack entry is not a BCP 47 tag such as ja or zh-Hant.");
                        }

                        locales.Add(tag);
                    }
                }
            }
            else
            {
                written = null;
            }

            if (string.IsNullOrEmpty(written))
            {
                throw new FormatException("Every entry of a Font Stack is a path, or an object with a \"path\".");
            }

            FontJson.SplitFont(written!, out var path, out var fragment);
            bool bare;
            if (path.EndsWith(".fontfamily", StringComparison.OrdinalIgnoreCase))
            {
                bare = false;
                if (fragment is not null)
                {
                    throw new FormatException("'" + written + "' is a Font Family and has no faces to name with #.");
                }
            }
            else if (path.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".otf", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".ttc", StringComparison.OrdinalIgnoreCase))
            {
                bare = true;
            }
            else
            {
                throw new FormatException("'" + written + "' is not a .fontfamily, .ttf, .otf or .ttc file.");
            }

            entries.Add(new FontStackEntryDefinition(path, fragment, bare, locales));
        }

        return new FontStackDefinition(entries);
    }

    private static bool IsTag(string tag)
    {
        if (tag.Length == 0)
        {
            return false;
        }

        foreach (var c in tag)
        {
            if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_'))
            {
                return false;
            }
        }

        return true;
    }
}

internal static class FontJson
{
    internal static Dictionary<string, object?> Root(string text, string what)
    {
        object? parsed;
        try
        {
            parsed = MiniJson.Parse(text);
        }
        catch (AtlasException exception)
        {
            throw new FormatException(what + " file: " + exception.Message.Replace("The atlas is not valid JSON", "the text is not valid JSON"));
        }

        return parsed as Dictionary<string, object?> ?? throw new FormatException(what + " file is a JSON object.");
    }

    internal static void OnlyKeys(Dictionary<string, object?> map, string what, params string[] allowed)
    {
        foreach (var key in map.Keys)
        {
            if (Array.IndexOf(allowed, key) < 0)
            {
                throw new FormatException(what + " has a key '" + key + "' that is not one of " + string.Join(", ", allowed) + ".");
            }
        }
    }

    /// <summary>Splits <c>path#face</c> and normalises the path.</summary>
    internal static void SplitFont(string written, out string path, out string? fragment)
    {
        var cut = written.IndexOf(AssetIdentity.FragmentSeparator);
        fragment = null;
        var rawPath = written;
        if (cut >= 0)
        {
            rawPath = written.Substring(0, cut);
            fragment = written.Substring(cut + 1);
            if (fragment.Length == 0)
            {
                throw new FormatException("'" + written + "' names an empty face after the #.");
            }
        }

        path = AssetIdentity.Normalize(rawPath);
        var problem = AssetIdentity.Validate(path);
        if (problem is not null)
        {
            throw new FormatException("The path '" + rawPath + "' is not valid: " + problem + ".");
        }
    }
}

/// <summary>
/// The importer of <c>fontfamily</c> Assets (ADR 0024): reads a <c>.fontfamily</c> file and writes the baked faces, each naming its font by Asset Id. The fonts
/// are reference dependencies of the family (it holds <c>AssetRef</c>s to them, which the game loads when it picks a face): list their keys in the
/// <see cref="ContentSource"/>'s reference dependencies (<see cref="FontFamilyDefinition.Faces"/> gives them).
/// </summary>
public sealed class FontFamilyImporter : IAssetImporter
{
    /// <inheritdoc />
    public string Kind => "fontfamily";

    /// <inheritdoc />
    public int Version => 1;

    /// <inheritdoc />
    public byte[] Import(ImportContext context)
    {
        if (context is null)
        {
            throw new ArgumentNullException(nameof(context));
        }

        var definition = FontFamilyDefinition.Parse(Text(context.Source));
        var faces = new List<FontFaceEntry>(definition.Faces.Count);
        foreach (var face in definition.Faces)
        {
            faces.Add(new FontFaceEntry(AssetIdentity.Hash(face.Path, face.Fragment), face.Weight, face.Italic));
        }

        return FontAssetFormat.WriteFamily(faces);
    }

    internal static string Text(byte[] source) => new System.Text.UTF8Encoding(false, false).GetString(source);
}

/// <summary>
/// The importer of <c>fontstack</c> Assets (ADR 0024): reads a <c>.fontstack</c> file and writes its entries in fallback order, each naming its Font Family or
/// font by Asset Id with its locale filter.
/// </summary>
public sealed class FontStackImporter : IAssetImporter
{
    /// <inheritdoc />
    public string Kind => "fontstack";

    /// <inheritdoc />
    public int Version => 1;

    /// <inheritdoc />
    public byte[] Import(ImportContext context)
    {
        if (context is null)
        {
            throw new ArgumentNullException(nameof(context));
        }

        var definition = FontStackDefinition.Parse(FontFamilyImporter.Text(context.Source));
        var items = new List<FontStackItem>(definition.Entries.Count);
        foreach (var entry in definition.Entries)
        {
            var locales = new string[entry.Locales.Count];
            for (var i = 0; i < locales.Length; i++)
            {
                locales[i] = entry.Locales[i];
            }

            items.Add(new FontStackItem(AssetIdentity.Hash(entry.Path, entry.Fragment), entry.BareFont, locales));
        }

        return FontAssetFormat.WriteStack(items);
    }
}
