using System;
using System.Collections.Generic;
using System.Linq;

namespace DotNetGE.Shaders.Compiler;

/// <summary>A WGSL type. Equality is structural, except for structures (by declaration).</summary>
public abstract class IrType
{
    /// <summary>The unique spelling used for equality; WGSL syntax where it exists.</summary>
    internal abstract string Key { get; }

    /// <inheritdoc/>
    public sealed override string ToString() => Key;

    /// <inheritdoc/>
    public sealed override bool Equals(object? obj) => obj is IrType other && other.Key == Key;

    /// <inheritdoc/>
    public sealed override int GetHashCode() => Key.GetHashCode(StringComparison.Ordinal);
}

/// <summary>The scalar kinds, including the two abstract numeric kinds that exist only in constant expressions.</summary>
public enum ScalarKind
{
    /// <summary>bool.</summary>
    Bool,

    /// <summary>i32.</summary>
    I32,

    /// <summary>u32.</summary>
    U32,

    /// <summary>f32.</summary>
    F32,

    /// <summary>f16.</summary>
    F16,

    /// <summary>The abstract integer (64-bit) of untyped integer literals.</summary>
    AbstractInt,

    /// <summary>The abstract float (64-bit) of untyped float literals.</summary>
    AbstractFloat,
}

/// <summary>A scalar type.</summary>
public sealed class ScalarType : IrType
{
    private ScalarType(ScalarKind kind, string key)
    {
        Kind = kind;
        Key = key;
    }

    /// <summary>bool.</summary>
    public static readonly ScalarType Bool = new(ScalarKind.Bool, "bool");

    /// <summary>i32.</summary>
    public static readonly ScalarType I32 = new(ScalarKind.I32, "i32");

    /// <summary>u32.</summary>
    public static readonly ScalarType U32 = new(ScalarKind.U32, "u32");

    /// <summary>f32.</summary>
    public static readonly ScalarType F32 = new(ScalarKind.F32, "f32");

    /// <summary>f16.</summary>
    public static readonly ScalarType F16 = new(ScalarKind.F16, "f16");

    /// <summary>The abstract integer.</summary>
    public static readonly ScalarType AbstractInt = new(ScalarKind.AbstractInt, "abstract-int");

    /// <summary>The abstract float.</summary>
    public static readonly ScalarType AbstractFloat = new(ScalarKind.AbstractFloat, "abstract-float");

    /// <summary>The kind.</summary>
    public ScalarKind Kind { get; }

    internal override string Key { get; }

    internal bool IsAbstract => Kind is ScalarKind.AbstractInt or ScalarKind.AbstractFloat;

    internal bool IsInteger => Kind is ScalarKind.I32 or ScalarKind.U32 or ScalarKind.AbstractInt;

    internal bool IsFloat => Kind is ScalarKind.F32 or ScalarKind.F16 or ScalarKind.AbstractFloat;

    internal bool IsNumeric => IsInteger || IsFloat;
}

/// <summary>A vector type.</summary>
public sealed class VectorType : IrType
{
    internal VectorType(int size, ScalarType element)
    {
        Size = size;
        Element = element;
        Key = $"vec{size}<{element.Key}>";
    }

    /// <summary>The component count (2, 3 or 4).</summary>
    public int Size { get; }

    /// <summary>The component type.</summary>
    public ScalarType Element { get; }

    internal override string Key { get; }
}

/// <summary>A matrix type: <see cref="Columns"/> columns of vectors with <see cref="Rows"/> components.</summary>
public sealed class MatrixType : IrType
{
    internal MatrixType(int columns, int rows, ScalarType element)
    {
        Columns = columns;
        Rows = rows;
        Element = element;
        Key = $"mat{columns}x{rows}<{element.Key}>";
    }

    /// <summary>The column count.</summary>
    public int Columns { get; }

    /// <summary>The row count (the size of a column vector).</summary>
    public int Rows { get; }

    /// <summary>The component type (a float).</summary>
    public ScalarType Element { get; }

    internal override string Key { get; }

    internal VectorType ColumnType => new(Rows, Element);
}

