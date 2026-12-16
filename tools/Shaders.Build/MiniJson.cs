using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DotNetGE.Shaders.Build;

/// <summary>
/// A small JSON reader for the reflection files the Shader Compiler writes. A Roslyn component cannot count on System.Text.Json being loadable beside
/// the compiler, so the generator reads the few JSON shapes it needs itself: objects, arrays, strings, numbers, booleans and null.
/// </summary>
internal static class MiniJson
{
    /// <summary>Parses <paramref name="text"/>; throws <see cref="FormatException"/> with the position when it is not JSON.</summary>
    public static JsonValue Parse(string text)
    {
        var reader = new Reader(text);
        var value = reader.ReadValue();
        reader.SkipWhitespace();
        if (!reader.AtEnd)
        {
            throw reader.Fail("unexpected text after the value");
        }

        return value;
    }

    private sealed class Reader(string text)
    {
        private int _position;

        public bool AtEnd => _position >= text.Length;

        public FormatException Fail(string message) => new(message + " at offset " + _position.ToString(CultureInfo.InvariantCulture));

        public void SkipWhitespace()
        {
            while (_position < text.Length && (text[_position] == ' ' || text[_position] == '\t' || text[_position] == '\n' || text[_position] == '\r'))
            {
                _position++;
            }
        }

        public JsonValue ReadValue()
        {
            SkipWhitespace();
            if (AtEnd)
            {
                throw Fail("unexpected end");
            }

            switch (text[_position])
            {
                case '{':
                    return ReadObject();
                case '[':
                    return ReadArray();
                case '"':
                    return JsonValue.FromString(ReadString());
                case 't':
                    Expect("true");
                    return JsonValue.FromBoolean(true);
                case 'f':
                    Expect("false");
                    return JsonValue.FromBoolean(false);
                case 'n':
                    Expect("null");
                    return JsonValue.Null;
                default:
                    return ReadNumber();
            }
        }

        private void Expect(string word)
        {
            if (string.CompareOrdinal(text, _position, word, 0, word.Length) != 0)
            {
                throw Fail("expected '" + word + "'");
            }

            _position += word.Length;
        }

        private JsonValue ReadObject()
        {
            _position++;
            var members = new Dictionary<string, JsonValue>(StringComparer.Ordinal);
            SkipWhitespace();
            if (Peek() == '}')
            {
                _position++;
                return JsonValue.FromObject(members);
            }

            while (true)
            {
                SkipWhitespace();
                if (Peek() != '"')
                {
                    throw Fail("expected a property name");
                }

                var name = ReadString();
                SkipWhitespace();
                if (Peek() != ':')
                {
                    throw Fail("expected ':'");
                }

                _position++;
                members[name] = ReadValue();
                SkipWhitespace();
                var next = Peek();
                _position++;
                if (next == '}')
                {
                    return JsonValue.FromObject(members);
                }

                if (next != ',')
                {
                    _position--;
                    throw Fail("expected ',' or '}'");
                }
            }
        }

        private JsonValue ReadArray()
        {
            _position++;
            var items = new List<JsonValue>();
            SkipWhitespace();
            if (Peek() == ']')
            {
                _position++;
                return JsonValue.FromArray(items);
            }

            while (true)
            {
                items.Add(ReadValue());
                SkipWhitespace();
                var next = Peek();
                _position++;
                if (next == ']')
                {
                    return JsonValue.FromArray(items);
                }

                if (next != ',')
                {
                    _position--;
                    throw Fail("expected ',' or ']'");
                }
            }
        }

        private string ReadString()
        {
            _position++;
            var builder = new StringBuilder();
            while (true)
            {
                if (AtEnd)
                {
                    throw Fail("unterminated string");
                }

                var c = text[_position++];
                if (c == '"')
                {
                    return builder.ToString();
                }

                if (c != '\\')
                {
                    builder.Append(c);
                    continue;
                }

                if (AtEnd)
                {
                    throw Fail("unterminated escape");
                }

                var escape = text[_position++];
                switch (escape)
                {
                    case '"': builder.Append('"'); break;
                    case '\\': builder.Append('\\'); break;
                    case '/': builder.Append('/'); break;
                    case 'b': builder.Append('\b'); break;
                    case 'f': builder.Append('\f'); break;
                    case 'n': builder.Append('\n'); break;
                    case 'r': builder.Append('\r'); break;
                    case 't': builder.Append('\t'); break;
                    case 'u':
                        if (_position + 4 > text.Length || !int.TryParse(text.Substring(_position, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code))
                        {
                            throw Fail("bad \\u escape");
                        }

                        builder.Append((char)code);
                        _position += 4;
                        break;
                    default:
                        throw Fail("bad escape");
                }
            }
        }

        private JsonValue ReadNumber()
        {
            var start = _position;
            while (_position < text.Length && "+-0123456789.eE".IndexOf(text[_position]) >= 0)
            {
                _position++;
            }

            if (start == _position)
            {
                throw Fail("unexpected character");
            }

            return JsonValue.FromNumber(text.Substring(start, _position - start));
        }

        private char Peek() => AtEnd ? throw Fail("unexpected end") : text[_position];
    }
}

/// <summary>A parsed JSON value with lenient accessors: a missing member reads as <see cref="MiniJson"/>'s null value, so shape checks stay in one place.</summary>
internal sealed class JsonValue
{
    public static readonly JsonValue Null = new(JsonKind.Null, null, null, null, false);

    private readonly string? _text;
    private readonly Dictionary<string, JsonValue>? _members;
    private readonly List<JsonValue>? _items;
    private readonly bool _flag;

    private JsonValue(JsonKind kind, string? text, Dictionary<string, JsonValue>? members, List<JsonValue>? items, bool flag)
    {
        Kind = kind;
        _text = text;
        _members = members;
        _items = items;
        _flag = flag;
    }

    public JsonKind Kind { get; }

    public bool IsNull => Kind == JsonKind.Null;

    public static JsonValue FromString(string value) => new(JsonKind.String, value, null, null, false);

    public static JsonValue FromNumber(string raw) => new(JsonKind.Number, raw, null, null, false);

    public static JsonValue FromBoolean(bool value) => new(JsonKind.Boolean, null, null, null, value);

    public static JsonValue FromObject(Dictionary<string, JsonValue> members) => new(JsonKind.Object, null, members, null, false);

    public static JsonValue FromArray(List<JsonValue> items) => new(JsonKind.Array, null, null, items, false);

    /// <summary>The member called <paramref name="name"/>; <see cref="Null"/> when this is no object or has no such member.</summary>
    public JsonValue this[string name] => _members is not null && _members.TryGetValue(name, out var value) ? value : Null;

    /// <summary>The items of an array; empty for any other value.</summary>
    public IReadOnlyList<JsonValue> Items => (IReadOnlyList<JsonValue>?)_items ?? Array.Empty<JsonValue>();

    /// <summary>The string, or <paramref name="fallback"/> when this is not a string.</summary>
    public string? AsString(string? fallback = null) => Kind == JsonKind.String ? _text : fallback;

    /// <summary>The integer, or <paramref name="fallback"/> when this is not an integral number.</summary>
    public long AsLong(long fallback = 0) =>
        Kind == JsonKind.Number && long.TryParse(_text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) ? value : fallback;

    /// <summary>The boolean, or <paramref name="fallback"/> when this is not a boolean.</summary>
    public bool AsBool(bool fallback = false) => Kind == JsonKind.Boolean ? _flag : fallback;
}

internal enum JsonKind
{
    Null,
    String,
    Number,
    Boolean,
    Object,
    Array,
}
