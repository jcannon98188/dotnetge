using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Shaders.Compiler.Dxil;

namespace DotNetGE.Shaders.Compiler;

internal sealed partial class DxilEmitter
{
    /// <summary>The conditions under which control left a construct early (break, continue, return); what follows the construct depends on them.</summary>
    private sealed class Escape
    {
        public readonly List<LlvmValue> Conditions = [];
    }

    private sealed class ReturnContext
    {
        public int Exit;
        public Place? Result;
        public Escape Escape = new();
    }

    private readonly Stack<ReturnContext> _returns = new();
    private readonly Stack<(int Target, Escape Escape)> _breaks = new();
    private readonly Stack<(int Target, int Header, Escape Escape)> _loops = new();

    // ---- control dependence ------------------------------------------------------------------------------------------------------

    private IEnumerable<LlvmValue> ControlConditions(ControlNode? node)
    {
        for (var n = node; n is not null; n = n.Parent)
        {
            yield return n.Cond;
        }
    }

    private void Record(Escape escape)
    {
        foreach (var condition in ControlConditions(_control))
        {
            if (!escape.Conditions.Contains(condition))
            {
                escape.Conditions.Add(condition);
            }
        }
    }

    private void PushConditions(IEnumerable<LlvmValue> conditions)
    {
        foreach (var condition in conditions)
        {
            if (!ControlConditions(_control).Contains(condition))
            {
                _control = new ControlNode { Cond = condition, Parent = _control };
            }
        }
    }

    /// <summary>True when the statement can leave the construct around it early; a break only counts when it targets that construct.</summary>
    private static bool Escapes(IrStatement statement, bool countBreaks) => statement switch
    {
        IrBreak => countBreaks,
        IrContinue or IrReturn or IrBreakIf => true,
        IrBlock block => block.Statements.Any(s => Escapes(s, countBreaks)),
        IrIf conditional => Escapes(conditional.Then, countBreaks) || (conditional.Else is not null && Escapes(conditional.Else, countBreaks)),
        IrSwitch selection => selection.Cases.Any(c => Escapes(c.Body, false)),
        IrLoop loop => Escapes(loop.Body, false) || (loop.Continuing is not null && Escapes(loop.Continuing, false)),
        _ => false,
    };

    private void PushReturnConditions(IrStatement statement)
    {
        if (_returns.Count > 0 && ContainsReturn(statement))
        {
            PushConditions(_returns.Peek().Escape.Conditions);
        }
    }

    private static bool ContainsReturn(IrStatement statement) => statement switch
    {
        IrReturn => true,
        IrBlock block => block.Statements.Any(ContainsReturn),
        IrIf conditional => ContainsReturn(conditional.Then) || (conditional.Else is not null && ContainsReturn(conditional.Else)),
        IrSwitch selection => selection.Cases.Any(c => ContainsReturn(c.Body)),
        IrLoop loop => ContainsReturn(loop.Body) || (loop.Continuing is not null && ContainsReturn(loop.Continuing)),
        _ => false,
    };

    // ---- functions ---------------------------------------------------------------------------------------------------------------

    private LlvmValue[] InlineFunction(IrFunction function, LlvmValue[][] arguments)
    {
        for (var i = 0; i < function.Parameters.Count; i++)
        {
            _values[function.Parameters[i]] = arguments[i];
        }

        return InlineBody(function);
    }

    private LlvmValue[] CallFunction(IrCall call)
    {
        var function = call.Function;
        var values = new LlvmValue[call.Arguments.Count][];
        var places = new Place?[call.Arguments.Count];
        var handles = new (ResourceInfo Info, LlvmValue Handle)[call.Arguments.Count];
        for (var i = 0; i < call.Arguments.Count; i++)
        {
            var parameter = function.Parameters[i];
            var argument = call.Arguments[i];
            if (parameter.Type is PointerType)
            {
                places[i] = PointerPlace(argument);
            }
            else if (Types.IsHandle(parameter.Type))
            {
                handles[i] = HandleOf(argument);
            }
            else
            {
                values[i] = Eval(argument);
            }
        }

        for (var i = 0; i < call.Arguments.Count; i++)
        {
            var parameter = function.Parameters[i];
            if (places[i] is { } place)
            {
                _places[parameter] = place;
            }
            else if (Types.IsHandle(parameter.Type))
            {
                _handles[parameter] = handles[i];
            }
            else
            {
                _values[parameter] = values[i];
            }
        }

        return InlineBody(function);
    }