/// <summary>An array type, fixed size, runtime size or override sized.</summary>
public sealed class ArrayType : IrType
{
    internal ArrayType(IrType element, int? count, string? overrideCount = null)
    {
        Element = element;
        Count = count;
        OverrideCount = overrideCount;
        Key = overrideCount is not null ? $"array<{element.Key}, {overrideCount}>" : count is null ? $"array<{element.Key}>" : $"array<{element.Key}, {count}>";
    }

    /// <summary>The element type.</summary>
    public IrType Element { get; }

    /// <summary>The element count; <c>null</c> for runtime-sized and override-sized arrays.</summary>
    public int? Count { get; }

    /// <summary>The spelling of an override expression that sizes the array; <c>null</c> otherwise.</summary>
    public string? OverrideCount { get; }

    /// <summary>True for <c>array&lt;T&gt;</c>, whose size is known at run time only.</summary>
    public bool IsRuntimeSized => Count is null && OverrideCount is null;

    internal override string Key { get; }
}

/// <summary>A structure member with its layout.</summary>
public sealed class StructMember
{
    internal StructMember(string name, IrType type, int index)
    {
        Name = name;
        Type = type;
        Index = index;
    }

    /// <summary>The member name.</summary>
    public string Name { get; }

    /// <summary>The member type.</summary>
    public IrType Type { get; }

    /// <summary>The position in declaration order.</summary>
    public int Index { get; }

    /// <summary>The byte offset when the structure is host-shareable.</summary>
    public int Offset { get; internal set; }

    /// <summary>The byte size of the member (honouring <c>@size</c>).</summary>
    public int Size { get; internal set; }

    /// <summary>The byte alignment of the member (honouring <c>@align</c>).</summary>
    public int Align { get; internal set; }

    internal int? Location { get; set; }

    internal string? Builtin { get; set; }

    internal string? InterpolateType { get; set; }

    internal string? InterpolateSampling { get; set; }

    internal bool Invariant { get; set; }

    internal int? BlendSrc { get; set; }

    internal SourceSpan Span { get; set; }
}

/// <summary>A structure type, identified by its declaration.</summary>
public sealed class StructType : IrType
{
    internal StructType(string name)
    {
        Name = name;
        Key = "struct " + name;
    }

    /// <summary>The structure name.</summary>
    public string Name { get; }

    /// <summary>The members in declaration order.</summary>
    public IReadOnlyList<StructMember> Members { get; internal set; } = [];

    /// <summary>The byte size when host-shareable.</summary>
    public int Size { get; internal set; }

    /// <summary>The byte alignment when host-shareable.</summary>
    public int Align { get; internal set; }

    internal override string Key { get; }

    internal bool IsBuiltinResult { get; set; }
}

/// <summary>An atomic type, <c>atomic&lt;i32&gt;</c> or <c>atomic&lt;u32&gt;</c>.</summary>
public sealed class AtomicType : IrType
{
    internal AtomicType(IrType element)
    {
        Element = element;
        Key = $"atomic<{element.Key}>";
    }

    /// <summary>The scalar type, or <c>vec2&lt;u32&gt;</c> when the atomic_vec2u_min_max extension is enabled.</summary>
    public IrType Element { get; }

    internal override string Key { get; }
}

/// <summary>Where a variable lives.</summary>
public enum AddressSpace
{
    /// <summary>Function-local.</summary>
    Function,

    /// <summary>Per-invocation module scope.</summary>
    Private,

    /// <summary>Shared by the invocations of a workgroup.</summary>
    Workgroup,

    /// <summary>Uniform buffer.</summary>
    Uniform,

    /// <summary>Storage buffer.</summary>
    Storage,

    /// <summary>Textures and samplers.</summary>
    Handle,
}

/// <summary>What memory operations a reference or pointer allows.</summary>
public enum AccessMode
{
    /// <summary>Read only.</summary>
    Read,

    /// <summary>Write only.</summary>
    Write,

    /// <summary>Read and write.</summary>
    ReadWrite,
}

