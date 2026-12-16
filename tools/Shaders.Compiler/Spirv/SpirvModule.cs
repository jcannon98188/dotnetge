using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace DotNetGE.Shaders.Compiler;

/// <summary>The SPIR-V opcodes, enumerants and GLSL.std.450 instructions the backend writes (SPIR-V 1.3 unified specification).</summary>
internal static class Spv
{
    // Opcodes.
    public const int OpName = 5;
    public const int OpExtension = 10;
    public const int OpExtInstImport = 11;
    public const int OpExtInst = 12;
    public const int OpMemoryModel = 14;
    public const int OpEntryPoint = 15;
    public const int OpExecutionMode = 16;
    public const int OpCapability = 17;
    public const int OpTypeVoid = 19;
    public const int OpTypeBool = 20;
    public const int OpTypeInt = 21;
    public const int OpTypeFloat = 22;
    public const int OpTypeVector = 23;
    public const int OpTypeMatrix = 24;
    public const int OpTypeImage = 25;
    public const int OpTypeSampler = 26;
    public const int OpTypeSampledImage = 27;
    public const int OpTypeArray = 28;
    public const int OpTypeRuntimeArray = 29;
    public const int OpTypeStruct = 30;
    public const int OpTypePointer = 32;
    public const int OpTypeFunction = 33;
    public const int OpConstantTrue = 41;
    public const int OpConstantFalse = 42;
    public const int OpConstant = 43;
    public const int OpConstantComposite = 44;
    public const int OpConstantNull = 46;
    public const int OpFunction = 54;
    public const int OpFunctionParameter = 55;
    public const int OpFunctionEnd = 56;
    public const int OpFunctionCall = 57;
    public const int OpVariable = 59;
    public const int OpLoad = 61;
    public const int OpStore = 62;
    public const int OpAccessChain = 65;
    public const int OpArrayLength = 68;
    public const int OpDecorate = 71;
    public const int OpMemberDecorate = 72;
    public const int OpVectorExtractDynamic = 77;
    public const int OpVectorShuffle = 79;
    public const int OpCompositeConstruct = 80;
    public const int OpCompositeExtract = 81;
    public const int OpTranspose = 84;
    public const int OpSampledImage = 86;
    public const int OpImageSampleImplicitLod = 87;
    public const int OpImageSampleExplicitLod = 88;
    public const int OpImageSampleDrefImplicitLod = 89;
    public const int OpImageSampleDrefExplicitLod = 90;
    public const int OpImageFetch = 95;
    public const int OpImageGather = 96;
    public const int OpImageDrefGather = 97;
    public const int OpImageRead = 98;
    public const int OpImageWrite = 99;
    public const int OpImageQuerySizeLod = 103;
    public const int OpImageQuerySize = 104;
    public const int OpImageQueryLevels = 106;
    public const int OpImageQuerySamples = 107;
    public const int OpConvertFToU = 109;
    public const int OpConvertFToS = 110;
    public const int OpConvertSToF = 111;
    public const int OpConvertUToF = 112;
    public const int OpQuantizeToF16 = 116;
    public const int OpBitcast = 124;
    public const int OpSNegate = 126;
    public const int OpFNegate = 127;
    public const int OpIAdd = 128;
    public const int OpFAdd = 129;
    public const int OpISub = 130;
    public const int OpFSub = 131;
    public const int OpIMul = 132;
    public const int OpFMul = 133;
    public const int OpUDiv = 134;
    public const int OpSDiv = 135;
    public const int OpFDiv = 136;
    public const int OpUMod = 137;
    public const int OpSRem = 138;
    public const int OpFRem = 140;
    public const int OpVectorTimesScalar = 142;
    public const int OpMatrixTimesScalar = 143;
    public const int OpVectorTimesMatrix = 144;
    public const int OpMatrixTimesVector = 145;
    public const int OpMatrixTimesMatrix = 146;
    public const int OpDot = 148;
    public const int OpAny = 154;
    public const int OpAll = 155;
    public const int OpLogicalEqual = 164;
    public const int OpLogicalNotEqual = 165;
    public const int OpLogicalOr = 166;
    public const int OpLogicalAnd = 167;
    public const int OpLogicalNot = 168;
    public const int OpSelect = 169;
    public const int OpIEqual = 170;
    public const int OpINotEqual = 171;
    public const int OpUGreaterThan = 172;
    public const int OpSGreaterThan = 173;
    public const int OpUGreaterThanEqual = 174;
    public const int OpSGreaterThanEqual = 175;
    public const int OpULessThan = 176;
    public const int OpSLessThan = 177;
    public const int OpULessThanEqual = 178;
    public const int OpSLessThanEqual = 179;
    public const int OpFOrdEqual = 180;
    public const int OpFUnordNotEqual = 183;
    public const int OpFOrdLessThan = 184;
    public const int OpFOrdGreaterThan = 186;
    public const int OpFOrdLessThanEqual = 188;
    public const int OpFOrdGreaterThanEqual = 190;
    public const int OpShiftRightLogical = 194;
    public const int OpShiftRightArithmetic = 195;
    public const int OpShiftLeftLogical = 196;
    public const int OpBitwiseOr = 197;
    public const int OpBitwiseXor = 198;
    public const int OpBitwiseAnd = 199;
    public const int OpNot = 200;
    public const int OpBitFieldInsert = 201;
    public const int OpBitFieldSExtract = 202;
    public const int OpBitFieldUExtract = 203;
    public const int OpBitReverse = 204;
    public const int OpBitCount = 205;
    public const int OpDPdx = 207;
    public const int OpDPdy = 208;
    public const int OpFwidth = 209;
    public const int OpDPdxFine = 210;
    public const int OpDPdyFine = 211;
    public const int OpFwidthFine = 212;
    public const int OpDPdxCoarse = 213;
    public const int OpDPdyCoarse = 214;
    public const int OpFwidthCoarse = 215;
    public const int OpControlBarrier = 224;
    public const int OpAtomicLoad = 227;
    public const int OpAtomicStore = 228;
    public const int OpAtomicExchange = 229;
    public const int OpAtomicCompareExchange = 230;
    public const int OpAtomicIAdd = 234;
    public const int OpAtomicISub = 235;
    public const int OpAtomicSMin = 236;
    public const int OpAtomicUMin = 237;
    public const int OpAtomicSMax = 238;
    public const int OpAtomicUMax = 239;
    public const int OpAtomicAnd = 240;
    public const int OpAtomicOr = 241;
    public const int OpAtomicXor = 242;
    public const int OpPhi = 245;
    public const int OpLoopMerge = 246;
    public const int OpSelectionMerge = 247;
    public const int OpLabel = 248;
    public const int OpBranch = 249;
    public const int OpBranchConditional = 250;
    public const int OpSwitch = 251;
    public const int OpKill = 252;
    public const int OpReturn = 253;
    public const int OpReturnValue = 254;
    public const int OpUnreachable = 255;
    public const int OpUndef = 1;
    public const int OpCopyObject = 83;
    public const int OpCopyLogical = 400;
    public const int OpIsNan = 156;
    public const int OpFOrdNotEqual = 182;
    public const int OpMemoryBarrier = 225;

