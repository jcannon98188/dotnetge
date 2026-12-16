using System;
using DotNetGE.Ecs;
using DotNetGE.Text.Layout;

namespace DotNetGE.Text.Editing.Cases;

/// <summary>Replays the operation codes of the Chromium page (see <c>eng/oracles/text-edit/make-page.mjs</c>) on the edit model, over the text's layout.</summary>
internal sealed class Replayer
{
    private readonly EditFonts _fonts = EditFonts.Load();
    private readonly float _width;
    private TextLayout? _layout;

    public Replayer(string text, float width)
    {
        Text = text;
        _width = width;
        Selection = EditSelection.Caret(0);
    }

    public string Text { get; private set; }

    public EditSelection Selection { get; set; }

    public TextLayout Layout => _layout ??= _fonts.Layout(Text, _width);

    /// <summary>Puts the model in a state taken from the recording, keeping the affinity and goal x it has when the offsets agree.</summary>
    public void Resync(string text, int anchor, int focus)
    {
        if (!string.Equals(text, Text, StringComparison.Ordinal))
        {
            Text = text;
            _layout = null;
        }

        Selection = Selection.Anchor == anchor && Selection.Focus == focus ? Selection : EditSelection.Range(anchor, focus);
    }

    public void Apply(string op)
    {
        switch (op)
        {
            case "L": Move(EditMove.Left, false); break;
            case "R": Move(EditMove.Right, false); break;
            case "SL": Move(EditMove.Left, true); break;
            case "SR": Move(EditMove.Right, true); break;
            case "H": Move(EditMove.LineStart, false); break;
            case "E": Move(EditMove.LineEnd, false); break;
            case "SH": Move(EditMove.LineStart, true); break;
            case "SE": Move(EditMove.LineEnd, true); break;
            case "U": Move(EditMove.Up, false); break;
            case "D": Move(EditMove.Down, false); break;
            case "SU": Move(EditMove.Up, true); break;
            case "SD": Move(EditMove.Down, true); break;
            case "CH": Move(EditMove.TextStart, false); break;
            case "CE": Move(EditMove.TextEnd, false); break;
            case "SCH": Move(EditMove.TextStart, true); break;
            case "SCE": Move(EditMove.TextEnd, true); break;
            case "BS": Change(TextEditing.Backspace(Text, Selection)); break;
            case "DEL": Change(TextEditing.Delete(Text, Selection)); break;
            case "ALL": Selection = TextEditing.SelectAll(Text); break;
            default:
                if (op.StartsWith("T:", StringComparison.Ordinal))
                {
                    Change(TextEditing.Insert(Text, Selection, op[2..]));
                }
                else if (op.StartsWith("P:", StringComparison.Ordinal))
                {
                    Selection = EditSelection.Caret(int.Parse(op.AsSpan(2), System.Globalization.CultureInfo.InvariantCulture), CaretAffinity.Upstream);
                }
                else if (op.StartsWith("X:", StringComparison.Ordinal))
                {
                    var parts = op.Split(':');
                    Selection = EditSelection.Range(int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture), int.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture), CaretAffinity.Upstream);
                }
                else
                {
                    throw new InvalidOperationException("Unknown operation '" + op + "'.");
                }

                break;
        }
    }

    private void Move(EditMove move, bool extend) => Selection = TextEditing.Move(Layout, Selection, move, extend);

    private void Change(Replacement? change)
    {
        if (change is not { } c)
        {
            return;
        }

        Text = TextEditing.Apply(new TextValue(Text), c).Text;
        Selection = TextEditing.After(c);
        _layout = null;
    }
}
