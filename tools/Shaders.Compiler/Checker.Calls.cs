using System;
using System.Collections.Generic;
using System.Linq;

namespace DotNetGE.Shaders.Compiler;

internal sealed partial class Checker
{
    private IrExpr? CheckCall(CallExpr call, Scope? scope)
    {
        var callee = call.Callee;
        var found = Find(callee.Name, scope);
        if (found.Local is not null)
        {
            Err(Diagnostics.NotCallable, callee.Span, $"'{callee.Name}' is a variable, not a function.");
            return null;
        }

        if (found.Global is { } global)
        {
            switch (global.Kind)
            {
                case GlobalKind.Function:
                    if (callee.TemplateArgs is not null)
                    {
                        Err(Diagnostics.InvalidTemplateList, callee.Span, $"The function '{callee.Name}' does not take template arguments.");
                        return null;
                    }

                    return CheckUserCall(call, global, scope);
                case GlobalKind.Struct:
                case GlobalKind.Alias:
                    return CheckConstruction(call, callee, global, scope);
                default:
                    Err(Diagnostics.NotCallable, callee.Span, $"'{callee.Name}' is a variable or constant, not a function.");
                    return null;
            }
        }

        if (IsPredeclaredName(callee.Name))
        {
            return CheckConstruction(call, callee, null, scope);
        }

        if (Builtins.IsBuiltin(callee.Name))
        {
            return CheckBuiltin(call, scope);
        }

        Err(Diagnostics.UndefinedName, callee.Span, $"'{callee.Name}' is not declared.");
        return null;
    }

    // ---- user functions ----------------------------------------------------------------------------------------------------

    private static bool HasStageAttribute(FunctionDecl declaration) => declaration.Attributes.Any(a => a.Name is "vertex" or "fragment" or "compute");

    private IrExpr? CheckUserCall(CallExpr call, GlobalSymbol global, Scope? scope)
    {
        ResolveGlobal(global);
        var function = global.Function;
        var args = CheckArguments(call.Args, scope);
        if (function is null || args is null)
        {
            return null;
        }

        if (HasStageAttribute(function.Declaration!))
        {
            Err(Diagnostics.InvalidEntryPoint, call.Span, $"The entry point '{function.Name}' cannot be called.");
            return null;
        }

        if (args.Count != function.Parameters.Count)
        {
            Err(Diagnostics.WrongArgumentCount, call.Span, $"'{function.Name}' takes {function.Parameters.Count} argument(s) but {args.Count} were given.");
            return null;
        }

        var converted = new List<IrExpr>();
        var failed = false;
        for (var i = 0; i < args.Count; i++)
        {
            var parameter = function.Parameters[i];
            var argument = ConvertTo(args[i], parameter.Type, args[i].Span, $"argument '{parameter.Name}'");
            if (argument is null)
            {
                failed = true;
            }
            else
            {
                converted.Add(argument);
            }
        }

        if (failed)
        {
            return null;
        }

        _fn?.Callees.Add(function);
        return new IrCall(function, converted) { Type = function.ReturnType, Span = call.Span };
    }

    // ---- constructors and conversions --------------------------------------------------------------------------------------

    private IrExpr? Construction(IrType type, List<IrExpr> converted, SourceSpan span)
    {
        var node = new IrConstruct(converted) { Type = type, Span = span, IsOverrideExpression = converted.All(a => a.IsOverrideExpression) };
        if (converted.All(a => a.Constant is not null))
        {
            var value = converted.Count == 0 ? ConstEvaluator.Zero(type) : _eval.Construct(type, converted.Select(a => a.Constant!).ToList(), span);
            if (value is null)
            {
                return null;
            }

            node.Constant = value;
        }

        return node;
    }

    private IrExpr? ValueConversion(IrExpr operand, IrType target, SourceSpan span)
    {
        if (operand.Type.Key == target.Key)
        {
            return operand;
        }

        var node = new IrConversion(operand) { Type = target, Span = span, IsOverrideExpression = operand.IsOverrideExpression };
        if (operand.Constant is { } constant)
        {
            var value = _eval.Convert(constant, target, span, true);
            if (value is null)
            {
                return null;
            }

            node.Constant = value;
        }

        return node;
    }

