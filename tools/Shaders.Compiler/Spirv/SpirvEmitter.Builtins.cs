using System;
using System.Collections.Generic;
using System.Linq;

namespace DotNetGE.Shaders.Compiler;

internal sealed partial class SpirvEmitter
{
    /// <summary>Builtins that map one-to-one to a GLSL.std.450 instruction on floats.</summary>
    private static readonly Dictionary<string, int> s_floatInstructions = new(StringComparer.Ordinal)
    {
        ["acos"] = Spv.GlslAcos,
        ["acosh"] = Spv.GlslAcosh,
        ["asin"] = Spv.GlslAsin,
        ["asinh"] = Spv.GlslAsinh,
        ["atan"] = Spv.GlslAtan,
        ["atanh"] = Spv.GlslAtanh,
        ["atan2"] = Spv.GlslAtan2,
        ["ceil"] = Spv.GlslCeil,
        ["cos"] = Spv.GlslCos,
        ["cosh"] = Spv.GlslCosh,
        ["degrees"] = Spv.GlslDegrees,
        ["exp"] = Spv.GlslExp,
        ["exp2"] = Spv.GlslExp2,
        ["floor"] = Spv.GlslFloor,
        ["fract"] = Spv.GlslFract,
        ["inverseSqrt"] = Spv.GlslInverseSqrt,
        ["log"] = Spv.GlslLog,
        ["log2"] = Spv.GlslLog2,
        ["radians"] = Spv.GlslRadians,
        ["round"] = Spv.GlslRoundEven,
        ["sin"] = Spv.GlslSin,
        ["sinh"] = Spv.GlslSinh,
        ["sqrt"] = Spv.GlslSqrt,
        ["tan"] = Spv.GlslTan,
        ["tanh"] = Spv.GlslTanh,
        ["trunc"] = Spv.GlslTrunc,
        ["pow"] = Spv.GlslPow,
        ["step"] = Spv.GlslStep,
        ["fma"] = Spv.GlslFma,
        ["smoothstep"] = Spv.GlslSmoothStep,
        ["cross"] = Spv.GlslCross,
        ["length"] = Spv.GlslLength,
        ["distance"] = Spv.GlslDistance,
        ["normalize"] = Spv.GlslNormalize,
        ["reflect"] = Spv.GlslReflect,
        ["refract"] = Spv.GlslRefract,
        ["faceForward"] = Spv.GlslFaceForward,
        ["determinant"] = Spv.GlslDeterminant,
        ["pack4x8snorm"] = Spv.GlslPackSnorm4x8,
        ["pack4x8unorm"] = Spv.GlslPackUnorm4x8,
        ["pack2x16snorm"] = Spv.GlslPackSnorm2x16,
        ["pack2x16unorm"] = Spv.GlslPackUnorm2x16,
        ["pack2x16float"] = Spv.GlslPackHalf2x16,
        ["unpack4x8snorm"] = Spv.GlslUnpackSnorm4x8,
        ["unpack4x8unorm"] = Spv.GlslUnpackUnorm4x8,
        ["unpack2x16snorm"] = Spv.GlslUnpackSnorm2x16,
        ["unpack2x16unorm"] = Spv.GlslUnpackUnorm2x16,
        ["unpack2x16float"] = Spv.GlslUnpackHalf2x16,
    };

    private static readonly Dictionary<string, int> s_derivatives = new(StringComparer.Ordinal)
    {
        ["dpdx"] = Spv.OpDPdx,
        ["dpdy"] = Spv.OpDPdy,
        ["fwidth"] = Spv.OpFwidth,
        ["dpdxCoarse"] = Spv.OpDPdxCoarse,
        ["dpdyCoarse"] = Spv.OpDPdyCoarse,
        ["fwidthCoarse"] = Spv.OpFwidthCoarse,
        ["dpdxFine"] = Spv.OpDPdxFine,
        ["dpdyFine"] = Spv.OpDPdyFine,
        ["fwidthFine"] = Spv.OpFwidthFine,
    };

