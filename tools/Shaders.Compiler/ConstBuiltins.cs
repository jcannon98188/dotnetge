using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace DotNetGE.Shaders.Compiler;

internal sealed partial class ConstEvaluator
{
    private static readonly Dictionary<string, Func<double, double>> s_floatFunctions = new(StringComparer.Ordinal)
    {
        ["acos"] = Math.Acos,
        ["acosh"] = Math.Acosh,
        ["asin"] = Math.Asin,
        ["asinh"] = Math.Asinh,
        ["atan"] = Math.Atan,
        ["atanh"] = Math.Atanh,
        ["ceil"] = Math.Ceiling,
        ["cos"] = Math.Cos,
        ["cosh"] = Math.Cosh,
        ["degrees"] = x => x * (180.0 / Math.PI),
        ["exp"] = Math.Exp,
        ["exp2"] = x => Math.Pow(2.0, x),
        ["floor"] = Math.Floor,
        ["fract"] = x => x - Math.Floor(x),
        ["inverseSqrt"] = x => 1.0 / Math.Sqrt(x),
        ["log"] = Math.Log,
        ["log2"] = Math.Log2,
        ["radians"] = x => x * (Math.PI / 180.0),
        ["round"] = x => Math.Round(x, MidpointRounding.ToEven),
        ["saturate"] = x => Math.Clamp(x, 0.0, 1.0),
        ["sign"] = x => Math.Sign(x),
        ["sin"] = Math.Sin,
        ["sinh"] = Math.Sinh,
        ["sqrt"] = Math.Sqrt,
        ["tan"] = Math.Tan,
        ["tanh"] = Math.Tanh,
        ["trunc"] = Math.Truncate,
    };

    private ConstValue? Componentwise(IReadOnlyList<ConstValue> args, IrType resultType, Func<ConstValue[], ConstValue?> scalarFunction)
    {
        if (resultType is not VectorType vector)
        {
            return scalarFunction(args.ToArray());
        }

        var parts = new List<ConstValue>();
        for (var i = 0; i < vector.Size; i++)
        {
            var components = args.Select(a => a.Elements is null ? a : a.Elements[i]).ToArray();
            var part = scalarFunction(components);
            if (part is null)
            {
                return null;
            }

            parts.Add(part);
        }

        return ConstValue.Composite(resultType, parts);
    }

