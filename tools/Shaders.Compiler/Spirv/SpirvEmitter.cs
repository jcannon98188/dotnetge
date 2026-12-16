using System;
using System.Collections.Generic;
using System.Linq;

namespace DotNetGE.Shaders.Compiler;

/// <summary>
/// Lowers one accepted <see cref="IrModule"/> to a SPIR-V module. The module is built lazily from the entry points: a function, a resource or a type
/// is declared when the first thing that needs it is emitted, so a Variant's module holds exactly what its entry points reach.
/// </summary>
internal sealed partial class SpirvEmitter
{
    /// <summary>One step of an access chain: the index id and its value when it is a constant (a struct member needs one; arrayLength reads it).</summary>
    private readonly record struct PlaceIndex(uint Id, int? Constant);

    /// <summary>
    /// A location in memory, lowered lazily: a variable (or pointer parameter) and the access chain below it. Keeping the chain symbolic lets a
    /// store, a load, an atomic or a pointer argument each decide how to use it.
    /// </summary>
    private sealed class Place
    {
        public Place(uint baseId, int storageClass, IrType store, IReadOnlyList<PlaceIndex>? indexes = null)
        {
            Base = baseId;
            Class = storageClass;
            Store = store;
            Indexes = indexes ?? [];
        }

        public uint Base { get; }

        public int Class { get; }

        /// <summary>The WGSL type of the memory the place designates.</summary>
        public IrType Store { get; }

        public IReadOnlyList<PlaceIndex> Indexes { get; }

        public Place Push(PlaceIndex index, IrType store) => new(Base, Class, store, [.. Indexes, index]);
    }

    private readonly IrModule _ir;
    private readonly DiagnosticBag _bag;
    private readonly SpirvModule _m;
    private readonly int _minor;

    private readonly Dictionary<IrFunction, uint> _functionIds = [];
    private readonly Queue<IrFunction> _pending = new();
    private readonly Dictionary<IrVariable, Place> _globals = [];
    private readonly Dictionary<int, uint> _builtinInputs = [];
    private readonly HashSet<string> _reported = new(StringComparer.Ordinal);

    // The function being emitted.
    private List<uint> _code = [];
    private List<uint> _locals = [];
    private uint _entryLabel;
    private uint _block;
    private bool _terminated;
    private readonly Dictionary<IrVariable, uint> _values = [];
    private readonly Dictionary<IrVariable, Place> _places = [];
    private readonly Stack<uint> _breaks = new();
    private readonly Stack<uint> _continues = new();
    private readonly Stack<uint> _headers = new();

    public SpirvEmitter(IrModule ir, DiagnosticBag bag, SpirvOptions options)
    {
        _ir = ir;
        _bag = bag;
        _minor = options.MinorVersion;
        _m = new SpirvModule(options.MinorVersion);
    }

    public uint[] Run()
    {
        _m.Capability(Spv.CapShader);
        _m.MemoryModel();
        foreach (var entry in _ir.EntryPoints)
        {
            EmitEntryPoint(entry);
        }

        while (_pending.Count > 0)
        {
            EmitFunction(_pending.Dequeue());
        }

        return _m.ToWords();
    }

    // ---- diagnostics -------------------------------------------------------------------------------------------------------------

    private void Unsupported(SourceSpan span, string message) => Report(Diagnostics.UnsupportedConstruct, span, message);

    private void Report(DiagnosticDescriptor descriptor, SourceSpan span, string message)
    {
        if (_reported.Add(descriptor.Code + ":" + span.Start + ":" + message))
        {
            _bag.Report(descriptor, span, message);
        }
    }

    // ---- function building -------------------------------------------------------------------------------------------------------

    private void BeginFunction()
    {
        _code = [];
        _locals = [];
        _entryLabel = _m.NewId();
        _block = _entryLabel;
        _terminated = false;
        _values.Clear();
        _places.Clear();
        _breaks.Clear();
        _continues.Clear();
        _headers.Clear();
    }

    private void Emit(int op, params uint[] operands) => SpirvModule.Emit(_code, op, operands);

    private void Emit(int op, IReadOnlyList<uint> operands) => SpirvModule.Emit(_code, op, operands);

