using DotNetGE.Ecs;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Text.Editing.Cases;

/// <summary>Known answers of the edit model (ADR 0026) that the Chromium differential does not cover: word movement and word delete, whole-grapheme delete, span rules and hard breaks.</summary>
public static class EditModelCases
{
    private const uint Red = 0xFF0000FF;

    private static TextSpan Bold(int start, int length) => new(start, length, Red, 0f, 700, 0UL);

    private static TextSpan Link(int start, int length) => new(start, length, 0, 0f, 0, 0UL, TextSpanStyle.None, 0f, 0UL, 0UL, TextSpan.TagId("quest-1"));

    private static (string Text, TextSpan[] Spans) Type(TextValue value, int caret, string typed)
    {
        var result = TextEditing.Apply(value, TextEditing.Insert(value.Text, EditSelection.Caret(caret), typed));
        return (result.Text, result.Spans.ToArray());
    }

    [Case(Name = "text-edit-word-boundaries")]
    public static void Word_movement_skips_the_rest_of_a_word_and_the_spaces_after_it()
    {
        const string Text = "hello world  foo, bar";
        Assert.Equal(6, TextEditing.NextWord(Text, 0));
        Assert.Equal(6, TextEditing.NextWord(Text, 3));
        Assert.Equal(13, TextEditing.NextWord(Text, 6));
        Assert.Equal(16, TextEditing.NextWord(Text, 13));
        Assert.Equal(18, TextEditing.NextWord(Text, 17));
        Assert.Equal(21, TextEditing.NextWord(Text, 18));
        Assert.Equal(21, TextEditing.NextWord(Text, 21));
        Assert.Equal(13, TextEditing.PreviousWord(Text, 16));
        Assert.Equal(6, TextEditing.PreviousWord(Text, 13));
        Assert.Equal(6, TextEditing.PreviousWord(Text, 11));
        Assert.Equal(0, TextEditing.PreviousWord(Text, 6));
        Assert.Equal(0, TextEditing.PreviousWord(Text, 0));
    }

    [Case(Name = "text-edit-word-movement-stops-at-line-breaks")]
    public static void Word_movement_does_not_skip_a_line_break()
    {
        const string Text = "one  \ntwo";
        Assert.Equal(5, TextEditing.NextWord(Text, 0));
        Assert.Equal(6, TextEditing.NextWord(Text, 5));
        Assert.Equal(6, TextEditing.PreviousWord(Text, 9));
        Assert.Equal(5, TextEditing.PreviousWord(Text, 6));
        Assert.Equal(0, TextEditing.PreviousWord(Text, 5));
    }

    [Case(Name = "text-edit-word-delete")]
    public static void Word_delete_removes_from_the_caret_to_the_word_boundary()
    {
        const string Text = "hello world";
        Assert.Equal(new Replacement(6, 5, string.Empty), TextEditing.Backspace(Text, EditSelection.Caret(11), byWord: true));
        Assert.Equal(new Replacement(0, 6, string.Empty), TextEditing.Delete(Text, EditSelection.Caret(0), byWord: true));
        Assert.Equal(new Replacement(0, 5, string.Empty), TextEditing.Backspace(Text, EditSelection.Caret(5), byWord: true));
        Assert.Null(TextEditing.Backspace(Text, EditSelection.Caret(0), byWord: true));
        Assert.Null(TextEditing.Delete(Text, EditSelection.Caret(11), byWord: true));

        // A selection is removed whole, whatever the word flag.
        Assert.Equal(new Replacement(2, 6, string.Empty), TextEditing.Backspace(Text, EditSelection.Range(8, 2), byWord: true));
    }

