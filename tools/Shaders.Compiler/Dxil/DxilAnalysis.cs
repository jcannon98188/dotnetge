using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace DotNetGE.Shaders.Compiler.Dxil;

/// <summary>
/// Derives what the signatures and the pipeline state validation part record about the code that remains: which components of each signature element are
/// read or written, and, for graphics stages, which input scalars each output scalar depends on (the ViewID table). A value depends on the inputs its
/// operands do; a stored value also carries the dependence of the conditions it is stored under.
/// </summary>
internal static class DxilAnalysis
{
    private static bool IsOperation(LlvmInst instruction, string name) =>
        instruction.Op == "call" && instruction.Callee!.Name.StartsWith(name, StringComparison.Ordinal);

    private static int Constant(LlvmValue value) => value is LlvmConst constant ? (int)constant.Int : 0;

    private static int Scalars(List<SigElement> elements) =>
        elements.Where(e => e.Allocated).Select(e => ((e.StartRow + e.Rows - 1) * 4) + e.StartCol + e.Cols).DefaultIfEmpty(0).Max();

    public static void Run(LlvmFunction function, ShaderInfo info)
    {
        var instructions = function.Blocks.SelectMany(b => b).ToList();
        foreach (var instruction in instructions)
        {
            if (IsOperation(instruction, "dx.op.loadInput"))
            {
                info.Inputs[Constant(instruction.Ops[1])].Usage |= 1 << Constant(instruction.Ops[3]);
            }
            else if (IsOperation(instruction, "dx.op.storeOutput"))
            {
                info.Outputs[Constant(instruction.Ops[1])].Usage |= 1 << Constant(instruction.Ops[3]);
            }
        }

        if (info.Kind == 5)
        {
            return;
        }

        info.InputScalars = Scalars(info.Inputs);
        info.OutputScalars = Scalars(info.Outputs);
        var table = new UInt128[info.InputScalars];

        var deps = new Dictionary<LlvmInst, BigInteger>();
        var slots = new Dictionary<LlvmInst, BigInteger>();
        var controls = new Dictionary<ControlNode, BigInteger>();

        BigInteger Of(LlvmValue value) => value is LlvmInst instruction && deps.TryGetValue(instruction, out var known) ? known : BigInteger.Zero;

        BigInteger ControlOf(ControlNode? node)
        {
            if (node is null)
            {
                return BigInteger.Zero;
            }

            if (!controls.TryGetValue(node, out var known))
            {
                known = Of(node.Cond) | ControlOf(node.Parent);
                controls[node] = known;
            }

            return known;
        }

        for (var changed = true; changed;)
        {
            changed = false;
            controls.Clear();
            foreach (var instruction in instructions)
            {
                BigInteger value;
                if (IsOperation(instruction, "dx.op.loadInput"))
                {
                    var element = info.Inputs[Constant(instruction.Ops[1])];
                    value = element.Allocated
                        ? BigInteger.One << (((element.StartRow + Constant(instruction.Ops[2])) * 4) + element.StartCol + Constant(instruction.Ops[3]))
                        : BigInteger.Zero;
                }
                else if (instruction.Op == "load")
                {
                    value = instruction.Ops[0] is LlvmInst slot && slots.TryGetValue(slot, out var stored) ? stored : BigInteger.Zero;
                }
                else if (instruction.Op == "store")
                {
                    if (instruction.Ops[0] is LlvmInst slot)
                    {
                        var combined = Of(instruction.Ops[1]) | ControlOf(instruction.Control);
                        var before = slots.GetValueOrDefault(slot);
                        if ((before | combined) != before)
                        {
                            slots[slot] = before | combined;
                            changed = true;
                        }
                    }

                    continue;
                }
                else
                {
                    value = BigInteger.Zero;
                    foreach (var operand in instruction.Ops)
                    {
                        value |= Of(operand);
                    }
                }

                if (!deps.TryGetValue(instruction, out var current) || current != value)
                {
                    deps[instruction] = value;
                    changed = true;
                }
            }
        }

        controls.Clear();
        foreach (var instruction in instructions.Where(i => IsOperation(i, "dx.op.storeOutput")))
        {
            var element = info.Outputs[Constant(instruction.Ops[1])];
            if (!element.Allocated)
            {
                continue;
            }

            var output = ((element.StartRow + Constant(instruction.Ops[2])) * 4) + element.StartCol + Constant(instruction.Ops[3]);
            var sources = Of(instruction.Ops[4]) | ControlOf(instruction.Control);
            for (var input = 0; input < table.Length; input++)
            {
                if (!(sources >> input).IsEven)
                {
                    table[input] |= UInt128.One << output;
                }
            }
        }

        info.Table = table;
    }
}
