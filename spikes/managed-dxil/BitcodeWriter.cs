using System.Text;

namespace Spike;

/// <summary>LLVM bitstream encoder. Uses unabbreviated records throughout (valid LLVM; only larger than dxc's output).</summary>
public sealed class BitW
{
    readonly List<byte> _o = new(); uint _cur; int _n; int _w = 2; readonly Stack<(int lenPos, int w)> _st = new();

    public void Emit(ulong v, int n)
    {
        while (n > 0)
        {
            int take = Math.Min(n, 32 - _n);
            _cur |= (uint)((v & ((1UL << take) - 1)) << _n); _n += take; v >>= take; n -= take;
            if (_n == 32) { _o.AddRange(BitConverter.GetBytes(_cur)); _cur = 0; _n = 0; }
        }
    }
    public void Vbr(ulong v, int n)
    {
        ulong th = 1UL << (n - 1);
        while (v >= th) { Emit((v & (th - 1)) | th, n); v >>= n - 1; }
        Emit(v, n);
    }
    public void Align() { if (_n > 0) { _o.AddRange(BitConverter.GetBytes(_cur)); _cur = 0; _n = 0; } }
    public void Enter(int id, int newW)
    {
        Emit(1, _w); Vbr((ulong)id, 8); Vbr((ulong)newW, 4); Align();
        _st.Push((_o.Count, _w)); Emit(0, 32); _w = newW;
    }
    public void Exit()
    {
        Emit(0, _w); Align(); var (pos, w) = _st.Pop();
        var len = BitConverter.GetBytes((uint)((_o.Count - pos - 4) / 4));
        for (int i = 0; i < 4; i++) _o[pos + i] = len[i];
        _w = w;
    }
    public void Rec(int code, params ulong[] ops) => Rec(code, (IList<ulong>)ops);
    public void Rec(int code, IList<ulong> ops)
    {
        Emit(3, _w); Vbr((ulong)code, 6); Vbr((ulong)ops.Count, 6);
        foreach (var o in ops) Vbr(o, 6);
    }
    public byte[] ToArray() { Align(); return _o.ToArray(); }
}

public static class BitcodeWriter
{
    static readonly Dictionary<string, int> AttrIds = new() { ["alwaysinline"] = 2, ["noduplicate"] = 12, ["noinline"] = 14, ["nounwind"] = 18, ["readnone"] = 20, ["readonly"] = 21 };
    static readonly string[] MdKinds = { "dbg", "tbaa", "prof", "fpmath", "range", "tbaa.struct", "invariant.load", "alias.scope", "noalias", "nontemporal", "llvm.mem.parallel_loop_access", "nonnull", "dereferenceable", "dereferenceable_or_null", "dx.temp", "dx.dbg.varlayout" };

    static ulong[] Chars(string s) => s.Select(c => (ulong)c).ToArray();
    static ulong Zig(long v) => v >= 0 ? (ulong)v << 1 : ((ulong)(-v) << 1) | 1;

