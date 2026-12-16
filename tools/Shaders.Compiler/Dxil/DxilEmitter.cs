using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Shaders.Compiler.Dxil;

namespace DotNetGE.Shaders.Compiler;

/// <summary>
/// Lowers the typed IR of one entry point to DXIL: LLVM 3.7 IR in the dialect the DXC validator reads. Every IR value is a flat array of scalars; user
/// functions are inlined into the entry point; memory is an alloca per scalar (locals, private variables), a raw buffer (storage) or a constant buffer
/// (uniform). The parts the container derives from the module (signatures, pipeline state validation) are computed from the instructions that remain.
/// </summary>
internal sealed partial class DxilEmitter
{
    /// <summary>Thrown after a diagnostic has been reported, to stop lowering the entry point.</summary>
    private sealed class Abort : Exception
    {
    }

    private readonly IrModule _ir;
    private readonly DiagnosticBag _bag;
    private readonly IrEntryPoint _entry;
    private readonly LlvmModule _m = new();
    private readonly HashSet<string> _reported = [];

    private readonly LlvmType _void;
    private readonly LlvmType _i1;
    private readonly LlvmType _i8;
    private readonly LlvmType _i32;
    private readonly LlvmType _f32;
    private readonly LlvmType _handleType;

    private LlvmFunction _fn = null!;
    private int _block;
    private ControlNode? _control;
    private readonly List<LlvmInst> _allocas = [];
    private readonly Dictionary<string, LlvmFunction> _declared = new(StringComparer.Ordinal);

    public DxilEmitter(IrModule ir, DiagnosticBag bag, IrEntryPoint entry)
    {
        _ir = ir;
        _bag = bag;
        _entry = entry;
        _void = _m.Types.Get(LlvmKind.Void);
        _i1 = _m.Types.Get(LlvmKind.I1);
        _i8 = _m.Types.Get(LlvmKind.I8);
        _i32 = _m.Types.Get(LlvmKind.I32);
        _f32 = _m.Types.Get(LlvmKind.Float);
        _handleType = _m.Types.Struct("dx.types.Handle", _m.Types.Ptr(_i8));
    }

    // ---- diagnostics -------------------------------------------------------------------------------------------------------------

    private void Report(DiagnosticDescriptor descriptor, SourceSpan span, string message)
    {
        if (_reported.Add(descriptor.Code + ":" + span.Start + ":" + message))
        {
            _bag.Report(descriptor, span, message);
        }
    }

    /// <summary>Reports a construct the backend does not lower and stops: the output would be wrong, so there is none.</summary>
    private Exception Unsupported(SourceSpan span, string message)
    {
        Report(Diagnostics.UnsupportedConstruct, span, message);
        return new Abort();
    }

    private Exception Fail(DiagnosticDescriptor descriptor, SourceSpan span, string message)
    {
        Report(descriptor, span, message);
        return new Abort();
    }

    // ---- entry -------------------------------------------------------------------------------------------------------------------

    public DxilShader? Run()
    {
        try
        {
            return Lower();
        }
        catch (Abort)
        {
            return null;
        }
    }

    private DxilShader Lower()
    {
        var function = _entry.Function;
        if (_entry.WorkgroupSize is { } size && size.Contains(0))
        {
            throw Unsupported(function.Span, "A workgroup size that depends on an override has no DXIL lowering in V1 (there are no pipeline-overridable constants, ADR 0009).");
        }

        var functionType = _m.Types.Func(_void, []);
        _fn = new LlvmFunction { Name = _entry.Name, FnType = functionType, Type = _m.Types.Ptr(functionType) };
        _m.Functions.Add(_fn);
        _fn.Blocks.Add([]);
        _block = 0;

        var info = new ShaderInfo
        {
            Kind = _entry.Stage switch { ShaderStage.Fragment => 0, ShaderStage.Vertex => 1, _ => 5 },
            EntryName = _entry.Name,
            NumThreads = _entry.Stage == ShaderStage.Compute ? (_entry.WorkgroupSize ?? [1, 1, 1]) : [0, 0, 0],
        };

        var globals = UsedGlobals(function);
        BuildResources(info, globals);
        DeclareFirstInstance(info);
        BuildSignature(info);
        CreateHandles();
        InitializePrivates(globals);

        var arguments = LoadEntryInputs(function);
        var result = InlineFunction(function, arguments);
        StoreOutputs(info, result);
        Add("ret", _void, 0);

        return Finish(info);
    }

