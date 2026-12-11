using System.Globalization;
using System.Text;

namespace Spike;

// Minimal typed SSA IR: just enough of LLVM 3.7 IR as DXIL uses it. This is the shape a real DXIL backend would build from the
// compiler's own IR; the text frontend below is throwaway scaffolding that feeds it dxc's textual IR for the corpus.

public enum K { Void, I1, I8, I16, I32, I64, Half, Float, Double, Ptr, Func, Struct, Vector, Array, Meta }

public sealed class T
{
    public K Kind; public T Elem; public int Count; public T Ret; public List<T> Params = new(); public string Name; public List<T> Elems = new(); public int Id = -1;
    public bool IsInt => Kind is K.I1 or K.I8 or K.I16 or K.I32 or K.I64;
    public bool IsFloat => Kind is K.Half or K.Float or K.Double;
    public int Bits => Kind switch { K.I1 => 1, K.I8 => 8, K.I16 => 16, K.I32 => 32, K.I64 => 64, K.Half => 16, K.Float => 32, K.Double => 64, _ => 0 };
}

public sealed class Types
{
    readonly Dictionary<string, T> _by = new();
    public readonly List<T> All = new();
    public T Get(K k) => Intern("k" + k, () => new T { Kind = k });
    public T Ptr(T e) => Intern("p" + Key(e), () => new T { Kind = K.Ptr, Elem = e });
    public T Vec(int n, T e) => Intern($"v{n}x{Key(e)}", () => new T { Kind = K.Vector, Count = n, Elem = e });
    public T Arr(int n, T e) => Intern($"a{n}x{Key(e)}", () => new T { Kind = K.Array, Count = n, Elem = e });
    public T Func(T ret, List<T> ps) => Intern($"f{Key(ret)}({string.Join(",", ps.Select(Key))})", () => new T { Kind = K.Func, Ret = ret, Params = ps });
    public T AnonStruct(List<T> es) => Intern($"s{{{string.Join(",", es.Select(Key))}}}", () => new T { Kind = K.Struct, Elems = es });
    public T Named(string name) => Intern("n" + name, () => new T { Kind = K.Struct, Name = name });
    static string Key(T t) => t.Kind == K.Struct && t.Name != null ? "n" + t.Name : t.Kind switch
    {
        K.Ptr => "p" + Key(t.Elem), K.Vector => $"v{t.Count}x{Key(t.Elem)}", K.Array => $"a{t.Count}x{Key(t.Elem)}",
        K.Func => $"f{Key(t.Ret)}({string.Join(",", t.Params.Select(Key))})", K.Struct => $"s{{{string.Join(",", t.Elems.Select(Key))}}}", _ => "k" + t.Kind
    };
    T Intern(string key, Func<T> make) { if (!_by.TryGetValue(key, out var t)) { t = make(); _by[key] = t; All.Add(t); } return t; }
}

public abstract class V { public T Type; public int Id = -1; }
public enum CK { Int, Float, Null, Undef, Data }
public sealed class Const : V { public CK Kind; public long Int; public ulong Bits; public List<long> Data; }
public sealed class Arg : V { }
public sealed class Fn : V
{
    public string Name; public T FnType; public bool IsDecl; public string Attrs = ""; public List<Arg> Args = new(); public List<List<Inst>> Blocks = new();
}
public sealed class Inst : V
{
    public string Op; public V[] Ops = Array.Empty<V>(); public int Sub; public int Flags; public Fn Callee; public int[] Bbs; public T Ty2;
    public bool HasValue => Type != null && Type.Kind != K.Void;
}

public abstract class MD { public int Id = -1; }
public sealed class MStr : MD { public string S; }
public sealed class MVal : MD { public V Value; }
public sealed class MNode : MD { public List<MD> Ops = new(); }

public sealed class Module
{
    public Types Ty = new();
    public List<Fn> Fns = new();
    public List<(string Name, List<MNode> Nodes)> Named = new();
    public Dictionary<string, Const> ConstPool = new();
    public Dictionary<string, MStr> Strs = new();
    public Dictionary<V, MVal> Vals = new();
    public string Triple = "dxil-ms-dx", DataLayout = "e-m:e-p:32:32-i1:32-i8:32-i16:32-i32:32-i64:64-f16:32-f32:32-f64:64-n8:16:32:64";

