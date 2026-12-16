using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Shaders.Compiler.Dxil;

namespace DotNetGE.Shaders.Compiler;

internal sealed partial class DxilEmitter
{
    // ---- type shapes -------------------------------------------------------------------------------------------------------------

    private static ScalarKind Norm(ScalarKind kind) => kind switch
    {
        ScalarKind.AbstractInt => ScalarKind.I32,
        ScalarKind.AbstractFloat or ScalarKind.F16 => ScalarKind.F32,
        _ => kind,
    };

    /// <summary>The scalar kind of a scalar, vector or matrix type.</summary>
    private static ScalarKind KindOf(IrType type) => Norm(Types.ElementOf(Types.Concretize(type))!.Kind);

    /// <summary>The number of scalars in a value of the type (matrices column by column, arrays and structures flattened).</summary>
    private static int Count(IrType type) => Types.Concretize(type) switch
    {
        ScalarType => 1,
        VectorType v => v.Size,
        MatrixType m => m.Columns * m.Rows,
        ArrayType a => (a.Count ?? 0) * Count(a.Element),
        StructType s => s.Members.Sum(member => Count(member.Type)),
        AtomicType a => Count(a.Element),
        _ => 0,
    };

    private static void Kinds(IrType type, List<ScalarKind> into)
    {
        switch (Types.Concretize(type))
        {
            case ScalarType s:
                into.Add(Norm(s.Kind));
                break;
            case VectorType v:
                into.AddRange(Enumerable.Repeat(Norm(v.Element.Kind), v.Size));
                break;
            case MatrixType m:
                into.AddRange(Enumerable.Repeat(Norm(m.Element.Kind), m.Columns * m.Rows));
                break;
            case ArrayType a:
                for (var i = 0; i < (a.Count ?? 0); i++)
                {
                    Kinds(a.Element, into);
                }

                break;
            case StructType s:
                foreach (var member in s.Members)
                {
                    Kinds(member.Type, into);
                }

                break;
            case AtomicType a:
                Kinds(a.Element, into);
                break;
        }
    }

    private static long AsLong(ConstValue value) => value.Scalar switch
    {
        long l => l,
        double d => (long)d,
        bool b => b ? 1 : 0,
        _ => 0,
    };

    private static double AsDouble(ConstValue value) => value.Scalar switch
    {
        double d => d,
        long l => l,
        bool b => b ? 1 : 0,
        _ => 0,
    };

    // ---- constants ---------------------------------------------------------------------------------------------------------------

    private LlvmValue ScalarConst(ScalarKind kind, long integer, double real) => kind switch
    {
        ScalarKind.Bool => CB(integer != 0),
        ScalarKind.F32 => CF((float)real),
        _ => CI(unchecked((int)integer)),
    };

    private LlvmValue[] Zero(IrType type)
    {
        var kinds = new List<ScalarKind>();
        Kinds(type, kinds);
        return [.. kinds.Select(k => ScalarConst(k, 0, 0))];
    }

    private LlvmValue[] Const(ConstValue value, IrType type)
    {
        var result = new List<LlvmValue>();
        Flatten(value, Types.Concretize(type), result);
        return [.. result];
    }

    private void Flatten(ConstValue value, IrType type, List<LlvmValue> into)
    {
        switch (type)
        {
            case ScalarType s:
                into.Add(ScalarConst(Norm(s.Kind), AsLong(value), AsDouble(value)));
                break;
            default:
                if (value.Elements is not { } elements)
                {
                    into.AddRange(Zero(type));
                    break;
                }

                for (var i = 0; i < elements.Count; i++)
                {
                    var elementType = type switch
                    {
                        VectorType v => v.Element,
                        MatrixType m => m.ColumnType,
                        ArrayType a => a.Element,
                        StructType st => st.Members[i].Type,
                        _ => type,
                    };
                    Flatten(elements[i], Types.Concretize(elementType), into);
                }

                break;
        }
    }

    // ---- expressions -------------------------------------------------------------------------------------------------------------