    private IrExpr? CheckConstruction(CallExpr call, IdentExpr callee, GlobalSymbol? global, Scope? scope)
    {
        IrType? target = null;
        string? inferred = null;
        var a = 0;
        var b = 0;
        if (global is not null)
        {
            ResolveGlobal(global);
            target = global.Type;
            if (target is null)
            {
                return null;
            }

            if (callee.TemplateArgs is not null)
            {
                Err(Diagnostics.InvalidTemplateList, callee.Span, $"'{callee.Name}' does not take template arguments.");
                return null;
            }
        }
        else if (callee.TemplateArgs is null && callee.Name is "vec2" or "vec3" or "vec4")
        {
            inferred = "vec";
            a = callee.Name[3] - '0';
        }
        else if (callee.TemplateArgs is null && TryParseMatrixName(callee.Name, out a, out b, out var suffix) && suffix is null)
        {
            inferred = "mat";
        }
        else if (callee.TemplateArgs is null && callee.Name == "array")
        {
            inferred = "array";
        }
        else
        {
            target = ResolvePredeclaredType(callee, scope);
            if (target is null)
            {
                return null;
            }
        }

        var args = CheckArguments(call.Args, scope);
        if (args is null)
        {
            return null;
        }

        var span = call.Span;
        switch (inferred)
        {
            case "vec":
                return ConstructVector(null, a, args, span);
            case "mat":
                return ConstructMatrix(null, a, b, args, span);
            case "array":
                return ConstructArray(null, args, span);
        }

        switch (target)
        {
            case ScalarType scalar:
                return ConstructScalar(scalar, args, span);
            case VectorType vector:
                return ConstructVector(vector.Element, vector.Size, args, span);
            case MatrixType matrix:
                return ConstructMatrix(matrix.Element, matrix.Columns, matrix.Rows, args, span);
            case ArrayType array:
                return ConstructArray(array, args, span);
            case StructType structure:
                return ConstructStruct(structure, args, span);
            default:
                Err(Diagnostics.InvalidConstructor, call.Span, $"A value of type '{target}' cannot be constructed.");
                return null;
        }
    }

    private IrExpr? ConstructScalar(ScalarType scalar, List<IrExpr> args, SourceSpan span)
    {
        if (args.Count == 0)
        {
            return MakeConst(scalar, ConstEvaluator.Zero(scalar), span);
        }

        if (args.Count != 1 || args[0].Type is not ScalarType)
        {
            Err(Diagnostics.InvalidConstructor, span, $"'{scalar}' is constructed from nothing or from one scalar value, not from {Describe(args)}.");
            return null;
        }

        return ValueConversion(args[0], scalar, span);
    }

    private static string Describe(List<IrExpr> args) => args.Count == 0 ? "no arguments" : "(" + string.Join(", ", args.Select(a => a.Type.ToString())) + ")";

    private IrExpr? ConstructVector(ScalarType? element, int size, List<IrExpr> args, SourceSpan span)
    {
        if (args.Count == 0)
        {
            var zeroType = Types.Vec(size, element ?? ScalarType.AbstractInt);
            return MakeConst(zeroType, ConstEvaluator.Zero(zeroType), span);
        }

        if (args.Any(x => x.Type is not (ScalarType or VectorType)))
        {
            Err(Diagnostics.InvalidConstructor, span, $"A vector is constructed from scalars and vectors, not from {Describe(args)}.");
            return null;
        }

        if (args.Count == 1)
        {
            var only = args[0];
            if (only.Type is ScalarType scalar)
            {
                if (element is null)
                {
                    return Construction(Types.Vec(size, scalar), [only], span);
                }

                var splat = ConvertTo(only, element, only.Span, "vector component", Diagnostics.InvalidConstructor);
                return splat is null ? null : Construction(Types.Vec(size, element), [splat], span);
            }

            var vector = (VectorType)only.Type;
            if (vector.Size != size)
            {
                Err(Diagnostics.InvalidConstructor, span, $"A vector of {size} components cannot be constructed from '{vector}'.");
                return null;
            }

            return element is null ? only : ValueConversion(only, Types.Vec(size, element), span);
        }

        var total = args.Sum(x => x.Type is VectorType v ? v.Size : 1);
        if (total != size)
        {
            Err(Diagnostics.InvalidConstructor, span, $"A vector of {size} components cannot be constructed from {Describe(args)}, which has {total} components.");
            return null;
        }

        var target = element;
        if (target is null)
        {
            foreach (var arg in args)
            {
                var e = Types.ElementOf(arg.Type)!;
                target = target is null ? e : Unify(target, e);
                if (target is null)
                {
                    Err(Diagnostics.InvalidConstructor, span, $"The components {Describe(args)} do not share a common type.");
                    return null;
                }
            }
        }

        var converted = new List<IrExpr>();
        foreach (var arg in args)
        {
            var c = ConvertTo(arg, WithElement(arg.Type, target!), arg.Span, "vector component", Diagnostics.InvalidConstructor);
            if (c is null)
            {
                return null;
            }

            converted.Add(c);
        }

        return Construction(Types.Vec(size, target!), converted, span);
    }

