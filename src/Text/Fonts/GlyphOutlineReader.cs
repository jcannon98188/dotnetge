using System;

namespace DotNetGE.Text.Fonts;

/// <summary>
/// Reads glyph outlines from a font's <c>glyf</c> and <c>loca</c> tables (TrueType, simple and composite glyphs) or from its <c>CFF </c> table
/// (Type 2 charstrings). Everything is bounds-safe: a malformed glyph yields an empty or partial outline, never an exception.
/// </summary>
internal sealed class GlyphOutlineReader
{
    private const int MaxCompositeDepth = 8;
    private const int MaxComponents = 64;

    private readonly FontFace _face;
    private readonly int _glyf;
    private readonly int _glyfLength;
    private readonly int _loca;
    private readonly int _locaLength;
    private readonly bool _longLoca;
    private readonly CffOutlines? _cff;

    public GlyphOutlineReader(FontFace face, int glyf, int glyfLength, int loca, int locaLength, int locaFormat, int cff, int cffLength)
    {
        _face = face;
        _glyf = glyf;
        _glyfLength = glyfLength;
        _loca = loca;
        _locaLength = locaLength;
        _longLoca = locaFormat != 0;
        if (cff != 0)
        {
            _cff = CffOutlines.TryCreate(face.Data, cff, cffLength);
        }
    }

    /// <summary>True when the font has outlines this reader understands.</summary>
    public bool HasOutlines => (_glyf != 0 && _loca != 0) || _cff is not null;

    /// <summary>True for CFF outlines (cubic curves), false for TrueType (quadratic).</summary>
    public bool IsCubic => _cff is not null;

    /// <summary>Loads the outline of a glyph in font units; empty for a glyph without contours or out of range.</summary>
    public GlyphOutline Load(uint glyph)
    {
        var outline = new GlyphOutline();
        if (glyph >= (uint)_face.NumGlyphs)
        {
            return outline;
        }

        if (_cff is not null)
        {
            _cff.Load((int)glyph, outline);
        }
        else if (_glyf != 0 && _loca != 0)
        {
            LoadGlyf((int)glyph, outline, 0);
        }

        return outline;
    }

    private bool TryGetGlyphRange(int glyph, out int start, out int length)
    {
        start = 0;
        length = 0;
        int a, b;
        if (_longLoca)
        {
            if ((glyph + 2) * 4 > _locaLength)
            {
                return false;
            }

            a = (int)Be.U32(_face.Data, _loca + (glyph * 4));
            b = (int)Be.U32(_face.Data, _loca + (glyph * 4) + 4);
        }
        else
        {
            if ((glyph + 2) * 2 > _locaLength)
            {
                return false;
            }

            a = Be.U16(_face.Data, _loca + (glyph * 2)) * 2;
            b = Be.U16(_face.Data, _loca + (glyph * 2) + 2) * 2;
        }

        if (b <= a || a < 0 || b > _glyfLength)
        {
            return false;
        }

        start = _glyf + a;
        length = b - a;
        return true;
    }

    private void LoadGlyf(int glyph, GlyphOutline into, int depth)
    {
        if (!TryGetGlyphRange(glyph, out var p, out var length))
        {
            return;
        }

        var d = _face.Data;
        var end = p + length;
        var contours = Be.I16(d, p);
        p += 10;
        if (contours >= 0)
        {
            ReadSimple(d, p, end, contours, into);
        }
        else if (depth < MaxCompositeDepth)
        {
            ReadComposite(d, p, end, into, depth);
        }
    }

