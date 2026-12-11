using System.Buffers.Binary;
using System.Text;

namespace Spike;

/// <summary>Builds the signed DXIL container for a module: bitcode + the parts derived from its dx.* metadata (SFI0, ISG1, OSG1, PSV0).</summary>
public static partial class DxilEmitter
{
    // ---- metadata accessors ----
    internal static long I(MD m) => ((Const)((MVal)m).Value).Int;
    internal static string S(MD m) => ((MStr)m).S;
    internal static MNode N(MD m) => (MNode)m;
    internal static MNode Named(Module m, string name) => m.Named.FirstOrDefault(n => n.Name == name).Nodes?[0];

    public static byte[] Build(Module m, Action<string> log = null)
    {
        var sm = Named(m, "dx.shaderModel");
        string stage = S(sm.Ops[0]); int major = (int)I(sm.Ops[1]), minor = (int)I(sm.Ops[2]);
        int kind = Array.IndexOf(new[] { "ps", "vs", "gs", "hs", "ds", "cs" }, stage);

        var ep = Named(m, "dx.entryPoints");
        var sigs = ep.Ops[2] as MNode;
        var ins = Sig.Read(sigs?.Ops[0] as MNode);
        var outs = Sig.Read(sigs?.Ops[1] as MNode);

        // Derived data: compute from the IR and overwrite whatever the frontend supplied (dxc's values, in this spike).
        if (kind != 5 && Environment.GetEnvironmentVariable("SPIKE_COPY_DERIVED") != "1")
        {
            var fn = (Fn)((MVal)ep.Ops[0]).Value;
            var r = Analysis.Run(fn, ins, outs);
            foreach (var (els, usage) in new[] { (ins, r.InUsage), (outs, r.OutUsage) })
                foreach (var e in els)
                {
                    int u = usage.GetValueOrDefault(e.Id);
                    if (e.UsageIdx >= 0)
                    {
                        if (u != e.Usage) log?.Invoke($"usage differs for {e.Name}: dxc {e.Usage} computed {u}");
                        e.Extra.Ops[e.UsageIdx] = m.Val(m.MkInt(((Const)((MVal)e.Extra.Ops[e.UsageIdx]).Value).Type, u)); e.Usage = u;
                    }
                    else if (u != 0) log?.Invoke($"usage missing in metadata for {e.Name}: computed {u}");
                }
            var vs = Named(m, "dx.viewIdState");
            if (vs != null)
            {
                var old = ((Const)((MVal)N(vs).Ops[0]).Value);
                var state = r.State();
                if (!state.SequenceEqual(old.Data)) log?.Invoke($"viewIdState differs: dxc [{string.Join(",", old.Data)}] computed [{string.Join(",", state)}]");
                N(vs).Ops[0] = m.Val(m.MkData(m.Ty.Arr(state.Count, old.Type.Elem), state));
            }
        }
        var bc = BitcodeWriter.Write(m);

        var dxil = new byte[24 + bc.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(dxil.AsSpan(0), (uint)((kind << 16) | (major << 4) | minor));
        BinaryPrimitives.WriteUInt32LittleEndian(dxil.AsSpan(4), (uint)(dxil.Length / 4));
        BinaryPrimitives.WriteUInt32LittleEndian(dxil.AsSpan(8), 0x4c495844);
        BinaryPrimitives.WriteUInt32LittleEndian(dxil.AsSpan(12), 0x100);
        BinaryPrimitives.WriteUInt32LittleEndian(dxil.AsSpan(16), 16);
        BinaryPrimitives.WriteUInt32LittleEndian(dxil.AsSpan(20), (uint)bc.Length);
        bc.CopyTo(dxil, 24);

        var c = new Container();
        c.Parts.Add(("SFI0", new byte[8]));
        c.Parts.Add(("ISG1", Sig.Write(ins, true)));
        c.Parts.Add(("OSG1", Sig.Write(outs, false)));
        c.Parts.Add(("PSV0", Psv.Build(m, kind, ins, outs)));
        c.Parts.Add(("DXIL", dxil));
        return c.Build();
    }

    /// <summary>One entry of a dx.entryPoints signature list (input/output), decoded from metadata.</summary>
    sealed class SigElt
    {
        public string Name; public int Id, Comp, Kind, Interp, Rows, Cols, StartRow, StartCol, Usage, DynIdx, Stream;
        public MNode Extra; public int UsageIdx = -1;
        public List<uint> Idx = new();
        public bool Allocated => StartRow >= 0;
    }

    static class Sig
    {
        public static List<SigElt> Read(MNode list)
        {
            var r = new List<SigElt>();
            if (list == null) return r;
            foreach (var n in list.Ops.Select(N))
            {
                var e = new SigElt
                {
                    Id = (int)I(n.Ops[0]), Name = S(n.Ops[1]), Comp = (int)I(n.Ops[2]), Kind = (int)I(n.Ops[3]), Interp = (int)I(n.Ops[5]),
                    Rows = (int)I(n.Ops[6]), Cols = (int)I(n.Ops[7]), StartRow = (int)I(n.Ops[8]), StartCol = (int)I(n.Ops[9]),
                };
                foreach (var ix in N(n.Ops[4]).Ops) e.Idx.Add((uint)I(ix));
                if (n.Ops.Count > 10 && n.Ops[10] is MNode extra)
                    for (int i = 0; i + 1 < extra.Ops.Count; i += 2)
                    {
                        long tag = I(extra.Ops[i]), v = I(extra.Ops[i + 1]);
                        if (tag == 0) e.Stream = (int)v; else if (tag == 2) e.DynIdx = (int)v; else if (tag == 3) { e.Usage = (int)v; e.Extra = extra; e.UsageIdx = i + 1; }
                    }
                r.Add(e);
            }
            return r;
        }

        // DXIL::ComponentType -> DxilProgramSigCompType
        public static uint SigComp(int c) => c switch { 5 => 1u, 4 => 2u, 9 => 3u, 8 => 3u, 10 => 3u, _ => 0u };
        // DXIL::SemanticKind -> D3D_NAME
        public static uint SysVal(int k) => k switch
        {
            0 => 0, 1 => 6, 2 => 8, 3 => 1, 4 => 4, 5 => 5, 6 => 2, 7 => 3, 10 => 7, 12 => 10, 13 => 9,
            16 => 64, 17 => 65, 18 => 67, 19 => 68, 14 => 66, _ => 0
        };

        /// <summary>ISG1/OSG1 program signature part (the "SG1" layout with a stream field).</summary>
        public static byte[] Write(List<SigElt> els, bool isInput)
        {
            var strings = new List<byte>(); var offs = new Dictionary<string, uint>();
            int count = els.Sum(e => Math.Max(e.Idx.Count, 1));
            uint fixedSize = 8u + (uint)count * 32;
            uint NameOff(string n)
            {
                if (offs.TryGetValue(n, out var o)) return o;
                o = fixedSize + (uint)strings.Count; offs[n] = o; strings.AddRange(Encoding.ASCII.GetBytes(n)); strings.Add(0); return o;
            }
            foreach (var e in els) NameOff(e.Name);
            var rows = new List<uint[]>();
            foreach (var e in els)
            {
                uint reg = e.Allocated ? (uint)e.StartRow : 0xFFFFFFFFu;
                int colMask = ((1 << e.Cols) - 1) << (e.Allocated ? e.StartCol : 0);
                int usage = e.Usage; if (e.Allocated) usage <<= e.StartCol;
                int second = isInput ? usage & 0xF : (~usage) & 0xF;      // AlwaysReads for input, NeverWrites for output
                int n = Math.Max(e.Idx.Count, 1);
                for (int i = 0; i < n; i++)
                {
                    rows.Add(new[] { (uint)e.Stream, NameOff(e.Name), e.Idx.Count > 0 ? e.Idx[i] : 0u, SysVal(e.Kind), SigComp(e.Comp), reg,
                        (uint)(colMask | (second << 8)), 0u });
                    if (e.Allocated) reg++;
                }
            }
            // sorted by (stream, register); stable
            var ordered = rows.Select((r, i) => (r, i)).OrderBy(t => t.r[0]).ThenBy(t => t.r[5]).ThenBy(t => t.i).Select(t => t.r).ToList();
            var o2 = new MemoryStream(); var bw = new BinaryWriter(o2);
            bw.Write((uint)count); bw.Write(8u);
            foreach (var r in ordered) foreach (var w in r) bw.Write(w);
            bw.Write(strings.ToArray());
            while (o2.Length % 4 != 0) bw.Write((byte)0);
            return o2.ToArray();
        }
    }

    /// <summary>PSV0: pipeline state validation info the runtime uses to check root signatures and stage linking.</summary>
    static class Psv
    {
        static int Vectors(List<SigElt> els) => els.Where(e => e.Allocated).Select(e => e.StartRow + e.Rows).DefaultIfEmpty(0).Max();

        public static byte[] Build(Module m, int kind, List<SigElt> ins, List<SigElt> outs)
        {
            var ep = Named(m, "dx.entryPoints");
            string entryName = S(ep.Ops[1]);
            var res = ep.Ops[3] as MNode;
            var o = new MemoryStream(); var bw = new BinaryWriter(o);
            void U32(uint v) => bw.Write(v);

            // string table: leading NUL (semantic-less/system-value elements point here), then arbitrary semantic names (no dedupe), then entry name
            var strings = new List<byte> { 0 };
            uint Str(string s) { uint off = (uint)strings.Count; strings.AddRange(Encoding.ASCII.GetBytes(s)); strings.Add(0); return off; }
            var semIdx = new List<uint>();
            byte[] Elt(SigElt e)
            {
                uint name = e.Kind == 0 && e.Name.Length > 0 ? Str(e.Name) : 0;
                var idx = e.Idx.Count > 0 ? e.Idx : new List<uint> { 0 };
                int at = -1;
                for (int off = 0; off + idx.Count <= semIdx.Count && at < 0; off++)
                    if (idx.Select((v, i) => semIdx[off + i] == v).All(b => b)) at = off;
                if (at < 0) { at = semIdx.Count; semIdx.AddRange(idx); }
                var b = new byte[16];
                BinaryPrimitives.WriteUInt32LittleEndian(b, name); BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4), (uint)at);
                b[8] = (byte)e.Rows; b[9] = e.Allocated ? (byte)e.StartRow : (byte)0xFF;
                b[10] = (byte)(e.Cols | (e.Allocated ? (e.StartCol << 4) | 0x40 : 0));
                b[11] = (byte)e.Kind; b[12] = (byte)Sig.SigComp(e.Comp); b[13] = (byte)e.Interp; b[14] = (byte)(e.DynIdx | (e.Stream << 4));
                return b;
            }
            var inB = ins.Select(Elt).ToList(); var outB = outs.Select(Elt).ToList();
            uint entryOff = Str(entryName);

            bool graphics = kind != 5;
            int inVec = graphics ? Vectors(ins) : 0, outVec = graphics ? Vectors(outs) : 0;

            // runtime info (52 bytes)
            U32(52);
            uint u0 = 0;
            if (kind == 1 || kind == 4 || kind == 2) u0 = outs.Any(e => e.Kind == 3) ? 1u : 0u;                 // OutputPositionPresent
            else if (kind == 0) u0 = (outs.Any(e => e.Kind is 17 or 18 or 19) ? 1u : 0u) | ((ins.Any(e => e.Interp is 6 or 7 || e.Kind == 12) ? 1u : 0u) << 8);   // DepthOutput | SampleFrequency
            U32(u0); U32(0); U32(0); U32(0);                                // stage-specific union
            U32(0); U32(0xFFFFFFFF);                                        // wave lane count min/max
            var vs = Named(m, "dx.viewIdState");
            U32((uint)kind);                                                // ShaderStage, UsesViewID=0, union16
            U32((uint)(ins.Count | (outs.Count << 8) | (0 << 16) | (inVec << 24)));
            U32((uint)outVec);                                              // SigOutputVectors[0..3]
            uint tx = 0, ty = 0, tz = 0;
            var props = ep.Ops[4] as MNode;
            if (props != null)
                for (int i = 0; i + 1 < props.Ops.Count; i += 2)
                    if (I(props.Ops[i]) == 4) { var nt = N(props.Ops[i + 1]); tx = (uint)I(nt.Ops[0]); ty = (uint)I(nt.Ops[1]); tz = (uint)I(nt.Ops[2]); }
            U32(tx); U32(ty); U32(tz);
            U32(entryOff);

            // resources, in dxc's PSV order: CBV, Sampler, SRV, UAV
            var list = new List<uint[]>();
            foreach (int ci in new[] { 2, 3, 0, 1 })                        // indices into dx.resources: 0 srv, 1 uav, 2 cbv, 3 smp
            {
                if (res == null || res.Ops[ci] == null) continue;
                foreach (var r in N(res.Ops[ci]).Ops.Select(N))
                {
                    uint space = (uint)I(r.Ops[3]), lb = (uint)I(r.Ops[4]), size = (uint)I(r.Ops[5]);
                    uint ub = size == 0xFFFFFFFF || size == 0 ? 0xFFFFFFFF : lb + size - 1;
                    uint rk, pk;
                    switch (ci)
                    {
                        case 0: rk = (uint)I(r.Ops[6]); pk = rk == 11 ? 4u : rk == 12 ? 5u : 3u; break;
                        case 1: rk = (uint)I(r.Ops[6]); pk = rk == 11 ? 7u : rk == 12 ? (I(r.Ops[8]) != 0 ? 9u : 8u) : 6u; break;
                        case 2: rk = 13; pk = 2; break;
                        default: rk = 14; pk = 1; break;
                    }
                    list.Add(new[] { pk, space, lb, ub, rk, 0u });
                }
            }
            U32((uint)list.Count);
            if (list.Count > 0) { U32(24); foreach (var r in list) foreach (var w in r) U32(w); }
            U32((uint)((strings.Count + 3) & ~3)); bw.Write(strings.ToArray()); for (int i = strings.Count; i % 4 != 0; i++) bw.Write((byte)0);
            U32((uint)semIdx.Count); foreach (var x in semIdx) U32(x);
            if (ins.Count + outs.Count > 0)
            {
                U32(16);
                foreach (var b in inB) bw.Write(b);
                foreach (var b in outB) bw.Write(b);
            }
            // ViewID / input->output dependency tables: the serialized view-id state minus its (#inputs, #outputs) header
            // The metadata form counts real scalars (e.g. [1, 6, 51]); the PSV form pads to whole vectors, so rows beyond #inputs stay zero.
            if (vs != null && graphics && inVec > 0 && outVec > 0)
            {
                var data = ((Const)((MVal)N(vs).Ops[0]).Value).Data;
                int inScalars = (int)data[0], md = (outVec + 7) >> 3;
                var table = new uint[md * inVec * 4];
                for (int i = 0; i < md * inScalars; i++) table[i] = (uint)data[2 + i];
                foreach (var w in table) U32(w);
            }
            return o.ToArray();
        }
    }
}