    private uint BuiltinCall(IrBuiltinCall call)
    {
        var name = call.Name;
        if (name is "workgroupBarrier" or "storageBarrier" or "textureBarrier")
        {
            Barrier(name);
            return 0;
        }

        if (name.StartsWith("texture", StringComparison.Ordinal))
        {
            return TextureCall(call);
        }

        if (name.StartsWith("atomic", StringComparison.Ordinal))
        {
            return AtomicCall(call);
        }

        var type = TypeId(call.Type);
        var arguments = call.Arguments;
        if (s_derivatives.TryGetValue(name, out var derivative))
        {
            if (name.Contains("Coarse", StringComparison.Ordinal) || name.Contains("Fine", StringComparison.Ordinal))
            {
                _m.Capability(Spv.CapDerivativeControl);
            }

            return Op(derivative, type, Value(arguments[0]));
        }

        if (s_floatInstructions.TryGetValue(name, out var instruction))
        {
            return Glsl(instruction, type, arguments.Select(Value).ToArray());
        }

        switch (name)
        {
            case "abs":
                {
                    var value = Value(arguments[0]);
                    return IsFloatElement(call.Type) ? Glsl(Spv.GlslFAbs, type, value) : IsUnsignedElement(call.Type) ? value : Glsl(Spv.GlslSAbs, type, value);
                }

            case "sign":
                return Glsl(IsFloatElement(call.Type) ? Spv.GlslFSign : Spv.GlslSSign, type, Value(arguments[0]));
            case "saturate":
                {
                    var shape = ShapeOfType(call.Type);
                    return Glsl(Spv.GlslFClamp, type, Value(arguments[0]), ShapedFloat(shape, 0f), ShapedFloat(shape, 1f));
                }

            case "min" or "max":
                {
                    var maximum = name == "max";
                    var inst = IsFloatElement(call.Type)
                        ? (maximum ? Spv.GlslFMax : Spv.GlslFMin)
                        : IsUnsignedElement(call.Type) ? (maximum ? Spv.GlslUMax : Spv.GlslUMin) : (maximum ? Spv.GlslSMax : Spv.GlslSMin);
                    return Glsl(inst, type, Value(arguments[0]), Value(arguments[1]));
                }

            case "clamp":
                {
                    var inst = IsFloatElement(call.Type) ? Spv.GlslFClamp : IsUnsignedElement(call.Type) ? Spv.GlslUClamp : Spv.GlslSClamp;
                    return Glsl(inst, type, Value(arguments[0]), Value(arguments[1]), Value(arguments[2]));
                }

            case "mix":
                {
                    var factor = Value(arguments[2]);
                    if (arguments[2].Type is ScalarType scalar && call.Type is VectorType vector)
                    {
                        factor = Broadcast(factor, scalar, vector.Size);
                    }

                    return Glsl(Spv.GlslFMix, type, Value(arguments[0]), Value(arguments[1]), factor);
                }

            case "ldexp":
                return Glsl(Spv.GlslLdexp, type, Value(arguments[0]), Value(arguments[1]));
            case "dot":
                return Dot(call, Value(arguments[0]), Value(arguments[1]));
            case "all" or "any":
                {
                    var value = Value(arguments[0]);
                    return arguments[0].Type is ScalarType ? value : Op(name == "all" ? Spv.OpAll : Spv.OpAny, BoolId, value);
                }

            case "select":
                {
                    var condition = Value(arguments[2]);
                    if (arguments[2].Type is ScalarType && call.Type is VectorType selected)
                    {
                        condition = Broadcast(condition, ScalarType.Bool, selected.Size);
                    }

                    return Op(Spv.OpSelect, type, condition, Value(arguments[1]), Value(arguments[0]));
                }

            case "countOneBits":
                return Op(Spv.OpBitCount, type, Value(arguments[0]));
            case "reverseBits":
                return Op(Spv.OpBitReverse, type, Value(arguments[0]));
            case "firstLeadingBit":
                return Glsl(IsUnsignedElement(call.Type) ? Spv.GlslFindUMsb : Spv.GlslFindSMsb, type, Value(arguments[0]));
            case "firstTrailingBit":
                return Glsl(Spv.GlslFindILsb, type, Value(arguments[0]));
            case "countLeadingZeros":
                return CountLeadingZeros(call, Value(arguments[0]));
            case "countTrailingZeros":
                {
                    var value = Value(arguments[0]);
                    var shape = ShapeOfType(call.Type);
                    var element = Types.ElementOf(call.Type)!;
                    var lowest = Glsl(Spv.GlslFindILsb, type, value);
                    var isZero = Op(Spv.OpIEqual, BoolType(shape), value, ShapedConst(element, shape, 0));
                    return Op(Spv.OpSelect, type, isZero, ShapedConst(element, shape, 32), lowest);
                }

            case "extractBits":
                {
                    var (offset, count) = ClampBitField(Value(arguments[1]), Value(arguments[2]));
                    return Op(IsUnsignedElement(call.Type) ? Spv.OpBitFieldUExtract : Spv.OpBitFieldSExtract, type, Value(arguments[0]), offset, count);
                }

            case "insertBits":
                {
                    var (offset, count) = ClampBitField(Value(arguments[2]), Value(arguments[3]));
                    return Op(Spv.OpBitFieldInsert, type, Value(arguments[0]), Value(arguments[1]), offset, count);
                }

            case "quantizeToF16":
                return Op(Spv.OpQuantizeToF16, type, Value(arguments[0]));
            case "transpose":
                return Op(Spv.OpTranspose, type, Value(arguments[0]));
            case "frexp":
                return Glsl(Spv.GlslFrexpStruct, type, Value(arguments[0]));
            case "modf":
                return Glsl(Spv.GlslModfStruct, type, Value(arguments[0]));
            case "arrayLength":
                return ArrayLength(call);
            case "workgroupUniformLoad":
                {
                    Barrier("workgroupBarrier");
                    var loaded = LoadPlace(PointerPlace(arguments[0]));
                    Barrier("workgroupBarrier");
                    return loaded;
                }

            default:
                Report(Diagnostics.UnsupportedBuiltin, call.Span, $"The builtin '{name}' has no SPIR-V lowering in V1.");
                return call.Type is VoidType ? 0 : Undef(call.Type);
        }
    }