/// <summary>A pointer type.</summary>
public sealed class PointerType : IrType
{
    internal PointerType(AddressSpace space, IrType store, AccessMode access)
    {
        Space = space;
        Store = store;
        Access = access;
        Key = $"ptr<{AddressSpaceName(space)}, {store.Key}, {AccessName(access)}>";
    }

    /// <summary>The address space.</summary>
    public AddressSpace Space { get; }

    /// <summary>The type of the pointed-to value.</summary>
    public IrType Store { get; }

    /// <summary>The access mode.</summary>
    public AccessMode Access { get; }

    internal override string Key { get; }

    internal static string AddressSpaceName(AddressSpace space) => space switch
    {
        AddressSpace.Function => "function",
        AddressSpace.Private => "private",
        AddressSpace.Workgroup => "workgroup",
        AddressSpace.Uniform => "uniform",
        AddressSpace.Storage => "storage",
        _ => "handle",
    };

    internal static string AccessName(AccessMode access) => access switch
    {
        AccessMode.Read => "read",
        AccessMode.Write => "write",
        _ => "read_write",
    };
}

/// <summary>The type of an expression that names memory (a variable or part of one); loaded to its store type when used as a value.</summary>
public sealed class ReferenceType : IrType
{
    internal ReferenceType(AddressSpace space, IrType store, AccessMode access)
    {
        Space = space;
        Store = store;
        Access = access;
        Key = $"ref<{PointerType.AddressSpaceName(space)}, {store.Key}, {PointerType.AccessName(access)}>";
    }

    /// <summary>The address space.</summary>
    public AddressSpace Space { get; }

    /// <summary>The type of the referenced value.</summary>
    public IrType Store { get; }

    /// <summary>The access mode.</summary>
    public AccessMode Access { get; }

    internal override string Key { get; }
}

/// <summary>The dimensionality of a texture.</summary>
public enum TextureDimension
{
    /// <summary>1D.</summary>
    D1,

    /// <summary>2D.</summary>
    D2,

    /// <summary>2D array.</summary>
    D2Array,

    /// <summary>3D.</summary>
    D3,

    /// <summary>Cube.</summary>
    Cube,

    /// <summary>Cube array.</summary>
    CubeArray,
}

/// <summary>The family of a texture type.</summary>
public enum TextureKind
{
    /// <summary>texture_Nd&lt;T&gt;.</summary>
    Sampled,

    /// <summary>texture_multisampled_2d&lt;T&gt;.</summary>
    Multisampled,

    /// <summary>texture_depth_*.</summary>
    Depth,

    /// <summary>texture_depth_multisampled_2d.</summary>
    DepthMultisampled,

    /// <summary>texture_storage_*&lt;format, access&gt;.</summary>
    Storage,

    /// <summary>texture_external.</summary>
    External,
}

/// <summary>A texture type.</summary>
public sealed class TextureType : IrType
{
    internal TextureType(TextureKind kind, TextureDimension dimension, ScalarType? sampled, string? format, AccessMode access)
    {
        Kind = kind;
        Dimension = dimension;
        SampledType = sampled;
        Format = format;
        Access = access;
        var dim = dimension switch
        {
            TextureDimension.D1 => "1d",
            TextureDimension.D2 => "2d",
            TextureDimension.D2Array => "2d_array",
            TextureDimension.D3 => "3d",
            TextureDimension.Cube => "cube",
            _ => "cube_array",
        };
        Key = kind switch
        {
            TextureKind.Sampled => $"texture_{dim}<{sampled!.Key}>",
            TextureKind.Multisampled => $"texture_multisampled_{dim}<{sampled!.Key}>",
            TextureKind.Depth => $"texture_depth_{dim}",
            TextureKind.DepthMultisampled => "texture_depth_multisampled_2d",
            TextureKind.Storage => $"texture_storage_{dim}<{format}, {PointerType.AccessName(access)}>",
            _ => "texture_external",
        };
    }

    /// <summary>The family.</summary>
    public TextureKind Kind { get; }

    /// <summary>The dimensionality.</summary>
    public TextureDimension Dimension { get; }

