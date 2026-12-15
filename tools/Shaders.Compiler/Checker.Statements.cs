using System;
using System.Collections.Generic;
using System.Linq;

namespace DotNetGE.Shaders.Compiler;

internal sealed partial class Checker
{
    private enum FrameKind
    {
        Loop,
        Switch,
        Continuing,
    }

    [Flags]
    private enum Behavior
    {
        None = 0,
        Next = 1,
        Break = 2,
        Continue = 4,
        Return = 8,
    }

    private IrFunction? _fn;
    private readonly List<FrameKind> _frames = [];

    private void CheckFunctionBody(IrFunction function)
    {
        var declaration = function.Declaration!;
        _fn = function;
        _frames.Clear();
        var scope = new Scope(null);
        foreach (var parameter in function.Parameters)
        {
            scope.Declare(parameter);
        }

        var body = CheckStatements(declaration.Body.Body, scope, declaration.Body.Span);
        function.Body = body;
        if (function.ReturnType is not VoidType && (BehaviorOf(body) & Behavior.Next) != 0)
        {
            Err(Diagnostics.MissingReturn, declaration.NameSpan, $"The function '{function.Name}' does not return a value on every path.");
        }

        _fn = null;
    }

    private IrBlock CheckStatements(List<Stmt> statements, Scope scope, SourceSpan span)
    {
        var block = new IrBlock { Span = span };
        foreach (var statement in statements)
        {
            var result = CheckStatement(statement, scope);
            if (result is not null)
            {
                block.Statements.Add(result);
            }
        }

        return block;
    }

    private IrBlock CheckNestedBlock(BlockStmt block, Scope parent)
    {
        CheckDiagnosticAttributes(block.Attributes);
        return CheckStatements(block.Body, new Scope(parent), block.Span);
    }

    private IrStatement? CheckStatement(Stmt statement, Scope scope)
    {
        if (statement is not BlockStmt)
        {
            CheckDiagnosticAttributes(statement.Attributes);
        }

        foreach (var attribute in statement.Attributes)
        {
            if (attribute.Name != "diagnostic")
            {
                Err(Diagnostics.InvalidAttribute, attribute.Span, $"'@{attribute.Name}' cannot be applied to a statement.");
            }
        }

        switch (statement)
        {
            case BlockStmt block:
                return CheckNestedBlock(block, scope);
            case VarDecl declaration:
                return CheckLocalDeclaration(declaration, scope);
            case AssignStmt assign:
                return CheckAssign(assign, scope);
            case IncDecStmt incDec:
                return CheckIncDec(incDec, scope);
            case CallStmt call:
                return CheckCallStatement(call, scope);
            case IfStmt ifStatement:
                return CheckIf(ifStatement, scope);
            case SwitchStmt switchStatement:
                return CheckSwitch(switchStatement, scope);
            case LoopStmt loop:
                return CheckLoop(loop, scope);
            case ForStmt forStatement:
                return CheckFor(forStatement, scope);
            case WhileStmt whileStatement:
                return CheckWhile(whileStatement, scope);
            case BreakStmt:
                if (_frames.Count == 0 || _frames[^1] == FrameKind.Continuing)
                {
                    Err(Diagnostics.InvalidControlFlow, statement.Span, "'break' is only allowed inside a loop or switch, and not directly in a continuing block.");
                    return null;
                }

                return new IrBreak { Span = statement.Span };
            case ContinueStmt:
                {
                    for (var i = _frames.Count - 1; i >= 0; i--)
                    {
                        if (_frames[i] == FrameKind.Loop)
                        {
                            return new IrContinue { Span = statement.Span };
                        }

                        if (_frames[i] == FrameKind.Continuing)
                        {
                            break;
                        }
                    }

                    Err(Diagnostics.InvalidControlFlow, statement.Span, "'continue' is only allowed inside the body of a loop, and not in a continuing block.");
                    return null;
                }

            case BreakIfStmt:
                Err(Diagnostics.InvalidControlFlow, statement.Span, "'break if' is only allowed as the last statement of a continuing block.");
                return null;
            case ReturnStmt returnStatement:
                return CheckReturn(returnStatement, scope);
            case DiscardStmt:
                _fn!.UsesDiscard = true;
                return new IrDiscard { Span = statement.Span };
            case ConstAssertStmt assert:
                CheckConstAssert(assert, scope);
                return null;
            default:
                Err(Diagnostics.ExpectedStatement, statement.Span, "This declaration is not allowed inside a function.");
                return null;
        }
    }

