using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace DotNetGE.Shaders.Compiler;

internal enum GlobalKind
{
    Const,
    Override,
    Var,
    Struct,
    Alias,
    Function,
}

internal sealed class GlobalSymbol
{
    public GlobalSymbol(string name, GlobalKind kind, Stmt node, SourceSpan span)
    {
        Name = name;
        Kind = kind;
        Node = node;
        Span = span;
    }

    public string Name { get; }

    public GlobalKind Kind { get; }

    public Stmt Node { get; }

    public SourceSpan Span { get; }

    /// <summary>0 unresolved, 1 being resolved, 2 resolved.</summary>
    public int State { get; set; }

    public IrVariable? Variable { get; set; }

    public IrType? Type { get; set; }

    public IrFunction? Function { get; set; }
}

internal sealed class Scope
{
    private readonly Dictionary<string, IrVariable> _names = new(StringComparer.Ordinal);

    public Scope(Scope? parent)
    {
        Parent = parent;
    }

    public Scope? Parent { get; }

    public IrVariable? Find(string name)
    {
        for (var scope = this; scope is not null; scope = scope.Parent)
        {
            if (scope._names.TryGetValue(name, out var variable))
            {
                return variable;
            }
        }

        return null;
    }

    public bool DeclaredHere(string name) => _names.ContainsKey(name);

    public void Declare(IrVariable variable) => _names[variable.Name] = variable;
}

/// <summary>
/// Name resolution, type checking and lowering of a parsed module to the typed IR. Declarations are resolved lazily (so module-scope names may be
/// used before their declaration, and cycles are detected), function bodies are checked afterwards.
/// </summary>
internal sealed partial class Checker
{
    private readonly SourceText _source;
    private readonly DiagnosticBag _diagnostics;
    private readonly ConstEvaluator _eval;
    private readonly IrModule _module = new();
    private readonly Dictionary<string, GlobalSymbol> _globals = new(StringComparer.Ordinal);
    private readonly List<GlobalSymbol> _order = [];
    private readonly List<ConstAssertStmt> _moduleAsserts = [];
    private readonly HashSet<string> _extensions = new(StringComparer.Ordinal);

    private Checker(SourceText source, DiagnosticBag diagnostics)
    {
        _source = source;
        _diagnostics = diagnostics;
        _eval = new ConstEvaluator(diagnostics);
    }

    public static IrModule Check(SourceText source, ModuleNode tree, DiagnosticBag diagnostics)
    {
        var checker = new Checker(source, diagnostics);
        checker.Run(tree);
        return checker._module;
    }

    private void Err(DiagnosticDescriptor descriptor, SourceSpan span, string message) => _diagnostics.Report(descriptor, span, message);

    private SourceSpan SpanOf(Node node) => node.Span;

    private void Run(ModuleNode tree)
    {
        foreach (var directive in tree.Directives)
        {
            HandleDirective(directive);
        }

        foreach (var declaration in tree.Declarations)
        {
            switch (declaration)
            {
                case StructDecl s:
                    Declare(new GlobalSymbol(s.Name, GlobalKind.Struct, s, s.NameSpan));
                    break;
                case AliasDecl a:
                    Declare(new GlobalSymbol(a.Name, GlobalKind.Alias, a, a.NameSpan));
                    break;
                case FunctionDecl f:
                    Declare(new GlobalSymbol(f.Name, GlobalKind.Function, f, f.NameSpan));
                    break;
                case VarDecl v:
                    Declare(new GlobalSymbol(v.Name, v.Kind switch { DeclKind.Const => GlobalKind.Const, DeclKind.Override => GlobalKind.Override, _ => GlobalKind.Var }, v, v.NameSpan));
                    break;
                case ConstAssertStmt c:
                    _moduleAsserts.Add(c);
                    break;
            }
        }

        foreach (var symbol in _order.ToList())
        {
            ResolveGlobal(symbol);
        }

        foreach (var assert in _moduleAsserts)
        {
            CheckConstAssert(assert, null);
        }

        foreach (var symbol in _order)
        {
            if (symbol is { Kind: GlobalKind.Function, Function: not null })
            {
                CheckFunctionBody(symbol.Function);
            }
        }

        AnalyzeProgram();
    }

    private void Declare(GlobalSymbol symbol)
    {
        if (_globals.ContainsKey(symbol.Name))
        {
            Err(Diagnostics.Redeclaration, symbol.Span, $"'{symbol.Name}' is already declared at module scope.");
            return;
        }

        _globals[symbol.Name] = symbol;
        _order.Add(symbol);
    }

    // ---- directives --------------------------------------------------------------------------------------------------------

    private static readonly HashSet<string> s_knownExtensions =
    [
        "f16", "clip_distances", "dual_source_blending", "subgroups", "primitive_index", "atomic_vec2u_min_max", "subgroup_size_control",
        "chromium_disable_uniformity_analysis",
    ];

    private static readonly HashSet<string> s_knownFeatures =
    [
        "readonly_and_readwrite_storage_textures", "packed_4x8_integer_dot_product", "unrestricted_pointer_parameters", "pointer_composite_access",
        "uniform_buffer_standard_layout", "subgroup_id", "texture_and_sampler_let", "subgroup_uniformity", "texture_formats_tier1", "linear_indexing",
        "swizzle_assignment", "immediate_address_space", "buffer_view", "sized_binding_array", "unrestricted_aliasing",
    ];

