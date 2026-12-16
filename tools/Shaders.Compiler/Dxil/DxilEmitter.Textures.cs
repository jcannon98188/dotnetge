using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Shaders.Compiler.Dxil;

namespace DotNetGE.Shaders.Compiler;

internal sealed partial class DxilEmitter
{
    private static bool IsArrayed(TextureDimension dimension) => dimension is TextureDimension.D2Array or TextureDimension.CubeArray;

    private static int Coordinates(TextureDimension dimension) => dimension switch
    {
        TextureDimension.D1 => 1,
        TextureDimension.D2 => 2,
        TextureDimension.D2Array => 3,
        TextureDimension.D3 => 3,
        TextureDimension.Cube => 3,
        _ => 4,
    };

    private static ScalarKind TexelKind(TextureType texture) =>
        texture.Kind is TextureKind.Depth or TextureKind.DepthMultisampled ? ScalarKind.F32 : Norm(texture.SampledType!.Kind);

    private LlvmValue[] Pad(IEnumerable<LlvmValue> values, int count, LlvmValue filler)
    {
        var result = values.ToList();
        while (result.Count < count)
        {
            result.Add(filler);
        }

        return [.. result];
    }

    /// <summary>The coordinate operands (padded to <paramref name="count"/> with undef); the array layer is appended after the coordinates.</summary>
    private LlvmValue[] CoordinateValues(IrExpr coordinates, IrExpr? layer, bool asFloat, int count)
    {
        var values = Eval(coordinates).ToList();
        if (layer is not null)
        {
            var index = Eval(layer)[0];
            values.Add(asFloat ? ConvertScalar(index, KindOf(layer.Type), ScalarKind.F32) : index);
        }

        return Pad(values, count, asFloat ? UndefF32 : UndefI32);
    }

    private LlvmValue[] OffsetValues(IrExpr? offset)
    {
        if (offset is { Constant: { IsOpaque: false } value })
        {
            var parts = Const(value, offset.Type);
            return Pad(parts, 3, UndefI32);
        }

        return [UndefI32, UndefI32, UndefI32];
    }

    private LlvmValue[] TextureCall(IrBuiltinCall call)
    {
        switch (call.Name)
        {
            case "textureDimensions" or "textureNumLayers" or "textureNumLevels" or "textureNumSamples":
                return TextureQuery(call);
            case "textureLoad":
                return TextureLoad(call);
            case "textureStore":
                TextureStore(call);
                return [];
            case "textureSample" or "textureSampleBias" or "textureSampleLevel" or "textureSampleGrad" or "textureSampleCompare" or "textureSampleCompareLevel":
                return TextureSample(call);
            default:
                throw Fail(Diagnostics.UnsupportedBuiltin, call.Span, $"The builtin '{call.Name}' has no DXIL lowering in V1.");
        }
    }

    private LlvmValue[] Components(LlvmValue result, ScalarKind kind, int count) =>
        [.. Enumerable.Range(0, count).Select(i => ExtractValue(result, i, Machine(kind == ScalarKind.F32 ? ScalarKind.F32 : ScalarKind.I32)))];

    private LlvmValue[] TextureQuery(IrBuiltinCall call)
    {
        var args = call.Arguments;
        var texture = (TextureType)Types.Concretize(args[0].Type);
        var (_, handle) = HandleOf(args[0]);
        var dimensions = ResultType("dx.types.Dimensions", _i32, 4, false);
        var multisampledOrStorage = texture.Kind is TextureKind.Multisampled or TextureKind.DepthMultisampled or TextureKind.Storage;
        var level = multisampledOrStorage ? UndefI32 : args.Count > 1 ? Eval(args[1])[0] : CI(0);
        var result = DxOp("getDimensions", string.Empty, dimensions, Reads, 72, handle, level);
        LlvmValue Part(int index) => ExtractValue(result, index, _i32);
        switch (call.Name)
        {
            case "textureNumLevels" or "textureNumSamples":
                return [Part(3)];
            case "textureNumLayers":
                return [Part(2)];
        }

        var count = texture.Dimension switch
        {
            TextureDimension.D1 => 1,
            TextureDimension.D3 => 3,
            _ => 2,
        };
        return [.. Enumerable.Range(0, count).Select(Part)];
    }

