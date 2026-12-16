using System;
using System.Collections.Generic;
using DotNetGE.Ecs;
using DotNetGE.Text.Layout;
using DotNetGE.Text.Unicode;

namespace DotNetGE.Text.Editing;

/// <summary>
/// The pure text edit model of ADR 0026: caret movement and selection over a <see cref="TextLayout"/>, the range a Backspace or a Delete removes, and
/// how an edit changes a <see cref="TextValue"/> and its spans. It holds no state: a caller (the GUI) keeps the <see cref="EditSelection"/> and the
/// <see cref="TextEditHistory"/> and asks for the next ones.
/// </summary>
/// <remarks>
/// Left and Right move by grapheme cluster over the layout's left-to-right runs (the layout shapes no right-to-left text yet, so there is no visual
/// reordering to follow); Backspace and Delete remove whole grapheme clusters in logical order; word movement and word delete use the UAX #29 word
/// boundaries and skip the spaces after a word; Home and End go to the visual line edge; Up and Down move by visual line keeping the x that the run of
/// vertical moves started at, and go to the start or end of the text from the first or last line.
/// </remarks>
internal static class TextEditing
{
    /// <summary>Selects all of a text: the anchor at the start and the focus at the end.</summary>
    public static EditSelection SelectAll(string text) => EditSelection.Range(0, text.Length, CaretAffinity.Downstream);

    /// <summary>The selection after a movement. With <paramref name="extend"/> the anchor stays and the focus moves; without it a selection collapses.</summary>
    public static EditSelection Move(TextLayout layout, EditSelection selection, EditMove move, bool extend)
    {
        ArgumentNullException.ThrowIfNull(layout);
        var text = layout.Text;
        selection = selection.Clamp(text.Length);
        var focus = selection.Focus;
        var affinity = selection.Affinity;
        var goal = EditSelection.NoGoal;

        switch (move)
        {
            case EditMove.Left when !extend && !selection.IsCollapsed:
            case EditMove.Right when !extend && !selection.IsCollapsed:
                // A selection collapses to its start (Left) or end (Right); the end that was the focus keeps its affinity.
                focus = move == EditMove.Left ? selection.Start : selection.End;
                affinity = focus == selection.Focus ? selection.Affinity : CaretAffinity.Downstream;
                break;
            case EditMove.Left:
                focus = PreviousGrapheme(text, focus);
                affinity = CaretAffinity.Upstream;
                break;
            case EditMove.Right:
                focus = NextGrapheme(text, focus);
                affinity = CaretAffinity.Upstream;
                break;
            case EditMove.LineStart:
            {
                var stop = layout.LineStart(layout.GetCaret(focus, affinity).Line);
                (focus, affinity) = (stop.Offset, stop.Affinity);
                break;
            }

            case EditMove.LineEnd:
            {
                var stop = layout.LineEnd(layout.GetCaret(focus, affinity).Line);
                (focus, affinity) = (stop.Offset, stop.Affinity);
                break;
            }

            case EditMove.Up:
            case EditMove.Down:
                (focus, affinity, goal) = MoveVertically(layout, selection, move == EditMove.Down);
                break;
            case EditMove.TextStart:
                (focus, affinity) = (0, CaretAffinity.Downstream);
                break;
            case EditMove.TextEnd:
                (focus, affinity) = (text.Length, CaretAffinity.Downstream);
                break;
            case EditMove.WordLeft:
                focus = PreviousWord(text, focus);
                affinity = CaretAffinity.Downstream;
                break;
            case EditMove.WordRight:
                focus = NextWord(text, focus);
                affinity = CaretAffinity.Downstream;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(move));
        }

        var anchor = extend ? selection.Anchor : focus;

        // A move that changes nothing (End at the end of a line) does not end a run of vertical moves, as in browsers.
        if (move is not (EditMove.Up or EditMove.Down) && anchor == selection.Anchor && focus == selection.Focus)
        {
            goal = selection.GoalX;
        }

