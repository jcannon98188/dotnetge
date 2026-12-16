using System;
using System.Collections.Generic;
using System.Linq;

namespace DotNetGE.Shaders.Compiler;

internal sealed partial class SpirvEmitter
{
    // ---- helpers -----------------------------------------------------------------------------------------------------------------

    /// <summary>An instruction of the GLSL.std.450 extended set.</summary>
    private uint Glsl(int instruction, uint type, params uint[] arguments)
    {
        var operands = new uint[arguments.Length + 2];
        operands[0] = _m.ImportGlsl();
        operands[1] = (uint)instruction;
        arguments.CopyTo(operands, 2);
        return Op(Spv.OpExtInst, type, operands);
    }

    private uint BoolType(int shape) => shape == 0 ? BoolId : TypeId(Types.Vec(shape, ScalarType.Bool));

    private static ScalarKind NormalKind(ScalarType scalar) => scalar.Kind switch
    {
        ScalarKind.AbstractInt => ScalarKind.I32,
        ScalarKind.AbstractFloat or ScalarKind.F16 => ScalarKind.F32,
        _ => scalar.Kind,
    };

    private static bool IsFloatElement(IrType type) => Types.ElementOf(type) is { } e && NormalKind(e) == ScalarKind.F32;

    private static bool IsUnsignedElement(IrType type) => Types.ElementOf(type) is { } e && NormalKind(e) == ScalarKind.U32;

    private static bool IsBoolElement(IrType type) => Types.ElementOf(type) is { } e && NormalKind(e) == ScalarKind.Bool;

    private static int ShapeOfType(IrType type) => Types.ShapeOf(Types.Concretize(type)) is var shape && shape > 0 ? shape : 0;

    /// <summary>A scalar repeated to a vector of <paramref name="shape"/> components at run time.</summary>
    private uint Broadcast(uint scalar, ScalarType element, int shape) =>
        shape == 0 ? scalar : Op(Spv.OpCompositeConstruct, TypeId(Types.Vec(shape, element)), Enumerable.Repeat(scalar, shape).ToArray());

    // ---- values ------------------------------------------------------------------------------------------------------------------

    /// <summary>The SPIR-V id of the value of an expression, emitting the instructions that compute it.</summary>
    private uint Value(IrExpr expression)
    {
        if (expression.Constant is { IsOpaque: false } constant)
        {
            return Constant(constant, expression.Type);
        }

        switch (expression)
        {
            case IrVariableRef reference:
                return VariableValue(reference);
            case IrLoad load:
                return LoadPlace(RefPlace(load.Reference));
            case IrCall call:
                return Call(call);
            case IrBuiltinCall builtin:
                return BuiltinCall(builtin);
            case IrConstruct construct:
                return Construct(construct);
            case IrConversion conversion:
                return ConvertValue(Value(conversion.Operand), conversion.Operand.Type, conversion.Type);
            case IrBitcast bitcast:
                {
                    var operand = Value(bitcast.Operand);
                    var target = TypeId(bitcast.Type);
                    return TypeId(bitcast.Operand.Type) == target ? operand : Op(Spv.OpBitcast, target, operand);
                }

            case IrUnary unary:
                return Unary(unary);
            case IrBinary binary:
                return Binary(binary);
            case IrIndex index:
                return IndexValue(index);
            case IrMember member:
                return Op(Spv.OpCompositeExtract, TypeId(member.Type), Value(member.Target), (uint)member.Member.Index);
            case IrSwizzle swizzle:
                {
                    var target = Value(swizzle.Target);
                    if (swizzle.Components.Count == 1)
                    {
                        return Op(Spv.OpCompositeExtract, TypeId(swizzle.Type), target, (uint)swizzle.Components[0]);
                    }

                    var shuffle = new List<uint> { target, target };
                    shuffle.AddRange(swizzle.Components.Select(c => (uint)c));
                    return Op(Spv.OpVectorShuffle, TypeId(swizzle.Type), shuffle);
                }

            default:
                Unsupported(expression.Span, "The expression has no SPIR-V lowering.");
                return Undef(expression.Type);
        }
    }