    private IEnumerable<IrFunction> Reachable(IrFunction root)
    {
        var seen = new HashSet<IrFunction> { root };
        var work = new Stack<IrFunction>();
        work.Push(root);
        while (work.Count > 0)
        {
            var function = work.Pop();
            yield return function;
            foreach (var callee in function.Callees)
            {
                if (seen.Add(callee))
                {
                    work.Push(callee);
                }
            }
        }
    }

    private List<IrVariable> UsedGlobals(IrFunction root)
    {
        var used = new HashSet<IrVariable>();
        foreach (var function in Reachable(root))
        {
            used.UnionWith(function.GlobalsUsed);
        }

        return _ir.Globals.Where(g => g.Kind == VariableKind.GlobalVar && used.Contains(g)).ToList();
    }

    // ---- instruction building ----------------------------------------------------------------------------------------------------

    private static readonly Dictionary<string, int> s_binary = new(StringComparer.Ordinal)
    {
        ["add"] = 0,
        ["sub"] = 1,
        ["mul"] = 2,
        ["udiv"] = 3,
        ["sdiv"] = 4,
        ["urem"] = 5,
        ["srem"] = 6,
        ["shl"] = 7,
        ["lshr"] = 8,
        ["ashr"] = 9,
        ["and"] = 10,
        ["or"] = 11,
        ["xor"] = 12,
        ["fadd"] = 0,
        ["fsub"] = 1,
        ["fmul"] = 2,
        ["fdiv"] = 4,
        ["frem"] = 6,
    };

    private static readonly Dictionary<string, int> s_cast = new(StringComparer.Ordinal)
    {
        ["trunc"] = 0,
        ["zext"] = 1,
        ["sext"] = 2,
        ["fptoui"] = 3,
        ["fptosi"] = 4,
        ["uitofp"] = 5,
        ["sitofp"] = 6,
        ["bitcast"] = 11,
    };

    private static readonly Dictionary<string, int> s_predicates = new(StringComparer.Ordinal)
    {
        ["eq"] = 32,
        ["ne"] = 33,
        ["ugt"] = 34,
        ["uge"] = 35,
        ["ult"] = 36,
        ["ule"] = 37,
        ["sgt"] = 38,
        ["sge"] = 39,
        ["slt"] = 40,
        ["sle"] = 41,
        ["oeq"] = 1,
        ["ogt"] = 2,
        ["oge"] = 3,
        ["olt"] = 4,
        ["ole"] = 5,
        ["one"] = 6,
        ["une"] = 14,
    };

    private List<LlvmInst> Current => _fn.Blocks[_block];

    private LlvmInst Add(string op, LlvmType type, int sub, params LlvmValue[] operands)
    {
        var instruction = new LlvmInst { Op = op, Type = type, Sub = sub, Ops = operands, Control = _control };
        Current.Add(instruction);
        return instruction;
    }

    private LlvmConst CI(long value) => _m.Int(_i32, value);

    private LlvmConst CF(float value) => _m.Float(value);

    private LlvmConst CB(bool value) => _m.Int(_i1, value ? 1 : 0);

    private LlvmConst C8(long value) => _m.Int(_i8, value);

    private LlvmConst UndefI32 => _m.Undef(_i32);

    private LlvmConst UndefF32 => _m.Undef(_f32);

    private LlvmValue Bin(string op, LlvmValue left, LlvmValue right) => Add(op, left.Type, s_binary[op], left, right);

    private LlvmValue ICmp(string predicate, LlvmValue left, LlvmValue right) => Add("icmp", _i1, s_predicates[predicate], left, right);

    private LlvmValue FCmp(string predicate, LlvmValue left, LlvmValue right) => Add("fcmp", _i1, s_predicates[predicate], left, right);

