using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DotNetGE.Content.Build;

/// <summary>How an atlas is baked and sampled (ADR 0023).</summary>
public enum AtlasPreset
{
    /// <summary>Filtered art: the padding repeats the edge pixels and the pages have mip chains.</summary>
    Smooth = 0,

    /// <summary>Pixel art: the padding stays transparent and the pages have no mips.</summary>
    Pixel = 1,
}

/// <summary>The pivot and 9-slice border of one sprite, as the atlas names them.</summary>
public sealed class AtlasSpriteSettings
{
    /// <summary>The pivot as a fraction of the sprite's width from the left. 0.5 by default.</summary>
    public float PivotX { get; set; } = 0.5f;

    /// <summary>The pivot as a fraction of the sprite's height from the bottom. 0.5 by default.</summary>
    public float PivotY { get; set; } = 0.5f;

    /// <summary>The 9-slice border at the left, in pixels of the original image. 0 means no border.</summary>
    public int BorderLeft { get; set; }

    /// <summary>The 9-slice border at the top, in pixels of the original image.</summary>
    public int BorderTop { get; set; }

    /// <summary>The 9-slice border at the right, in pixels of the original image.</summary>
    public int BorderRight { get; set; }

    /// <summary>The 9-slice border at the bottom, in pixels of the original image.</summary>
    public int BorderBottom { get; set; }
}

/// <summary>
/// An <c>.atlas</c> file (ADR 0023): the images to pack and how. It is JSON that allows <c>//</c> and <c>/* */</c> comments and trailing commas. The keys:
/// <c>images</c> (required: paths from the content folder, each a PNG or a folder ending in <c>/</c> that names every PNG beneath it), <c>preset</c> (<c>smooth</c> or
/// <c>pixel</c>), <c>padding</c> (pixels around each frame), <c>maxSize</c> (the page side limit, a power of two up to 8192) and <c>sprites</c> (per sprite name,
/// <c>pivot</c> as <c>[x, y]</c> and <c>border</c> as <c>[left, top, right, bottom]</c>). A sprite's name is its image's path without the extension.
/// </summary>
public sealed class AtlasDefinition
{
    /// <summary>The largest page side an atlas may ask for: the Baseline's <c>maxTextureDimension2D</c>.</summary>
    public const int LargestPage = 8192;

    private AtlasDefinition(AtlasPreset preset, int? padding, int maxSize, IReadOnlyList<string> images, IReadOnlyDictionary<string, AtlasSpriteSettings> sprites)
    {
        Preset = preset;
        Padding = padding;
        MaxSize = maxSize;
        Images = images;
        Sprites = sprites;
    }

    /// <summary>Smooth or pixel. Smooth by default.</summary>
    public AtlasPreset Preset { get; }

    /// <summary>The padding the file asks for, or null for the preset's own (2 for smooth, 1 for pixel).</summary>
    public int? Padding { get; }

    /// <summary>The page side limit. 2048 by default.</summary>
    public int MaxSize { get; }

    /// <summary>The image paths and folders, as written.</summary>
    public IReadOnlyList<string> Images { get; }

    /// <summary>The settings of the sprites that have any, by sprite name.</summary>
    public IReadOnlyDictionary<string, AtlasSpriteSettings> Sprites { get; }