    private IrExpr? ConstructMatrix(ScalarType? element, int columns, int rows, List<IrExpr> args, SourceSpan span)
    {
        if (args.Count == 0)
        {
            var zeroType = Types.Mat(columns, rows, element ?? ScalarType.AbstractFloat);
            return MakeConst(zeroType, ConstEvaluator.Zero(zeroType), span);
        }

        if (args.Count == 1 && args[0].Type is MatrixType other)
        {
            if (other.Columns != columns || other.Rows != rows)
            {
                Err(Diagnostics.InvalidConstructor, span, $"A mat{columns}x{rows} cannot be constructed from '{other}'.");
                return null;
            }

            return element is null ? args[0] : ValueConversion(args[0], Types.Mat(columns, rows, element), span);
        }

        var allVectors = args.Count == columns && args.All(x => x.Type is VectorType v && v.Size == rows);
        var allScalars = args.Count == columns * rows && args.All(x => x.Type is ScalarType);
        if (!allVectors && !allScalars)
        {
            Err(Diagnostics.InvalidConstructor, span, $"A mat{columns}x{rows} is constructed from {columns} column vectors or {columns * rows} scalars, not from {Describe(args)}.");
            return null;
        }

        var target = element;
        if (target is null)
        {
            foreach (var arg in args)
            {
                var e = Types.ElementOf(arg.Type)!;
                target = target is null ? e : Unify(target, e);
                if (target is null)
                {
                    Err(Diagnostics.InvalidConstructor, span, $"The components {Describe(args)} do not share a common type.");
                    return null;
                }
            }

            if (target!.Kind == ScalarKind.AbstractInt)
            {
                target = ScalarType.AbstractFloat;
            }

            if (!target.IsFloat)
            {
                Err(Diagnostics.InvalidConstructor, span, $"A matrix needs floating point components, not '{target}'.");
                return null;
            }
        }

        var converted = new List<IrExpr>();
        foreach (var arg in args)
        {
            var c = ConvertTo(arg, WithElement(arg.Type, target!), arg.Span, "matrix component", Diagnostics.InvalidConstructor);
            if (c is null)
            {
                return null;
            }

            converted.Add(c);
        }

        return Construction(Types.Mat(columns, rows, target!), converted, span);
    }

    private IrExpr? ConstructArray(ArrayType? known, List<IrExpr> args, SourceSpan span)
    {
        if (known is not null)
        {
            if (known.Count is null)
            {
                Err(Diagnostics.InvalidConstructor, span, $"'{known}' has no fixed size and cannot be constructed.");
                return null;
            }

            if (args.Count != 0 && args.Count != known.Count)
            {
                Err(Diagnostics.InvalidConstructor, span, $"'{known}' needs {known.Count} elements but {args.Count} were given.");
                return null;
            }

            if (args.Count == 0)
            {
                return Types.IsConstructible(known) ? Construction(known, [], span) : Fail(span, $"'{known}' cannot be constructed.");
            }

            var converted = new List<IrExpr>();
            foreach (var arg in args)
            {
                var c = ConvertTo(arg, known.Element, arg.Span, "array element", Diagnostics.InvalidConstructor);
                if (c is null)
                {
                    return null;
                }

                converted.Add(c);
            }

            return Construction(known, converted, span);
        }

        if (args.Count == 0)
        {
            Err(Diagnostics.InvalidConstructor, span, "'array' without template arguments needs at least one element.");
            return null;
        }

        var element = args[0].Type;
        foreach (var arg in args.Skip(1))
        {
            var unified = UnifyTypes(element, arg.Type);
            if (unified is null)
            {
                Err(Diagnostics.InvalidConstructor, span, $"The array elements {Describe(args)} do not share a common type.");
                return null;
            }

            element = unified;
        }

        if (!Types.IsConstructible(element))
        {
            Err(Diagnostics.InvalidConstructor, span, $"An array of '{element}' cannot be constructed.");
            return null;
        }

        var items = new List<IrExpr>();
        foreach (var arg in args)
        {
            var c = ConvertTo(arg, element, arg.Span, "array element", Diagnostics.InvalidConstructor);
            if (c is null)
            {
                return null;
            }

            items.Add(c);
        }

        return Construction(Types.Array(element, args.Count), items, span);
    }