    /// <summary>Emits an instruction with a result id and returns the id.</summary>
    private uint Op(int op, uint type, params uint[] operands)
    {
        var id = _m.NewId();
        var words = new uint[operands.Length + 2];
        words[0] = type;
        words[1] = id;
        operands.CopyTo(words, 2);
        SpirvModule.Emit(_code, op, words);
        return id;
    }

    private uint Op(int op, uint type, IReadOnlyList<uint> operands) => Op(op, type, operands.ToArray());

    private void Label(uint id)
    {
        Emit(Spv.OpLabel, id);
        _block = id;
        _terminated = false;
    }

    private void Branch(uint target)
    {
        Emit(Spv.OpBranch, target);
        _terminated = true;
    }

    private void BranchConditional(uint condition, uint whenTrue, uint whenFalse)
    {
        Emit(Spv.OpBranchConditional, condition, whenTrue, whenFalse);
        _terminated = true;
    }

    /// <summary>A function-local variable; every one is declared in the entry block, as SPIR-V requires.</summary>
    private uint NewLocal(IrType type)
    {
        var id = _m.NewId();
        SpirvModule.Emit(_locals, Spv.OpVariable, PtrId(Spv.ClassFunction, TypeId(type)), id, (uint)Spv.ClassFunction);
        return id;
    }

    private void FinishFunction(uint id, uint returnType, IReadOnlyList<(uint Type, uint Id)> parameters, bool returnsValue)
    {
        if (!_terminated)
        {
            Emit(returnsValue ? Spv.OpUnreachable : Spv.OpReturn);
        }

        var words = new List<uint>();
        var functionType = _m.Type("fn:" + returnType + ":" + string.Join(",", parameters.Select(p => p.Type)), Spv.OpTypeFunction, [returnType, .. parameters.Select(p => p.Type)]);
        SpirvModule.Emit(words, Spv.OpFunction, returnType, id, 0u, functionType);
        foreach (var (type, parameter) in parameters)
        {
            SpirvModule.Emit(words, Spv.OpFunctionParameter, type, parameter);
        }

        SpirvModule.Emit(words, Spv.OpLabel, _entryLabel);
        words.AddRange(_locals);
        words.AddRange(_code);
        SpirvModule.Emit(words, Spv.OpFunctionEnd);
        _m.Function(words);
    }

    private uint FunctionId(IrFunction function)
    {
        if (!_functionIds.TryGetValue(function, out var id))
        {
            id = _m.NewId();
            _functionIds[function] = id;
            _pending.Enqueue(function);
        }

        return id;
    }

    private void EmitFunction(IrFunction function)
    {
        BeginFunction();
        var parameters = new List<(uint Type, uint Id)>();
        foreach (var parameter in function.Parameters)
        {
            var id = _m.NewId();
            if (parameter.Type is PointerType pointer)
            {
                // Logical addressing only lets a call pass a variable or a pointer parameter, never an access chain, so a pointer parameter is
                // always a pointer to Function memory and the caller copies the pointee in and out (see Call).
                parameters.Add((PtrId(Spv.ClassFunction, TypeId(pointer.Store)), id));
                _places[parameter] = new Place(id, Spv.ClassFunction, pointer.Store);
            }
            else
            {
                parameters.Add((TypeId(parameter.Type), id));
                _values[parameter] = id;
            }
        }

        Block(function.Body);
        var functionId = _functionIds[function];
        FinishFunction(functionId, TypeId(function.ReturnType), parameters, function.ReturnType is not VoidType);
        _m.Name(functionId, function.Name);
    }

    private static int ClassOf(AddressSpace space) => space switch
    {
        AddressSpace.Function => Spv.ClassFunction,
        AddressSpace.Private => Spv.ClassPrivate,
        AddressSpace.Workgroup => Spv.ClassWorkgroup,
        AddressSpace.Uniform => Spv.ClassUniform,
        AddressSpace.Storage => Spv.ClassStorageBuffer,
        _ => Spv.ClassUniformConstant,
    };

    // ---- entry points ------------------------------------------------------------------------------------------------------------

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

    /// <summary>The module-scope variables the entry point reaches, in module declaration order.</summary>
    private List<IrVariable> UsedGlobals(IrFunction root)
    {
        var used = new HashSet<IrVariable>();
        foreach (var function in Reachable(root))
        {
            used.UnionWith(function.GlobalsUsed);
        }

        return _ir.Globals.Where(g => used.Contains(g)).ToList();
    }