    // ---- declarations ------------------------------------------------------------------------------------------------------

    private void DeclareLocal(Scope scope, IrVariable variable)
    {
        if (scope.DeclaredHere(variable.Name))
        {
            Err(Diagnostics.Redeclaration, variable.Span, $"'{variable.Name}' is already declared in this scope.");
            return;
        }

        scope.Declare(variable);
    }

    private IrStatement? CheckLocalDeclaration(VarDecl declaration, Scope scope)
    {
        switch (declaration.Kind)
        {
            case DeclKind.Const:
                {
                    var constant = ResolveConst(declaration, scope, isGlobal: false);
                    if (constant is null)
                    {
                        return null;
                    }

                    DeclareLocal(scope, constant);
                    return new IrDeclare(constant, constant.Initializer) { Span = declaration.Span };
                }

            case DeclKind.Let:
                {
                    foreach (var attribute in declaration.Attributes)
                    {
                        Err(Diagnostics.InvalidAttribute, attribute.Span, $"'@{attribute.Name}' cannot be applied to a let declaration.");
                    }

                    var init = CheckValue(declaration.Init!, scope);
                    if (init is null)
                    {
                        return null;
                    }

                    if (declaration.Type is not null)
                    {
                        var declared = ResolveType(declaration.Type, scope);
                        if (declared is null)
                        {
                            return null;
                        }

                        init = ConvertTo(init, declared, declaration.Init!.Span, "initializer");
                    }
                    else
                    {
                        init = Concretize(init, declaration.Init!.Span);
                    }

                    if (init is null)
                    {
                        return null;
                    }

                    if (!(Types.IsConstructible(init.Type) || init.Type is PointerType || Types.IsHandle(init.Type)))
                    {
                        Err(Diagnostics.InvalidType, declaration.Init!.Span, $"A let cannot have the type '{init.Type}'.");
                        return null;
                    }

                    var variable = new IrVariable(declaration.Name, init.Type, VariableKind.Let, declaration.NameSpan) { Initializer = init };
                    DeclareLocal(scope, variable);
                    return new IrDeclare(variable, init) { Span = declaration.Span };
                }

            case DeclKind.Var:
                return CheckLocalVar(declaration, scope);
            default:
                Err(Diagnostics.ExpectedStatement, declaration.Span, "An override can only be declared at module scope.");
                return null;
        }
    }

    private IrStatement? CheckLocalVar(VarDecl declaration, Scope scope)
    {
        foreach (var attribute in declaration.Attributes)
        {
            Err(Diagnostics.InvalidAttribute, attribute.Span, $"'@{attribute.Name}' cannot be applied to a local variable.");
        }

        if (declaration.AddressSpace is not null)
        {
            var space = ParseAddressSpace(declaration.AddressSpace);
            if (space is null)
            {
                return null;
            }

            if (space != AddressSpace.Function)
            {
                Err(Diagnostics.InvalidAddressSpace, declaration.AddressSpace.Span, "A local variable can only be in the function address space.");
                return null;
            }
        }

        if (declaration.AccessMode is not null)
        {
            Err(Diagnostics.InvalidAccessMode, declaration.AccessMode.Span, "A local variable takes no access mode.");
            return null;
        }

        IrType? declared = null;
        if (declaration.Type is not null)
        {
            declared = ResolveType(declaration.Type, scope);
            if (declared is null)
            {
                return null;
            }
        }

        IrExpr? init = null;
        if (declaration.Init is not null)
        {
            init = CheckValue(declaration.Init, scope);
            if (init is null)
            {
                return null;
            }

            init = declared is not null ? ConvertTo(init, declared, declaration.Init.Span, "initializer") : Concretize(init, declaration.Init.Span);
            if (init is null)
            {
                return null;
            }
        }

        var type = declared ?? init?.Type;
        if (type is null)
        {
            Err(Diagnostics.InvalidType, declaration.NameSpan, "A var needs a type or an initializer.");
            return null;
        }

        if (!ValidateStoreType(type, AddressSpace.Function, (declaration.Type ?? declaration.Init!).Span, declaration.Name))
        {
            return null;
        }

        var variable = new IrVariable(declaration.Name, type, VariableKind.LocalVar, declaration.NameSpan) { Space = AddressSpace.Function, Access = AccessMode.ReadWrite, Initializer = init };
        DeclareLocal(scope, variable);
        return new IrDeclare(variable, init) { Span = declaration.Span };
    }