    /// <summary>Reads an atlas file.</summary>
    /// <exception cref="AtlasException">The text is not a valid atlas definition; the message names the key and, for a syntax error, the line.</exception>
    public static AtlasDefinition Parse(string text)
    {
        if (text is null)
        {
            throw new ArgumentNullException(nameof(text));
        }

        var root = MiniJson.Parse(text) as Dictionary<string, object?> ?? throw new AtlasException("An atlas file is a JSON object.");
        foreach (var key in root.Keys)
        {
            if (key != "images" && key != "preset" && key != "padding" && key != "maxSize" && key != "sprites")
            {
                throw new AtlasException("The atlas has a key '" + key + "' that is not one of images, preset, padding, maxSize and sprites.");
            }
        }

        var preset = AtlasPreset.Smooth;
        if (root.TryGetValue("preset", out var presetValue))
        {
            var name = presetValue as string;
            if (string.Equals(name, "smooth", StringComparison.OrdinalIgnoreCase))
            {
                preset = AtlasPreset.Smooth;
            }
            else if (string.Equals(name, "pixel", StringComparison.OrdinalIgnoreCase))
            {
                preset = AtlasPreset.Pixel;
            }
            else
            {
                throw new AtlasException("The atlas's preset must be \"smooth\" or \"pixel\".");
            }
        }

        int? padding = null;
        if (root.TryGetValue("padding", out var paddingValue))
        {
            padding = Integer(paddingValue, "padding", 0, 64);
        }

        var maxSize = 2048;
        if (root.TryGetValue("maxSize", out var maxSizeValue))
        {
            maxSize = Integer(maxSizeValue, "maxSize", 16, LargestPage);
            if ((maxSize & (maxSize - 1)) != 0)
            {
                throw new AtlasException("The atlas's maxSize " + maxSize + " must be a power of two.");
            }
        }

        var images = new List<string>();
        if (!root.TryGetValue("images", out var imagesValue) || imagesValue is not List<object?> imageList || imageList.Count == 0)
        {
            throw new AtlasException("The atlas needs a non-empty \"images\" list of image paths and folders.");
        }

        foreach (var entry in imageList)
        {
            if (entry is not string path || path.Length == 0)
            {
                throw new AtlasException("Every entry of the atlas's \"images\" is a path or a folder as a string.");
            }

            images.Add(path);
        }

        var sprites = new Dictionary<string, AtlasSpriteSettings>(StringComparer.Ordinal);
        if (root.TryGetValue("sprites", out var spritesValue))
        {
            if (spritesValue is not Dictionary<string, object?> spriteMap)
            {
                throw new AtlasException("The atlas's \"sprites\" is an object from sprite name to its settings.");
            }

            foreach (var pair in spriteMap)
            {
                sprites.Add(pair.Key, ReadSprite(pair.Key, pair.Value));
            }
        }

        return new AtlasDefinition(preset, padding, maxSize, images, sprites);
    }

    private static AtlasSpriteSettings ReadSprite(string name, object? value)
    {
        if (value is not Dictionary<string, object?> map)
        {
            throw new AtlasException("The settings of sprite '" + name + "' are an object with pivot and border.");
        }

        var settings = new AtlasSpriteSettings();
        foreach (var pair in map)
        {
            if (pair.Key == "pivot")
            {
                if (pair.Value is not List<object?> pivot || pivot.Count != 2 || pivot[0] is not double x || pivot[1] is not double y)
                {
                    throw new AtlasException("The pivot of sprite '" + name + "' is two numbers, [x, y].");
                }

                settings.PivotX = (float)x;
                settings.PivotY = (float)y;
            }
            else if (pair.Key == "border")
            {
                if (pair.Value is not List<object?> border || border.Count != 4)
                {
                    throw new AtlasException("The border of sprite '" + name + "' is four whole numbers, [left, top, right, bottom].");
                }

                settings.BorderLeft = Integer(border[0], "border of sprite '" + name + "'", 0, 65535);
                settings.BorderTop = Integer(border[1], "border of sprite '" + name + "'", 0, 65535);
                settings.BorderRight = Integer(border[2], "border of sprite '" + name + "'", 0, 65535);
                settings.BorderBottom = Integer(border[3], "border of sprite '" + name + "'", 0, 65535);
            }
            else
            {
                throw new AtlasException("Sprite '" + name + "' has a key '" + pair.Key + "' that is not pivot or border.");
            }
        }

        return settings;
    }

    private static int Integer(object? value, string what, int min, int max)
    {
        if (value is not double number || number != Math.Floor(number) || number < min || number > max)
        {
            throw new AtlasException("The atlas's " + what + " must be a whole number from " + min + " to " + max + ".");
        }

        return (int)number;
    }
}

/// <summary>A small JSON reader for the build tools: objects, arrays, strings, numbers, booleans and null, with comments and trailing commas allowed.</summary>
internal sealed class MiniJson
{
    private readonly string _text;
    private readonly string _what;
    private readonly Func<string, Exception> _fail;
    private int _position;

    private MiniJson(string text, string what, Func<string, Exception> fail)
    {
        _text = text;
        _what = what;
        _fail = fail;
    }

    public static object? Parse(string text) => Parse(text, "atlas", message => new AtlasException(message));

    /// <summary>Parses <paramref name="text"/>, the file of <paramref name="what"/> (such as "glTF"); a problem is raised as the exception <paramref name="fail"/> makes from its message.</summary>
    public static object? Parse(string text, string what, Func<string, Exception> fail)
    {
        var reader = new MiniJson(text.Length > 0 && text[0] == '﻿' ? text.Substring(1) : text, what, fail);
        reader.SkipTrivia();
        var value = reader.ReadValue();
        reader.SkipTrivia();
        if (reader._position != reader._text.Length)
        {
            throw reader.Error("unexpected text after the value");
        }

        return value;
    }

