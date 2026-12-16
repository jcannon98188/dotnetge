using System;
using System.Collections.Generic;
using System.Linq;

namespace DotNetGE.Shaders.Compiler;

internal sealed partial class SpirvEmitter
{
    private readonly Dictionary<string, uint> _typeIds = new(StringComparer.Ordinal);
    private readonly HashSet<uint> _decorated = [];
    private readonly HashSet<uint> _blockStructs = [];

    private uint VoidId => _m.Type("void", Spv.OpTypeVoid);

    private uint BoolId => _m.Type("bool", Spv.OpTypeBool);

    private uint I32Id => _m.Type("i32", Spv.OpTypeInt, 32, 1);

    private uint U32Id => _m.Type("u32", Spv.OpTypeInt, 32, 0);

    private uint F32Id => _m.Type("f32", Spv.OpTypeFloat, 32);

    private uint PtrId(int storageClass, uint pointee) => _m.Type("ptr:" + storageClass + ":" + pointee, Spv.OpTypePointer, (uint)storageClass, pointee);

    // Whether types are being built without layout decorations (the Workgroup flavour).
    private bool _plain;

    /// <summary>
    /// The SPIR-V type of a WGSL type. Structures and arrays carry their explicit layout (member offsets, array and matrix strides, from WGSL's own
    /// layout rules): it does no harm to a value in Private or Function memory, and it makes the type usable unchanged in a uniform or storage
    /// buffer. Workgroup memory is the exception, SPIR-V forbids an explicit layout there, so a value is converted at its boundary (<see cref="TypeIdIn"/>).
    /// </summary>
    private uint TypeId(IrType type)
    {
        switch (type)
        {
            case VoidType:
                return VoidId;
            case ScalarType scalar:
                return ScalarId(scalar);
            case AtomicType atomic:
                return TypeId(atomic.Element);
            case ReferenceType reference:
                return PtrId(ClassOf(reference.Space), TypeIdIn(ClassOf(reference.Space), reference.Store));
            case PointerType pointer:
                return PtrId(ClassOf(pointer.Space), TypeIdIn(ClassOf(pointer.Space), pointer.Store));
            case SamplerType:
                return _m.Type("sampler", Spv.OpTypeSampler);
            case TextureType texture:
                return ImageTypeId(texture);
        }

        var key = _plain ? "plain:" + type.Key : type.Key;
        if (_typeIds.TryGetValue(key, out var known))
        {
            return known;
        }

        var id = Build(type);
        _typeIds[key] = id;
        return id;
    }

    /// <summary>The type as stored in memory of <paramref name="storageClass"/>: undecorated in Workgroup memory, the laid-out type everywhere else.</summary>
    private uint TypeIdIn(int storageClass, IrType type)
    {
        if (storageClass != Spv.ClassWorkgroup || _plain || !HasLayout(type))
        {
            return TypeId(type);
        }

        _plain = true;
        try
        {
            return TypeId(type);
        }
        finally
        {
            _plain = false;
        }
    }

    /// <summary>Whether the type is, or contains, an array or a struct: the types that carry explicit layout decorations.</summary>
    private static bool HasLayout(IrType type) => type is ArrayType or StructType;

    /// <summary>
    /// Converts a value between the laid-out and the undecorated flavour of its aggregate type (they are distinct SPIR-V types), element by element,
    /// or with OpCopyLogical from SPIR-V 1.4.
    /// </summary>
    private uint ChangeLayout(uint value, IrType type, bool toPlain)
    {
        if (!HasLayout(type))
        {
            return value;
        }

        var target = toPlain ? TypeIdIn(Spv.ClassWorkgroup, type) : TypeId(type);
        if (_minor >= 4)
        {
            return Op(Spv.OpCopyLogical, target, value);
        }

        switch (type)
        {
            case ArrayType { Count: { } count } array when count <= MaxExpandedElements:
                {
                    var elements = new List<uint>();
                    for (var i = 0; i < count; i++)
                    {
                        var element = Op(Spv.OpCompositeExtract, toPlain ? TypeId(array.Element) : TypeIdIn(Spv.ClassWorkgroup, array.Element), value, (uint)i);
                        elements.Add(ChangeLayout(element, array.Element, toPlain));
                    }

                    return Op(Spv.OpCompositeConstruct, target, elements);
                }

            case StructType structure:
                {
                    var members = new List<uint>();
                    foreach (var member in structure.Members)
                    {
                        var extracted = Op(Spv.OpCompositeExtract, toPlain ? TypeId(member.Type) : TypeIdIn(Spv.ClassWorkgroup, member.Type), value, (uint)member.Index);
                        members.Add(ChangeLayout(extracted, member.Type, toPlain));
                    }

                    return Op(Spv.OpCompositeConstruct, target, members);
                }

            default:
                Unsupported(default, "Copying a whole array of more than " + MaxExpandedElements + " elements to or from workgroup memory has no SPIR-V 1.3 lowering; index it, or target SPIR-V 1.4.");
                return Undef(type);
        }
    }