    [Case(Name = "text-edit-delete-whole-graphemes")]
    public static void Backspace_and_delete_remove_whole_grapheme_clusters()
    {
        const string Family = "\U0001F468\u200d\U0001F469\u200d\U0001F467";
        var text = "a" + Family + "b";
        Assert.Equal(new Replacement(1, Family.Length, string.Empty), TextEditing.Backspace(text, EditSelection.Caret(1 + Family.Length)));
        Assert.Equal(new Replacement(1, Family.Length, string.Empty), TextEditing.Delete(text, EditSelection.Caret(1)));
        Assert.Equal(new Replacement(0, 1, string.Empty), TextEditing.Backspace(text, EditSelection.Caret(1)));

        // A Backspace after "e" and a combining acute removes both as one cluster (ADR 0026 over Chromium's one code point).
        Assert.Equal(new Replacement(0, 2, string.Empty), TextEditing.Backspace("e\u0301", EditSelection.Caret(2)));

        // A CRLF pair is one cluster.
        Assert.Equal(new Replacement(1, 2, string.Empty), TextEditing.Backspace("a\r\nb", EditSelection.Caret(3)));
    }

    [Case(Name = "text-edit-insert-replaces-the-selection")]
    public static void Typing_replaces_the_selection_whichever_way_it_runs()
    {
        Assert.Equal(new Replacement(2, 3, "X"), TextEditing.Insert("abcdefg", EditSelection.Range(5, 2), "X"));
        Assert.Equal(new Replacement(2, 3, "X"), TextEditing.Insert("abcdefg", EditSelection.Range(2, 5), "X"));
        Assert.Equal(new Replacement(3, 0, "XY"), TextEditing.Insert("abcdefg", EditSelection.Caret(3), "XY"));
        Assert.Equal(5, TextEditing.After(new Replacement(3, 0, "XY")).Focus);
    }

    [Case(Name = "text-edit-spans-inheritance")]
    public static void Inserted_text_inherits_the_span_of_the_grapheme_before_the_caret()
    {
        var value = new TextValue("hello world", [Bold(0, 5)]);

        // At the end of the span and inside it, the span grows.
        var (_, atEnd) = Type(value, 5, "XY");
        Assert.True(atEnd.Length == 1 && atEnd[0] == Bold(0, 7), "growth at the end");
        var (_, inside) = Type(value, 2, "XY");
        Assert.True(inside.Length == 1 && inside[0] == Bold(0, 7), "growth inside");

        // At the start of the text the first grapheme's attributes apply.
        var (_, atStart) = Type(value, 0, "XY");
        Assert.True(atStart.Length == 1 && atStart[0] == Bold(0, 7), "growth at the start of the text");

        // After the space that follows the span there is nothing to inherit, and a span after the caret shifts.
        var second = new TextValue("hello world", [Bold(6, 5)]);
        var (_, plain) = Type(second, 6, "XY");
        Assert.True(plain.Length == 1 && plain[0] == Bold(8, 5), "a span starting at the caret is not extended backwards");
        var (_, tail) = Type(second, 11, "XY");
        Assert.True(tail.Length == 1 && tail[0] == Bold(6, 7), "growth at the end of the text");
    }

    [Case(Name = "text-edit-spans-link-edges")]
    public static void A_link_tag_grows_only_when_text_is_typed_inside_it()
    {
        var value = new TextValue("see quest now", [Link(4, 5)]);
        var (_, before) = Type(value, 4, "XY");
        Assert.True(before.Length == 1 && before[0] == Link(6, 5), "no growth at the start edge");
        var (_, after) = Type(value, 9, "XY");
        Assert.True(after.Length == 1 && after[0] == Link(4, 5), "no growth at the end edge");
        var (_, inside) = Type(value, 6, "XY");
        Assert.True(inside.Length == 1 && inside[0] == Link(4, 7), "growth inside");
    }

