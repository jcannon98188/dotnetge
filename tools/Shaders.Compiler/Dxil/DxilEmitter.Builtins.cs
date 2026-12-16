using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Shaders.Compiler.Dxil;

namespace DotNetGE.Shaders.Compiler;

internal sealed partial class DxilEmitter
{
    /// <summary>Builtins that are one <c>dx.op.unary.f32</c> operation on floats.</summary>
    private static readonly Dictionary<string, int> s_unaryFloat = new(StringComparer.Ordinal)
    {
        ["sin"] = 13,
        ["cos"] = 12,
        ["tan"] = 14,
        ["asin"] = 16,
        ["acos"] = 15,
        ["atan"] = 17,
        ["sinh"] = 19,
        ["cosh"] = 18,
        ["tanh"] = 20,
        ["exp2"] = 21,
        ["log2"] = 23,
        ["sqrt"] = 24,
        ["inverseSqrt"] = 25,
        ["floor"] = 27,
        ["ceil"] = 28,
        ["trunc"] = 29,
        ["round"] = 26,
        ["fract"] = 22,
        ["saturate"] = 7,
        ["dpdx"] = 83,
        ["dpdxCoarse"] = 83,
        ["dpdy"] = 84,
        ["dpdyCoarse"] = 84,
        ["dpdxFine"] = 85,
        ["dpdyFine"] = 86,
    };

    private LlvmValue FUnary(int opcode, LlvmValue x) => DxOp("unary", "f32", _f32, Pure, opcode, x);

    private LlvmValue FMad(LlvmValue a, LlvmValue b, LlvmValue c) => DxOp("tertiary", "f32", _f32, Pure, 46, a, b, c);

    private LlvmValue FMin(LlvmValue a, LlvmValue b) => DxOp("binary", "f32", _f32, Pure, 36, a, b);

    private LlvmValue FMax(LlvmValue a, LlvmValue b) => DxOp("binary", "f32", _f32, Pure, 35, a, b);

    private LlvmValue IUnary(string operationClass, int opcode, LlvmValue x) => DxOp(operationClass, "i32", _i32, Pure, opcode, x);

    private LlvmValue[] Map(LlvmValue[] values, Func<LlvmValue, LlvmValue> operation) => [.. values.Select(operation)];

