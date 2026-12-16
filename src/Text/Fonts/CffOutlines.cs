using System;
using System.Collections.Generic;

namespace DotNetGE.Text.Fonts;

/// <summary>
/// CFF (version 1) outlines: the INDEX and DICT structures and a Type 2 charstring interpreter that builds cubic <see cref="GlyphOutline"/>s.
/// Hints are parsed and skipped (V1 draws unhinted outlines). Deprecated <c>seac</c> endchar accents and CFF2 are not supported.
/// </summary>
internal sealed class CffOutlines
{
    private const int MaxStack = 48;
    private const int MaxSubrDepth = 10;

    private readonly byte[] _d;
    private readonly Index _charStrings;
    private readonly Index _globalSubrs;
    private readonly FontDict[] _fontDicts;
    private readonly int _fdSelect;

    private CffOutlines(byte[] d, Index charStrings, Index globalSubrs, FontDict[] fontDicts, int fdSelect)
    {
        _d = d;
        _charStrings = charStrings;
        _globalSubrs = globalSubrs;
        _fontDicts = fontDicts;
        _fdSelect = fdSelect;
    }

    /// <summary>Parses the CFF table at <paramref name="offset"/>; null when it is not CFF version 1 or is malformed.</summary>
    public static CffOutlines? TryCreate(byte[] d, int offset, int length)
    {
        if (Be.U8(d, offset) != 1 || length < 4)
        {
            return null;
        }

        var end = Math.Min(d.Length, offset + length);
        var p = offset + Be.U8(d, offset + 2);
        if (!Index.TryRead(d, p, end, out var names))
        {
            return null;
        }

        if (!Index.TryRead(d, names.End, end, out var topDicts) || topDicts.Count < 1)
        {
            return null;
        }

        if (!Index.TryRead(d, topDicts.End, end, out var strings) || !Index.TryRead(d, strings.End, end, out var globalSubrs))
        {
            return null;
        }

        var top = ReadDict(d, topDicts.Start(0), topDicts.Length(0));
        if (!top.TryGetValue(17, out var csOffset) || csOffset.Length < 1)
        {
            return null;
        }

        if (!Index.TryRead(d, offset + (int)csOffset[0], end, out var charStrings))
        {
            return null;
        }

        var fontDicts = new List<FontDict>();
        var fdSelect = 0;
        if (top.TryGetValue(1236, out var fdArray) && fdArray.Length > 0 && Index.TryRead(d, offset + (int)fdArray[0], end, out var fdIndex))
        {
            for (var i = 0; i < fdIndex.Count; i++)
            {
                var fd = ReadDict(d, fdIndex.Start(i), fdIndex.Length(i));
                fontDicts.Add(ReadPrivate(d, offset, end, fd));
            }

            if (top.TryGetValue(1237, out var sel) && sel.Length > 0)
            {
                fdSelect = offset + (int)sel[0];
            }
        }

        if (fontDicts.Count == 0)
        {
            fontDicts.Add(ReadPrivate(d, offset, end, top));
        }

        return new CffOutlines(d, charStrings, globalSubrs, [.. fontDicts], fdSelect);
    }

    /// <summary>Loads the outline of a glyph into <paramref name="outline"/>.</summary>
    public void Load(int glyph, GlyphOutline outline)
    {
        if ((uint)glyph >= (uint)_charStrings.Count)
        {
            return;
        }

        var fd = SelectFont(glyph);
        var run = new Interpreter(this, _fontDicts[fd], outline);
        run.Run(_charStrings.Start(glyph), _charStrings.Length(glyph), 0);
        run.Finish();
    }