    private uint VariableValue(IrVariableRef reference)
    {
        var variable = reference.Variable;
        if (_values.TryGetValue(variable, out var known))
        {
            return known;
        }

        switch (variable.Kind)
        {
            case VariableKind.Const when variable.Value is { IsOpaque: false } value:
                return Constant(value, variable.Type);
            case VariableKind.Const or VariableKind.Override when variable.Initializer is { } initializer:
                // No override or specialization constants in V1 (ADR 0009): an override takes the value of its declared default.
                return Value(initializer);
            case VariableKind.Override:
                Report(Diagnostics.MissingOverrideDefault, reference.Span, $"The override '{variable.Name}' has no default value, and V1 has no way to set it at pipeline creation.");
                return Undef(variable.Type);
            default:
                Unsupported(reference.Span, $"'{variable.Name}' has no value at this point.");
                return Undef(variable.Type);
        }
    }

    // ---- memory ------------------------------------------------------------------------------------------------------------------

    private Place RefPlace(IrExpr expression)
    {
        switch (expression)
        {
            case IrVariableRef { Variable: var variable }:
                if (variable.Kind == VariableKind.GlobalVar)
                {
                    return GlobalPlace(variable);
                }

                if (_places.TryGetValue(variable, out var local))
                {
                    return local;
                }

                break;
            case IrIndex index:
                {
                    var parent = RefPlace(index.Target);
                    var (count, element) = parent.Store switch
                    {
                        VectorType v => ((int?)v.Size, (IrType)v.Element),
                        MatrixType m => (m.Columns, m.ColumnType),
                        ArrayType a => (a.Count, a.Element),
                        _ => (null, parent.Store),
                    };
                    return parent.Push(ClampedIndex(index.Index, count), element);
                }

            case IrMember member:
                {
                    var parent = RefPlace(member.Target);
                    return parent.Push(new PlaceIndex(ConstU32((uint)member.Member.Index), member.Member.Index), member.Member.Type);
                }

            case IrSwizzle { Components.Count: 1 } swizzle:
                {
                    var parent = RefPlace(swizzle.Target);
                    var component = swizzle.Components[0];
                    return parent.Push(new PlaceIndex(ConstU32((uint)component), component), ((ReferenceType)swizzle.Type).Store);
                }

            case IrDeref deref:
                return PointerPlace(deref.Pointer);
        }

        Unsupported(expression.Span, "This memory reference has no SPIR-V lowering.");
        var store = expression.Type is ReferenceType reference ? reference.Store : expression.Type;
        return new Place(NewLocal(store), Spv.ClassFunction, store);
    }

    private Place PointerPlace(IrExpr pointer)
    {
        switch (pointer)
        {
            case IrAddressOf addressOf:
                return RefPlace(addressOf.Reference);
            case IrVariableRef { Variable: var variable } when _places.TryGetValue(variable, out var place):
                return place;
            case IrDeref deref:
                return PointerPlace(deref.Pointer);
        }

        Unsupported(pointer.Span, "This pointer expression has no SPIR-V lowering.");
        var store = pointer.Type is PointerType p ? p.Store : pointer.Type;
        return new Place(NewLocal(store), Spv.ClassFunction, store);
    }

    /// <summary>
    /// The index of an array, vector or matrix access. A dynamic index into a fixed size is clamped to the last element (WGSL makes an out-of-bounds
    /// access read or write some element in range, never fault); a runtime-sized array is left to the robust buffer access Vulkan applies.
    /// </summary>
    private PlaceIndex ClampedIndex(IrExpr index, int? count)
    {
        if (index.Constant is { IsOpaque: false } constant)
        {
            var n = (int)AsLong(constant);
            return new PlaceIndex(ConstU32((uint)n), n);
        }

        var value = Value(index);
        if (!IsUnsignedElement(index.Type))
        {
            value = Op(Spv.OpBitcast, U32Id, value);
        }

        if (count is { } size)
        {
            value = Glsl(Spv.GlslUMin, U32Id, value, ConstU32((uint)(size - 1)));
        }

        return new PlaceIndex(value, null);
    }