    private LlvmValue[] Builtin(IrBuiltinCall call)
    {
        var name = call.Name;
        if (name.StartsWith("texture", StringComparison.Ordinal))
        {
            return TextureCall(call);
        }

        var args = call.Arguments;
        var resultKind = call.Type is ScalarType or VectorType ? KindOf(call.Type) : ScalarKind.F32;
        var isFloat = resultKind == ScalarKind.F32;
        var unsigned = resultKind == ScalarKind.U32;

        if (s_unaryFloat.TryGetValue(name, out var opcode))
        {
            return Map(Eval(args[0]), x => FUnary(opcode, x));
        }

        switch (name)
        {
            case "fwidth" or "fwidthCoarse" or "fwidthFine":
                {
                    var x = Eval(args[0]);
                    var (horizontal, vertical) = name == "fwidthFine" ? (85, 86) : (83, 84);
                    return [.. x.Select(v => Bin("fadd", FUnary(6, FUnary(horizontal, v)), FUnary(6, FUnary(vertical, v))))];
                }

            case "abs":
                {
                    var x = Eval(args[0]);
                    if (isFloat)
                    {
                        return Map(x, v => FUnary(6, v));
                    }

                    return unsigned ? x : Map(x, v => Sel(ICmp("slt", v, CI(0)), Bin("sub", CI(0), v), v));
                }

            case "sign":
                {
                    var x = Eval(args[0]);
                    return isFloat
                        ? Map(x, v => Sel(FCmp("ogt", v, CF(0)), CF(1), Sel(FCmp("olt", v, CF(0)), CF(-1), CF(0))))
                        : Map(x, v => Sel(ICmp("sgt", v, CI(0)), CI(1), Sel(ICmp("slt", v, CI(0)), CI(-1), CI(0))));
                }

            case "min" or "max":
                return Zip(Eval(args[0]), Eval(args[1]), (a, b) => MinMax(name == "max", resultKind, a, b));
            case "clamp":
                {
                    var low = Zip(Eval(args[0]), Eval(args[1]), (a, b) => MinMax(true, resultKind, a, b));
                    return Zip(low, Eval(args[2]), (a, b) => MinMax(false, resultKind, a, b));
                }

            case "exp":
                return Map(Eval(args[0]), v => FUnary(21, Bin("fmul", v, CF(1.44269504f))));
            case "log":
                return Map(Eval(args[0]), v => Bin("fmul", FUnary(23, v), CF(0.693147181f)));
            case "pow":
                return Zip(Eval(args[0]), Eval(args[1]), (x, y) => FUnary(21, Bin("fmul", y, FUnary(23, x))));
            case "degrees":
                return Map(Eval(args[0]), v => Bin("fmul", v, CF(57.2957795f)));
            case "radians":
                return Map(Eval(args[0]), v => Bin("fmul", v, CF(0.0174532925f)));
            case "fma":
                {
                    var a = Eval(args[0]);
                    var b = Eval(args[1]);
                    var c = Eval(args[2]);
                    return [.. Enumerable.Range(0, a.Length).Select(i => FMad(a[i], b[i], c[i]))];
                }

            case "mix":
                {
                    var x = Eval(args[0]);
                    var y = Eval(args[1]);
                    var t = Eval(args[2]);
                    return [.. Enumerable.Range(0, x.Length).Select(i =>
                    {
                        var factor = t[t.Length == 1 ? 0 : i];
                        return Bin("fadd", Bin("fmul", x[i], Bin("fsub", CF(1), factor)), Bin("fmul", y[i], factor));
                    })];
                }

            case "step":
                return Zip(Eval(args[0]), Eval(args[1]), (edge, x) => Sel(FCmp("oge", x, edge), CF(1), CF(0)));
            case "smoothstep":
                {
                    var low = Eval(args[0]);
                    var high = Eval(args[1]);
                    var x = Eval(args[2]);
                    var n = x.Length;
                    return [.. Enumerable.Range(0, n).Select(i =>
                    {
                        var l = low[low.Length == 1 ? 0 : i];
                        var h = high[high.Length == 1 ? 0 : i];
                        var t = FUnary(7, Bin("fdiv", Bin("fsub", x[i], l), Bin("fsub", h, l)));
                        return Bin("fmul", Bin("fmul", t, t), Bin("fsub", CF(3), Bin("fmul", CF(2), t)));
                    })];
                }

            case "dot":
                return [Dot(Eval(args[0]), Eval(args[1]), isFloat)];
            case "length":
                {
                    var v = Eval(args[0]);
                    return [v.Length == 1 ? FUnary(6, v[0]) : FUnary(24, Dot(v, v, true))];
                }

            case "distance":
                {
                    var a = Eval(args[0]);
                    var b = Eval(args[1]);
                    var difference = Zip(a, b, (x, y) => Bin("fsub", x, y));
                    return [difference.Length == 1 ? FUnary(6, difference[0]) : FUnary(24, Dot(difference, difference, true))];
                }

            case "normalize":
                {
                    var v = Eval(args[0]);
                    var scale = FUnary(25, Dot(v, v, true));
                    return Map(v, x => Bin("fmul", x, scale));
                }

            case "cross":
                {
                    var a = Eval(args[0]);
                    var b = Eval(args[1]);
                    LlvmValue Term(int i, int j) => Bin("fsub", Bin("fmul", a[i], b[j]), Bin("fmul", a[j], b[i]));
                    return [Term(1, 2), Term(2, 0), Term(0, 1)];
                }

            case "reflect":
                {
                    var e1 = Eval(args[0]);
                    var e2 = Eval(args[1]);
                    var scale = Bin("fmul", CF(2), Dot(e2, e1, true));
                    return [.. Enumerable.Range(0, e1.Length).Select(i => Bin("fsub", e1[i], Bin("fmul", scale, e2[i])))];
                }

            case "refract":
                {
                    var i = Eval(args[0]);
                    var n = Eval(args[1]);
                    var eta = Eval(args[2])[0];
                    var d = Dot(n, i, true);
                    var k = Bin("fsub", CF(1), Bin("fmul", Bin("fmul", eta, eta), Bin("fsub", CF(1), Bin("fmul", d, d))));
                    var root = FUnary(24, k);
                    var outside = Bin("fadd", Bin("fmul", eta, d), root);
                    var negative = FCmp("olt", k, CF(0));
                    return [.. Enumerable.Range(0, i.Length).Select(c => Sel(negative, CF(0), Bin("fsub", Bin("fmul", eta, i[c]), Bin("fmul", outside, n[c]))))];
                }

            case "faceForward":
                {
                    var e1 = Eval(args[0]);
                    var negative = FCmp("olt", Dot(Eval(args[1]), Eval(args[2]), true), CF(0));
                    return Map(e1, x => Sel(negative, x, FNeg(x)));
                }

            case "all" or "any":
                {
                    var v = Eval(args[0]);
                    return [v.Skip(1).Aggregate(v[0], (total, x) => Bin(name == "all" ? "and" : "or", total, x))];
                }

            case "select":
                {
                    var whenFalse = Eval(args[0]);
                    var whenTrue = Eval(args[1]);
                    var condition = Eval(args[2]);
                    return [.. Enumerable.Range(0, whenTrue.Length).Select(i => Sel(condition[condition.Length == 1 ? 0 : i], whenTrue[i], whenFalse[i]))];
                }

            case "countOneBits":
                return Map(Eval(args[0]), x => IUnary("unaryBits", 31, x));
            case "reverseBits":
                return Map(Eval(args[0]), x => IUnary("unary", 30, x));
            case "firstLeadingBit":
                return Map(Eval(args[0]), x =>
                {
                    var from = IUnary("unaryBits", unsigned ? 33 : 34, x);
                    return Sel(ICmp("eq", from, CI(-1)), CI(-1), Bin("sub", CI(31), from));
                });
            case "firstTrailingBit":
                return Map(Eval(args[0]), x => IUnary("unaryBits", 32, x));
            case "countLeadingZeros":
                return Map(Eval(args[0]), x =>
                {
                    var from = IUnary("unaryBits", 33, x);
                    return Sel(ICmp("eq", from, CI(-1)), CI(32), from);
                });
            case "countTrailingZeros":
                return Map(Eval(args[0]), x =>
                {
                    var from = IUnary("unaryBits", 32, x);
                    return Sel(ICmp("eq", from, CI(-1)), CI(32), from);
                });
            case "transpose":
                {
                    var m = (MatrixType)Types.Concretize(args[0].Type);
                    var values = Eval(args[0]);
                    var result = new LlvmValue[values.Length];
                    for (var c = 0; c < m.Columns; c++)
                    {
                        for (var r = 0; r < m.Rows; r++)
                        {
                            result[(r * m.Columns) + c] = values[(c * m.Rows) + r];
                        }
                    }

                    return result;
                }

            case "arrayLength":
                return [ArrayLength(args[0])];
            default:
                throw Fail(Diagnostics.UnsupportedBuiltin, call.Span, $"The builtin '{name}' has no DXIL lowering in V1.");
        }
    }

