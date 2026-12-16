using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using DotNetGE.Sampling;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Animation.Cases;

/// <summary>Reads the named tolerances from the assembly's embedded <c>tolerances.json</c>, so the values are the same on every host (CoreCLR, NativeAOT, Mono WASM).</summary>
internal static class Tolerances
{
    public static double Of(string name)
    {
        using var stream = typeof(Tolerances).Assembly.GetManifestResourceStream("tolerances.json")
            ?? throw new InvalidOperationException("Missing embedded resource tolerances.json");
        using var reader = new StreamReader(stream);
        using var doc = JsonDocument.Parse(reader.ReadToEnd());
        return doc.RootElement.GetProperty("tolerances").GetProperty(name).GetProperty("value").GetDouble();
    }
}

/// <summary>Random inputs: the helpers a Case uses on top of its seeded stream.</summary>
internal static class Draw
{
    /// <summary>A value in [low, high).</summary>
    public static double Between(ref SeededRandom random, double low, double high) => low + random.NextDouble() * (high - low);

    public static float BetweenF(ref SeededRandom random, double low, double high) => (float)Between(ref random, low, high);

    public static bool Chance(ref SeededRandom random, double probability) => random.NextDouble() < probability;
}

/// <summary>A keyframe track as the Case drew it, kept as the plain arrays the constructor takes so a reference model can read the same numbers.</summary>
internal sealed class TrackData
{
    public required float[] Times { get; init; }

    public required float[] Values { get; init; }

    public required int Components { get; init; }

    public required Interpolation Interpolation { get; init; }

    public required bool IsRotation { get; init; }

    public KeyframeTrack Build() => new(Times, Values, Components, Interpolation, IsRotation);

    /// <summary>A random track of one to eight keys, from 0.05 to 1 second apart, with values in [-4, 4] (or random unit quaternions for a rotation).</summary>
    public static TrackData Random(ref SeededRandom random, Interpolation interpolation, bool isRotation)
    {
        var count = 1 + random.NextInt(8);
        var components = isRotation ? 4 : 1 + random.NextInt(4);
        var times = new float[count];
        var clock = (float)Draw.Between(ref random, -1, 1);
        for (var i = 0; i < count; i++)
        {
            times[i] = clock;
            clock += Draw.BetweenF(ref random, 0.05, 1);
        }

        var groups = interpolation == Interpolation.CubicSpline ? 3 : 1;
        var values = new float[count * groups * components];
        for (var key = 0; key < count; key++)
        {
            for (var group = 0; group < groups; group++)
            {
                // A tangent group (0 in, 2 out) is any vector; the value group (the middle of a spline, the only one otherwise) is a point or a unit quaternion.
                var isValue = groups == 1 || group == 1;
                var offset = (key * groups + group) * components;
                if (isRotation && isValue)
                {
                    var q = new double[4];
                    var length = 0.0;
                    while (length < 0.2)
                    {
                        length = 0;
                        for (var j = 0; j < 4; j++)
                        {
                            q[j] = Draw.Between(ref random, -1, 1);
                            length += q[j] * q[j];
                        }
                    }

                    length = Math.Sqrt(length);
                    for (var j = 0; j < 4; j++)
                    {
                        values[offset + j] = (float)(q[j] / length);
                    }
                }
                else
                {
                    var range = isValue ? 4 : 2;
                    for (var j = 0; j < components; j++)
                    {
                        values[offset + j] = Draw.BetweenF(ref random, -range, range);
                    }
                }
            }
        }

        return new TrackData { Times = times, Values = values, Components = components, Interpolation = interpolation, IsRotation = isRotation };
    }
}