    // Capabilities.
    public const int CapShader = 1;
    public const int CapSampleRateShading = 35;
    public const int CapClipDistance = 32;
    public const int CapSampled1D = 43;
    public const int CapImage1D = 44;
    public const int CapSampledCubeArray = 45;
    public const int CapStorageImageExtendedFormats = 49;
    public const int CapImageQuery = 50;
    public const int CapDerivativeControl = 51;

    // Storage classes.
    public const int ClassUniformConstant = 0;
    public const int ClassInput = 1;
    public const int ClassUniform = 2;
    public const int ClassOutput = 3;
    public const int ClassWorkgroup = 4;
    public const int ClassPrivate = 6;
    public const int ClassFunction = 7;
    public const int ClassStorageBuffer = 12;

    // Decorations.
    public const int DecBlock = 2;
    public const int DecColMajor = 5;
    public const int DecArrayStride = 6;
    public const int DecMatrixStride = 7;
    public const int DecBuiltIn = 11;
    public const int DecNoPerspective = 13;
    public const int DecFlat = 14;
    public const int DecCentroid = 16;
    public const int DecSample = 17;
    public const int DecInvariant = 18;
    public const int DecNonWritable = 24;
    public const int DecNonReadable = 25;
    public const int DecLocation = 30;
    public const int DecIndex = 32;
    public const int DecBinding = 33;
    public const int DecDescriptorSet = 34;
    public const int DecOffset = 35;

    // Built-ins.
    public const int BuiltInPosition = 0;
    public const int BuiltInClipDistance = 3;
    public const int BuiltInFragCoord = 15;
    public const int BuiltInFrontFacing = 17;
    public const int BuiltInSampleId = 18;
    public const int BuiltInSampleMask = 20;
    public const int BuiltInFragDepth = 22;
    public const int BuiltInNumWorkgroups = 24;
    public const int BuiltInWorkgroupId = 26;
    public const int BuiltInLocalInvocationId = 27;
    public const int BuiltInGlobalInvocationId = 28;
    public const int BuiltInLocalInvocationIndex = 29;
    public const int BuiltInVertexIndex = 42;
    public const int BuiltInInstanceIndex = 43;