    // ---- simple statements -------------------------------------------------------------------------------------------------

    private static TokenKind BaseOperator(TokenKind op) => op switch
    {
        TokenKind.PlusEq => TokenKind.Plus,
        TokenKind.MinusEq => TokenKind.Minus,
        TokenKind.StarEq => TokenKind.Star,
        TokenKind.SlashEq => TokenKind.Slash,
        TokenKind.PercentEq => TokenKind.Percent,
        TokenKind.AmpEq => TokenKind.Amp,
        TokenKind.PipeEq => TokenKind.Pipe,
        TokenKind.CaretEq => TokenKind.Caret,
        TokenKind.GtGtEq => TokenKind.GtGt,
        _ => TokenKind.LtLt,
    };

    /// <summary>Checks that an expression names writable memory, returning the reference or null after reporting.</summary>
    private ReferenceType? RequireWritable(IrExpr? target, SourceSpan span)
    {
        if (target is null)
        {
            return null;
        }

        if (target.Type is not ReferenceType reference)
        {
            Err(Diagnostics.InvalidAssignmentTarget, span, "The left side of an assignment must name memory; a value, let, parameter or constant cannot be assigned to.");
            return null;
        }

        if (reference.Access == AccessMode.Read)
        {
            Err(Diagnostics.ReadOnlyTarget, span, $"The memory is read-only in the {PointerType.AddressSpaceName(reference.Space)} address space.");
            return null;
        }

        return reference;
    }

    /// <summary>
    /// Checks the left side of an assignment. Besides a reference, it may be a swizzle of a vector reference with several distinct components
    /// (the swizzle_assignment language feature): the IR keeps it as a swizzle of the reference, typed as a reference to the narrower vector.
    /// </summary>
    private IrExpr? CheckAssignTarget(Expr target, Scope scope)
    {
        if (target is MemberExpr member)
        {
            var baseExpr = CheckBase(member.Base, scope);
            if (baseExpr is null)
            {
                return null;
            }

            if (baseExpr.Type is ReferenceType { Store: VectorType vector } reference && TrySwizzle(member.Member, vector.Size, out var components) && components.Length > 1)
            {
                if (components.Distinct().Count() != components.Length)
                {
                    Err(Diagnostics.InvalidAssignmentTarget, member.MemberSpan, $"The swizzle '{member.Member}' repeats a component, so it cannot be assigned to.");
                    return null;
                }

                var written = Types.Ref(reference.Space, Types.Vec(components.Length, vector.Element), reference.Access);
                return new IrSwizzle(baseExpr, components) { Type = written, Span = member.Span };
            }
        }

        return CheckRaw(target, scope);
    }