    /// <summary>The pointer to a place: an access chain below its variable (or the variable itself).</summary>
    private uint Materialize(Place place)
    {
        if (place.Indexes.Count == 0)
        {
            return place.Base;
        }

        var operands = new uint[place.Indexes.Count + 1];
        operands[0] = place.Base;
        for (var i = 0; i < place.Indexes.Count; i++)
        {
            operands[i + 1] = place.Indexes[i].Id;
        }

        return Op(Spv.OpAccessChain, PtrId(place.Class, TypeIdIn(place.Class, place.Store)), operands);
    }

    private uint LoadPlace(Place place)
    {
        var loaded = Op(Spv.OpLoad, TypeIdIn(place.Class, place.Store), Materialize(place));
        return place.Class == Spv.ClassWorkgroup ? ChangeLayout(loaded, place.Store, toPlain: false) : loaded;
    }

    /// <summary>Stores a value of the place's type, converting an aggregate to the undecorated flavour workgroup memory holds.</summary>
    private void StorePlace(Place place, uint value) =>
        Emit(Spv.OpStore, Materialize(place), place.Class == Spv.ClassWorkgroup ? ChangeLayout(value, place.Store, toPlain: true) : value);

    private uint IndexValue(IrIndex index)
    {
        var type = Types.Concretize(index.Target.Type);
        var target = Value(index.Target);
        if (index.Index.Constant is { IsOpaque: false } constant)
        {
            return Op(Spv.OpCompositeExtract, TypeId(index.Type), target, (uint)AsLong(constant));
        }

        if (type is VectorType vector)
        {
            return Op(Spv.OpVectorExtractDynamic, TypeId(index.Type), target, ClampedIndex(index.Index, vector.Size).Id);
        }

        // SPIR-V cannot index a value of array or matrix type dynamically; it goes through a temporary.
        var count = type is MatrixType matrix ? matrix.Columns : ((ArrayType)type).Count;
        var temporary = NewLocal(type);
        Emit(Spv.OpStore, temporary, target);
        var chain = Op(Spv.OpAccessChain, PtrId(Spv.ClassFunction, TypeId(index.Type)), temporary, ClampedIndex(index.Index, count).Id);
        return Op(Spv.OpLoad, TypeId(index.Type), chain);
    }

    // ---- calls -------------------------------------------------------------------------------------------------------------------

    private uint Call(IrCall call)
    {
        var arguments = new List<uint> { FunctionId(call.Function) };
        var copyBack = new List<(Place Place, uint Temporary)>();
        for (var i = 0; i < call.Arguments.Count; i++)
        {
            var parameter = call.Function.Parameters[i];
            var argument = call.Arguments[i];
            if (parameter.Type is not PointerType pointer)
            {
                arguments.Add(Value(argument));
                continue;
            }

            var place = PointerPlace(argument);
            if (place.Indexes.Count == 0 && place.Class == Spv.ClassFunction)
            {
                arguments.Add(place.Base);
                continue;
            }

            var temporary = NewLocal(place.Store);
            Emit(Spv.OpStore, temporary, LoadPlace(place));
            arguments.Add(temporary);
            if (pointer.Access != AccessMode.Read && place.Class != Spv.ClassUniform)
            {
                copyBack.Add((place, temporary));
            }
        }

        var result = Op(Spv.OpFunctionCall, TypeId(call.Function.ReturnType), arguments);
        foreach (var (place, temporary) in copyBack)
        {
            StorePlace(place, Op(Spv.OpLoad, TypeId(place.Store), temporary));
        }

        return result;
    }

    // ---- construction and conversion ---------------------------------------------------------------------------------------------