    private LlvmValue[] Eval(IrExpr expression)
    {
        if (expression.Constant is { IsOpaque: false } constant)
        {
            return Const(constant, expression.Type);
        }

        switch (expression)
        {
            case IrVariableRef reference:
                return VariableValue(reference);
            case IrLoad load:
                return LoadPlace(RefPlace(load.Reference));
            case IrCall call:
                return CallFunction(call);
            case IrBuiltinCall builtin:
                return Builtin(builtin);
            case IrConstruct construct:
                return Construct(construct);
            case IrConversion conversion:
                return Convert(Eval(conversion.Operand), conversion.Operand.Type, conversion.Type);
            case IrBitcast bitcast:
                return BitcastValue(Eval(bitcast.Operand), bitcast.Operand.Type, bitcast.Type);
            case IrUnary unary:
                return UnaryOp(unary);
            case IrBinary binary:
                return BinaryOp(binary);
            case IrIndex index:
                return IndexValue(index);
            case IrMember member:
                {
                    var structure = (StructType)Types.Concretize(member.Target.Type);
                    var offset = structure.Members.Take(member.Member.Index).Sum(m => Count(m.Type));
                    return Eval(member.Target).Skip(offset).Take(Count(member.Member.Type)).ToArray();
                }

            case IrSwizzle swizzle:
                {
                    var target = Eval(swizzle.Target);
                    return [.. swizzle.Components.Select(c => target[c])];
                }

            default:
                throw Unsupported(expression.Span, "The expression has no DXIL lowering.");
        }
    }

    private LlvmValue[] VariableValue(IrVariableRef reference)
    {
        var variable = reference.Variable;
        if (_values.TryGetValue(variable, out var known))
        {
            return known;
        }

        switch (variable.Kind)
        {
            case VariableKind.Const when variable.Value is { IsOpaque: false } value:
                return Const(value, variable.Type);
            case VariableKind.Const or VariableKind.Override when variable.Initializer is { } initializer:
                // No override constants in V1 (ADR 0009): an override takes the value of its declared default.
                return Eval(initializer);
            case VariableKind.Override:
                throw Fail(Diagnostics.MissingOverrideDefault, reference.Span, $"The override '{variable.Name}' has no default value, and V1 has no way to set it at pipeline creation.");
            default:
                throw Unsupported(reference.Span, $"'{variable.Name}' has no value at this point.");
        }
    }

    private LlvmValue[] Construct(IrConstruct construct)
    {
        var type = Types.Concretize(construct.Type);
        if (construct.Arguments.Count == 0)
        {
            return Zero(type);
        }

        var values = construct.Arguments.Select(Eval).ToList();
        if (type is VectorType vector && values.Count == 1 && values[0].Length == 1)
        {
            return [.. Enumerable.Repeat(values[0][0], vector.Size)];
        }

        if (type is MatrixType && values.Count == 1)
        {
            return values[0];
        }

        return [.. values.SelectMany(v => v)];
    }

    private LlvmValue[] IndexValue(IrIndex index)
    {
        var type = Types.Concretize(index.Target.Type);
        var target = Eval(index.Target);
        var (width, count) = type switch
        {
            VectorType v => (1, v.Size),
            MatrixType m => (m.Rows, m.Columns),
            ArrayType a => (Count(a.Element), a.Count ?? 0),
            _ => throw Unsupported(index.Span, "This index has no DXIL lowering."),
        };

        if (index.Index.Constant is { IsOpaque: false } constant)
        {
            var at = (int)Math.Clamp(AsLong(constant), 0, count - 1);
            return target.Skip(at * width).Take(width).ToArray();
        }

        var selector = Eval(index.Index)[0];
        return SelectByIndex(selector, count, c => target.Skip(c * width).Take(width).ToArray());
    }

    /// <summary>The slice chosen by a dynamic index; an index out of range reads the last one (WGSL makes it read some element in range).</summary>
    private LlvmValue[] SelectByIndex(LlvmValue selector, int count, Func<int, LlvmValue[]> slice)
    {
        var result = slice(count - 1);
        for (var c = count - 2; c >= 0; c--)
        {
            var match = ICmp("eq", selector, CI(c));
            var candidate = slice(c);
            var combined = new LlvmValue[result.Length];
            for (var i = 0; i < result.Length; i++)
            {
                combined[i] = Sel(match, candidate[i], result[i]);
            }

            result = combined;
        }

        return result;
    }

    // ---- conversions -------------------------------------------------------------------------------------------------------------

    private LlvmValue[] Convert(LlvmValue[] values, IrType from, IrType to)
    {
        var fromKind = KindOf(from);
        var toKind = KindOf(to);
        if (fromKind == toKind || (fromKind is ScalarKind.I32 or ScalarKind.U32 && toKind is ScalarKind.I32 or ScalarKind.U32))
        {
            return values;
        }

        return [.. values.Select(v => ConvertScalar(v, fromKind, toKind))];
    }

    private LlvmValue ConvertScalar(LlvmValue value, ScalarKind from, ScalarKind to)
    {
        if (to == ScalarKind.Bool)
        {
            return from == ScalarKind.F32 ? FCmp("une", value, CF(0)) : ICmp("ne", value, CI(0));
        }

        if (from == ScalarKind.Bool)
        {
            return to == ScalarKind.F32 ? Sel(value, CF(1), CF(0)) : Cast("zext", value, _i32);
        }

        if (to == ScalarKind.F32)
        {
            return Cast(from == ScalarKind.U32 ? "uitofp" : "sitofp", value, _f32);
        }

        return Cast(to == ScalarKind.U32 ? "fptoui" : "fptosi", value, _i32);
    }