    private LlvmValue[] TextureLoad(IrBuiltinCall call)
    {
        var args = call.Arguments;
        var texture = (TextureType)Types.Concretize(args[0].Type);
        if (texture.Kind is TextureKind.External or TextureKind.Storage)
        {
            throw Fail(Diagnostics.UnsupportedBuiltin, call.Span, "Loading from a storage texture or texture_external has no DXIL lowering in V1 (typed UAV loads need shader model 6.3 features).");
        }

        var (_, handle) = HandleOf(args[0]);
        var arrayed = IsArrayed(texture.Dimension);
        var multisampled = texture.Kind is TextureKind.Multisampled or TextureKind.DepthMultisampled;
        var coordinates = CoordinateValues(args[1], arrayed ? args[2] : null, asFloat: false, 3);
        var level = Eval(args[arrayed ? 3 : 2])[0];
        var kind = TexelKind(texture);
        var overload = Overload(kind);
        var texel = DxOp(
            "textureLoad",
            overload,
            ResRet(kind),
            Reads,
            66,
            [handle, level, .. coordinates, UndefI32, UndefI32, UndefI32]);
        _ = multisampled;
        var all = Components(texel, kind, 4);
        return texture.Kind is TextureKind.Depth or TextureKind.DepthMultisampled ? [all[0]] : all;
    }

    private void TextureStore(IrBuiltinCall call)
    {
        var args = call.Arguments;
        var texture = (TextureType)Types.Concretize(args[0].Type);
        var (_, handle) = HandleOf(args[0]);
        var arrayed = IsArrayed(texture.Dimension);
        var coordinates = CoordinateValues(args[1], arrayed ? args[2] : null, asFloat: false, 3);
        var value = Eval(args[arrayed ? 3 : 2]);
        var kind = KindOf(args[arrayed ? 3 : 2].Type);
        DxOp("textureStore", Overload(kind), _void, Effect, 67, [handle, .. coordinates, .. value, C8(15)]);
    }

    private LlvmValue[] TextureSample(IrBuiltinCall call)
    {
        var args = call.Arguments;
        var texture = (TextureType)Types.Concretize(args[0].Type);
        var (_, handle) = HandleOf(args[0]);
        var (_, sampler) = HandleOf(args[1]);
        var arrayed = IsArrayed(texture.Dimension);
        var coordinates = CoordinateValues(args[2], arrayed ? args[3] : null, asFloat: true, 4);
        var next = 3 + (arrayed ? 1 : 0);
        var extras = call.Name switch
        {
            "textureSampleBias" or "textureSampleCompare" or "textureSampleCompareLevel" or "textureSampleLevel" => 1,
            "textureSampleGrad" => 2,
            _ => 0,
        };
        var offsets = OffsetValues(args.Count > next + extras ? args[next + extras] : null);
        LlvmValue[] head = [handle, sampler, .. coordinates, .. offsets];
        LlvmInst result;
        switch (call.Name)
        {
            case "textureSample":
                result = DxOp("sample", "f32", ResRet(ScalarKind.F32), Reads, 60, [.. head, UndefF32]);
                break;
            case "textureSampleBias":
                result = DxOp("sampleBias", "f32", ResRet(ScalarKind.F32), Reads, 61, [.. head, Eval(args[next])[0], UndefF32]);
                break;
            case "textureSampleLevel":
                var lod = Eval(args[next])[0];
                result = DxOp(
                    "sampleLevel",
                    "f32",
                    ResRet(ScalarKind.F32),
                    Reads,
                    62,
                    [.. head, lod.Type.Kind == LlvmKind.Float ? lod : ConvertScalar(lod, KindOf(args[next].Type), ScalarKind.F32)]);
                break;
            case "textureSampleGrad":
                result = DxOp(
                    "sampleGrad",
                    "f32",
                    ResRet(ScalarKind.F32),
                    Reads,
                    63,
                    [.. head, .. Pad(Eval(args[next]), 3, UndefF32), .. Pad(Eval(args[next + 1]), 3, UndefF32), UndefF32]);
                break;
            case "textureSampleCompare":
                result = DxOp("sampleCmp", "f32", ResRet(ScalarKind.F32), Reads, 64, [.. head, Eval(args[next])[0], UndefF32]);
                return [ExtractValue(result, 0, _f32)];
            default:
                result = DxOp("sampleCmpLevelZero", "f32", ResRet(ScalarKind.F32), Reads, 65, [.. head, Eval(args[next])[0]]);
                return [ExtractValue(result, 0, _f32)];
        }

        var all = Components(result, ScalarKind.F32, 4);
        return texture.Kind == TextureKind.Depth ? [all[0]] : all;
    }
}