    /// <summary>The sampled component type of sampled and multisampled textures.</summary>
    public ScalarType? SampledType { get; }

    /// <summary>The texel format of storage textures.</summary>
    public string? Format { get; }

    /// <summary>The access mode of storage textures.</summary>
    public AccessMode Access { get; }

    internal override string Key { get; }
}

/// <summary>A sampler or comparison sampler.</summary>
public sealed class SamplerType : IrType
{
    internal SamplerType(bool comparison)
    {
        Comparison = comparison;
        Key = comparison ? "sampler_comparison" : "sampler";
    }

    /// <summary>True for <c>sampler_comparison</c>.</summary>
    public bool Comparison { get; }

    internal override string Key { get; }
}

/// <summary>The type of a function that returns nothing.</summary>
public sealed class VoidType : IrType
{
    private VoidType()
    {
    }

    /// <summary>The only instance.</summary>
    public static readonly VoidType Instance = new();

    internal override string Key => "void";
}

/// <summary>Type construction, classification, concretisation and layout (WGSL sections 6 and 14).</summary>
internal static class Types
{
    private static readonly Dictionary<string, IrType> s_cache = [];

    private static T Intern<T>(T type)
        where T : IrType
    {
        // A structure is identified by its declaration, and its Key is only its name: a Shader compiled later that declares a structure of the same
        // name is a different type, so anything built over a structure stays out of the cache that outlives one compilation.
        if (type.Key.Contains("struct ", StringComparison.Ordinal))
        {
            return type;
        }

        lock (s_cache)
        {
            if (s_cache.TryGetValue(type.Key, out var existing))
            {
                return (T)existing;
            }

            s_cache[type.Key] = type;
            return type;
        }
    }

    public static VectorType Vec(int size, ScalarType element) => Intern(new VectorType(size, element));

    public static MatrixType Mat(int columns, int rows, ScalarType element) => Intern(new MatrixType(columns, rows, element));

    public static AtomicType Atomic(IrType element) => Intern(new AtomicType(element));

    public static PointerType Ptr(AddressSpace space, IrType store, AccessMode access) => Intern(new PointerType(space, store, access));

    public static ReferenceType Ref(AddressSpace space, IrType store, AccessMode access) => Intern(new ReferenceType(space, store, access));

    public static SamplerType Sampler(bool comparison) => Intern(new SamplerType(comparison));

    public static ArrayType Array(IrType element, int? count, string? overrideCount = null) => Intern(new ArrayType(element, count, overrideCount));

    public static TextureType Texture(TextureKind kind, TextureDimension dimension, ScalarType? sampled, string? format = null, AccessMode access = AccessMode.Write) =>
        Intern(new TextureType(kind, dimension, sampled, format, access));

    public static IrType Shaped(ScalarType element, int size) => size == 0 ? element : Vec(size, element);

    /// <summary>0 for a scalar, the size for a vector, -1 otherwise.</summary>
    public static int ShapeOf(IrType type) => type switch
    {
        ScalarType => 0,
        VectorType v => v.Size,
        _ => -1,
    };

    public static ScalarType? ElementOf(IrType type) => type switch
    {
        ScalarType s => s,
        VectorType v => v.Element,
        MatrixType m => m.Element,
        _ => null,
    };

    public static bool IsBool(IrType t) => ElementOf(t) is { Kind: ScalarKind.Bool } && t is ScalarType or VectorType;

    public static bool IsScalarOrVector(IrType t) => t is ScalarType or VectorType;

    public static bool IsAbstract(IrType type) => type switch
    {
        ScalarType s => s.IsAbstract,
        VectorType v => v.Element.IsAbstract,
        MatrixType m => m.Element.IsAbstract,
        ArrayType a => IsAbstract(a.Element),
        _ => false,
    };

