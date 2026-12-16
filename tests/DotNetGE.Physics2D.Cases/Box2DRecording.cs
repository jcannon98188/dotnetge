using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Physics2D.Cases;

/// <summary>
/// One recorded line of a Box2D recording (ADR 0020): a tag, then whitespace separated tokens read in order. Floats are the <c>%.9g</c> text of a
/// binary32, so they parse back to exactly the value Box2D held. The markers <c>&gt;</c> and <c>|</c> separate inputs from outputs.
/// </summary>
internal sealed class Row
{
    private readonly string[] _tokens;
    private int _next = 1;

    public Row(string[] tokens, int line)
    {
        _tokens = tokens;
        Line = line;
    }

    public string Tag => _tokens[0];

    public int Line { get; }

    public string Where => Tag + " (recording line " + Line.ToString(CultureInfo.InvariantCulture) + ")";

    public bool AtEnd => _next >= _tokens.Length;

    /// <summary>Rewinds to the first token after the tag, so a cached recording can be read again.</summary>
    public void Reset() => _next = 1;

    public string Peek => _tokens[_next];

    public void Marker(string marker)
    {
        var token = _tokens[_next++];
        if (token != marker)
        {
            Assert.Fail(Where + ": expected the marker '" + marker + "' but found '" + token + "'.");
        }
    }

    public float F()
    {
        var token = _tokens[_next++];
        return token switch
        {
            "nan" => float.NaN,
            "inf" => float.PositiveInfinity,
            "-inf" => float.NegativeInfinity,
            _ => float.Parse(token, NumberStyles.Float, CultureInfo.InvariantCulture),
        };
    }

    public int I() => int.Parse(_tokens[_next++], NumberStyles.Integer, CultureInfo.InvariantCulture);

    public ulong U() => ulong.Parse(_tokens[_next++], NumberStyles.Integer, CultureInfo.InvariantCulture);

    public bool B() => I() != 0;

    public Vec2 V()
    {
        var x = F();
        var y = F();
        return new Vec2(x, y);
    }

    public Rot R()
    {
        var c = F();
        var s = F();
        return new Rot(c, s);
    }

    public Xform X()
    {
        var p = V();
        var q = R();
        return new Xform(p, q);
    }

    public Aabb Box()
    {
        var lower = V();
        var upper = V();
        return new Aabb(lower, upper);
    }

    /// <summary>A polygon: count radius centroid vertices normals.</summary>
    public Polygon Poly()
    {
        var polygon = new Polygon { Count = I(), Radius = F(), Centroid = V() };
        for (var i = 0; i < polygon.Count; ++i)
        {
            polygon.Vertices[i] = V();
        }

        for (var i = 0; i < polygon.Count; ++i)
        {
            polygon.Normals[i] = V();
        }

        return polygon;
    }

    /// <summary>A proxy: count radius points.</summary>
    public ShapeProxy Proxy()
    {
        var proxy = new ShapeProxy { Count = I(), Radius = F() };
        for (var i = 0; i < proxy.Count; ++i)
        {
            proxy.Points[i] = V();
        }

        return proxy;
    }

    /// <summary>A simplex cache: count indexA[3] indexB[3].</summary>
    public SimplexCache Cache()
    {
        var cache = new SimplexCache { Count = (ushort)I() };
        for (var i = 0; i < 3; ++i)
        {
            cache.IndexA[i] = (byte)I();
        }

        for (var i = 0; i < 3; ++i)
        {
            cache.IndexB[i] = (byte)I();
        }

        return cache;
    }

    /// <summary>A cast output: hit normal point fraction iterations.</summary>
    public CastOutput Cast()
    {
        var hit = B();
        var normal = V();
        var point = V();
        var fraction = F();
        var iterations = I();
        return new CastOutput { Hit = hit, Normal = normal, Point = point, Fraction = fraction, Iterations = iterations };
    }