    public Const MkInt(T t, long v) => Pool($"i{t.Kind}{v}", () => new Const { Type = t, Kind = v == 0 ? CK.Null : CK.Int, Int = v });
    public Const MkFloat(T t, ulong bits) => Pool($"f{t.Kind}{bits}", () => new Const { Type = t, Kind = bits == 0 ? CK.Null : CK.Float, Bits = bits });
    public Const MkNull(T t) => Pool($"n{TKey(t)}", () => new Const { Type = t, Kind = CK.Null });
    public Const MkUndef(T t) => Pool($"u{TKey(t)}", () => new Const { Type = t, Kind = CK.Undef });
    public Const MkData(T t, List<long> d) => Pool($"d{TKey(t)}{string.Join(",", d)}", () => new Const { Type = t, Kind = CK.Data, Data = d });
    static string TKey(T t) => t.Name ?? (t.Kind + (t.Elem != null ? TKey(t.Elem) : "") + t.Count + string.Join("", t.Params.Select(TKey)) + (t.Ret != null ? TKey(t.Ret) : ""));
    Const Pool(string k, Func<Const> mk) { if (!ConstPool.TryGetValue(k, out var c)) ConstPool[k] = c = mk(); return c; }
    public MStr Str(string s) { if (!Strs.TryGetValue(s, out var m)) Strs[s] = m = new MStr { S = s }; return m; }
    public MVal Val(V v) { if (!Vals.TryGetValue(v, out var m)) Vals[v] = m = new MVal { Value = v }; return m; }
}

/// <summary>Throwaway frontend: parses the textual LLVM IR that dxc prints with -Fc (the subset DXIL uses) into the IR above.</summary>
public sealed class TextIr
{
    readonly Module M = new();
    readonly Dictionary<string, string> _attrSets = new();
    readonly Dictionary<int, string> _mdLines = new();
    readonly Dictionary<int, MD> _mdMemo = new();
    readonly Dictionary<string, Fn> _fns = new();
    string _s; int _p;

    public static Module Parse(string text) => new TextIr().Run(text);

    Module Run(string text)
    {
        var lines = text.Replace("\r", "").Split('\n');
        var named = new List<(string, string)>();
        for (int i = 0; i < lines.Length; i++) // pass A: struct names, attribute sets, metadata text
        {
            string l = lines[i];
            if (l.StartsWith("%") && l.Contains(" = type ")) DeclareStruct(l);
            else if (l.StartsWith("attributes #")) { int h = l.IndexOf('='); _attrSets[l.Substring(11, h - 12).Trim()] = l.Substring(l.IndexOf('{') + 1, l.LastIndexOf('}') - l.IndexOf('{') - 1).Trim(); }
            else if (l.StartsWith("!") && l.Contains(" = !{") && char.IsDigit(l[1])) { int e = l.IndexOf(' '); _mdLines[int.Parse(l.Substring(1, e - 1))] = l.Substring(l.IndexOf('{') + 1, l.LastIndexOf('}') - l.IndexOf('{') - 1); }
            else if (l.StartsWith("!") && l.Contains(" = !{")) named.Add((l.Substring(1, l.IndexOf(' ') - 1), l.Substring(l.IndexOf('{') + 1, l.LastIndexOf('}') - l.IndexOf('{') - 1)));
        }
        for (int i = 0; i < lines.Length; i++) if (lines[i].StartsWith("%") && lines[i].Contains(" = type ")) DefineStruct(lines[i]); // pass B
        var bodies = new List<(Fn, List<string>)>();
        for (int i = 0; i < lines.Length; i++) // pass C: function headers in text order
        {
            string l = lines[i];
            if (l.StartsWith("declare ")) Header(l, true, null);
            else if (l.StartsWith("define "))
            {
                var fn = Header(l, false, null);
                var body = new List<string>();
                for (i++; lines[i] != "}"; i++) body.Add(lines[i]);
                bodies.Add((fn, body));
            }
        }
        foreach (var (fn, body) in bodies) ParseBody(fn, body); // pass D
        foreach (var (name, body) in named)
            M.Named.Add((name, body.Split(',').Select(x => (MNode)Md(int.Parse(x.Trim().Substring(1)))).ToList()));
        return M;
    }

