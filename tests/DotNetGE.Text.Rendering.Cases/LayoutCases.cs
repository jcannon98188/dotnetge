using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Ecs;
using DotNetGE.Testing.Cases;
using DotNetGE.Text.Fonts;
using DotNetGE.Text.Layout;

namespace DotNetGE.Text.Rendering.Cases;

/// <summary>Fonts for the layout Cases: font id 1 is Lato Regular and font id 2 is Gentium Plus Regular.</summary>
internal sealed class CaseFonts : IFontProvider
{
    private readonly Dictionary<ulong, FontFace> _faces = [];

    public FontFace Lato => _faces[1];

    public FontFace? GetFont(ulong font) => _faces.TryGetValue(font, out var face) ? face : null;

    public static CaseFonts Load(bool withGentium = false)
    {
        var fonts = new CaseFonts();
        fonts._faces[1] = FontFace.Parse(Require("lato-regular"));
        if (withGentium)
        {
            fonts._faces[2] = FontFace.Parse(Require("gentium-plus-regular"));
        }

        return fonts;
    }

    private static byte[] Require(string name)
    {
        var data = RasterCases.FontOrSkip(name);
        if (data is null)
        {
            Assert.Skip("The font '" + name + "' is not embedded.");
        }

        return data!;
    }
}

/// <summary>
/// The Text Layout (ADR 0015 and 0026): known answers computed from the font's own metrics for line boxes, wrapping, hard breaks, alignment, spans,
/// caret stops, hit-testing and selection, and a reference-model Case for the cached layout Service.
/// </summary>
public static class LayoutCases
{
    private const float Size = 40f;
    private static readonly TextStyle Style = TextStyle.Plain(1, Size);

    [Case(Name = "text-layout-single-glyph-takes-the-font-metrics")]
    public static void A_single_glyph_line_is_as_wide_and_tall_as_the_font_says()
    {
        var fonts = CaseFonts.Load();
        using var world = new World();
        var service = new TextLayoutService(world.Text, fonts);
        var layout = service.Layout(world.Text.Create("H"), Style, float.PositiveInfinity);

        var face = fonts.Lato;
        Assert.True(face.TryGetNominalGlyph('H', out var glyph));
        var scale = Size / face.UnitsPerEm;
        var ascent = face.Ascender * scale;
        var descent = Math.Abs(face.Descender) * scale;
        var gap = face.LineGap * scale;
        Assert.Equal(1, layout.Lines.Count);
        Assert.Near(face.GetHorizontalAdvance(glyph) * scale, layout.Width, 1e-3f);
        Assert.Near(ascent + descent + gap, layout.Height, 1e-3f);
        Assert.Near((gap / 2) + ascent, layout.Lines[0].Baseline, 1e-3f);
        Assert.Equal(1, layout.Glyphs.Count);
        Assert.Equal(glyph, layout.Glyphs[0].GlyphId);
        Assert.Near(0f, layout.Glyphs[0].X, 1e-3f);
        Assert.Near(layout.Lines[0].Baseline, layout.Glyphs[0].Y, 1e-3f);
    }

    [Case(Name = "text-layout-wraps-at-spaces-and-hangs-the-trailing-space")]
    public static void Lines_break_at_spaces_so_every_line_fits_and_the_text_is_not_lost()
    {
        var fonts = CaseFonts.Load();
        using var world = new World();
        var service = new TextLayoutService(world.Text, fonts);
        const string Text = "hello world foo";
        var first = service.Layout(world.Text.Create("hello world"), Style, float.PositiveInfinity).Width;

        var wrapped = service.Layout(world.Text.Create(Text), Style, first + 0.5f);
        Assert.Equal(2, wrapped.Lines.Count);
        Assert.Equal("hello world ", Slice(wrapped, 0));
        Assert.Equal("foo", Slice(wrapped, 1));
        Assert.True(wrapped.Lines[0].Width <= first + 0.5f, "The first line fits the constraint.");
        Assert.Equal(Text.Length, wrapped.Lines[1].End);
        Assert.Equal(wrapped.Lines[0].End, wrapped.Lines[1].Start);
        Assert.True(wrapped.Lines[1].Y >= wrapped.Lines[0].Height - 1e-3f, "The second line sits under the first.");

        var narrow = service.Layout(world.Text.Create(Text), Style, 1f);
        Assert.Equal(3, narrow.Lines.Count);
        Assert.Equal(Text, string.Concat(Enumerable.Range(0, 3).Select(i => Slice(narrow, i))));

        var unwrapped = service.Layout(world.Text.Create(Text), Style with { Wrap = TextWrap.None }, 1f);
        Assert.Equal(1, unwrapped.Lines.Count);

        var longWord = service.Layout(world.Text.Create("extraordinarily"), Style, 5f);
        Assert.Equal(1, longWord.Lines.Count);
        Assert.True(longWord.Lines[0].Width > 5f, "A word that cannot be broken overflows rather than vanishing.");
    }