    private LlvmValue Sel(LlvmValue condition, LlvmValue whenTrue, LlvmValue whenFalse) => Add("select", whenTrue.Type, 0, condition, whenTrue, whenFalse);

    private LlvmValue Cast(string op, LlvmValue value, LlvmType type) => Add(op, type, s_cast[op], value).WithTarget(type);

    private LlvmValue FNeg(LlvmValue value) => Bin("fsub", _m.Float(-0f), value);

    private LlvmValue ExtractValue(LlvmValue aggregate, int index, LlvmType type) => Add("extractvalue", type, index, aggregate);

    // ---- blocks ------------------------------------------------------------------------------------------------------------------

    private int NewBlock()
    {
        _fn.Blocks.Add([]);
        return _fn.Blocks.Count - 1;
    }

    private void SetBlock(int block) => _block = block;

    private bool Terminated => Current.Count > 0 && Current[^1].Op is "br" or "ret";

    private void Br(int target)
    {
        var instruction = Add("br", _void, 0);
        instruction.Blocks = [target];
    }

    private void CondBr(LlvmValue condition, int whenTrue, int whenFalse)
    {
        var instruction = Add("br", _void, 0, condition);
        instruction.Blocks = [whenTrue, whenFalse];
    }

    private LlvmInst Alloca(LlvmType type)
    {
        var instruction = new LlvmInst { Op = "alloca", Type = _m.Types.Ptr(type), Ty2 = type, Ops = [CI(1)] };
        _allocas.Add(instruction);
        return instruction;
    }

    private LlvmValue Load(LlvmValue pointer) => Add("load", pointer.Type.Elem!, 0, pointer);

    private void Store(LlvmValue pointer, LlvmValue value) => Add("store", _void, 0, pointer, value);

    // ---- DXIL operations ---------------------------------------------------------------------------------------------------------

    private LlvmFunction Declare(string name, LlvmType returns, string attributes, IReadOnlyList<LlvmType> parameters)
    {
        if (!_declared.TryGetValue(name, out var function))
        {
            var type = _m.Types.Func(returns, [.. parameters]);
            function = new LlvmFunction { Name = name, FnType = type, Type = _m.Types.Ptr(type), IsDecl = true, Attrs = attributes };
            _declared[name] = function;
            _m.Functions.Add(function);
        }

        return function;
    }

    private LlvmInst Call(LlvmFunction function, params LlvmValue[] arguments)
    {
        var instruction = new LlvmInst { Op = "call", Type = function.FnType.Ret!, Callee = function, Ops = arguments, Control = _control };
        Current.Add(instruction);
        return instruction;
    }

    /// <summary>A <c>dx.op</c> call: the function is named by the operation class and the overload, its first argument is the opcode.</summary>
    private LlvmInst DxOp(string operationClass, string overload, LlvmType returns, string attributes, int opcode, params LlvmValue[] arguments)
    {
        var all = new LlvmValue[arguments.Length + 1];
        all[0] = CI(opcode);
        arguments.CopyTo(all, 1);
        var name = overload.Length == 0 ? "dx.op." + operationClass : "dx.op." + operationClass + "." + overload;
        var function = Declare(name, returns, attributes, all.Select(a => a.Type).ToList());
        return Call(function, all);
    }

    private const string Pure = "nounwind readnone";
    private const string Reads = "nounwind readonly";
    private const string Effect = "nounwind";

    private LlvmType ResultType(string name, LlvmType element, int count, bool status)
    {
        var elements = Enumerable.Repeat(element, count).ToList();
        if (status)
        {
            elements.Add(_i32);
        }

        return _m.Types.Struct(name, [.. elements]);
    }

    private LlvmType ResRet(ScalarKind kind) => kind == ScalarKind.F32
        ? ResultType("dx.types.ResRet.f32", _f32, 4, true)
        : ResultType("dx.types.ResRet.i32", _i32, 4, true);

    private LlvmType CBufRet(ScalarKind kind) => kind == ScalarKind.F32
        ? ResultType("dx.types.CBufRet.f32", _f32, 4, false)
        : ResultType("dx.types.CBufRet.i32", _i32, 4, false);

