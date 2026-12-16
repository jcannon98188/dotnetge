using System;
using System.Collections.Generic;
using System.Linq;

namespace DotNetGE.Shaders.Compiler;

internal sealed partial class Checker
{
    private readonly record struct BuiltinRule(ShaderStage Stage, bool Input, string Type);

    // WGSL 16.3.1, built-in input and output values.
    private static readonly Dictionary<string, BuiltinRule[]> s_builtinRules = new(StringComparer.Ordinal)
    {
        ["vertex_index"] = [new(ShaderStage.Vertex, true, "u32")],
        ["instance_index"] = [new(ShaderStage.Vertex, true, "u32")],
        ["position"] = [new(ShaderStage.Vertex, false, "vec4<f32>"), new(ShaderStage.Fragment, true, "vec4<f32>")],
        ["front_facing"] = [new(ShaderStage.Fragment, true, "bool")],
        ["frag_depth"] = [new(ShaderStage.Fragment, false, "f32")],
        ["sample_index"] = [new(ShaderStage.Fragment, true, "u32")],
        ["sample_mask"] = [new(ShaderStage.Fragment, true, "u32"), new(ShaderStage.Fragment, false, "u32")],
        ["local_invocation_id"] = [new(ShaderStage.Compute, true, "vec3<u32>")],
        ["local_invocation_index"] = [new(ShaderStage.Compute, true, "u32")],
        ["global_invocation_id"] = [new(ShaderStage.Compute, true, "vec3<u32>")],
        ["workgroup_id"] = [new(ShaderStage.Compute, true, "vec3<u32>")],
        ["num_workgroups"] = [new(ShaderStage.Compute, true, "vec3<u32>")],
    };

    private static readonly HashSet<string> s_interpolationTypes = new(StringComparer.Ordinal) { "perspective", "linear", "flat" };

    private static readonly HashSet<string> s_interpolationSamplings = new(StringComparer.Ordinal) { "center", "centroid", "sample", "first", "either" };

    private static readonly HashSet<string> s_functionAttributes = new(StringComparer.Ordinal) { "vertex", "fragment", "compute", "workgroup_size", "must_use", "diagnostic" };

    /// <summary>Whole-program checks that need every function body: entry points, resources, recursion and stage availability.</summary>
    private void AnalyzeProgram()
    {
        CheckOverrideIds();
        foreach (var function in _module.Functions)
        {
            CheckFunctionAttributes(function);
        }

        CheckRecursion();
        foreach (var entry in _module.EntryPoints)
        {
            CheckStageAvailability(entry);
            CollectResources(entry);
        }
    }

    private void CheckOverrideIds()
    {
        var ids = new HashSet<int>();
        foreach (var variable in _module.Globals)
        {
            if (variable is { Kind: VariableKind.Override, OverrideId: { } id } && !ids.Add(id))
            {
                Err(Diagnostics.DuplicateOverrideId, variable.Span, $"The override id {id} is used by more than one override.");
            }
        }
    }

    // ---- function attributes and entry points ------------------------------------------------------------------------------