    /// <summary>
    /// Emits the body of a function in place. A body whose only return is its last statement yields the returned value directly; otherwise the
    /// returns store their value and branch to an exit block (there are no phis, so the value travels through memory).
    /// </summary>
    private LlvmValue[] InlineBody(IrFunction function)
    {
        var statements = function.Body.Statements;
        var hasValue = function.ReturnType is not VoidType;
        if (statements.Count > 0 && statements[^1] is IrReturn last && !statements.Take(statements.Count - 1).Any(ContainsReturn))
        {
            foreach (var statement in statements.Take(statements.Count - 1))
            {
                if (Terminated)
                {
                    break;
                }

                Statement(statement);
            }

            return last.Value is { } value && hasValue ? Eval(value) : [];
        }

        var context = new ReturnContext { Exit = NewBlock(), Result = hasValue ? NewLocal(function.ReturnType) : null };
        var saved = _control;
        _returns.Push(context);
        Block(function.Body);
        if (!Terminated)
        {
            Br(context.Exit);
        }

        _returns.Pop();
        SetBlock(context.Exit);
        _control = saved;
        PushConditions(context.Escape.Conditions);
        return context.Result is { } result ? LoadPlace(result) : [];
    }

    // ---- statements --------------------------------------------------------------------------------------------------------------

    private void Block(IrBlock block)
    {
        var saved = _control;
        foreach (var statement in block.Statements)
        {
            if (Terminated)
            {
                break;
            }

            Statement(statement);
        }

        _control = saved;
    }

    private void Statement(IrStatement statement)
    {
        switch (statement)
        {
            case IrBlock block:
                Block(block);
                break;
            case IrDeclare declare:
                Declare(declare);
                break;
            case IrAssign assign:
                Assign(assign);
                break;
            case IrEvaluate evaluate:
                Eval(evaluate.Expression);
                break;
            case IrIf conditional:
                If(conditional);
                break;
            case IrSwitch selection:
                Switch(selection);
                break;
            case IrLoop loop:
                Loop(loop);
                break;
            case IrBreak:
                Record(_breaks.Peek().Escape);
                Br(_breaks.Peek().Target);
                break;
            case IrBreakIf breakIf:
                {
                    var condition = Eval(breakIf.Condition)[0];
                    var loop = _loops.Peek();
                    Record(loop.Escape);
                    escapeRecorded(loop.Escape, condition);
                    CondBr(condition, loop.Target, loop.Header);
                    break;
                }

            case IrContinue:
                Record(_loops.Peek().Escape);
                Br(ContinueTarget());
                break;
            case IrReturn returned:
                {
                    var context = _returns.Peek();
                    if (returned.Value is { } value && context.Result is { } result)
                    {
                        StorePlace(result, Eval(value));
                    }

                    Record(context.Escape);
                    Br(context.Exit);
                    break;
                }

            case IrDiscard:
                DxOp("discard", string.Empty, _void, Effect, 82, CB(true));
                break;
            default:
                throw Unsupported(statement.Span, "The statement has no DXIL lowering.");
        }

        static void escapeRecorded(Escape escape, LlvmValue condition)
        {
            if (!escape.Conditions.Contains(condition))
            {
                escape.Conditions.Add(condition);
            }
        }
    }

    private readonly Stack<int> _continueTargets = new();

    private int ContinueTarget() => _continueTargets.Peek();

    private void Declare(IrDeclare declare)
    {
        var variable = declare.Variable;
        switch (variable.Kind)
        {
            case VariableKind.LocalVar:
                {
                    var place = NewLocal(variable.Type);
                    _places[variable] = place;
                    StorePlace(place, declare.Initializer is { } init ? Eval(init) : Zero(variable.Type));
                    break;
                }

            case VariableKind.Let or VariableKind.Const when variable.Type is PointerType:
                _places[variable] = PointerPlace(declare.Initializer!);
                break;
            case VariableKind.Let or VariableKind.Const when Types.IsHandle(variable.Type):
                _handles[variable] = HandleOf(declare.Initializer!);
                break;
            case VariableKind.Let or VariableKind.Const:
                if (declare.Initializer is { } value)
                {
                    _values[variable] = Eval(value);
                }

                break;
        }
    }

