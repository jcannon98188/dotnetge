using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

namespace DotNetGE.Shaders.Compiler;

/// <summary>The value of a constant expression. Scalars hold a bool, a long (every integer type, u32 included) or a double (every float type, already rounded to the type).</summary>
public sealed class ConstValue
{
    internal ConstValue(IrType type, object? scalar, IReadOnlyList<ConstValue>? elements, bool opaque = false)
    {
        Type = type;
        Scalar = scalar;
        Elements = elements;
        IsOpaque = opaque;
    }

    /// <summary>The type of the value.</summary>
    public IrType Type { get; }

    /// <summary>The scalar payload: bool, long or double; <c>null</c> for composites and opaque values.</summary>
    public object? Scalar { get; }

    /// <summary>The components of a vector, the columns of a matrix, the elements of an array or the members of a structure.</summary>
    public IReadOnlyList<ConstValue>? Elements { get; }

    /// <summary>True when the expression is constant but its value is not computed by this compiler (an unimplemented constant builtin).</summary>
    public bool IsOpaque { get; }

    internal long Int => (long)Scalar!;

    internal double Float => (double)Scalar!;

    internal bool Bool => (bool)Scalar!;

    internal static ConstValue FromBool(bool value) => new(ScalarType.Bool, value, null);

    internal static ConstValue FromInt(ScalarType type, long value) => new(type, value, null);

    internal static ConstValue FromFloat(ScalarType type, double value) => new(type, value, null);

    internal static ConstValue Composite(IrType type, IReadOnlyList<ConstValue> elements) => new(type, null, elements);

    internal static ConstValue Opaque(IrType type) => new(type, null, null, true);

    /// <inheritdoc/>
    public override string ToString()
    {
        if (IsOpaque)
        {
            return "<opaque " + Type + ">";
        }

        if (Elements is not null)
        {
            return Type + "(" + string.Join(", ", Elements) + ")";
        }

        return Convert.ToString(Scalar, CultureInfo.InvariantCulture) ?? string.Empty;
    }
}

/// <summary>Constant expression evaluation: conversions, operators and builtins over <see cref="ConstValue"/>, with the overflow rules of WGSL section 7.</summary>
internal sealed partial class ConstEvaluator
{
    private readonly DiagnosticBag _diagnostics;

    public ConstEvaluator(DiagnosticBag diagnostics)
    {
        _diagnostics = diagnostics;
    }

    private static readonly BigInteger s_i32Min = int.MinValue;
    private static readonly BigInteger s_i32Max = int.MaxValue;
    private static readonly BigInteger s_u32Max = uint.MaxValue;
    private static readonly BigInteger s_i64Min = long.MinValue;
    private static readonly BigInteger s_i64Max = long.MaxValue;

    internal ConstValue? Fail(DiagnosticDescriptor descriptor, SourceSpan span, string message)
    {
        _diagnostics.Report(descriptor, span, message);
        return null;
    }

    private static (BigInteger Min, BigInteger Max) Range(ScalarKind kind) => kind switch
    {
        ScalarKind.I32 => (s_i32Min, s_i32Max),
        ScalarKind.U32 => (BigInteger.Zero, s_u32Max),
        _ => (s_i64Min, s_i64Max),
    };

    private static double MaxFinite(ScalarKind kind) => kind switch
    {
        ScalarKind.F32 => float.MaxValue,
        ScalarKind.F16 => 65504.0,
        _ => double.MaxValue,
    };

    /// <summary>Rounds a double to the precision of a float type.</summary>
    internal static double Round(ScalarKind kind, double value) => kind switch
    {
        ScalarKind.F32 => (double)(float)value,
        ScalarKind.F16 => (double)(Half)value,
        _ => value,
    };

