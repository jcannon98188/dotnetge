using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DotNetGE.Testing.Cases;

/// <summary>Builds one NDJSON object by hand, so the runner needs no serializer (and no reflection) on any host.</summary>
internal sealed class NdjsonLine
{
    private readonly StringBuilder _text = new();

    public NdjsonLine(string eventName)
    {
        _text.Append("{\"event\":");
        AppendString(eventName);
    }

    public NdjsonLine String(string key, string value)
    {
        AppendKey(key);
        AppendString(value);
        return this;
    }

    public NdjsonLine Strings(string key, IReadOnlyList<string> values)
    {
        AppendKey(key);
        _text.Append('[');
        for (var i = 0; i < values.Count; i++)
        {
            if (i > 0)
            {
                _text.Append(',');
            }

            AppendString(values[i]);
        }

        _text.Append(']');
        return this;
    }

    public NdjsonLine Number(string key, int value)
    {
        AppendKey(key);
        _text.Append(value.ToString(CultureInfo.InvariantCulture));
        return this;
    }

    public NdjsonLine Fixed(string key, double value)
    {
        AppendKey(key);
        _text.Append(value.ToString("F3", CultureInfo.InvariantCulture));
        return this;
    }

    public NdjsonLine Bool(string key, bool value)
    {
        AppendKey(key);
        _text.Append(value ? "true" : "false");
        return this;
    }

    public string Finish() => _text.ToString() + "}";

    private void AppendKey(string key)
    {
        _text.Append(',');
        AppendString(key);
        _text.Append(':');
    }

    private void AppendString(string value)
    {
        _text.Append('"');
        foreach (var c in value)
        {
            switch (c)
            {
                case '"':
                    _text.Append("\\\"");
                    break;
                case '\\':
                    _text.Append("\\\\");
                    break;
                case '\n':
                    _text.Append("\\n");
                    break;
                case '\r':
                    _text.Append("\\r");
                    break;
                case '\t':
                    _text.Append("\\t");
                    break;
                case < ' ':
                    _text.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    break;
                default:
                    _text.Append(c);
                    break;
            }
        }

        _text.Append('"');
    }
}