    private IrStatement? CheckAssign(AssignStmt assign, Scope scope)
    {
        if (assign.Target is null)
        {
            var phony = CheckValue(assign.Value, scope);
            if (phony is null)
            {
                return null;
            }

            phony = Concretize(phony, assign.Value.Span);
            if (phony is null)
            {
                return null;
            }

            if (!(Types.IsConstructible(phony.Type) || phony.Type is PointerType || Types.IsHandle(phony.Type)))
            {
                Err(Diagnostics.InvalidType, assign.Value.Span, $"A value of type '{phony.Type}' cannot be assigned to '_'.");
                return null;
            }

            return new IrEvaluate(phony) { Span = assign.Span };
        }

        var target = CheckAssignTarget(assign.Target, scope);
        var value = CheckValue(assign.Value, scope);
        var reference = RequireWritable(target, assign.Target.Span);
        if (reference is null || value is null)
        {
            return null;
        }

        if (!Types.IsConstructible(reference.Store))
        {
            Err(Diagnostics.InvalidType, assign.Target.Span, $"A value of type '{reference.Store}' cannot be assigned.");
            return null;
        }

        if (assign.Op == TokenKind.Eq)
        {
            var converted = ConvertTo(value, reference.Store, assign.Value.Span, "assigned value");
            return converted is null ? null : new IrAssign(target!, converted) { Span = assign.Span };
        }

        var combined = MakeBinary(BaseOperator(assign.Op), Load(target!), value, assign.Span);
        if (combined is null)
        {
            return null;
        }

        if (combined.Type.Key != reference.Store.Key)
        {
            Err(Diagnostics.TypeMismatch, assign.Span, $"The result of the operation has type '{combined.Type}', which cannot be assigned to '{reference.Store}'.");
            return null;
        }

        return new IrAssign(target!, combined) { Span = assign.Span };
    }

    private IrStatement? CheckIncDec(IncDecStmt statement, Scope scope)
    {
        var target = CheckRaw(statement.Target, scope);
        var reference = RequireWritable(target, statement.Target.Span);
        if (reference is null)
        {
            return null;
        }

        if (reference.Store is not ScalarType { Kind: ScalarKind.I32 or ScalarKind.U32 } scalar)
        {
            Err(Diagnostics.InvalidOperandTypes, statement.Span, $"'{(statement.Increment ? "++" : "--")}' needs an i32 or u32 variable, not '{reference.Store}'.");
            return null;
        }

        var one = MakeConst(scalar, ConstValue.FromInt(scalar, 1), statement.Span);
        var op = statement.Increment ? IrOperator.Add : IrOperator.Subtract;
        var sum = new IrBinary(op, Load(target!), one) { Type = scalar, Span = statement.Span };
        return new IrAssign(target!, sum) { Span = statement.Span };
    }

    private IrStatement? CheckCallStatement(CallStmt statement, Scope scope)
    {
        var expression = CheckRaw(statement.Call, scope);
        if (expression is null)
        {
            return null;
        }

        var unused = expression switch
        {
            IrCall call => call.Function.Declaration!.Attributes.Any(a => a.Name == "must_use"),
            IrBuiltinCall builtin => builtin.Type is not VoidType && Builtins.IsMustUse(builtin.Name),
            _ => true,
        };
        if (unused)
        {
            Err(Diagnostics.UnusedResult, statement.Span, "The result of this call must be used; assign it, or discard it with '_ = ...;'.");
            return null;
        }

        return new IrEvaluate(expression) { Span = statement.Span };
    }

    private IrExpr? CheckCondition(Expr condition, Scope scope)
    {
        var value = CheckValue(condition, scope);
        if (value is null)
        {
            return null;
        }

        if (value.Type is not ScalarType { Kind: ScalarKind.Bool })
        {
            Err(Diagnostics.TypeMismatch, condition.Span, $"A condition must be bool, not '{value.Type}'.");
            return null;
        }

        return value;
    }

    // ---- control flow ------------------------------------------------------------------------------------------------------

    private IrStatement? CheckIf(IfStmt statement, Scope scope)
    {
        var condition = CheckCondition(statement.Condition, scope);
        var then = CheckNestedBlock(statement.Then, scope);
        IrStatement? otherwise = null;
        if (statement.Else is IfStmt nested)
        {
            otherwise = CheckIf(nested, scope);
        }
        else if (statement.Else is BlockStmt block)
        {
            otherwise = CheckNestedBlock(block, scope);
        }

        return condition is null ? null : new IrIf(condition, then, otherwise) { Span = statement.Span };
    }

