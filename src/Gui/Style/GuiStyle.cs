using System;
using System.Numerics;

namespace DotNetGE.Gui;

/// <summary>
/// How a node looks in one interaction state (ADR 0012): every colour is linear red, green, blue and alpha, like the tint of a sprite.
/// </summary>
/// <param name="Background">The fill of the node's rectangle.</param>
/// <param name="Border">The colour of the border drawn inside the rectangle's edge.</param>
/// <param name="BorderWidth">The border width in logical units; 0 draws none.</param>
/// <param name="Foreground">The colour of the node's text.</param>
/// <param name="Accent">The colour of what a control fills to show its value: a slider's or progress bar's bar, a toggle's mark, a scroll bar.</param>
[UnstableApi]
public readonly record struct GuiVisual(Vector4 Background, Vector4 Border, float BorderWidth, Vector4 Foreground, Vector4 Accent);

/// <summary>
/// A Style (ADR 0012): the looks a kind of node has in each interaction state, plus its font. A Style has a stable <see cref="Id"/> a node's <see cref="GuiLook"/> names, so a Style travels in a
/// Snapshot as a number and a Theme can be swapped for another that defines the same ids. Looks are picked by the node's <see cref="GuiState"/> and <see cref="GuiNodeFlags.Disabled"/>:
/// disabled over pressed over focused over hovered over normal.
/// </summary>
[UnstableApi]
public sealed class GuiStyle
{
    /// <summary>Makes a Style whose every state looks like <paramref name="normal"/> until set otherwise.</summary>
    /// <param name="id">The Style's id; not 0, which means "the Theme's default for the node's role".</param>
    /// <param name="normal">The idle look.</param>
    public GuiStyle(ulong id, in GuiVisual normal)
    {
        ArgumentOutOfRangeException.ThrowIfZero(id);
        Id = id;
        Normal = Hovered = Pressed = Focused = Disabled = normal;
    }

    /// <summary>The Style's id.</summary>
    public ulong Id { get; }

    /// <summary>The font, as the id the renderer's font set knows; 0 is the renderer's first font.</summary>
    public ulong Font { get; set; }

    /// <summary>The font size in logical units, for a node whose <see cref="GuiText.Size"/> is 0.</summary>
    public float FontSize { get; set; } = 16f;

    /// <summary>The space between a text control's edge and its text, in logical units.</summary>
    public float Padding { get; set; } = 8f;

    /// <summary>The idle look.</summary>
    public GuiVisual Normal { get; set; }

    /// <summary>The look while the pointer is over the node.</summary>
    public GuiVisual Hovered { get; set; }

    /// <summary>The look while the node holds a press.</summary>
    public GuiVisual Pressed { get; set; }

    /// <summary>The look while the node has Focus.</summary>
    public GuiVisual Focused { get; set; }

    /// <summary>The look of a disabled node.</summary>
    public GuiVisual Disabled { get; set; }

    /// <summary>The look a node in <paramref name="state"/> has; <paramref name="disabled"/> overrides every interaction state.</summary>
    public GuiVisual Resolve(GuiStateFlags state, bool disabled)
    {
        if (disabled)
        {
            return Disabled;
        }

        if ((state & GuiStateFlags.Pressed) != 0)
        {
            return Pressed;
        }

        if ((state & GuiStateFlags.Focused) != 0)
        {
            return Focused;
        }

        return (state & GuiStateFlags.Hovered) != 0 ? Hovered : Normal;
    }
}
