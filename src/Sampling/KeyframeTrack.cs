using System;

namespace DotNetGE.Sampling;

/// <summary>How a <see cref="KeyframeTrack"/> gets from one key to the next. The three modes are those of glTF animation samplers.</summary>
[UnstableApi]
public enum Interpolation : byte
{
    /// <summary>The value of a key holds until the next key.</summary>
    Step = 0,

    /// <summary>The value moves in a straight line from one key to the next; a rotation track takes the shortest arc (spherical linear interpolation).</summary>
    Linear = 1,

    /// <summary>A cubic Hermite spline through the keys. Every key carries an in-tangent, a value and an out-tangent, in that order.</summary>
    CubicSpline = 2,
}

/// <summary>
/// The keys of one animated channel and the maths that samples them (ADR 0028): a strictly increasing list of key times, a value of one to sixteen floats at each, and an
/// <see cref="Interpolation"/>. It follows the sampler of glTF 2.0 so a clip imported from a glTF plays as its author saw it: before the first key and after the last the track holds that
/// key's value; <see cref="Interpolation.CubicSpline"/> keys carry tangents scaled to the seconds between keys; a rotation track holds unit quaternions as <c>x, y, z, w</c>, blends them on the
/// shortest arc and normalises what it returns. The class is immutable and the same for every runtime, so a Game, a Server and a tool sample alike. Looping is the caller's: give <see cref="Sample"/>
/// a time already wrapped by <see cref="Playback"/> or <see cref="TimeMath"/>.
/// </summary>
[UnstableApi]
public sealed class KeyframeTrack
{
    /// <summary>The most floats one key may hold.</summary>
    public const int MaxComponents = 16;

    private readonly float[] _times;
    private readonly float[] _values;
    private readonly int _stride;

    /// <summary>Creates a track.</summary>
    /// <param name="times">The key times in seconds, finite and strictly increasing; at least one.</param>
    /// <param name="values">
    /// The key values, <paramref name="components"/> floats per key in key order. A <see cref="Interpolation.CubicSpline"/> track has three groups per key (in-tangent, value, out-tangent), so
    /// <c>3 * components</c> floats per key.
    /// </param>
    /// <param name="components">How many floats make up one value (1 for a scalar, 3 for a position, 4 for a rotation).</param>
    /// <param name="interpolation">How the keys are joined.</param>
    /// <param name="isRotation">True when a value is a unit quaternion (<c>x, y, z, w</c>); needs four components.</param>
    /// <exception cref="ArgumentException">A time is not finite or does not increase, a value is not finite, the counts disagree, or a rotation does not have four components.</exception>
    public KeyframeTrack(ReadOnlySpan<float> times, ReadOnlySpan<float> values, int components, Interpolation interpolation, bool isRotation = false)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(components, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(components, MaxComponents);
        if (!Enum.IsDefined(interpolation))
        {
            throw new ArgumentOutOfRangeException(nameof(interpolation));
        }

        if (times.Length == 0)
        {
            throw new ArgumentException("A track needs at least one key.", nameof(times));
        }

        if (isRotation && components != 4)
        {
            throw new ArgumentException("A rotation track has four components.", nameof(components));
        }

        _stride = interpolation == Interpolation.CubicSpline ? 3 * components : components;
        if (values.Length != (long)times.Length * _stride)
        {
            throw new ArgumentException($"{times.Length} keys of {_stride} floats need {(long)times.Length * _stride} values, and {values.Length} were given.", nameof(values));
        }

        for (var i = 0; i < times.Length; i++)
        {
            if (!float.IsFinite(times[i]))
            {
                throw new ArgumentException($"Key {i} has a time that is not finite.", nameof(times));
            }

            if (i > 0 && !(times[i] > times[i - 1]))
            {
                throw new ArgumentException($"Key {i} is at {times[i]}, which is not after the key before it ({times[i - 1]}).", nameof(times));
            }
        }

        for (var i = 0; i < values.Length; i++)
        {
            if (!float.IsFinite(values[i]))
            {
                throw new ArgumentException($"Value {i} is not finite.", nameof(values));
            }
        }

        _times = times.ToArray();
        _values = values.ToArray();
        Components = components;
        Interpolation = interpolation;
        IsRotation = isRotation;
    }

    /// <summary>How many floats a sampled value holds.</summary>
    public int Components { get; }

    /// <summary>How the keys are joined.</summary>
    public Interpolation Interpolation { get; }

    /// <summary>True when a value is a unit quaternion.</summary>
    public bool IsRotation { get; }

    /// <summary>The number of keys.</summary>
    public int Count => _times.Length;

    /// <summary>The key times in seconds.</summary>
    public ReadOnlySpan<float> Times => _times;

    /// <summary>The key values as given to the constructor.</summary>
    public ReadOnlySpan<float> Values => _values;

