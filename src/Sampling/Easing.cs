using System;

namespace DotNetGE.Sampling;

/// <summary>
/// The named easing curves (ADR 0028): each maps progress from 0 to 1 onto an eased progress that starts at 0 and ends at 1. They are the curves of the common easing collection
/// (easings.net): <c>In</c> starts slowly, <c>Out</c> ends slowly and <c>InOut</c> does both. <c>Back</c>, <c>Elastic</c> and <c>Bounce</c> leave the 0 to 1 range on the way, on purpose.
/// </summary>
[UnstableApi]
public enum EasingKind : byte
{
    /// <summary>No easing: the eased progress is the progress.</summary>
    Linear = 0,

    /// <summary>Quadratic, slow start.</summary>
    QuadIn,

    /// <summary>Quadratic, slow end.</summary>
    QuadOut,

    /// <summary>Quadratic, slow start and end.</summary>
    QuadInOut,

    /// <summary>Cubic, slow start.</summary>
    CubicIn,

    /// <summary>Cubic, slow end.</summary>
    CubicOut,

    /// <summary>Cubic, slow start and end.</summary>
    CubicInOut,

    /// <summary>Quartic, slow start.</summary>
    QuartIn,

    /// <summary>Quartic, slow end.</summary>
    QuartOut,

    /// <summary>Quartic, slow start and end.</summary>
    QuartInOut,

    /// <summary>Quintic, slow start.</summary>
    QuintIn,

    /// <summary>Quintic, slow end.</summary>
    QuintOut,

    /// <summary>Quintic, slow start and end.</summary>
    QuintInOut,

    /// <summary>A quarter sine wave, slow start.</summary>
    SineIn,

    /// <summary>A quarter sine wave, slow end.</summary>
    SineOut,

    /// <summary>Half a cosine wave, slow start and end.</summary>
    SineInOut,

    /// <summary>Exponential, slow start.</summary>
    ExpoIn,

    /// <summary>Exponential, slow end.</summary>
    ExpoOut,

    /// <summary>Exponential, slow start and end.</summary>
    ExpoInOut,

    /// <summary>A circular arc, slow start.</summary>
    CircIn,

    /// <summary>A circular arc, slow end.</summary>
    CircOut,

    /// <summary>A circular arc, slow start and end.</summary>
    CircInOut,

    /// <summary>Pulls back below 0 before it starts.</summary>
    BackIn,

    /// <summary>Overshoots 1 before it settles.</summary>
    BackOut,

    /// <summary>Pulls back at the start and overshoots at the end.</summary>
    BackInOut,

    /// <summary>A spring that swings around 0 before it starts.</summary>
    ElasticIn,

    /// <summary>A spring that swings around 1 as it settles.</summary>
    ElasticOut,

    /// <summary>A spring at both ends.</summary>
    ElasticInOut,

    /// <summary>Bounces off 0 before it starts.</summary>
    BounceIn,

    /// <summary>Bounces off 1 as it settles.</summary>
    BounceOut,

    /// <summary>Bounces at both ends.</summary>
    BounceInOut,
}

/// <summary>Evaluates the named easing curves of <see cref="EasingKind"/>.</summary>
[UnstableApi]
public static class Easing
{
    private const float C1 = 1.70158f;
    private const float C2 = C1 * 1.525f;
    private const float C3 = C1 + 1f;
    private const float C4 = 2f * MathF.PI / 3f;
    private const float C5 = 2f * MathF.PI / 4.5f;
    private const float N1 = 7.5625f;
    private const float D1 = 2.75f;