    private void CheckFunctionAttributes(IrFunction function)
    {
        var declaration = function.Declaration!;
        var stages = new List<AttributeNode>();
        AttributeNode? workgroup = null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        CheckDiagnosticAttributes(declaration.Attributes);
        foreach (var attribute in declaration.Attributes)
        {
            if (!s_functionAttributes.Contains(attribute.Name))
            {
                Err(Diagnostics.InvalidAttribute, attribute.Span, $"'@{attribute.Name}' cannot be applied to a function.");
                continue;
            }

            if (!seen.Add(attribute.Name) && attribute.Name != "diagnostic")
            {
                Err(Diagnostics.InvalidAttribute, attribute.Span, $"The attribute '@{attribute.Name}' is repeated.");
                continue;
            }

            switch (attribute.Name)
            {
                case "vertex" or "fragment" or "compute":
                    stages.Add(attribute);
                    if (attribute.Args.Count != 0)
                    {
                        Err(Diagnostics.InvalidAttribute, attribute.Span, $"'@{attribute.Name}' takes no arguments.");
                    }

                    break;
                case "workgroup_size":
                    workgroup = attribute;
                    break;
                case "must_use":
                    if (attribute.Args.Count != 0)
                    {
                        Err(Diagnostics.InvalidAttribute, attribute.Span, "'@must_use' takes no arguments.");
                    }

                    if (function.ReturnType is VoidType)
                    {
                        Err(Diagnostics.InvalidAttribute, attribute.Span, "'@must_use' needs a function that returns a value.");
                    }

                    break;
            }
        }

        if (stages.Count > 1)
        {
            Err(Diagnostics.InvalidEntryPoint, stages[1].Span, "A function can be only one of vertex, fragment and compute.");
            return;
        }

        if (stages.Count == 0)
        {
            if (workgroup is not null)
            {
                Err(Diagnostics.InvalidEntryPoint, workgroup.Span, "'@workgroup_size' can only be applied to a compute entry point.");
            }

            ForbidInterfaceAttributes(declaration);
            return;
        }

        var stage = stages[0].Name switch { "vertex" => ShaderStage.Vertex, "fragment" => ShaderStage.Fragment, _ => ShaderStage.Compute };
        function.Stage = stage;
        int[]? size = null;
        if (stage == ShaderStage.Compute)
        {
            if (workgroup is null)
            {
                Err(Diagnostics.InvalidEntryPoint, declaration.NameSpan, "A compute entry point needs '@workgroup_size'.");
            }
            else
            {
                size = CheckWorkgroupSize(workgroup);
            }
        }
        else if (workgroup is not null)
        {
            Err(Diagnostics.InvalidEntryPoint, workgroup.Span, "'@workgroup_size' can only be applied to a compute entry point.");
        }

        var entry = new IrEntryPoint(function, stage, size);
        CheckEntryInterface(entry, declaration);
        _module.EntryPoints.Add(entry);
    }

    private void ForbidInterfaceAttributes(FunctionDecl declaration)
    {
        foreach (var parameter in declaration.Params)
        {
            foreach (var attribute in parameter.Attributes)
            {
                Err(Diagnostics.InvalidAttribute, attribute.Span, $"'@{attribute.Name}' on a parameter is only allowed for entry points.");
            }
        }

        foreach (var attribute in declaration.ReturnAttributes)
        {
            Err(Diagnostics.InvalidAttribute, attribute.Span, $"'@{attribute.Name}' on a result is only allowed for entry points.");
        }
    }

    private int[]? CheckWorkgroupSize(AttributeNode attribute)
    {
        if (attribute.Args.Count is < 1 or > 3)
        {
            Err(Diagnostics.InvalidAttribute, attribute.Span, "'@workgroup_size' takes one to three arguments.");
            return null;
        }

        var values = new List<IrExpr>();
        foreach (var argument in attribute.Args)
        {
            var value = CheckValue(argument, null);
            if (value is null)
            {
                return null;
            }

            if (!value.IsOverrideExpression && value.Constant is null)
            {
                Err(Diagnostics.NotConstant, argument.Span, "A workgroup size must be a constant or override expression.");
                return null;
            }

            if (value.Type is not ScalarType { IsInteger: true })
            {
                Err(Diagnostics.TypeMismatch, argument.Span, $"A workgroup size must be i32 or u32, not '{value.Type}'.");
                return null;
            }

            values.Add(value);
        }

        var target = values.Select(v => v.Type).FirstOrDefault(t => t is ScalarType { IsAbstract: false }) ?? ScalarType.I32;
        var size = new int[3] { 1, 1, 1 };
        for (var i = 0; i < values.Count; i++)
        {
            var converted = ConvertTo(values[i], target, attribute.Args[i].Span, "workgroup size");
            if (converted is null)
            {
                return null;
            }

            if (converted.Constant is { } constant)
            {
                if (!constant.IsOpaque && constant.Int < 1)
                {
                    Err(Diagnostics.InvalidAttribute, attribute.Args[i].Span, "A workgroup size must be at least 1.");
                    return null;
                }

                size[i] = constant.IsOpaque ? 1 : (int)Math.Min(constant.Int, int.MaxValue);
            }
            else
            {
                size[i] = 0;
            }
        }

        return size;
    }