    /// <summary>The time of the first key.</summary>
    public float StartTime => _times[0];

    /// <summary>The time of the last key: the track's duration when it starts at zero.</summary>
    public float EndTime => _times[^1];

    /// <summary>Writes the value of the track at <paramref name="time"/> into the first <see cref="Components"/> floats of <paramref name="result"/>.</summary>
    /// <param name="time">Seconds; before the first key the track gives the first value and after the last the last. NaN gives the first.</param>
    /// <param name="result">Room for at least <see cref="Components"/> floats.</param>
    /// <exception cref="ArgumentException"><paramref name="result"/> is too small.</exception>
    public void Sample(float time, Span<float> result)
    {
        if (result.Length < Components)
        {
            throw new ArgumentException($"The result needs room for {Components} floats.", nameof(result));
        }

        var count = _times.Length;
        if (!(time > _times[0]))
        {
            Copy(0, result);
            return;
        }

        if (time >= _times[count - 1])
        {
            Copy(count - 1, result);
            return;
        }

        // The last key at or before the time: _times[segment] <= time < _times[segment + 1].
        var low = 0;
        var high = count - 1;
        while (high - low > 1)
        {
            var middle = (low + high) >> 1;
            if (_times[middle] <= time)
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }

        var segment = low;
        var span = _times[segment + 1] - _times[segment];
        var t = (time - _times[segment]) / span;
        switch (Interpolation)
        {
            case Interpolation.Step:
                Copy(segment, result);
                break;
            case Interpolation.Linear:
                Linear(segment, t, result);
                break;
            default:
                Cubic(segment, t, span, result);
                break;
        }
    }

    /// <summary>Samples a one-component track.</summary>
    /// <exception cref="InvalidOperationException">The track has more than one component.</exception>
    public float SampleScalar(float time)
    {
        if (Components != 1)
        {
            throw new InvalidOperationException("The track has " + Components + " components, not one.");
        }

        Span<float> value = stackalloc float[1];
        Sample(time, value);
        return value[0];
    }

    private int ValueOffset(int key) => key * _stride + (Interpolation == Interpolation.CubicSpline ? Components : 0);

    private void Copy(int key, Span<float> result) => _values.AsSpan(ValueOffset(key), Components).CopyTo(result);

    private void Linear(int segment, float t, Span<float> result)
    {
        var a = _values.AsSpan(ValueOffset(segment), Components);
        var b = _values.AsSpan(ValueOffset(segment + 1), Components);
        if (IsRotation)
        {
            Slerp(a, b, t, result);
            return;
        }

        for (var i = 0; i < Components; i++)
        {
            result[i] = a[i] + (b[i] - a[i]) * t;
        }
    }

    private void Cubic(int segment, float t, float span, Span<float> result)
    {
        var start = _values.AsSpan(segment * _stride, _stride);
        var end = _values.AsSpan((segment + 1) * _stride, _stride);
        var t2 = t * t;
        var t3 = t2 * t;
        var h00 = 2 * t3 - 3 * t2 + 1;
        var h10 = t3 - 2 * t2 + t;
        var h01 = -2 * t3 + 3 * t2;
        var h11 = t3 - t2;
        for (var i = 0; i < Components; i++)
        {
            var v0 = start[Components + i];
            var outTangent = start[2 * Components + i];
            var v1 = end[Components + i];
            var inTangent = end[i];
            result[i] = h00 * v0 + h10 * span * outTangent + h01 * v1 + h11 * span * inTangent;
        }

        if (IsRotation)
        {
            Normalize(result);
        }
    }

    private static void Slerp(ReadOnlySpan<float> a, ReadOnlySpan<float> b, float t, Span<float> result)
    {
        var dot = a[0] * b[0] + a[1] * b[1] + a[2] * b[2] + a[3] * b[3];
        var sign = dot < 0 ? -1f : 1f;
        dot *= sign;
        float wa;
        float wb;
        if (dot > 0.9995f)
        {
            // Nearly parallel: the arc is a straight line to within rounding.
            wa = 1 - t;
            wb = t;
        }
        else
        {
            var theta = MathF.Acos(dot);
            var sin = MathF.Sin(theta);
            wa = MathF.Sin((1 - t) * theta) / sin;
            wb = MathF.Sin(t * theta) / sin;
        }

        for (var i = 0; i < 4; i++)
        {
            result[i] = wa * a[i] + wb * sign * b[i];
        }

        Normalize(result);
    }

    private static void Normalize(Span<float> q)
    {
        var length = MathF.Sqrt(q[0] * q[0] + q[1] * q[1] + q[2] * q[2] + q[3] * q[3]);
        if (length > 0)
        {
            var scale = 1 / length;
            q[0] *= scale;
            q[1] *= scale;
            q[2] *= scale;
            q[3] *= scale;
        }
    }
}