    private void HandleDirective(DirectiveNode directive)
    {
        switch (directive.Kind)
        {
            case "enable":
                for (var i = 0; i < directive.Names.Count; i++)
                {
                    var name = directive.Names[i];
                    if (!s_knownExtensions.Contains(name))
                    {
                        Err(Diagnostics.UnknownExtension, directive.NameSpans[i], $"'{name}' is not a WGSL extension this compiler knows.");
                        continue;
                    }

                    if (_extensions.Add(name))
                    {
                        _module.Extensions.Add(name);
                    }
                }

                break;
            case "requires":
                for (var i = 0; i < directive.Names.Count; i++)
                {
                    if (!s_knownFeatures.Contains(directive.Names[i]))
                    {
                        Err(Diagnostics.UnknownExtension, directive.NameSpans[i], $"'{directive.Names[i]}' is not a WGSL language feature this compiler knows.");
                    }
                }

                break;
            default:
                if (directive.Names[0] is not ("error" or "warning" or "info" or "off"))
                {
                    Err(Diagnostics.InvalidAttribute, directive.NameSpans[0], $"'{directive.Names[0]}' is not a diagnostic severity (error, warning, info or off).");
                }
                else if (_diagnosticDirectives.TryGetValue(directive.Names[1], out var earlier) && earlier != directive.Names[0])
                {
                    Err(Diagnostics.InvalidAttribute, directive.Span, $"The diagnostic rule '{directive.Names[1]}' is already given the severity '{earlier}' by an earlier directive.");
                }
                else
                {
                    _diagnosticDirectives[directive.Names[1]] = directive.Names[0];
                }

                break;
        }
    }

    private readonly Dictionary<string, string> _diagnosticDirectives = new(StringComparer.Ordinal);