    private IrExpr? Fail(SourceSpan span, string message)
    {
        Err(Diagnostics.InvalidConstructor, span, message);
        return null;
    }

    private IrExpr? ConstructStruct(StructType structure, List<IrExpr> args, SourceSpan span)
    {
        if (args.Count == 0)
        {
            return Types.IsConstructible(structure) ? Construction(structure, [], span) : Fail(span, $"'{structure.Name}' cannot be constructed.");
        }

        if (!Types.IsConstructible(structure))
        {
            return Fail(span, $"'{structure.Name}' cannot be constructed.");
        }

        if (args.Count != structure.Members.Count)
        {
            return Fail(span, $"'{structure.Name}' has {structure.Members.Count} members but {args.Count} arguments were given.");
        }

        var converted = new List<IrExpr>();
        for (var i = 0; i < args.Count; i++)
        {
            var c = ConvertTo(args[i], structure.Members[i].Type, args[i].Span, $"member '{structure.Members[i].Name}'", Diagnostics.InvalidConstructor);
            if (c is null)
            {
                return null;
            }

            converted.Add(c);
        }

        return Construction(structure, converted, span);
    }

    // ---- builtin functions -------------------------------------------------------------------------------------------------

    private IrExpr? CheckBuiltin(CallExpr call, Scope? scope)
    {
        var name = call.Callee.Name;
        if (name != "bitcast" && call.Callee.TemplateArgs is not null)
        {
            Err(Diagnostics.InvalidTemplateList, call.Callee.Span, $"'{name}' does not take template arguments.");
            return null;
        }

        var args = CheckArguments(call.Args, scope);
        if (args is null)
        {
            return null;
        }

        if (_fn is not null)
        {
            if (Builtins.IsFragmentOnly(name))
            {
                _fn.FragmentOnlyBuiltin ??= name;
            }

            if (Builtins.IsComputeOnly(name))
            {
                _fn.ComputeOnlyBuiltin ??= name;
            }

            if (Builtins.IsSubgroup(name))
            {
                _fn.SubgroupBuiltin ??= name;
            }
        }

        if (Builtins.IsSubgroup(name) && !_extensions.Contains("subgroups"))
        {
            Err(Diagnostics.ExtensionNotEnabled, call.Callee.Span, $"'{name}' requires 'enable subgroups;'.");
            return null;
        }

        if (Builtins.IsSpecial(name))
        {
            return CheckSpecialBuiltin(call, name, args);
        }

        Overload? best = null;
        int[]? bestRanks = null;
        foreach (var overload in Builtins.Overloads(name))
        {
            if (overload.Params.Length != args.Count)
            {
                continue;
            }

            var ranks = new int[args.Count];
            var ok = true;
            for (var i = 0; i < args.Count && ok; i++)
            {
                var rank = Types.ConversionRank(args[i].Type, overload.Params[i]);
                if (rank is null)
                {
                    ok = false;
                }
                else
                {
                    ranks[i] = rank.Value;
                }
            }

            if (!ok)
            {
                continue;
            }

            if (bestRanks is null || Compare(ranks, bestRanks) < 0)
            {
                best = overload;
                bestRanks = ranks;
            }
        }

        if (best is null)
        {
            if (!Builtins.Overloads(name).Any(o => o.Params.Length == args.Count))
            {
                Err(Diagnostics.WrongArgumentCount, call.Span, $"'{name}' does not take {args.Count} argument(s).");
                return null;
            }

            Err(Diagnostics.NoMatchingOverload, call.Span, $"No overload of '{name}' accepts {Describe(args)}.");
            return null;
        }

        var converted = new List<IrExpr>();
        for (var i = 0; i < args.Count; i++)
        {
            var c = ConvertTo(args[i], best.Params[i], args[i].Span, "argument");
            if (c is null)
            {
                return null;
            }

            converted.Add(c);
        }

        return FinishBuiltin(name, converted, best.Return, call.Span);
    }