    private uint Construct(IrConstruct construct)
    {
        var type = Types.Concretize(construct.Type);
        var typeId = TypeId(type);
        if (construct.Arguments.Count == 0)
        {
            return NullConst(typeId);
        }

        var values = construct.Arguments.Select(Value).ToList();
        switch (type)
        {
            case ScalarType:
                return values[0];
            case VectorType vector:
                if (values.Count == 1 && construct.Arguments[0].Type is ScalarType)
                {
                    return Op(Spv.OpCompositeConstruct, typeId, Enumerable.Repeat(values[0], vector.Size).ToArray());
                }

                return values.Count == 1 ? values[0] : Op(Spv.OpCompositeConstruct, typeId, values);
            case MatrixType matrix:
                {
                    if (values.Count == 1)
                    {
                        return values[0];
                    }

                    if (construct.Arguments[0].Type is VectorType)
                    {
                        return Op(Spv.OpCompositeConstruct, typeId, values);
                    }

                    var column = TypeId(matrix.ColumnType);
                    var columns = new List<uint>();
                    for (var c = 0; c < matrix.Columns; c++)
                    {
                        columns.Add(Op(Spv.OpCompositeConstruct, column, values.Skip(c * matrix.Rows).Take(matrix.Rows).ToList()));
                    }

                    return Op(Spv.OpCompositeConstruct, typeId, columns);
                }

            default:
                return Op(Spv.OpCompositeConstruct, typeId, values);
        }
    }

    /// <summary>A value of one scalar, vector or matrix type converted to another of the same shape (WGSL value constructors).</summary>
    private uint ConvertValue(uint value, IrType from, IrType to)
    {
        from = Types.Concretize(from);
        to = Types.Concretize(to);
        if (from.Key == to.Key)
        {
            return value;
        }

        if (from is MatrixType fromMatrix && to is MatrixType toMatrix)
        {
            var source = TypeId(fromMatrix.ColumnType);
            var columns = new List<uint>();
            for (var c = 0; c < toMatrix.Columns; c++)
            {
                var column = Op(Spv.OpCompositeExtract, source, value, (uint)c);
                columns.Add(ConvertValue(column, fromMatrix.ColumnType, toMatrix.ColumnType));
            }

            return Op(Spv.OpCompositeConstruct, TypeId(to), columns);
        }

        var fromElement = Types.ElementOf(from)!;
        var toElement = Types.ElementOf(to)!;
        var fromKind = NormalKind(fromElement);
        var toKind = NormalKind(toElement);
        if (fromKind == toKind)
        {
            return value;
        }

        var shape = ShapeOfType(to);
        var target = TypeId(to);
        if (toKind == ScalarKind.Bool)
        {
            return fromKind == ScalarKind.F32
                ? Op(Spv.OpFUnordNotEqual, target, value, ShapedFloat(shape, 0f))
                : Op(Spv.OpINotEqual, target, value, ShapedConst(fromElement, shape, 0));
        }

        if (fromKind == ScalarKind.Bool)
        {
            return Op(Spv.OpSelect, target, value, ShapedConst(toElement, shape, 1), ShapedConst(toElement, shape, 0));
        }

        if (fromKind is ScalarKind.I32 or ScalarKind.U32 && toKind is ScalarKind.I32 or ScalarKind.U32)
        {
            return Op(Spv.OpBitcast, target, value);
        }

        if (toKind == ScalarKind.F32)
        {
            return Op(fromKind == ScalarKind.U32 ? Spv.OpConvertUToF : Spv.OpConvertSToF, target, value);
        }

        return FloatToInteger(value, from, to, toKind == ScalarKind.I32);
    }

