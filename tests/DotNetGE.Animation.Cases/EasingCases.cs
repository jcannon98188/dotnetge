using System;
using DotNetGE.Sampling;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Animation.Cases;

/// <summary>Easing curves (ADR 0028): values worked out by hand, the relations between the In, Out and InOut forms, and the cubic Bezier against a bisection reference.</summary>
public static class EasingCases
{
    private static readonly double Value = Tolerances.Of("easing-value");
    private static readonly double Solve = Tolerances.Of("bezier-solve");

    [Case]
    public static void Easing_curves_give_the_values_worked_out_by_hand()
    {
        var table = new (EasingKind Kind, float T, double Expected)[]
        {
            (EasingKind.Linear, 0.3f, 0.3),
            (EasingKind.QuadIn, 0.5f, 0.25),
            (EasingKind.QuadOut, 0.25f, 0.4375),
            (EasingKind.QuadInOut, 0.25f, 0.125),
            (EasingKind.CubicIn, 0.5f, 0.125),
            (EasingKind.CubicOut, 0.5f, 0.875),
            (EasingKind.CubicInOut, 0.25f, 0.0625),
            (EasingKind.CubicInOut, 0.75f, 0.9375),
            (EasingKind.QuartIn, 0.5f, 0.0625),
            (EasingKind.QuintOut, 0.5f, 0.96875),
            (EasingKind.SineIn, 0.5f, 1 - Math.Cos(Math.PI / 4)),
            (EasingKind.SineOut, 0.5f, Math.Sin(Math.PI / 4)),
            (EasingKind.SineInOut, 0.5f, 0.5),
            (EasingKind.ExpoIn, 0.5f, 0.03125),
            (EasingKind.ExpoOut, 0.5f, 0.96875),
            (EasingKind.CircIn, 0.5f, 1 - Math.Sqrt(0.75)),
            (EasingKind.CircOut, 0.5f, Math.Sqrt(0.75)),
            (EasingKind.BackIn, 0.5f, 2.70158 * 0.125 - 1.70158 * 0.25),
            (EasingKind.ElasticOut, 0.5f, 1.015625),
            (EasingKind.BounceOut, 0.25f, 0.47265625),
            (EasingKind.BounceOut, 0.5f, 0.765625),
            (EasingKind.BounceIn, 0.5f, 0.234375),
        };
        foreach (var (kind, t, expected) in table)
        {
            Assert.Near(expected, Easing.Evaluate(kind, t), Value, $"{kind}({t})");
        }
    }

    [Case]
    public static void Every_easing_curve_starts_at_0_and_ends_at_1_and_clamps_its_input()
    {
        foreach (var kind in Enum.GetValues<EasingKind>())
        {
            Assert.Equal(0f, Easing.Evaluate(kind, 0f), kind + " at 0");
            Assert.Equal(1f, Easing.Evaluate(kind, 1f), kind + " at 1");
            Assert.Equal(0f, Easing.Evaluate(kind, -3f), kind + " below 0");
            Assert.Equal(1f, Easing.Evaluate(kind, 7f), kind + " above 1");
            Assert.Equal(0f, Easing.Evaluate(kind, float.NaN), kind + " at NaN");
        }
    }

    [Case]
    public static void The_Out_form_of_a_curve_mirrors_its_In_form_and_the_InOut_form_is_symmetric()
    {
        var random = new SeededRandom(CaseSeed.Use());
        var pairs = 0;
        foreach (var kind in Enum.GetValues<EasingKind>())
        {
            var name = kind.ToString();
            if (name.EndsWith("InOut", StringComparison.Ordinal))
            {
                for (var i = 0; i < 100; i++)
                {
                    var t = (float)random.NextDouble();
                    Assert.Near(1.0, Easing.Evaluate(kind, t) + Easing.Evaluate(kind, 1 - t), Value, $"{name} symmetry at {t}");
                }
            }
            else if (name.EndsWith("In", StringComparison.Ordinal))
            {
                var outKind = Enum.Parse<EasingKind>(name[..^2] + "Out");
                pairs++;
                for (var i = 0; i < 100; i++)
                {
                    var t = (float)random.NextDouble();
                    Assert.Near(1.0 - Easing.Evaluate(kind, 1 - t), Easing.Evaluate(outKind, t), Value, $"{name} mirrored at {t}");
                }
            }
        }

        Assert.Equal(10, pairs);
    }

    [Case]
    public static void An_easing_kind_that_is_not_defined_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Easing.Evaluate((EasingKind)200, 0.5f));
    }

    [Case]
    public static void A_cubic_Bezier_easing_matches_the_bisection_reference_for_random_control_points_and_times()
    {
        var random = new SeededRandom(CaseSeed.Use());
        for (var trial = 0; trial < 200; trial++)
        {
            var x1 = Draw.BetweenF(ref random, 0, 1);
            var x2 = Draw.BetweenF(ref random, 0, 1);
            var y1 = Draw.BetweenF(ref random, -1, 2);
            var y2 = Draw.BetweenF(ref random, -1, 2);
            var easing = new CubicBezierEasing(x1, y1, x2, y2);
            for (var i = 0; i < 20; i++)
            {
                var t = (float)random.NextDouble();
                Assert.Near(Reference.Bezier(x1, y1, x2, y2, t), easing.Evaluate(t), Solve, $"cubic-bezier({x1}, {y1}, {x2}, {y2}) at {t}");
            }
        }
    }

    [Case]
    public static void The_CSS_presets_are_Bezier_curves_that_match_the_reference_and_a_straight_line_is_linear()
    {
        var presets = new[]
        {
            (CubicBezierEasing.Ease, 0.25, 0.1, 0.25, 1.0),
            (CubicBezierEasing.EaseIn, 0.42, 0.0, 1.0, 1.0),
            (CubicBezierEasing.EaseOut, 0.0, 0.0, 0.58, 1.0),
            (CubicBezierEasing.EaseInOut, 0.42, 0.0, 0.58, 1.0),
        };
        foreach (var (easing, x1, y1, x2, y2) in presets)
        {
            for (var i = 0; i <= 20; i++)
            {
                var t = i / 20f;
                Assert.Near(Reference.Bezier(x1, y1, x2, y2, t), easing.Evaluate(t), Solve, $"preset ({x1}, {y1}, {x2}, {y2}) at {t}");
            }
        }

        var straight = new CubicBezierEasing(1f / 3, 1f / 3, 2f / 3, 2f / 3);
        for (var i = 0; i <= 20; i++)
        {
            Assert.Near(i / 20.0, straight.Evaluate(i / 20f), Solve);
        }
    }

    [Case]
    public static void A_cubic_Bezier_easing_starts_at_0_ends_at_1_and_refuses_control_points_off_the_unit_range()
    {
        var easing = new CubicBezierEasing(0.1f, -0.5f, 0.9f, 1.5f);
        Assert.Equal(0f, easing.Evaluate(0f));
        Assert.Equal(1f, easing.Evaluate(1f));
        Assert.Equal(0f, easing.Evaluate(-1f));
        Assert.Equal(1f, easing.Evaluate(2f));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CubicBezierEasing(-0.1f, 0f, 0.5f, 1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CubicBezierEasing(0.1f, 0f, 1.1f, 1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CubicBezierEasing(0.1f, float.NaN, 0.5f, 1f));
    }
}