    private void Barrier(string name)
    {
        var (memoryScope, semantics) = name switch
        {
            "workgroupBarrier" => (Spv.ScopeWorkgroup, Spv.SemAcquireRelease | Spv.SemWorkgroupMemory),
            "storageBarrier" => (Spv.ScopeDevice, Spv.SemAcquireRelease | Spv.SemUniformMemory),
            _ => (Spv.ScopeDevice, Spv.SemAcquireRelease | Spv.SemImageMemory),
        };
        Emit(Spv.OpControlBarrier, ConstU32(Spv.ScopeWorkgroup), ConstU32((uint)memoryScope), ConstU32((uint)semantics));
    }

    private uint Dot(IrBuiltinCall call, uint left, uint right)
    {
        var vector = (VectorType)call.Arguments[0].Type;
        var scalar = TypeId(call.Type);
        if (IsFloatElement(call.Type))
        {
            return Op(Spv.OpDot, scalar, left, right);
        }

        // OpDot is for floats only: an integer dot product is the sum of the component products.
        uint sum = 0;
        for (var i = 0; i < vector.Size; i++)
        {
            var a = Op(Spv.OpCompositeExtract, scalar, left, (uint)i);
            var b = Op(Spv.OpCompositeExtract, scalar, right, (uint)i);
            var product = Op(Spv.OpIMul, scalar, a, b);
            sum = i == 0 ? product : Op(Spv.OpIAdd, scalar, sum, product);
        }

        return sum;
    }

    private uint CountLeadingZeros(IrBuiltinCall call, uint value)
    {
        var shape = ShapeOfType(call.Type);
        var unsignedType = Types.Shaped(ScalarType.U32, shape);
        var unsignedId = TypeId(unsignedType);
        var signed = !IsUnsignedElement(call.Type);
        var bits = signed ? Op(Spv.OpBitcast, unsignedId, value) : value;
        var highest = Glsl(Spv.GlslFindUMsb, unsignedId, bits);
        var count = Op(Spv.OpISub, unsignedId, ShapedConst(ScalarType.U32, shape, 31), highest);
        return signed ? Op(Spv.OpBitcast, TypeId(call.Type), count) : count;
    }

