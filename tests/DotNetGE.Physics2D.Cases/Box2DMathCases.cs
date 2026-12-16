using System;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Physics2D.Cases;

/// <summary>The Box2D v3.1.1 math layer (deterministic Atan2 and cos/sin, rotations, transforms) replayed against recorded Box2D outputs (ADR 0020).</summary>
public static class Box2DMathCases
{
    [Case(Name = "box2d-math")]
    public static void Math_functions_match_the_recorded_Box2D_outputs()
    {
        var tol = Recordings.Tolerance("box2d-exact");
        var rows = Recordings.Load("math.txt");
        var seen = 0;
        foreach (var row in rows)
        {
            switch (row.Tag)
            {
                case "atan2":
                {
                    var y = row.F();
                    var x = row.F();
                    row.Marker(">");
                    Cmp.F(row, "atan2", row.F(), MathFunctions.Atan2(y, x), tol);
                    break;
                }

                case "cossin":
                {
                    var radians = row.F();
                    row.Marker(">");
                    var expectedC = row.F();
                    var expectedS = row.F();
                    var cs = MathFunctions.ComputeCosSin(radians);
                    Cmp.F(row, "cosine", expectedC, cs.Cosine, tol);
                    Cmp.F(row, "sine", expectedS, cs.Sine, tol);
                    break;
                }

                case "makerot":
                {
                    var radians = row.F();
                    row.Marker(">");
                    Cmp.R(row, "rot", row.R(), MathFunctions.MakeRot(radians), tol);
                    break;
                }

                case "unwind":
                {
                    var radians = row.F();
                    row.Marker(">");
                    Cmp.F(row, "unwound", row.F(), MathFunctions.UnwindAngle(radians), tol);
                    break;
                }

                case "relangle":
                {
                    var b = row.R();
                    var a = row.R();
                    row.Marker(">");
                    Cmp.F(row, "angle", row.F(), MathFunctions.RelativeAngle(b, a), tol);
                    break;
                }

                case "integrate":
                {
                    var q = row.R();
                    var delta = row.F();
                    row.Marker(">");
                    Cmp.R(row, "rot", row.R(), MathFunctions.IntegrateRotation(q, delta), tol);
                    break;
                }

                case "nlerp":
                {
                    var q1 = row.R();
                    var q2 = row.R();
                    var t = row.F();
                    row.Marker(">");
                    Cmp.R(row, "rot", row.R(), MathFunctions.NLerp(q1, q2, t), tol);
                    break;
                }

                case "angvel":
                {
                    var q1 = row.R();
                    var q2 = row.R();
                    var invH = row.F();
                    row.Marker(">");
                    Cmp.F(row, "angular velocity", row.F(), MathFunctions.ComputeAngularVelocity(q1, q2, invH), tol);
                    break;
                }

                case "mulrot":
                {
                    var a = row.R();
                    var b = row.R();
                    row.Marker(">");
                    Cmp.R(row, "rot", row.R(), MathFunctions.MulRot(a, b), tol);
                    break;
                }

                case "invmulrot":
                {
                    var a = row.R();
                    var b = row.R();
                    row.Marker(">");
                    Cmp.R(row, "rot", row.R(), MathFunctions.InvMulRot(a, b), tol);
                    break;
                }

                case "normalizerot":
                {
                    var q = row.R();
                    row.Marker(">");
                    Cmp.R(row, "rot", row.R(), MathFunctions.NormalizeRot(q), tol);
                    break;
                }

                case "rotbetween":
                {
                    var v1 = row.V();
                    var v2 = row.V();
                    row.Marker(">");
                    Cmp.R(row, "rot", row.R(), MathFunctions.ComputeRotationBetweenUnitVectors(v1, v2), tol);
                    break;
                }

                case "normalize":
                {
                    var v = row.V();
                    row.Marker(">");
                    Cmp.V(row, "vector", row.V(), MathFunctions.Normalize(v), tol);
                    break;
                }

                case "lengthnormalize":
                {
                    var v = row.V();
                    row.Marker(">");
                    var expectedLength = row.F();
                    var expectedNormal = row.V();
                    var n = MathFunctions.GetLengthAndNormalize(out var length, v);
                    Cmp.F(row, "length", expectedLength, length, tol);
                    Cmp.V(row, "normal", expectedNormal, n, tol);
                    break;
                }

                case "mulxf":
                {
                    var a = row.X();
                    var b = row.X();
                    row.Marker(">");
                    Cmp.X(row, "xf", row.X(), MathFunctions.MulTransforms(a, b), tol);
                    break;
                }

                case "invmulxf":
                {
                    var a = row.X();
                    var b = row.X();
                    row.Marker(">");
                    Cmp.X(row, "xf", row.X(), MathFunctions.InvMulTransforms(a, b), tol);
                    break;
                }

                case "xfpoint":
                {
                    var xf = row.X();
                    var v = row.V();
                    row.Marker(">");
                    Cmp.V(row, "point", row.V(), MathFunctions.TransformPoint(xf, v), tol);
                    break;
                }

                case "invxfpoint":
                {
                    var xf = row.X();
                    var v = row.V();
                    row.Marker(">");
                    Cmp.V(row, "point", row.V(), MathFunctions.InvTransformPoint(xf, v), tol);
                    break;
                }

                case "lerp":
                {
                    var a = row.V();
                    var b = row.V();
                    var t = row.F();
                    row.Marker(">");
                    Cmp.V(row, "vector", row.V(), MathFunctions.Lerp(a, b, t), tol);
                    break;
                }

                default:
                    Assert.Fail("Unknown math record " + row.Where);
                    break;
            }

            seen++;
        }

        Assert.True(seen > 3000, "the recording should hold thousands of records, found " + seen);
    }
}