    /// <summary>The eased progress for <paramref name="t"/>. The progress is clamped to 0 to 1 first, so 0 always gives 0 and 1 gives 1.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is not a defined curve.</exception>
    public static float Evaluate(EasingKind kind, float t)
    {
        t = float.IsNaN(t) ? 0f : Math.Clamp(t, 0f, 1f);
        if (t == 0f || t == 1f)
        {
            // Every curve is pinned at its ends, which the closed forms of Expo, Elastic and Back only reach to within rounding.
            if (!Enum.IsDefined(kind))
            {
                throw new ArgumentOutOfRangeException(nameof(kind));
            }

            return t;
        }

        switch (kind)
        {
            case EasingKind.Linear:
                return t;
            case EasingKind.QuadIn:
                return t * t;
            case EasingKind.QuadOut:
                return 1f - (1f - t) * (1f - t);
            case EasingKind.QuadInOut:
                return t < 0.5f ? 2f * t * t : 1f - Square(-2f * t + 2f) / 2f;
            case EasingKind.CubicIn:
                return t * t * t;
            case EasingKind.CubicOut:
                return 1f - Cube(1f - t);
            case EasingKind.CubicInOut:
                return t < 0.5f ? 4f * t * t * t : 1f - Cube(-2f * t + 2f) / 2f;
            case EasingKind.QuartIn:
                return Square(t * t);
            case EasingKind.QuartOut:
                return 1f - Square(Square(1f - t));
            case EasingKind.QuartInOut:
                return t < 0.5f ? 8f * Square(t * t) : 1f - Square(Square(-2f * t + 2f)) / 2f;
            case EasingKind.QuintIn:
                return Square(t * t) * t;
            case EasingKind.QuintOut:
                return 1f - Square(Square(1f - t)) * (1f - t);
            case EasingKind.QuintInOut:
                return t < 0.5f ? 16f * Square(t * t) * t : 1f - Square(Square(-2f * t + 2f)) * (-2f * t + 2f) / 2f;
            case EasingKind.SineIn:
                return 1f - MathF.Cos(t * MathF.PI / 2f);
            case EasingKind.SineOut:
                return MathF.Sin(t * MathF.PI / 2f);
            case EasingKind.SineInOut:
                return -(MathF.Cos(MathF.PI * t) - 1f) / 2f;
            case EasingKind.ExpoIn:
                return MathF.Pow(2f, 10f * t - 10f);
            case EasingKind.ExpoOut:
                return 1f - MathF.Pow(2f, -10f * t);
            case EasingKind.ExpoInOut:
                return t < 0.5f ? MathF.Pow(2f, 20f * t - 10f) / 2f : (2f - MathF.Pow(2f, -20f * t + 10f)) / 2f;
            case EasingKind.CircIn:
                return 1f - MathF.Sqrt(1f - t * t);
            case EasingKind.CircOut:
                return MathF.Sqrt(1f - Square(t - 1f));
            case EasingKind.CircInOut:
                return t < 0.5f ? (1f - MathF.Sqrt(1f - Square(2f * t))) / 2f : (MathF.Sqrt(1f - Square(-2f * t + 2f)) + 1f) / 2f;
            case EasingKind.BackIn:
                return C3 * t * t * t - C1 * t * t;
            case EasingKind.BackOut:
                return 1f + C3 * Cube(t - 1f) + C1 * Square(t - 1f);
            case EasingKind.BackInOut:
                return t < 0.5f
                    ? Square(2f * t) * ((C2 + 1f) * 2f * t - C2) / 2f
                    : (Square(2f * t - 2f) * ((C2 + 1f) * (t * 2f - 2f) + C2) + 2f) / 2f;
            case EasingKind.ElasticIn:
                return -MathF.Pow(2f, 10f * t - 10f) * MathF.Sin((t * 10f - 10.75f) * C4);
            case EasingKind.ElasticOut:
                return MathF.Pow(2f, -10f * t) * MathF.Sin((t * 10f - 0.75f) * C4) + 1f;
            case EasingKind.ElasticInOut:
                return t < 0.5f
                    ? -(MathF.Pow(2f, 20f * t - 10f) * MathF.Sin((20f * t - 11.125f) * C5)) / 2f
                    : MathF.Pow(2f, -20f * t + 10f) * MathF.Sin((20f * t - 11.125f) * C5) / 2f + 1f;
            case EasingKind.BounceIn:
                return 1f - BounceOut(1f - t);
            case EasingKind.BounceOut:
                return BounceOut(t);
            case EasingKind.BounceInOut:
                return t < 0.5f ? (1f - BounceOut(1f - 2f * t)) / 2f : (1f + BounceOut(2f * t - 1f)) / 2f;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    private static float Square(float x) => x * x;

    private static float Cube(float x) => x * x * x;

    private static float BounceOut(float t)
    {
        if (t < 1f / D1)
        {
            return N1 * t * t;
        }

        if (t < 2f / D1)
        {
            t -= 1.5f / D1;
            return N1 * t * t + 0.75f;
        }

        if (t < 2.5f / D1)
        {
            t -= 2.25f / D1;
            return N1 * t * t + 0.9375f;
        }

        t -= 2.625f / D1;
        return N1 * t * t + 0.984375f;
    }
}

/// <summary>
/// A cubic Bezier easing as CSS writes it, <c>cubic-bezier(x1, y1, x2, y2)</c>: a curve from (0, 0) to (1, 1) with two control points, read as eased progress against progress.
/// The x of both control points must lie in 0 to 1, which keeps the curve a function of progress; the y values may leave it.
/// </summary>
[UnstableApi]
public readonly struct CubicBezierEasing : IEquatable<CubicBezierEasing>
{
    /// <summary>Creates the easing.</summary>
    /// <exception cref="ArgumentOutOfRangeException">An x is outside 0 to 1, or a value is not finite.</exception>
    public CubicBezierEasing(float x1, float y1, float x2, float y2)
    {
        if (!(x1 >= 0f && x1 <= 1f))
        {
            throw new ArgumentOutOfRangeException(nameof(x1), x1, "The x of a control point is from 0 to 1.");
        }

        if (!(x2 >= 0f && x2 <= 1f))
        {
            throw new ArgumentOutOfRangeException(nameof(x2), x2, "The x of a control point is from 0 to 1.");
        }

        if (!float.IsFinite(y1) || !float.IsFinite(y2))
        {
            throw new ArgumentOutOfRangeException(nameof(y1), "A control point is not finite.");
        }

        X1 = x1;
        Y1 = y1;
        X2 = x2;
        Y2 = y2;
    }

    /// <summary>CSS <c>ease</c>: <c>cubic-bezier(0.25, 0.1, 0.25, 1)</c>.</summary>
    public static CubicBezierEasing Ease => new(0.25f, 0.1f, 0.25f, 1f);

    /// <summary>CSS <c>ease-in</c>: <c>cubic-bezier(0.42, 0, 1, 1)</c>.</summary>
    public static CubicBezierEasing EaseIn => new(0.42f, 0f, 1f, 1f);

    /// <summary>CSS <c>ease-out</c>: <c>cubic-bezier(0, 0, 0.58, 1)</c>.</summary>
    public static CubicBezierEasing EaseOut => new(0f, 0f, 0.58f, 1f);

    /// <summary>CSS <c>ease-in-out</c>: <c>cubic-bezier(0.42, 0, 0.58, 1)</c>.</summary>
    public static CubicBezierEasing EaseInOut => new(0.42f, 0f, 0.58f, 1f);

    /// <summary>The x of the first control point.</summary>
    public float X1 { get; }

    /// <summary>The y of the first control point.</summary>
    public float Y1 { get; }

    /// <summary>The x of the second control point.</summary>
    public float X2 { get; }

    /// <summary>The y of the second control point.</summary>
    public float Y2 { get; }

    /// <summary>The eased progress for <paramref name="t"/>, clamped to 0 to 1 first.</summary>
    public float Evaluate(float t)
    {
        t = float.IsNaN(t) ? 0f : Math.Clamp(t, 0f, 1f);
        if (t == 0f || t == 1f)
        {
            return t;
        }

        // Find the curve parameter whose x is t: Newton steps from t, then bisection when the slope is too flat to trust.
        double x1 = X1;
        double x2 = X2;
        double target = t;
        var s = target;
        for (var i = 0; i < 8; i++)
        {
            var error = Bezier(s, x1, x2) - target;
            if (Math.Abs(error) < 1e-7)
            {
                return (float)Bezier(s, Y1, Y2);
            }

            var slope = Slope(s, x1, x2);
            if (Math.Abs(slope) < 1e-6)
            {
                break;
            }

            s -= error / slope;
            if (s < 0 || s > 1)
            {
                break;
            }
        }

        double low = 0;
        double high = 1;
        s = target;
        for (var i = 0; i < 60; i++)
        {
            var x = Bezier(s, x1, x2);
            if (Math.Abs(x - target) < 1e-9)
            {
                break;
            }

            if (x < target)
            {
                low = s;
            }
            else
            {
                high = s;
            }

            s = (low + high) / 2;
        }

        return (float)Bezier(s, Y1, Y2);
    }

    /// <inheritdoc />
    public bool Equals(CubicBezierEasing other) => X1 == other.X1 && Y1 == other.Y1 && X2 == other.X2 && Y2 == other.Y2;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is CubicBezierEasing other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(X1, Y1, X2, Y2);

    /// <summary>Equality.</summary>
    public static bool operator ==(CubicBezierEasing left, CubicBezierEasing right) => left.Equals(right);

    /// <summary>Inequality.</summary>
    public static bool operator !=(CubicBezierEasing left, CubicBezierEasing right) => !left.Equals(right);

    private static double Bezier(double s, double p1, double p2)
    {
        var u = 1 - s;
        return 3 * u * u * s * p1 + 3 * u * s * s * p2 + s * s * s;
    }

    private static double Slope(double s, double p1, double p2)
    {
        var u = 1 - s;
        return 3 * u * u * p1 + 6 * u * s * (p2 - p1) + 3 * s * s * (1 - p2);
    }
}
