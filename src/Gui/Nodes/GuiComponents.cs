using System.Numerics;
using DotNetGE.Assets;
using DotNetGE.Ecs;
using DotNetGE.Gui.Layout;

namespace DotNetGE.Gui;

/// <summary>What a GUI node is (ADR 0012): the built-in controls, plus an optional semantic role an accessibility bridge can read later.</summary>
[UnstableApi]
public enum GuiRole : byte
{
    /// <summary>A box that holds children and draws only its own background.</summary>
    Container = 0,

    /// <summary>A run of text, read from the node's <see cref="GuiText"/>.</summary>
    Text = 1,

    /// <summary>An image, read from the node's <see cref="GuiImage"/>.</summary>
    Image = 2,

    /// <summary>A button: it takes focus, shows hover and pressed looks and sends <c>GuiEventKind.Clicked</c>.</summary>
    Button = 3,

    /// <summary>A two-state control whose <see cref="GuiValue.Value"/> is 0 or 1; it sends <c>GuiEventKind.ValueChanged</c>.</summary>
    Toggle = 4,

    /// <summary>A control that picks a <see cref="GuiValue.Value"/> between <see cref="GuiValue.Min"/> and <see cref="GuiValue.Max"/> by pointer or direction keys.</summary>
    Slider = 5,

    /// <summary>A bar that shows <see cref="GuiValue.Value"/> as a fraction of its range; it takes no input.</summary>
    ProgressBar = 6,

    /// <summary>A text input. Its editing model belongs to a later ticket (ADR 0026); here it is a focusable node that holds text.</summary>
    TextInput = 7,

    /// <summary>A box that clips its children and moves them by its <see cref="GuiScroll"/> offset, in response to the wheel.</summary>
    ScrollArea = 8,
}

/// <summary>Per-node switches; a zero value is a visible, enabled node that takes focus only if its role does.</summary>
[System.Flags]
[UnstableApi]
public enum GuiNodeFlags : byte
{
    /// <summary>The defaults.</summary>
    None = 0,

    /// <summary>The node and its subtree take no space, draw nothing and take no input.</summary>
    Hidden = 1,

    /// <summary>The node shows its disabled look and takes no input.</summary>
    Disabled = 2,

    /// <summary>The node can take Focus although its role would not (a Container or an Image that a game makes selectable).</summary>
    Focusable = 4,
}

/// <summary>
/// The interaction state of a node, which picks the look a Style gives it. Set by the GUI router and read by the renderer; it lives in a Component so a Snapshot restores it.
/// </summary>
[System.Flags]
[UnstableApi]
public enum GuiStateFlags : byte
{
    /// <summary>Idle.</summary>
    None = 0,

    /// <summary>The pointer is over the node.</summary>
    Hovered = 1,

    /// <summary>The node holds a press.</summary>
    Pressed = 2,

    /// <summary>The node has Focus.</summary>
    Focused = 4,
}

/// <summary>
/// A GUI Root (ADR 0012, glossary): the Entity that names the Surface a GUI tree draws into and the order it is drawn in; a World may have several, such as a HUD and a pause menu.
/// It is also the tree's root node (it carries a <see cref="GuiNode"/> and a <see cref="GuiBox"/>), and it holds the tree's Focus, hover and pointer capture so they survive a Snapshot.
/// </summary>
[Component]
[UnstableApi]
public partial struct GuiRoot
{
    /// <summary>The width of the tree in logical units, or 0 to fill the Surface (divided by <see cref="Scale"/>).</summary>
    public float Width;

    /// <summary>The height of the tree in logical units, or 0 to fill the Surface (divided by <see cref="Scale"/>).</summary>
    public float Height;

    /// <summary>The author scale on top of the display scale: one logical unit is this many Surface units. 0 counts as 1.</summary>
    public float Scale;

    /// <summary>Roots are drawn in increasing order, and the highest order is hit-tested first.</summary>
    public int Order;

    /// <summary>The node that has Focus, or null.</summary>
    public Entity Focus;

    /// <summary>The node under the pointer as of the last routed Frame, or null.</summary>
    public Entity Hover;

    /// <summary>The node that owns the pointer until it is released (a pressed button, a dragged slider), or null.</summary>
    public Entity Capture;

    /// <summary>The Theme the tree takes its looks from, by <c>GuiTheme.Id</c>; 0 is the default Theme of the <c>GuiService</c>.</summary>
    public ulong Theme;
}