    internal static ConstValue Zero(IrType type)
    {
        switch (type)
        {
            case ScalarType { Kind: ScalarKind.Bool }:
                return ConstValue.FromBool(false);
            case ScalarType s when s.IsInteger:
                return ConstValue.FromInt(s, 0);
            case ScalarType s:
                return ConstValue.FromFloat(s, 0.0);
            case VectorType v:
                return ConstValue.Composite(v, Enumerable.Repeat(Zero(v.Element), v.Size).ToList());
            case MatrixType m:
                return ConstValue.Composite(m, Enumerable.Repeat(Zero(m.ColumnType), m.Columns).ToList());
            case ArrayType a:
                return ConstValue.Composite(a, Enumerable.Repeat(Zero(a.Element), a.Count ?? 0).ToList());
            case StructType st:
                return ConstValue.Composite(st, st.Members.Select(member => Zero(member.Type)).ToList());
            default:
                return ConstValue.Opaque(type);
        }
    }

    // ---- conversion --------------------------------------------------------------------------------------------------------

    /// <summary>Converts a constant to <paramref name="target"/>: implicit abstract concretisation, or an explicit value conversion (<c>f32(x)</c>).</summary>
    public ConstValue? Convert(ConstValue value, IrType target, SourceSpan span, bool explicitConversion)
    {
        if (value.IsOpaque)
        {
            return ConstValue.Opaque(target);
        }

        if (value.Type.Key == target.Key)
        {
            return value;
        }

        switch (target)
        {
            case ScalarType ts when value.Type is ScalarType:
                return ConvertScalar(value, ts, span, explicitConversion);
            case VectorType tv when value.Type is VectorType:
                return ConvertElements(value, target, tv.Element, span, explicitConversion);
            case MatrixType tm when value.Type is MatrixType:
                {
                    var columns = new List<ConstValue>();
                    foreach (var column in value.Elements!)
                    {
                        var converted = Convert(column, tm.ColumnType, span, explicitConversion);
                        if (converted is null)
                        {
                            return null;
                        }

                        columns.Add(converted);
                    }

                    return ConstValue.Composite(target, columns);
                }

            case ArrayType ta when value.Type is ArrayType:
                return ConvertElements(value, target, ta.Element, span, explicitConversion);
            default:
                return ConstValue.Opaque(target);
        }
    }

    private ConstValue? ConvertElements(ConstValue value, IrType target, IrType elementType, SourceSpan span, bool explicitConversion)
    {
        var elements = new List<ConstValue>();
        foreach (var element in value.Elements!)
        {
            var converted = Convert(element, elementType, span, explicitConversion);
            if (converted is null)
            {
                return null;
            }

            elements.Add(converted);
        }

        return ConstValue.Composite(target, elements);
    }

    private ConstValue? ConvertScalar(ConstValue value, ScalarType to, SourceSpan span, bool explicitConversion)
    {
        var from = (ScalarType)value.Type;
        if (to.Kind == ScalarKind.Bool)
        {
            return from.Kind switch
            {
                ScalarKind.Bool => value,
                _ when from.IsInteger => ConstValue.FromBool(value.Int != 0),
                _ => ConstValue.FromBool(value.Float != 0.0),
            };
        }

        if (to.IsInteger)
        {
            BigInteger integer;
            if (from.Kind == ScalarKind.Bool)
            {
                integer = value.Bool ? 1 : 0;
            }
            else if (from.IsInteger)
            {
                integer = value.Int;
                if (explicitConversion && !from.IsAbstract && !to.IsAbstract)
                {
                    // i32 <-> u32 reinterprets the bits.
                    return ConstValue.FromInt(to, to.Kind == ScalarKind.U32 ? (long)(uint)(int)integer : (long)(int)(uint)(long)integer);
                }
            }
            else
            {
                if (!explicitConversion)
                {
                    return null;
                }

                integer = new BigInteger(Math.Truncate(value.Float));
            }

            var (min, max) = Range(to.Kind);
            if (integer < min || integer > max)
            {
                return Fail(Diagnostics.ValueOutOfRange, span, $"The value {integer} cannot be represented as '{to}'.");
            }

            return ConstValue.FromInt(to, (long)integer);
        }

        // to a float type
        double number;
        if (from.Kind == ScalarKind.Bool)
        {
            number = value.Bool ? 1.0 : 0.0;
        }
        else if (from.IsInteger)
        {
            number = (double)value.Int;
        }
        else
        {
            number = value.Float;
        }

        var rounded = Round(to.Kind, number);
        if (double.IsInfinity(rounded) || double.IsNaN(rounded))
        {
            return Fail(Diagnostics.ValueOutOfRange, span, $"The value {number.ToString("R", CultureInfo.InvariantCulture)} cannot be represented as '{to}'.");
        }

        return ConstValue.FromFloat(to, rounded);
    }

