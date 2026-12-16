using System.Collections.Generic;
using System.Linq;

namespace DotNetGE.Shaders.Compiler;

internal sealed partial class SpirvEmitter
{
    // Image operand mask bits.
    private const uint OperandBias = 0x1;
    private const uint OperandLod = 0x2;
    private const uint OperandGrad = 0x4;
    private const uint OperandConstOffset = 0x8;
    private const uint OperandSample = 0x40;

    private static int Dimensions(TextureDimension dimension) => dimension switch
    {
        TextureDimension.D1 => 1,
        TextureDimension.D3 => 3,
        _ => 2,
    };

    private static bool IsArrayed(TextureDimension dimension) => dimension is TextureDimension.D2Array or TextureDimension.CubeArray;

    private uint TextureCall(IrBuiltinCall call)
    {
        switch (call.Name)
        {
            case "textureDimensions" or "textureNumLayers" or "textureNumLevels" or "textureNumSamples":
                return TextureQuery(call);
            case "textureLoad":
                return TextureLoad(call);
            case "textureStore":
                TextureStore(call);
                return 0;
            case "textureSampleBaseClampToEdge":
                Report(Diagnostics.UnsupportedBuiltin, call.Span, "'textureSampleBaseClampToEdge' (and texture_external) has no SPIR-V lowering in V1.");
                return Undef(call.Type);
        }

        return TextureSample(call);
    }

    private uint TextureQuery(IrBuiltinCall call)
    {
        var texture = (TextureType)call.Arguments[0].Type;
        var image = Value(call.Arguments[0]);
        _m.Capability(Spv.CapImageQuery);
        switch (call.Name)
        {
            case "textureNumLevels":
                return Op(Spv.OpImageQueryLevels, U32Id, image);
            case "textureNumSamples":
                return Op(Spv.OpImageQuerySamples, U32Id, image);
        }

        var dims = Dimensions(texture.Dimension);
        var arrayed = IsArrayed(texture.Dimension);
        var components = dims + (arrayed ? 1 : 0);
        var sizeType = components == 1 ? U32Id : TypeId(Types.Vec(components, ScalarType.U32));
        var multisampledOrStorage = texture.Kind is TextureKind.Multisampled or TextureKind.DepthMultisampled or TextureKind.Storage;
        var size = multisampledOrStorage
            ? Op(Spv.OpImageQuerySize, sizeType, image)
            : Op(Spv.OpImageQuerySizeLod, sizeType, image, call.Arguments.Count > 1 ? Value(call.Arguments[1]) : ConstU32(0));
        if (call.Name == "textureNumLayers")
        {
            return Op(Spv.OpCompositeExtract, U32Id, size, (uint)(components - 1));
        }

        if (!arrayed)
        {
            return size;
        }

        return Op(Spv.OpVectorShuffle, TypeId(call.Type), size, size, 0u, 1u);
    }

    /// <summary>The coordinate operand of an image instruction: the coordinates, with the array layer appended as the last component when there is one.</summary>
    private uint Coordinates(IrExpr coordinates, IrExpr? layer, ScalarType element)
    {
        var value = Value(coordinates);
        if (layer is null)
        {
            return value;
        }

        var layerValue = ConvertValue(Value(layer), layer.Type, element);
        var size = (coordinates.Type is VectorType vector ? vector.Size : 1) + 1;
        return Op(Spv.OpCompositeConstruct, TypeId(Types.Vec(size, element)), value, layerValue);
    }

    private uint TextureLoad(IrBuiltinCall call)
    {
        var args = call.Arguments;
        var texture = (TextureType)args[0].Type;
        if (texture.Kind == TextureKind.External)
        {
            Report(Diagnostics.UnsupportedBuiltin, call.Span, "texture_external has no SPIR-V lowering in V1.");
            return Undef(call.Type);
        }

        var image = Value(args[0]);
        var element = Types.ElementOf(args[1].Type)!;
        var arrayed = IsArrayed(texture.Dimension);
        var texel = Types.Vec(4, TexelType(texture));
        var texelId = TypeId(texel);
        uint result;
        switch (texture.Kind)
        {
            case TextureKind.Storage:
                result = Op(Spv.OpImageRead, texelId, image, Coordinates(args[1], arrayed ? args[2] : null, element));
                break;
            case TextureKind.Multisampled or TextureKind.DepthMultisampled:
                result = Op(Spv.OpImageFetch, texelId, image, Value(args[1]), OperandSample, Value(args[2]));
                break;
            default:
                result = Op(
                    Spv.OpImageFetch,
                    texelId,
                    image,
                    Coordinates(args[1], arrayed ? args[2] : null, element),
                    OperandLod,
                    Value(args[arrayed ? 3 : 2]));
                break;
        }

        return texture.Kind is TextureKind.Depth or TextureKind.DepthMultisampled ? Op(Spv.OpCompositeExtract, F32Id, result, 0u) : result;
    }