    private LlvmValue[] BitcastValue(LlvmValue[] values, IrType from, IrType to)
    {
        var fromKind = KindOf(from);
        var toKind = KindOf(to);
        if (fromKind == toKind || (fromKind != ScalarKind.F32 && toKind != ScalarKind.F32))
        {
            return values;
        }

        return [.. values.Select(v => Cast("bitcast", v, Machine(toKind)))];
    }

    // ---- operators ---------------------------------------------------------------------------------------------------------------

    private static LlvmValue[] Zip(LlvmValue[] left, LlvmValue[] right, Func<LlvmValue, LlvmValue, LlvmValue> operation)
    {
        var count = Math.Max(left.Length, right.Length);
        var result = new LlvmValue[count];
        for (var i = 0; i < count; i++)
        {
            result[i] = operation(left[left.Length == 1 ? 0 : i], right[right.Length == 1 ? 0 : i]);
        }

        return result;
    }

    private LlvmValue[] UnaryOp(IrUnary unary)
    {
        var operand = Eval(unary.Operand);
        var kind = KindOf(unary.Operand.Type);
        return unary.Operator switch
        {
            IrOperator.Negate => [.. operand.Select(v => kind == ScalarKind.F32 ? FNeg(v) : Bin("sub", CI(0), v))],
            IrOperator.Not => [.. operand.Select(v => Bin("xor", v, CB(true)))],
            _ => [.. operand.Select(v => Bin("xor", v, CI(-1)))],
        };
    }

    private LlvmValue[] BinaryOp(IrBinary binary)
    {
        if (binary.Operator is IrOperator.LogicalAnd or IrOperator.LogicalOr)
        {
            return ShortCircuit(binary);
        }

        var left = Eval(binary.Left);
        var right = Eval(binary.Right);
        var leftType = Types.Concretize(binary.Left.Type);
        var rightType = Types.Concretize(binary.Right.Type);
        var kind = KindOf(leftType);
        var op = binary.Operator;
        switch (op)
        {
            case IrOperator.Equal or IrOperator.NotEqual or IrOperator.Less or IrOperator.LessEqual or IrOperator.Greater or IrOperator.GreaterEqual:
                return Zip(left, right, (x, y) => Compare(op, kind, x, y));
            case IrOperator.ShiftLeft or IrOperator.ShiftRight:
                // The amount is taken modulo the bit width, as WGSL defines it.
                return Zip(left, right, (x, y) =>
                {
                    var amount = Bin("and", y, CI(31));
                    return op == IrOperator.ShiftLeft ? Bin("shl", x, amount) : Bin(kind == ScalarKind.U32 ? "lshr" : "ashr", x, amount);
                });
            case IrOperator.And or IrOperator.Or or IrOperator.Xor:
                return Zip(left, right, (x, y) => Bin(op == IrOperator.And ? "and" : op == IrOperator.Or ? "or" : "xor", x, y));
        }

        if (op == IrOperator.Multiply)
        {
            switch (leftType, rightType)
            {
                case (MatrixType m, VectorType):
                    return [.. Enumerable.Range(0, m.Rows).Select(r => Sum(Enumerable.Range(0, m.Columns).Select(c => (left[(c * m.Rows) + r], right[c]))))];
                case (VectorType, MatrixType m):
                    return [.. Enumerable.Range(0, m.Columns).Select(c => Sum(Enumerable.Range(0, m.Rows).Select(r => (left[r], right[(c * m.Rows) + r]))))];
                case (MatrixType a, MatrixType b):
                    {
                        var result = new LlvmValue[b.Columns * a.Rows];
                        for (var c = 0; c < b.Columns; c++)
                        {
                            for (var r = 0; r < a.Rows; r++)
                            {
                                result[(c * a.Rows) + r] = Sum(Enumerable.Range(0, a.Columns).Select(k => (left[(k * a.Rows) + r], right[(c * a.Columns) + k])));
                            }
                        }

                        return result;
                    }
            }
        }

        var unsigned = kind == ScalarKind.U32;
        var safe = IsSafeDivisor(binary.Right.Constant, unsigned);
        return Zip(left, right, (x, y) => Arithmetic(op, kind, x, y, safe));
    }

    private LlvmValue Sum(IEnumerable<(LlvmValue Left, LlvmValue Right)> products)
    {
        LlvmValue? total = null;
        foreach (var (x, y) in products)
        {
            var product = Bin("fmul", x, y);
            total = total is null ? product : Bin("fadd", total, product);
        }

        return total!;
    }