    private static int Compare(int[] a, int[] b)
    {
        for (var i = 0; i < a.Length; i++)
        {
            if (a[i] != b[i])
            {
                return a[i].CompareTo(b[i]);
            }
        }

        return 0;
    }

    private IrExpr? FinishBuiltin(string name, List<IrExpr> converted, IrType returnType, SourceSpan span)
    {
        var node = new IrBuiltinCall(name, converted) { Type = returnType, Span = span };
        if (!CheckSubgroupArgument(name, converted, span))
        {
            return null;
        }

        if (name == "smoothstep" && converted[0].Constant is { IsOpaque: false } low && converted[1].Constant is { IsOpaque: false } high
            && !converted.All(a => a.Constant is not null))
        {
            // The edges are already known to coincide, whatever the third argument turns out to be at run time.
            var lows = low.Elements ?? [low];
            var highs = high.Elements ?? [high];
            if (lows.Zip(highs).Any(pair => pair.First.Float == pair.Second.Float))
            {
                Err(Diagnostics.ConstantOverflow, span, "'smoothstep' needs different low and high edges.");
                return null;
            }
        }

        if (Builtins.IsConstEvaluable(name))
        {
            node.IsOverrideExpression = converted.All(a => a.IsOverrideExpression);
            if (converted.All(a => a.Constant is not null))
            {
                var value = _eval.Builtin(name, converted.Select(a => a.Constant!).ToList(), returnType, span);
                if (value is null)
                {
                    return null;
                }

                node.Constant = value;
            }
        }

        return node;
    }

    /// <summary>
    /// The lane operand of the subgroup builtins: broadcast ids must be constant (0..3 for a quad, 0..127 for a subgroup), and any other lane
    /// operand that happens to be constant must lie in 0..127.
    /// </summary>
    private bool CheckSubgroupArgument(string name, List<IrExpr> args, SourceSpan span)
    {
        var (limit, mustBeConstant) = name switch
        {
            "quadBroadcast" => (3, true),
            "subgroupBroadcast" => (127, true),
            "subgroupShuffle" or "subgroupShuffleXor" or "subgroupShuffleUp" or "subgroupShuffleDown" => (127, false),
            _ => (-1, false),
        };
        if (limit < 0 || args.Count < 2)
        {
            return true;
        }

        var lane = args[1];
        if (lane.Constant is { IsOpaque: true })
        {
            return true;
        }

        if (lane.Constant is not { } value)
        {
            if (mustBeConstant)
            {
                Err(Diagnostics.NotConstant, lane.Span, $"The lane id of '{name}' must be a constant expression.");
                return false;
            }

            return true;
        }

        if (value.Int < 0 || value.Int > limit)
        {
            Err(Diagnostics.ValueOutOfRange, lane.Span, $"The lane operand of '{name}' must be in 0..{limit}.");
            return false;
        }

        return true;
    }

    // ---- builtins with hand-written typing ---------------------------------------------------------------------------------

    private static readonly Dictionary<string, (IrType[] Params, IrType Return)> s_fixedBuiltins = BuildFixedBuiltins();

