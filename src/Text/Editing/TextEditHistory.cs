using System;
using System.Collections.Generic;
using DotNetGE.Ecs;

namespace DotNetGE.Text.Editing;

/// <summary>
/// The undo history of one text input (ADR 0026): transient managed state of the GUI Service, never part of a Snapshot. Each entry holds the value and
/// selection before and after one undo step, so undo and redo restore exactly what the user saw (spans included). Edits coalesce by kind: a run of typing
/// is one entry and so is a run of deletes; a paste, a cut and an input method's commit are always their own. A pause on the layer clock, a caret that
/// moved away from where the last edit left it, a Focus change (<see cref="EndRun"/>), an undo or a redo each end the run. The history is capped by entry
/// count and by bytes, dropping the oldest entries first; the newest entry is always kept.
/// </summary>
internal sealed class TextEditHistory
{
    /// <summary>The default pause (on the layer clock) after which typing or deleting starts a new undo entry.</summary>
    public static readonly TimeSpan DefaultPause = TimeSpan.FromSeconds(1);

    private sealed class Entry
    {
        public required EditKind Kind;
        public required TextValue Before;
        public required EditSelection BeforeSelection;
        public required TextValue After;
        public required EditSelection AfterSelection;
        public required long LastTicks;
    }

    private readonly List<Entry> _undo = [];
    private readonly Stack<Entry> _redo = new();
    private readonly int _maxEntries;
    private readonly long _maxBytes;
    private readonly long _pauseTicks;
    private bool _open;
    private long _bytes;

    /// <summary>Creates an empty history.</summary>
    /// <param name="maxEntries">The most undo entries kept (at least 1).</param>
    /// <param name="maxBytes">The most bytes of text the entries hold, counted as two bytes per code unit before and after (at least 1).</param>
    /// <param name="pause">The pause after which an edit no longer joins the run before it.</param>
    public TextEditHistory(int maxEntries = 100, long maxBytes = 1 << 20, TimeSpan? pause = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxEntries, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxBytes, 1);
        _maxEntries = maxEntries;
        _maxBytes = maxBytes;
        _pauseTicks = (pause ?? DefaultPause).Ticks;
    }

    /// <summary>True when there is an edit to undo.</summary>
    public bool CanUndo => _undo.Count > 0;

    /// <summary>True when there is an undone edit to redo.</summary>
    public bool CanRedo => _redo.Count > 0;

    /// <summary>The number of undo entries held.</summary>
    public int UndoCount => _undo.Count;

    /// <summary>The number of redo entries held.</summary>
    public int RedoCount => _redo.Count;

    /// <summary>The bytes the undo entries are counted as holding.</summary>
    public long Bytes => _bytes;

    /// <summary>Notes an edit that took <paramref name="before"/> to <paramref name="after"/>, joining the run before it when the rules allow. A new edit clears the redo entries.</summary>
    /// <param name="kind">The kind of the edit.</param>
    /// <param name="before">The value the edit started from.</param>
    /// <param name="beforeSelection">The selection the edit started from.</param>
    /// <param name="after">The value the edit made.</param>
    /// <param name="afterSelection">The selection the edit left.</param>
    /// <param name="now">The layer clock's time of the edit.</param>
    public void Record(EditKind kind, TextValue before, EditSelection beforeSelection, TextValue after, EditSelection afterSelection, TimeSpan now)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        _redo.Clear();
        if (_open && _undo.Count > 0 && CanJoin(_undo[^1], kind, before, beforeSelection, now.Ticks))
        {
            var top = _undo[^1];
            _bytes -= Size(top.After);
            top.After = after;
            top.AfterSelection = afterSelection;
            top.LastTicks = now.Ticks;
            _bytes += Size(after);
        }
        else
        {
            _undo.Add(new Entry { Kind = kind, Before = before, BeforeSelection = beforeSelection, After = after, AfterSelection = afterSelection, LastTicks = now.Ticks });
            _bytes += Size(before) + Size(after);
            _open = true;
        }

        Trim();
    }

    private bool CanJoin(Entry top, EditKind kind, TextValue before, EditSelection beforeSelection, long now) =>
        kind is EditKind.Typing or EditKind.Delete
        && top.Kind == kind
        && now - top.LastTicks <= _pauseTicks
        && top.AfterSelection.SameRange(beforeSelection)
        && top.After.Equals(before);

    /// <summary>Ends the current run, so the next edit starts a new entry: a Focus change, a caret jump or a pause the caller noticed.</summary>
    public void EndRun() => _open = false;

    /// <summary>Undoes the newest entry, giving the value and selection from before it.</summary>
    public bool TryUndo(out TextValue value, out EditSelection selection)
    {
        _open = false;
        if (_undo.Count == 0)
        {
            value = null!;
            selection = default;
            return false;
        }

        var entry = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _bytes -= Size(entry.Before) + Size(entry.After);
        _redo.Push(entry);
        value = entry.Before;
        selection = entry.BeforeSelection;
        return true;
    }

    /// <summary>Redoes the newest undone entry, giving the value and selection from after it.</summary>
    public bool TryRedo(out TextValue value, out EditSelection selection)
    {
        _open = false;
        if (_redo.Count == 0)
        {
            value = null!;
            selection = default;
            return false;
        }

        var entry = _redo.Pop();
        _undo.Add(entry);
        _bytes += Size(entry.Before) + Size(entry.After);
        value = entry.After;
        selection = entry.AfterSelection;
        Trim();
        return true;
    }

    /// <summary>Forgets everything: after a Reload, a restore or a write by a System, the history no longer fits the text.</summary>
    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
        _bytes = 0;
        _open = false;
    }

    private void Trim()
    {
        while (_undo.Count > 1 && (_undo.Count > _maxEntries || _bytes > _maxBytes))
        {
            var oldest = _undo[0];
            _undo.RemoveAt(0);
            _bytes -= Size(oldest.Before) + Size(oldest.After);
        }
    }

    // Two bytes per code unit, and a flat 32 bytes per span: the spans are small and few, so this keeps the cap honest without measuring them.
    private static long Size(TextValue value) => ((long)value.Text.Length * 2) + ((long)value.Spans.Length * 32);
}