    // ---- unary -------------------------------------------------------------------------------------------------------------

    public ConstValue? Unary(TokenKind op, ConstValue value, SourceSpan span)
    {
        if (value.IsOpaque)
        {
            return value;
        }

        if (value.Elements is not null)
        {
            var parts = new List<ConstValue>();
            foreach (var element in value.Elements)
            {
                var part = Unary(op, element, span);
                if (part is null)
                {
                    return null;
                }

                parts.Add(part);
            }

            return ConstValue.Composite(value.Type, parts);
        }

        var type = (ScalarType)value.Type;
        switch (op)
        {
            case TokenKind.Bang:
                return ConstValue.FromBool(!value.Bool);
            case TokenKind.Tilde:
                return type.Kind == ScalarKind.U32 ? ConstValue.FromInt(type, (long)(uint)~(uint)value.Int) : ConstValue.FromInt(type, ~value.Int);
            case TokenKind.Minus when type.IsFloat:
                return ConstValue.FromFloat(type, -value.Float);
            case TokenKind.Minus:
                {
                    var negated = -(BigInteger)value.Int;
                    var (min, max) = Range(type.Kind);
                    if (negated < min || negated > max)
                    {
                        return Fail(Diagnostics.ConstantOverflow, span, $"The negation of {value.Int} cannot be represented as '{type}'.");
                    }

                    return ConstValue.FromInt(type, (long)negated);
                }

            default:
                return ConstValue.Opaque(value.Type);
        }
    }

    // ---- binary ------------------------------------------------------------------------------------------------------------

    private static bool IsComparison(TokenKind op) => op is TokenKind.EqEq or TokenKind.BangEq or TokenKind.Lt or TokenKind.Gt or TokenKind.LtEq or TokenKind.GtEq;

    public ConstValue? Binary(TokenKind op, ConstValue left, ConstValue right, IrType resultType, SourceSpan span)
    {
        if (left.IsOpaque || right.IsOpaque)
        {
            return ConstValue.Opaque(resultType);
        }

        // Matrix products and sums.
        if (left.Type is MatrixType || right.Type is MatrixType)
        {
            return MatrixBinary(op, left, right, resultType, span);
        }

        if (left.Elements is not null || right.Elements is not null)
        {
            var size = (left.Elements ?? right.Elements)!.Count;
            var parts = new List<ConstValue>();
            for (var i = 0; i < size; i++)
            {
                var l = left.Elements is null ? left : left.Elements[i];
                var r = right.Elements is null ? right : right.Elements[i];
                var elementResult = ((VectorType)resultType).Element;
                var part = Binary(op, l, r, elementResult, span);
                if (part is null)
                {
                    return null;
                }

                parts.Add(part);
            }

            return ConstValue.Composite(resultType, parts);
        }

        return ScalarBinary(op, left, right, (ScalarType)resultType, span);
    }