    /// <summary>The concrete type an abstract type becomes when it must be concrete (abstract-int to i32, abstract-float to f32).</summary>
    public static IrType Concretize(IrType type) => type switch
    {
        ScalarType { Kind: ScalarKind.AbstractInt } => ScalarType.I32,
        ScalarType { Kind: ScalarKind.AbstractFloat } => ScalarType.F32,
        VectorType v when v.Element.IsAbstract => Vec(v.Size, (ScalarType)Concretize(v.Element)),
        MatrixType m when m.Element.IsAbstract => Mat(m.Columns, m.Rows, (ScalarType)Concretize(m.Element)),
        ArrayType a when IsAbstract(a.Element) => Array(Concretize(a.Element), a.Count, a.OverrideCount),
        _ => type,
    };

    /// <summary>Whether a value of <paramref name="from"/> converts implicitly to <paramref name="to"/>, and the conversion rank (lower is better). Null when it does not.</summary>
    public static int? ConversionRank(IrType from, IrType to)
    {
        if (from.Key == to.Key)
        {
            return 0;
        }

        switch (from, to)
        {
            case (ScalarType f, ScalarType t):
                return ScalarRank(f.Kind, t.Kind);
            case (VectorType fv, VectorType tv) when fv.Size == tv.Size:
                return ScalarRank(fv.Element.Kind, tv.Element.Kind);
            case (MatrixType fm, MatrixType tm) when fm.Columns == tm.Columns && fm.Rows == tm.Rows:
                return ScalarRank(fm.Element.Kind, tm.Element.Kind);
            case (ArrayType fa, ArrayType ta) when fa.Count == ta.Count && fa.OverrideCount == ta.OverrideCount && fa.Count is not null:
                return ConversionRank(fa.Element, ta.Element);
            default:
                return null;
        }
    }

    private static int? ScalarRank(ScalarKind from, ScalarKind to)
    {
        if (from == to)
        {
            return 0;
        }

        return (from, to) switch
        {
            (ScalarKind.AbstractInt, ScalarKind.AbstractFloat) => 1,
            (ScalarKind.AbstractFloat, ScalarKind.F32) => 1,
            (ScalarKind.AbstractFloat, ScalarKind.F16) => 2,
            (ScalarKind.AbstractInt, ScalarKind.I32) => 3,
            (ScalarKind.AbstractInt, ScalarKind.U32) => 4,
            (ScalarKind.AbstractInt, ScalarKind.F32) => 5,
            (ScalarKind.AbstractInt, ScalarKind.F16) => 6,
            _ => null,
        };
    }

    /// <summary>Plain types: the types of values that can be stored in memory (scalar, vector, matrix, atomic, array, structure).</summary>
    public static bool IsPlain(IrType t) => t switch
    {
        ScalarType s => true,
        VectorType or MatrixType or AtomicType => true,
        ArrayType a => IsPlain(a.Element),
        StructType => true,
        _ => false,
    };

    /// <summary>Constructible types: values that can be created and passed around (no atomics, no runtime-sized or override-sized arrays).</summary>
    public static bool IsConstructible(IrType t) => t switch
    {
        ScalarType => true,
        VectorType or MatrixType => true,
        ArrayType a => a.Count is not null && IsConstructible(a.Element),
        StructType s => s.Members.All(m => IsConstructible(m.Type)),
        _ => false,
    };

    /// <summary>Creation-fixed footprint: the size is known when the pipeline is created, or earlier (no runtime-sized arrays).</summary>
    public static bool IsFixedFootprint(IrType t) => t switch
    {
        ScalarType or VectorType or MatrixType or AtomicType => true,
        ArrayType a => !a.IsRuntimeSized && IsFixedFootprint(a.Element),
        StructType s => s.Members.All(m => IsFixedFootprint(m.Type)),
        _ => false,
    };

    /// <summary>Fixed footprint with a size known at shader creation (no override-sized arrays either).</summary>
    public static bool IsShaderCreationFixed(IrType t) => t switch
    {
        ScalarType or VectorType or MatrixType or AtomicType => true,
        ArrayType a => a.Count is not null && IsShaderCreationFixed(a.Element),
        StructType s => s.Members.All(m => IsShaderCreationFixed(m.Type)),
        _ => false,
    };