    /// <summary>
    /// f32 to i32 or u32 with WGSL's saturating semantics (NaN is zero, out-of-range values clamp), which SPIR-V's OpConvertFToS and OpConvertFToU
    /// leave undefined.
    /// </summary>
    private uint FloatToInteger(uint value, IrType from, IrType to, bool signed)
    {
        var shape = ShapeOfType(to);
        var floatType = TypeId(from);
        var boolType = BoolType(shape);
        var target = TypeId(to);
        var cleaned = Op(Spv.OpSelect, floatType, Op(Spv.OpIsNan, boolType, value), ShapedFloat(shape, 0f), value);
        var (low, high, limit) = signed ? (-2147483648f, 2147483520f, 2147483648f) : (0f, 4294967040f, 4294967296f);
        var clamped = Glsl(Spv.GlslFClamp, floatType, cleaned, ShapedFloat(shape, low), ShapedFloat(shape, high));
        var converted = Op(signed ? Spv.OpConvertFToS : Spv.OpConvertFToU, target, clamped);
        var tooBig = Op(Spv.OpFOrdGreaterThanEqual, boolType, value, ShapedFloat(shape, limit));
        var maximum = ShapedConst(signed ? ScalarType.I32 : ScalarType.U32, shape, signed ? int.MaxValue : uint.MaxValue);
        return Op(Spv.OpSelect, target, tooBig, maximum, converted);
    }

    // ---- operators ---------------------------------------------------------------------------------------------------------------

    private uint Unary(IrUnary unary)
    {
        var operand = Value(unary.Operand);
        var type = TypeId(unary.Type);
        return unary.Operator switch
        {
            IrOperator.Negate => Op(IsFloatElement(unary.Type) ? Spv.OpFNegate : Spv.OpSNegate, type, operand),
            IrOperator.Not => Op(Spv.OpLogicalNot, type, operand),
            _ => Op(Spv.OpNot, type, operand),
        };
    }

    private uint Binary(IrBinary binary)
    {
        if (binary.Operator is IrOperator.LogicalAnd or IrOperator.LogicalOr)
        {
            return ShortCircuit(binary);
        }

        var left = Value(binary.Left);
        var right = Value(binary.Right);
        var leftType = Types.Concretize(binary.Left.Type);
        var rightType = Types.Concretize(binary.Right.Type);
        var result = Types.Concretize(binary.Type);
        switch (binary.Operator)
        {
            case IrOperator.Equal or IrOperator.NotEqual or IrOperator.Less or IrOperator.LessEqual or IrOperator.Greater or IrOperator.GreaterEqual:
                return Compare(binary.Operator, left, leftType, right, rightType, result);
            case IrOperator.ShiftLeft or IrOperator.ShiftRight:
                return Shift(binary.Operator, left, leftType, right, rightType, result);
            case IrOperator.And or IrOperator.Or or IrOperator.Xor:
                {
                    (left, right) = Coerce(left, leftType, right, rightType);
                    var type = TypeId(result);
                    if (IsBoolElement(result))
                    {
                        return Op(binary.Operator switch { IrOperator.And => Spv.OpLogicalAnd, IrOperator.Or => Spv.OpLogicalOr, _ => Spv.OpLogicalNotEqual }, type, left, right);
                    }

                    return Op(binary.Operator switch { IrOperator.And => Spv.OpBitwiseAnd, IrOperator.Or => Spv.OpBitwiseOr, _ => Spv.OpBitwiseXor }, type, left, right);
                }

            default:
                return Arithmetic(binary.Operator, left, leftType, right, rightType, result, binary.Right.Constant);
        }
    }

    /// <summary>True for a constant divisor that needs no guard: non-zero, and not -1 (which overflows i32's minimum).</summary>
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

    /// <summary>Brings a scalar operand to the vector shape of the other operand (WGSL allows vector-scalar arithmetic).</summary>
    private (uint Left, uint Right) Coerce(uint left, IrType leftType, uint right, IrType rightType)
    {
        if (leftType is ScalarType scalar && rightType is VectorType vector)
        {
            return (Broadcast(left, scalar, vector.Size), right);
        }

        if (rightType is ScalarType other && leftType is VectorType leftVector)
        {
            return (left, Broadcast(right, other, leftVector.Size));
        }

        return (left, right);
    }