    private Exception Error(string problem)
    {
        var line = 1;
        for (var i = 0; i < _position && i < _text.Length; i++)
        {
            if (_text[i] == '\n')
            {
                line++;
            }
        }

        return _fail("The " + _what + " is not valid JSON at line " + line + ": " + problem + ".");
    }

    private void SkipTrivia()
    {
        while (_position < _text.Length)
        {
            var c = _text[_position];
            if (char.IsWhiteSpace(c))
            {
                _position++;
            }
            else if (c == '/' && _position + 1 < _text.Length && _text[_position + 1] == '/')
            {
                while (_position < _text.Length && _text[_position] != '\n')
                {
                    _position++;
                }
            }
            else if (c == '/' && _position + 1 < _text.Length && _text[_position + 1] == '*')
            {
                var end = _text.IndexOf("*/", _position + 2, StringComparison.Ordinal);
                if (end < 0)
                {
                    _position = _text.Length;
                    throw Error("a comment is never closed");
                }

                _position = end + 2;
            }
            else
            {
                return;
            }
        }
    }

    private object? ReadValue()
    {
        if (_position >= _text.Length)
        {
            throw Error("the text ends where a value was expected");
        }

        var c = _text[_position];
        switch (c)
        {
            case '{':
                return ReadObject();
            case '[':
                return ReadArray();
            case '"':
                return ReadString();
            default:
                return ReadLiteral();
        }
    }

    private Dictionary<string, object?> ReadObject()
    {
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        _position++;
        while (true)
        {
            SkipTrivia();
            if (_position >= _text.Length)
            {
                throw Error("an object is never closed");
            }

            if (_text[_position] == '}')
            {
                _position++;
                return result;
            }

            if (_text[_position] != '"')
            {
                throw Error("expected a quoted key");
            }

            var key = ReadString();
            SkipTrivia();
            if (_position >= _text.Length || _text[_position] != ':')
            {
                throw Error("expected ':' after the key '" + key + "'");
            }

            _position++;
            SkipTrivia();
            if (result.ContainsKey(key))
            {
                throw Error("the key '" + key + "' appears twice");
            }

            result.Add(key, ReadValue());
            SkipTrivia();
            if (_position < _text.Length && _text[_position] == ',')
            {
                _position++;
            }
            else if (_position >= _text.Length || _text[_position] != '}')
            {
                throw Error("expected ',' or '}'");
            }
        }
    }

    private List<object?> ReadArray()
    {
        var result = new List<object?>();
        _position++;
        while (true)
        {
            SkipTrivia();
            if (_position >= _text.Length)
            {
                throw Error("an array is never closed");
            }

            if (_text[_position] == ']')
            {
                _position++;
                return result;
            }

            result.Add(ReadValue());
            SkipTrivia();
            if (_position < _text.Length && _text[_position] == ',')
            {
                _position++;
            }
            else if (_position >= _text.Length || _text[_position] != ']')
            {
                throw Error("expected ',' or ']'");
            }
        }
    }

    private string ReadString()
    {
        var builder = new StringBuilder();
        _position++;
        while (_position < _text.Length)
        {
            var c = _text[_position++];
            if (c == '"')
            {
                return builder.ToString();
            }

            if (c != '\\')
            {
                builder.Append(c);
                continue;
            }

            if (_position >= _text.Length)
            {
                break;
            }

            var escape = _text[_position++];
            switch (escape)
            {
                case '"':
                case '\\':
                case '/':
                    builder.Append(escape);
                    break;
                case 'n':
                    builder.Append('\n');
                    break;
                case 't':
                    builder.Append('\t');
                    break;
                case 'r':
                    builder.Append('\r');
                    break;
                case 'u':
                    if (_position + 4 > _text.Length || !int.TryParse(_text.Substring(_position, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code))
                    {
                        throw Error("a \\u escape needs four hex digits");
                    }

                    builder.Append((char)code);
                    _position += 4;
                    break;
                default:
                    throw Error("the escape \\" + escape + " is not known");
            }
        }

        throw Error("a string is never closed");
    }

    private object? ReadLiteral()
    {
        var start = _position;
        while (_position < _text.Length && (char.IsLetterOrDigit(_text[_position]) || _text[_position] == '-' || _text[_position] == '+' || _text[_position] == '.'))
        {
            _position++;
        }

        var word = _text.Substring(start, _position - start);
        if (word == "true")
        {
            return true;
        }

        if (word == "false")
        {
            return false;
        }

        if (word == "null")
        {
            return null;
        }

        if (word.Length > 0 && double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
        {
            return number;
        }

        _position = start;
        throw Error(word.Length == 0 ? "unexpected character '" + _text[_position] + "'" : "'" + word + "' is not a value");
    }
}
