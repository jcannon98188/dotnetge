using System.Collections.Generic;
using System.Linq;

namespace DotNetGE.Shaders.Compiler.Dxil;

/// <summary>
/// The only clean-up the emitter needs: dead code elimination (so a signature element no instruction reads or writes is reported as unused, and the
/// derived parts describe what the code does) and the removal of blocks nothing branches to.
/// </summary>
internal static class DxilOptimizer
{
    public static void RemoveDead(LlvmFunction function)
    {
        RemoveUnreachableBlocks(function);
        RemoveDeadInstructions(function);
    }

    private static void RemoveUnreachableBlocks(LlvmFunction function)
    {
        var reachable = new bool[function.Blocks.Count];
        var work = new Stack<int>();
        work.Push(0);
        reachable[0] = true;
        while (work.Count > 0)
        {
            var block = work.Pop();
            foreach (var instruction in function.Blocks[block])
            {
                foreach (var target in instruction.Blocks)
                {
                    if (!reachable[target])
                    {
                        reachable[target] = true;
                        work.Push(target);
                    }
                }
            }
        }

        if (reachable.All(r => r))
        {
            return;
        }

        var map = new int[reachable.Length];
        var kept = new List<List<LlvmInst>>();
        for (var i = 0; i < reachable.Length; i++)
        {
            map[i] = reachable[i] ? kept.Count : -1;
            if (reachable[i])
            {
                kept.Add(function.Blocks[i]);
            }
        }

        foreach (var instruction in kept.SelectMany(b => b))
        {
            for (var i = 0; i < instruction.Blocks.Length; i++)
            {
                instruction.Blocks[i] = map[instruction.Blocks[i]];
            }
        }

        function.Blocks.Clear();
        function.Blocks.AddRange(kept);
    }

    private static bool HasEffect(LlvmInst instruction) =>
        instruction.Op is "br" or "ret"
        || (instruction.Op == "call" && !instruction.Callee!.Attrs.Contains("readnone") && !instruction.Callee.Attrs.Contains("readonly"));

    private static void RemoveDeadInstructions(LlvmFunction function)
    {
        var storesOf = new Dictionary<LlvmInst, List<LlvmInst>>();
        foreach (var instruction in function.Blocks.SelectMany(b => b))
        {
            if (instruction.Op == "store" && instruction.Ops[0] is LlvmInst slot)
            {
                if (!storesOf.TryGetValue(slot, out var stores))
                {
                    storesOf[slot] = stores = [];
                }

                stores.Add(instruction);
            }
        }

        var live = new HashSet<LlvmInst>();
        var work = new Stack<LlvmInst>();

        void Mark(LlvmInst instruction)
        {
            if (live.Add(instruction))
            {
                work.Push(instruction);
            }
        }

        foreach (var instruction in function.Blocks.SelectMany(b => b))
        {
            if (HasEffect(instruction))
            {
                Mark(instruction);
            }
        }

        while (work.Count > 0)
        {
            var instruction = work.Pop();
            foreach (var operand in instruction.Ops)
            {
                if (operand is LlvmInst source)
                {
                    // A store is not an operand of anything; it lives because a live load reads its slot.
                    if (instruction.Op == "store" && ReferenceEquals(operand, instruction.Ops[0]))
                    {
                        continue;
                    }

                    Mark(source);
                }
            }

            if (instruction.Op == "load" && instruction.Ops[0] is LlvmInst slot)
            {
                Mark(slot);
                if (storesOf.TryGetValue(slot, out var stores))
                {
                    foreach (var store in stores)
                    {
                        Mark(store);
                    }
                }
            }

            if (instruction.Op == "store" && instruction.Ops[0] is LlvmInst target)
            {
                Mark(target);
            }
        }

        foreach (var block in function.Blocks)
        {
            block.RemoveAll(i => !live.Contains(i));
        }
    }
}