    private void EmitEntryPoint(IrEntryPoint entry)
    {
        var function = entry.Function;
        if (entry.WorkgroupSize is { } size && size.Contains(0))
        {
            Unsupported(function.Span, "A workgroup size that depends on an override has no SPIR-V lowering in V1 (there are no override or specialization constants).");
            return;
        }

        var userFunction = FunctionId(function);
        var interfaces = new List<uint>();
        _builtinInputs.Clear();
        BeginFunction();

        InitializeGlobals(entry, interfaces);

        var arguments = new List<uint>();
        var inputIndex = 0;
        foreach (var parameter in function.Parameters)
        {
            if (parameter.Type is StructType structure)
            {
                var members = new List<uint>();
                foreach (var _ in structure.Members)
                {
                    members.Add(LoadInput(entry, entry.Inputs[inputIndex++], interfaces));
                }

                arguments.Add(Op(Spv.OpCompositeConstruct, TypeId(structure), members));
            }
            else
            {
                arguments.Add(LoadInput(entry, entry.Inputs[inputIndex++], interfaces));
            }
        }

        arguments.Insert(0, userFunction);
        var result = Op(Spv.OpFunctionCall, TypeId(function.ReturnType), arguments);
        if (function.ReturnType is StructType returned)
        {
            var outputIndex = 0;
            foreach (var member in returned.Members)
            {
                var value = Op(Spv.OpCompositeExtract, TypeId(member.Type), result, (uint)member.Index);
                StoreOutput(entry, entry.Outputs[outputIndex++], value, interfaces);
            }
        }
        else if (function.ReturnType is not VoidType)
        {
            StoreOutput(entry, entry.Outputs[0], result, interfaces);
        }

        Emit(Spv.OpReturn);
        _terminated = true;

        var wrapper = _m.NewId();
        FinishFunction(wrapper, VoidId, [], returnsValue: false);

        if (_minor >= 4)
        {
            // From SPIR-V 1.4 the interface lists every global the entry point reaches, not only its Input and Output variables.
            foreach (var global in UsedGlobals(function))
            {
                interfaces.Add(GlobalPlace(global).Base);
            }
        }

        _m.EntryPoint(ModelOf(entry.Stage), wrapper, entry.Name, interfaces);
        switch (entry.Stage)
        {
            case ShaderStage.Fragment:
                _m.ExecutionMode(wrapper, Spv.ModeOriginUpperLeft);
                if (entry.Outputs.Any(o => o.Builtin == "frag_depth"))
                {
                    _m.ExecutionMode(wrapper, Spv.ModeDepthReplacing);
                }

                break;
            case ShaderStage.Compute:
                var local = entry.WorkgroupSize ?? [1, 1, 1];
                _m.ExecutionMode(wrapper, Spv.ModeLocalSize, (uint)local[0], (uint)local[1], (uint)local[2]);
                break;
        }
    }

    private static int ModelOf(ShaderStage stage) => stage switch
    {
        ShaderStage.Vertex => Spv.ModelVertex,
        ShaderStage.Fragment => Spv.ModelFragment,
        _ => Spv.ModelGLCompute,
    };

    /// <summary>
    /// Module-scope initializers the SPIR-V variable declaration cannot carry: a private variable whose initial value is computed from overrides, and the
    /// zero value of every workgroup variable (WGSL zero-initializes them; the first invocation does it, then a barrier publishes it).
    /// </summary>
    private void InitializeGlobals(IrEntryPoint entry, List<uint> interfaces)
    {
        var used = UsedGlobals(entry.Function);
        foreach (var variable in used.Where(v => v.Space == AddressSpace.Private && v.Initializer is { } init && !IsPlainConstant(init)))
        {
            var place = GlobalPlace(variable);
            Emit(Spv.OpStore, Materialize(place), Value(variable.Initializer!));
        }

        var workgroup = used.Where(v => v.Space == AddressSpace.Workgroup).ToList();
        if (workgroup.Count == 0 || entry.Stage != ShaderStage.Compute)
        {
            return;
        }

        var u32 = U32Id;
        var inputType = PtrId(Spv.ClassInput, u32);
        var index = _m.GlobalVariable(inputType, Spv.ClassInput);
        _m.Decorate(index, Spv.DecBuiltIn, (uint)Spv.BuiltInLocalInvocationIndex);
        _m.Name(index, "in_local_invocation_index");
        _builtinInputs[Spv.BuiltInLocalInvocationIndex] = index;
        interfaces.Add(index);
        var loaded = Op(Spv.OpLoad, u32, index);
        var first = Op(Spv.OpIEqual, BoolId, loaded, ConstU32(0));
        var then = _m.NewId();
        var merge = _m.NewId();
        Emit(Spv.OpSelectionMerge, merge, 0u);
        BranchConditional(first, then, merge);
        Label(then);
        foreach (var variable in workgroup)
        {
            var place = GlobalPlace(variable);
            Emit(Spv.OpStore, Materialize(place), NullConst(TypeIdIn(Spv.ClassWorkgroup, variable.Type)));
        }

        Branch(merge);
        Label(merge);
        Emit(Spv.OpControlBarrier, ConstU32(Spv.ScopeWorkgroup), ConstU32(Spv.ScopeWorkgroup), ConstU32(Spv.SemAcquireRelease | Spv.SemWorkgroupMemory));
    }

