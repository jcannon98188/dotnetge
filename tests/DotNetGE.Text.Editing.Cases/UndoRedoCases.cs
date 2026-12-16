using System;
using System.Collections.Generic;
using System.Globalization;
using DotNetGE.Ecs;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Text.Editing.Cases;

/// <summary>
/// Undo and redo of the edit model (ADR 0026) under random edit sequences, against a naive reference: a stack of whole (value, selection) snapshots
/// that follows the written coalescing rules, and the known answers of the rules themselves (typing and delete runs, pauses, run ends, paste and cut,
/// the caps, redo cleared by a new edit).
/// </summary>
public static class UndoRedoCases
{
    private sealed record Snapshot(TextValue Value, EditSelection Selection);

    private sealed record RefEntry(EditKind Kind, Snapshot Before, Snapshot After, long LastTicks);

    /// <summary>The reference: every entry keeps whole snapshots, and a run is open until an undo, a redo or an explicit end.</summary>
    private sealed class Reference(int maxEntries, TimeSpan pause)
    {
        public readonly List<RefEntry> Undo = [];
        public readonly Stack<RefEntry> Redo = new();
        private bool _open;

        public void Record(EditKind kind, Snapshot before, Snapshot after, TimeSpan now)
        {
            Redo.Clear();
            var top = Undo.Count > 0 ? Undo[^1] : null;
            if (_open && top is not null && kind is EditKind.Typing or EditKind.Delete && top.Kind == kind && now.Ticks - top.LastTicks <= pause.Ticks
                && top.After.Selection.SameRange(before.Selection) && top.After.Value.Equals(before.Value))
            {
                Undo[^1] = top with { After = after, LastTicks = now.Ticks };
            }
            else
            {
                Undo.Add(new RefEntry(kind, before, after, now.Ticks));
                _open = true;
            }

            Trim();
        }

        public void EndRun() => _open = false;

        public Snapshot? TryUndo()
        {
            _open = false;
            if (Undo.Count == 0)
            {
                return null;
            }

            var entry = Undo[^1];
            Undo.RemoveAt(Undo.Count - 1);
            Redo.Push(entry);
            return entry.Before;
        }

        public Snapshot? TryRedo()
        {
            _open = false;
            if (Redo.Count == 0)
            {
                return null;
            }

            var entry = Redo.Pop();
            Undo.Add(entry);
            Trim();
            return entry.After;
        }

        private void Trim()
        {
            while (Undo.Count > maxEntries)
            {
                Undo.RemoveAt(0);
            }
        }
    }

    private static TextValue Initial() => new("hello world", [new TextSpan(0, 5, 0xFF0000FF, 0f, 700, 0UL), new TextSpan(6, 5, 0x00FF00FF, 0f, 0, 0UL)]);

