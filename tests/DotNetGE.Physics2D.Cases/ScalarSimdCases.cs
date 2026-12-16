using System;
using System.Globalization;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Physics2D.Cases;

/// <summary>
/// The scalar and the SIMD solver paths of <see cref="PhysicsWorld2D"/> give bit-identical results (ADR 0019, ADR 0020): the recorded scenes run in lockstep on two worlds,
/// one built with <c>useSimd: false</c> and one with <c>useSimd: true</c>, and after every step the pose and velocity bits of every body, the awake flags, the manifolds
/// and the events must be the same integers. There is no tolerance here and no skip: the Box2D oracle itself is bit-identical across 4-wide, 8-wide and scalar solvers
/// (<c>eng/oracles/box2d/README.md</c>).
/// </summary>
public static class ScalarSimdCases
{
    [Case(Name = "scalar-simd-pile")]
    public static void Pile() => Compare("pile");

    [Case(Name = "scalar-simd-joints")]
    public static void Joints()
    {
        Compare("joint-revolute");
        Compare("joint-prismatic");
        Compare("joint-distance");
        Compare("joint-weld");
        Compare("joint-mouse");
        Compare("joint-motor");
    }

    [Case(Name = "scalar-simd-stack")]
    public static void Stack() => Compare("stack");

    [Case(Name = "scalar-simd-pyramid")]
    public static void Pyramid() => Compare("pyramid");

    private static void Compare(string scene)
    {
        var recording = StepRecording.Load(scene);
        var scalar = new RecordedWorld(recording, useSimd: false);
        var simd = new RecordedWorld(recording, useSimd: true);
        for (var step = 1; step <= recording.Steps; step++)
        {
            scalar.Step();
            simd.Step();
            var where = "scalar vs SIMD, " + scene + " step " + step;
            BitCompare.Bodies(where, StepScenes.Bits(scalar.World, scalar.BodyCount), StepScenes.Bits(simd.World, simd.BodyCount));
            BitCompare.Lists(where + " contacts and events", StepScenes.ContactAndEventBits(scalar.World), StepScenes.ContactAndEventBits(simd.World));
        }
    }
}

/// <summary>Exact comparisons of the integer bit patterns that <see cref="StepScenes"/> extracts from a world, with a message that names the first difference.</summary>
internal static class BitCompare
{
    private static readonly string[] Fields = ["position.X", "position.Y", "cos", "sin", "velocity.X", "velocity.Y", "angular velocity", "awake flag"];

    public static void Bodies(string where, int[] expected, int[] actual)
    {
        if (expected.Length != actual.Length)
        {
            Assert.Fail(where + ": " + expected.Length + " values against " + actual.Length + ".");
        }

        for (var i = 0; i < expected.Length; i++)
        {
            if (expected[i] != actual[i])
            {
                var field = i % 8;
                var detail = field == 7 ? expected[i] + " against " + actual[i] : Describe(expected[i]) + " against " + Describe(actual[i]);
                Assert.Fail(where + ": body " + (i / 8) + " " + Fields[field] + " differs: " + detail + ".");
            }
        }
    }

    public static void Lists(string where, int[] expected, int[] actual)
    {
        var n = Math.Min(expected.Length, actual.Length);
        for (var i = 0; i < n; i++)
        {
            if (expected[i] != actual[i])
            {
                Assert.Fail(where + ": value " + i + " differs: " + Describe(expected[i]) + " against " + Describe(actual[i]) + " (as integers " + expected[i] + " and " + actual[i] + ").");
            }
        }

        if (expected.Length != actual.Length)
        {
            Assert.Fail(where + ": " + expected.Length + " values against " + actual.Length + ".");
        }
    }

    private static string Describe(int bits) => BitConverter.Int32BitsToSingle(bits).ToString("R", CultureInfo.InvariantCulture) + " (0x" + bits.ToString("X8", CultureInfo.InvariantCulture) + ")";
}