    // Execution models and modes.
    public const int ModelVertex = 0;
    public const int ModelFragment = 4;
    public const int ModelGLCompute = 5;
    public const int ModeOriginUpperLeft = 7;
    public const int ModeDepthReplacing = 12;
    public const int ModeLocalSize = 17;

    // Scopes and memory semantics.
    public const int ScopeDevice = 1;
    public const int ScopeWorkgroup = 2;
    public const int SemAcquireRelease = 0x8;
    public const int SemUniformMemory = 0x40;
    public const int SemWorkgroupMemory = 0x100;
    public const int SemImageMemory = 0x800;

    // GLSL.std.450.
    public const int GlslRoundEven = 2;
    public const int GlslTrunc = 3;
    public const int GlslFAbs = 4;
    public const int GlslSAbs = 5;
    public const int GlslFSign = 6;
    public const int GlslSSign = 7;
    public const int GlslFloor = 8;
    public const int GlslCeil = 9;
    public const int GlslFract = 10;
    public const int GlslRadians = 11;
    public const int GlslDegrees = 12;
    public const int GlslSin = 13;
    public const int GlslCos = 14;
    public const int GlslTan = 15;
    public const int GlslAsin = 16;
    public const int GlslAcos = 17;
    public const int GlslAtan = 18;
    public const int GlslSinh = 19;
    public const int GlslCosh = 20;
    public const int GlslTanh = 21;
    public const int GlslAsinh = 22;
    public const int GlslAcosh = 23;
    public const int GlslAtanh = 24;
    public const int GlslAtan2 = 25;
    public const int GlslPow = 26;
    public const int GlslExp = 27;
    public const int GlslLog = 28;
    public const int GlslExp2 = 29;
    public const int GlslLog2 = 30;
    public const int GlslSqrt = 31;
    public const int GlslInverseSqrt = 32;
    public const int GlslDeterminant = 33;
    public const int GlslModfStruct = 36;
    public const int GlslFMin = 37;
    public const int GlslUMin = 38;
    public const int GlslSMin = 39;
    public const int GlslFMax = 40;
    public const int GlslUMax = 41;
    public const int GlslSMax = 42;
    public const int GlslFClamp = 43;
    public const int GlslUClamp = 44;
    public const int GlslSClamp = 45;
    public const int GlslFMix = 46;
    public const int GlslStep = 48;
    public const int GlslSmoothStep = 49;
    public const int GlslFma = 50;
    public const int GlslFrexpStruct = 52;
    public const int GlslLdexp = 53;
    public const int GlslPackSnorm4x8 = 54;
    public const int GlslPackUnorm4x8 = 55;
    public const int GlslPackSnorm2x16 = 56;
    public const int GlslPackUnorm2x16 = 57;
    public const int GlslPackHalf2x16 = 58;
    public const int GlslUnpackSnorm2x16 = 60;
    public const int GlslUnpackUnorm2x16 = 61;
    public const int GlslUnpackHalf2x16 = 62;
    public const int GlslUnpackSnorm4x8 = 63;
    public const int GlslUnpackUnorm4x8 = 64;
    public const int GlslLength = 66;
    public const int GlslDistance = 67;
    public const int GlslCross = 68;
    public const int GlslNormalize = 69;
    public const int GlslFaceForward = 70;
    public const int GlslReflect = 71;
    public const int GlslRefract = 72;
    public const int GlslFindILsb = 73;
    public const int GlslFindSMsb = 74;
    public const int GlslFindUMsb = 75;
}

/// <summary>
/// A SPIR-V module under construction: id allocation, instruction sections in the order the specification requires, and deduplicated types and
/// constants. Words are little-endian 32-bit; <see cref="ToWords"/> and <see cref="ToBytes"/> add the five-word header.
/// </summary>
internal sealed class SpirvModule
{
    private readonly List<uint> _extensions = [];
    private readonly List<uint> _imports = [];
    private readonly List<uint> _memoryModel = [];
    private readonly List<uint> _entryPoints = [];
    private readonly List<uint> _executionModes = [];
    private readonly List<uint> _debug = [];
    private readonly List<uint> _annotations = [];
    private readonly List<uint> _globals = [];
    private readonly List<uint> _functions = [];
    private readonly SortedSet<int> _capabilities = [];
    private readonly HashSet<string> _extensionNames = new(StringComparer.Ordinal);
    private readonly Dictionary<string, uint> _unique = new(StringComparer.Ordinal);
    private uint _next = 1;

    public SpirvModule(int minor)
    {
        Minor = minor;
    }

    public int Minor { get; }

    public uint NewId() => _next++;

    public void Capability(int capability) => _capabilities.Add(capability);

    public void Extension(string name)
    {
        if (_extensionNames.Add(name))
        {
            Emit(_extensions, Spv.OpExtension, Words(name));
        }
    }