    private void Assign(IrAssign assign)
    {
        if (assign.Target is IrSwizzle { Components.Count: > 1 } swizzle)
        {
            // v.xz = value: the new components go to their slots of the vector that is there.
            var place = RefPlace(swizzle.Target);
            var vector = (VectorType)Types.Concretize(place.Store);
            var written = Eval(assign.Value);
            var scalarOffset = place.Resource is null ? 1 : 4;
            for (var i = 0; i < swizzle.Components.Count; i++)
            {
                StorePlace(place.At(vector.Element, swizzle.Components[i] * scalarOffset), [written[i]]);
            }

            return;
        }

        var target = RefPlace(assign.Target);
        StorePlace(target, Eval(assign.Value));
    }

    private void If(IrIf conditional)
    {
        var condition = Eval(conditional.Condition)[0];
        var then = NewBlock();
        var merge = NewBlock();
        var otherwise = conditional.Else is null ? merge : NewBlock();
        CondBr(condition, then, otherwise);

        var saved = _control;
        _control = new ControlNode { Cond = condition, Parent = saved };
        SetBlock(then);
        Block(conditional.Then);
        if (!Terminated)
        {
            Br(merge);
        }

        if (conditional.Else is { } elseBranch)
        {
            SetBlock(otherwise);
            Statement(elseBranch);
            if (!Terminated)
            {
                Br(merge);
            }
        }

        _control = saved;
        SetBlock(merge);
        if (Escapes(conditional, countBreaks: true))
        {
            // What follows only runs when the branch that left early was not taken.
            PushConditions([condition]);
        }
    }

    private void Switch(IrSwitch selection)
    {
        var selector = Eval(selection.Selector)[0];
        var merge = NewBlock();
        var labels = selection.Cases.Select(_ => NewBlock()).ToList();
        var defaultLabel = merge;
        for (var i = 0; i < selection.Cases.Count; i++)
        {
            if (selection.Cases[i].Selectors.Any(s => s is null))
            {
                defaultLabel = labels[i];
            }
        }

        for (var i = 0; i < selection.Cases.Count; i++)
        {
            foreach (var value in selection.Cases[i].Selectors.Where(s => s is not null))
            {
                var next = NewBlock();
                CondBr(ICmp("eq", selector, CI(unchecked((int)AsLong(value!)))), labels[i], next);
                SetBlock(next);
            }
        }

        Br(defaultLabel);

        var saved = _control;
        var escape = new Escape();
        _breaks.Push((merge, escape));
        for (var i = 0; i < selection.Cases.Count; i++)
        {
            _control = new ControlNode { Cond = selector, Parent = saved };
            SetBlock(labels[i]);
            Block(selection.Cases[i].Body);
            if (!Terminated)
            {
                Br(merge);
            }
        }

        _breaks.Pop();
        _control = saved;
        SetBlock(merge);
        if (selection.Cases.Any(c => Escapes(c.Body, countBreaks: false)))
        {
            PushConditions([selector]);
        }

        PushReturnConditions(selection);
    }

    private void Loop(IrLoop loop)
    {
        var body = NewBlock();
        var continuing = NewBlock();
        var exit = NewBlock();
        Br(body);

        var saved = _control;
        var escape = new Escape();
        _breaks.Push((exit, escape));
        _loops.Push((exit, body, escape));
        _continueTargets.Push(continuing);

        SetBlock(body);
        Block(loop.Body);
        if (!Terminated)
        {
            Br(continuing);
        }

        SetBlock(continuing);
        _control = saved;
        PushConditions(escape.Conditions);
        if (loop.Continuing is { } tail)
        {
            Block(tail);
        }

        if (!Terminated)
        {
            Br(body);
        }

        _continueTargets.Pop();
        _loops.Pop();
        _breaks.Pop();
        _control = saved;
        SetBlock(exit);
        PushConditions(escape.Conditions);
        PushReturnConditions(loop);
    }
}