    /// <summary>A manifold: pointCount normal then per point point anchorA anchorB separation id.</summary>
    public Manifold Mani()
    {
        var manifold = new Manifold { PointCount = I(), Normal = V() };
        for (var i = 0; i < manifold.PointCount; ++i)
        {
            var point = new ManifoldPoint { Point = V(), AnchorA = V(), AnchorB = V(), Separation = F(), Id = (ushort)I() };
            manifold.Points[i] = point;
        }

        return manifold;
    }
}

/// <summary>Loads the embedded Box2D recordings and the named tolerances.</summary>
internal static class Recordings
{
    private static readonly Dictionary<string, List<Row>> s_cache = new(StringComparer.Ordinal);

    public static List<Row> Load(string file)
    {
        if (s_cache.TryGetValue(file, out var cached))
        {
            foreach (var row in cached)
            {
                row.Reset();
            }

            return cached;
        }

        var resource = "box2d/" + file;
        using var stream = typeof(Recordings).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException("Missing embedded resource " + resource);
        using var reader = new StreamReader(stream);
        var rows = new List<Row>();
        var number = 0;
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            number++;
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            rows.Add(new Row(line.Split(' '), number));
        }

        s_cache[file] = rows;
        return rows;
    }

    public static float Tolerance(string name)
    {
        using var stream = typeof(Recordings).Assembly.GetManifestResourceStream("tolerances.json")
            ?? throw new InvalidOperationException("Missing embedded resource tolerances.json");
        using var doc = JsonDocument.Parse(stream);
        return (float)doc.RootElement.GetProperty("tolerances").GetProperty(name).GetProperty("value").GetDouble();
    }
}

/// <summary>The shape tables a recording starts with; later records refer to a shape by its index in its kind's table.</summary>
internal sealed class ShapeTables
{
    public List<Circle> Circles { get; } = new();

    public List<Capsule> Capsules { get; } = new();

    public List<Segment> Segments { get; } = new();

    public List<Polygon> Polygons { get; } = new();

    public List<ChainSegment> Chains { get; } = new();

    public static ShapeTables From(List<Row> rows)
    {
        var tables = new ShapeTables();
        foreach (var row in rows)
        {
            switch (row.Tag)
            {
                case "circle":
                    row.I();
                    tables.Circles.Add(new Circle { Center = row.V(), Radius = row.F() });
                    break;
                case "capsule":
                    row.I();
                    tables.Capsules.Add(new Capsule { Center1 = row.V(), Center2 = row.V(), Radius = row.F() });
                    break;
                case "segment":
                    row.I();
                    tables.Segments.Add(new Segment { Point1 = row.V(), Point2 = row.V() });
                    break;
                case "polygon":
                    row.I();
                    tables.Polygons.Add(row.Poly());
                    break;
                case "chain":
                    row.I();
                    var ghost1 = row.V();
                    var point1 = row.V();
                    var point2 = row.V();
                    var ghost2 = row.V();
                    tables.Chains.Add(new ChainSegment
                    {
                        Ghost1 = ghost1,
                        Segment = new Segment { Point1 = point1, Point2 = point2 },
                        Ghost2 = ghost2,
                        ChainId = row.I(),
                    });
                    break;
            }
        }

        return tables;
    }
}

/// <summary>Comparisons of port output against recorded Box2D output. A float differing by more than the tolerance fails the Case with the record's line.</summary>
internal static class Cmp
{
    public static bool Same(float expected, float actual, float tolerance)
    {
        if (expected.Equals(actual))
        {
            return true;
        }

        return MathF.Abs(expected - actual) <= tolerance;
    }

    public static void F(Row row, string what, float expected, float actual, float tolerance)
    {
        if (!Same(expected, actual, tolerance))
        {
            Assert.Fail($"{row.Where}: {what} expected {expected:R} but was {actual:R} (tolerance {tolerance:R}).");
        }
    }

    public static void I(Row row, string what, int expected, int actual)
    {
        if (expected != actual)
        {
            Assert.Fail($"{row.Where}: {what} expected {expected} but was {actual}.");
        }
    }