    public static byte[] Write(Module m)
    {
        // ---- type table (dependency order) ----
        var types = new List<T>();
        void AddType(T t)
        {
            if (t == null || t.Id >= 0) return;
            switch (t.Kind)
            {
                case K.Ptr: case K.Vector: case K.Array: AddType(t.Elem); break;
                case K.Func: AddType(t.Ret); foreach (var p in t.Params) AddType(p); break;
                case K.Struct: foreach (var e in t.Elems) AddType(e); break;
            }
            if (t.Id >= 0) return;
            t.Id = types.Count; types.Add(t);
        }
        foreach (var t in m.Ty.All) t.Id = -1;

        // ---- module-level values ----
        int id = 0;
        foreach (var f in m.Fns) { f.Id = id++; AddType(f.FnType); AddType(f.Type); }
        var modConsts = new List<Const>();
        void AddConst(List<Const> list, Const c) { if (c.Id != -1) return; AddType(c.Type); c.Id = -2; list.Add(c); }
        // metadata walk (assigns metadata ids in post-order)
        var mdList = new List<MD>(); int mdId = 0;
        void WalkMd(MD md)
        {
            if (md == null || md.Id >= 0) return;
            if (md is MNode n) { md.Id = -2; foreach (var o in n.Ops) WalkMd(o); }
            if (md is MVal v && v.Value is Const c) { AddConst(modConsts, c); AddType(c.Type); }
            if (md is MVal v2) AddType(v2.Value.Type);
            md.Id = mdId++; mdList.Add(md);
        }
        foreach (var (_, nodes) in m.Named) foreach (var n in nodes) WalkMd(n);
        foreach (var c in modConsts) c.Id = -1; // renumber below
        foreach (var c in modConsts) c.Id = id++;
        int moduleValues = id;

        // function-local constants + types
        var localConsts = new Dictionary<Fn, List<Const>>();
        foreach (var f in m.Fns.Where(f => !f.IsDecl))
        {
            var lc = new List<Const>(); localConsts[f] = lc;
            foreach (var blk in f.Blocks) foreach (var inst in blk)
                {
                    AddType(inst.Type); AddType(inst.Ty2);
                    if (inst.Callee != null) { AddType(inst.Callee.FnType); }
                    foreach (var o in inst.Ops) { AddType(o.Type); if (o is Const c && !modConsts.Contains(c) && !lc.Contains(c)) lc.Add(c); }
                }
        }

        // ---- attribute groups ----
        var attrSets = m.Fns.Where(f => f.Attrs.Length > 0).Select(f => f.Attrs).Distinct().ToList();

        var w = new BitW();
        w.Emit('B', 8); w.Emit('C', 8); w.Emit(0xC0, 8); w.Emit(0xDE, 8);
        w.Enter(8, 3);
        w.Rec(1, 1);

        if (attrSets.Count > 0)
        {
            w.Enter(10, 3);
            for (int i = 0; i < attrSets.Count; i++)
            {
                var ops = new List<ulong> { (ulong)(i + 1), 0xFFFFFFFF };
                foreach (var a in attrSets[i].Split(' ', StringSplitOptions.RemoveEmptyEntries)) { ops.Add(0); ops.Add((ulong)AttrIds[a]); }
                w.Rec(3, ops);
            }
            w.Exit();
            w.Enter(9, 3);
            for (int i = 0; i < attrSets.Count; i++) w.Rec(2, (ulong)(i + 1));
            w.Exit();
        }

        w.Enter(17, 4);
        w.Rec(1, (ulong)types.Count);
        foreach (var t in types)
        {
            switch (t.Kind)
            {
                case K.Void: w.Rec(2); break;
                case K.Float: w.Rec(3); break;
                case K.Double: w.Rec(4); break;
                case K.Half: w.Rec(10); break;
                case K.Meta: w.Rec(16); break;
                case K.I1: case K.I8: case K.I16: case K.I32: case K.I64: w.Rec(7, (ulong)t.Bits); break;
                case K.Ptr: w.Rec(8, (ulong)t.Elem.Id, 0); break;
                case K.Vector: w.Rec(12, (ulong)t.Count, (ulong)t.Elem.Id); break;
                case K.Array: w.Rec(11, (ulong)t.Count, (ulong)t.Elem.Id); break;
                case K.Func: { var o = new List<ulong> { 0, (ulong)t.Ret.Id }; o.AddRange(t.Params.Select(p => (ulong)p.Id)); w.Rec(21, o); break; }
                case K.Struct:
                    {
                        var o = new List<ulong> { 0 }; o.AddRange(t.Elems.Select(e => (ulong)e.Id));
                        if (t.Name != null) { w.Rec(19, Chars(t.Name)); w.Rec(20, o); } else w.Rec(18, o);
                        break;
                    }
            }
        }
        w.Exit();

        w.Rec(2, Chars(m.Triple));
        w.Rec(3, Chars(m.DataLayout));
        foreach (var f in m.Fns)
        {
            int pa = f.Attrs.Length > 0 ? attrSets.IndexOf(f.Attrs) + 1 : 0;
            w.Rec(8, (ulong)f.FnType.Id, 0, f.IsDecl ? 1UL : 0, 0, (ulong)pa, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        }

        void WriteConsts(List<Const> list)
        {
            w.Enter(11, 4); T cur = null;
            foreach (var c in list)
            {
                if (c.Type != cur) { cur = c.Type; w.Rec(1, (ulong)cur.Id); }
                switch (c.Kind)
                {
                    case CK.Null: w.Rec(2); break;
                    case CK.Undef: w.Rec(3); break;
                    case CK.Int: w.Rec(4, Zig(c.Int)); break;
                    case CK.Float: w.Rec(6, c.Bits); break;
                    case CK.Data: w.Rec(22, c.Data.Select(x => (ulong)x).ToArray()); break;
                }
            }
            w.Exit();
        }
        if (modConsts.Count > 0) WriteConsts(modConsts);

        // metadata
        w.Enter(15, 3);
        foreach (var md in mdList)
        {
            switch (md)
            {
                case MStr s: w.Rec(1, Chars(s.S)); break;
                case MVal v: w.Rec(2, (ulong)v.Value.Type.Id, (ulong)v.Value.Id); break;
                case MNode n: w.Rec(3, n.Ops.Select(o => o == null ? 0UL : (ulong)o.Id + 1).ToArray()); break;
            }
        }
        foreach (var (name, nodes) in m.Named) { w.Rec(4, Chars(name)); w.Rec(10, nodes.Select(n => (ulong)n.Id).ToArray()); }
        w.Exit();
        w.Enter(15, 3);
        for (int i = 0; i < MdKinds.Length; i++) { var o = new List<ulong> { (ulong)i }; o.AddRange(Chars(MdKinds[i])); w.Rec(6, o); }
        w.Exit();

        w.Enter(14, 4);
        foreach (var f in m.Fns) { var o = new List<ulong> { (ulong)f.Id }; o.AddRange(Chars(f.Name)); w.Rec(1, o); }
        w.Exit();

        // function bodies
        foreach (var f in m.Fns.Where(f => !f.IsDecl))
        {
            int next = moduleValues;
            foreach (var a in f.Args) a.Id = next++;
            var lc = localConsts[f]; foreach (var c in lc) c.Id = next++;
            w.Enter(12, 4);
            w.Rec(1, (ulong)f.Blocks.Count);
            if (lc.Count > 0) WriteConsts(lc);
            foreach (var blk in f.Blocks) foreach (var inst in blk)
                {
                    ulong Rel(V v) => (ulong)(uint)(next - v.Id);
                    var o = new List<ulong>();
                    switch (inst.Op)
                    {
                        case "call":
                            o.Add(0); o.Add(1UL << 15); o.Add((ulong)inst.Callee.FnType.Id); o.Add(Rel(inst.Callee));
                            foreach (var a in inst.Ops) o.Add(Rel(a));
                            w.Rec(34, o); break;
                        case "ret": if (inst.Ops.Length > 0) w.Rec(10, Rel(inst.Ops[0])); else w.Rec(10); break;
                        case "br":
                            if (inst.Ops.Length == 0) w.Rec(11, (ulong)inst.Bbs[0]); else w.Rec(11, (ulong)inst.Bbs[0], (ulong)inst.Bbs[1], Rel(inst.Ops[0]));
                            break;
                        case "icmp": case "fcmp":
                            o.Add(Rel(inst.Ops[0])); o.Add(Rel(inst.Ops[1])); o.Add((ulong)inst.Sub); if (inst.Flags != 0) o.Add((ulong)inst.Flags); w.Rec(28, o); break;
                        case "select": w.Rec(29, Rel(inst.Ops[0]), Rel(inst.Ops[1]), Rel(inst.Ops[2])); break;
                        case "extractvalue": w.Rec(26, Rel(inst.Ops[0]), (ulong)inst.Sub); break;
                        case "trunc": case "zext": case "sext": case "fptoui": case "fptosi": case "uitofp": case "sitofp": case "fptrunc": case "fpext": case "bitcast":
                            w.Rec(3, Rel(inst.Ops[0]), (ulong)inst.Ty2.Id, (ulong)inst.Sub); break;
                        default:
                            o.Add(Rel(inst.Ops[0])); o.Add(Rel(inst.Ops[1])); o.Add((ulong)inst.Sub); if (inst.Flags != 0) o.Add((ulong)inst.Flags); w.Rec(2, o); break;
                    }
                    if (inst.HasValue) { inst.Id = next++; }
                }
            w.Exit();
        }
        w.Exit();
        return w.ToArray();
    }
}