    [Case(Name = "text-edit-undo-redo-random-sequences")]
    public static void Random_edit_sequences_undo_and_redo_like_the_reference()
    {
        var rng = new SeededRandom(CaseSeed.Use());
        for (var run = 0; run < 60; run++)
        {
            var capped = run % 2 == 0;
            var maxEntries = capped ? 3 + rng.NextInt(8) : 100_000;
            var history = new TextEditHistory(maxEntries, long.MaxValue / 4);
            var reference = new Reference(maxEntries, TextEditHistory.DefaultPause);
            var initial = new Snapshot(Initial(), EditSelection.Caret(0));
            var value = initial.Value;
            var selection = initial.Selection;
            var now = TimeSpan.Zero;

            for (var step = 0; step < 80; step++)
            {
                now += TimeSpan.FromMilliseconds(rng.NextInt(1500));
                var label = $"run {run} step {step}";
                switch (rng.NextInt(12))
                {
                    case 0 or 1 or 2:
                        Edit(EditKind.Typing, TextEditing.Insert(value.Text, selection, ((char)('a' + rng.NextInt(26))).ToString()));
                        break;
                    case 3:
                        Edit(EditKind.Delete, TextEditing.Backspace(value.Text, selection));
                        break;
                    case 4:
                        Edit(EditKind.Delete, TextEditing.Delete(value.Text, selection));
                        break;
                    case 5:
                        Edit(EditKind.Paste, TextEditing.Insert(value.Text, selection, "pasted" + rng.NextInt(10).ToString(CultureInfo.InvariantCulture)));
                        break;
                    case 6:
                        if (!selection.IsCollapsed)
                        {
                            Edit(EditKind.Cut, TextEditing.Backspace(value.Text, selection));
                        }

                        break;
                    case 7:
                        selection = EditSelection.Range(rng.NextInt(value.Text.Length + 1), rng.NextInt(value.Text.Length + 1));
                        break;
                    case 8:
                        history.EndRun();
                        reference.EndRun();
                        break;
                    case 9:
                        {
                            var expected = reference.TryUndo();
                            var did = history.TryUndo(out var undone, out var undoneSelection);
                            Assert.True(did == (expected is not null), label + ": undo availability");
                            if (expected is not null)
                            {
                                Assert.True(undone.Equals(expected.Value), label + ": undo value " + undone.Text + " vs " + expected.Value.Text);
                                Assert.True(undoneSelection.SameRange(expected.Selection), label + ": undo selection");
                                value = undone;
                                selection = undoneSelection;
                            }

                            break;
                        }

                    case 10:
                        {
                            var expected = reference.TryRedo();
                            var did = history.TryRedo(out var redone, out var redoneSelection);
                            Assert.True(did == (expected is not null), label + ": redo availability");
                            if (expected is not null)
                            {
                                Assert.True(redone.Equals(expected.Value), label + ": redo value");
                                Assert.True(redoneSelection.SameRange(expected.Selection), label + ": redo selection");
                                value = redone;
                                selection = redoneSelection;
                            }

                            break;
                        }

                    default:
                        {
                            // An undo followed by a redo returns the value it started from (the caret may have been moved since, so the selection is the entry's).
                            if (history.TryUndo(out _, out _))
                            {
                                reference.TryUndo();
                                Assert.True(history.TryRedo(out var back, out _), label + ": redo after undo");
                                reference.TryRedo();
                                Assert.True(back.Equals(value), label + ": undo then redo gives back the value");
                            }

                            break;
                        }
                }

                Assert.Equal(reference.Undo.Count, history.UndoCount, label + ": undo count");
                Assert.Equal(reference.Redo.Count, history.RedoCount, label + ": redo count");
                Assert.True(history.UndoCount <= maxEntries, label + ": cap");

                void Edit(EditKind kind, Replacement? change)
                {
                    if (change is not { } c)
                    {
                        return;
                    }

                    var before = new Snapshot(value, selection);
                    value = TextEditing.Apply(value, c);
                    selection = TextEditing.After(c);
                    var after = new Snapshot(value, selection);
                    history.Record(kind, before.Value, before.Selection, after.Value, after.Selection, now);
                    reference.Record(kind, before, after, now);
                }
            }

            if (!capped)
            {
                // With nothing dropped, undoing everything is the initial value, spans included.
                while (history.TryUndo(out var step, out _))
                {
                    value = step;
                }

                Assert.True(value.Equals(initial.Value), "run " + run + ": a full unwind restores the initial value");
            }
        }
    }

    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    private static (TextEditHistory History, TextValue Value) Type(TextEditHistory history, TextValue value, int caret, string typed, TimeSpan at, EditKind kind = EditKind.Typing)
    {
        var change = TextEditing.Insert(value.Text, EditSelection.Caret(caret), typed);
        var after = TextEditing.Apply(value, change);
        history.Record(kind, value, EditSelection.Caret(caret), after, TextEditing.After(change), at);
        return (history, after);
    }

    [Case(Name = "text-edit-history-typing-run-is-one-entry")]
    public static void A_run_of_typing_is_one_undo_entry()
    {
        var history = new TextEditHistory();
        var value = new TextValue(string.Empty);
        (_, value) = Type(history, value, 0, "a", TimeSpan.FromMilliseconds(0));
        (_, value) = Type(history, value, 1, "b", TimeSpan.FromMilliseconds(300));
        (_, value) = Type(history, value, 2, "c", TimeSpan.FromMilliseconds(900));
        Assert.Equal("abc", value.Text);
        Assert.Equal(1, history.UndoCount);
        Assert.True(history.TryUndo(out var undone, out var selection));
        Assert.Equal(string.Empty, undone.Text);
        Assert.Equal(0, selection.Focus);
        Assert.True(history.TryRedo(out var redone, out var after));
        Assert.Equal("abc", redone.Text);
        Assert.Equal(3, after.Focus);
    }

    [Case(Name = "text-edit-history-pause-starts-a-new-entry")]
    public static void A_pause_starts_a_new_undo_entry()
    {
        var history = new TextEditHistory();
        var value = new TextValue(string.Empty);
        (_, value) = Type(history, value, 0, "a", TimeSpan.Zero);
        (_, value) = Type(history, value, 1, "b", Second);
        Assert.Equal(1, history.UndoCount);
        (_, value) = Type(history, value, 2, "c", Second + Second + TimeSpan.FromMilliseconds(1));
        Assert.Equal(2, history.UndoCount);
        Assert.True(history.TryUndo(out var undone, out _));
        Assert.Equal("ab", undone.Text);
    }