    private IrStatement? CheckSwitch(SwitchStmt statement, Scope scope)
    {
        var selector = CheckValue(statement.Selector, scope);
        if (selector is null)
        {
            return null;
        }

        selector = Concretize(selector, statement.Selector.Span);
        if (selector is null)
        {
            return null;
        }

        if (selector.Type is not ScalarType { Kind: ScalarKind.I32 or ScalarKind.U32 } selectorType)
        {
            Err(Diagnostics.TypeMismatch, statement.Selector.Span, $"A switch selector must be i32 or u32, not '{selector.Type}'.");
            return null;
        }

        var seen = new HashSet<long>();
        var hasDefault = false;
        var cases = new List<IrCase>();
        _frames.Add(FrameKind.Switch);
        foreach (var clause in statement.Clauses)
        {
            var values = new List<ConstValue?>();
            foreach (var expression in clause.Selectors)
            {
                if (expression is null)
                {
                    if (hasDefault)
                    {
                        Err(Diagnostics.DuplicateCase, clause.Span, "A switch can have only one default.");
                    }

                    hasDefault = true;
                    values.Add(null);
                    continue;
                }

                var value = CheckValue(expression, scope);
                if (value is null)
                {
                    continue;
                }

                if (value.Constant is null)
                {
                    Err(Diagnostics.NotConstant, expression.Span, "A case selector must be a constant expression.");
                    continue;
                }

                var converted = ConvertTo(value, selectorType, expression.Span, "case selector");
                if (converted?.Constant is not { } constant)
                {
                    continue;
                }

                if (!constant.IsOpaque && !seen.Add(constant.Int))
                {
                    Err(Diagnostics.DuplicateCase, expression.Span, $"The case selector {constant.Int} appears more than once.");
                }

                values.Add(constant);
            }

            cases.Add(new IrCase(values, CheckNestedBlock(clause.Body, scope)));
        }

        _frames.RemoveAt(_frames.Count - 1);
        if (!hasDefault)
        {
            Err(Diagnostics.MissingDefault, statement.Span, "A switch needs a default clause.");
        }

        return new IrSwitch(selector, cases) { Span = statement.Span };
    }

    private IrStatement? CheckLoop(LoopStmt statement, Scope scope)
    {
        var bodyScope = new Scope(scope);
        _frames.Add(FrameKind.Loop);
        CheckDiagnosticAttributes(statement.Body.Attributes);
        var body = CheckStatements(statement.Body.Body, bodyScope, statement.Body.Span);
        _frames.RemoveAt(_frames.Count - 1);
        IrBlock? continuing = null;
        if (statement.Continuing is not null)
        {
            continuing = CheckContinuing(statement.Continuing, bodyScope);
        }

        return new IrLoop(body, continuing) { Span = statement.Span };
    }

    private IrBlock CheckContinuing(BlockStmt block, Scope bodyScope)
    {
        var scope = new Scope(bodyScope);
        var result = new IrBlock { Span = block.Span };
        _frames.Add(FrameKind.Continuing);
        for (var i = 0; i < block.Body.Count; i++)
        {
            if (block.Body[i] is BreakIfStmt breakIf)
            {
                var condition = CheckCondition(breakIf.Condition, scope);
                if (i != block.Body.Count - 1)
                {
                    Err(Diagnostics.InvalidControlFlow, breakIf.Span, "'break if' must be the last statement of the continuing block.");
                }
                else if (condition is not null)
                {
                    result.Statements.Add(new IrBreakIf(condition) { Span = breakIf.Span });
                }

                continue;
            }

            var statement = CheckStatement(block.Body[i], scope);
            if (statement is not null)
            {
                result.Statements.Add(statement);
            }
        }

        _frames.RemoveAt(_frames.Count - 1);
        return result;
    }

    private IrBlock LoopWithCondition(IrExpr? condition, BlockStmt bodyNode, Scope scope, IrBlock? continuing, SourceSpan span, out IrLoop loop)
    {
        var bodyScope = new Scope(scope);
        _frames.Add(FrameKind.Loop);
        CheckDiagnosticAttributes(bodyNode.Attributes);
        var body = CheckStatements(bodyNode.Body, bodyScope, bodyNode.Span);
        _frames.RemoveAt(_frames.Count - 1);
        if (condition is not null)
        {
            var exit = new IrBlock { Span = span };
            exit.Statements.Add(new IrBreak { Span = span });
            var negated = new IrUnary(IrOperator.Not, condition) { Type = ScalarType.Bool, Span = condition.Span };
            body.Statements.Insert(0, new IrIf(negated, exit, null) { Span = span });
        }

        loop = new IrLoop(body, continuing) { Span = span };
        var outer = new IrBlock { Span = span };
        outer.Statements.Add(loop);
        return outer;
    }