    private sealed class InterfaceState
    {
        public HashSet<(int Location, int BlendSrc)> Locations { get; } = [];

        public HashSet<string> Builtins { get; } = new(StringComparer.Ordinal);

        public bool HasPosition { get; set; }
    }

    private void CheckEntryInterface(IrEntryPoint entry, FunctionDecl declaration)
    {
        var function = entry.Function;
        var inputs = new InterfaceState();
        for (var i = 0; i < declaration.Params.Count && i < function.Parameters.Count; i++)
        {
            var parameter = declaration.Params[i];
            AddInterface(entry, parameter.Name, function.Parameters[i].Type, parameter.Attributes, parameter.Span, input: true, inputs);
        }

        var outputs = new InterfaceState();
        if (function.ReturnType is VoidType)
        {
            foreach (var attribute in declaration.ReturnAttributes)
            {
                Err(Diagnostics.InvalidAttribute, attribute.Span, $"'@{attribute.Name}' needs a result to apply to.");
            }

            if (entry.Stage == ShaderStage.Vertex)
            {
                Err(Diagnostics.InvalidEntryPoint, declaration.NameSpan, "A vertex entry point must output the @builtin(position).");
            }

            return;
        }

        if (entry.Stage == ShaderStage.Compute)
        {
            Err(Diagnostics.InvalidEntryPoint, ReturnSpan(declaration), "A compute entry point cannot return a value.");
            return;
        }

        AddInterface(entry, "result", function.ReturnType, declaration.ReturnAttributes, ReturnSpan(declaration), input: false, outputs);
        if (entry.Stage == ShaderStage.Vertex && !outputs.HasPosition)
        {
            Err(Diagnostics.InvalidEntryPoint, declaration.NameSpan, "A vertex entry point must output the @builtin(position).");
        }
    }

    private static SourceSpan ReturnSpan(FunctionDecl declaration) => declaration.ReturnType?.Span ?? declaration.Body.Span;

    private void AddInterface(IrEntryPoint entry, string name, IrType type, List<AttributeNode> attributes, SourceSpan span, bool input, InterfaceState state)
    {
        if (type is StructType structure)
        {
            foreach (var attribute in attributes)
            {
                Err(Diagnostics.InvalidAttribute, attribute.Span, $"'@{attribute.Name}' cannot be applied to a structure; apply it to its members.");
            }

            foreach (var member in structure.Members)
            {
                AddInterfaceValue(entry, member.Name, member.Type, member.Location, member.Builtin, member.InterpolateType, member.InterpolateSampling, member.Invariant, member.BlendSrc, span, input, state);
            }

            return;
        }

        var temporary = new StructMember(name, type, 0);
        ApplyMemberAttributes(temporary, new MemberDecl { Name = name, Type = new IdentExpr { Name = name, Span = span }, Attributes = attributes, Span = span });
        AddInterfaceValue(entry, name, type, temporary.Location, temporary.Builtin, temporary.InterpolateType, temporary.InterpolateSampling, temporary.Invariant, temporary.BlendSrc, span, input, state);
    }

