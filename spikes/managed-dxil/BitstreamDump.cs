using System.Text;

namespace Spike;

/// <summary>Dev tool: dumps an LLVM bitstream (blocks, abbreviations, records) so our writer can be diffed against dxc's.</summary>
public sealed class BitstreamDump
{
    readonly byte[] _b; long _pos; // bit position
    readonly StringBuilder _sb = new();
    readonly Dictionary<uint, List<Abbrev>> _blockInfo = new();

    sealed class Abbrev { public List<(int kind, ulong val)> Ops = new(); } // kind: 0 literal, 1 fixed, 2 vbr, 3 array, 4 char6, 5 blob

    BitstreamDump(byte[] b) { _b = b; }

    ulong Read(int n)
    {
        ulong v = 0;
        for (int i = 0; i < n; i++) { v |= (ulong)((_b[_pos >> 3] >> (int)(_pos & 7)) & 1) << i; _pos++; }
        return v;
    }
    ulong Vbr(int n)
    {
        ulong hi = 1UL << (n - 1), v = 0; int shift = 0;
        while (true) { ulong p = Read(n); v |= (p & (hi - 1)) << shift; if ((p & hi) == 0) return v; shift += n - 1; }
    }
    void Align() { _pos = (_pos + 31) & ~31L; }

    public static string Dump(byte[] bitcode)
    {
        var d = new BitstreamDump(bitcode);
        if (d._b[0] != 'B' || d._b[1] != 'C') return "not bitcode";
        d._pos = 32;
        while (d._pos + 32 <= d._b.Length * 8L) d.Block(0, 2, null, 0, true);
        return d._sb.ToString();
    }

    static readonly string C6 = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789._";

    void Block(uint blockId, int abbrevWidth, List<Abbrev> inherited, int indent, bool top)
    {
        var abbrevs = new List<Abbrev>(inherited ?? new());
        if (_blockInfo.TryGetValue(blockId, out var bi) && !top) { }
        uint curBid = 0;
        string ind = new string(' ', indent * 2);
        while (_pos + abbrevWidth <= _b.Length * 8L)
        {
            uint id = (uint)Read(abbrevWidth);
            if (id == 0) { Align(); return; }
            if (id == 1)
            {
                uint nb = (uint)Vbr(8); int w = (int)Vbr(4); Align(); uint words = (uint)Read(32);
                _sb.AppendLine($"{ind}<BLOCK {nb} abbrevw={w} words={words}>");
                var inh = _blockInfo.TryGetValue(nb, out var l) ? l : new List<Abbrev>();
                Block(nb, w, inh, indent + 1, false);
                _sb.AppendLine($"{ind}</BLOCK {nb}>");
                continue;
            }
            if (id == 2)
            {
                var a = new Abbrev(); int n = (int)Vbr(5);
                for (int i = 0; i < n; i++)
                {
                    if (Read(1) == 1) a.Ops.Add((0, Vbr(8)));
                    else
                    {
                        int e = (int)Read(3);
                        if (e == 1 || e == 2) a.Ops.Add((e, Vbr(5))); else a.Ops.Add((e == 3 ? 3 : e == 4 ? 4 : 5, 0));
                    }
                }
                _sb.AppendLine($"{ind}DEFINE_ABBREV [{string.Join(", ", a.Ops.Select(o => o.kind switch { 0 => $"lit {o.val}", 1 => $"fixed {o.val}", 2 => $"vbr {o.val}", 3 => "array", 4 => "char6", _ => "blob" }))}]");
                if (blockId == 0) { if (!_blockInfo.ContainsKey(curBid)) _blockInfo[curBid] = new(); _blockInfo[curBid].Add(a); }
                else abbrevs.Add(a);
                continue;
            }
            if (id == 3)
            {
                uint code = (uint)Vbr(6); int n = (int)Vbr(6); var ops = new List<ulong>();
                for (int i = 0; i < n; i++) ops.Add(Vbr(6));
                if (blockId == 0 && code == 1) curBid = (uint)ops[0];
                _sb.AppendLine($"{ind}U code={code} [{string.Join(", ", ops)}]{Str(ops)}");
                continue;
            }
            var ab = abbrevs[(int)id - 4];
            var vals = new List<ulong>();
            for (int i = 0; i < ab.Ops.Count; i++)
            {
                var (k, v) = ab.Ops[i];
                switch (k)
                {
                    case 0: vals.Add(v); break;
                    case 1: vals.Add(Read((int)v)); break;
                    case 2: vals.Add(Vbr((int)v)); break;
                    case 4: vals.Add((ulong)C6[(int)Read(6)]); break;
                    case 3:
                        {
                            int len = (int)Vbr(6); var (ek, ev) = ab.Ops[++i];
                            for (int j = 0; j < len; j++) vals.Add(ek == 1 ? Read((int)ev) : ek == 2 ? Vbr((int)ev) : ek == 4 ? (ulong)C6[(int)Read(6)] : v);
                            break;
                        }
                    case 5: { int len = (int)Vbr(6); Align(); for (int j = 0; j < len; j++) vals.Add(Read(8)); Align(); break; }
                }
            }
            _sb.AppendLine($"{ind}A{id} code={vals[0]} [{string.Join(", ", vals.Skip(1))}]{Str(vals.Skip(1).ToList())}");
        }
    }

    static string Str(List<ulong> ops) => ops.Count > 2 && ops.All(o => o >= 32 && o < 127) ? $"  \"{new string(ops.Select(o => (char)o).ToArray())}\"" : "";
}