    private int SelectFont(int glyph)
    {
        if (_fdSelect == 0 || _fontDicts.Length == 1)
        {
            return 0;
        }

        int fd;
        switch (Be.U8(_d, _fdSelect))
        {
            case 0:
                fd = Be.U8(_d, _fdSelect + 1 + glyph);
                break;
            case 3:
            {
                var ranges = Be.U16(_d, _fdSelect + 1);
                fd = 0;
                for (var i = 0; i < ranges; i++)
                {
                    var first = Be.U16(_d, _fdSelect + 3 + (i * 3));
                    var next = Be.U16(_d, _fdSelect + 3 + ((i + 1) * 3));
                    if (glyph >= first && glyph < next)
                    {
                        fd = Be.U8(_d, _fdSelect + 5 + (i * 3));
                        break;
                    }
                }

                break;
            }

            default:
                fd = 0;
                break;
        }

        return fd < _fontDicts.Length ? fd : 0;
    }

    private static FontDict ReadPrivate(byte[] d, int cffOffset, int end, Dictionary<int, double[]> dict)
    {
        var result = new FontDict { DefaultWidth = 0, NominalWidth = 0 };
        if (!dict.TryGetValue(18, out var priv) || priv.Length < 2)
        {
            return result;
        }

        var size = (int)priv[0];
        var start = cffOffset + (int)priv[1];
        var pd = ReadDict(d, start, size);
        if (pd.TryGetValue(20, out var dw) && dw.Length > 0)
        {
            result.DefaultWidth = dw[0];
        }

        if (pd.TryGetValue(21, out var nw) && nw.Length > 0)
        {
            result.NominalWidth = nw[0];
        }

        if (pd.TryGetValue(19, out var subrs) && subrs.Length > 0 && Index.TryRead(d, start + (int)subrs[0], end, out var local))
        {
            result.Subrs = local;
        }

        return result;
    }