        return new EditSelection(anchor, focus, affinity, goal);
    }

    private static (int Focus, CaretAffinity Affinity, float Goal) MoveVertically(TextLayout layout, EditSelection selection, bool down)
    {
        var caret = layout.GetCaret(selection.Focus, selection.Affinity);

        // The remembered x is a whole pixel, as browsers keep it: their caret rectangles are pixel snapped, and a goal within a pixel of the midpoint of two stops picks the left one.
        var goal = selection.HasGoal ? selection.GoalX : MathF.Floor(caret.X);
        var line = caret.Line + (down ? 1 : -1);
        if (line < 0)
        {
            return (0, CaretAffinity.Downstream, goal);
        }

        if (line >= layout.Lines.Count)
        {
            return (layout.Text.Length, CaretAffinity.Downstream, goal);
        }

        var stops = layout.StopsOfLine(line);
        var best = (Offset: stops[0].Offset, X: stops[0].X, Affinity: stops[0].Affinity);
        var bestDistance = Math.Abs(best.X - goal);
        bool[]? graphemes = null;
        for (var i = 0; i < stops.Count; i++)
        {
            if (i > 0)
            {
                // A ligature the font has no caret positions for hides grapheme boundaries between two stops: they are positions the caret can reach (Left and Right stop on them), placed by equal division.
                var previous = stops[i - 1];
                if (stops[i].Offset - previous.Offset > 1)
                {
                    graphemes ??= GraphemeBoundaryFlags(layout.Text);
                    var inside = new List<int>();
                    for (var offset = previous.Offset + 1; offset < stops[i].Offset; offset++)
                    {
                        if (graphemes[offset])
                        {
                            inside.Add(offset);
                        }
                    }

                    for (var k = 0; k < inside.Count; k++)
                    {
                        var x = previous.X + ((stops[i].X - previous.X) * (k + 1) / (inside.Count + 1));
                        var distance = Math.Abs(x - goal);
                        if (distance < bestDistance)
                        {
                            best = (inside[k], x, CaretAffinity.Downstream);
                            bestDistance = distance;
                        }
                    }
                }

                var stopDistance = Math.Abs(stops[i].X - goal);
                if (stopDistance < bestDistance)
                {
                    best = (stops[i].Offset, stops[i].X, stops[i].Affinity);
                    bestDistance = stopDistance;
                }
            }
        }

        return (best.Offset, best.Affinity, goal);
    }

    private static bool[] GraphemeBoundaryFlags(string text)
    {
        var boundaries = new bool[text.Length + 1];
        Segmentation.GraphemeBoundaries(text, boundaries);
        return boundaries;
    }

    /// <summary>The range a Backspace removes (the selection, or the grapheme cluster or word before the caret), or null when there is nothing to remove.</summary>
    public static Replacement? Backspace(string text, EditSelection selection, bool byWord = false)
    {
        selection = selection.Clamp(text.Length);
        if (!selection.IsCollapsed)
        {
            return new Replacement(selection.Start, selection.End - selection.Start, string.Empty);
        }

        var caret = selection.Focus;
        if (caret == 0)
        {
            return null;
        }

        var start = byWord ? PreviousWord(text, caret) : PreviousGrapheme(text, caret);
        return new Replacement(start, caret - start, string.Empty);
    }

    /// <summary>The range a Delete removes (the selection, or the grapheme cluster or word after the caret), or null when there is nothing to remove.</summary>
    public static Replacement? Delete(string text, EditSelection selection, bool byWord = false)
    {
        selection = selection.Clamp(text.Length);
        if (!selection.IsCollapsed)
        {
            return new Replacement(selection.Start, selection.End - selection.Start, string.Empty);
        }

        var caret = selection.Focus;
        if (caret >= text.Length)
        {
            return null;
        }

        var end = byWord ? NextWord(text, caret) : NextGrapheme(text, caret);
        return new Replacement(caret, end - caret, string.Empty);
    }

    /// <summary>The change that types <paramref name="typed"/> over the selection (or at the caret).</summary>
    public static Replacement Insert(string text, EditSelection selection, string typed)
    {
        ArgumentNullException.ThrowIfNull(typed);
        selection = selection.Clamp(text.Length);
        return new Replacement(selection.Start, selection.End - selection.Start, typed);
    }

    /// <summary>The selection after a change: a caret just after the inserted text.</summary>
    public static EditSelection After(Replacement change) => EditSelection.Caret(change.CaretAfter);

    /// <summary>The offset of the grapheme boundary before <paramref name="offset"/> (0 at the start).</summary>
    public static int PreviousGrapheme(string text, int offset)
    {
        if (offset <= 0 || text.Length == 0)
        {
            return 0;
        }

        var boundaries = new bool[text.Length + 1];
        Segmentation.GraphemeBoundaries(text, boundaries);
        for (var i = Math.Min(offset, text.Length) - 1; i > 0; i--)
        {
            if (boundaries[i])
            {
                return i;
            }
        }

        return 0;
    }

    /// <summary>The offset of the grapheme boundary after <paramref name="offset"/> (the length at the end).</summary>
    public static int NextGrapheme(string text, int offset)
    {
        if (offset >= text.Length)
        {
            return text.Length;
        }

        var boundaries = new bool[text.Length + 1];
        Segmentation.GraphemeBoundaries(text, boundaries);
        for (var i = Math.Max(offset, 0) + 1; i < text.Length; i++)
        {
            if (boundaries[i])
            {
                return i;
            }
        }

        return text.Length;
    }

    /// <summary>The offset Ctrl+Left goes to: the start of the word before <paramref name="offset"/>, after skipping any spaces just before it.</summary>
    public static int PreviousWord(string text, int offset)
    {
        if (offset <= 0 || text.Length == 0)
        {
            return 0;
        }

        var boundaries = new bool[text.Length + 1];
        Segmentation.WordBoundaries(text, boundaries);
        var position = Math.Min(offset, text.Length);
        while (position > 0)
        {
            var previous = PreviousBoundary(boundaries, position);
            var skippable = IsSkippable(text, previous, position);
            position = previous;
            if (!skippable)
            {
                break;
            }
        }

        return position;
    }

    /// <summary>The offset Ctrl+Right goes to: the start of the next word, after the rest of the current one and the spaces that follow it.</summary>
    public static int NextWord(string text, int offset)
    {
        if (offset >= text.Length)
        {
            return text.Length;
        }

        var boundaries = new bool[text.Length + 1];
        Segmentation.WordBoundaries(text, boundaries);
        var position = NextBoundary(boundaries, Math.Max(offset, 0), text.Length);
        while (position < text.Length)
        {
            var next = NextBoundary(boundaries, position, text.Length);
            if (!IsSkippable(text, position, next))
            {
                break;
            }

            position = next;
        }

        return position;
    }

    private static int PreviousBoundary(bool[] boundaries, int position)
    {
        for (var i = position - 1; i > 0; i--)
        {
            if (boundaries[i])
            {
                return i;
            }
        }

        return 0;
    }

    private static int NextBoundary(bool[] boundaries, int position, int length)
    {
        for (var i = position + 1; i < length; i++)
        {
            if (boundaries[i])
            {
                return i;
            }
        }

        return length;
    }

    // A word segment that Ctrl+arrow and word delete pass over: spaces and tabs, but not a line break.
    private static bool IsSkippable(string text, int start, int end)
    {
        for (var i = start; i < end; i++)
        {
            var c = text[i];
            if (!char.IsWhiteSpace(c) || c is '\n' or '\r' or '\u000B' or '\u000C' or '\u0085' or '\u2028' or '\u2029')
            {
                return false;
            }
        }

        return end > start;
    }

    /// <summary>
    /// The value after a change, with its spans following ADR 0026: spans after the change move, spans it cuts shrink and vanish when emptied, and inserted
    /// text takes the span attributes of the grapheme before the caret (the grapheme after it at the start of the text), except a link tag, which grows
    /// only when text is typed inside the link and never at its edges.
    /// </summary>
    public static TextValue Apply(TextValue value, Replacement change)
    {
        ArgumentNullException.ThrowIfNull(value);
        var text = value.Text;
        if (change.Start < 0 || change.Length < 0 || change.Start > text.Length - change.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(change));
        }

        var spans = new List<TextSpan>(value.Spans.Length);
        foreach (var span in value.Spans)
        {
            spans.Add(span);
        }

        if (change.Length > 0)
        {
            RemoveFromSpans(spans, change.Start, change.Length);
        }

        if (change.Text.Length > 0)
        {
            InsertIntoSpans(spans, change.Start, change.Text.Length);
        }

        return new TextValue(string.Concat(text.AsSpan(0, change.Start), change.Text, text.AsSpan(change.Start + change.Length)), spans.ToArray());
    }

    private static void RemoveFromSpans(List<TextSpan> spans, int start, int length)
    {
        var end = start + length;
        for (var i = spans.Count - 1; i >= 0; i--)
        {
            var span = spans[i];
            var from = Cut(span.Start, start, end);
            var to = Cut(span.Start + span.Length, start, end);
            if (span.Length > 0 && to == from)
            {
                spans.RemoveAt(i);
            }
            else
            {
                spans[i] = Resize(span, from, to - from);
            }
        }

        static int Cut(int position, int start, int end) => position <= start ? position : position >= end ? position - (end - start) : start;
    }

    private static void InsertIntoSpans(List<TextSpan> spans, int at, int count)
    {
        for (var i = 0; i < spans.Count; i++)
        {
            var span = spans[i];
            var start = span.Start;
            var end = span.Start + span.Length;
            if (start < at && at < end)
            {
                spans[i] = Resize(span, start, span.Length + count);
            }
            else if (span.Length > 0 && span.Link == 0 && ((end == at && start < at) || (start == 0 && at == 0)))
            {
                spans[i] = Resize(span, start, span.Length + count);
            }
            else if (start >= at)
            {
                spans[i] = Resize(span, start + count, span.Length);
            }
        }
    }

    private static TextSpan Resize(TextSpan span, int start, int length) =>
        new(start, length, span.Color, span.Size, span.Weight, span.Font, span.Style, span.SizeMultiplier, span.Language, span.Image, span.Link);
}