    private static Dictionary<string, (IrType[] Params, IrType Return)> BuildFixedBuiltins()
    {
        var v4f = Types.Vec(4, ScalarType.F32);
        var v2f = Types.Vec(2, ScalarType.F32);
        var v4i = Types.Vec(4, ScalarType.I32);
        var v4u = Types.Vec(4, ScalarType.U32);
        var u = ScalarType.U32;
        return new Dictionary<string, (IrType[], IrType)>(StringComparer.Ordinal)
        {
            ["pack4x8snorm"] = ([v4f], u),
            ["pack4x8unorm"] = ([v4f], u),
            ["pack2x16snorm"] = ([v2f], u),
            ["pack2x16unorm"] = ([v2f], u),
            ["pack2x16float"] = ([v2f], u),
            ["unpack4x8snorm"] = ([u], v4f),
            ["unpack4x8unorm"] = ([u], v4f),
            ["unpack2x16snorm"] = ([u], v2f),
            ["unpack2x16unorm"] = ([u], v2f),
            ["unpack2x16float"] = ([u], v2f),
            ["pack4xI8"] = ([v4i], u),
            ["pack4xU8"] = ([v4u], u),
            ["pack4xI8Clamp"] = ([v4i], u),
            ["pack4xU8Clamp"] = ([v4u], u),
            ["unpack4xI8"] = ([u], v4i),
            ["unpack4xU8"] = ([u], v4u),
            ["dot4I8Packed"] = ([u, u], ScalarType.I32),
            ["dot4U8Packed"] = ([u, u], u),
        };
    }

    private readonly Dictionary<string, StructType> _resultStructs = new(StringComparer.Ordinal);

    private StructType ResultStruct(string name, params (string Name, IrType Type)[] members)
    {
        if (_resultStructs.TryGetValue(name, out var existing))
        {
            return existing;
        }

        var structure = new StructType(name) { IsBuiltinResult = true };
        var list = new List<StructMember>();
        var offset = 0;
        var align = 1;
        foreach (var (memberName, type) in members)
        {
            var memberAlign = Types.AlignOf(type);
            offset = Types.RoundUp(memberAlign, offset);
            var size = Types.SizeOf(type);
            list.Add(new StructMember(memberName, type, list.Count) { Offset = offset, Size = size, Align = memberAlign });
            offset += size;
            align = Math.Max(align, memberAlign);
        }

        structure.Members = list;
        structure.Align = align;
        structure.Size = Types.RoundUp(align, offset);
        _resultStructs[name] = structure;
        return structure;
    }

    private IrExpr? Builtin(string name, List<IrExpr> args, IrType returnType, SourceSpan span, bool constEvaluable)
    {
        var node = new IrBuiltinCall(name, args) { Type = returnType, Span = span };
        if (constEvaluable)
        {
            node.IsOverrideExpression = args.All(a => a.IsOverrideExpression);
            if (args.All(a => a.Constant is not null))
            {
                var value = name is "transpose" or "pack2x16float" or "unpack2x16float" ? _eval.Builtin(name, args.Select(a => a.Constant!).ToList(), returnType, span) : ConstValue.Opaque(returnType);
                if (value is null)
                {
                    return null;
                }

                node.Constant = value;
            }
        }

        return node;
    }