    private ConstValue? ScalarBinary(TokenKind op, ConstValue left, ConstValue right, ScalarType resultType, SourceSpan span)
    {
        var type = (ScalarType)left.Type;
        if (type.Kind == ScalarKind.Bool)
        {
            return op switch
            {
                TokenKind.AmpAmp or TokenKind.Amp => ConstValue.FromBool(left.Bool & right.Bool),
                TokenKind.PipePipe or TokenKind.Pipe => ConstValue.FromBool(left.Bool | right.Bool),
                TokenKind.EqEq => ConstValue.FromBool(left.Bool == right.Bool),
                TokenKind.BangEq => ConstValue.FromBool(left.Bool != right.Bool),
                _ => ConstValue.Opaque(resultType),
            };
        }

        if (type.IsFloat)
        {
            var a = left.Float;
            var b = right.Float;
            if (IsComparison(op))
            {
                return ConstValue.FromBool(op switch
                {
                    TokenKind.EqEq => a == b,
                    TokenKind.BangEq => a != b,
                    TokenKind.Lt => a < b,
                    TokenKind.Gt => a > b,
                    TokenKind.LtEq => a <= b,
                    _ => a >= b,
                });
            }

            double result;
            switch (op)
            {
                case TokenKind.Plus:
                    result = a + b;
                    break;
                case TokenKind.Minus:
                    result = a - b;
                    break;
                case TokenKind.Star:
                    result = a * b;
                    break;
                case TokenKind.Slash:
                    if (b == 0.0)
                    {
                        return Fail(Diagnostics.DivisionByZero, span, "Division by zero in a constant expression.");
                    }

                    result = a / b;
                    break;
                case TokenKind.Percent:
                    if (b == 0.0)
                    {
                        return Fail(Diagnostics.DivisionByZero, span, "Remainder by zero in a constant expression.");
                    }

                    result = a % b;
                    break;
                default:
                    return ConstValue.Opaque(resultType);
            }

            return FiniteFloat(type, result, span);
        }

        // integers
        var x = (BigInteger)left.Int;
        var y = (BigInteger)right.Int;
        if (IsComparison(op))
        {
            return ConstValue.FromBool(op switch
            {
                TokenKind.EqEq => x == y,
                TokenKind.BangEq => x != y,
                TokenKind.Lt => x < y,
                TokenKind.Gt => x > y,
                TokenKind.LtEq => x <= y,
                _ => x >= y,
            });
        }

        BigInteger value;
        switch (op)
        {
            case TokenKind.Plus:
                value = x + y;
                break;
            case TokenKind.Minus:
                value = x - y;
                break;
            case TokenKind.Star:
                value = x * y;
                break;
            case TokenKind.Slash:
            case TokenKind.Percent:
                if (y.IsZero)
                {
                    return Fail(Diagnostics.DivisionByZero, span, op == TokenKind.Slash ? "Division by zero in a constant expression." : "Remainder by zero in a constant expression.");
                }

                value = op == TokenKind.Slash ? BigInteger.Divide(x, y) : BigInteger.Remainder(x, y);
                break;
            case TokenKind.Amp:
                value = x & y;
                break;
            case TokenKind.Pipe:
                value = x | y;
                break;
            case TokenKind.Caret:
                value = x ^ y;
                break;
            case TokenKind.LtLt:
            case TokenKind.GtGt:
                return Shift(op, type, x, y, span);
            default:
                return ConstValue.Opaque(resultType);
        }

        return FitInteger(type, value, span, $"The result of the constant expression cannot be represented as '{type}'.");
    }

    private ConstValue? FitInteger(ScalarType type, BigInteger value, SourceSpan span, string message)
    {
        var (min, max) = Range(type.Kind);
        if (value < min || value > max)
        {
            return Fail(Diagnostics.ConstantOverflow, span, message);
        }

        return ConstValue.FromInt(type, (long)value);
    }

    private ConstValue? FiniteFloat(ScalarType type, double value, SourceSpan span)
    {
        var rounded = Round(type.Kind, value);
        if (double.IsNaN(rounded) || double.IsInfinity(rounded))
        {
            return Fail(Diagnostics.ConstantOverflow, span, $"The result of the constant expression cannot be represented as '{type}'.");
        }

        return ConstValue.FromFloat(type, rounded);
    }

