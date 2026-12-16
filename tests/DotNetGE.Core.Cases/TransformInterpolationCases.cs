using System.Numerics;
using DotNetGE.Testing.Cases;
using DotNetGE.Transforms;

namespace DotNetGE.Core.Cases;

/// <summary>
/// Interpolation between Fixed Updates (ADR 0011): the blended world Transform a Renderer draws, against the double-precision reference model on random inputs.
/// </summary>
public static class TransformInterpolationCases
{
    private const int Trials = 2000;

    [Case]
    public static void Interpolation_matches_the_reference_for_random_inputs()
    {
        var seed = CaseSeed.Use();
        var rng = new SeededRandom(seed);
        var tolerance = CoreTolerances.Get("transform-interpolation-matrix");
        var worst = 0.0;
        for (var trial = 0; trial < Trials; trial++)
        {
            var previous = TransformReference.Random(ref rng);
            var current = TransformReference.Random(ref rng);
            var alpha = rng.NextDouble();

            var expected = TransformReference.Compose(TransformReference.Interpolate(previous, current, alpha));
            var actual = TransformMath.Interpolate(
                new PreviousWorldTransform { Position = previous.PositionF, Rotation = previous.RotationF, Scale = previous.ScaleF },
                new WorldTransform { Matrix = Matrix4x4.CreateScale(current.ScaleF) * Matrix4x4.CreateFromQuaternion(current.RotationF) * Matrix4x4.CreateTranslation(current.PositionF) },
                (float)alpha);

            var difference = TransformReference.MaxDifference(expected, actual);
            worst = System.Math.Max(worst, difference);
            Assert.Near(0.0, difference, tolerance, $"trial {trial}, alpha {alpha}, seed {seed}.");
        }

        Assert.True(worst >= 0.0);
    }

    [Case]
    public static void Interpolation_at_zero_and_one_returns_the_previous_and_the_current_Transform()
    {
        var rng = new SeededRandom(CaseSeed.Use());
        var tolerance = CoreTolerances.Get("transform-interpolation-matrix");
        for (var trial = 0; trial < 200; trial++)
        {
            var previous = TransformReference.Random(ref rng);
            var current = TransformReference.Random(ref rng);
            var before = new PreviousWorldTransform { Position = previous.PositionF, Rotation = previous.RotationF, Scale = previous.ScaleF };
            var after = new WorldTransform { Matrix = Matrix4x4.CreateScale(current.ScaleF) * Matrix4x4.CreateFromQuaternion(current.RotationF) * Matrix4x4.CreateTranslation(current.PositionF) };

            Assert.Near(0.0, TransformReference.MaxDifference(TransformReference.Compose(previous), TransformMath.Interpolate(before, after, 0f)), tolerance);
            Assert.Near(0.0, TransformReference.MaxDifference(TransformReference.Compose(current), TransformMath.Interpolate(before, after, 1f)), tolerance);
        }
    }

    [Case]
    public static void Rotation_takes_the_short_way_round()
    {
        // 350 degrees and 10 degrees about Y are 20 degrees apart, not 340: the midpoint is 0 degrees.
        var previous = new PreviousWorldTransform { Position = Vector3.Zero, Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, float.DegreesToRadians(350)), Scale = Vector3.One };
        var current = new WorldTransform { Matrix = Matrix4x4.CreateFromAxisAngle(Vector3.UnitY, float.DegreesToRadians(10)) };

        var midpoint = TransformMath.Interpolate(previous, current, 0.5f);

        Assert.Near(0.0, TransformReference.MaxDifference(TransformReference.Compose(new RefTrs([0, 0, 0], [0, 0, 0, 1], [1, 1, 1])), midpoint), CoreTolerances.Get("transform-interpolation-matrix"));
    }
}