    // ---- cursor helpers ----
    void Ws() { while (_p < _s.Length && _s[_p] == ' ') _p++; }
    bool Peek(string t) { Ws(); return string.CompareOrdinal(_s, _p, t, 0, t.Length) == 0; }
    bool Eat(string t) { if (Peek(t)) { _p += t.Length; return true; } return false; }
    void Expect(string t) { if (!Eat(t)) throw new Exception($"expected '{t}' at {_p} in: {_s}"); }
    string Word() { Ws(); int s = _p; while (_p < _s.Length && (char.IsLetterOrDigit(_s[_p]) || _s[_p] is '.' or '_' or '-' or '+')) _p++; return _s.Substring(s, _p - s); }
    string Name() // after the sigil: identifier or "quoted"
    {
        if (_s[_p] == '"') { int e = _s.IndexOf('"', _p + 1); var r = _s.Substring(_p + 1, e - _p - 1); _p = e + 1; return r; }
        int s = _p; while (_p < _s.Length && (char.IsLetterOrDigit(_s[_p]) || _s[_p] is '.' or '_' or '$' or '-')) _p++; return _s.Substring(s, _p - s);
    }

    // ---- types ----
    void DeclareStruct(string l) { M.Ty.Named(Unq(l.Substring(1, l.IndexOf(" = type ") - 1))); }
    void DefineStruct(string l)
    {
        string nm = Unq(l.Substring(1, l.IndexOf(" = type ") - 1)); var t = M.Ty.Named(nm);
        _s = l.Substring(l.IndexOf(" = type ") + 8); _p = 0; Expect("{");
        if (!Eat("}")) { do t.Elems.Add(ParseType()); while (Eat(",")); Expect("}"); }
    }
    static string Unq(string s) => s.StartsWith("\"") ? s.Substring(1, s.Length - 2) : s;

    T ParseType()
    {
        Ws(); T t;
        if (Eat("%")) t = M.Ty.Named(Name());
        else if (Eat("<")) { int n = int.Parse(Word()); Expect("x"); var e = ParseType(); Expect(">"); t = M.Ty.Vec(n, e); }
        else if (Eat("[")) { int n = int.Parse(Word()); Expect("x"); var e = ParseType(); Expect("]"); t = M.Ty.Arr(n, e); }
        else if (Eat("{")) { var es = new List<T>(); if (!Eat("}")) { do es.Add(ParseType()); while (Eat(",")); Expect("}"); } t = M.Ty.AnonStruct(es); }
        else
        {
            string w = Word();
            t = M.Ty.Get(w switch { "void" => K.Void, "i1" => K.I1, "i8" => K.I8, "i16" => K.I16, "i32" => K.I32, "i64" => K.I64, "half" => K.Half, "float" => K.Float, "double" => K.Double, "metadata" => K.Meta, _ => throw new Exception("type " + w + " in " + _s) });
        }
        while (true)
        {
            if (Eat("*")) t = M.Ty.Ptr(t);
            else if (Peek("(")) { Eat("("); var ps = new List<T>(); if (!Eat(")")) { do ps.Add(ParseType()); while (Eat(",")); Expect(")"); } t = M.Ty.Func(t, ps); }
            else break;
        }
        return t;
    }

    // ---- functions ----
    Fn Header(string l, bool decl, object _)
    {
        _s = l.Substring(l.IndexOf(' ') + 1); _p = 0;
        var ret = ParseType(); Expect("@"); string name = Name(); Expect("(");
        var ps = new List<T>();
        if (!Eat(")")) { do { ps.Add(ParseType()); Ws(); if (_p < _s.Length && _s[_p] == '%') { _p++; Name(); } } while (Eat(",")); Expect(")"); }
        var fn = new Fn { Name = name, IsDecl = decl, FnType = M.Ty.Func(ret, ps) };
        fn.Type = M.Ty.Ptr(fn.FnType);
        foreach (var p in ps) fn.Args.Add(new Arg { Type = p });
        int h = _s.IndexOf('#', _p); if (h >= 0) { string num = new string(_s.Skip(h + 1).TakeWhile(char.IsDigit).ToArray()); fn.Attrs = _attrSets.TryGetValue(num, out var a) ? a : ""; }
        M.Fns.Add(fn); _fns[name] = fn; return fn;
    }

