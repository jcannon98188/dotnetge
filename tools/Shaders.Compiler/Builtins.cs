using System;
using System.Collections.Generic;
using System.Linq;

namespace DotNetGE.Shaders.Compiler;

/// <summary>One concrete signature of a builtin function.</summary>
internal sealed record Overload(IrType[] Params, IrType Return);

/// <summary>
/// The overload tables of the builtin functions (WGSL section 17) that have fixed shapes. Each definition names a set of element types, a set
/// of shapes (scalar, vector or both), parameter patterns and a return pattern, and is expanded into concrete signatures on first use.
/// Builtins whose signatures depend on pointers, textures or templates are handled by the checker.
/// </summary>
internal static class Builtins
{
    // Element type codes: a abstract-int, A abstract-float, i i32, u u32, f f32, h f16, b bool.
    private const string Floats = "Afh";
    private const string AllNumeric = "aAiufh";
    private const string Everything = "aAiufhb";

    // Shapes: S scalar, V vectors, A scalar and vectors, 3 vec3 only.
    // Patterns: T shaped T, t scalar T, U shaped u32, I shaped i32, B shaped bool, u u32, i i32, b bool, X shaped i32 (abstract-int when T is abstract-float).
    private sealed record Def(string Name, string Set, char Shape, string Params, string Ret);

    private static readonly Def[] s_defs =
    [
        .. ("acos acosh asin asinh atan atanh ceil cos cosh degrees exp exp2 floor fract inverseSqrt log log2 radians round saturate sin sinh sqrt tan tanh trunc")
            .Split(' ').Select(n => new Def(n, Floats, 'A', "T", "T")),
        new Def("abs", AllNumeric, 'A', "T", "T"),
        new Def("sign", "aAifh", 'A', "T", "T"),
        new Def("atan2", Floats, 'A', "T,T", "T"),
        new Def("pow", Floats, 'A', "T,T", "T"),
        new Def("step", Floats, 'A', "T,T", "T"),
        new Def("min", AllNumeric, 'A', "T,T", "T"),
        new Def("max", AllNumeric, 'A', "T,T", "T"),
        new Def("clamp", AllNumeric, 'A', "T,T,T", "T"),
        new Def("fma", Floats, 'A', "T,T,T", "T"),
        new Def("mix", Floats, 'A', "T,T,T", "T"),
        new Def("mix", Floats, 'V', "T,T,t", "T"),
        new Def("smoothstep", Floats, 'A', "T,T,T", "T"),
        new Def("ldexp", Floats, 'A', "T,X", "T"),
        new Def("ldexp", "A", 'A', "T,I", "T"),
        new Def("cross", Floats, '3', "T,T", "T"),
        new Def("dot", AllNumeric, 'V', "T,T", "t"),
        new Def("length", Floats, 'A', "T", "t"),
        new Def("distance", Floats, 'A', "T,T", "t"),
        new Def("normalize", Floats, 'V', "T", "T"),
        new Def("reflect", Floats, 'V', "T,T", "T"),
        new Def("refract", Floats, 'V', "T,T,t", "T"),
        new Def("faceForward", Floats, 'V', "T,T,T", "T"),
        new Def("all", "b", 'A', "T", "b"),
        new Def("any", "b", 'A', "T", "b"),
        new Def("select", Everything, 'A', "T,T,b", "T"),
        new Def("select", Everything, 'V', "T,T,B", "T"),
        .. ("countOneBits countLeadingZeros countTrailingZeros reverseBits firstLeadingBit firstTrailingBit").Split(' ').Select(n => new Def(n, "iu", 'A', "T", "T")),
        new Def("extractBits", "iu", 'A', "T,u,u", "T"),
        new Def("insertBits", "iu", 'A', "T,T,u,u", "T"),
        .. ("dpdx dpdy fwidth dpdxCoarse dpdxFine dpdyCoarse dpdyFine fwidthCoarse fwidthFine").Split(' ').Select(n => new Def(n, "f", 'A', "T", "T")),
        new Def("quantizeToF16", "f", 'A', "T", "T"),

        // The subgroup and quad builtins of the 'subgroups' extension.
        .. ("subgroupAdd subgroupMul subgroupMin subgroupMax subgroupInclusiveAdd subgroupExclusiveAdd subgroupInclusiveMul subgroupExclusiveMul")
            .Split(' ').Select(n => new Def(n, "iufh", 'A', "T", "T")),
        .. ("subgroupAnd subgroupOr subgroupXor").Split(' ').Select(n => new Def(n, "iu", 'A', "T", "T")),
        new Def("subgroupAll", "b", 'S', "b", "b"),
        new Def("subgroupAny", "b", 'S', "b", "b"),
        new Def("subgroupElect", "b", 'S', "", "b"),
        new Def("subgroupBallot", "b", 'S', "b", "q"),
        new Def("subgroupBroadcastFirst", "iufh", 'A', "T", "T"),
        new Def("subgroupBroadcast", "iufh", 'A', "T,i", "T"),
        new Def("subgroupBroadcast", "iufh", 'A', "T,u", "T"),
        new Def("subgroupShuffle", "iufh", 'A', "T,i", "T"),
        new Def("subgroupShuffle", "iufh", 'A', "T,u", "T"),
        .. ("subgroupShuffleXor subgroupShuffleUp subgroupShuffleDown").Split(' ').Select(n => new Def(n, "iufh", 'A', "T,u", "T")),
        new Def("quadBroadcast", "iufh", 'A', "T,i", "T"),
        new Def("quadBroadcast", "iufh", 'A', "T,u", "T"),
        .. ("quadSwapX quadSwapY quadSwapDiagonal").Split(' ').Select(n => new Def(n, "iufh", 'A', "T", "T")),
    ];