    public uint ImportGlsl()
    {
        if (_unique.TryGetValue("glsl", out var id))
        {
            return id;
        }

        id = NewId();
        var operands = new List<uint> { id };
        operands.AddRange(Words("GLSL.std.450"));
        Emit(_imports, Spv.OpExtInstImport, operands);
        _unique["glsl"] = id;
        return id;
    }

    public void MemoryModel() => Emit(_memoryModel, Spv.OpMemoryModel, 0u, 1u);

    public void EntryPoint(int model, uint function, string name, IReadOnlyList<uint> interfaces)
    {
        var operands = new List<uint> { (uint)model, function };
        operands.AddRange(Words(name));
        operands.AddRange(interfaces);
        Emit(_entryPoints, Spv.OpEntryPoint, operands);
    }

    public void ExecutionMode(uint function, int mode, params uint[] literals)
    {
        var operands = new List<uint> { function, (uint)mode };
        operands.AddRange(literals);
        Emit(_executionModes, Spv.OpExecutionMode, operands);
    }

    public void Name(uint id, string name)
    {
        var operands = new List<uint> { id };
        operands.AddRange(Words(name));
        Emit(_debug, Spv.OpName, operands);
    }

    public void Decorate(uint target, int decoration, params uint[] operands)
    {
        var list = new List<uint> { target, (uint)decoration };
        list.AddRange(operands);
        Emit(_annotations, Spv.OpDecorate, list);
    }

    public void MemberDecorate(uint structure, int member, int decoration, params uint[] operands)
    {
        var list = new List<uint> { structure, (uint)member, (uint)decoration };
        list.AddRange(operands);
        Emit(_annotations, Spv.OpMemberDecorate, list);
    }

    /// <summary>Emits a type, constant or global variable once per distinct <paramref name="key"/>; returns its id.</summary>
    public uint Unique(string key, int op, bool hasResultType, uint resultType, params uint[] operands)
    {
        if (_unique.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var id = NewId();
        var list = new List<uint>();
        if (hasResultType)
        {
            list.Add(resultType);
        }

        list.Add(id);
        list.AddRange(operands);
        Emit(_globals, op, list);
        _unique[key] = id;
        return id;
    }

    /// <summary>Emits a type that has an id but no result type, such as <c>OpTypeVector</c>: <c>op id operands...</c>.</summary>
    public uint Type(string key, int op, params uint[] operands)
    {
        if (_unique.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var id = NewId();
        var list = new List<uint> { id };
        list.AddRange(operands);
        Emit(_globals, op, list);
        _unique[key] = id;
        return id;
    }

    /// <summary>Emits a global (module-scope) variable.</summary>
    public uint GlobalVariable(uint pointerType, int storageClass, uint? initializer = null)
    {
        var id = NewId();
        var list = new List<uint> { pointerType, id, (uint)storageClass };
        if (initializer is { } init)
        {
            list.Add(init);
        }

        Emit(_globals, Spv.OpVariable, list);
        return id;
    }

    public void Function(IReadOnlyList<uint> words) => _functions.AddRange(words);

    public uint[] ToWords(int bound = 0)
    {
        var body = new List<uint>();
        foreach (var capability in _capabilities)
        {
            Emit(body, Spv.OpCapability, (uint)capability);
        }

        body.AddRange(_extensions);
        body.AddRange(_imports);
        body.AddRange(_memoryModel);
        body.AddRange(_entryPoints);
        body.AddRange(_executionModes);
        body.AddRange(_debug);
        body.AddRange(_annotations);
        body.AddRange(_globals);
        body.AddRange(_functions);

        var words = new uint[5 + body.Count];
        words[0] = 0x07230203u;
        words[1] = (uint)((1 << 16) | (Minor << 8));
        words[2] = 0;
        words[3] = Math.Max(_next, (uint)bound);
        words[4] = 0;
        body.CopyTo(words, 5);
        return words;
    }

    public byte[] ToBytes()
    {
        var words = ToWords();
        var bytes = new byte[words.Length * 4];
        for (var i = 0; i < words.Length; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * 4), words[i]);
        }

        return bytes;
    }

    public static void Emit(List<uint> section, int op, params uint[] operands)
    {
        section.Add((uint)((operands.Length + 1) << 16 | op));
        section.AddRange(operands);
    }

    public static void Emit(List<uint> section, int op, IReadOnlyList<uint> operands)
    {
        section.Add((uint)((operands.Count + 1) << 16 | op));
        section.AddRange(operands);
    }

    /// <summary>A literal string as nul-terminated UTF-8 packed into little-endian words.</summary>
    public static uint[] Words(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var words = new uint[bytes.Length / 4 + 1];
        for (var i = 0; i < bytes.Length; i++)
        {
            words[i / 4] |= (uint)bytes[i] << (8 * (i % 4));
        }

        return words;
    }
}