    private static bool IsPlainConstant(IrExpr expression) => expression.Constant is { IsOpaque: false };

    // ---- stage interface ---------------------------------------------------------------------------------------------------------

    private uint LoadInput(IrEntryPoint entry, IrIoVariable value, List<uint> interfaces)
    {
        var variable = CreateInterfaceVariable(entry, value, input: true, interfaces);
        if (value.Builtin == "sample_mask")
        {
            var pointer = Op(Spv.OpAccessChain, PtrId(Spv.ClassInput, U32Id), variable, ConstU32(0));
            return Op(Spv.OpLoad, U32Id, pointer);
        }

        return Op(Spv.OpLoad, TypeId(value.Type), variable);
    }

    private void StoreOutput(IrEntryPoint entry, IrIoVariable value, uint id, List<uint> interfaces)
    {
        var variable = CreateInterfaceVariable(entry, value, input: false, interfaces);
        if (value.Builtin == "sample_mask")
        {
            var pointer = Op(Spv.OpAccessChain, PtrId(Spv.ClassOutput, U32Id), variable, ConstU32(0));
            Emit(Spv.OpStore, pointer, id);
            return;
        }

        Emit(Spv.OpStore, variable, id);
    }

    private uint CreateInterfaceVariable(IrEntryPoint entry, IrIoVariable value, bool input, List<uint> interfaces)
    {
        if (input && value.Builtin is { } shared && _builtinInputs.TryGetValue(BuiltInOf(shared, input: true), out var existing))
        {
            // An entry point declares each built-in input once: the workgroup initialization may already have read it.
            return existing;
        }

        var storageClass = input ? Spv.ClassInput : Spv.ClassOutput;
        var type = value.Builtin == "sample_mask"
            ? _m.Type("t:sample_mask", Spv.OpTypeArray, U32Id, ConstU32(1))
            : TypeId(value.Type);
        var id = _m.GlobalVariable(PtrId(storageClass, type), storageClass);
        interfaces.Add(id);
        _m.Name(id, (input ? "in_" : "out_") + value.Name);

        if (value.Builtin is { } builtin)
        {
            var code = BuiltInOf(builtin, input);
            _m.Decorate(id, Spv.DecBuiltIn, (uint)code);
            if (input)
            {
                _builtinInputs[code] = id;
            }

            if (builtin == "sample_index")
            {
                _m.Capability(Spv.CapSampleRateShading);
            }

            if (entry.Stage == ShaderStage.Fragment && input && builtin is "sample_index" or "sample_mask")
            {
                _m.Decorate(id, Spv.DecFlat);
            }

            if (value.Invariant)
            {
                _m.Decorate(id, Spv.DecInvariant);
            }
        }
        else if (value.Location is { } location)
        {
            _m.Decorate(id, Spv.DecLocation, (uint)location);
            if (value.BlendSrc is { } blend)
            {
                _m.Decorate(id, Spv.DecIndex, (uint)blend);
            }

            if ((input && entry.Stage == ShaderStage.Fragment) || (!input && entry.Stage == ShaderStage.Vertex))
            {
                Interpolate(id, value.Interpolation);
            }
        }

        return id;
    }

