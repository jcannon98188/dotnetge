using System;
using DotNetGE.Text.Layout;

namespace DotNetGE.Text.Editing;

/// <summary>
/// The caret and selection of a text being edited (ADR 0026): an anchor and a focus (the end that moves) as UTF-16 offsets on grapheme boundaries,
/// the affinity that says which line a caret at a wrap offset is drawn on, and the x that Up and Down keep while the caret moves between lines of
/// different lengths (<see cref="NoGoal"/> when none is remembered).
/// </summary>
internal readonly record struct EditSelection(int Anchor, int Focus, CaretAffinity Affinity, float GoalX)
{
    /// <summary>The goal x of a selection that is not in a run of Up and Down moves.</summary>
    public const float NoGoal = float.NaN;

    /// <summary>The lower end.</summary>
    public int Start => Math.Min(Anchor, Focus);

    /// <summary>The upper end.</summary>
    public int End => Math.Max(Anchor, Focus);

    /// <summary>True when nothing is selected.</summary>
    public bool IsCollapsed => Anchor == Focus;

    /// <summary>True when a remembered x is set.</summary>
    public bool HasGoal => !float.IsNaN(GoalX);

    /// <summary>A collapsed selection (a caret) at an offset.</summary>
    public static EditSelection Caret(int offset, CaretAffinity affinity = CaretAffinity.Downstream) => new(offset, offset, affinity, NoGoal);

    /// <summary>A selection from an anchor to a focus.</summary>
    public static EditSelection Range(int anchor, int focus, CaretAffinity affinity = CaretAffinity.Downstream) => new(anchor, focus, affinity, NoGoal);

    /// <summary>True when two selections cover the same range with the same direction (affinity and goal x are not compared).</summary>
    public bool SameRange(EditSelection other) => Anchor == other.Anchor && Focus == other.Focus;

    /// <summary>The selection clamped to a text of <paramref name="length"/> code units.</summary>
    public EditSelection Clamp(int length) => this with { Anchor = Math.Clamp(Anchor, 0, length), Focus = Math.Clamp(Focus, 0, length) };
}

/// <summary>A change to a text: the <see cref="Length"/> code units from <see cref="Start"/> are replaced by <see cref="Text"/>.</summary>
internal readonly record struct Replacement(int Start, int Length, string Text)
{
    /// <summary>The offset just after the inserted text: where a caret goes after the change.</summary>
    public int CaretAfter => Start + Text.Length;
}

/// <summary>The movements of <see cref="TextEditing.Move"/>.</summary>
internal enum EditMove : byte
{
    /// <summary>One grapheme cluster towards the start.</summary>
    Left,

    /// <summary>One grapheme cluster towards the end.</summary>
    Right,

    /// <summary>The start of the visual line (Home).</summary>
    LineStart,

    /// <summary>The end of the visual line (End).</summary>
    LineEnd,

    /// <summary>One visual line up, keeping the remembered x.</summary>
    Up,

    /// <summary>One visual line down, keeping the remembered x.</summary>
    Down,

    /// <summary>The start of the text (Ctrl+Home).</summary>
    TextStart,

    /// <summary>The end of the text (Ctrl+End).</summary>
    TextEnd,

    /// <summary>The start of the word before the caret (Ctrl+Left).</summary>
    WordLeft,

    /// <summary>The start of the next word (Ctrl+Right).</summary>
    WordRight,
}

/// <summary>The kinds of edit, which decide how undo entries coalesce (ADR 0026).</summary>
internal enum EditKind : byte
{
    /// <summary>Typed characters: a run of them is one undo entry.</summary>
    Typing,

    /// <summary>Backspace, Delete and word deletes: a run of them is one undo entry.</summary>
    Delete,

    /// <summary>A paste: always its own entry.</summary>
    Paste,

    /// <summary>A cut: always its own entry.</summary>
    Cut,

    /// <summary>An input method's committed composition: always its own entry.</summary>
    Composition,

    /// <summary>Any other edit (a newline, a replacement made by the game): always its own entry.</summary>
    Other,
}