    void ParseBody(Fn fn, List<string> body)
    {
        var vals = new Dictionary<int, V>(); var blockNum = new Dictionary<int, int>();
        var cur = new List<Inst>(); fn.Blocks.Add(cur); blockNum[0] = 0;
        var fixups = new List<(Inst, int[])>();
        foreach (var raw in body)
        {
            string l = raw; int sc = l.IndexOf(';');
            if (l.TrimStart().StartsWith("; <label>:")) { int n = int.Parse(new string(l.Substring(l.IndexOf(':') + 1).TakeWhile(char.IsDigit).ToArray())); cur = new(); fn.Blocks.Add(cur); blockNum[n] = fn.Blocks.Count - 1; continue; }
            if (sc >= 0) l = l.Substring(0, sc);
            l = l.Trim(); if (l.Length == 0) continue;
            _s = l; _p = 0; int resNum = -1;
            if (Eat("%")) { resNum = int.Parse(Word()); Expect("="); }
            string op = Word(); var inst = new Inst { Op = op };
            switch (op)
            {
                case "call":
                    {
                        var ret = ParseType(); Expect("@"); string cn = Name(); inst.Callee = _fns[cn]; inst.Type = ret; Expect("(");
                        var args = new List<V>(); int i = 0;
                        if (!Eat(")")) { do { var at = ParseType(); args.Add(Operand(at, vals)); i++; } while (Eat(",")); Expect(")"); }
                        inst.Ops = args.ToArray(); break;
                    }
                case "ret": { if (Eat("void")) { inst.Type = M.Ty.Get(K.Void); } else { var t = ParseType(); inst.Ops = new[] { Operand(t, vals) }; inst.Type = M.Ty.Get(K.Void); } break; }
                case "br":
                    {
                        inst.Type = M.Ty.Get(K.Void);
                        if (Eat("label")) { Expect("%"); fixups.Add((inst, new[] { int.Parse(Word()) })); }
                        else { var ct = ParseType(); var c = Operand(ct, vals); Expect(","); Expect("label"); Expect("%"); int a = int.Parse(Word()); Expect(","); Expect("label"); Expect("%"); int b = int.Parse(Word()); inst.Ops = new[] { c }; fixups.Add((inst, new[] { a, b })); }
                        break;
                    }
                case "icmp": case "fcmp":
                    {
                        inst.Flags = FastFlags(); string pred = Word(); inst.Sub = Pred(op, pred);
                        var t = ParseType(); var a = Operand(t, vals); Expect(","); var b = Operand(t, vals); inst.Ops = new[] { a, b }; inst.Type = M.Ty.Get(K.I1); break;
                    }
                case "select":
                    {
                        inst.Flags = FastFlags(); var ct = ParseType(); var c = Operand(ct, vals); Expect(","); var tt = ParseType(); var a = Operand(tt, vals); Expect(","); var ft = ParseType(); var b = Operand(ft, vals);
                        inst.Ops = new[] { a, b, c }; inst.Type = tt; break;
                    }
                case "extractvalue":
                    {
                        var t = ParseType(); var agg = Operand(t, vals); Expect(","); int idx = int.Parse(Word()); inst.Ops = new[] { agg }; inst.Sub = idx; inst.Type = t.Elems[idx]; break;
                    }
                case "trunc": case "zext": case "sext": case "fptoui": case "fptosi": case "uitofp": case "sitofp": case "fptrunc": case "fpext": case "bitcast":
                    {
                        var t = ParseType(); var v = Operand(t, vals); Expect("to"); inst.Ty2 = ParseType(); inst.Type = inst.Ty2; inst.Ops = new[] { v };
                        inst.Sub = op switch { "trunc" => 0, "zext" => 1, "sext" => 2, "fptoui" => 3, "fptosi" => 4, "uitofp" => 5, "sitofp" => 6, "fptrunc" => 7, "fpext" => 8, _ => 11 }; break;
                    }
                default: // binops
                    {
                        int code = Array.IndexOf(new[] { "add", "sub", "mul", "udiv", "sdiv", "urem", "srem", "shl", "lshr", "ashr", "and", "or", "xor" }, op);
                        int fcode = Array.IndexOf(new[] { "fadd", "fsub", "fmul", "", "fdiv", "", "frem" }, op);
                        if (code < 0 && fcode < 0) throw new Exception("unsupported instruction: " + l);
                        inst.Sub = code >= 0 ? code : fcode;
                        for (; ; ) { Ws(); int save = _p; string fw = Word(); if (fw is "nsw" or "nuw" or "exact") { inst.Flags |= fw == "nuw" ? 1 : fw == "nsw" ? 2 : 1; continue; } if (fw == "fast") { inst.Flags = 31; continue; } _p = save; break; }
                        var t = ParseType(); var a = Operand(t, vals); Expect(","); var b = Operand(t, vals); inst.Ops = new[] { a, b }; inst.Type = t; break;
                    }
            }
            cur.Add(inst); if (resNum >= 0) vals[resNum] = inst;
        }
        foreach (var (inst, nums) in fixups) inst.Bbs = nums.Select(n => blockNum[n]).ToArray();
    }