    [Case(Name = "text-edit-history-runs-end-on-kind-jump-and-focus")]
    public static void A_kind_change_a_caret_jump_and_a_run_end_each_start_a_new_entry()
    {
        // A delete after typing is its own entry.
        var history = new TextEditHistory();
        var value = new TextValue("ab");
        (_, value) = Type(history, value, 2, "c", TimeSpan.Zero);
        var del = TextEditing.Backspace(value.Text, EditSelection.Caret(3))!.Value;
        history.Record(EditKind.Delete, value, EditSelection.Caret(3), TextEditing.Apply(value, del), TextEditing.After(del), TimeSpan.FromMilliseconds(10));
        Assert.Equal(2, history.UndoCount);

        // A caret that is not where the last edit left it ends the run.
        history = new TextEditHistory();
        value = new TextValue("ab");
        (_, value) = Type(history, value, 2, "c", TimeSpan.Zero);
        (_, value) = Type(history, value, 0, "d", TimeSpan.FromMilliseconds(10));
        Assert.Equal(2, history.UndoCount);

        // So does an explicit end of the run (a Focus change).
        history = new TextEditHistory();
        value = new TextValue("ab");
        (_, value) = Type(history, value, 2, "c", TimeSpan.Zero);
        history.EndRun();
        (_, value) = Type(history, value, 3, "d", TimeSpan.FromMilliseconds(10));
        Assert.Equal(2, history.UndoCount);
    }

    [Case(Name = "text-edit-history-delete-run-and-own-entries")]
    public static void A_delete_run_is_one_entry_and_a_paste_or_cut_is_always_its_own()
    {
        var history = new TextEditHistory();
        var value = new TextValue("abcdef");
        var caret = 6;
        for (var i = 0; i < 3; i++)
        {
            var change = TextEditing.Backspace(value.Text, EditSelection.Caret(caret))!.Value;
            var after = TextEditing.Apply(value, change);
            history.Record(EditKind.Delete, value, EditSelection.Caret(caret), after, TextEditing.After(change), TimeSpan.FromMilliseconds(i * 100));
            value = after;
            caret = change.CaretAfter;
        }

        Assert.Equal("abc", value.Text);
        Assert.Equal(1, history.UndoCount);

        (_, value) = Type(history, value, 3, "x", TimeSpan.FromMilliseconds(400), EditKind.Paste);
        (_, value) = Type(history, value, 4, "y", TimeSpan.FromMilliseconds(410), EditKind.Paste);
        (_, value) = Type(history, value, 5, "z", TimeSpan.FromMilliseconds(420), EditKind.Cut);
        Assert.Equal(4, history.UndoCount);
    }

    [Case(Name = "text-edit-history-new-edit-clears-redo")]
    public static void A_new_edit_clears_the_redo_entries()
    {
        var history = new TextEditHistory();
        var value = new TextValue(string.Empty);
        (_, value) = Type(history, value, 0, "a", TimeSpan.Zero);
        Assert.True(history.TryUndo(out value, out _));
        Assert.True(history.CanRedo);
        (_, value) = Type(history, value, 0, "b", TimeSpan.FromMilliseconds(5));
        Assert.False(history.CanRedo);
        Assert.False(history.TryRedo(out _, out _));
        Assert.Equal("b", value.Text);
    }

    [Case(Name = "text-edit-history-caps-drop-the-oldest")]
    public static void The_entry_and_byte_caps_drop_the_oldest_entries_and_keep_the_newest()
    {
        var history = new TextEditHistory(maxEntries: 3);
        var value = new TextValue(string.Empty);
        for (var i = 0; i < 6; i++)
        {
            (_, value) = Type(history, value, value.Text.Length, "x", TimeSpan.FromSeconds(i * 10));
        }

        Assert.Equal(3, history.UndoCount);
        Assert.True(history.TryUndo(out value, out _));
        Assert.True(history.TryUndo(out value, out _));
        Assert.True(history.TryUndo(out value, out _));
        Assert.False(history.TryUndo(out _, out _));
        Assert.Equal("xxx", value.Text);

        // A byte cap smaller than one entry still keeps the newest entry.
        history = new TextEditHistory(maxEntries: 100, maxBytes: 8);
        value = new TextValue(string.Empty);
        for (var i = 0; i < 5; i++)
        {
            (_, value) = Type(history, value, value.Text.Length, "word", TimeSpan.FromSeconds(i * 10));
        }

        Assert.Equal(1, history.UndoCount);
        Assert.True(history.TryUndo(out var undone, out _));
        Assert.Equal("wordwordwordword", undone.Text);
    }

    [Case(Name = "text-edit-history-undo-restores-spans")]
    public static void Undo_and_redo_restore_the_spans_of_the_value()
    {
        var history = new TextEditHistory();
        var value = Initial();
        var change = TextEditing.Backspace(value.Text, EditSelection.Range(2, 9))!.Value;
        var edited = TextEditing.Apply(value, change);
        history.Record(EditKind.Delete, value, EditSelection.Range(2, 9), edited, TextEditing.After(change), TimeSpan.Zero);
        Assert.Equal("held", edited.Text);
        Assert.True(history.TryUndo(out var undone, out var selection));
        Assert.True(undone.Equals(Initial()));
        Assert.Equal(2, selection.Anchor);
        Assert.Equal(9, selection.Focus);
        Assert.True(history.TryRedo(out var redone, out _));
        Assert.True(redone.Equals(edited));
    }
}