    private IrStatement? CheckWhile(WhileStmt statement, Scope scope)
    {
        var condition = CheckCondition(statement.Condition, scope);
        return LoopWithCondition(condition, statement.Body, scope, null, statement.Span, out _);
    }

    private IrStatement? CheckFor(ForStmt statement, Scope scope)
    {
        var forScope = new Scope(scope);
        var outer = new IrBlock { Span = statement.Span };
        if (statement.Init is not null)
        {
            var init = CheckStatement(statement.Init, forScope);
            if (init is not null)
            {
                outer.Statements.Add(init);
            }
        }

        var condition = statement.Condition is null ? null : CheckCondition(statement.Condition, forScope);
        IrBlock? continuing = null;
        if (statement.Update is not null)
        {
            var update = CheckStatement(statement.Update, forScope);
            continuing = new IrBlock { Span = statement.Update.Span };
            if (update is not null)
            {
                continuing.Statements.Add(update);
            }
        }

        var loopBlock = LoopWithCondition(condition, statement.Body, forScope, continuing, statement.Span, out _);
        outer.Statements.AddRange(loopBlock.Statements);
        return outer;
    }

    private IrStatement? CheckReturn(ReturnStmt statement, Scope scope)
    {
        if (_frames.Contains(FrameKind.Continuing))
        {
            Err(Diagnostics.InvalidControlFlow, statement.Span, "'return' is not allowed inside a continuing block.");
            return null;
        }

        var function = _fn!;
        if (statement.Value is null)
        {
            if (function.ReturnType is not VoidType)
            {
                Err(Diagnostics.TypeMismatch, statement.Span, $"The function '{function.Name}' must return a value of type '{function.ReturnType}'.");
                return null;
            }

            return new IrReturn(null) { Span = statement.Span };
        }

        var value = CheckValue(statement.Value, scope);
        if (value is null)
        {
            return null;
        }

        if (function.ReturnType is VoidType)
        {
            Err(Diagnostics.TypeMismatch, statement.Value.Span, $"The function '{function.Name}' returns no value.");
            return null;
        }

        var converted = ConvertTo(value, function.ReturnType, statement.Value.Span, "returned value");
        return converted is null ? null : new IrReturn(converted) { Span = statement.Span };
    }

    // ---- behaviour analysis (WGSL 7.5) -------------------------------------------------------------------------------------

    private static Behavior BehaviorOf(IrStatement statement)
    {
        switch (statement)
        {
            case IrBlock block:
                {
                    var result = Behavior.None;
                    foreach (var inner in block.Statements)
                    {
                        var b = BehaviorOf(inner);
                        result |= b & ~Behavior.Next;
                        if ((b & Behavior.Next) == 0)
                        {
                            return result;
                        }
                    }

                    return result | Behavior.Next;
                }

            case IrIf ifStatement:
                return BehaviorOf(ifStatement.Then) | (ifStatement.Else is null ? Behavior.Next : BehaviorOf(ifStatement.Else));
            case IrSwitch switchStatement:
                {
                    var result = Behavior.None;
                    foreach (var clause in switchStatement.Cases)
                    {
                        result |= BehaviorOf(clause.Body);
                    }

                    if ((result & Behavior.Break) != 0)
                    {
                        result = (result & ~Behavior.Break) | Behavior.Next;
                    }

                    return result;
                }

            case IrLoop loop:
                {
                    var b = BehaviorOf(loop.Body) | (loop.Continuing is null ? Behavior.None : BehaviorOf(loop.Continuing));
                    var result = b & Behavior.Return;
                    if ((b & Behavior.Break) != 0)
                    {
                        result |= Behavior.Next;
                    }

                    return result;
                }

            case IrBreak:
                return Behavior.Break;
            case IrContinue:
                return Behavior.Continue;
            case IrReturn:
                return Behavior.Return;
            case IrBreakIf:
                return Behavior.Next | Behavior.Break;
            default:
                return Behavior.Next;
        }
    }
}