    public static void V(Row row, string what, Vec2 expected, Vec2 actual, float tolerance)
    {
        if (!Same(expected.X, actual.X, tolerance) || !Same(expected.Y, actual.Y, tolerance))
        {
            Assert.Fail($"{row.Where}: {what} expected ({expected.X:R}, {expected.Y:R}) but was ({actual.X:R}, {actual.Y:R}) (tolerance {tolerance:R}).");
        }
    }

    public static void R(Row row, string what, Rot expected, Rot actual, float tolerance)
    {
        if (!Same(expected.C, actual.C, tolerance) || !Same(expected.S, actual.S, tolerance))
        {
            Assert.Fail($"{row.Where}: {what} expected (c {expected.C:R}, s {expected.S:R}) but was (c {actual.C:R}, s {actual.S:R}) (tolerance {tolerance:R}).");
        }
    }

    public static void X(Row row, string what, Xform expected, Xform actual, float tolerance)
    {
        V(row, what + ".p", expected.P, actual.P, tolerance);
        R(row, what + ".q", expected.Q, actual.Q, tolerance);
    }

    public static void Box(Row row, string what, Aabb expected, Aabb actual, float tolerance)
    {
        V(row, what + ".lower", expected.LowerBound, actual.LowerBound, tolerance);
        V(row, what + ".upper", expected.UpperBound, actual.UpperBound, tolerance);
    }

    public static void Poly(Row row, string what, in Polygon expected, in Polygon actual, float tolerance)
    {
        I(row, what + ".count", expected.Count, actual.Count);
        F(row, what + ".radius", expected.Radius, actual.Radius, tolerance);
        V(row, what + ".centroid", expected.Centroid, actual.Centroid, tolerance);
        for (var i = 0; i < expected.Count && i < actual.Count; ++i)
        {
            V(row, what + ".vertex" + i, expected.Vertices[i], actual.Vertices[i], tolerance);
            V(row, what + ".normal" + i, expected.Normals[i], actual.Normals[i], tolerance);
        }
    }

    public static void Proxy(Row row, string what, in ShapeProxy expected, in ShapeProxy actual, float tolerance)
    {
        I(row, what + ".count", expected.Count, actual.Count);
        F(row, what + ".radius", expected.Radius, actual.Radius, tolerance);
        for (var i = 0; i < expected.Count && i < actual.Count; ++i)
        {
            V(row, what + ".point" + i, expected.Points[i], actual.Points[i], tolerance);
        }
    }

    public static void Cache(Row row, string what, in SimplexCache expected, in SimplexCache actual)
    {
        I(row, what + ".count", expected.Count, actual.Count);
        for (var i = 0; i < 3; ++i)
        {
            I(row, what + ".indexA" + i, expected.IndexA[i], actual.IndexA[i]);
            I(row, what + ".indexB" + i, expected.IndexB[i], actual.IndexB[i]);
        }
    }

    public static void Cast(Row row, string what, in CastOutput expected, in CastOutput actual, float tolerance)
    {
        I(row, what + ".hit", expected.Hit ? 1 : 0, actual.Hit ? 1 : 0);
        I(row, what + ".iterations", expected.Iterations, actual.Iterations);
        V(row, what + ".normal", expected.Normal, actual.Normal, tolerance);
        V(row, what + ".point", expected.Point, actual.Point, tolerance);
        F(row, what + ".fraction", expected.Fraction, actual.Fraction, tolerance);
    }

    public static void Mani(Row row, string what, in Manifold expected, in Manifold actual, float tolerance)
    {
        I(row, what + ".pointCount", expected.PointCount, actual.PointCount);
        V(row, what + ".normal", expected.Normal, actual.Normal, tolerance);
        for (var i = 0; i < expected.PointCount && i < actual.PointCount; ++i)
        {
            var e = expected.Points[i];
            var a = actual.Points[i];
            V(row, what + ".point" + i, e.Point, a.Point, tolerance);
            V(row, what + ".anchorA" + i, e.AnchorA, a.AnchorA, tolerance);
            V(row, what + ".anchorB" + i, e.AnchorB, a.AnchorB, tolerance);
            F(row, what + ".separation" + i, e.Separation, a.Separation, tolerance);
            I(row, what + ".id" + i, e.Id, a.Id);
        }
    }
}
