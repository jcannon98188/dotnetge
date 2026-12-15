using System;
using System.Collections.Generic;
using System.Linq;

namespace DotNetGE.Shaders.Compiler;

internal sealed partial class Checker
{
    private static bool IsArrayDimension(TextureDimension d) => d is TextureDimension.D2Array or TextureDimension.CubeArray;

    /// <summary>The number of integer coordinates of a texel: 1, 2 or 3.</summary>
    private static int TexelSize(TextureDimension d) => d switch
    {
        TextureDimension.D1 => 1,
        TextureDimension.D3 => 3,
        _ => 2,
    };

    /// <summary>The number of float sampling coordinates: 1, 2 or 3.</summary>
    private static int SampleSize(TextureDimension d) => d switch
    {
        TextureDimension.D1 => 1,
        TextureDimension.D2 or TextureDimension.D2Array => 2,
        _ => 3,
    };

    private static ScalarType FormatChannel(string? format) => format switch
    {
        not null when format.EndsWith("uint", StringComparison.Ordinal) => ScalarType.U32,
        not null when format.EndsWith("sint", StringComparison.Ordinal) => ScalarType.I32,
        _ => ScalarType.F32,
    };

    private IrExpr? CheckTextureBuiltin(CallExpr call, string name, List<IrExpr> args)
    {
        var span = call.Span;
        var converted = new List<IrExpr>();
        var index = 0;
        string? problem = null;
        var reported = false;
        IrType returnType = VoidType.Instance;

        bool Missing(string what)
        {
            problem = $"missing {what}";
            return false;
        }

        bool Take(IrType expected, string what)
        {
            if (index >= args.Count)
            {
                return Missing(what);
            }

            if (Types.ConversionRank(args[index].Type, expected) is null)
            {
                problem = $"{what} must be '{expected}' but is '{args[index].Type}'";
                return false;
            }

            var c = ConvertTo(args[index], expected, args[index].Span, what);
            if (c is null)
            {
                reported = true;
                return false;
            }

            converted.Add(c);
            index++;
            return true;
        }

        bool TakeInt(int size, string what)
        {
            if (index >= args.Count)
            {
                return Missing(what);
            }

            var arg = args[index];
            var element = Types.ElementOf(arg.Type);
            if (arg.Type is MatrixType || element is null || !element.IsInteger || Types.ShapeOf(arg.Type) != size)
            {
                problem = $"{what} must be {(size == 0 ? "an i32 or u32" : $"a vec{size} of i32 or u32")} but is '{arg.Type}'";
                return false;
            }

            var c = element.IsAbstract ? ConvertTo(arg, Types.Shaped(ScalarType.I32, size), arg.Span, what) : arg;
            if (c is null)
            {
                reported = true;
                return false;
            }

            converted.Add(c);
            index++;
            return true;
        }

        bool TakeTexture(out TextureType texture)
        {
            texture = null!;
            if (index >= args.Count || args[index].Type is not TextureType t)
            {
                problem = "the texture argument is not a texture";
                return false;
            }

            texture = t;
            converted.Add(args[index]);
            index++;
            return true;
        }

        bool TakeSampler(bool comparison)
        {
            if (index >= args.Count || args[index].Type is not SamplerType s || s.Comparison != comparison)
            {
                problem = comparison ? "expected a sampler_comparison" : "expected a sampler";
                return false;
            }

            converted.Add(args[index]);
            index++;
            return true;
        }

        bool TakeOffset(TextureDimension d)
        {
            if (index >= args.Count)
            {
                return true;
            }

            if (d is not (TextureDimension.D2 or TextureDimension.D2Array or TextureDimension.D3))
            {
                problem = "this texture dimension takes no offset";
                return false;
            }

            var size = d == TextureDimension.D3 ? 3 : 2;
            if (!Take(Types.Vec(size, ScalarType.I32), "offset"))
            {
                return false;
            }

            var offset = converted[^1];
            if (offset.Constant is null)
            {
                Err(Diagnostics.NotConstant, offset.Span, "The offset of a texture builtin must be a constant expression.");
                reported = true;
                return false;
            }

            if (!offset.Constant.IsOpaque && offset.Constant.Elements!.Any(e => e.Int is < -8 or > 7))
            {
                Err(Diagnostics.ValueOutOfRange, offset.Span, "The components of a texture offset must be between -8 and 7.");
                reported = true;
                return false;
            }

            return true;
        }

        bool Run()
        {
            if (name == "textureGather" && args.Count > 0 && args[0].Type is ScalarType)
            {
                if (!TakeInt(0, "component"))
                {
                    return false;
                }

                if (converted[0].Constant is null)
                {
                    Err(Diagnostics.NotConstant, converted[0].Span, "The component of textureGather must be a constant expression.");
                    reported = true;
                    return false;
                }

                if (converted[0].Constant is { IsOpaque: false } component && component.Int is < 0 or > 3)
                {
                    Err(Diagnostics.ValueOutOfRange, converted[0].Span, "The component of textureGather must be between 0 and 3.");
                    reported = true;
                    return false;
                }
            }

            if (!TakeTexture(out var t))
            {
                return false;
            }

            var d = t.Dimension;
            var hasArray = IsArrayDimension(d);
            var sampled = t.SampledType;
            switch (name)
            {
                case "textureDimensions":
                    {
                        var canLevel = t.Kind is TextureKind.Sampled or TextureKind.Depth;
                        if (index < args.Count)
                        {
                            if (!canLevel || !TakeInt(0, "level"))
                            {
                                problem ??= "this texture has no mip levels";
                                return false;
                            }
                        }

                        returnType = d == TextureDimension.D1 ? ScalarType.U32 : Types.Vec(d == TextureDimension.D3 ? 3 : 2, ScalarType.U32);
                        return true;
                    }

                case "textureNumLayers":
                    returnType = ScalarType.U32;
                    if (!hasArray || t.Kind is TextureKind.Multisampled or TextureKind.DepthMultisampled or TextureKind.External)
                    {
                        problem = "the texture is not an array texture";
                        return false;
                    }

                    return true;
                case "textureNumLevels":
                    returnType = ScalarType.U32;
                    if (t.Kind is not (TextureKind.Sampled or TextureKind.Depth))
                    {
                        problem = "the texture has no mip levels";
                        return false;
                    }

                    return true;
                case "textureNumSamples":
                    returnType = ScalarType.U32;
                    if (t.Kind is not (TextureKind.Multisampled or TextureKind.DepthMultisampled))
                    {
                        problem = "the texture is not multisampled";
                        return false;
                    }

                    return true;
                case "textureLoad":
                    {
                        if (d is TextureDimension.Cube or TextureDimension.CubeArray)
                        {
                            problem = "cube textures cannot be loaded";
                            return false;
                        }

                        if (!TakeInt(t.Kind == TextureKind.External ? 2 : TexelSize(d) == 1 ? 0 : TexelSize(d), "coordinates"))
                        {
                            return false;
                        }

                        switch (t.Kind)
                        {
                            case TextureKind.External:
                                returnType = Types.Vec(4, ScalarType.F32);
                                return true;
                            case TextureKind.Storage:
                                if (t.Access == AccessMode.Write)
                                {
                                    problem = "the storage texture is write-only";
                                    return false;
                                }

                                if (hasArray && !TakeInt(0, "array index"))
                                {
                                    return false;
                                }

                                returnType = Types.Vec(4, FormatChannel(t.Format));
                                return true;
                            case TextureKind.Multisampled:
                            case TextureKind.DepthMultisampled:
                                if (!TakeInt(0, "sample index"))
                                {
                                    return false;
                                }

                                returnType = t.Kind == TextureKind.Multisampled ? Types.Vec(4, sampled!) : ScalarType.F32;
                                return true;
                            default:
                                if (hasArray && !TakeInt(0, "array index"))
                                {
                                    return false;
                                }

                                if (!TakeInt(0, "level"))
                                {
                                    return false;
                                }

                                returnType = t.Kind == TextureKind.Depth ? ScalarType.F32 : Types.Vec(4, sampled!);
                                return true;
                        }
                    }

                case "textureStore":
                    {
                        if (t.Kind != TextureKind.Storage || t.Access == AccessMode.Read)
                        {
                            problem = "textureStore needs a writable storage texture";
                            return false;
                        }

                        if (!TakeInt(TexelSize(d) == 1 ? 0 : TexelSize(d), "coordinates") || (hasArray && !TakeInt(0, "array index")))
                        {
                            return false;
                        }

                        return Take(Types.Vec(4, FormatChannel(t.Format)), "value");
                    }

                case "textureSampleBaseClampToEdge":
                    {
                        if (!(t.Kind == TextureKind.External || (t is { Kind: TextureKind.Sampled, Dimension: TextureDimension.D2 } && sampled!.Kind == ScalarKind.F32)))
                        {
                            problem = "needs a texture_2d<f32> or texture_external";
                            return false;
                        }

                        returnType = Types.Vec(4, ScalarType.F32);
                        return TakeSampler(false) && Take(Types.Vec(2, ScalarType.F32), "coordinates");
                    }
            }

            // sampling family
            var isDepth = t.Kind == TextureKind.Depth;
            var isFloatSampled = t.Kind == TextureKind.Sampled && sampled!.Kind == ScalarKind.F32;
            var comparison = name is "textureSampleCompare" or "textureSampleCompareLevel" or "textureGatherCompare";
            if (name == "textureGather")
            {
                if (!(isDepth || t.Kind == TextureKind.Sampled) || d is TextureDimension.D1 or TextureDimension.D3)
                {
                    problem = "textureGather needs a 2d, 2d_array, cube or cube_array texture";
                    return false;
                }

                if (isDepth == converted.Count > 1)
                {
                    problem = isDepth ? "a depth texture takes no component" : "a component argument is required";
                    return false;
                }
            }
            else if (name == "textureGatherCompare")
            {
                if (!isDepth || d is TextureDimension.D1 or TextureDimension.D3)
                {
                    problem = "textureGatherCompare needs a depth texture";
                    return false;
                }
            }
            else if (comparison)
            {
                if (!isDepth)
                {
                    problem = "comparison sampling needs a depth texture";
                    return false;
                }
            }
            else if (!(isFloatSampled || (isDepth && name is "textureSample" or "textureSampleLevel")))
            {
                problem = "the texture must be a sampled f32 texture" + (name is "textureSample" or "textureSampleLevel" ? " or a depth texture" : string.Empty);
                return false;
            }

            if (name is "textureSampleBias" or "textureSampleGrad" && d == TextureDimension.D1)
            {
                problem = "1d textures cannot be sampled with this builtin";
                return false;
            }

            if (!TakeSampler(comparison) || !Take(WithSize(SampleSize(d)), "coordinates") || (hasArray && !TakeInt(0, "array index")))
            {
                return false;
            }

            switch (name)
            {
                case "textureSampleBias":
                    if (!Take(ScalarType.F32, "bias"))
                    {
                        return false;
                    }

                    break;
                case "textureSampleGrad":
                    if (!Take(WithSize(SampleSize(d)), "ddx") || !Take(WithSize(SampleSize(d)), "ddy"))
                    {
                        return false;
                    }

                    break;
                case "textureSampleLevel":
                    if (isDepth ? !TakeInt(0, "level") : !Take(ScalarType.F32, "level"))
                    {
                        return false;
                    }

                    break;
                case "textureSampleCompare":
                case "textureSampleCompareLevel":
                case "textureGatherCompare":
                    if (!Take(ScalarType.F32, "depth reference"))
                    {
                        return false;
                    }

                    break;
            }

            if (name is "textureSampleCompare" or "textureSampleCompareLevel" or "textureSample" or "textureSampleBias" or "textureSampleLevel" or "textureSampleGrad" or "textureGather" or "textureGatherCompare" && !TakeOffset(d))
            {
                return false;
            }

            returnType = name switch
            {
                "textureGather" => Types.Vec(4, isDepth ? ScalarType.F32 : sampled!),
                "textureGatherCompare" => Types.Vec(4, ScalarType.F32),
                _ when comparison => ScalarType.F32,
                _ when isDepth => ScalarType.F32,
                _ => Types.Vec(4, ScalarType.F32),
            };
            return true;
        }

        var ok = Run();
        if (reported)
        {
            return null;
        }

        if (!ok || index != args.Count)
        {
            Err(Diagnostics.NoMatchingOverload, span, $"No overload of '{name}' accepts {Describe(args)}: {problem ?? "wrong number of arguments"}.");
            return null;
        }

        return Builtin(name, converted, returnType, span, false);
    }

    private static IrType WithSize(int size) => size == 1 ? ScalarType.F32 : Types.Vec(size, ScalarType.F32);
}
