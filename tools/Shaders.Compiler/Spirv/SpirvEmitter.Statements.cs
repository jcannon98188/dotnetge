using System.Collections.Generic;
using System.Linq;

namespace DotNetGE.Shaders.Compiler;

internal sealed partial class SpirvEmitter
{
    /// <summary>
    /// Emits the statements of a block. After a statement that ends the SPIR-V block (return, break, continue, discard) the rest of the WGSL block is
    /// unreachable and is not emitted: SPIR-V has no place to put an instruction after a terminator.
    /// </summary>
    private void Block(IrBlock block)
    {
        foreach (var statement in block.Statements)
        {
            if (_terminated)
            {
                return;
            }

            Statement(statement);
        }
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
                Value(evaluate.Expression);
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
                Branch(_breaks.Peek());
                break;
            case IrBreakIf breakIf:
                BranchConditional(Value(breakIf.Condition), _breaks.Peek(), _headers.Peek());
                break;
            case IrContinue:
                Branch(_continues.Peek());
                break;
            case IrReturn { Value: { } returned }:
                Emit(Spv.OpReturnValue, Value(returned));
                _terminated = true;
                break;
            case IrReturn:
                Emit(Spv.OpReturn);
                _terminated = true;
                break;
            case IrDiscard:
                Emit(Spv.OpKill);
                _terminated = true;
                break;
            default:
                Unsupported(statement.Span, "The statement has no SPIR-V lowering.");
                break;
        }
    }

    private void Declare(IrDeclare declare)
    {
        var variable = declare.Variable;
        switch (variable.Kind)
        {
            case VariableKind.LocalVar:
                {
                    var id = NewLocal(variable.Type);
                    var place = new Place(id, Spv.ClassFunction, variable.Type);
                    _places[variable] = place;
                    Emit(Spv.OpStore, id, declare.Initializer is { } init ? Value(init) : NullConst(TypeId(variable.Type)));
                    break;
                }

            case VariableKind.Let or VariableKind.Const when variable.Type is PointerType:
                _places[variable] = PointerPlace(declare.Initializer!);
                break;
            case VariableKind.Let or VariableKind.Const:
                if (declare.Initializer is { } value)
                {
                    _values[variable] = Value(value);
                }

                break;
        }
    }

    private void Assign(IrAssign assign)
    {
        if (assign.Target is IrSwizzle { Components.Count: > 1 } swizzle)
        {
            // v.xz = value: shuffle the written components of the new value into the vector that is there, and store the result.
            var place = RefPlace(swizzle.Target);
            var vector = (VectorType)place.Store;
            var current = LoadPlace(place);
            var written = Value(assign.Value);
            var pattern = new List<uint> { current, written };
            for (var i = 0; i < vector.Size; i++)
            {
                var position = swizzle.Components.ToList().IndexOf(i);
                pattern.Add(position < 0 ? (uint)i : (uint)(vector.Size + position));
            }

            Emit(Spv.OpStore, Materialize(place), Op(Spv.OpVectorShuffle, TypeId(vector), pattern));
            return;
        }

        var target = RefPlace(assign.Target);
        var stored = Value(assign.Value);
        StorePlace(target, stored);
    }

    private void If(IrIf conditional)
    {
        var condition = Value(conditional.Condition);
        var then = _m.NewId();
        var merge = _m.NewId();
        var otherwise = conditional.Else is null ? merge : _m.NewId();
        Emit(Spv.OpSelectionMerge, merge, 0u);
        BranchConditional(condition, then, otherwise);

        Label(then);
        Block(conditional.Then);
        if (!_terminated)
        {
            Branch(merge);
        }

        if (conditional.Else is { } elseBranch)
        {
            Label(otherwise);
            Statement(elseBranch);
            if (!_terminated)
            {
                Branch(merge);
            }
        }

        Label(merge);
    }

    private void Switch(IrSwitch selection)
    {
        var selector = Value(selection.Selector);
        var merge = _m.NewId();
        var labels = selection.Cases.Select(_ => _m.NewId()).ToList();
        var defaultLabel = merge;
        var targets = new List<uint>();
        for (var i = 0; i < selection.Cases.Count; i++)
        {
            foreach (var value in selection.Cases[i].Selectors)
            {
                if (value is null)
                {
                    defaultLabel = labels[i];
                }
                else
                {
                    targets.Add(unchecked((uint)AsLong(value)));
                    targets.Add(labels[i]);
                }
            }
        }

        Emit(Spv.OpSelectionMerge, merge, 0u);
        var operands = new List<uint> { selector, defaultLabel };
        operands.AddRange(targets);
        Emit(Spv.OpSwitch, operands);
        _terminated = true;

        _breaks.Push(merge);
        for (var i = 0; i < selection.Cases.Count; i++)
        {
            Label(labels[i]);
            Block(selection.Cases[i].Body);
            if (!_terminated)
            {
                Branch(merge);
            }
        }

        _breaks.Pop();
        Label(merge);
    }

    private void Loop(IrLoop loop)
    {
        var header = _m.NewId();
        var body = _m.NewId();
        var continueTarget = _m.NewId();
        var merge = _m.NewId();
        Branch(header);

        Label(header);
        Emit(Spv.OpLoopMerge, merge, continueTarget, 0u);
        Branch(body);

        _breaks.Push(merge);
        _continues.Push(continueTarget);
        _headers.Push(header);

        Label(body);
        Block(loop.Body);
        if (!_terminated)
        {
            Branch(continueTarget);
        }

        Label(continueTarget);
        if (loop.Continuing is { } continuing)
        {
            Block(continuing);
        }

        if (!_terminated)
        {
            Branch(header);
        }

        _headers.Pop();
        _continues.Pop();
        _breaks.Pop();
        Label(merge);
    }
}