    private LlvmValue Arithmetic(IrOperator op, ScalarKind kind, LlvmValue x, LlvmValue y, bool safeDivisor)
    {
        if (kind == ScalarKind.F32)
        {
            return Bin(op switch { IrOperator.Add => "fadd", IrOperator.Subtract => "fsub", IrOperator.Multiply => "fmul", IrOperator.Divide => "fdiv", _ => "frem" }, x, y);
        }

        switch (op)
        {
            case IrOperator.Add:
                return Bin("add", x, y);
            case IrOperator.Subtract:
                return Bin("sub", x, y);
            case IrOperator.Multiply:
                return Bin("mul", x, y);
        }

        // Integer division and remainder are total in WGSL: a zero divisor, and for i32 the overflowing minimum / -1, divide by one.
        if (!safeDivisor)
        {
            var bad = ICmp("eq", y, CI(0));
            if (kind == ScalarKind.I32)
            {
                var overflow = Bin("and", ICmp("eq", x, CI(int.MinValue)), ICmp("eq", y, CI(-1)));
                bad = Bin("or", bad, overflow);
            }

            y = Sel(bad, CI(1), y);
        }

        return Bin(op == IrOperator.Divide ? (kind == ScalarKind.U32 ? "udiv" : "sdiv") : (kind == ScalarKind.U32 ? "urem" : "srem"), x, y);
    }

    private static bool IsSafeDivisor(ConstValue? constant, bool unsigned)
    {
        if (constant is not { IsOpaque: false })
        {
            return false;
        }

        if (constant.Elements is { } elements)
        {
            return elements.All(e => IsSafeDivisor(e, unsigned));
        }

        var value = AsLong(constant);
        return value != 0 && (unsigned || value != -1);
    }

    private LlvmValue Compare(IrOperator op, ScalarKind kind, LlvmValue x, LlvmValue y)
    {
        if (kind == ScalarKind.F32)
        {
            return FCmp(
                op switch
                {
                    IrOperator.Equal => "oeq",
                    IrOperator.NotEqual => "une",
                    IrOperator.Less => "olt",
                    IrOperator.LessEqual => "ole",
                    IrOperator.Greater => "ogt",
                    _ => "oge",
                },
                x,
                y);
        }

        var unsigned = kind == ScalarKind.U32;
        return ICmp(
            op switch
            {
                IrOperator.Equal => "eq",
                IrOperator.NotEqual => "ne",
                IrOperator.Less => unsigned ? "ult" : "slt",
                IrOperator.LessEqual => unsigned ? "ule" : "sle",
                IrOperator.Greater => unsigned ? "ugt" : "sgt",
                _ => unsigned ? "uge" : "sge",
            },
            x,
            y);
    }

    private LlvmValue[] ShortCircuit(IrBinary binary)
    {
        var isAnd = binary.Operator == IrOperator.LogicalAnd;
        var left = Eval(binary.Left)[0];
        if (IsPure(binary.Right))
        {
            return [Bin(isAnd ? "and" : "or", left, Eval(binary.Right)[0])];
        }

        // The right operand may have effects or fault, so it is evaluated under a branch; the result joins through memory (there are no phis).
        var slot = Alloca(_i32);
        Store(slot, Cast("zext", left, _i32));
        var right = NewBlock();
        var merge = NewBlock();
        if (isAnd)
        {
            CondBr(left, right, merge);
        }
        else
        {
            CondBr(left, merge, right);
        }

        SetBlock(right);
        var saved = _control;
        _control = new ControlNode { Cond = left, Parent = saved };
        var value = Eval(binary.Right)[0];
        Store(slot, Cast("zext", value, _i32));
        Br(merge);
        _control = saved;
        SetBlock(merge);
        return [ICmp("ne", Load(slot), CI(0))];
    }

    /// <summary>True when evaluating the expression has no effect and cannot go out of bounds, so it can be computed unconditionally.</summary>
    private static bool IsPure(IrExpr expression) => expression switch
    {
        { Constant: not null } => true,
        IrVariableRef => true,
        IrLoad load => IsPure(load.Reference),
        IrMember member => IsPure(member.Target),
        IrIndex index => index.Index.Constant is not null && IsPure(index.Target),
        IrSwizzle swizzle => IsPure(swizzle.Target),
        IrUnary unary => IsPure(unary.Operand),
        IrBinary binary => IsPure(binary.Left) && IsPure(binary.Right),
        IrConversion conversion => IsPure(conversion.Operand),
        IrBitcast bitcast => IsPure(bitcast.Operand),
        IrConstruct construct => construct.Arguments.All(IsPure),
        IrDeref deref => IsPure(deref.Pointer),
        IrAddressOf addressOf => IsPure(addressOf.Reference),
        _ => false,
    };
}