    private IrExpr? CheckSpecialBuiltin(CallExpr call, string name, List<IrExpr> args)
    {
        var span = call.Span;
        if (name.StartsWith("texture", StringComparison.Ordinal) && name != "textureBarrier")
        {
            return CheckTextureBuiltin(call, name, args);
        }

        IrExpr? Mismatch()
        {
            Err(Diagnostics.NoMatchingOverload, span, $"No overload of '{name}' accepts {Describe(args)}.");
            return null;
        }

        if (s_fixedBuiltins.TryGetValue(name, out var fixedSignature))
        {
            if (args.Count != fixedSignature.Params.Length)
            {
                return Mismatch();
            }

            var converted = new List<IrExpr>();
            for (var i = 0; i < args.Count; i++)
            {
                if (Types.ConversionRank(args[i].Type, fixedSignature.Params[i]) is null)
                {
                    return Mismatch();
                }

                var c = ConvertTo(args[i], fixedSignature.Params[i], args[i].Span, "argument");
                if (c is null)
                {
                    return null;
                }

                converted.Add(c);
            }

            return Builtin(name, converted, fixedSignature.Return, span, true);
        }

        switch (name)
        {
            case "workgroupBarrier":
            case "storageBarrier":
            case "textureBarrier":
                return args.Count == 0 ? Builtin(name, args, VoidType.Instance, span, false) : Mismatch();
            case "arrayLength":
                return args is [{ Type: PointerType { Space: AddressSpace.Storage, Store: ArrayType { IsRuntimeSized: true } } }] ? Builtin(name, args, ScalarType.U32, span, false) : Mismatch();
            case "workgroupUniformLoad":
                return args is [{ Type: PointerType { Space: AddressSpace.Workgroup } pointer }] && Types.IsConstructible(pointer.Store) ? Builtin(name, args, pointer.Store, span, false) : Mismatch();
            case "determinant":
                return args is [{ Type: MatrixType { Columns: var c0, Rows: var r0 } m }] && c0 == r0 && m.Element.IsFloat ? Builtin(name, args, m.Element, span, true) : Mismatch();
            case "transpose":
                {
                    if (args is not [{ Type: MatrixType tm }] || !tm.Element.IsFloat)
                    {
                        return Mismatch();
                    }

                    return Builtin(name, args, Types.Mat(tm.Rows, tm.Columns, tm.Element), span, true);
                }

            case "frexp":
            case "modf":
                {
                    if (args.Count == 1 && Types.ElementOf(args[0].Type) is { Kind: ScalarKind.AbstractInt } && Types.IsNumericScalarOrVector(args[0].Type))
                    {
                        // An abstract integer takes the abstract float overload.
                        var asFloat = ConvertTo(args[0], Types.Shaped(ScalarType.AbstractFloat, Types.ShapeOf(args[0].Type)), args[0].Span, "argument");
                        if (asFloat is null)
                        {
                            return null;
                        }

                        args = [asFloat];
                    }

                    if (args.Count != 1 || !Types.IsFloatScalarOrVector(args[0].Type))
                    {
                        return Mismatch();
                    }

                    var type = args[0].Type;
                    var element = Types.ElementOf(type)!;
                    var tag = name + "_result_" + type.ToString().Replace('<', '_').Replace(">", string.Empty, StringComparison.Ordinal);
                    var exponent = Types.Shaped(element.IsAbstract ? ScalarType.AbstractInt : ScalarType.I32, Types.ShapeOf(type));
                    var result = name == "frexp"
                        ? ResultStruct("__" + tag, ("fract", type), ("exp", exponent))
                        : ResultStruct("__" + tag, ("fract", type), ("whole", type));
                    return Builtin(name, args, result, span, true);
                }

            case "bitcast":
                return CheckBitcast(call, args);
        }

        if (name.StartsWith("atomic", StringComparison.Ordinal))
        {
            return CheckAtomic(call, name, args);
        }

        return Mismatch();
    }

    private static int BitWidth(ScalarType t) => t.Kind == ScalarKind.F16 ? 16 : 32;

    private IrExpr? CheckBitcast(CallExpr call, List<IrExpr> args)
    {
        var span = call.Span;
        if (call.Callee.TemplateArgs is not { Count: 1 } templates || args.Count != 1)
        {
            Err(Diagnostics.NoMatchingOverload, span, "'bitcast' needs one template argument, the destination type, and one argument.");
            return null;
        }

        var target = ResolveType(templates[0], null);
        if (target is null)
        {
            return null;
        }

        var source = args[0];
        if (Types.ElementOf(source.Type) is { Kind: ScalarKind.AbstractInt } && Types.ElementOf(target) is { Kind: ScalarKind.U32 } && Types.ShapeOf(source.Type) == Types.ShapeOf(target))
        {
            // An abstract integer converts to the unsigned destination itself, so bitcast<u32>(-1) is out of range instead of a reinterpretation of an i32.
            var unsigned = ConvertTo(source, target, source.Span, "argument");
            if (unsigned is null)
            {
                return null;
            }

            source = unsigned;
        }

        if (Types.IsAbstract(source.Type))
        {
            var concrete = Concretize(source, source.Span);
            if (concrete is null)
            {
                return null;
            }

            source = concrete;
        }

        var a = Types.ElementOf(source.Type);
        var b = Types.ElementOf(target);
        var okShapes = Types.IsNumericScalarOrVector(source.Type) && Types.IsNumericScalarOrVector(target);
        if (okShapes)
        {
            var bitsA = BitWidth(a!) * Math.Max(1, Types.ShapeOf(source.Type));
            var bitsB = BitWidth(b!) * Math.Max(1, Types.ShapeOf(target));
            var f16Involved = BitWidth(a!) == 16 || BitWidth(b!) == 16;
            okShapes = bitsA == bitsB && (!f16Involved || (BitWidth(a!) != BitWidth(b!)) || Types.ShapeOf(source.Type) == Types.ShapeOf(target));
            if (!f16Involved)
            {
                okShapes = Types.ShapeOf(source.Type) == Types.ShapeOf(target);
            }
        }

        if (!okShapes)
        {
            Err(Diagnostics.NoMatchingOverload, span, $"A value of type '{source.Type}' cannot be bit-cast to '{target}'.");
            return null;
        }

        var node = new IrBitcast(source) { Type = target, Span = span, IsOverrideExpression = source.IsOverrideExpression };
        if (source.Constant is not null)
        {
            if (!BitcastResultIsFinite(source.Constant, target, span))
            {
                return null;
            }

            node.Constant = ConstValue.Opaque(target);
        }

        return node;
    }