/// <summary>The tree link and identity of a GUI node (ADR 0012): its parent, its place among its siblings, an author-assigned id that Events carry, its role and its switches.</summary>
[Component]
[UnstableApi]
public partial struct GuiNode
{
    /// <summary>The parent node, or null for a GUI Root.</summary>
    public Entity Parent;

    /// <summary>Siblings are laid out in increasing Sibling order, ties broken by creation order.</summary>
    public int Sibling;

    /// <summary>An id the author assigns, carried by every Event the node sends.</summary>
    public int Id;

    /// <summary>What the node is.</summary>
    public GuiRole Role;

    /// <summary>The node's switches.</summary>
    public GuiNodeFlags Flags;
}

/// <summary>The flexbox style of a node: how it is sized and how it lays out its children (ADR 0012).</summary>
[Component]
[UnstableApi]
public partial struct GuiBox
{
    /// <summary>The layout style.</summary>
    public LayoutStyle Style;
}

/// <summary>The rectangle layout computed for a node, in logical units, in the tree's screen space: origin top-left, Y down, not relative to the parent. Written only by <see cref="GuiLayoutPass"/>.</summary>
[Component]
[UnstableApi]
public partial struct GuiRect
{
    /// <summary>Left edge.</summary>
    public float X;

    /// <summary>Top edge.</summary>
    public float Y;

    /// <summary>Width.</summary>
    public float Width;

    /// <summary>Height.</summary>
    public float Height;

    /// <summary>True when the logical point (<paramref name="x"/>, <paramref name="y"/>) is inside the rectangle.</summary>
    public readonly bool Contains(float x, float y) => x >= X && y >= Y && x < X + Width && y < Y + Height;
}

/// <summary>The text of a Text, Button or Text Input node (ADR 0012, ADR 0018): a handle into the World's text store, never the string itself.</summary>
[Component]
[UnstableApi]
public partial struct GuiText
{
    /// <summary>The text; <see cref="TextHandle.IsNone"/> for no text.</summary>
    public TextHandle Text;

    /// <summary>The font size in logical units; 0 takes the Style's size.</summary>
    public float Size;
}

/// <summary>The image of an Image node.</summary>
[Component]
[UnstableApi]
public partial struct GuiImage
{
    /// <summary>The sprite to draw, scaled to the node's rectangle: the Asset Id of a Sub-asset of a sprite atlas, which the GUI Renderer resolves (the GUI package has no Graphics dependency).</summary>
    public AssetId Image;

    /// <summary>A colour multiplied into every texel, as linear red, green, blue and alpha.</summary>
    public Vector4 Tint;
}

/// <summary>The look of a node: which Style of the Theme it uses, and a per-node override of the Style's colours (ADR 0012).</summary>
[Component]
[UnstableApi]
public partial struct GuiLook
{
    /// <summary>The Style by <c>GuiStyle.Id</c>; 0 is the Theme's default Style for the node's role.</summary>
    public ulong Style;

    /// <summary>A colour multiplied into everything the node draws, as linear red, green, blue and alpha; the zero value counts as white.</summary>
    public Vector4 Tint;

    /// <summary>The node's opacity, 0 to 1; the zero value counts as fully opaque so a default node is visible. Use <see cref="GuiNodeFlags.Hidden"/> to hide.</summary>
    public float Opacity;
}

/// <summary>The interaction state of a node.</summary>
[Component]
[UnstableApi]
public partial struct GuiState
{
    /// <summary>Hover, pressed and focused.</summary>
    public GuiStateFlags Flags;
}

/// <summary>The value of a Toggle, Slider or Progress Bar.</summary>
[Component]
[UnstableApi]
public partial struct GuiValue
{
    /// <summary>The value.</summary>
    public float Value;

    /// <summary>The smallest value.</summary>
    public float Min;

    /// <summary>The largest value.</summary>
    public float Max;

    /// <summary>The step one direction key moves a Slider, or 0 for a twentieth of the range.</summary>
    public float Step;
}

/// <summary>The scroll offset of a Scroll Area, in logical units.</summary>
[Component]
[UnstableApi]
public partial struct GuiScroll
{
    /// <summary>How far the content is moved left.</summary>
    public float X;

    /// <summary>How far the content is moved up.</summary>
    public float Y;

    /// <summary>The width of the content, written by <see cref="GuiLayoutPass"/> each time it lays the area out.</summary>
    public float ContentWidth;

    /// <summary>The height of the content, written by <see cref="GuiLayoutPass"/> each time it lays the area out; the offset can reach <c>ContentHeight - height of the area</c>.</summary>
    public float ContentHeight;
}