    /// <summary>Parses a DICT; two-byte operators are keyed as 1200 + the second byte.</summary>
    private static Dictionary<int, double[]> ReadDict(byte[] d, int start, int length)
    {
        var result = new Dictionary<int, double[]>();
        var operands = new List<double>();
        var p = start;
        var end = Math.Min(d.Length, start + length);
        while (p < end)
        {
            var b0 = d[p];
            if (b0 <= 21)
            {
                int op = b0;
                p++;
                if (b0 == 12)
                {
                    op = 1200 + Be.U8(d, p);
                    p++;
                }

                result[op] = [.. operands];
                operands.Clear();
            }
            else if (b0 == 28)
            {
                operands.Add(Be.I16(d, p + 1));
                p += 3;
            }
            else if (b0 == 29)
            {
                operands.Add((int)Be.U32(d, p + 1));
                p += 5;
            }
            else if (b0 == 30)
            {
                p++;
                var text = new System.Text.StringBuilder();
                var done = false;
                while (!done && p < end)
                {
                    var b = d[p++];
                    foreach (var nibble in new[] { b >> 4, b & 15 })
                    {
                        if (nibble == 15)
                        {
                            done = true;
                            break;
                        }

                        text.Append(nibble switch
                        {
                            10 => ".",
                            11 => "E",
                            12 => "E-",
                            14 => "-",
                            < 10 => nibble.ToString(System.Globalization.CultureInfo.InvariantCulture),
                            _ => string.Empty,
                        });
                    }
                }

                operands.Add(double.TryParse(text.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0);
            }
            else if (b0 >= 32 && b0 <= 246)
            {
                operands.Add(b0 - 139);
                p++;
            }
            else if (b0 >= 247 && b0 <= 250)
            {
                operands.Add(((b0 - 247) * 256) + Be.U8(d, p + 1) + 108);
                p += 2;
            }
            else if (b0 >= 251 && b0 <= 254)
            {
                operands.Add((-(b0 - 251) * 256) - Be.U8(d, p + 1) - 108);
                p += 2;
            }
            else
            {
                p++;
            }
        }

        return result;
    }

    private struct FontDict
    {
        public double DefaultWidth;
        public double NominalWidth;
        public Index Subrs;
    }

    private readonly struct Index
    {
        private readonly byte[] _d;
        private readonly int _offsets;
        private readonly int _offSize;
        private readonly int _dataBase;

        private Index(byte[] d, int count, int offsets, int offSize, int dataBase, int end)
        {
            _d = d;
            Count = count;
            _offsets = offsets;
            _offSize = offSize;
            _dataBase = dataBase;
            End = end;
        }

        public int Count { get; }

        public int End { get; }

        public static bool TryRead(byte[] d, int p, int limit, out Index index)
        {
            index = default;
            if (p < 0 || p + 2 > limit)
            {
                return false;
            }

            var count = Be.U16(d, p);
            if (count == 0)
            {
                index = new Index(d, 0, p + 2, 1, p + 1, p + 2);
                return true;
            }

            var offSize = Be.U8(d, p + 2);
            if (offSize < 1 || offSize > 4)
            {
                return false;
            }

            var offsets = p + 3;
            var dataBase = offsets + ((count + 1) * offSize) - 1;
            if (dataBase > limit)
            {
                return false;
            }

            var last = ReadOffset(d, offsets + (count * offSize), offSize);
            var end = dataBase + last;
            if (last < 1 || end > limit)
            {
                return false;
            }

            index = new Index(d, count, offsets, offSize, dataBase, end);
            return true;
        }

        public int Start(int i) => _dataBase + ReadOffset(_d, _offsets + (i * _offSize), _offSize);

        public int Length(int i) => Math.Max(0, ReadOffset(_d, _offsets + ((i + 1) * _offSize), _offSize) - ReadOffset(_d, _offsets + (i * _offSize), _offSize));

        private static int ReadOffset(byte[] d, int p, int size)
        {
            var v = 0;
            for (var i = 0; i < size; i++)
            {
                v = (v << 8) | Be.U8(d, p + i);
            }

            return v;
        }
    }

    private sealed class Interpreter
    {
        private readonly CffOutlines _font;
        private readonly FontDict _fd;
        private readonly GlyphOutline _out;
        private readonly double[] _stack = new double[MaxStack];
        private int _sp;
        private int _stems;
        private bool _widthParsed;
        private bool _open;
        private bool _done;
        private double _x;
        private double _y;

        public Interpreter(CffOutlines font, FontDict fd, GlyphOutline outline)
        {
            _font = font;
            _fd = fd;
            _out = outline;
        }

        public void Finish() => Close();

        public void Run(int start, int length, int depth)
        {
            var d = _font._d;
            var p = start;
            var end = Math.Min(d.Length, start + length);
            while (p < end && !_done)
            {
                int b0 = d[p++];
                if (b0 >= 32 || b0 == 28)
                {
                    double v;
                    if (b0 == 28)
                    {
                        v = Be.I16(d, p);
                        p += 2;
                    }
                    else if (b0 <= 246)
                    {
                        v = b0 - 139;
                    }
                    else if (b0 <= 250)
                    {
                        v = ((b0 - 247) * 256) + Be.U8(d, p++) + 108;
                    }
                    else if (b0 <= 254)
                    {
                        v = (-(b0 - 251) * 256) - Be.U8(d, p++) - 108;
                    }
                    else
                    {
                        v = (int)Be.U32(d, p) / 65536.0;
                        p += 4;
                    }

                    if (_sp < MaxStack)
                    {
                        _stack[_sp++] = v;
                    }

                    continue;
                }

                switch (b0)
                {
                    case 1:
                    case 3:
                    case 18:
                    case 23:
                        TakeWidth(_sp % 2 == 1);
                        _stems += _sp / 2;
                        _sp = 0;
                        break;
                    case 19:
                    case 20:
                        TakeWidth(_sp % 2 == 1);
                        _stems += _sp / 2;
                        _sp = 0;
                        p += (_stems + 7) / 8;
                        break;
                    case 21:
                        TakeWidth(_sp > 2);
                        MoveTo(_x + _stack[_sp - 2], _y + _stack[_sp - 1]);
                        _sp = 0;
                        break;
                    case 22:
                        TakeWidth(_sp > 1);
                        MoveTo(_x + _stack[_sp - 1], _y);
                        _sp = 0;
                        break;
                    case 4:
                        TakeWidth(_sp > 1);
                        MoveTo(_x, _y + _stack[_sp - 1]);
                        _sp = 0;
                        break;
                    case 5:
                        for (var i = 0; i + 2 <= _sp; i += 2)
                        {
                            LineTo(_x + _stack[i], _y + _stack[i + 1]);
                        }

                        _sp = 0;
                        break;
                    case 6:
                    case 7:
                    {
                        var horizontal = b0 == 6;
                        for (var i = 0; i < _sp; i++)
                        {
                            if (horizontal)
                            {
                                LineTo(_x + _stack[i], _y);
                            }
                            else
                            {
                                LineTo(_x, _y + _stack[i]);
                            }

                            horizontal = !horizontal;
                        }

                        _sp = 0;
                        break;
                    }

                    case 8:
                        for (var i = 0; i + 6 <= _sp; i += 6)
                        {
                            CurveTo(_stack[i], _stack[i + 1], _stack[i + 2], _stack[i + 3], _stack[i + 4], _stack[i + 5]);
                        }

                        _sp = 0;
                        break;
                    case 24:
                    {
                        var i = 0;
                        for (; i + 8 <= _sp; i += 6)
                        {
                            CurveTo(_stack[i], _stack[i + 1], _stack[i + 2], _stack[i + 3], _stack[i + 4], _stack[i + 5]);
                        }

                        if (i + 2 <= _sp)
                        {
                            LineTo(_x + _stack[i], _y + _stack[i + 1]);
                        }

                        _sp = 0;
                        break;
                    }

                    case 25:
                    {
                        var i = 0;
                        for (; i + 8 <= _sp; i += 2)
                        {
                            LineTo(_x + _stack[i], _y + _stack[i + 1]);
                        }

                        if (i + 6 <= _sp)
                        {
                            CurveTo(_stack[i], _stack[i + 1], _stack[i + 2], _stack[i + 3], _stack[i + 4], _stack[i + 5]);
                        }

                        _sp = 0;
                        break;
                    }

                    case 26:
                    {
                        var i = 0;
                        var dx1 = 0.0;
                        if (_sp % 4 == 1)
                        {
                            dx1 = _stack[i++];
                        }

                        for (; i + 4 <= _sp; i += 4)
                        {
                            CurveTo(dx1, _stack[i], _stack[i + 1], _stack[i + 2], 0, _stack[i + 3]);
                            dx1 = 0;
                        }

                        _sp = 0;
                        break;
                    }

                    case 27:
                    {
                        var i = 0;
                        var dy1 = 0.0;
                        if (_sp % 4 == 1)
                        {
                            dy1 = _stack[i++];
                        }

                        for (; i + 4 <= _sp; i += 4)
                        {
                            CurveTo(_stack[i], dy1, _stack[i + 1], _stack[i + 2], _stack[i + 3], 0);
                            dy1 = 0;
                        }

                        _sp = 0;
                        break;
                    }

                    case 30:
                    case 31:
                    {
                        var horizontal = b0 == 31;
                        for (var i = 0; i + 4 <= _sp; i += 4)
                        {
                            var last = _sp - i == 5;
                            var extra = last ? _stack[i + 4] : 0;
                            if (horizontal)
                            {
                                CurveTo(_stack[i], 0, _stack[i + 1], _stack[i + 2], extra, _stack[i + 3]);
                            }
                            else
                            {
                                CurveTo(0, _stack[i], _stack[i + 1], _stack[i + 2], _stack[i + 3], extra);
                            }

                            horizontal = !horizontal;
                        }

                        _sp = 0;
                        break;
                    }

                    case 10:
                    case 29:
                        if (_sp > 0 && depth < MaxSubrDepth)
                        {
                            var subrs = b0 == 10 ? _fd.Subrs : _font._globalSubrs;
                            var idx = (int)_stack[--_sp] + Bias(subrs.Count);
                            if ((uint)idx < (uint)subrs.Count)
                            {
                                Run(subrs.Start(idx), subrs.Length(idx), depth + 1);
                            }
                        }

                        break;
                    case 11:
                        return;
                    case 14:
                        TakeWidth(_sp is 1 or 5);
                        Close();
                        _done = true;
                        _sp = 0;
                        return;
                    case 12:
                        Escape(Be.U8(d, p++));
                        break;
                    default:
                        _sp = 0;
                        break;
                }
            }
        }

        private static int Bias(int count) => count < 1240 ? 107 : count < 33900 ? 1131 : 32768;

        private void Escape(int op)
        {
            switch (op)
            {
                case 34: // hflex
                    if (_sp >= 7)
                    {
                        var s = _stack;
                        CurveTo(s[0], 0, s[1], s[2], s[3], 0);
                        CurveTo(s[4], 0, s[5], -s[2], s[6], 0);
                    }

                    break;
                case 35: // flex
                    if (_sp >= 12)
                    {
                        var s = _stack;
                        CurveTo(s[0], s[1], s[2], s[3], s[4], s[5]);
                        CurveTo(s[6], s[7], s[8], s[9], s[10], s[11]);
                    }

                    break;
                case 36: // hflex1
                    if (_sp >= 9)
                    {
                        var s = _stack;
                        CurveTo(s[0], s[1], s[2], s[3], s[4], 0);
                        CurveTo(s[5], 0, s[6], s[7], s[8], -(s[1] + s[3] + s[7]));
                    }

                    break;
                case 37: // flex1
                    if (_sp >= 11)
                    {
                        var s = _stack;
                        var dx = s[0] + s[2] + s[4] + s[6] + s[8];
                        var dy = s[1] + s[3] + s[5] + s[7] + s[9];
                        CurveTo(s[0], s[1], s[2], s[3], s[4], s[5]);
                        if (Math.Abs(dx) > Math.Abs(dy))
                        {
                            CurveTo(s[6], s[7], s[8], s[9], s[10], -dy);
                        }
                        else
                        {
                            CurveTo(s[6], s[7], s[8], s[9], -dx, s[10]);
                        }
                    }

                    break;
            }

            _sp = 0;
        }

        private void TakeWidth(bool hasWidth)
        {
            if (!_widthParsed)
            {
                _widthParsed = true;
                if (hasWidth && _sp > 0)
                {
                    // The first argument is the width; shift the others down.
                    Array.Copy(_stack, 1, _stack, 0, _sp - 1);
                    _sp--;
                }
            }
        }

        private void Close()
        {
            if (_open)
            {
                _out.EndContour();
                _open = false;
            }
        }

        private void MoveTo(double x, double y)
        {
            Close();
            _x = x;
            _y = y;
            _out.AddPoint(x, y, PointKind.On);
            _open = true;
        }

        private void LineTo(double x, double y)
        {
            if (!_open)
            {
                MoveTo(_x, _y);
            }

            _x = x;
            _y = y;
            _out.AddPoint(x, y, PointKind.On);
        }

        private void CurveTo(double dx1, double dy1, double dx2, double dy2, double dx3, double dy3)
        {
            if (!_open)
            {
                MoveTo(_x, _y);
            }

            var x1 = _x + dx1;
            var y1 = _y + dy1;
            var x2 = x1 + dx2;
            var y2 = y1 + dy2;
            _x = x2 + dx3;
            _y = y2 + dy3;
            _out.AddPoint(x1, y1, PointKind.CubicControl);
            _out.AddPoint(x2, y2, PointKind.CubicControl);
            _out.AddPoint(_x, _y, PointKind.On);
        }
    }
}