    private static readonly HashSet<string> s_subgroup =
    [
        "subgroupAdd", "subgroupMul", "subgroupMin", "subgroupMax", "subgroupInclusiveAdd", "subgroupExclusiveAdd", "subgroupInclusiveMul",
        "subgroupExclusiveMul", "subgroupAnd", "subgroupOr", "subgroupXor", "subgroupAll", "subgroupAny", "subgroupElect", "subgroupBallot",
        "subgroupBroadcastFirst", "subgroupBroadcast", "subgroupShuffle", "subgroupShuffleXor", "subgroupShuffleUp", "subgroupShuffleDown",
        "quadBroadcast", "quadSwapX", "quadSwapY", "quadSwapDiagonal",
    ];

    private static readonly Dictionary<string, List<Overload>> s_overloads = Expand();

    private static readonly HashSet<string> s_fragmentOnly =
    [
        "dpdx", "dpdy", "fwidth", "dpdxCoarse", "dpdxFine", "dpdyCoarse", "dpdyFine", "fwidthCoarse", "fwidthFine",
        "textureSample", "textureSampleBias", "textureSampleCompare",
    ];

    private static readonly HashSet<string> s_computeOnly = ["workgroupBarrier", "storageBarrier", "textureBarrier", "workgroupUniformLoad"];

    private static readonly HashSet<string> s_notConstant =
    [
        "dpdx", "dpdy", "fwidth", "dpdxCoarse", "dpdxFine", "dpdyCoarse", "dpdyFine", "fwidthCoarse", "fwidthFine", "arrayLength", "workgroupBarrier",
        "storageBarrier", "textureBarrier", "workgroupUniformLoad",
    ];

    private static readonly HashSet<string> s_notMustUse =
    [
        "workgroupBarrier", "storageBarrier", "textureBarrier", "textureStore", "atomicLoad", "atomicStore", "atomicStoreMax", "atomicStoreMin", "atomicAdd", "atomicSub", "atomicMax", "atomicMin", "atomicAnd",
        "atomicOr", "atomicXor", "atomicExchange", "atomicCompareExchangeWeak",
    ];

