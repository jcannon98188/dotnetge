namespace DotNetGE.Gui.Layout;

/// <summary>The unit of a <see cref="Length"/>.</summary>
public enum LengthUnit : byte
{
    /// <summary>CSS <c>auto</c> (and <c>none</c> for the maximum sizes).</summary>
    Auto = 0,

    /// <summary>Logical pixels.</summary>
    Px,

    /// <summary>A percentage of the reference the property names in CSS (written 50 for 50%).</summary>
    Percent,
}

/// <summary>A CSS length: <c>auto</c>, a number of logical pixels, or a percentage. The default value is <c>auto</c>.</summary>
public readonly struct Length : System.IEquatable<Length>
{
    /// <summary>Creates a length.</summary>
    public Length(LengthUnit unit, float value)
    {
        Unit = unit;
        Value = value;
    }

    /// <summary>The unit.</summary>
    public LengthUnit Unit { get; }

    /// <summary>The number; meaningless for <see cref="LengthUnit.Auto"/>.</summary>
    public float Value { get; }

    /// <summary>CSS <c>auto</c>.</summary>
    public static Length Auto => default;

    /// <summary>True for <c>auto</c>.</summary>
    public bool IsAuto => Unit == LengthUnit.Auto;

    /// <summary>A length in logical pixels.</summary>
    public static Length Px(float value) => new(LengthUnit.Px, value);

    /// <summary>A percentage (50 is 50%).</summary>
    public static Length Percent(float value) => new(LengthUnit.Percent, value);

    /// <inheritdoc/>
    public bool Equals(Length other) => Unit == other.Unit && (Unit == LengthUnit.Auto || Value.Equals(other.Value));

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is Length other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => Unit == LengthUnit.Auto ? 0 : System.HashCode.Combine(Unit, Value);

    /// <summary>Equality.</summary>
    public static bool operator ==(Length left, Length right) => left.Equals(right);

    /// <summary>Inequality.</summary>
    public static bool operator !=(Length left, Length right) => !left.Equals(right);

    /// <inheritdoc/>
    public override string ToString() => Unit switch
    {
        LengthUnit.Auto => "auto",
        LengthUnit.Px => Value.ToString(System.Globalization.CultureInfo.InvariantCulture) + "px",
        _ => Value.ToString(System.Globalization.CultureInfo.InvariantCulture) + "%",
    };
}

/// <summary>Four physical edges (left, top, right, bottom) of one value type.</summary>
public struct Edges<T>
{
    /// <summary>The left edge.</summary>
    public T Left;

    /// <summary>The top edge.</summary>
    public T Top;

    /// <summary>The right edge.</summary>
    public T Right;

    /// <summary>The bottom edge.</summary>
    public T Bottom;

    /// <summary>Sets all four edges.</summary>
    public void SetAll(T value)
    {
        Left = value;
        Top = value;
        Right = value;
        Bottom = value;
    }
}

/// <summary>CSS <c>display</c>, for a node that is a flex container or has no box.</summary>
public enum LayoutDisplay : byte
{
    /// <summary><c>display: flex</c>: the node is a flex container. Every node is one.</summary>
    Flex = 0,

    /// <summary><c>display: none</c>: no box; the subtree gets a zero rectangle.</summary>
    None,

    /// <summary><c>display: contents</c>: no box of its own; its children become children of its parent for layout.</summary>
    Contents,
}

/// <summary>CSS <c>position</c>.</summary>
public enum LayoutPosition : byte
{
    /// <summary><c>static</c>: insets are ignored and the node is not a containing block for absolute descendants.</summary>
    Static = 0,

    /// <summary><c>relative</c>: laid out as a flex item, then shifted by its insets.</summary>
    Relative,

    /// <summary><c>absolute</c>: out of flow, placed by its insets against the nearest positioned ancestor.</summary>
    Absolute,
}

/// <summary>CSS <c>flex-direction</c>. <c>row</c> is the CSS initial value.</summary>
public enum FlexDirection : byte
{
    /// <summary><c>row</c>.</summary>
    Row = 0,

    /// <summary><c>row-reverse</c>.</summary>
    RowReverse,

    /// <summary><c>column</c>.</summary>
    Column,

    /// <summary><c>column-reverse</c>.</summary>
    ColumnReverse,
}

/// <summary>CSS <c>flex-wrap</c>.</summary>
public enum FlexWrap : byte
{
    /// <summary><c>nowrap</c>.</summary>
    NoWrap = 0,

    /// <summary><c>wrap</c>.</summary>
    Wrap,

    /// <summary><c>wrap-reverse</c>.</summary>
    WrapReverse,
}

/// <summary>CSS <c>justify-content</c> and <c>align-content</c> keywords.</summary>
public enum ContentAlignment : byte
{
    /// <summary><c>normal</c>: <c>flex-start</c> for justify-content, <c>stretch</c> for align-content.</summary>
    Normal = 0,

    /// <summary><c>flex-start</c>.</summary>
    FlexStart,

    /// <summary><c>flex-end</c>.</summary>
    FlexEnd,

    /// <summary><c>center</c>.</summary>
    Center,

    /// <summary><c>space-between</c>.</summary>
    SpaceBetween,

    /// <summary><c>space-around</c>.</summary>
    SpaceAround,

    /// <summary><c>space-evenly</c>.</summary>
    SpaceEvenly,

    /// <summary><c>stretch</c>.</summary>
    Stretch,

    /// <summary><c>start</c>: the start of the writing mode, not of the flex flow.</summary>
    Start,

    /// <summary><c>end</c>: the end of the writing mode, not of the flex flow.</summary>
    End,

    /// <summary><c>left</c>.</summary>
    Left,

    /// <summary><c>right</c>.</summary>
    Right,
}