/// <summary>
/// Naive reference models (ADR 0020, oracle kind "naive test-only reference model"): each is written the slow, obvious way from the definition, in double precision, and shares no code with the engine. The keyframe
/// model follows the glTF 2.0 sampler text, the timeline model walks a clip segment by segment, and the marker model checks every instant of a fine grid.
/// </summary>
internal static class Reference
{
    /// <summary>The value of a track at <paramref name="time"/> by scanning for the segment.</summary>
    public static double[] Sample(TrackData track, double time)
    {
        var count = track.Times.Length;
        var c = track.Components;
        var groups = track.Interpolation == Interpolation.CubicSpline ? 3 : 1;

        double[] Value(int key)
        {
            var result = new double[c];
            for (var j = 0; j < c; j++)
            {
                result[j] = track.Values[(key * groups + (groups == 3 ? 1 : 0)) * c + j];
            }

            return result;
        }

        double[] Tangent(int key, int which)
        {
            var result = new double[c];
            for (var j = 0; j < c; j++)
            {
                result[j] = track.Values[(key * 3 + which) * c + j];
            }

            return result;
        }

        if (time <= track.Times[0])
        {
            return Value(0);
        }

        if (time >= track.Times[count - 1])
        {
            return Value(count - 1);
        }

        var k = 0;
        while (track.Times[k + 1] <= time)
        {
            k++;
        }

        double t0 = track.Times[k];
        double t1 = track.Times[k + 1];
        var u = (time - t0) / (t1 - t0);
        var a = Value(k);
        var b = Value(k + 1);
        switch (track.Interpolation)
        {
            case Interpolation.Step:
                return a;
            case Interpolation.Linear:
                if (track.IsRotation)
                {
                    return Slerp(a, b, u);
                }

                var lerp = new double[c];
                for (var j = 0; j < c; j++)
                {
                    lerp[j] = (1 - u) * a[j] + u * b[j];
                }

                return lerp;
            default:
                var outTangent = Tangent(k, 2);
                var inTangent = Tangent(k + 1, 0);
                var h = t1 - t0;
                var spline = new double[c];
                for (var j = 0; j < c; j++)
                {
                    // The Hermite basis written out from its definition: p(u) = (2u^3 - 3u^2 + 1) p0 + (u^3 - 2u^2 + u) h m0 + (-2u^3 + 3u^2) p1 + (u^3 - u^2) h m1.
                    spline[j] = (2 * u * u * u - 3 * u * u + 1) * a[j] + (u * u * u - 2 * u * u + u) * h * outTangent[j] + (-2 * u * u * u + 3 * u * u) * b[j] + (u * u * u - u * u) * h * inTangent[j];
                }

                return track.IsRotation ? Normalize(spline) : spline;
        }
    }

    /// <summary>
    /// Spherical interpolation as a power of the relative rotation, not as the sine-weighted sum the engine uses: <c>a * (a^-1 * b)^u</c>, with <c>b</c> negated first when that is the shorter way round.
    /// </summary>
    public static double[] Slerp(double[] a, double[] b, double u)
    {
        var dot = a[0] * b[0] + a[1] * b[1] + a[2] * b[2] + a[3] * b[3];
        var target = dot < 0 ? new[] { -b[0], -b[1], -b[2], -b[3] } : b;
        var relative = Multiply([-a[0], -a[1], -a[2], a[3]], target);
        var w = Math.Clamp(relative[3], -1, 1);
        var sine = Math.Sqrt(1 - w * w);
        if (sine < 1e-12)
        {
            return Normalize(a);
        }

        var half = Math.Acos(w) * u;
        var scale = Math.Sin(half) / sine;
        var partial = new[] { relative[0] * scale, relative[1] * scale, relative[2] * scale, Math.Cos(half) };
        return Normalize(Multiply(a, partial));
    }

    public static double[] Multiply(double[] a, double[] b) =>
    [
        a[3] * b[0] + a[0] * b[3] + a[1] * b[2] - a[2] * b[1],
        a[3] * b[1] - a[0] * b[2] + a[1] * b[3] + a[2] * b[0],
        a[3] * b[2] + a[0] * b[1] - a[1] * b[0] + a[2] * b[3],
        a[3] * b[3] - a[0] * b[0] - a[1] * b[1] - a[2] * b[2],
    ];

    public static double[] Normalize(double[] q)
    {
        var length = 0.0;
        foreach (var x in q)
        {
            length += x * x;
        }

        length = Math.Sqrt(length);
        var result = new double[q.Length];
        for (var i = 0; i < q.Length; i++)
        {
            result[i] = q[i] / length;
        }

        return result;
    }