    private static string Overload(ScalarKind kind) => kind == ScalarKind.F32 ? "f32" : "i32";

    private LlvmType Machine(ScalarKind kind) => kind switch
    {
        ScalarKind.Bool => _i1,
        ScalarKind.F32 => _f32,
        _ => _i32,
    };

    // ---- finishing ---------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Drops what dead code elimination left unreferenced: the resources nothing creates a handle for (the remaining ones are renumbered per class, as
    /// the ranges are dense) and the declarations nothing calls.
    /// </summary>
    private void PruneUnused(ShaderInfo info)
    {
        var calls = _fn.Blocks.SelectMany(b => b).Where(i => i.Op == "call").ToList();
        var handles = calls.Where(c => c.Callee!.Name == "dx.op.createHandle").ToList();
        var used = handles.Select(h => (Class: (int)((LlvmConst)h.Ops[1]).Int, Range: (int)((LlvmConst)h.Ops[2]).Int)).ToHashSet();
        info.Resources.RemoveAll(r => !used.Contains((r.Class, r.RangeId)));
        var renumbered = new Dictionary<(int, int), int>();
        foreach (var group in info.Resources.GroupBy(r => r.Class))
        {
            var next = 0;
            foreach (var resource in group.OrderBy(r => r.RangeId))
            {
                renumbered[(resource.Class, resource.RangeId)] = next;
                resource.RangeId = next++;
            }
        }

        foreach (var handle in handles)
        {
            var key = ((int)((LlvmConst)handle.Ops[1]).Int, (int)((LlvmConst)handle.Ops[2]).Int);
            handle.Ops[2] = CI(renumbered[key]);
        }

        var called = calls.Select(c => c.Callee!).ToHashSet();
        _m.Functions.RemoveAll(f => f.IsDecl && !called.Contains(f));
    }