    /// <summary>Builtins the checker types by hand.</summary>
    private static readonly HashSet<string> s_special =
    [
        "arrayLength", "atomicLoad", "atomicStore", "atomicStoreMax", "atomicStoreMin", "atomicAdd", "atomicSub", "atomicMax", "atomicMin", "atomicAnd", "atomicOr", "atomicXor", "atomicExchange",
        "atomicCompareExchangeWeak", "bitcast", "determinant", "transpose", "frexp", "modf", "workgroupUniformLoad", "workgroupBarrier", "storageBarrier",
        "textureBarrier", "textureDimensions", "textureGather", "textureGatherCompare", "textureLoad", "textureNumLayers", "textureNumLevels", "textureNumSamples",
        "textureSample", "textureSampleBias", "textureSampleCompare", "textureSampleCompareLevel", "textureSampleGrad", "textureSampleLevel",
        "textureSampleBaseClampToEdge", "textureStore",
        "pack4x8snorm", "pack4x8unorm", "pack2x16snorm", "pack2x16unorm", "pack2x16float", "unpack4x8snorm", "unpack4x8unorm", "unpack2x16snorm", "unpack2x16unorm",
        "unpack2x16float", "pack4xI8", "pack4xU8", "pack4xI8Clamp", "pack4xU8Clamp", "unpack4xI8", "unpack4xU8", "dot4I8Packed", "dot4U8Packed",
    ];

    public static bool IsBuiltin(string name) => s_overloads.ContainsKey(name) || s_special.Contains(name);

    public static bool IsSpecial(string name) => s_special.Contains(name);

    public static IReadOnlyList<Overload> Overloads(string name) => s_overloads.TryGetValue(name, out var list) ? list : [];

    public static bool IsFragmentOnly(string name) => s_fragmentOnly.Contains(name);

    public static bool IsComputeOnly(string name) => s_computeOnly.Contains(name);

    /// <summary>The subgroup and quad builtins need 'enable subgroups;' and are available in the compute and fragment stages only.</summary>
    public static bool IsSubgroup(string name) => s_subgroup.Contains(name);

    public static bool IsConstEvaluable(string name) => !s_notConstant.Contains(name) && !s_subgroup.Contains(name) && !name.StartsWith("texture", StringComparison.Ordinal) && !name.StartsWith("atomic", StringComparison.Ordinal);

    public static bool IsMustUse(string name) => !s_notMustUse.Contains(name);

    private static ScalarType Element(char code) => code switch
    {
        'a' => ScalarType.AbstractInt,
        'A' => ScalarType.AbstractFloat,
        'i' => ScalarType.I32,
        'u' => ScalarType.U32,
        'f' => ScalarType.F32,
        'h' => ScalarType.F16,
        _ => ScalarType.Bool,
    };

    private static Dictionary<string, List<Overload>> Expand()
    {
        var result = new Dictionary<string, List<Overload>>(StringComparer.Ordinal);
        foreach (var def in s_defs)
        {
            var sizes = def.Shape switch
            {
                'S' => new[] { 0 },
                'V' => new[] { 2, 3, 4 },
                '3' => new[] { 3 },
                _ => new[] { 0, 2, 3, 4 },
            };

            if (!result.TryGetValue(def.Name, out var list))
            {
                list = [];
                result[def.Name] = list;
            }

            foreach (var code in def.Set)
            {
                var element = Element(code);
                foreach (var size in sizes)
                {
                    IrType Pattern(string token) => token switch
                    {
                        "T" => Types.Shaped(element, size),
                        "t" => element,
                        "U" => Types.Shaped(ScalarType.U32, size),
                        "I" => Types.Shaped(ScalarType.I32, size),
                        "B" => Types.Shaped(ScalarType.Bool, size),
                        "u" => ScalarType.U32,
                        "i" => ScalarType.I32,
                        "b" => ScalarType.Bool,
                        "q" => Types.Vec(4, ScalarType.U32),
                        _ => Types.Shaped(element.Kind == ScalarKind.AbstractFloat ? ScalarType.AbstractInt : ScalarType.I32, size),
                    };

                    var parameters = def.Params.Length == 0 ? [] : def.Params.Split(',').Select(Pattern).ToArray();
                    list.Add(new Overload(parameters, Pattern(def.Ret)));
                }
            }
        }

        return result;
    }
}
