using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text.Json;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Physics3D.Cases;

/// <summary>
/// One line of a Jolt recording (ADR 0020, <c>eng/oracles/jolt/dump_jolt.cpp</c>): a tag of one or more words, then floats written with <c>%.9g</c>, so they parse back to
/// exactly the binary32 Jolt held. The tag is everything before the first token that is a number.
/// </summary>
internal sealed class JoltRow
{
    private readonly float[] _values;

    public JoltRow(string tag, float[] values, int line)
    {
        Tag = tag;
        _values = values;
        Line = line;
    }

    public string Tag { get; }

    public int Line { get; }

    public int Count => _values.Length;

    public float this[int i] => _values[i];

    public Vector3 V(int at) => new(_values[at], _values[at + 1], _values[at + 2]);

    public string Where => Tag + " (recording line " + Line.ToString(CultureInfo.InvariantCulture) + ")";
}

/// <summary>The embedded recordings of Jolt Physics and the named tolerances (<c>tolerances.json</c>). Portable: no file access, so it runs on AOT and WASM.</summary>
internal static class Jolt
{
    private static readonly Dictionary<string, List<JoltRow>> Cache = [];

    /// <summary>The rows of <c>tests/recordings/jolt/&lt;file&gt;</c>.</summary>
    public static List<JoltRow> Rows(string file)
    {
        if (Cache.TryGetValue(file, out var cached))
        {
            return cached;
        }

        var resource = "jolt/" + file;
        using var stream = typeof(Jolt).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException("Missing embedded resource " + resource);
        using var reader = new StreamReader(stream);
        var rows = new List<JoltRow>();
        var number = 0;
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            number++;
            if (line.Length == 0)
            {
                continue;
            }

            var tokens = line.Split(' ');
            var first = 0;
            while (first < tokens.Length && !IsNumber(tokens[first]))
            {
                first++;
            }

            var values = new float[tokens.Length - first];
            for (var i = 0; i < values.Length; i++)
            {
                values[i] = float.Parse(tokens[first + i], NumberStyles.Float, CultureInfo.InvariantCulture);
            }

            rows.Add(new JoltRow(string.Join(' ', tokens, 0, first), values, number));
        }

        Cache[file] = rows;
        return rows;
    }

    /// <summary>The row of <paramref name="file"/> with exactly this tag.</summary>
    public static JoltRow Row(string file, string tag)
    {
        foreach (var row in Rows(file))
        {
            if (row.Tag == tag)
            {
                return row;
            }
        }

        throw new InvalidOperationException("The recording " + file + " has no row '" + tag + "'.");
    }

    public static float Tolerance(string name)
    {
        using var stream = typeof(Jolt).Assembly.GetManifestResourceStream("tolerances.json")
            ?? throw new InvalidOperationException("Missing embedded resource tolerances.json");
        using var reader = new StreamReader(stream);
        using var doc = JsonDocument.Parse(reader.ReadToEnd());
        return (float)doc.RootElement.GetProperty("tolerances").GetProperty(name).GetProperty("value").GetDouble();
    }

    private static bool IsNumber(string token) =>
        token.Length > 0 && (char.IsDigit(token[0]) || ((token[0] == '-' || token[0] == '.') && token.Length > 1 && (char.IsDigit(token[1]) || token[1] == '.')))
        && float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
}

/// <summary>Comparisons of a measured value with a recorded one, failing with where the difference is.</summary>
internal static class Near
{
    public static void Value(string where, string what, float expected, float actual, float tolerance)
    {
        if (!(MathF.Abs(expected - actual) <= tolerance))
        {
            Assert.Fail($"{where}: {what} is {actual.ToString("R", CultureInfo.InvariantCulture)} but Jolt recorded {expected.ToString("R", CultureInfo.InvariantCulture)} (tolerance {tolerance.ToString("R", CultureInfo.InvariantCulture)}).");
        }
    }

    public static void Vec(string where, string what, Vector3 expected, Vector3 actual, float tolerance)
    {
        Value(where, what + ".X", expected.X, actual.X, tolerance);
        Value(where, what + ".Y", expected.Y, actual.Y, tolerance);
        Value(where, what + ".Z", expected.Z, actual.Z, tolerance);
    }
}