    int FastFlags() { Ws(); int s = _p; if (Word() == "fast") return 31; _p = s; return 0; }
    static int Pred(string op, string p) => op == "icmp"
        ? Array.IndexOf(new[] { "eq", "ne", "ugt", "uge", "ult", "ule", "sgt", "sge", "slt", "sle" }, p) + 32
        : Array.IndexOf(new[] { "false", "oeq", "ogt", "oge", "olt", "ole", "one", "ord", "uno", "ueq", "ugt", "uge", "ult", "ule", "une", "true" }, p);

    V Operand(T t, Dictionary<int, V> vals)
    {
        Ws();
        if (Eat("%")) return vals[int.Parse(Word())];
        if (Eat("@")) return _fns[Name()];
        return ConstOf(t);
    }

    Const ConstOf(T t)
    {
        Ws();
        if (Eat("undef")) return M.MkUndef(t);
        if (Eat("null") || Eat("zeroinitializer")) return M.MkNull(t);
        if (t.Kind == K.Array)
        {
            Expect("["); var d = new List<long>();
            if (!Eat("]")) { do { var et = ParseType(); d.Add(ConstOf(et).Int); } while (Eat(",")); Expect("]"); }
            return M.MkData(t, d);
        }
        string w = Word();
        if (t.IsInt) return M.MkInt(t, w == "true" ? 1 : w == "false" ? 0 : long.Parse(w, CultureInfo.InvariantCulture));
        if (t.IsFloat)
        {
            double dv = w.StartsWith("0x") ? BitConverter.Int64BitsToDouble((long)ulong.Parse(w.Substring(2), NumberStyles.HexNumber)) : double.Parse(w, CultureInfo.InvariantCulture);
            return M.MkFloat(t, t.Kind == K.Double ? (ulong)BitConverter.DoubleToInt64Bits(dv) : (ulong)(uint)BitConverter.SingleToInt32Bits((float)dv));
        }
        throw new Exception($"constant of type {t.Kind} '{w}' in {_s}");
    }

    // ---- metadata ----
    MD Md(int id)
    {
        if (_mdMemo.TryGetValue(id, out var m)) return m;
        var node = new MNode(); _mdMemo[id] = node;
        _s = _mdLines[id]; _p = 0;
        var ops = new List<MD>();
        string body = _s;
        foreach (var part in SplitTop(body))
        {
            _s = part.Trim(); _p = 0;
            if (_s == "null") { ops.Add(null); continue; }
            if (_s.StartsWith("!\"")) { ops.Add(M.Str(_s.Substring(2, _s.Length - 3))); continue; }
            if (_s.StartsWith("!")) { ops.Add(Md(int.Parse(_s.Substring(1)))); continue; }
            var t = ParseType();
            Ws();
            V v = _p < _s.Length && _s[_p] == '@' ? _fns[_s.Substring(_p + 1)] : ConstOf(t);
            ops.Add(M.Val(v));
        }
        node.Ops = ops; return node;
    }

    static List<string> SplitTop(string s)
    {
        var r = new List<string>(); int depth = 0; bool q = false; int st = 0;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '"') q = !q;
            if (q) continue;
            if (c is '(' or '[' or '{' or '<') depth++; else if (c is ')' or ']' or '}' or '>') depth--;
            else if (c == ',' && depth == 0) { r.Add(s.Substring(st, i - st)); st = i + 1; }
        }
        if (s.Trim().Length > 0) r.Add(s.Substring(st));
        return r;
    }
}