    private const int MaxExpandedElements = 1024;

    private uint ScalarId(ScalarType scalar)
    {
        switch (scalar.Kind)
        {
            case ScalarKind.Bool:
                return BoolId;
            case ScalarKind.I32 or ScalarKind.AbstractInt:
                return I32Id;
            case ScalarKind.U32:
                return U32Id;
            case ScalarKind.F16:
                Report(Diagnostics.UnsupportedType, default, "f16 has no SPIR-V lowering in V1: shader-f16 is not a Feature of the engine.");
                return F32Id;
            default:
                return F32Id;
        }
    }

    private uint Build(IrType type)
    {
        switch (type)
        {
            case VectorType vector:
                return _m.Type("vec" + vector.Size + ":" + TypeId(vector.Element), Spv.OpTypeVector, TypeId(vector.Element), (uint)vector.Size);
            case MatrixType matrix:
                return _m.Type("mat" + matrix.Columns + ":" + TypeId(matrix.ColumnType), Spv.OpTypeMatrix, TypeId(matrix.ColumnType), (uint)matrix.Columns);
            case ArrayType array:
                {
                    if (array.OverrideCount is not null)
                    {
                        Unsupported(default, "An array whose size depends on an override has no SPIR-V lowering in V1 (there are no override or specialization constants).");
                        return _m.Type("array-error", Spv.OpTypeArray, F32Id, ConstU32(1));
                    }

                    var element = TypeId(array.Element);
                    var stride = (uint)Types.ArrayStride(array);
                    var flavour = _plain ? "p" : string.Empty;
                    if (array.Count is { } count)
                    {
                        var length = ConstU32((uint)count);
                        var result = _m.Type(flavour + "array:" + element + ":" + length, Spv.OpTypeArray, element, length);
                        if (!_plain && _decorated.Add(result))
                        {
                            _m.Decorate(result, Spv.DecArrayStride, stride);
                        }

                        return result;
                    }

                    var runtime = _m.Type(flavour + "rtarray:" + element, Spv.OpTypeRuntimeArray, element);
                    if (!_plain && _decorated.Add(runtime))
                    {
                        _m.Decorate(runtime, Spv.DecArrayStride, stride);
                    }

                    return runtime;
                }

            case StructType structure:
                {
                    var members = structure.Members.Select(m => TypeId(m.Type)).ToArray();
                    var id = _m.Type((_plain ? "p" : string.Empty) + "struct:" + structure.Name + ":" + string.Join(",", members), Spv.OpTypeStruct, members);
                    if (_decorated.Add(id))
                    {
                        _m.Name(id, structure.Name);
                    }
                    else
                    {
                        return id;
                    }

                    if (!structure.IsBuiltinResult && !_plain)
                    {
                        foreach (var member in structure.Members)
                        {
                            _m.MemberDecorate(id, member.Index, Spv.DecOffset, (uint)member.Offset);
                            if (InnerMatrix(member.Type) is { } matrix)
                            {
                                DecorateMatrixMember(id, member.Index, matrix);
                            }
                        }
                    }

                    return id;
                }

            default:
                Unsupported(default, "The type '" + type + "' has no SPIR-V lowering.");
                return F32Id;
        }
    }

    /// <summary>The matrix a struct member is, or the matrix its (nested) array elements are: the type the layout decorations of the member describe.</summary>
    private static MatrixType? InnerMatrix(IrType type)
    {
        while (type is ArrayType array)
        {
            type = array.Element;
        }

        return type as MatrixType;
    }

    private void DecorateMatrixMember(uint structure, int member, MatrixType matrix)
    {
        _m.MemberDecorate(structure, member, Spv.DecColMajor);
        _m.MemberDecorate(structure, member, Spv.DecMatrixStride, (uint)Types.RoundUp(Types.AlignOf(matrix.ColumnType), Types.SizeOf(matrix.ColumnType)));
    }

    /// <summary>A struct whose last member is a runtime-sized array: it can only be a storage buffer's root, and must itself be the Block.</summary>
    private static bool EndsInRuntimeArray(IrType type) =>
        type is StructType { Members.Count: > 0 } structure && structure.Members[^1].Type is ArrayType { Count: null, OverrideCount: null };