    /// <summary>The offset and count of a bit field clamped as WGSL does (offset to 32, count to what remains), SPIR-V leaving a larger field undefined.</summary>
    private (uint Offset, uint Count) ClampBitField(uint offset, uint count)
    {
        var thirtyTwo = ConstU32(32);
        var clampedOffset = Glsl(Spv.GlslUMin, U32Id, offset, thirtyTwo);
        var remaining = Op(Spv.OpISub, U32Id, thirtyTwo, clampedOffset);
        return (clampedOffset, Glsl(Spv.GlslUMin, U32Id, count, remaining));
    }

    private uint ArrayLength(IrBuiltinCall call)
    {
        var place = PointerPlace(call.Arguments[0]);
        if (place.Indexes.Count == 0 || place.Indexes[^1].Constant is not { } member)
        {
            Unsupported(call.Span, "arrayLength of this pointer has no SPIR-V lowering: it needs a runtime-sized array that is a storage buffer or its last member.");
            return ConstU32(0);
        }

        // OpArrayLength takes the struct that ends in the array and the index of that member: the place without its last step.
        var parent = new Place(place.Base, place.Class, place.Store, place.Indexes.Take(place.Indexes.Count - 1).ToList());
        var container = Materialize(parent);
        return Op(Spv.OpArrayLength, U32Id, container, (uint)member);
    }

    private uint AtomicCall(IrBuiltinCall call)
    {
        var name = call.Name;
        if (name is "atomicStoreMax" or "atomicStoreMin")
        {
            Report(Diagnostics.UnsupportedBuiltin, call.Span, $"'{name}' (the atomic_vec2u_min_max extension) has no SPIR-V lowering in V1.");
            return 0;
        }

        var place = PointerPlace(call.Arguments[0]);
        if (place.Store is not AtomicType { Element: ScalarType element } atomic)
        {
            Report(Diagnostics.UnsupportedType, call.Span, "Atomic operations on vectors have no SPIR-V lowering in V1.");
            return call.Type is VoidType ? 0 : Undef(call.Type);
        }

        var pointer = Materialize(place);
        var scope = ConstU32((uint)(place.Class == Spv.ClassWorkgroup ? Spv.ScopeWorkgroup : Spv.ScopeDevice));
        var semantics = ConstU32(0);
        var type = TypeId(atomic);
        var unsigned = element.Kind == ScalarKind.U32;
        switch (name)
        {
            case "atomicLoad":
                return Op(Spv.OpAtomicLoad, type, pointer, scope, semantics);
            case "atomicStore":
                Emit(Spv.OpAtomicStore, pointer, scope, semantics, Value(call.Arguments[1]));
                return 0;
            case "atomicCompareExchangeWeak":
                {
                    var comparator = Value(call.Arguments[1]);
                    var value = Value(call.Arguments[2]);
                    var old = Op(Spv.OpAtomicCompareExchange, type, pointer, scope, semantics, semantics, value, comparator);
                    var exchanged = Op(Spv.OpIEqual, BoolId, old, comparator);
                    return Op(Spv.OpCompositeConstruct, TypeId(call.Type), old, exchanged);
                }

            default:
                {
                    var operation = name switch
                    {
                        "atomicAdd" => Spv.OpAtomicIAdd,
                        "atomicSub" => Spv.OpAtomicISub,
                        "atomicMax" => unsigned ? Spv.OpAtomicUMax : Spv.OpAtomicSMax,
                        "atomicMin" => unsigned ? Spv.OpAtomicUMin : Spv.OpAtomicSMin,
                        "atomicAnd" => Spv.OpAtomicAnd,
                        "atomicOr" => Spv.OpAtomicOr,
                        "atomicXor" => Spv.OpAtomicXor,
                        _ => Spv.OpAtomicExchange,
                    };
                    return Op(operation, type, pointer, scope, semantics, Value(call.Arguments[1]));
                }
        }
    }
}
