using System;
using System.Collections.Generic;
using System.Linq;

namespace DotNetGE.Shaders.Compiler;

/// <summary>
/// The floating-point vector builtins evaluated in a constant context. WGSL section 7 makes every intermediate result of a constant evaluation
/// finite and representable in the type (a sum of squares that overflows rejects <c>length</c> even when the square root would fit), so each
/// operation here is rounded and checked on its own.
/// </summary>
internal sealed partial class ConstEvaluator
{
    private sealed class Arithmetic
    {
        private readonly ConstEvaluator _owner;
        private readonly ScalarType _type;
        private readonly SourceSpan _span;

        public Arithmetic(ConstEvaluator owner, ScalarType type, SourceSpan span)
        {
            _owner = owner;
            _type = type;
            _span = span;
        }

        public bool Failed { get; private set; }

        public double Value(double value)
        {
            if (Failed)
            {
                return 0.0;
            }

            var rounded = Round(_type.Kind, value);
            if (double.IsNaN(rounded) || double.IsInfinity(rounded))
            {
                Failed = true;
                _owner.Fail(Diagnostics.ConstantOverflow, _span, $"An intermediate result of the constant expression cannot be represented as '{_type}'.");
                return 0.0;
            }

            return rounded;
        }

        public double Add(double a, double b) => Value(a + b);

        public double Sub(double a, double b) => Value(a - b);

        public double Mul(double a, double b) => Value(a * b);

        public double Div(double a, double b) => Value(a / b);

        public double Sqrt(double a) => Value(Math.Sqrt(a));

        public double Dot(IReadOnlyList<double> a, IReadOnlyList<double> b)
        {
            var sum = 0.0;
            for (var i = 0; i < a.Count; i++)
            {
                sum = Add(sum, Mul(a[i], b[i]));
            }

            return sum;
        }
    }

    private static double[] FloatsOf(ConstValue value) => value.Elements is null ? [value.Float] : value.Elements.Select(e => e.Float).ToArray();

    private ConstValue? FloatVector(ScalarType element, IReadOnlyList<double> parts, IrType resultType)
    {
        return ConstValue.Composite(resultType, parts.Select(p => ConstValue.FromFloat(element, p)).ToList());
    }

    /// <summary>Evaluates the vector builtins over floats, or returns <see langword="false"/> when <paramref name="name"/> is not one of them.</summary>
    private bool TryFloatVectorBuiltin(string name, IReadOnlyList<ConstValue> args, IrType resultType, SourceSpan span, out ConstValue? result)
    {
        result = null;
        var element = Types.ElementOf(args[0].Type!) as ScalarType;
        if (element is null || !element.IsFloat)
        {
            return false;
        }

        var math = new Arithmetic(this, element, span);
        switch (name)
        {
            case "dot":
                {
                    var sum = math.Dot(FloatsOf(args[0]), FloatsOf(args[1]));
                    result = math.Failed ? null : ConstValue.FromFloat(element, sum);
                    return true;
                }

            case "length":
                {
                    var v = FloatsOf(args[0]);
                    var value = math.Sqrt(math.Dot(v, v));
                    result = math.Failed ? null : ConstValue.FromFloat(element, value);
                    return true;
                }

            case "distance":
                {
                    var x = FloatsOf(args[0]);
                    var y = FloatsOf(args[1]);
                    var difference = x.Zip(y, math.Sub).ToArray();
                    var value = math.Sqrt(math.Dot(difference, difference));
                    result = math.Failed ? null : ConstValue.FromFloat(element, value);
                    return true;
                }

            case "normalize":
                {
                    var v = FloatsOf(args[0]);
                    var length = math.Sqrt(math.Dot(v, v));
                    if (!math.Failed && length == 0.0)
                    {
                        Fail(Diagnostics.DivisionByZero, span, "'normalize' of the zero vector is undefined.");
                        return true;
                    }

                    var parts = v.Select(c => math.Div(c, length)).ToArray();
                    result = math.Failed ? null : FloatVector(element, parts, resultType);
                    return true;
                }

            case "cross":
                {
                    var a = FloatsOf(args[0]);
                    var b = FloatsOf(args[1]);
                    var parts = new[]
                    {
                        math.Sub(math.Mul(a[1], b[2]), math.Mul(a[2], b[1])),
                        math.Sub(math.Mul(a[2], b[0]), math.Mul(a[0], b[2])),
                        math.Sub(math.Mul(a[0], b[1]), math.Mul(a[1], b[0])),
                    };
                    result = math.Failed ? null : FloatVector(element, parts, resultType);
                    return true;
                }

            case "reflect":
                {
                    var e1 = FloatsOf(args[0]);
                    var e2 = FloatsOf(args[1]);
                    var scale = math.Mul(2.0, math.Dot(e2, e1));
                    var parts = e1.Select((c, i) => math.Sub(c, math.Mul(scale, e2[i]))).ToArray();
                    result = math.Failed ? null : FloatVector(element, parts, resultType);
                    return true;
                }

            case "refract":
                {
                    var e1 = FloatsOf(args[0]);
                    var e2 = FloatsOf(args[1]);
                    var eta = args[2].Float;
                    var dot = math.Dot(e2, e1);
                    var k = math.Sub(1.0, math.Mul(math.Mul(eta, eta), math.Sub(1.0, math.Mul(dot, dot))));
                    double[] parts;
                    if (k < 0.0)
                    {
                        parts = new double[e1.Length];
                    }
                    else
                    {
                        var factor = math.Add(math.Mul(eta, dot), math.Sqrt(k));
                        parts = e1.Select((c, i) => math.Sub(math.Mul(eta, c), math.Mul(factor, e2[i]))).ToArray();
                    }

                    result = math.Failed ? null : FloatVector(element, parts, resultType);
                    return true;
                }

            case "faceForward":
                {
                    var e1 = FloatsOf(args[0]);
                    var dot = math.Dot(FloatsOf(args[1]), FloatsOf(args[2]));
                    var parts = e1.Select(c => dot < 0.0 ? c : -c).ToArray();
                    result = math.Failed ? null : FloatVector(element, parts, resultType);
                    return true;
                }

            default:
                return false;
        }
    }
}