    [Case(Name = "text-layout-hard-breaks-make-lines")]
    public static void Hard_line_breaks_split_paragraphs_and_are_not_drawn()
    {
        var fonts = CaseFonts.Load();
        using var world = new World();
        var service = new TextLayoutService(world.Text, fonts);

        var three = service.Layout(world.Text.Create("ab\ncd\r\nef"), Style, float.PositiveInfinity);
        Assert.Equal(3, three.Lines.Count);
        Assert.Equal("ab", Slice(three, 0));
        Assert.Equal("cd", Slice(three, 1));
        Assert.Equal("ef", Slice(three, 2));
        Assert.Equal(6, three.Glyphs.Count);
        Assert.True(three.Lines[0].EndsWithHardBreak && three.Lines[1].EndsWithHardBreak && !three.Lines[2].EndsWithHardBreak, "Only the last line has no hard break.");
        Assert.Equal(3, three.Lines[1].Start);

        var trailing = service.Layout(world.Text.Create("a\n"), Style, float.PositiveInfinity);
        Assert.Equal(2, trailing.Lines.Count);
        Assert.Equal(0, trailing.Lines[1].GlyphCount);
        Assert.True(trailing.Lines[1].Height > 0, "An empty line still takes the style font's height.");

        var empty = service.Layout(world.Text.Create(string.Empty), Style, float.PositiveInfinity);
        Assert.Equal(1, empty.Lines.Count);
        Assert.Equal(0, empty.Glyphs.Count);
        Assert.Equal(0, empty.GetCaret(0).Offset);
    }

    [Case(Name = "text-layout-aligns-lines-in-the-constraint")]
    public static void Alignment_places_each_line_in_the_width_constraint()
    {
        var fonts = CaseFonts.Load();
        using var world = new World();
        var service = new TextLayoutService(world.Text, fonts);
        var handle = world.Text.Create("ab");
        var natural = service.Layout(handle, Style, float.PositiveInfinity).Width;

        Assert.Near(0f, service.Layout(handle, Style, 500f).Lines[0].X, 1e-3f);
        Assert.Near((500f - natural) / 2, service.Layout(handle, Style with { Align = TextAlign.Center }, 500f).Lines[0].X, 1e-3f);
        Assert.Near(500f - natural, service.Layout(handle, Style with { Align = TextAlign.End }, 500f).Lines[0].X, 1e-3f);
        Assert.Near(500f - natural, service.Layout(handle, Style with { Direction = TextDirection.Rtl }, 500f).Lines[0].X, 1e-3f);
        Assert.Near(0f, service.Layout(handle, Style with { Direction = TextDirection.Rtl, Align = TextAlign.End }, 500f).Lines[0].X, 1e-3f);
    }

    [Case(Name = "text-layout-spans-change-font-size-and-colour")]
    public static void Spans_restyle_their_range_without_kerning_across_the_run_edge()
    {
        var fonts = CaseFonts.Load(withGentium: true);
        using var world = new World();
        var service = new TextLayoutService(world.Text, fonts);
        var spans = new[] { new TextSpan(1, 1, 0xFF0000FF, 80f, 400, 0), new TextSpan(2, 1, 0x00FF00FF, 0f, 400, 2) };
        var layout = service.Layout(world.Text.Create("abc", spans), Style, float.PositiveInfinity);

        Assert.Equal(3, layout.Glyphs.Count);
        Assert.Equal(1UL, layout.Glyphs[0].Font);
        Assert.Equal(Size, layout.Glyphs[0].Size);
        Assert.Equal(0xFFFFFFFFu, layout.Glyphs[0].Color);
        Assert.Equal(80f, layout.Glyphs[1].Size);
        Assert.Equal(0xFF0000FFu, layout.Glyphs[1].Color);
        Assert.Equal(2UL, layout.Glyphs[2].Font);
        Assert.Equal(Size, layout.Glyphs[2].Size);

        var lato = fonts.Lato;
        Assert.True(lato.TryGetNominalGlyph('a', out var a));
        Assert.True(lato.TryGetNominalGlyph('b', out var b));
        Assert.Near(lato.GetHorizontalAdvance(a) * Size / lato.UnitsPerEm, layout.Glyphs[1].X, 1e-3f);
        Assert.Near((lato.GetHorizontalAdvance(a) * Size / lato.UnitsPerEm) + (lato.GetHorizontalAdvance(b) * 80f / lato.UnitsPerEm), layout.Glyphs[2].X, 1e-3f);
        Assert.True(layout.Lines[0].Height > service.Layout(world.Text.Create("a"), Style, float.PositiveInfinity).Lines[0].Height, "The tallest run sets the line height.");
    }