    private LlvmValue MinMax(bool maximum, ScalarKind kind, LlvmValue a, LlvmValue b) => kind switch
    {
        ScalarKind.F32 => maximum ? FMax(a, b) : FMin(a, b),
        ScalarKind.U32 => DxOp("binary", "i32", _i32, Pure, maximum ? 39 : 40, a, b),
        _ => DxOp("binary", "i32", _i32, Pure, maximum ? 37 : 38, a, b),
    };

    private LlvmValue Dot(LlvmValue[] a, LlvmValue[] b, bool isFloat)
    {
        if (isFloat && a.Length is >= 2 and <= 4)
        {
            var operands = a.Concat(b).ToArray();
            return DxOp("dot" + a.Length, "f32", _f32, Pure, 52 + a.Length, operands);
        }

        LlvmValue? total = null;
        for (var i = 0; i < a.Length; i++)
        {
            var product = Bin(isFloat ? "fmul" : "mul", a[i], b[i]);
            total = total is null ? product : Bin(isFloat ? "fadd" : "add", total, product);
        }

        return total!;
    }

    private LlvmValue ArrayLength(IrExpr pointer)
    {
        var place = PointerPlace(pointer);
        if (place.Resource is not { Class: 0 or 1 } || Types.Concretize(place.Store) is not ArrayType { Count: null } array)
        {
            throw Unsupported(pointer.Span, "arrayLength of this pointer has no DXIL lowering: it needs a runtime-sized array that is a storage buffer or its last member.");
        }

        var dimensions = ResultType("dx.types.Dimensions", _i32, 4, false);
        var size = ExtractValue(DxOp("getDimensions", string.Empty, dimensions, Reads, 72, place.Handle!, UndefI32), 0, _i32);
        var remaining = place.Offset == 0 ? size : Bin("sub", size, CI(place.Offset));
        return Bin("udiv", remaining, CI(Types.ArrayStride(array)));
    }
}