    private void TextureStore(IrBuiltinCall call)
    {
        var args = call.Arguments;
        var texture = (TextureType)args[0].Type;
        var image = Value(args[0]);
        var arrayed = IsArrayed(texture.Dimension);
        var element = Types.ElementOf(args[1].Type)!;
        var coordinates = Coordinates(args[1], arrayed ? args[2] : null, element);
        Emit(Spv.OpImageWrite, image, coordinates, Value(args[arrayed ? 3 : 2]));
    }

    private uint TextureSample(IrBuiltinCall call)
    {
        var args = call.Arguments;
        var name = call.Name;
        var first = name == "textureGather" && args[0].Type is ScalarType ? 1 : 0;
        var texture = (TextureType)args[first].Type;
        var arrayed = IsArrayed(texture.Dimension);
        var image = Value(args[first]);
        var sampler = Value(args[first + 1]);
        var sampled = Op(Spv.OpSampledImage, SampledImageTypeId(ImageTypeId(texture)), image, sampler);
        var coordinates = Coordinates(args[first + 2], arrayed ? args[first + 3] : null, ScalarType.F32);
        var next = first + 3 + (arrayed ? 1 : 0);
        var isDepth = texture.Kind == TextureKind.Depth;
        var vec4 = TypeId(Types.Vec(4, ScalarType.F32));

        // What follows the coordinates, by builtin: the extra arguments of the family, then an optional constant offset.
        var extras = name switch
        {
            "textureSampleBias" or "textureSampleCompare" or "textureSampleCompareLevel" or "textureSampleLevel" or "textureGatherCompare" => 1,
            "textureSampleGrad" => 2,
            _ => 0,
        };
        var offset = args.Count > next + extras ? args[next + extras] : null;
        var offsetOperands = new List<uint>();
        var offsetMask = 0u;
        if (offset is { Constant: { IsOpaque: false } offsetValue })
        {
            offsetMask = OperandConstOffset;
            offsetOperands.Add(Constant(offsetValue, offset.Type));
        }

        // Sampled image and coordinates, the leading operands of the instruction (a depth reference, a gather component), then the image operand
        // mask with its operands in mask-bit order: the family's own (bias, lod, gradients) and the constant offset.
        uint Instruction(int op, uint resultType, uint[] leading, uint mask = 0, params uint[] maskOperands)
        {
            var operands = new List<uint> { sampled, coordinates };
            operands.AddRange(leading);
            var total = mask | offsetMask;
            if (total != 0)
            {
                operands.Add(total);
                operands.AddRange(maskOperands);
                operands.AddRange(offsetOperands);
            }

            return Op(op, resultType, operands);
        }

        switch (name)
        {
            case "textureSample":
                {
                    var result = Instruction(Spv.OpImageSampleImplicitLod, vec4, []);
                    return isDepth ? Op(Spv.OpCompositeExtract, F32Id, result, 0u) : result;
                }

            case "textureSampleBias":
                return Instruction(Spv.OpImageSampleImplicitLod, vec4, [], OperandBias, Value(args[next]));
            case "textureSampleLevel":
                {
                    var level = ConvertValue(Value(args[next]), args[next].Type, ScalarType.F32);
                    var result = Instruction(Spv.OpImageSampleExplicitLod, vec4, [], OperandLod, level);
                    return isDepth ? Op(Spv.OpCompositeExtract, F32Id, result, 0u) : result;
                }

            case "textureSampleGrad":
                return Instruction(Spv.OpImageSampleExplicitLod, vec4, [], OperandGrad, Value(args[next]), Value(args[next + 1]));
            case "textureSampleCompare":
                return Instruction(Spv.OpImageSampleDrefImplicitLod, F32Id, [Value(args[next])]);
            case "textureSampleCompareLevel":
                return Instruction(Spv.OpImageSampleDrefExplicitLod, F32Id, [Value(args[next])], OperandLod, ConstF32(0f));
            case "textureGatherCompare":
                return Instruction(Spv.OpImageDrefGather, vec4, [Value(args[next])]);
            default:
                {
                    // textureGather: the component is a constant (0 for a depth texture, which has none).
                    var component = first == 1 ? ConstU32((uint)AsLong(args[0].Constant!)) : ConstU32(0);
                    return Instruction(Spv.OpImageGather, TypeId(call.Type), [component]);
                }
        }
    }
}