    /// <summary>Evaluates a builtin call whose arguments are all constants, or returns an opaque constant for builtins this compiler does not evaluate.</summary>
    public ConstValue? Builtin(string name, IReadOnlyList<ConstValue> args, IrType resultType, SourceSpan span)
    {
        if (args.Any(a => a.IsOpaque))
        {
            return ConstValue.Opaque(resultType);
        }

        if (s_floatFunctions.TryGetValue(name, out var function) && args[0].Type is { } t0 && Types.ElementOf(t0)!.IsFloat)
        {
            if (name == "sign")
            {
                return Componentwise(args, resultType, a => ConstValue.FromFloat((ScalarType)a[0].Type, Math.Sign(a[0].Float)));
            }

            return Componentwise(args, resultType, a => FiniteFloat((ScalarType)a[0].Type, function(a[0].Float), span));
        }

        switch (name)
        {
            case "abs":
                return Componentwise(args, resultType, a =>
                {
                    var type = (ScalarType)a[0].Type;
                    if (type.IsFloat)
                    {
                        return ConstValue.FromFloat(type, Math.Abs(a[0].Float));
                    }

                    if (type.Kind == ScalarKind.U32 || a[0].Int >= 0)
                    {
                        return a[0];
                    }

                    if (type.Kind == ScalarKind.I32 && a[0].Int == int.MinValue)
                    {
                        return a[0];
                    }

                    return FitInteger(type, BigInteger.Abs(a[0].Int), span, "The absolute value cannot be represented.");
                });
            case "sign":
                return Componentwise(args, resultType, a => ConstValue.FromInt((ScalarType)a[0].Type, Math.Sign(a[0].Int)));
            case "min":
            case "max":
                return Componentwise(args, resultType, a =>
                {
                    var type = (ScalarType)a[0].Type;
                    var pickFirst = type.IsFloat
                        ? (name == "min" ? a[0].Float <= a[1].Float : a[0].Float >= a[1].Float)
                        : (name == "min" ? a[0].Int <= a[1].Int : a[0].Int >= a[1].Int);
                    return pickFirst ? a[0] : a[1];
                });
            case "clamp":
                return Componentwise(args, resultType, a =>
                {
                    var type = (ScalarType)a[0].Type;
                    if (type.IsFloat)
                    {
                        if (a[1].Float > a[2].Float)
                        {
                            return Fail(Diagnostics.ConstantOverflow, span, "The lower bound of 'clamp' is greater than its upper bound.");
                        }

                        return ConstValue.FromFloat(type, Math.Min(Math.Max(a[0].Float, a[1].Float), a[2].Float));
                    }

                    if (a[1].Int > a[2].Int)
                    {
                        return Fail(Diagnostics.ConstantOverflow, span, "The lower bound of 'clamp' is greater than its upper bound.");
                    }

                    return ConstValue.FromInt(type, Math.Min(Math.Max(a[0].Int, a[1].Int), a[2].Int));
                });
            case "atan2":
                return Componentwise(args, resultType, a =>
                {
                    if (a[0].Float == 0.0 && a[1].Float == 0.0)
                    {
                        return Fail(Diagnostics.ConstantOverflow, span, "'atan2(0, 0)' is undefined.");
                    }

                    return FiniteFloat((ScalarType)a[0].Type, Math.Atan2(a[0].Float, a[1].Float), span);
                });
            case "pow":
                return Componentwise(args, resultType, a =>
                {
                    var x = a[0].Float;
                    var y = a[1].Float;
                    if (x < 0.0 || (x == 0.0 && y <= 0.0))
                    {
                        return Fail(Diagnostics.ConstantOverflow, span, "'pow' is undefined for this base and exponent.");
                    }

                    return FiniteFloat((ScalarType)a[0].Type, Math.Pow(x, y), span);
                });
            case "step":
                return Componentwise(args, resultType, a => ConstValue.FromFloat((ScalarType)a[0].Type, a[1].Float < a[0].Float ? 0.0 : 1.0));
            case "fma":
                return Componentwise(args, resultType, a => FiniteFloat((ScalarType)a[0].Type, Math.FusedMultiplyAdd(a[0].Float, a[1].Float, a[2].Float), span));
            case "mix":
                return Componentwise(args, resultType, a => FiniteFloat((ScalarType)a[0].Type, (a[0].Float * (1.0 - a[2].Float)) + (a[1].Float * a[2].Float), span));
            case "smoothstep":
                return Componentwise(args, resultType, a =>
                {
                    if (a[0].Float >= a[1].Float)
                    {
                        return Fail(Diagnostics.ConstantOverflow, span, "'smoothstep' needs its low edge below its high edge.");
                    }

                    var t = Math.Clamp((a[2].Float - a[0].Float) / (a[1].Float - a[0].Float), 0.0, 1.0);
                    return FiniteFloat((ScalarType)a[0].Type, t * t * (3.0 - (2.0 * t)), span);
                });
            case "select":
                {
                    if (args[2].Elements is null)
                    {
                        return args[2].Bool ? args[1] : args[0];
                    }

                    var parts = new List<ConstValue>();
                    for (var i = 0; i < args[2].Elements!.Count; i++)
                    {
                        parts.Add(args[2].Elements![i].Bool ? args[1].Elements![i] : args[0].Elements![i]);
                    }

                    return ConstValue.Composite(resultType, parts);
                }

            case "all":
                return ConstValue.FromBool(args[0].Elements is null ? args[0].Bool : args[0].Elements!.All(e => e.Bool));
            case "any":
                return ConstValue.FromBool(args[0].Elements is null ? args[0].Bool : args[0].Elements!.Any(e => e.Bool));
            case "dot":
                {
                    var type = (ScalarType)resultType;
                    if (type.IsFloat)
                    {
                        double sum = 0;
                        for (var i = 0; i < args[0].Elements!.Count; i++)
                        {
                            sum += args[0].Elements![i].Float * args[1].Elements![i].Float;
                        }

                        return FiniteFloat(type, sum, span);
                    }

                    BigInteger total = 0;
                    for (var i = 0; i < args[0].Elements!.Count; i++)
                    {
                        total += (BigInteger)args[0].Elements![i].Int * args[1].Elements![i].Int;
                    }

                    return FitInteger(type, total, span, "The dot product cannot be represented.");
                }

            case "cross":
                {
                    var a = args[0].Elements!.Select(e => e.Float).ToArray();
                    var b = args[1].Elements!.Select(e => e.Float).ToArray();
                    var element = ((VectorType)resultType).Element;
                    var parts = new List<ConstValue>();
                    foreach (var value in new[] { (a[1] * b[2]) - (a[2] * b[1]), (a[2] * b[0]) - (a[0] * b[2]), (a[0] * b[1]) - (a[1] * b[0]) })
                    {
                        var part = FiniteFloat(element, value, span);
                        if (part is null)
                        {
                            return null;
                        }

                        parts.Add(part);
                    }

                    return ConstValue.Composite(resultType, parts);
                }

            case "length":
                {
                    var values = args[0].Elements is null ? [args[0].Float] : args[0].Elements!.Select(e => e.Float).ToArray();
                    return FiniteFloat((ScalarType)resultType, Math.Sqrt(values.Sum(v => v * v)), span);
                }

            case "distance":
                {
                    var x = args[0].Elements is null ? [args[0].Float] : args[0].Elements!.Select(e => e.Float).ToArray();
                    var y = args[1].Elements is null ? [args[1].Float] : args[1].Elements!.Select(e => e.Float).ToArray();
                    return FiniteFloat((ScalarType)resultType, Math.Sqrt(x.Zip(y, (p, q) => (p - q) * (p - q)).Sum()), span);
                }

            case "normalize":
                {
                    var values = args[0].Elements!.Select(e => e.Float).ToArray();
                    var length = Math.Sqrt(values.Sum(v => v * v));
                    var element = ((VectorType)resultType).Element;
                    var parts = new List<ConstValue>();
                    foreach (var v in values)
                    {
                        var part = FiniteFloat(element, v / length, span);
                        if (part is null)
                        {
                            return null;
                        }

                        parts.Add(part);
                    }

                    return ConstValue.Composite(resultType, parts);
                }

            case "countOneBits":
                return Componentwise(args, resultType, a => ConstValue.FromInt((ScalarType)a[0].Type, BitOperations.PopCount((uint)a[0].Int)));
            case "countLeadingZeros":
                return Componentwise(args, resultType, a => ConstValue.FromInt((ScalarType)a[0].Type, BitOperations.LeadingZeroCount((uint)a[0].Int)));
            case "countTrailingZeros":
                return Componentwise(args, resultType, a => ConstValue.FromInt((ScalarType)a[0].Type, a[0].Int == 0 ? 32 : BitOperations.TrailingZeroCount((uint)a[0].Int)));
            case "reverseBits":
                return Componentwise(args, resultType, a =>
                {
                    var bits = (uint)a[0].Int;
                    uint reversed = 0;
                    for (var i = 0; i < 32; i++)
                    {
                        reversed = (reversed << 1) | ((bits >> i) & 1);
                    }

                    var type = (ScalarType)a[0].Type;
                    return ConstValue.FromInt(type, type.Kind == ScalarKind.U32 ? reversed : (int)reversed);
                });
            case "transpose":
                {
                    var matrix = (MatrixType)args[0].Type;
                    var columns = new List<ConstValue>();
                    var resultMatrix = (MatrixType)resultType;
                    for (var r = 0; r < matrix.Rows; r++)
                    {
                        columns.Add(ConstValue.Composite(resultMatrix.ColumnType, Enumerable.Range(0, matrix.Columns).Select(c => args[0].Elements![c].Elements![r]).ToList()));
                    }

                    return ConstValue.Composite(resultType, columns);
                }

            default:
                return ConstValue.Opaque(resultType);
        }
    }
}