    private static void ReadSimple(byte[] d, int p, int end, int contours, GlyphOutline into)
    {
        if (contours == 0)
        {
            return;
        }

        var endPoints = new int[contours];
        var count = 0;
        for (var i = 0; i < contours; i++)
        {
            endPoints[i] = Be.U16(d, p);
            p += 2;
            if (endPoints[i] < count - 1 || p > end)
            {
                return;
            }

            count = endPoints[i] + 1;
        }

        var instructions = Be.U16(d, p);
        p += 2 + instructions;
        if (p > end || count > 20000)
        {
            return;
        }

        var flags = new byte[count];
        for (var i = 0; i < count;)
        {
            if (p >= end)
            {
                return;
            }

            var f = d[p++];
            flags[i++] = f;
            if ((f & 8) != 0)
            {
                if (p >= end)
                {
                    return;
                }

                var repeat = d[p++];
                while (repeat-- > 0 && i < count)
                {
                    flags[i++] = f;
                }
            }
        }

        var xs = new int[count];
        var ys = new int[count];
        var v = 0;
        for (var i = 0; i < count; i++)
        {
            var f = flags[i];
            if ((f & 2) != 0)
            {
                if (p >= end)
                {
                    return;
                }

                var dx = d[p++];
                v += (f & 16) != 0 ? dx : -dx;
            }
            else if ((f & 16) == 0)
            {
                if (p + 2 > end)
                {
                    return;
                }

                v += Be.I16(d, p);
                p += 2;
            }

            xs[i] = v;
        }

        v = 0;
        for (var i = 0; i < count; i++)
        {
            var f = flags[i];
            if ((f & 4) != 0)
            {
                if (p >= end)
                {
                    return;
                }

                var dy = d[p++];
                v += (f & 32) != 0 ? dy : -dy;
            }
            else if ((f & 32) == 0)
            {
                if (p + 2 > end)
                {
                    return;
                }

                v += Be.I16(d, p);
                p += 2;
            }

            ys[i] = v;
        }

        var contour = 0;
        for (var i = 0; i < count; i++)
        {
            into.AddPoint(xs[i], ys[i], (flags[i] & 1) != 0 ? PointKind.On : PointKind.QuadControl);
            if (i == endPoints[contour])
            {
                into.EndContour();
                contour++;
            }
        }
    }

    private void ReadComposite(byte[] d, int p, int end, GlyphOutline into, int depth)
    {
        for (var component = 0; component < MaxComponents && p + 4 <= end; component++)
        {
            var flags = Be.U16(d, p);
            var glyph = Be.U16(d, p + 2);
            p += 4;
            int arg1, arg2;
            if ((flags & 1) != 0)
            {
                if ((flags & 2) != 0)
                {
                    arg1 = Be.I16(d, p);
                    arg2 = Be.I16(d, p + 2);
                }
                else
                {
                    arg1 = Be.U16(d, p);
                    arg2 = Be.U16(d, p + 2);
                }

                p += 4;
            }
            else
            {
                if ((flags & 2) != 0)
                {
                    arg1 = (sbyte)Be.U8(d, p);
                    arg2 = (sbyte)Be.U8(d, p + 1);
                }
                else
                {
                    arg1 = Be.U8(d, p);
                    arg2 = Be.U8(d, p + 1);
                }

                p += 2;
            }

            double xx = 1, xy = 0, yx = 0, yy = 1;
            if ((flags & 8) != 0)
            {
                xx = yy = Be.I16(d, p) / 16384.0;
                p += 2;
            }
            else if ((flags & 0x40) != 0)
            {
                xx = Be.I16(d, p) / 16384.0;
                yy = Be.I16(d, p + 2) / 16384.0;
                p += 4;
            }
            else if ((flags & 0x80) != 0)
            {
                xx = Be.I16(d, p) / 16384.0;
                xy = Be.I16(d, p + 2) / 16384.0;
                yx = Be.I16(d, p + 4) / 16384.0;
                yy = Be.I16(d, p + 6) / 16384.0;
                p += 8;
            }

            var part = new GlyphOutline();
            LoadGlyf(glyph, part, depth + 1);
            double dx, dy;
            if ((flags & 2) != 0)
            {
                dx = arg1;
                dy = arg2;
                if ((flags & 0x800) != 0 && (flags & 0x1000) == 0)
                {
                    // SCALED_COMPONENT_OFFSET: the offset is scaled by the component's transform.
                    var sx = Math.Sqrt((xx * xx) + (xy * xy));
                    var sy = Math.Sqrt((yx * yx) + (yy * yy));
                    dx *= sx;
                    dy *= sy;
                }
            }
            else
            {
                // Point matching: the parent point arg1 is placed on the child's point arg2.
                dx = dy = 0;
                if ((uint)arg1 < (uint)into.PointCount && (uint)arg2 < (uint)part.PointCount)
                {
                    var cx = (part.X[arg2] * xx) + (part.Y[arg2] * yx);
                    var cy = (part.X[arg2] * xy) + (part.Y[arg2] * yy);
                    dx = into.X[arg1] - cx;
                    dy = into.Y[arg1] - cy;
                }
            }

            into.Append(part, xx, xy, yx, yy, dx, dy);
            if ((flags & 0x20) == 0)
            {
                break;
            }
        }
    }
}