    private DxilShader Finish(ShaderInfo info)
    {
        // The allocas go first in the entry block.
        _fn.Blocks[0].InsertRange(0, _allocas);

        DxilOptimizer.RemoveDead(_fn);
        PruneUnused(info);
        DxilAnalysis.Run(_fn, info);

        var flags = 0UL;
        if (info.Resources.Any(r => r.Class is 0 or 1 && r.Kind is 11 or 12))
        {
            flags |= 0x10;
        }

        BuildMetadata(info, flags);
        var bitcode = LlvmBitcode.Write(_m);

        var header = new byte[24];
        BinaryPrimitives.WriteUInt32LittleEndian(header, (uint)((info.Kind << 16) | (info.Major << 4) | info.Minor));
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), (uint)((header.Length + bitcode.Length + 3) / 4));
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8), 0x4c495844);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(12), 0x100);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(16), 16);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(20), (uint)bitcode.Length);
        var program = new byte[(header.Length + bitcode.Length + 3) & ~3];
        header.CopyTo(program, 0);
        bitcode.CopyTo(program, header.Length);

        var container = new DxilContainer();
        container.Parts.Add(("SFI0", new byte[8]));
        container.Parts.Add(("ISG1", DxilSignature.Write(info.Inputs, isInput: true)));
        container.Parts.Add(("OSG1", DxilSignature.Write(info.Outputs, isInput: false)));
        container.Parts.Add(("PSV0", DxilPipelineState.Write(info)));
        container.Parts.Add(("DXIL", program));
        return new DxilShader(_entry.Name, _entry.Stage, container.Build());
    }

    private MdNode ResourceNode(ResourceInfo resource, LlvmType pointer)
    {
        var undef = _m.Val(_m.Undef(pointer));
        List<Md?> common =
        [
            _m.I32(resource.RangeId),
            undef,
            _m.Str(resource.Name),
            _m.I32(resource.Space),
            _m.I32(resource.LowerBound),
            _m.I32(resource.Count),
        ];
        switch (resource.Class)
        {
            case 0:
                common.Add(_m.I32(resource.Kind));
                common.Add(_m.I32(0));
                common.Add(resource.Kind is 11 or 12 ? null : LlvmModule.Node(_m.I32(0), _m.I32(resource.ComponentType)));
                break;
            case 1:
                common.Add(_m.I32(resource.Kind));
                common.Add(_m.I1(false));
                common.Add(_m.I1(false));
                common.Add(_m.I1(false));
                common.Add(resource.Kind is 11 or 12 ? null : LlvmModule.Node(_m.I32(0), _m.I32(resource.ComponentType)));
                break;
            case 2:
                common.Add(_m.I32(resource.CbufferBytes));
                common.Add(null);
                break;
            default:
                common.Add(_m.I32(resource.Kind));
                common.Add(null);
                break;
        }

        return new MdNode { Ops = common };
    }

    private MdNode? SignatureNode(List<SigElement> elements)
    {
        if (elements.Count == 0)
        {
            return null;
        }

        var nodes = new List<Md?>();
        foreach (var element in elements)
        {
            nodes.Add(LlvmModule.Node(
                _m.I32(element.Id),
                _m.Str(element.Name),
                _m.Val(C8(element.Component)),
                _m.Val(C8(element.Kind)),
                LlvmModule.Node(_m.I32(element.Index)),
                _m.Val(C8(element.Interpolation)),
                _m.I32(element.Rows),
                _m.Val(C8(element.Cols)),
                _m.I32(element.StartRow),
                _m.Val(C8(element.StartCol)),
                LlvmModule.Node(_m.I32(3), _m.I32(element.Usage))));
        }

        return new MdNode { Ops = nodes };
    }

    private void BuildMetadata(ShaderInfo info, ulong flags)
    {
        _m.Named.Add(("dx.version", [LlvmModule.Node(_m.I32(1), _m.I32(0))]));
        _m.Named.Add(("dx.valver", [LlvmModule.Node(_m.I32(1), _m.I32(8))]));
        var stage = info.Kind switch { 0 => "ps", 1 => "vs", _ => "cs" };
        _m.Named.Add(("dx.shaderModel", [LlvmModule.Node(_m.Str(stage), _m.I32(info.Major), _m.I32(info.Minor))]));

        MdNode? resources = null;
        if (info.Resources.Count > 0)
        {
            MdNode? Class(int resourceClass)
            {
                var members = info.Resources.Where(r => r.Class == resourceClass).Select(r => (Md?)ResourceNode(r, _m.Types.Ptr(r.Type!))).ToList();
                return members.Count == 0 ? null : new MdNode { Ops = members };
            }

            resources = new MdNode { Ops = [Class(0), Class(1), Class(2), Class(3)] };
            _m.Named.Add(("dx.resources", [resources]));
        }

        MdNode? signatures = null;
        if (info.Inputs.Count + info.Outputs.Count > 0)
        {
            signatures = LlvmModule.Node(SignatureNode(info.Inputs), SignatureNode(info.Outputs), null);
        }

        var properties = new List<Md?>();
        if (flags != 0)
        {
            properties.Add(_m.I32(0));
            properties.Add(_m.I64((long)flags));
        }

        if (info.Kind == 5)
        {
            properties.Add(_m.I32(4));
            properties.Add(LlvmModule.Node(_m.I32(info.NumThreads[0]), _m.I32(info.NumThreads[1]), _m.I32(info.NumThreads[2])));
        }

        var entry = LlvmModule.Node(_m.Val(_fn), _m.Str(_entry.Name), signatures, resources, properties.Count == 0 ? null : new MdNode { Ops = properties });
        _m.Named.Add(("dx.entryPoints", [entry]));

        if (info.Kind != 5)
        {
            var state = DxilPipelineState.ViewIdState(info);
            var array = _m.Types.Arr(state.Count, _i32);
            _m.Named.Add(("dx.viewIdState", [LlvmModule.Node(_m.Val(_m.Data(array, state)))]));
        }
    }
}

internal static class LlvmInstExtensions
{
    /// <summary>Records the destination type of a cast (the writer reads it from <see cref="LlvmInst.Ty2"/>).</summary>
    public static LlvmInst WithTarget(this LlvmInst instruction, LlvmType type)
    {
        instruction.Ty2 = type;
        return instruction;
    }
}