    private ConstValue? Shift(TokenKind op, ScalarType type, BigInteger value, BigInteger amount, SourceSpan span)
    {
        var width = type.Kind == ScalarKind.AbstractInt ? 64 : 32;
        if (amount < 0 || amount >= width)
        {
            return Fail(Diagnostics.ShiftOutOfRange, span, $"The shift amount {amount} is outside 0..{width - 1} for '{type}'.");
        }

        var n = (int)amount;
        if (op == TokenKind.GtGt)
        {
            return ConstValue.FromInt(type, (long)(value >> n));
        }

        switch (type.Kind)
        {
            case ScalarKind.U32:
            case ScalarKind.I32:
                {
                    var wide = value << n;
                    var low = type.Kind == ScalarKind.U32 ? BigInteger.Zero : int.MinValue;
                    var high = type.Kind == ScalarKind.U32 ? uint.MaxValue : int.MaxValue;
                    if (wide < low || wide > high)
                    {
                        return Fail(Diagnostics.ConstantOverflow, span, $"The shifted value cannot be represented as '{type}'.");
                    }

                    return ConstValue.FromInt(type, (long)wide);
                }

            default:
                {
                    var shifted = value << n;
                    if (shifted < s_i64Min || shifted > s_i64Max || (value << n) >> n != value)
                    {
                        return Fail(Diagnostics.ConstantOverflow, span, "The shifted value cannot be represented as 'abstract-int'.");
                    }

                    return ConstValue.FromInt(type, (long)shifted);
                }
        }
    }

    private ConstValue? MatrixBinary(TokenKind op, ConstValue left, ConstValue right, IrType resultType, SourceSpan span)
    {
        if (left.Type is MatrixType lm && right.Type is MatrixType rm)
        {
            if (op is TokenKind.Plus or TokenKind.Minus)
            {
                var columns = new List<ConstValue>();
                for (var c = 0; c < lm.Columns; c++)
                {
                    var column = Binary(op, left.Elements![c], right.Elements![c], lm.ColumnType, span);
                    if (column is null)
                    {
                        return null;
                    }

                    columns.Add(column);
                }

                return ConstValue.Composite(resultType, columns);
            }

            // mat(lm.Columns x lm.Rows) * mat(rm.Columns x rm.Rows=lm.Columns) -> mat(rm.Columns x lm.Rows)
            var result = new List<ConstValue>();
            var resultMatrix = (MatrixType)resultType;
            for (var c = 0; c < rm.Columns; c++)
            {
                var components = new List<ConstValue>();
                for (var r = 0; r < lm.Rows; r++)
                {
                    double sum = 0;
                    for (var k = 0; k < lm.Columns; k++)
                    {
                        sum += left.Elements![k].Elements![r].Float * right.Elements![c].Elements![k].Float;
                    }

                    var component = FiniteFloat(resultMatrix.Element, sum, span);
                    if (component is null)
                    {
                        return null;
                    }

                    components.Add(component);
                }

                result.Add(ConstValue.Composite(resultMatrix.ColumnType, components));
            }

            return ConstValue.Composite(resultType, result);
        }

        if (left.Type is MatrixType matrix && right.Type is VectorType)
        {
            // mat(C x R) * vecC -> vecR
            var components = new List<ConstValue>();
            var element = ((VectorType)resultType).Element;
            for (var r = 0; r < matrix.Rows; r++)
            {
                double sum = 0;
                for (var c = 0; c < matrix.Columns; c++)
                {
                    sum += left.Elements![c].Elements![r].Float * right.Elements![c].Float;
                }

                var component = FiniteFloat(element, sum, span);
                if (component is null)
                {
                    return null;
                }

                components.Add(component);
            }

            return ConstValue.Composite(resultType, components);
        }

        if (left.Type is VectorType && right.Type is MatrixType matrix2)
        {
            // vecR * mat(C x R) -> vecC
            var components = new List<ConstValue>();
            var element = ((VectorType)resultType).Element;
            for (var c = 0; c < matrix2.Columns; c++)
            {
                double sum = 0;
                for (var r = 0; r < matrix2.Rows; r++)
                {
                    sum += left.Elements![r].Float * right.Elements![c].Elements![r].Float;
                }

                var component = FiniteFloat(element, sum, span);
                if (component is null)
                {
                    return null;
                }

                components.Add(component);
            }

            return ConstValue.Composite(resultType, components);
        }

        // matrix with scalar
        var isLeftMatrix = left.Type is MatrixType;
        var m = isLeftMatrix ? left : right;
        var scalar = isLeftMatrix ? right : left;
        var mt = (MatrixType)m.Type;
        var cols = new List<ConstValue>();
        foreach (var column in m.Elements!)
        {
            var part = isLeftMatrix ? Binary(op, column, scalar, mt.ColumnType, span) : Binary(op, scalar, column, mt.ColumnType, span);
            if (part is null)
            {
                return null;
            }

            cols.Add(part);
        }

        return ConstValue.Composite(resultType, cols);
    }