/// <summary>CSS <c>align-items</c> and <c>align-self</c> keywords.</summary>
public enum ItemAlignment : byte
{
    /// <summary><c>auto</c> (align-self only): use the container's align-items. As align-items it means <c>normal</c>.</summary>
    Auto = 0,

    /// <summary><c>normal</c>, which behaves as <c>stretch</c> on a flex item.</summary>
    Normal,

    /// <summary><c>stretch</c>.</summary>
    Stretch,

    /// <summary><c>flex-start</c>.</summary>
    FlexStart,

    /// <summary><c>flex-end</c>.</summary>
    FlexEnd,

    /// <summary><c>center</c>.</summary>
    Center,

    /// <summary><c>baseline</c> (first baseline).</summary>
    Baseline,

    /// <summary><c>start</c>.</summary>
    Start,

    /// <summary><c>end</c>.</summary>
    End,
}

/// <summary>CSS <c>box-sizing</c>. <c>content-box</c> is the CSS initial value.</summary>
public enum BoxSizing : byte
{
    /// <summary><c>content-box</c>.</summary>
    ContentBox = 0,

    /// <summary><c>border-box</c>.</summary>
    BorderBox,
}

/// <summary>CSS <c>direction</c>, an inherited property.</summary>
public enum LayoutDirection : byte
{
    /// <summary>Not set on this node: take the parent's.</summary>
    Inherit = 0,

    /// <summary><c>ltr</c>.</summary>
    Ltr,

    /// <summary><c>rtl</c>.</summary>
    Rtl,
}

/// <summary>CSS <c>overflow</c>, for its one layout effect: a scroll container's automatic minimum size is zero.</summary>
public enum LayoutOverflow : byte
{
    /// <summary><c>visible</c>.</summary>
    Visible = 0,

    /// <summary><c>clip</c>.</summary>
    Clip,

    /// <summary><c>hidden</c>.</summary>
    Hidden,

    /// <summary><c>scroll</c>.</summary>
    Scroll,

    /// <summary><c>auto</c>.</summary>
    Auto,
}

/// <summary>
/// The layout style of one node: the supported CSS flexbox properties and nothing else, each behaving exactly as in CSS (ADR 0012, ADR 0020).
/// It is a plain unmanaged struct so it can become a Component. <see cref="Default"/> holds the CSS initial values, with the one difference
/// every node is a flex container, so <c>display</c> is <c>flex</c>. A property is supported only where it behaves as in CSS; a property
/// outside this list is not a layout property.
/// </summary>
public struct LayoutStyle
{
    /// <summary><c>display</c>.</summary>
    public LayoutDisplay Display;

    /// <summary><c>position</c>.</summary>
    public LayoutPosition Position;

    /// <summary><c>flex-direction</c>.</summary>
    public FlexDirection FlexDirection;

    /// <summary><c>flex-wrap</c>.</summary>
    public FlexWrap FlexWrap;

    /// <summary><c>justify-content</c>.</summary>
    public ContentAlignment JustifyContent;

    /// <summary><c>align-content</c>.</summary>
    public ContentAlignment AlignContent;

    /// <summary><c>align-items</c>.</summary>
    public ItemAlignment AlignItems;

    /// <summary><c>align-self</c>.</summary>
    public ItemAlignment AlignSelf;

    /// <summary><c>box-sizing</c>.</summary>
    public BoxSizing BoxSizing;

    /// <summary><c>direction</c> (inherited).</summary>
    public LayoutDirection Direction;

    /// <summary><c>overflow</c> (both axes).</summary>
    public LayoutOverflow Overflow;

    /// <summary><c>flex-grow</c>.</summary>
    public float FlexGrow;

    /// <summary><c>flex-shrink</c>.</summary>
    public float FlexShrink;

    /// <summary><c>flex-basis</c> (<c>auto</c> or a length; <c>content</c> is not supported).</summary>
    public Length FlexBasis;

    /// <summary><c>width</c>.</summary>
    public Length Width;

    /// <summary><c>height</c>.</summary>
    public Length Height;

    /// <summary><c>min-width</c>; <c>auto</c> is the automatic minimum size of a flex item.</summary>
    public Length MinWidth;

    /// <summary><c>min-height</c>; <c>auto</c> is the automatic minimum size of a flex item.</summary>
    public Length MinHeight;

    /// <summary><c>max-width</c>; <c>auto</c> means <c>none</c>.</summary>
    public Length MaxWidth;

    /// <summary><c>max-height</c>; <c>auto</c> means <c>none</c>.</summary>
    public Length MaxHeight;

    /// <summary><c>margin-*</c>.</summary>
    public Edges<Length> Margin;

    /// <summary><c>padding-*</c> (non-negative; <c>auto</c> is read as 0).</summary>
    public Edges<Length> Padding;

    /// <summary><c>border-*-width</c> in logical pixels (non-negative).</summary>
    public Edges<float> Border;

    /// <summary><c>left</c>, <c>top</c>, <c>right</c>, <c>bottom</c>.</summary>
    public Edges<Length> Inset;

    /// <summary><c>column-gap</c> (<c>auto</c> is <c>normal</c>, which is 0).</summary>
    public Length ColumnGap;

    /// <summary><c>row-gap</c> (<c>auto</c> is <c>normal</c>, which is 0).</summary>
    public Length RowGap;

    /// <summary><c>aspect-ratio</c> as width divided by height; 0 is <c>auto</c>.</summary>
    public float AspectRatio;

    /// <summary>The CSS initial values.</summary>
    public static LayoutStyle Default
    {
        get
        {
            var style = new LayoutStyle { FlexShrink = 1 };
            style.Margin.SetAll(Length.Px(0));
            return style;
        }
    }
}