    private uint Compare(IrOperator op, uint left, IrType leftType, uint right, IrType rightType, IrType result)
    {
        (left, right) = Coerce(left, leftType, right, rightType);
        var type = TypeId(result);
        int code;
        if (IsBoolElement(leftType))
        {
            code = op == IrOperator.Equal ? Spv.OpLogicalEqual : Spv.OpLogicalNotEqual;
        }
        else if (IsFloatElement(leftType))
        {
            code = op switch
            {
                IrOperator.Equal => Spv.OpFOrdEqual,
                IrOperator.NotEqual => Spv.OpFUnordNotEqual,
                IrOperator.Less => Spv.OpFOrdLessThan,
                IrOperator.LessEqual => Spv.OpFOrdLessThanEqual,
                IrOperator.Greater => Spv.OpFOrdGreaterThan,
                _ => Spv.OpFOrdGreaterThanEqual,
            };
        }
        else if (IsUnsignedElement(leftType))
        {
            code = op switch
            {
                IrOperator.Equal => Spv.OpIEqual,
                IrOperator.NotEqual => Spv.OpINotEqual,
                IrOperator.Less => Spv.OpULessThan,
                IrOperator.LessEqual => Spv.OpULessThanEqual,
                IrOperator.Greater => Spv.OpUGreaterThan,
                _ => Spv.OpUGreaterThanEqual,
            };
        }
        else
        {
            code = op switch
            {
                IrOperator.Equal => Spv.OpIEqual,
                IrOperator.NotEqual => Spv.OpINotEqual,
                IrOperator.Less => Spv.OpSLessThan,
                IrOperator.LessEqual => Spv.OpSLessThanEqual,
                IrOperator.Greater => Spv.OpSGreaterThan,
                _ => Spv.OpSGreaterThanEqual,
            };
        }

        return Op(code, type, left, right);
    }

    /// <summary>A shift by an amount taken modulo the bit width, as WGSL defines it (SPIR-V leaves a shift of the width or more undefined).</summary>
    private uint Shift(IrOperator op, uint left, IrType leftType, uint right, IrType rightType, IrType result)
    {
        if (rightType is ScalarType amountScalar && leftType is VectorType vector)
        {
            right = Broadcast(right, amountScalar, vector.Size);
            rightType = Types.Vec(vector.Size, amountScalar);
        }

        right = Op(Spv.OpBitwiseAnd, TypeId(rightType), right, ShapedConst(Types.ElementOf(rightType)!, ShapeOfType(rightType), 31));
        var type = TypeId(result);
        if (op == IrOperator.ShiftLeft)
        {
            return Op(Spv.OpShiftLeftLogical, type, left, right);
        }

        return Op(IsUnsignedElement(leftType) ? Spv.OpShiftRightLogical : Spv.OpShiftRightArithmetic, type, left, right);
    }