    private void AddInterfaceValue(IrEntryPoint entry, string name, IrType type, int? location, string? builtin, string? interpolateType, string? interpolateSampling, bool invariant, int? blendSrc, SourceSpan span, bool input, InterfaceState state)
    {
        var direction = input ? "input" : "output";
        var variable = new IrIoVariable(name, type) { Location = location, Builtin = builtin, Invariant = invariant, BlendSrc = blendSrc };
        if (location is null && builtin is null)
        {
            Err(Diagnostics.InvalidEntryPoint, span, $"The {direction} '{name}' needs a @location or @builtin attribute.");
            return;
        }

        if (location is not null && builtin is not null)
        {
            Err(Diagnostics.InvalidEntryPoint, span, $"The {direction} '{name}' cannot have both @location and @builtin.");
            return;
        }

        if (location is { } index)
        {
            if (entry.Stage == ShaderStage.Compute)
            {
                Err(Diagnostics.InvalidLocation, span, "A compute entry point cannot use @location.");
            }
            else if (!(type is ScalarType { IsNumeric: true, IsAbstract: false } || type is VectorType { Element: { IsNumeric: true, IsAbstract: false } }))
            {
                Err(Diagnostics.InvalidLocation, span, $"A @location value must be a numeric scalar or vector, not '{type}'.");
            }
            else if (!state.Locations.Add((index, blendSrc ?? 0)))
            {
                Err(Diagnostics.InvalidLocation, span, $"The @location({index}) is used more than once among the {direction}s.");
            }

            CheckInterpolation(entry, type, interpolateType, interpolateSampling, span, input);
            if (invariant)
            {
                Err(Diagnostics.InvalidAttribute, span, "'@invariant' can only be applied to the @builtin(position).");
            }
        }
        else
        {
            if (interpolateType is not null)
            {
                Err(Diagnostics.InvalidInterpolation, span, "'@interpolate' can only be applied to a value with a @location.");
            }

            CheckBuiltin(entry, type, builtin!, span, input, state);
            if (invariant && builtin != "position")
            {
                Err(Diagnostics.InvalidAttribute, span, "'@invariant' can only be applied to the @builtin(position).");
            }

            if (builtin == "position" && !input && entry.Stage == ShaderStage.Vertex)
            {
                state.HasPosition = true;
            }
        }

        if (interpolateType is not null && location is not null)
        {
            variable.Interpolation = interpolateSampling is null ? interpolateType : interpolateType + "," + interpolateSampling;
        }

        (input ? entry.Inputs : entry.Outputs).Add(variable);
    }

    private void CheckBuiltin(IrEntryPoint entry, IrType type, string builtin, SourceSpan span, bool input, InterfaceState state)
    {
        if (!s_builtinRules.TryGetValue(builtin, out var rules))
        {
            Err(Diagnostics.InvalidBuiltinIO, span, $"'{builtin}' is not a built-in value.");
            return;
        }

        var rule = rules.FirstOrDefault(r => r.Stage == entry.Stage && r.Input == input);
        if (rule.Type is null)
        {
            Err(Diagnostics.InvalidBuiltinIO, span, $"The built-in '{builtin}' is not available as a {entry.Stage.ToString().ToLowerInvariant()} {(input ? "input" : "output")}.");
            return;
        }

        if (type.ToString() != rule.Type)
        {
            Err(Diagnostics.InvalidBuiltinIO, span, $"The built-in '{builtin}' has type {rule.Type}, not '{type}'.");
            return;
        }

        if (!state.Builtins.Add(builtin))
        {
            Err(Diagnostics.InvalidBuiltinIO, span, $"The built-in '{builtin}' is used more than once.");
        }
    }

    private void CheckInterpolation(IrEntryPoint entry, IrType type, string? interpolateType, string? sampling, SourceSpan span, bool input)
    {
        var crossesStages = (entry.Stage == ShaderStage.Vertex && !input) || (entry.Stage == ShaderStage.Fragment && input);
        if (interpolateType is null)
        {
            if (crossesStages && Types.IsIntegerScalarOrVector(type))
            {
                Err(Diagnostics.InvalidInterpolation, span, "Integer values passed between stages need '@interpolate(flat)'.");
            }

            return;
        }

        if (!s_interpolationTypes.Contains(interpolateType))
        {
            Err(Diagnostics.InvalidInterpolation, span, $"'{interpolateType}' is not an interpolation type.");
            return;
        }

        if (sampling is not null && !s_interpolationSamplings.Contains(sampling))
        {
            Err(Diagnostics.InvalidInterpolation, span, $"'{sampling}' is not an interpolation sampling.");
            return;
        }

        if (interpolateType == "flat")
        {
            if (sampling is not null and not ("first" or "either"))
            {
                Err(Diagnostics.InvalidInterpolation, span, "Flat interpolation only takes the sampling 'first' or 'either'.");
            }
        }
        else
        {
            if (sampling is "first" or "either")
            {
                Err(Diagnostics.InvalidInterpolation, span, "The sampling 'first' and 'either' only apply to flat interpolation.");
            }

            if (crossesStages && Types.IsIntegerScalarOrVector(type))
            {
                Err(Diagnostics.InvalidInterpolation, span, "Integer values passed between stages must use '@interpolate(flat)'.");
            }
        }
    }