    [Case(Name = "text-layout-caret-stops-follow-grapheme-boundaries")]
    public static void Caret_stops_sit_on_grapheme_boundaries_and_ascend_in_x()
    {
        var fonts = CaseFonts.Load();
        using var world = new World();
        var service = new TextLayoutService(world.Text, fonts);

        const string Plain = "Hello wide world";
        var plain = service.Layout(world.Text.Create(Plain), Style, float.PositiveInfinity);
        Assert.Equal(Plain.Length + 1, plain.CaretStopCount);
        var stops = plain.StopsOfLine(0);
        Assert.Near(0f, stops[0].X, 1e-3f);
        Assert.Near(plain.Width, stops[^1].X, 1e-3f);
        for (var i = 1; i < stops.Count; i++)
        {
            Assert.True(stops[i].X > stops[i - 1].X, "Caret stop " + i + " is right of the one before.");
            Assert.Equal(i, stops[i].Offset);
        }

        // 'e' followed by a combining acute is one grapheme: there is no stop between them.
        var combined = service.Layout(world.Text.Create("éx"), Style, float.PositiveInfinity);
        Assert.SequenceEqual([0, 2, 3], combined.StopsOfLine(0).Select(s => s.Offset));
        Assert.Equal(0, combined.GetCaret(1).Offset);
    }

    [Case(Name = "text-layout-hit-test-inverts-the-caret")]
    public static void Hit_testing_a_caret_position_returns_that_caret()
    {
        var fonts = CaseFonts.Load();
        using var world = new World();
        var service = new TextLayoutService(world.Text, fonts);
        var layout = service.Layout(world.Text.Create("Hello wide world and more"), Style, 300f);
        Assert.True(layout.Lines.Count > 1, "The text is meant to wrap.");

        for (var line = 0; line < layout.Lines.Count; line++)
        {
            var box = layout.Lines[line];
            var stops = layout.StopsOfLine(line);
            foreach (var stop in stops)
            {
                var hit = layout.HitTest(stop.X, box.Y + (box.Height / 2));
                Assert.Equal(line, hit.Line);
                Assert.Equal(stop.X, hit.X);
            }

            for (var i = 1; i < stops.Count; i++)
            {
                var near = layout.HitTest(stops[i].X - (0.25f * (stops[i].X - stops[i - 1].X)), box.Y + 1);
                Assert.Equal(stops[i].Offset, near.Offset);
                var nearLeft = layout.HitTest(stops[i - 1].X + (0.25f * (stops[i].X - stops[i - 1].X)), box.Y + 1);
                Assert.Equal(stops[i - 1].Offset, nearLeft.Offset);
            }
        }

        Assert.Equal(0, layout.HitTest(-50f, -50f).Offset);
        Assert.Equal(layout.Text.Length, layout.HitTest(5000f, 5000f).Offset);
    }

    [Case(Name = "text-layout-wrap-boundary-has-two-carets-by-affinity")]
    public static void An_offset_at_a_wrap_has_an_upstream_and_a_downstream_caret()
    {
        var fonts = CaseFonts.Load();
        using var world = new World();
        var service = new TextLayoutService(world.Text, fonts);
        var first = service.Layout(world.Text.Create("hello world"), Style, float.PositiveInfinity).Width;
        var layout = service.Layout(world.Text.Create("hello world foo"), Style, first + 0.5f);

        var up = layout.GetCaret(12, CaretAffinity.Upstream);
        var down = layout.GetCaret(12, CaretAffinity.Downstream);
        Assert.Equal(0, up.Line);
        Assert.Equal(1, down.Line);
        Assert.Near(0f, down.X, 1e-3f);
        Assert.True(up.X > first, "The upstream caret is after the hanging space.");
        Assert.Equal(12, up.Offset);
        Assert.Equal(12, down.Offset);

        // A hard break has no such pair: the end of one line and the start of the next differ by the break character.
        var hard = service.Layout(world.Text.Create("ab\ncd"), Style, float.PositiveInfinity);
        Assert.Equal(0, hard.GetCaret(2).Line);
        Assert.Equal(1, hard.GetCaret(3).Line);
        Assert.Equal(2, hard.Lines[0].End);
        Assert.Equal(3, hard.Lines[1].Start);
        Assert.Equal(hard.GetCaret(2).X, hard.LineEnd(0).X);
        Assert.Equal(hard.GetCaret(3).X, hard.LineStart(1).X);
    }