    private uint Arithmetic(IrOperator op, uint left, IrType leftType, uint right, IrType rightType, IrType result, ConstValue? rightConstant)
    {
        var type = TypeId(result);
        if (op == IrOperator.Multiply)
        {
            switch (leftType, rightType)
            {
                case (MatrixType, ScalarType):
                    return Op(Spv.OpMatrixTimesScalar, type, left, right);
                case (ScalarType, MatrixType):
                    return Op(Spv.OpMatrixTimesScalar, type, right, left);
                case (MatrixType, VectorType):
                    return Op(Spv.OpMatrixTimesVector, type, left, right);
                case (VectorType, MatrixType):
                    return Op(Spv.OpVectorTimesMatrix, type, left, right);
                case (MatrixType, MatrixType):
                    return Op(Spv.OpMatrixTimesMatrix, type, left, right);
                case (VectorType, ScalarType) when IsFloatElement(result):
                    return Op(Spv.OpVectorTimesScalar, type, left, right);
                case (ScalarType, VectorType) when IsFloatElement(result):
                    return Op(Spv.OpVectorTimesScalar, type, right, left);
            }
        }

        if (result is MatrixType matrix)
        {
            // There is no matrix addition in SPIR-V: add the columns.
            var column = TypeId(matrix.ColumnType);
            var columns = new List<uint>();
            for (var c = 0; c < matrix.Columns; c++)
            {
                var a = Op(Spv.OpCompositeExtract, column, left, (uint)c);
                var b = Op(Spv.OpCompositeExtract, column, right, (uint)c);
                columns.Add(Op(op == IrOperator.Add ? Spv.OpFAdd : Spv.OpFSub, column, a, b));
            }

            return Op(Spv.OpCompositeConstruct, type, columns);
        }

        (left, right) = Coerce(left, leftType, right, rightType);
        var isFloat = IsFloatElement(result);
        var unsigned = IsUnsignedElement(result);
        switch (op)
        {
            case IrOperator.Add:
                return Op(isFloat ? Spv.OpFAdd : Spv.OpIAdd, type, left, right);
            case IrOperator.Subtract:
                return Op(isFloat ? Spv.OpFSub : Spv.OpISub, type, left, right);
            case IrOperator.Multiply:
                return Op(isFloat ? Spv.OpFMul : Spv.OpIMul, type, left, right);
            case IrOperator.Divide when isFloat:
                return Op(Spv.OpFDiv, type, left, right);
            case IrOperator.Remainder when isFloat:
                return Op(Spv.OpFRem, type, left, right);
            case IrOperator.Divide:
                right = IsSafeDivisor(rightConstant, unsigned) ? right : SafeDivisor(left, right, result);
                return Op(unsigned ? Spv.OpUDiv : Spv.OpSDiv, type, left, right);
            default:
                right = IsSafeDivisor(rightConstant, unsigned) ? right : SafeDivisor(left, right, result);
                return Op(unsigned ? Spv.OpUMod : Spv.OpSRem, type, left, right);
        }
    }

    /// <summary>
    /// The divisor of an integer division or remainder with WGSL's total semantics: a zero divisor, and for i32 the overflowing minimum / -1,
    /// become a divisor of one (so x / 0 is x and x % 0 is 0, as the specification says).
    /// </summary>
    private uint SafeDivisor(uint left, uint right, IrType type)
    {
        var element = Types.ElementOf(type)!;
        var shape = ShapeOfType(type);
        var boolType = BoolType(shape);
        var typeId = TypeId(type);
        var bad = Op(Spv.OpIEqual, boolType, right, ShapedConst(element, shape, 0));
        if (!IsUnsignedElement(type))
        {
            var overflow = Op(
                Spv.OpLogicalAnd,
                boolType,
                Op(Spv.OpIEqual, boolType, left, ShapedConst(element, shape, int.MinValue)),
                Op(Spv.OpIEqual, boolType, right, ShapedConst(element, shape, -1)));
            bad = Op(Spv.OpLogicalOr, boolType, bad, overflow);
        }

        return Op(Spv.OpSelect, typeId, bad, ShapedConst(element, shape, 1), right);
    }

    private uint ShortCircuit(IrBinary binary)
    {
        var isAnd = binary.Operator == IrOperator.LogicalAnd;
        var left = Value(binary.Left);
        if (IsPure(binary.Right))
        {
            return Op(isAnd ? Spv.OpLogicalAnd : Spv.OpLogicalOr, BoolId, left, Value(binary.Right));
        }

        var leftBlock = _block;
        var rightLabel = _m.NewId();
        var merge = _m.NewId();
        Emit(Spv.OpSelectionMerge, merge, 0u);
        if (isAnd)
        {
            BranchConditional(left, rightLabel, merge);
        }
        else
        {
            BranchConditional(left, merge, rightLabel);
        }

        Label(rightLabel);
        var right = Value(binary.Right);
        var rightBlock = _block;
        Branch(merge);
        Label(merge);
        return Op(Spv.OpPhi, BoolId, ConstBool(!isAnd), leftBlock, right, rightBlock);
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
