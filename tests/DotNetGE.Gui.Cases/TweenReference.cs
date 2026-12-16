using System;
using System.Numerics;
using DotNetGE.Sampling;

namespace DotNetGE.Gui.Cases;

/// <summary>
/// The naive test-only reference model for GUI tweens (ADR 0020): the easing curves written out from their published definitions (easings.net) in double precision, the cubic Bezier solved by bisection
/// to machine precision, and the tween as the plain formula <c>from + (to - from) * ease(clamp((time - delay) / duration))</c>. It shares no code with the engine.
/// </summary>
internal static class TweenReference
{
    private const double C1 = 1.70158;
    private const double C2 = C1 * 1.525;
    private const double C3 = C1 + 1;
    private const double C4 = 2 * Math.PI / 3;
    private const double C5 = 2 * Math.PI / 4.5;

    /// <summary>The eased progress of a named curve at <paramref name="t"/> (0 to 1).</summary>
    public static double Ease(EasingKind kind, double t)
    {
        if (t <= 0)
        {
            return 0;
        }

        if (t >= 1)
        {
            return 1;
        }

        switch (kind)
        {
            case EasingKind.Linear: return t;
            case EasingKind.QuadIn: return Math.Pow(t, 2);
            case EasingKind.QuadOut: return 1 - Math.Pow(1 - t, 2);
            case EasingKind.QuadInOut: return t < 0.5 ? 2 * t * t : 1 - Math.Pow(-2 * t + 2, 2) / 2;
            case EasingKind.CubicIn: return Math.Pow(t, 3);
            case EasingKind.CubicOut: return 1 - Math.Pow(1 - t, 3);
            case EasingKind.CubicInOut: return t < 0.5 ? 4 * Math.Pow(t, 3) : 1 - Math.Pow(-2 * t + 2, 3) / 2;
            case EasingKind.QuartIn: return Math.Pow(t, 4);
            case EasingKind.QuartOut: return 1 - Math.Pow(1 - t, 4);
            case EasingKind.QuartInOut: return t < 0.5 ? 8 * Math.Pow(t, 4) : 1 - Math.Pow(-2 * t + 2, 4) / 2;
            case EasingKind.QuintIn: return Math.Pow(t, 5);
            case EasingKind.QuintOut: return 1 - Math.Pow(1 - t, 5);
            case EasingKind.QuintInOut: return t < 0.5 ? 16 * Math.Pow(t, 5) : 1 - Math.Pow(-2 * t + 2, 5) / 2;
            case EasingKind.SineIn: return 1 - Math.Cos(t * Math.PI / 2);
            case EasingKind.SineOut: return Math.Sin(t * Math.PI / 2);
            case EasingKind.SineInOut: return -(Math.Cos(Math.PI * t) - 1) / 2;
            case EasingKind.ExpoIn: return Math.Pow(2, 10 * t - 10);
            case EasingKind.ExpoOut: return 1 - Math.Pow(2, -10 * t);
            case EasingKind.ExpoInOut: return t < 0.5 ? Math.Pow(2, 20 * t - 10) / 2 : (2 - Math.Pow(2, -20 * t + 10)) / 2;
            case EasingKind.CircIn: return 1 - Math.Sqrt(1 - Math.Pow(t, 2));
            case EasingKind.CircOut: return Math.Sqrt(1 - Math.Pow(t - 1, 2));
            case EasingKind.CircInOut:
                return t < 0.5 ? (1 - Math.Sqrt(1 - Math.Pow(2 * t, 2))) / 2 : (Math.Sqrt(1 - Math.Pow(-2 * t + 2, 2)) + 1) / 2;
            case EasingKind.BackIn: return C3 * t * t * t - C1 * t * t;
            case EasingKind.BackOut: return 1 + C3 * Math.Pow(t - 1, 3) + C1 * Math.Pow(t - 1, 2);
            case EasingKind.BackInOut:
                return t < 0.5
                    ? Math.Pow(2 * t, 2) * ((C2 + 1) * 2 * t - C2) / 2
                    : (Math.Pow(2 * t - 2, 2) * ((C2 + 1) * (t * 2 - 2) + C2) + 2) / 2;
            case EasingKind.ElasticIn: return -Math.Pow(2, 10 * t - 10) * Math.Sin((t * 10 - 10.75) * C4);
            case EasingKind.ElasticOut: return Math.Pow(2, -10 * t) * Math.Sin((t * 10 - 0.75) * C4) + 1;
            case EasingKind.ElasticInOut:
                return t < 0.5
                    ? -(Math.Pow(2, 20 * t - 10) * Math.Sin((20 * t - 11.125) * C5)) / 2
                    : Math.Pow(2, -20 * t + 10) * Math.Sin((20 * t - 11.125) * C5) / 2 + 1;
            case EasingKind.BounceIn: return 1 - BounceOut(1 - t);
            case EasingKind.BounceOut: return BounceOut(t);
            case EasingKind.BounceInOut: return t < 0.5 ? (1 - BounceOut(1 - 2 * t)) / 2 : (1 + BounceOut(2 * t - 1)) / 2;
            default: throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    /// <summary>The CSS <c>cubic-bezier(x1, y1, x2, y2)</c> value at progress <paramref name="t"/>, by bisecting for the curve parameter whose x is <paramref name="t"/>.</summary>
    public static double Bezier(double x1, double y1, double x2, double y2, double t)
    {
        if (t <= 0)
        {
            return 0;
        }

        if (t >= 1)
        {
            return 1;
        }

        double Cubic(double s, double a, double b) => 3 * (1 - s) * (1 - s) * s * a + 3 * (1 - s) * s * s * b + s * s * s;
        double low = 0;
        double high = 1;
        for (var i = 0; i < 200; i++)
        {
            var mid = (low + high) / 2;
            if (Cubic(mid, x1, x2) < t)
            {
                low = mid;
            }
            else
            {
                high = mid;
            }
        }

        return Cubic((low + high) / 2, y1, y2);
    }

    /// <summary>The progress of a tween after <paramref name="time"/> seconds since it started: 0 during its delay, 1 once it is over.</summary>
    public static double Progress(double time, double delay, double duration)
    {
        if (duration <= 0)
        {
            return time >= delay ? 1 : 0;
        }

        return Math.Clamp((time - delay) / duration, 0, 1);
    }

    /// <summary>The tween's value after <paramref name="time"/> seconds, unclamped to any property range.</summary>
    public static (double X, double Y) Value(Vector2 from, Vector2 to, double eased) =>
        (from.X + ((double)to.X - from.X) * eased, from.Y + ((double)to.Y - from.Y) * eased);

    private static double BounceOut(double t)
    {
        const double N1 = 7.5625;
        const double D1 = 2.75;
        if (t < 1 / D1)
        {
            return N1 * t * t;
        }

        if (t < 2 / D1)
        {
            t -= 1.5 / D1;
            return N1 * t * t + 0.75;
        }

        if (t < 2.5 / D1)
        {
            t -= 2.25 / D1;
            return N1 * t * t + 0.9375;
        }

        t -= 2.625 / D1;
        return N1 * t * t + 0.984375;
    }
}