    private void Interpolate(uint id, string? interpolation)
    {
        if (interpolation is null)
        {
            return;
        }

        var parts = interpolation.Split(',');
        var sampling = parts.Length > 1 ? parts[1] : null;
        switch (parts[0])
        {
            case "flat":
                _m.Decorate(id, Spv.DecFlat);
                return;
            case "linear":
                _m.Decorate(id, Spv.DecNoPerspective);
                break;
        }

        switch (sampling)
        {
            case "centroid":
                _m.Decorate(id, Spv.DecCentroid);
                break;
            case "sample":
                _m.Decorate(id, Spv.DecSample);
                _m.Capability(Spv.CapSampleRateShading);
                break;
        }
    }

    private static int BuiltInOf(string name, bool input) => name switch
    {
        "position" => input ? Spv.BuiltInFragCoord : Spv.BuiltInPosition,
        "vertex_index" => Spv.BuiltInVertexIndex,
        "instance_index" => Spv.BuiltInInstanceIndex,
        "front_facing" => Spv.BuiltInFrontFacing,
        "frag_depth" => Spv.BuiltInFragDepth,
        "sample_index" => Spv.BuiltInSampleId,
        "sample_mask" => Spv.BuiltInSampleMask,
        "local_invocation_id" => Spv.BuiltInLocalInvocationId,
        "local_invocation_index" => Spv.BuiltInLocalInvocationIndex,
        "global_invocation_id" => Spv.BuiltInGlobalInvocationId,
        "workgroup_id" => Spv.BuiltInWorkgroupId,
        _ => Spv.BuiltInNumWorkgroups,
    };

    // ---- module-scope variables --------------------------------------------------------------------------------------------------

    private Place GlobalPlace(IrVariable variable)
    {
        if (_globals.TryGetValue(variable, out var existing))
        {
            return existing;
        }

        var type = variable.Type;
        Place place;
        switch (variable.Space)
        {
            case AddressSpace.Uniform or AddressSpace.Storage:
                {
                    var uniform = variable.Space == AddressSpace.Uniform;
                    var storageClass = uniform ? Spv.ClassUniform : Spv.ClassStorageBuffer;
                    var readOnly = !uniform && variable.Access == AccessMode.Read;
                    var block = BlockTypeId(type, storageClass, readOnly, out var direct);
                    var id = _m.GlobalVariable(PtrId(storageClass, block), storageClass);
                    Describe(id, variable);
                    if (direct && readOnly)
                    {
                        _m.Decorate(id, Spv.DecNonWritable);
                    }

                    place = direct ? new Place(id, storageClass, type) : new Place(id, storageClass, type, [new PlaceIndex(ConstU32(0), 0)]);
                    break;
                }

            case AddressSpace.Handle:
                {
                    var typeId = TypeId(type);
                    var id = _m.GlobalVariable(PtrId(Spv.ClassUniformConstant, typeId), Spv.ClassUniformConstant);
                    Describe(id, variable);
                    if (type is TextureType { Kind: TextureKind.Storage } storage)
                    {
                        if (storage.Access == AccessMode.Write)
                        {
                            _m.Decorate(id, Spv.DecNonReadable);
                        }
                        else if (storage.Access == AccessMode.Read)
                        {
                            _m.Decorate(id, Spv.DecNonWritable);
                        }
                    }

                    place = new Place(id, Spv.ClassUniformConstant, type);
                    break;
                }

            case AddressSpace.Workgroup:
                {
                    var id = _m.GlobalVariable(PtrId(Spv.ClassWorkgroup, TypeIdIn(Spv.ClassWorkgroup, type)), Spv.ClassWorkgroup);
                    _m.Name(id, variable.Name);
                    place = new Place(id, Spv.ClassWorkgroup, type);
                    break;
                }

            default:
                {
                    var initial = variable.Initializer is { } init && IsPlainConstant(init)
                        ? Constant(init.Constant!, type)
                        : NullConst(TypeId(type));
                    var id = _m.GlobalVariable(PtrId(Spv.ClassPrivate, TypeId(type)), Spv.ClassPrivate, initial);
                    _m.Name(id, variable.Name);
                    place = new Place(id, Spv.ClassPrivate, type);
                    break;
                }
        }

        _globals[variable] = place;
        return place;
    }

    private void Describe(uint id, IrVariable variable)
    {
        _m.Name(id, variable.Name);
        _m.Decorate(id, Spv.DecDescriptorSet, (uint)(variable.Group ?? 0));
        _m.Decorate(id, Spv.DecBinding, (uint)(variable.Binding ?? 0));
    }
}