    // ---- call graph --------------------------------------------------------------------------------------------------------

    private void CheckRecursion()
    {
        var state = new Dictionary<IrFunction, int>();
        foreach (var function in _module.Functions)
        {
            Visit(function);
        }

        void Visit(IrFunction function)
        {
            if (state.TryGetValue(function, out var s))
            {
                if (s == 1)
                {
                    Err(Diagnostics.CyclicDeclaration, function.Span, $"The function '{function.Name}' calls itself, directly or through other functions.");
                    state[function] = 2;
                }

                return;
            }

            state[function] = 1;
            foreach (var callee in function.Callees)
            {
                Visit(callee);
            }

            if (state[function] == 1)
            {
                state[function] = 2;
            }
        }
    }

    private static HashSet<IrFunction> Reachable(IrFunction root)
    {
        var seen = new HashSet<IrFunction> { root };
        var work = new Stack<IrFunction>();
        work.Push(root);
        while (work.Count > 0)
        {
            foreach (var callee in work.Pop().Callees)
            {
                if (seen.Add(callee))
                {
                    work.Push(callee);
                }
            }
        }

        return seen;
    }

    private void CheckStageAvailability(IrEntryPoint entry)
    {
        foreach (var function in Reachable(entry.Function))
        {
            if (function.UsesDiscard && entry.Stage != ShaderStage.Fragment)
            {
                Err(Diagnostics.StageMismatch, function.Span, $"'{function.Name}' uses 'discard', which is only available in the fragment stage, but is reachable from the {entry.Stage.ToString().ToLowerInvariant()} entry point '{entry.Name}'.");
            }

            if (function.FragmentOnlyBuiltin is { } fragmentOnly && entry.Stage != ShaderStage.Fragment)
            {
                Err(Diagnostics.StageMismatch, function.Span, $"'{fragmentOnly}' is only available in the fragment stage, but '{function.Name}' is reachable from the {entry.Stage.ToString().ToLowerInvariant()} entry point '{entry.Name}'.");
            }

            if (function.SubgroupBuiltin is { } subgroup && entry.Stage == ShaderStage.Vertex)
            {
                Err(Diagnostics.StageMismatch, function.Span, $"'{subgroup}' is only available in the compute and fragment stages, but '{function.Name}' is reachable from the vertex entry point '{entry.Name}'.");
            }

            if (entry.Stage == ShaderStage.Vertex)
            {
                foreach (var variable in function.GlobalsUsed.Where(v => v is { Space: AddressSpace.Storage, Access: AccessMode.ReadWrite }))
                {
                    Err(Diagnostics.StageMismatch, function.Span, $"The vertex entry point '{entry.Name}' reaches the read_write storage variable '{variable.Name}' through '{function.Name}'; vertex shaders may only read storage.");
                }
            }

            if (function.ComputeOnlyBuiltin is { } computeOnly && entry.Stage != ShaderStage.Compute)
            {
                Err(Diagnostics.StageMismatch, function.Span, $"'{computeOnly}' is only available in the compute stage, but '{function.Name}' is reachable from the {entry.Stage.ToString().ToLowerInvariant()} entry point '{entry.Name}'.");
            }
        }
    }

    private void CollectResources(IrEntryPoint entry)
    {
        var bindings = new Dictionary<(int, int), IrVariable>();
        foreach (var function in Reachable(entry.Function))
        {
            foreach (var variable in function.GlobalsUsed)
            {
                if (variable.Group is not { } group || variable.Binding is not { } binding || entry.Resources.Contains(variable))
                {
                    continue;
                }

                if (bindings.TryGetValue((group, binding), out var other) && !ReferenceEquals(other, variable))
                {
                    Err(Diagnostics.BindingConflict, variable.Span, $"'{variable.Name}' and '{other.Name}' both use @group({group}) @binding({binding}) in the entry point '{entry.Name}'.");
                    continue;
                }

                bindings[(group, binding)] = variable;
                entry.Resources.Add(variable);
            }
        }
    }
}