    // ---- construction and access -------------------------------------------------------------------------------------------

    /// <summary>Builds a value of <paramref name="type"/> from constructor arguments the type checker has already accepted.</summary>
    public ConstValue? Construct(IrType type, IReadOnlyList<ConstValue> args, SourceSpan span)
    {
        if (args.Any(a => a.IsOpaque))
        {
            return ConstValue.Opaque(type);
        }

        if (args.Count == 0)
        {
            return Zero(type);
        }

        switch (type)
        {
            case ScalarType scalar:
                return Convert(args[0], scalar, span, true);
            case VectorType vector:
                {
                    if (args.Count == 1 && args[0].Type is ScalarType)
                    {
                        var element = Convert(args[0], vector.Element, span, true);
                        return element is null ? null : ConstValue.Composite(type, Enumerable.Repeat(element, vector.Size).ToList());
                    }

                    var parts = new List<ConstValue>();
                    foreach (var arg in args)
                    {
                        foreach (var component in arg.Elements ?? [arg])
                        {
                            var converted = Convert(component, vector.Element, span, true);
                            if (converted is null)
                            {
                                return null;
                            }

                            parts.Add(converted);
                        }
                    }

                    return ConstValue.Composite(type, parts);
                }

            case MatrixType matrix:
                {
                    if (args.Count == 1 && args[0].Type is MatrixType)
                    {
                        return Convert(args[0], type, span, true);
                    }

                    var scalars = new List<ConstValue>();
                    foreach (var arg in args)
                    {
                        if (arg.Type is VectorType)
                        {
                            foreach (var component in arg.Elements!)
                            {
                                var converted = Convert(component, matrix.Element, span, true);
                                if (converted is null)
                                {
                                    return null;
                                }

                                scalars.Add(converted);
                            }
                        }
                        else
                        {
                            var converted = Convert(arg, matrix.Element, span, true);
                            if (converted is null)
                            {
                                return null;
                            }

                            scalars.Add(converted);
                        }
                    }

                    var columns = new List<ConstValue>();
                    for (var c = 0; c < matrix.Columns; c++)
                    {
                        columns.Add(ConstValue.Composite(matrix.ColumnType, scalars.Skip(c * matrix.Rows).Take(matrix.Rows).ToList()));
                    }

                    return ConstValue.Composite(type, columns);
                }

            case ArrayType array:
                {
                    var parts = new List<ConstValue>();
                    foreach (var arg in args)
                    {
                        var converted = Convert(arg, array.Element, span, false);
                        if (converted is null)
                        {
                            return null;
                        }

                        parts.Add(converted);
                    }

                    return ConstValue.Composite(type, parts);
                }

            case StructType structure:
                {
                    var parts = new List<ConstValue>();
                    for (var i = 0; i < args.Count; i++)
                    {
                        var converted = Convert(args[i], structure.Members[i].Type, span, false);
                        if (converted is null)
                        {
                            return null;
                        }

                        parts.Add(converted);
                    }

                    return ConstValue.Composite(type, parts);
                }

            default:
                return ConstValue.Opaque(type);
        }
    }

    public static ConstValue Select(ConstValue composite, int index, IrType elementType) =>
        composite.IsOpaque || composite.Elements is null || index < 0 || index >= composite.Elements.Count ? ConstValue.Opaque(elementType) : composite.Elements[index];
}
