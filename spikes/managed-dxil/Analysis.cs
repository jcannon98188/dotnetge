using System.Numerics;

namespace Spike;

public static partial class DxilEmitter
{
    /// <summary>
    /// Derived data a DXIL backend must compute itself (dxc computes it in passes; the validator recomputes it and compares):
    ///  - per-signature-element usage masks (which components loadInput/storeOutput actually touch), and
    ///  - the ViewID state: for every input scalar, the set of output scalars it influences (dataflow through the shader).
    /// Scope of this spike: straight-line graphics shaders (no control dependence, no ViewID, no GS/HS/DS/MS, no patch constants).
    /// </summary>
    static class Analysis
    {
        public sealed class Result
        {
            public int InScalars, OutScalars;
            public Dictionary<int, int> InUsage = new(), OutUsage = new();
            public UInt128[] Table;            // per input scalar: bit i set = output scalar i is influenced
            public List<long> State()          // the serialized dx.viewIdState array: [#inputScalars, #outputScalars, table dwords...]
            {
                var s = new List<long> { InScalars, OutScalars };
                int md = (OutScalars + 31) / 32;
                for (int i = 0; i < InScalars; i++) for (int k = 0; k < md; k++) s.Add((uint)(Table[i] >> (32 * k)));
                return s;
            }
        }

        static int Scalars(List<SigElt> els) => els.Where(e => e.Allocated).Select(e => (e.StartRow + e.Rows - 1) * 4 + e.StartCol + e.Cols).DefaultIfEmpty(0).Max();

        public static Result Run(Fn fn, List<SigElt> ins, List<SigElt> outs)
        {
            var r = new Result { InScalars = Scalars(ins), OutScalars = Scalars(outs) };
            r.Table = new UInt128[Math.Max(r.InScalars, 1)];
            var sets = new Dictionary<V, UInt128>();
            UInt128 Get(V v) => sets.TryGetValue(v, out var s) ? s : UInt128.Zero;
            long C(V v) => ((Const)v).Int;
            foreach (var inst in fn.Blocks.SelectMany(b => b))
            {
                string cn = inst.Op == "call" ? inst.Callee.Name : "";
                if (cn.StartsWith("dx.op.loadInput"))
                {
                    int id = (int)C(inst.Ops[1]), row = (int)C(inst.Ops[2]), col = (int)C(inst.Ops[3]);
                    var el = ins.First(e => e.Id == id);
                    sets[inst] = UInt128.One << ((el.StartRow + row) * 4 + el.StartCol + col);
                    r.InUsage[id] = r.InUsage.GetValueOrDefault(id) | (1 << col);
                }
                else if (cn.StartsWith("dx.op.storeOutput"))
                {
                    int id = (int)C(inst.Ops[1]), row = (int)C(inst.Ops[2]), col = (int)C(inst.Ops[3]);
                    var el = outs.First(e => e.Id == id);
                    int o = (el.StartRow + row) * 4 + el.StartCol + col;
                    r.OutUsage[id] = r.OutUsage.GetValueOrDefault(id) | (1 << col);
                    var src = Get(inst.Ops[4]);
                    for (int i = Environment.GetEnvironmentVariable("SPIKE_MUTATE") == "1" ? 1 : 0; i < r.InScalars; i++) if (((src >> i) & UInt128.One) != UInt128.Zero) r.Table[i] |= UInt128.One << o;
                }
                else
                {
                    var u = UInt128.Zero;
                    foreach (var op in inst.Ops) u |= Get(op);     // result depends on everything its operands depend on
                    if (u != UInt128.Zero) sets[inst] = u;
                }
            }
            return r;
        }
    }
}