    [Case(Name = "text-edit-spans-deletion")]
    public static void Deleting_text_shrinks_spans_and_drops_the_emptied_ones()
    {
        var value = new TextValue("0123456789", [Bold(2, 4), Bold(7, 2)]);

        // A cut across the end of one span and a whole second span.
        var cut = TextEditing.Apply(value, new Replacement(4, 6, string.Empty));
        Assert.Equal("0123", cut.Text);
        Assert.True(cut.Spans.Length == 1 && cut.Spans[0] == Bold(2, 2), "the first span shrinks and the second vanishes");

        // A cut before both moves them.
        var head = TextEditing.Apply(value, new Replacement(0, 2, string.Empty));
        Assert.True(head.Spans.Length == 2 && head.Spans[0] == Bold(0, 4) && head.Spans[1] == Bold(5, 2), "spans after the cut move");

        // A replacement over a selection removes first, then inserts at its start.
        var replaced = TextEditing.Apply(value, new Replacement(3, 2, "Z"));
        Assert.Equal("012Z56789", replaced.Text);
        Assert.True(replaced.Spans[0] == Bold(2, 3), "the span keeps the typed character");
    }

    [Case(Name = "text-edit-hard-break-movement")]
    public static void Line_and_text_moves_follow_hard_breaks()
    {
        var layout = EditFonts.Load().Layout("ab\ncd\n\nef", 600f);

        // Down keeps x across lines, and goes to the end of the text from the last line.
        var s = TextEditing.Move(layout, EditSelection.Caret(1), EditMove.Down, false);
        Assert.Equal(4, s.Focus);
        s = TextEditing.Move(layout, s, EditMove.Down, false);
        Assert.Equal(6, s.Focus);
        s = TextEditing.Move(layout, s, EditMove.Down, false);
        Assert.Equal(8, s.Focus);
        s = TextEditing.Move(layout, s, EditMove.Down, false);
        Assert.Equal(9, s.Focus);

        // Up from the first line goes to the start of the text.
        Assert.Equal(0, TextEditing.Move(layout, EditSelection.Caret(2), EditMove.Up, false).Focus);

        // Home and End go by line.
        Assert.Equal(3, TextEditing.Move(layout, EditSelection.Caret(4), EditMove.LineStart, false).Focus);
        Assert.Equal(5, TextEditing.Move(layout, EditSelection.Caret(3), EditMove.LineEnd, false).Focus);
        Assert.Equal(6, TextEditing.Move(layout, EditSelection.Caret(6), EditMove.LineEnd, false).Focus);
        Assert.Equal(0, TextEditing.Move(layout, EditSelection.Caret(8), EditMove.TextStart, false).Focus);
        Assert.Equal(9, TextEditing.Move(layout, EditSelection.Caret(0), EditMove.TextEnd, false).Focus);
    }

    [Case(Name = "text-edit-selection-moves")]
    public static void Extending_keeps_the_anchor_and_collapsing_goes_to_the_edge()
    {
        var layout = EditFonts.Load().Layout("hello world", 600f);
        var s = TextEditing.Move(layout, EditSelection.Caret(5), EditMove.Right, true);
        s = TextEditing.Move(layout, s, EditMove.Right, true);
        Assert.Equal(5, s.Anchor);
        Assert.Equal(7, s.Focus);
        s = TextEditing.Move(layout, s, EditMove.Left, true);
        Assert.Equal(6, s.Focus);

        // Left collapses to the start and Right to the end of a selection.
        var range = EditSelection.Range(3, 8);
        Assert.Equal(3, TextEditing.Move(layout, range, EditMove.Left, false).Focus);
        Assert.Equal(8, TextEditing.Move(layout, range, EditMove.Right, false).Focus);

        // Word moves.
        Assert.Equal(6, TextEditing.Move(layout, EditSelection.Caret(0), EditMove.WordRight, false).Focus);
        Assert.Equal(0, TextEditing.Move(layout, EditSelection.Caret(6), EditMove.WordLeft, false).Focus);
        var extended = TextEditing.Move(layout, EditSelection.Caret(2), EditMove.WordRight, true);
        Assert.Equal(2, extended.Anchor);
        Assert.Equal(6, extended.Focus);

        var all = TextEditing.SelectAll("hello world");
        Assert.Equal(0, all.Anchor);
        Assert.Equal(11, all.Focus);
    }
}