    /// <summary>
    /// The Block-decorated struct that a uniform or storage variable points at, as Vulkan requires: the variable's type wrapped in a one-member
    /// struct, except for a struct that ends in a runtime array, which SPIR-V requires to be the Block itself (<paramref name="direct"/>).
    /// </summary>
    private uint BlockTypeId(IrType type, int storageClass, bool readOnly, out bool direct)
    {
        var inner = TypeId(type);
        direct = EndsInRuntimeArray(type);
        if (direct)
        {
            if (_blockStructs.Add(inner))
            {
                _m.Decorate(inner, Spv.DecBlock);
            }

            return inner;
        }

        var key = "block:" + storageClass + ":" + inner + (readOnly ? ":ro" : string.Empty);
        if (_typeIds.TryGetValue(key, out var known))
        {
            return known;
        }

        var id = _m.Type(key, Spv.OpTypeStruct, inner);
        _m.Decorate(id, Spv.DecBlock);
        _m.MemberDecorate(id, 0, Spv.DecOffset, 0);
        if (InnerMatrix(type) is { } matrix)
        {
            DecorateMatrixMember(id, 0, matrix);
        }

        if (readOnly)
        {
            _m.MemberDecorate(id, 0, Spv.DecNonWritable);
        }

        _typeIds[key] = id;
        return id;
    }

    // ---- images --------------------------------------------------------------------------------------------------------------------

    private static readonly Dictionary<string, (int Code, ScalarKind Sampled, bool Extended)> s_storageFormats = new(StringComparer.Ordinal)
    {
        ["rgba8unorm"] = (4, ScalarKind.F32, false),
        ["rgba8snorm"] = (5, ScalarKind.F32, false),
        ["rgba8uint"] = (32, ScalarKind.U32, false),
        ["rgba8sint"] = (23, ScalarKind.I32, false),
        ["rgba16uint"] = (31, ScalarKind.U32, false),
        ["rgba16sint"] = (22, ScalarKind.I32, false),
        ["rgba16float"] = (2, ScalarKind.F32, false),
        ["r32uint"] = (33, ScalarKind.U32, false),
        ["r32sint"] = (24, ScalarKind.I32, false),
        ["r32float"] = (3, ScalarKind.F32, false),
        ["rg32uint"] = (35, ScalarKind.U32, true),
        ["rg32sint"] = (25, ScalarKind.I32, true),
        ["rg32float"] = (6, ScalarKind.F32, true),
        ["rgba32uint"] = (30, ScalarKind.U32, false),
        ["rgba32sint"] = (21, ScalarKind.I32, false),
        ["rgba32float"] = (1, ScalarKind.F32, false),
    };

    private (int Code, ScalarKind Sampled, bool Extended) StorageFormat(TextureType texture, SourceSpan span = default)
    {
        if (texture.Format is { } format && s_storageFormats.TryGetValue(format, out var known))
        {
            return known;
        }

        Report(Diagnostics.UnsupportedType, span, "The storage texel format '" + texture.Format + "' has no SPIR-V lowering.");
        return (0, ScalarKind.F32, false);
    }

    /// <summary>The scalar kind a texture's texels are read and written as.</summary>
    private ScalarType TexelType(TextureType texture) => texture.Kind switch
    {
        TextureKind.Storage => StorageFormat(texture).Sampled switch
        {
            ScalarKind.U32 => ScalarType.U32,
            ScalarKind.I32 => ScalarType.I32,
            _ => ScalarType.F32,
        },
        TextureKind.Depth or TextureKind.DepthMultisampled => ScalarType.F32,
        _ => texture.SampledType is { } sampled ? (ScalarType)Types.Concretize(sampled) : ScalarType.F32,
    };

    private uint ImageTypeId(TextureType texture)
    {
        if (_typeIds.TryGetValue(texture.Key, out var known))
        {
            return known;
        }

        if (texture.Kind == TextureKind.External)
        {
            Report(Diagnostics.UnsupportedType, default, "texture_external has no SPIR-V lowering in V1.");
            return _m.Type("external-error", Spv.OpTypeSampler);
        }

        var storage = texture.Kind == TextureKind.Storage;
        var dim = texture.Dimension switch
        {
            TextureDimension.D1 => 0u,
            TextureDimension.D3 => 2u,
            TextureDimension.Cube or TextureDimension.CubeArray => 3u,
            _ => 1u,
        };
        var arrayed = texture.Dimension is TextureDimension.D2Array or TextureDimension.CubeArray ? 1u : 0u;
        var multisampled = texture.Kind is TextureKind.Multisampled or TextureKind.DepthMultisampled ? 1u : 0u;
        var depth = texture.Kind is TextureKind.Depth or TextureKind.DepthMultisampled ? 1u : 0u;
        var format = 0u;
        if (storage)
        {
            var info = StorageFormat(texture);
            format = (uint)info.Code;
            if (info.Extended)
            {
                _m.Capability(Spv.CapStorageImageExtendedFormats);
            }
        }

        if (dim == 0)
        {
            _m.Capability(storage ? Spv.CapImage1D : Spv.CapSampled1D);
        }

        if (texture.Dimension == TextureDimension.CubeArray)
        {
            _m.Capability(Spv.CapSampledCubeArray);
        }

        var id = _m.Type(texture.Key, Spv.OpTypeImage, TypeId(TexelType(texture)), dim, depth, arrayed, multisampled, storage ? 2u : 1u, format);
        _typeIds[texture.Key] = id;
        return id;
    }