    /// <summary>A rule may appear in only one @diagnostic attribute of a function or statement.</summary>
    private void CheckDiagnosticAttributes(IReadOnlyList<AttributeNode> attributes)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var attribute in attributes)
        {
            if (attribute.Name != "diagnostic" || attribute.Args.Count < 2)
            {
                continue;
            }

            var rule = attribute.Args[1] switch
            {
                IdentExpr id => id.Name,
                MemberExpr { Base: IdentExpr prefix } member => prefix.Name + "." + member.Member,
                _ => null,
            };
            if (rule is not null && !seen.Add(rule))
            {
                Err(Diagnostics.InvalidAttribute, attribute.Span, $"The diagnostic rule '{rule}' appears in more than one @diagnostic attribute here.");
            }
        }
    }

    // ---- lookup ------------------------------------------------------------------------------------------------------------

    /// <summary>What a name denotes at a use site.</summary>
    private readonly record struct Lookup(IrVariable? Local, GlobalSymbol? Global);

    private Lookup Find(string name, Scope? scope)
    {
        var local = scope?.Find(name);
        if (local is not null)
        {
            return new Lookup(local, null);
        }

        return new Lookup(null, _globals.TryGetValue(name, out var global) ? global : null);
    }

    // ---- module scope resolution -------------------------------------------------------------------------------------------

    private void ResolveGlobal(GlobalSymbol symbol)
    {
        if (symbol.State == 2)
        {
            return;
        }

        if (symbol.State == 1)
        {
            Err(Diagnostics.CyclicDeclaration, symbol.Span, $"The declaration of '{symbol.Name}' depends on itself.");
            symbol.State = 2;
            return;
        }

        symbol.State = 1;
        switch (symbol.Kind)
        {
            case GlobalKind.Struct:
                RejectAttributes(((Stmt)symbol.Node).Attributes, "a structure declaration");
                symbol.Type = ResolveStruct((StructDecl)symbol.Node, symbol);
                break;
            case GlobalKind.Alias:
                RejectAttributes(((Stmt)symbol.Node).Attributes, "an alias declaration");
                symbol.Type = ResolveType(((AliasDecl)symbol.Node).Type, null);
                break;
            case GlobalKind.Const:
                symbol.Variable = ResolveConst((VarDecl)symbol.Node, null, isGlobal: true);
                break;
            case GlobalKind.Override:
                symbol.Variable = ResolveOverride((VarDecl)symbol.Node);
                break;
            case GlobalKind.Var:
                symbol.Variable = ResolveGlobalVar((VarDecl)symbol.Node);
                break;
            case GlobalKind.Function:
                symbol.Function = ResolveFunctionSignature((FunctionDecl)symbol.Node);
                break;
        }

        symbol.State = 2;
    }

    private IrVariable? GlobalVariable(GlobalSymbol symbol)
    {
        ResolveGlobal(symbol);
        return symbol.Variable;
    }

    private void CheckConstAssert(ConstAssertStmt assert, Scope? scope)
    {
        var condition = CheckValue(assert.Condition, scope);
        if (condition is null)
        {
            return;
        }

        if (condition.Type is not ScalarType { Kind: ScalarKind.Bool })
        {
            Err(Diagnostics.TypeMismatch, assert.Condition.Span, $"A const_assert condition must be bool, not '{condition.Type}'.");
            return;
        }

        if (condition.Constant is null)
        {
            Err(Diagnostics.NotConstant, assert.Condition.Span, "A const_assert condition must be a constant expression.");
            return;
        }

        if (!condition.Constant.IsOpaque && !condition.Constant.Bool)
        {
            Err(Diagnostics.ConstAssertFailed, assert.Span, "The const_assert condition is false.");
        }
    }

    private void RejectAttributes(IEnumerable<AttributeNode> attributes, string target)
    {
        foreach (var attribute in attributes)
        {
            Err(Diagnostics.InvalidAttribute, attribute.Span, $"'@{attribute.Name}' cannot be applied to {target}.");
        }
    }

    private StructType? ResolveStruct(StructDecl decl, GlobalSymbol symbol)
    {
        var structure = new StructType(decl.Name);
        var members = new List<StructMember>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        var failed = false;
        for (var i = 0; i < decl.Members.Count; i++)
        {
            var node = decl.Members[i];
            var type = ResolveType(node.Type, null);
            if (type is null)
            {
                failed = true;
                continue;
            }

            if (!names.Add(node.Name))
            {
                Err(Diagnostics.Redeclaration, node.Span, $"The structure '{decl.Name}' already has a member named '{node.Name}'.");
                failed = true;
                continue;
            }

            if (!Types.IsPlain(type))
            {
                Err(Diagnostics.InvalidStructure, node.Type.Span, $"A structure member cannot have the type '{type}'.");
                failed = true;
                continue;
            }

            if (type is ArrayType { IsRuntimeSized: true } && i != decl.Members.Count - 1)
            {
                Err(Diagnostics.InvalidStructure, node.Type.Span, "A runtime-sized array can only be the last member of a structure.");
                failed = true;
                continue;
            }

            if (type is StructType nested && nested.Members.Any(m => m.Type is ArrayType { IsRuntimeSized: true }))
            {
                Err(Diagnostics.InvalidStructure, node.Type.Span, "A structure that ends in a runtime-sized array cannot be a member of another structure.");
                failed = true;
                continue;
            }

            if (type is ArrayType { Element: StructType inner } && inner.Members.Any(m => m.Type is ArrayType { IsRuntimeSized: true }))
            {
                Err(Diagnostics.InvalidStructure, node.Type.Span, "A structure that ends in a runtime-sized array cannot be an array element.");
                failed = true;
                continue;
            }

            if (Types.ContainsF16(type) && !_extensions.Contains("f16"))
            {
                Err(Diagnostics.ExtensionNotEnabled, node.Type.Span, "Using f16 requires 'enable f16;'.");
            }

            var member = new StructMember(node.Name, type, members.Count) { Span = node.Span };
            ApplyMemberAttributes(member, node);
            members.Add(member);
        }

        if (failed)
        {
            return null;
        }

        // layout (WGSL 14.4.4)
        var offset = 0;
        var structAlign = 1;
        foreach (var member in members)
        {
            var naturalAlign = Types.AlignOf(member.Type);
            var naturalSize = member is { Type: ArrayType { IsRuntimeSized: true } a } ? Types.ArrayStride(a) : Types.SizeOf(member.Type);
            var align = member.Align > 0 ? Math.Max(member.Align, naturalAlign) : naturalAlign;
            var size = member.Size > 0 ? member.Size : naturalSize;
            offset = Types.RoundUp(align, offset);
            member.Offset = offset;
            member.Align = align;
            member.Size = size;
            offset += size;
            structAlign = Math.Max(structAlign, align);
        }

        structure.Members = members;
        structure.Align = structAlign;
        structure.Size = Types.RoundUp(structAlign, offset);
        _module.Structs.Add(structure);
        return structure;
    }

    private void ApplyMemberAttributes(StructMember member, MemberDecl node)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var attribute in node.Attributes)
        {
            if (!seen.Add(attribute.Name))
            {
                Err(Diagnostics.InvalidAttribute, attribute.Span, $"The attribute '@{attribute.Name}' is repeated.");
                continue;
            }

            switch (attribute.Name)
            {
                case "size":
                case "align":
                    {
                        var value = AttributeInt(attribute, 1, int.MaxValue);
                        if (value is null)
                        {
                            break;
                        }

                        var naturalAlign = Types.AlignOf(member.Type);
                        if (attribute.Name == "size")
                        {
                            var natural = member.Type is ArrayType { IsRuntimeSized: true } ra ? Types.ArrayStride(ra) : Types.SizeOf(member.Type);
                            if (!Types.IsFixedFootprint(member.Type) && member.Type is not ArrayType { IsRuntimeSized: true })
                            {
                                Err(Diagnostics.InvalidAttribute, attribute.Span, "'@size' needs a type with a fixed size.");
                            }
                            else if (value < natural)
                            {
                                Err(Diagnostics.InvalidLayout, attribute.Span, $"'@size({value})' is smaller than the {natural} bytes the type needs.");
                            }
                            else
                            {
                                member.Size = (int)value;
                            }
                        }
                        else if ((value & (value - 1)) != 0)
                        {
                            Err(Diagnostics.InvalidLayout, attribute.Span, $"'@align({value})' is not a power of two.");
                        }
                        else if (value < naturalAlign)
                        {
                            Err(Diagnostics.InvalidLayout, attribute.Span, $"'@align({value})' is smaller than the {naturalAlign} bytes the type requires.");
                        }
                        else
                        {
                            member.Align = (int)value;
                        }

                        break;
                    }

                case "location":
                    member.Location = (int?)AttributeInt(attribute, 0, int.MaxValue);
                    break;
                case "builtin":
                    member.Builtin = AttributeWord(attribute);
                    break;
                case "interpolate":
                    {
                        var words = attribute.Args.Select(a => a is IdentExpr { TemplateArgs: null } id ? id.Name : null).ToList();
                        if (words.Count is < 1 or > 2 || words.Any(w => w is null))
                        {
                            Err(Diagnostics.InvalidAttribute, attribute.Span, "'@interpolate' takes an interpolation type and an optional sampling.");
                        }
                        else
                        {
                            member.InterpolateType = words[0];
                            member.InterpolateSampling = words.Count > 1 ? words[1] : null;
                        }

                        break;
                    }

                case "invariant":
                    member.Invariant = true;
                    if (attribute.Args.Count != 0)
                    {
                        Err(Diagnostics.InvalidAttribute, attribute.Span, "'@invariant' takes no arguments.");
                    }

                    break;
                case "blend_src":
                    member.BlendSrc = (int?)AttributeInt(attribute, 0, 1);
                    break;
                default:
                    Err(Diagnostics.InvalidAttribute, attribute.Span, $"'@{attribute.Name}' cannot be applied to a structure member.");
                    break;
            }
        }

        if (member.Invariant && member.Builtin != "position")
        {
            Err(Diagnostics.InvalidAttribute, node.Span, "'@invariant' can only be applied to a member with @builtin(position).");
        }
    }

    /// <summary>The value of an attribute that takes one constant integer argument in [min, max].</summary>
    private long? AttributeInt(AttributeNode attribute, long min, long max)
    {
        if (attribute.Args.Count != 1)
        {
            Err(Diagnostics.InvalidAttribute, attribute.Span, $"'@{attribute.Name}' takes exactly one argument.");
            return null;
        }

        var value = CheckValue(attribute.Args[0], null);
        if (value is null)
        {
            return null;
        }

        if (value.Constant is null || value.Type is not ScalarType { IsInteger: true })
        {
            Err(Diagnostics.InvalidAttribute, attribute.Args[0].Span, $"The argument of '@{attribute.Name}' must be a constant i32 or u32 expression.");
            return null;
        }

        if (value.Constant.IsOpaque)
        {
            return min;
        }

        var number = value.Constant.Int;
        if (number < min || number > max)
        {
            Err(Diagnostics.InvalidAttribute, attribute.Args[0].Span, $"The argument of '@{attribute.Name}' must be between {min} and {max}.");
            return null;
        }

        return number;
    }

    private string? AttributeWord(AttributeNode attribute)
    {
        if (attribute.Args.Count != 1 || attribute.Args[0] is not IdentExpr { TemplateArgs: null } id)
        {
            Err(Diagnostics.InvalidAttribute, attribute.Span, $"'@{attribute.Name}' takes exactly one name.");
            return null;
        }

        return id.Name;
    }

    // ---- constants, overrides, variables -----------------------------------------------------------------------------------

    private IrVariable? ResolveConst(VarDecl decl, Scope? scope, bool isGlobal)
    {
        foreach (var attribute in decl.Attributes)
        {
            Err(Diagnostics.InvalidAttribute, attribute.Span, $"'@{attribute.Name}' cannot be applied to a const declaration.");
        }

        IrType? declared = null;
        if (decl.Type is not null)
        {
            declared = ResolveType(decl.Type, scope);
            if (declared is null)
            {
                return null;
            }

            if (!Types.IsConstructible(declared))
            {
                Err(Diagnostics.InvalidType, decl.Type.Span, $"A const cannot have the type '{declared}'.");
                return null;
            }
        }

        var init = CheckValue(decl.Init!, scope);
        if (init is null)
        {
            return null;
        }

        if (init.Constant is null)
        {
            Err(Diagnostics.NotConstant, decl.Init!.Span, "The initializer of a const must be a constant expression.");
            return null;
        }

        if (declared is not null)
        {
            init = ConvertTo(init, declared, decl.Init!.Span, "initializer");
            if (init is null)
            {
                return null;
            }
        }
        else if (!Types.IsConstructible(init.Type))
        {
            Err(Diagnostics.InvalidType, decl.Init!.Span, $"A const cannot have the type '{init.Type}'.");
            return null;
        }

        var variable = new IrVariable(decl.Name, init.Type, VariableKind.Const, decl.NameSpan) { Value = init.Constant, Initializer = init };
        if (isGlobal)
        {
            _module.Globals.Add(variable);
        }

        return variable;
    }

    private IrVariable? ResolveOverride(VarDecl decl)
    {
        IrType? declared = null;
        if (decl.Type is not null)
        {
            declared = ResolveType(decl.Type, null);
            if (declared is null)
            {
                return null;
            }

            if (declared is not ScalarType)
            {
                Err(Diagnostics.InvalidType, decl.Type.Span, $"An override must be bool, i32, u32, f32 or f16, not '{declared}'.");
                return null;
            }
        }

        IrExpr? init = null;
        if (decl.Init is not null)
        {
            init ??= CheckValue(decl.Init, null);
            if (init is null)
            {
                return null;
            }

            if (!init.IsOverrideExpression)
            {
                Err(Diagnostics.NotConstant, decl.Init.Span, "The initializer of an override must be a constant or override expression.");
                return null;
            }

            if (declared is not null)
            {
                init = ConvertTo(init, declared, decl.Init.Span, "initializer");
                if (init is null)
                {
                    return null;
                }
            }
            else
            {
                init = Concretize(init, decl.Init.Span);
                if (init is null)
                {
                    return null;
                }

                if (init.Type is not ScalarType)
                {
                    Err(Diagnostics.InvalidType, decl.Init.Span, $"An override must be bool, i32, u32, f32 or f16, not '{init.Type}'.");
                    return null;
                }
            }
        }

        var type = declared ?? init?.Type;
        if (type is null)
        {
            Err(Diagnostics.InvalidType, decl.NameSpan, "An override needs a type or an initializer.");
            return null;
        }

        if (type is ScalarType { Kind: ScalarKind.F16 } && !_extensions.Contains("f16"))
        {
            Err(Diagnostics.ExtensionNotEnabled, decl.Span, "Using f16 requires 'enable f16;'.");
        }

        var variable = new IrVariable(decl.Name, type, VariableKind.Override, decl.NameSpan) { Initializer = init };
        foreach (var attribute in decl.Attributes)
        {
            if (attribute.Name == "id")
            {
                var id = AttributeInt(attribute, 0, 65535);
                if (id is not null)
                {
                    variable.OverrideId = (int)id;
                }
            }
            else
            {
                Err(Diagnostics.InvalidAttribute, attribute.Span, $"'@{attribute.Name}' cannot be applied to an override declaration.");
            }
        }

        _module.Globals.Add(variable);
        return variable;
    }

    private IrVariable? ResolveGlobalVar(VarDecl decl)
    {
        IrType? type;
        IrExpr? init = null;
        if (decl.Type is not null)
        {
            type = ResolveType(decl.Type, null);
        }
        else if (decl.Init is null)
        {
            Err(Diagnostics.InvalidType, decl.NameSpan, "A module-scope variable needs a type or an initializer.");
            return null;
        }
        else
        {
            // The type is inferred from the initializer, as for a local var.
            init = CheckValue(decl.Init, null);
            init = init is null ? null : Concretize(init, decl.Init.Span);
            type = init?.Type;
        }

        if (type is null)
        {
            return null;
        }

        AddressSpace space;
        if (decl.AddressSpace is null)
        {
            if (!Types.IsHandle(type))
            {
                Err(Diagnostics.InvalidAddressSpace, decl.NameSpan, "A module-scope variable that is not a texture or sampler needs an address space, such as var<private>.");
                return null;
            }

            space = AddressSpace.Handle;
        }
        else
        {
            var parsed = ParseAddressSpace(decl.AddressSpace);
            if (parsed is null)
            {
                return null;
            }

            space = parsed.Value;
            if (space is AddressSpace.Function)
            {
                Err(Diagnostics.InvalidAddressSpace, decl.AddressSpace.Span, "A module-scope variable cannot be in the function address space.");
                return null;
            }

            if (Types.IsHandle(type))
            {
                Err(Diagnostics.InvalidAddressSpace, decl.AddressSpace.Span, "Textures and samplers must be declared without an address space.");
                return null;
            }
        }

        var access = DefaultAccess(space);
        if (decl.AccessMode is not null)
        {
            var mode = ParseAccessMode(decl.AccessMode);
            if (mode is null)
            {
                return null;
            }

            if (space != AddressSpace.Storage)
            {
                Err(Diagnostics.InvalidAccessMode, decl.AccessMode.Span, $"An access mode is only allowed on storage variables, not in the {PointerType.AddressSpaceName(space)} address space.");
                return null;
            }

            if (mode == AccessMode.Write)
            {
                Err(Diagnostics.InvalidAccessMode, decl.AccessMode.Span, "A storage variable can be read or read_write, not write.");
                return null;
            }

            access = mode.Value;
        }

        if (!ValidateStoreType(type, space, (decl.Type ?? decl.Init!).Span, decl.Name))
        {
            return null;
        }

        if (decl.Init is not null)
        {
            if (space != AddressSpace.Private)
            {
                Err(Diagnostics.InvalidAddressSpace, decl.Init.Span, $"Variables in the {PointerType.AddressSpaceName(space)} address space cannot have an initializer.");
                return null;
            }

            init = CheckValue(decl.Init, null);
            if (init is null)
            {
                return null;
            }

            if (!init.IsOverrideExpression)
            {
                Err(Diagnostics.NotConstant, decl.Init.Span, "The initializer of a module-scope variable must be a constant or override expression.");
                return null;
            }

            init = ConvertTo(init, type, decl.Init.Span, "initializer");
            if (init is null)
            {
                return null;
            }
        }

        var variable = new IrVariable(decl.Name, type, VariableKind.GlobalVar, decl.NameSpan) { Space = space, Access = access, Initializer = init };
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var attribute in decl.Attributes)
        {
            if (!seen.Add(attribute.Name))
            {
                Err(Diagnostics.InvalidAttribute, attribute.Span, $"The attribute '@{attribute.Name}' is repeated.");
                continue;
            }

            switch (attribute.Name)
            {
                case "group":
                    variable.Group = (int?)AttributeInt(attribute, 0, int.MaxValue);
                    break;
                case "binding":
                    variable.Binding = (int?)AttributeInt(attribute, 0, int.MaxValue);
                    break;
                default:
                    Err(Diagnostics.InvalidAttribute, attribute.Span, $"'@{attribute.Name}' cannot be applied to a variable declaration.");
                    break;
            }
        }

        var isResource = space is AddressSpace.Uniform or AddressSpace.Storage or AddressSpace.Handle;
        if (isResource && (variable.Group is null || variable.Binding is null))
        {
            Err(Diagnostics.MissingBinding, decl.NameSpan, $"The resource variable '{decl.Name}' needs both @group and @binding.");
        }
        else if (!isResource && (variable.Group is not null || variable.Binding is not null))
        {
            Err(Diagnostics.InvalidAttribute, decl.NameSpan, "@group and @binding only apply to uniform, storage, texture and sampler variables.");
        }

        if (space == AddressSpace.Storage && access != AccessMode.ReadWrite && Types.ContainsAtomic(type))
        {
            Err(Diagnostics.InvalidAccessMode, decl.NameSpan, "A storage variable that contains atomics must use the read_write access mode.");
        }

        if (space != AddressSpace.Storage && Types.ContainsVectorAtomic(type))
        {
            Err(Diagnostics.InvalidType, decl.NameSpan, "An 'atomic<vec2<u32>>' can only be held in the storage address space.");
        }

        _module.Globals.Add(variable);
        return variable;
    }

    private static AccessMode DefaultAccess(AddressSpace space) => space is AddressSpace.Uniform or AddressSpace.Storage or AddressSpace.Handle ? AccessMode.Read : AccessMode.ReadWrite;

    private AddressSpace? ParseAddressSpace(Expr expr)
    {
        if (expr is IdentExpr { TemplateArgs: null } id && !_globals.ContainsKey(id.Name))
        {
            switch (id.Name)
            {
                case "function":
                    return AddressSpace.Function;
                case "private":
                    return AddressSpace.Private;
                case "workgroup":
                    return AddressSpace.Workgroup;
                case "uniform":
                    return AddressSpace.Uniform;
                case "storage":
                    return AddressSpace.Storage;
            }
        }

        Err(Diagnostics.InvalidAddressSpace, expr.Span, "Expected an address space: function, private, workgroup, uniform or storage.");
        return null;
    }

    private AccessMode? ParseAccessMode(Expr expr)
    {
        if (expr is IdentExpr { TemplateArgs: null } id && !_globals.ContainsKey(id.Name))
        {
            switch (id.Name)
            {
                case "read":
                    return AccessMode.Read;
                case "write":
                    return AccessMode.Write;
                case "read_write":
                    return AccessMode.ReadWrite;
            }
        }

        Err(Diagnostics.InvalidAccessMode, expr.Span, "Expected an access mode: read, write or read_write.");
        return null;
    }

    /// <summary>Checks that a variable's store type may live in the address space.</summary>
    private bool ValidateStoreType(IrType type, AddressSpace space, SourceSpan span, string name)
    {
        if (Types.ContainsF16(type) && !_extensions.Contains("f16"))
        {
            Err(Diagnostics.ExtensionNotEnabled, span, "Using f16 requires 'enable f16;'.");
            return false;
        }

        if (space != AddressSpace.Workgroup && Types.ContainsOverrideSized(type))
        {
            Err(Diagnostics.InvalidArraySize, span, $"An array sized by an override can only be used in the workgroup address space, not for '{name}'.");
            return false;
        }

        switch (space)
        {
            case AddressSpace.Handle:
                return true;
            case AddressSpace.Function:
            case AddressSpace.Private:
                if (!Types.IsConstructible(type))
                {
                    Err(Diagnostics.InvalidType, span, $"The variable '{name}' cannot have the type '{type}' in the {PointerType.AddressSpaceName(space)} address space; it must be constructible.");
                    return false;
                }

                return true;
            case AddressSpace.Workgroup:
                if (!Types.IsFixedFootprint(type))
                {
                    Err(Diagnostics.InvalidType, span, $"A workgroup variable needs a type of fixed size, not '{type}'.");
                    return false;
                }

                return true;
            case AddressSpace.Uniform:
                if (!Types.IsConstructible(type) || !Types.IsHostShareable(type) || Types.ContainsAtomic(type))
                {
                    Err(Diagnostics.InvalidType, span, $"A uniform variable needs a constructible, host-shareable type, not '{type}'.");
                    return false;
                }

                return true;
            default:
                if (!Types.IsHostShareable(type) || !Types.IsPlain(type))
                {
                    Err(Diagnostics.InvalidType, span, $"A storage variable needs a host-shareable type, not '{type}'.");
                    return false;
                }

                return true;
        }
    }

    private IrFunction? ResolveFunctionSignature(FunctionDecl decl)
    {
        var function = new IrFunction(decl.Name, decl.NameSpan) { Declaration = decl };
        var failed = false;
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var parameter in decl.Params)
        {
            var type = ResolveType(parameter.Type, null);
            if (type is null)
            {
                failed = true;
                continue;
            }

            if (!names.Add(parameter.Name))
            {
                Err(Diagnostics.Redeclaration, parameter.Span, $"The parameter '{parameter.Name}' is declared twice.");
                failed = true;
                continue;
            }

            if (!(Types.IsConstructible(type) || type is PointerType || Types.IsHandle(type)))
            {
                Err(Diagnostics.InvalidType, parameter.Type.Span, $"A function parameter cannot have the type '{type}'.");
                failed = true;
                continue;
            }

            if (Types.ContainsF16(type) && !_extensions.Contains("f16"))
            {
                Err(Diagnostics.ExtensionNotEnabled, parameter.Type.Span, "Using f16 requires 'enable f16;'.");
            }

            var variable = new IrVariable(parameter.Name, type, VariableKind.Parameter, parameter.Span);
            function.Parameters.Add(variable);
        }

        if (decl.ReturnType is not null)
        {
            var returnType = ResolveType(decl.ReturnType, null);
            if (returnType is null)
            {
                failed = true;
            }
            else if (!Types.IsConstructible(returnType))
            {
                Err(Diagnostics.InvalidType, decl.ReturnType.Span, $"A function cannot return '{returnType}'.");
                failed = true;
            }
            else
            {
                if (Types.ContainsF16(returnType) && !_extensions.Contains("f16"))
                {
                    Err(Diagnostics.ExtensionNotEnabled, decl.ReturnType.Span, "Using f16 requires 'enable f16;'.");
                }

                function.ReturnType = returnType;
            }
        }

        if (failed)
        {
            return null;
        }

        _module.Functions.Add(function);
        return function;
    }

    // ---- type resolution ---------------------------------------------------------------------------------------------------

    private static readonly Dictionary<string, (int Size, string Element)> s_vectorAliases = new(StringComparer.Ordinal)
    {
        ["vec2i"] = (2, "i32"), ["vec3i"] = (3, "i32"), ["vec4i"] = (4, "i32"),
        ["vec2u"] = (2, "u32"), ["vec3u"] = (3, "u32"), ["vec4u"] = (4, "u32"),
        ["vec2f"] = (2, "f32"), ["vec3f"] = (3, "f32"), ["vec4f"] = (4, "f32"),
        ["vec2h"] = (2, "f16"), ["vec3h"] = (3, "f16"), ["vec4h"] = (4, "f16"),
    };

    private static readonly HashSet<string> s_texelFormats =
    [
        "rgba8unorm", "rgba8snorm", "rgba8uint", "rgba8sint", "rgba16uint", "rgba16sint", "rgba16float", "r32uint", "r32sint", "r32float", "rg32uint", "rg32sint",
        "rg32float", "rgba32uint", "rgba32sint", "rgba32float", "bgra8unorm", "r8unorm", "r8snorm", "r8uint", "r8sint", "rg8unorm", "rg8snorm", "rg8uint", "rg8sint",
        "r16unorm", "r16snorm", "r16uint", "r16sint", "r16float", "rg16unorm", "rg16snorm", "rg16uint", "rg16sint", "rg16float", "rgba16unorm", "rgba16snorm", "rgb10a2uint", "rgb10a2unorm",
        "rg11b10ufloat",
    ];

    private static ScalarType? ScalarByName(string name) => name switch
    {
        "bool" => ScalarType.Bool,
        "i32" => ScalarType.I32,
        "u32" => ScalarType.U32,
        "f32" => ScalarType.F32,
        "f16" => ScalarType.F16,
        _ => null,
    };

    /// <summary>Resolves a type expression: a user-declared structure or alias, or a predeclared type.</summary>
    private IrType? ResolveType(Expr expr, Scope? scope)
    {
        if (expr is not IdentExpr id)
        {
            Err(Diagnostics.ExpectedType, expr.Span, "Expected a type.");
            return null;
        }

        var found = Find(id.Name, scope);
        if (found.Local is not null)
        {
            Err(Diagnostics.NotAType, id.Span, $"'{id.Name}' is a value, not a type.");
            return null;
        }

        if (found.Global is { } global)
        {
            if (global.Kind is GlobalKind.Struct or GlobalKind.Alias)
            {
                if (id.TemplateArgs is not null)
                {
                    Err(Diagnostics.InvalidTemplateList, id.Span, $"'{id.Name}' does not take template arguments.");
                    return null;
                }

                ResolveGlobal(global);
                return global.Type;
            }

            Err(Diagnostics.NotAType, id.Span, $"'{id.Name}' is not a type.");
            return null;
        }

        return ResolvePredeclaredType(id, scope);
    }

    private IrType? NoTemplate(IdentExpr id, IrType type)
    {
        if (id.TemplateArgs is not null)
        {
            Err(Diagnostics.InvalidTemplateList, id.Span, $"'{id.Name}' does not take template arguments.");
            return null;
        }

        return type;
    }

    private bool CheckF16(ScalarType element, SourceSpan span)
    {
        if (element.Kind == ScalarKind.F16 && !_extensions.Contains("f16"))
        {
            Err(Diagnostics.ExtensionNotEnabled, span, "Using f16 requires 'enable f16;'.");
            return false;
        }

        return true;
    }

    private IrType? ResolvePredeclaredType(IdentExpr id, Scope? scope)
    {
        var name = id.Name;
        var scalar = ScalarByName(name);
        if (scalar is not null)
        {
            return CheckF16(scalar, id.Span) ? NoTemplate(id, scalar) : null;
        }

        if (s_vectorAliases.TryGetValue(name, out var alias))
        {
            var element = ScalarByName(alias.Element)!;
            return CheckF16(element, id.Span) ? NoTemplate(id, Types.Vec(alias.Size, element)) : null;
        }

        if (TryParseMatrixName(name, out var columns, out var rows, out var suffix))
        {
            if (suffix is not null)
            {
                var element = suffix == "f" ? ScalarType.F32 : ScalarType.F16;
                return CheckF16(element, id.Span) ? NoTemplate(id, Types.Mat(columns, rows, element)) : null;
            }

            var args = TemplateArity(id, 1, 1);
            if (args is null)
            {
                return null;
            }

            var inner = ResolveType(args[0], scope);
            if (inner is not ScalarType { Kind: ScalarKind.F32 or ScalarKind.F16 } e)
            {
                if (inner is not null)
                {
                    Err(Diagnostics.InvalidTemplateList, args[0].Span, $"A matrix element type must be f32 or f16, not '{inner}'.");
                }

                return null;
            }

            return CheckF16(e, id.Span) ? Types.Mat(columns, rows, e) : null;
        }

        switch (name)
        {
            case "vec2":
            case "vec3":
            case "vec4":
                {
                    var args = TemplateArity(id, 1, 1);
                    if (args is null)
                    {
                        return null;
                    }

                    var inner = ResolveType(args[0], scope);
                    if (inner is not ScalarType { IsAbstract: false } e)
                    {
                        if (inner is not null)
                        {
                            Err(Diagnostics.InvalidTemplateList, args[0].Span, $"A vector element type must be bool, i32, u32, f32 or f16, not '{inner}'.");
                        }

                        return null;
                    }

                    return CheckF16(e, id.Span) ? Types.Vec(name[3] - '0', e) : null;
                }

            case "array":
                return ResolveArray(id, scope);
            case "atomic":
                {
                    var args = TemplateArity(id, 1, 1);
                    if (args is null)
                    {
                        return null;
                    }

                    var inner = ResolveType(args[0], scope);
                    if (inner is VectorType { Size: 2, Element.Kind: ScalarKind.U32 } && _extensions.Contains("atomic_vec2u_min_max"))
                    {
                        return Types.Atomic(inner);
                    }

                    if (inner is not ScalarType { Kind: ScalarKind.I32 or ScalarKind.U32 } e)
                    {
                        if (inner is not null)
                        {
                            Err(Diagnostics.InvalidTemplateList, args[0].Span, $"An atomic type needs i32 or u32 (or vec2<u32> with 'enable atomic_vec2u_min_max;'), not '{inner}'.");
                        }

                        return null;
                    }

                    return Types.Atomic(e);
                }

            case "ptr":
                return ResolvePointer(id, scope);
            case "sampler":
                return NoTemplate(id, Types.Sampler(false));
            case "sampler_comparison":
                return NoTemplate(id, Types.Sampler(true));
            case "texture_external":
                return NoTemplate(id, Types.Texture(TextureKind.External, TextureDimension.D2, null));
        }

        if (name.StartsWith("texture_", StringComparison.Ordinal))
        {
            return ResolveTexture(id, scope);
        }

        Err(Diagnostics.UnknownType, id.Span, $"'{name}' is not a type.");
        return null;
    }

    private static bool TryParseMatrixName(string name, out int columns, out int rows, out string? suffix)
    {
        columns = 0;
        rows = 0;
        suffix = null;
        if (name.Length < 6 || !name.StartsWith("mat", StringComparison.Ordinal) || name[4] != 'x')
        {
            return false;
        }

        if (name[3] is < '2' or > '4' || name[5] is < '2' or > '4')
        {
            return false;
        }

        columns = name[3] - '0';
        rows = name[5] - '0';
        if (name.Length == 6)
        {
            return true;
        }

        if (name.Length == 7 && name[6] is 'f' or 'h')
        {
            suffix = name[6].ToString();
            return true;
        }

        return false;
    }

    private List<Expr>? TemplateArity(IdentExpr id, int min, int max)
    {
        var args = id.TemplateArgs;
        if (args is null || args.Count < min || args.Count > max)
        {
            Err(Diagnostics.InvalidTemplateList, id.Span, args is null ? $"'{id.Name}' needs template arguments." : $"'{id.Name}' takes {(min == max ? min.ToString() : $"{min} to {max}")} template argument(s) but got {args.Count}.");
            return null;
        }

        return args;
    }

    private IrType? ResolveArray(IdentExpr id, Scope? scope)
    {
        var args = TemplateArity(id, 1, 2);
        if (args is null)
        {
            return null;
        }

        var element = ResolveType(args[0], scope);
        if (element is null)
        {
            return null;
        }

        if (!Types.IsPlain(element) || !Types.IsFixedFootprint(element))
        {
            Err(Diagnostics.InvalidType, args[0].Span, $"An array element cannot have the type '{element}'.");
            return null;
        }

        if (Types.ContainsF16(element) && !_extensions.Contains("f16"))
        {
            Err(Diagnostics.ExtensionNotEnabled, args[0].Span, "Using f16 requires 'enable f16;'.");
            return null;
        }

        if (args.Count == 1)
        {
            return Types.Array(element, null);
        }

        var count = CheckValue(args[1], scope);
        if (count is null)
        {
            return null;
        }

        if (count.Type is not ScalarType { IsInteger: true })
        {
            Err(Diagnostics.InvalidArraySize, args[1].Span, $"The element count of an array must be an integer, not '{count.Type}'.");
            return null;
        }

        if (count.Constant is not null)
        {
            if (count.Constant.IsOpaque)
            {
                return Types.Array(element, 1);
            }

            var n = count.Constant.Int;
            if (n < 1 || n > int.MaxValue)
            {
                Err(Diagnostics.InvalidArraySize, args[1].Span, $"The element count of an array must be at least 1, not {n}.");
                return null;
            }

            return Types.Array(element, (int)n);
        }

        if (count.IsOverrideExpression)
        {
            return Types.Array(element, null, _source.Text.Substring(args[1].Span.Start, args[1].Span.Length));
        }

        Err(Diagnostics.InvalidArraySize, args[1].Span, "The element count of an array must be a constant or override expression.");
        return null;
    }

    private IrType? ResolvePointer(IdentExpr id, Scope? scope)
    {
        var args = TemplateArity(id, 2, 3);
        if (args is null)
        {
            return null;
        }

        var space = ParseAddressSpace(args[0]);
        if (space is null)
        {
            return null;
        }

        var store = ResolveType(args[1], scope);
        if (store is null)
        {
            return null;
        }

        if (!Types.IsPlain(store))
        {
            Err(Diagnostics.InvalidType, args[1].Span, $"A pointer cannot point to '{store}'.");
            return null;
        }

        var access = DefaultAccess(space.Value);
        if (args.Count == 3)
        {
            var mode = ParseAccessMode(args[2]);
            if (mode is null)
            {
                return null;
            }

            if (space != AddressSpace.Storage)
            {
                Err(Diagnostics.InvalidAccessMode, args[2].Span, "Only pointers into the storage address space take an access mode.");
                return null;
            }

            if (mode == AccessMode.Write)
            {
                Err(Diagnostics.InvalidAccessMode, args[2].Span, "A storage pointer can be read or read_write, not write.");
                return null;
            }

            access = mode.Value;
        }

        return Types.Ptr(space.Value, store, access);
    }

    private IrType? ResolveTexture(IdentExpr id, Scope? scope)
    {
        var name = id.Name;
        TextureDimension? Dim(string suffix) => suffix switch
        {
            "1d" => TextureDimension.D1,
            "2d" => TextureDimension.D2,
            "2d_array" => TextureDimension.D2Array,
            "3d" => TextureDimension.D3,
            "cube" => TextureDimension.Cube,
            "cube_array" => TextureDimension.CubeArray,
            _ => null,
        };

        if (name == "texture_depth_multisampled_2d")
        {
            return NoTemplate(id, Types.Texture(TextureKind.DepthMultisampled, TextureDimension.D2, null));
        }

        if (name.StartsWith("texture_depth_", StringComparison.Ordinal))
        {
            var dim = Dim(name["texture_depth_".Length..]);
            if (dim is null or TextureDimension.D1 or TextureDimension.D3)
            {
                Err(Diagnostics.UnknownType, id.Span, $"'{name}' is not a type.");
                return null;
            }

            return NoTemplate(id, Types.Texture(TextureKind.Depth, dim.Value, null));
        }

        if (name.StartsWith("texture_storage_", StringComparison.Ordinal))
        {
            var dim = Dim(name["texture_storage_".Length..]);
            if (dim is null or TextureDimension.Cube or TextureDimension.CubeArray)
            {
                Err(Diagnostics.UnknownType, id.Span, $"'{name}' is not a type.");
                return null;
            }

            var args = TemplateArity(id, 2, 2);
            if (args is null)
            {
                return null;
            }

            if (args[0] is not IdentExpr { TemplateArgs: null } format || !s_texelFormats.Contains(format.Name) || _globals.ContainsKey(format.Name))
            {
                Err(Diagnostics.InvalidTemplateList, args[0].Span, "Expected a texel format such as rgba8unorm.");
                return null;
            }

            var access = ParseAccessMode(args[1]);
            if (access is null)
            {
                return null;
            }

            return Types.Texture(TextureKind.Storage, dim.Value, null, format.Name, access.Value);
        }

        if (name.StartsWith("texture_multisampled_", StringComparison.Ordinal))
        {
            if (name != "texture_multisampled_2d")
            {
                Err(Diagnostics.UnknownType, id.Span, $"'{name}' is not a type.");
                return null;
            }

            return SampledTexture(id, scope, TextureKind.Multisampled, TextureDimension.D2);
        }

        var sampledDim = Dim(name["texture_".Length..]);
        if (sampledDim is null)
        {
            Err(Diagnostics.UnknownType, id.Span, $"'{name}' is not a type.");
            return null;
        }

        return SampledTexture(id, scope, TextureKind.Sampled, sampledDim.Value);
    }

    private IrType? SampledTexture(IdentExpr id, Scope? scope, TextureKind kind, TextureDimension dimension)
    {
        var args = TemplateArity(id, 1, 1);
        if (args is null)
        {
            return null;
        }

        var inner = ResolveType(args[0], scope);
        if (inner is not ScalarType { Kind: ScalarKind.F32 or ScalarKind.I32 or ScalarKind.U32 } sampled)
        {
            if (inner is not null)
            {
                Err(Diagnostics.InvalidTemplateList, args[0].Span, $"The sampled type of a texture must be f32, i32 or u32, not '{inner}'.");
            }

            return null;
        }

        if (kind == TextureKind.Multisampled && dimension != TextureDimension.D2)
        {
            return null;
        }

        return Types.Texture(kind, dimension, sampled);
    }
}
