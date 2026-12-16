using System.Numerics;
using DotNetGE.Assets;
using DotNetGE.Ecs;

namespace DotNetGE.Gui.Renderer;

/// <summary>A rectangle in physical pixels of the target, origin top-left, Y down.</summary>
/// <param name="X">The left edge.</param>
/// <param name="Y">The top edge.</param>
/// <param name="Width">The width.</param>
/// <param name="Height">The height.</param>
[UnstableApi]
public readonly record struct GuiPixelRect(float X, float Y, float Width, float Height)
{
    /// <summary>The right edge.</summary>
    public float Right => X + Width;

    /// <summary>The bottom edge.</summary>
    public float Bottom => Y + Height;

    /// <summary>True when the rectangle covers no area.</summary>
    public bool IsEmpty => Width <= 0f || Height <= 0f;

    /// <summary>The overlap of the two rectangles, or an empty rectangle when they do not overlap.</summary>
    public GuiPixelRect Intersect(GuiPixelRect other)
    {
        var x0 = System.Math.Max(X, other.X);
        var y0 = System.Math.Max(Y, other.Y);
        var x1 = System.Math.Min(Right, other.Right);
        var y1 = System.Math.Min(Bottom, other.Bottom);
        return x1 > x0 && y1 > y0 ? new GuiPixelRect(x0, y0, x1 - x0, y1 - y0) : default;
    }
}

/// <summary>What a <see cref="GuiDrawCommand"/> draws.</summary>
[UnstableApi]
public enum GuiDrawKind : byte
{
    /// <summary>A solid rectangle of <see cref="GuiDrawCommand.Color"/>.</summary>
    Rect = 0,

    /// <summary>The sprite <see cref="GuiDrawCommand.Image"/>, stretched over the rectangle and multiplied by <see cref="GuiDrawCommand.Color"/>.</summary>
    Image = 1,

    /// <summary>The text <see cref="GuiDrawCommand.Text"/> inside the rectangle, in <see cref="GuiDrawCommand.Color"/>.</summary>
    Text = 2,
}

/// <summary>Where a text command places its text in its rectangle.</summary>
[UnstableApi]
public enum GuiTextPlacement : byte
{
    /// <summary>At the top-left corner; wrapped at the rectangle's width when <see cref="GuiDrawCommand.Wrap"/> is set.</summary>
    TopLeft = 0,

    /// <summary>Centred horizontally and vertically.</summary>
    Center = 1,

    /// <summary>At the left edge, centred vertically.</summary>
    MiddleLeft = 2,
}

/// <summary>
/// One entry of a GUI's draw-command list (ADR 0012): the screen-space description of a thing to draw, in physical pixels, already clipped to what its Scroll Areas show. The list is made from the
/// nodes by <see cref="GuiDrawList"/> and drawn by <see cref="GuiRenderer"/> in order, later commands over earlier ones.
/// </summary>
/// <param name="Kind">What to draw.</param>
/// <param name="Node">The node the command came from.</param>
/// <param name="Bounds">Where to draw it.</param>
/// <param name="Clip">Nothing is drawn outside this rectangle.</param>
/// <param name="Color">The colour, as linear red, green, blue and alpha.</param>
/// <param name="Image">The sprite of an <see cref="GuiDrawKind.Image"/> command.</param>
/// <param name="Text">The text of a <see cref="GuiDrawKind.Text"/> command.</param>
/// <param name="Font">The font of a text command, as the id of the renderer's font set.</param>
/// <param name="TextSize">The font size of a text command in physical pixels.</param>
/// <param name="Placement">Where a text command puts its text.</param>
/// <param name="Wrap">True when a text command wraps its text at the width of <paramref name="Bounds"/>.</param>
/// <param name="Literal">The text of a text command that is carried by the command itself instead of stored in a World, for a Service that has no World of its own (the Debug UI). Used when <paramref name="Text"/> is none.</param>
[UnstableApi]
public readonly record struct GuiDrawCommand(
    GuiDrawKind Kind,
    Entity Node,
    GuiPixelRect Bounds,
    GuiPixelRect Clip,
    Vector4 Color,
    AssetId Image = default,
    TextHandle Text = default,
    ulong Font = 0,
    float TextSize = 0f,
    GuiTextPlacement Placement = GuiTextPlacement.TopLeft,
    bool Wrap = false,
    TextValue? Literal = null);