    [Case(Name = "text-layout-selection-rectangles-cover-the-range")]
    public static void Selection_rectangles_run_from_caret_to_caret_on_each_line()
    {
        var fonts = CaseFonts.Load();
        using var world = new World();
        var service = new TextLayoutService(world.Text, fonts);
        var first = service.Layout(world.Text.Create("hello world"), Style, float.PositiveInfinity).Width;
        var layout = service.Layout(world.Text.Create("hello world foo"), Style, first + 0.5f);

        var rects = layout.SelectionRectangles(2, 14);
        Assert.Equal(2, rects.Count);
        Assert.Near(layout.GetCaret(2).X, rects[0].X, 1e-3f);
        Assert.Near(layout.LineEnd(0).X, rects[0].X + rects[0].Width, 1e-3f);
        Assert.Near(0f, rects[1].X, 1e-3f);
        Assert.Near(layout.GetCaret(14).X, rects[1].Width, 1e-3f);
        Assert.Near(layout.Lines[0].Y, rects[0].Y, 1e-3f);
        Assert.Near(layout.Lines[1].Y, rects[1].Y, 1e-3f);
        Assert.Near(layout.Lines[0].Height, rects[0].Height, 1e-3f);

        Assert.SequenceEqual(rects.Select(r => r.X), layout.SelectionRectangles(14, 2).Select(r => r.X));
        Assert.Equal(0, layout.SelectionRectangles(5, 5).Count);
        var whole = layout.SelectionRectangles(0, layout.Text.Length);
        Assert.Equal(2, whole.Count);
        Assert.Near(0f, whole[0].X, 1e-3f);
    }

    [Case(Name = "text-layout-service-evicts-the-least-recently-used")]
    public static void The_cache_answers_repeats_and_evicts_the_least_recently_used_layout()
    {
        var fonts = CaseFonts.Load();
        using var world = new World();
        var service = new TextLayoutService(world.Text, fonts, capacity: 2);
        var a = world.Text.Create("alpha");
        var b = world.Text.Create("beta");
        var c = world.Text.Create("gamma");
        var inf = float.PositiveInfinity;

        var first = service.Layout(a, Style, inf);
        service.Layout(b, Style, inf);
        Assert.True(ReferenceEquals(first, service.Layout(a, Style, inf)), "A repeat request returns the cached layout.");
        service.Layout(c, Style, inf);
        Assert.Equal(2, service.Count);
        Assert.Equal((1, 3), (service.Hits, service.Misses));
        service.Layout(a, Style, inf);
        Assert.Equal((2, 3), (service.Hits, service.Misses));
        service.Layout(b, Style, inf);
        Assert.Equal((2, 4), (service.Hits, service.Misses));

        service.Layout(a, Style, 100f);
        Assert.Equal((2, 5), (service.Hits, service.Misses));
        service.Layout(a, Style with { Size = 41f }, 100f);
        Assert.Equal((2, 6), (service.Hits, service.Misses));

        var big = new TextLayoutService(world.Text, fonts, capacity: 8);
        big.Layout(a, Style, inf);
        big.NotifyLocaleChanged();
        Assert.Equal(0, big.Count);
        big.Layout(a, Style, inf);
        Assert.Equal((0, 2), (big.Hits, big.Misses));
    }