    /// <summary>A constant bit-cast to a float type must not produce an infinity or a NaN (WGSL section 7.1: every constant result is finite).</summary>
    private bool BitcastResultIsFinite(ConstValue source, IrType target, SourceSpan span)
    {
        var destination = Types.ElementOf(target);
        if (source.IsOpaque || destination is null || destination.Kind is not (ScalarKind.F32 or ScalarKind.F16))
        {
            return true;
        }

        var parts = source.Elements ?? [source];
        foreach (var part in parts)
        {
            if (part.IsOpaque || part.Type is not ScalarType { Kind: ScalarKind.I32 or ScalarKind.U32 or ScalarKind.F32 } scalar)
            {
                return true;
            }

            var word = scalar.Kind == ScalarKind.F32 ? BitConverter.SingleToUInt32Bits((float)part.Float) : (uint)part.Int;
            var finite = destination.Kind == ScalarKind.F32
                ? (word & 0x7F800000u) != 0x7F800000u
                : (word & 0x7C00u) != 0x7C00u && ((word >> 16) & 0x7C00u) != 0x7C00u;
            if (!finite)
            {
                Err(Diagnostics.ConstantOverflow, span, $"The bit pattern {word:X8} is not a finite '{destination}' value.");
                return false;
            }
        }

        return true;
    }

    private IrExpr? CheckAtomic(CallExpr call, string name, List<IrExpr> args)
    {
        var span = call.Span;
        IrExpr? Mismatch(string why)
        {
            Err(Diagnostics.NoMatchingOverload, span, $"No overload of '{name}' accepts {Describe(args)}: {why}.");
            return null;
        }

        var valueCount = name switch
        {
            "atomicLoad" => 0,
            "atomicCompareExchangeWeak" => 2,
            _ => 1,
        };
        if (args.Count != valueCount + 1)
        {
            return Mismatch("wrong number of arguments");
        }

        if (args[0].Type is not PointerType { Store: AtomicType atomic } pointer || pointer.Space is not (AddressSpace.Workgroup or AddressSpace.Storage))
        {
            return Mismatch("the first argument must be a pointer to an atomic in the workgroup or storage address space");
        }

        var isVectorStore = name is "atomicStoreMax" or "atomicStoreMin";
        if (isVectorStore != atomic.Element is VectorType)
        {
            return Mismatch(isVectorStore ? "it needs an atomic<vec2<u32>>" : "an atomic<vec2<u32>> only supports atomicStoreMax and atomicStoreMin");
        }

        if (name != "atomicLoad" && pointer.Access != AccessMode.ReadWrite)
        {
            return Mismatch("the atomic must be read_write");
        }

        var converted = new List<IrExpr> { args[0] };
        for (var i = 1; i < args.Count; i++)
        {
            var c = ConvertTo(args[i], atomic.Element, args[i].Span, "argument");
            if (c is null)
            {
                return null;
            }

            converted.Add(c);
        }

        IrType returnType = name switch
        {
            "atomicStore" or "atomicStoreMax" or "atomicStoreMin" => VoidType.Instance,
            "atomicCompareExchangeWeak" => ResultStruct("__atomic_compare_exchange_result_" + atomic.Element, ("old_value", atomic.Element), ("exchanged", ScalarType.Bool)),
            _ => atomic.Element,
        };
        return Builtin(name, converted, returnType, span, false);
    }
}