    private uint SampledImageTypeId(uint image) => _m.Type("simg:" + image, Spv.OpTypeSampledImage, image);

    // ---- constants -----------------------------------------------------------------------------------------------------------------

    private uint ConstU32(uint value) => _m.Unique("c:u32:" + value, Spv.OpConstant, true, U32Id, value);

    private uint ConstI32(int value) => _m.Unique("c:i32:" + value, Spv.OpConstant, true, I32Id, unchecked((uint)value));

    private uint ConstF32(float value) => _m.Unique("c:f32:" + BitConverter.SingleToUInt32Bits(value), Spv.OpConstant, true, F32Id, BitConverter.SingleToUInt32Bits(value));

    private uint ConstBool(bool value) => value
        ? _m.Unique("c:true", Spv.OpConstantTrue, true, BoolId)
        : _m.Unique("c:false", Spv.OpConstantFalse, true, BoolId);

    private uint NullConst(uint type) => _m.Unique("null:" + type, Spv.OpConstantNull, true, type);

    private uint CompositeConst(uint type, IReadOnlyList<uint> parts) =>
        _m.Unique("cc:" + type + ":" + string.Join(",", parts), Spv.OpConstantComposite, true, type, parts.ToArray());

    private uint Undef(IrType type) => _m.Unique("undef:" + TypeId(type), Spv.OpUndef, true, TypeId(type));

    /// <summary>A scalar constant of the given kind, as a scalar or a splatted vector.</summary>
    private uint ShapedConst(ScalarType element, int shape, long value)
    {
        var scalar = element.Kind switch
        {
            ScalarKind.U32 => ConstU32(unchecked((uint)value)),
            ScalarKind.F32 or ScalarKind.AbstractFloat => ConstF32(value),
            ScalarKind.Bool => ConstBool(value != 0),
            _ => ConstI32(unchecked((int)value)),
        };
        return Splat(scalar, element, shape);
    }

    private uint ShapedFloat(int shape, float value) => Splat(ConstF32(value), ScalarType.F32, shape);

    /// <summary>A scalar repeated to <paramref name="shape"/> components as a constant (the scalar itself when the shape is 0).</summary>
    private uint Splat(uint scalar, ScalarType element, int shape)
    {
        if (shape == 0)
        {
            return scalar;
        }

        return CompositeConst(TypeId(Types.Vec(shape, element)), Enumerable.Repeat(scalar, shape).ToArray());
    }

    /// <summary>The constant of a WGSL value (composites recursively) as a SPIR-V constant of <paramref name="type"/>.</summary>
    private uint Constant(ConstValue value, IrType type)
    {
        type = Types.Concretize(type);
        if (value.IsOpaque)
        {
            return NullConst(TypeId(type));
        }

        switch (type)
        {
            case ScalarType scalar:
                switch (scalar.Kind)
                {
                    case ScalarKind.Bool:
                        return ConstBool(value.Scalar is bool b ? b : Convert.ToInt64(value.Scalar, System.Globalization.CultureInfo.InvariantCulture) != 0);
                    case ScalarKind.U32:
                        return ConstU32(unchecked((uint)AsLong(value)));
                    case ScalarKind.F32:
                    case ScalarKind.F16:
                        return ConstF32((float)AsDouble(value));
                    default:
                        return ConstI32(unchecked((int)AsLong(value)));
                }

            case VectorType vector:
                return CompositeConst(TypeId(type), value.Elements!.Select(e => Constant(e, vector.Element)).ToArray());
            case MatrixType matrix:
                return CompositeConst(TypeId(type), value.Elements!.Select(e => Constant(e, matrix.ColumnType)).ToArray());
            case ArrayType array:
                return CompositeConst(TypeId(type), value.Elements!.Select(e => Constant(e, array.Element)).ToArray());
            case StructType structure:
                return CompositeConst(TypeId(type), value.Elements!.Select((e, i) => Constant(e, structure.Members[i].Type)).ToArray());
            default:
                return NullConst(TypeId(type));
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
}