    [Case(Name = "text-layout-service-matches-the-reference-model")]
    public static void A_random_sequence_of_requests_edits_and_invalidations_always_agrees_with_an_uncached_layout()
    {
        var fonts = CaseFonts.Load();
        string[] texts = ["hello world", "The quick brown fox jumps", "a\nb c", "", "wide  spaces here", "é accent"];
        TextStyle[] styles = [Style, Style with { Size = 22f }, Style with { Align = TextAlign.Center }, Style with { Wrap = TextWrap.None }];
        float[] widths = [float.PositiveInfinity, 120f, 300f];

        foreach (var capacity in new[] { 3, 7, 64 })
        {
            using var world = new World();
            var service = new TextLayoutService(world.Text, fonts, capacity);
            var random = new Prng((ulong)capacity);
            var slotText = new string[4];
            var handles = new TextHandle[4];
            for (var i = 0; i < handles.Length; i++)
            {
                slotText[i] = texts[i];
                handles[i] = world.Text.Create(slotText[i]);
            }

            // The model: keys in recency order, newest first, with the locale generation they were made under.
            var model = new List<(ulong Handle, int Style, int Width, int Locale)>();
            var locale = 0;
            var hits = 0;
            var misses = 0;
            var layouts = 0;
            for (var step = 0; step < 1500; step++)
            {
                var op = random.Next(20);
                if (op < 13)
                {
                    var slot = Skewed(random, handles.Length);
                    var styleIndex = Skewed(random, styles.Length);
                    var widthIndex = Skewed(random, widths.Length);
                    var key = (handles[slot].Value, styleIndex, widthIndex, locale);
                    var at = model.IndexOf(key);
                    if (at >= 0)
                    {
                        hits++;
                        model.RemoveAt(at);
                    }
                    else
                    {
                        misses++;
                    }

                    model.Insert(0, key);
                    if (model.Count > capacity)
                    {
                        model.RemoveAt(model.Count - 1);
                    }

                    var cached = service.Layout(handles[slot], styles[styleIndex], widths[widthIndex]);
                    var reference = service.LayoutUncached(handles[slot], styles[styleIndex], widths[widthIndex]);
                    AssertSame(reference, cached, "step " + step);
                    Assert.Equal(slotText[slot], cached.Text);
                    layouts++;
                }
                else if (op < 15)
                {
                    // An edit makes a new value with a new handle; the old handle is still valid until a sweep and its layouts stay cached.
                    var slot = random.Next(handles.Length);
                    slotText[slot] = texts[random.Next(texts.Length)] + (random.Next(2) == 0 ? "!" : " more");
                    handles[slot] = world.Text.Create(slotText[slot]);
                }
                else if (op < 17)
                {
                    var slot = random.Next(handles.Length);
                    service.Invalidate(handles[slot]);
                    model.RemoveAll(k => k.Handle == handles[slot].Value);
                }
                else if (op < 18)
                {
                    service.NotifyLocaleChanged();
                    model.Clear();
                    locale++;
                }
                else if (op < 19)
                {
                    // The World frees every handle that no Component holds, and the service drops what it cached for them.
                    world.SweepText();
                    for (var i = 0; i < handles.Length; i++)
                    {
                        slotText[i] = texts[random.Next(texts.Length)];
                        handles[i] = world.Text.Create(slotText[i]);
                    }

                    service.Sweep();
                    model.RemoveAll(k => !world.Text.IsValid(new TextHandle(k.Handle)));
                }
                else
                {
                    service.Sweep();
                    model.RemoveAll(k => !world.Text.IsValid(new TextHandle(k.Handle)));
                }

                Assert.Equal(model.Count, service.Count);
                Assert.Equal(hits, service.Hits);
                Assert.Equal(misses, service.Misses);
            }

            Assert.True(layouts > 500 && hits > 40 && misses > 40, "The workload is meant to exercise hits and misses (capacity " + capacity + ": hits " + hits + ", misses " + misses + ").");
        }
    }

    // The lower indexes are asked for more often, so even a small cache sees repeats.
    private static int Skewed(Prng random, int bound) => Math.Min(random.Next(bound), random.Next(bound));

    private static string Slice(TextLayout layout, int line) => layout.Text.Substring(layout.Lines[line].Start, layout.Lines[line].End - layout.Lines[line].Start);

    private static void AssertSame(TextLayout expected, TextLayout actual, string where)
    {
        Assert.Equal(expected.Text, actual.Text, where);
        Assert.True(expected.Style == actual.Style && expected.Constraint.Equals(actual.Constraint), where + ": the cached layout is for another request.");
        Assert.True(expected.Lines.SequenceEqual(actual.Lines), where + ": the lines differ.");
        Assert.True(expected.Glyphs.SequenceEqual(actual.Glyphs), where + ": the glyphs differ.");
        Assert.Equal(expected.Width, actual.Width, where);
        Assert.Equal(expected.Height, actual.Height, where);
        for (var i = 0; i < expected.Lines.Count; i++)
        {
            Assert.True(expected.StopsOfLine(i).SequenceEqual(actual.StopsOfLine(i)), where + ": the caret stops of line " + i + " differ.");
        }
    }
}