    public static bool ContainsAtomic(IrType t) => t switch
    {
        AtomicType => true,
        ArrayType a => ContainsAtomic(a.Element),
        StructType s => s.Members.Any(m => ContainsAtomic(m.Type)),
        _ => false,
    };

    /// <summary>True when the type contains <c>atomic&lt;vec2&lt;u32&gt;&gt;</c>, which only the storage address space can hold.</summary>
    public static bool ContainsVectorAtomic(IrType t) => t switch
    {
        AtomicType a => a.Element is VectorType,
        ArrayType a => ContainsVectorAtomic(a.Element),
        StructType s => s.Members.Any(m => ContainsVectorAtomic(m.Type)),
        _ => false,
    };

    public static bool ContainsOverrideSized(IrType t) => t switch
    {
        ArrayType a => a.OverrideCount is not null || ContainsOverrideSized(a.Element),
        StructType s => s.Members.Any(m => ContainsOverrideSized(m.Type)),
        _ => false,
    };

    public static bool ContainsF16(IrType t) => t switch
    {
        ScalarType s => s.Kind == ScalarKind.F16,
        VectorType v => v.Element.Kind == ScalarKind.F16,
        MatrixType m => m.Element.Kind == ScalarKind.F16,
        ArrayType a => ContainsF16(a.Element),
        AtomicType => false,
        StructType s => s.Members.Any(m => ContainsF16(m.Type)),
        _ => false,
    };

    /// <summary>Host-shareable: has a defined layout in memory shared with the host (no bool).</summary>
    public static bool IsHostShareable(IrType t) => t switch
    {
        ScalarType s => s.Kind is ScalarKind.I32 or ScalarKind.U32 or ScalarKind.F32 or ScalarKind.F16,
        VectorType v => IsHostShareable(v.Element),
        MatrixType m => IsHostShareable(m.Element),
        AtomicType => true,
        ArrayType a => (a.Count is not null || a.IsRuntimeSized) && IsHostShareable(a.Element),
        StructType s => s.Members.All(m => IsHostShareable(m.Type)),
        _ => false,
    };

    public static bool IsHandle(IrType t) => t is TextureType or SamplerType;

    /// <summary>Whether a type may be used as a value: no handles, no pointer to handles.</summary>
    public static bool IsStorable(IrType t) => IsPlain(t) || IsHandle(t);

    public static bool IsIntegerScalarOrVector(IrType t) => t is ScalarType { IsInteger: true } or VectorType { Element.IsInteger: true };

    public static bool IsFloatScalarOrVector(IrType t) => t is ScalarType { IsFloat: true } or VectorType { Element.IsFloat: true };

    public static bool IsNumericScalarOrVector(IrType t) => t is ScalarType { IsNumeric: true } or VectorType { Element.IsNumeric: true };

    // ---- layout (WGSL 14.4) ------------------------------------------------------------------------------------------------

    public static int RoundUp(int multiple, int value) => (value + multiple - 1) / multiple * multiple;

    public static int ScalarSize(ScalarType s) => s.Kind == ScalarKind.F16 ? 2 : 4;

    public static int AlignOf(IrType t) => t switch
    {
        ScalarType s => ScalarSize(s),
        VectorType v => v.Size == 2 ? 2 * ScalarSize(v.Element) : 4 * ScalarSize(v.Element),
        MatrixType m => AlignOf(m.ColumnType),
        AtomicType a => AlignOf(a.Element),
        ArrayType a => AlignOf(a.Element),
        StructType s => s.Align,
        _ => 4,
    };

    public static int SizeOf(IrType t) => t switch
    {
        ScalarType s => ScalarSize(s),
        VectorType v => v.Size * ScalarSize(v.Element),
        MatrixType m => m.Columns * RoundUp(AlignOf(m.ColumnType), SizeOf(m.ColumnType)),
        AtomicType a => SizeOf(a.Element),
        ArrayType a => (a.Count ?? 1) * ArrayStride(a),
        StructType s => s.Size,
        _ => 4,
    };

    public static int ArrayStride(ArrayType a) => RoundUp(AlignOf(a.Element), SizeOf(a.Element));
}