    /// <summary>
    /// The CSS cubic Bezier timing function by bisection: the parameter s with x(s) = t to machine precision, then y(s). The curve runs from (0, 0) to (1, 1) through the control points.
    /// </summary>
    public static double Bezier(double x1, double y1, double x2, double y2, double t)
    {
        static double At(double s, double p1, double p2) => 3 * (1 - s) * (1 - s) * s * p1 + 3 * (1 - s) * s * s * p2 + s * s * s;

        double low = 0;
        double high = 1;
        for (var i = 0; i < 100; i++)
        {
            var middle = (low + high) / 2;
            if (At(middle, x1, x2) < t)
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }

        return At((low + high) / 2, y1, y2);
    }

    /// <summary>
    /// Where a clip of <paramref name="duration"/> seconds is after <paramref name="elapsed"/> seconds of playback, by walking it from the start: forward moves up from 0, reverse moves down from the end, and ping-pong turns
    /// at each end. A walk that reaches the far end of its pass wraps (when it loops) or stops there. <paramref name="movingForward"/> is the direction the walk ended in.
    /// </summary>
    public static double Walk(double elapsed, double duration, PlaybackDirection direction, bool loops, out bool movingForward)
    {
        var position = direction == PlaybackDirection.Reverse ? duration : 0;
        var step = direction == PlaybackDirection.Reverse ? -1 : 1;
        var remaining = elapsed;
        while (remaining > 0)
        {
            var toEdge = step > 0 ? duration - position : position;
            if (remaining < toEdge)
            {
                position += step * remaining;
                movingForward = step > 0;
                return position;
            }

            remaining -= toEdge;
            position = step > 0 ? duration : 0;
            if (direction == PlaybackDirection.PingPong)
            {
                if (step > 0)
                {
                    step = -1;
                    continue;
                }

                if (!loops)
                {
                    movingForward = false;
                    return position;
                }

                step = 1;
                continue;
            }

            if (!loops)
            {
                movingForward = step > 0;
                return position;
            }

            position = direction == PlaybackDirection.Reverse ? duration : 0;
        }

        movingForward = step > 0;
        return position;
    }

    /// <summary>The grid the marker model checks, in steps per second. Durations and markers are whole numbers of steps, so every instant a marker can be reached at is on the grid.</summary>
    public const int GridPerSecond = 64;

    private const double Epsilon = 1.0 / (1 << 20);

    /// <summary>
    /// The instants in the window at which the playback is at <paramref name="marker"/>: the window is open at <paramref name="previous"/> (closed when <paramref name="includeStart"/>) and closed at <paramref name="current"/>. At an
    /// instant the playback can be at two places (the end of one pass and the start of the next, or the turning point), so both limits are looked at, a hair either side: the limit before exists after time 0, and the limit
    /// after exists unless a pass that does not loop has ended.
    /// </summary>
    public static List<double> Instants(Playback playback, double marker, double previous, double current, bool includeStart)
    {
        var found = new List<double>();
        var first = (long)Math.Max(0, Math.Floor(previous * GridPerSecond));
        var last = (long)Math.Floor(current * GridPerSecond);
        for (var k = first; k <= last; k++)
        {
            var t = k / (double)GridPerSecond;
            if (t > current || t < previous || (t == previous && !includeStart))
            {
                continue;
            }

            if (!playback.Loops && t > playback.Length)
            {
                continue;
            }

            var reached = false;
            if (t > 0)
            {
                var before = Walk(t - Epsilon, playback.Duration, playback.Direction, playback.Loops, out _);
                reached |= Math.Abs(before - marker) < 1.5 * Epsilon;
            }

            if (playback.Loops || t < playback.Length)
            {
                var after = Walk(t + Epsilon, playback.Duration, playback.Direction, playback.Loops, out _);
                reached |= Math.Abs(after - marker) < 1.5 * Epsilon;
            }

            if (reached)
            {
                found.Add(t);
            }
        }

        return found;
    }
}
