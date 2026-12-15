using System;
using System.Globalization;
using DotNetGE.Gui.Layout;

namespace DotNetGE.Gui.Cases;

/// <summary>Reads the inline CSS longhands the Oracle pages record into a <see cref="LayoutStyle"/>, on top of the page template of Yoga's gentest.</summary>
internal static class CssStyle
{
    /// <summary>
    /// The style an element has in the Oracle page before its inline declarations: <c>div { box-sizing: border-box; position: relative;
    /// display: flex; flex-direction: column; align-items: stretch; align-content: flex-start; justify-content: flex-start; flex-shrink: 0 }</c>.
    /// </summary>
    public static LayoutStyle Template()
    {
        var s = LayoutStyle.Default;
        s.BoxSizing = BoxSizing.BorderBox;
        s.Position = LayoutPosition.Relative;
        s.FlexDirection = FlexDirection.Column;
        s.AlignItems = ItemAlignment.Stretch;
        s.AlignContent = ContentAlignment.FlexStart;
        s.JustifyContent = ContentAlignment.FlexStart;
        s.FlexShrink = 0;
        return s;
    }

    public static void Apply(ref LayoutStyle s, string name, string value, bool rtl)
    {
        switch (name)
        {
            case "display":
                s.Display = value switch { "none" => LayoutDisplay.None, "contents" => LayoutDisplay.Contents, _ => LayoutDisplay.Flex };
                break;
            case "position":
                s.Position = value switch { "absolute" => LayoutPosition.Absolute, "relative" => LayoutPosition.Relative, _ => LayoutPosition.Static };
                break;
            case "flex-direction":
                s.FlexDirection = value switch
                {
                    "row" => FlexDirection.Row,
                    "row-reverse" => FlexDirection.RowReverse,
                    "column-reverse" => FlexDirection.ColumnReverse,
                    _ => FlexDirection.Column,
                };
                break;
            case "flex-wrap":
                s.FlexWrap = value switch { "wrap" => FlexWrap.Wrap, "wrap-reverse" => FlexWrap.WrapReverse, _ => FlexWrap.NoWrap };
                break;
            case "justify-content":
                s.JustifyContent = Content(value);
                break;
            case "align-content":
                s.AlignContent = Content(value);
                break;
            case "align-items":
                s.AlignItems = Item(value);
                break;
            case "align-self":
                s.AlignSelf = Item(value);
                break;
            case "box-sizing":
                s.BoxSizing = value == "border-box" ? BoxSizing.BorderBox : BoxSizing.ContentBox;
                break;
            case "overflow-x":
            case "overflow-y":
                s.Overflow = value switch
                {
                    "hidden" => LayoutOverflow.Hidden,
                    "scroll" => LayoutOverflow.Scroll,
                    "auto" => LayoutOverflow.Auto,
                    "clip" => LayoutOverflow.Clip,
                    _ => LayoutOverflow.Visible,
                };
                break;
            case "flex-grow":
                s.FlexGrow = Num(value);
                break;
            case "flex-shrink":
                s.FlexShrink = Num(value);
                break;
            case "flex-basis":
                s.FlexBasis = Len(value);
                break;
            case "width":
                s.Width = Len(value);
                break;
            case "height":
                s.Height = Len(value);
                break;
            case "min-width":
                s.MinWidth = Len(value);
                break;
            case "min-height":
                s.MinHeight = Len(value);
                break;
            case "max-width":
                s.MaxWidth = Len(value);
                break;
            case "max-height":
                s.MaxHeight = Len(value);
                break;
            case "margin-left":
                s.Margin.Left = Len(value);
                break;
            case "margin-right":
                s.Margin.Right = Len(value);
                break;
            case "margin-top":
            case "margin-block-start":
                s.Margin.Top = Len(value);
                break;
            case "margin-bottom":
            case "margin-block-end":
                s.Margin.Bottom = Len(value);
                break;
            case "margin-inline-start":
                if (rtl)
                {
                    s.Margin.Right = Len(value);
                }
                else
                {
                    s.Margin.Left = Len(value);
                }

                break;
            case "margin-inline-end":
                if (rtl)
                {
                    s.Margin.Left = Len(value);
                }
                else
                {
                    s.Margin.Right = Len(value);
                }

                break;
            case "padding-left":
                s.Padding.Left = Len(value);
                break;
            case "padding-right":
                s.Padding.Right = Len(value);
                break;
            case "padding-top":
                s.Padding.Top = Len(value);
                break;
            case "padding-bottom":
                s.Padding.Bottom = Len(value);
                break;
            case "border-left-width":
                s.Border.Left = Len(value).Value;
                break;
            case "border-right-width":
                s.Border.Right = Len(value).Value;
                break;
            case "border-top-width":
                s.Border.Top = Len(value).Value;
                break;
            case "border-bottom-width":
                s.Border.Bottom = Len(value).Value;
                break;
            case "left":
                s.Inset.Left = Len(value);
                break;
            case "right":
                s.Inset.Right = Len(value);
                break;
            case "top":
                s.Inset.Top = Len(value);
                break;
            case "bottom":
                s.Inset.Bottom = Len(value);
                break;
            case "column-gap":
                s.ColumnGap = Len(value);
                break;
            case "row-gap":
                s.RowGap = Len(value);
                break;
            case "aspect-ratio":
                s.AspectRatio = Ratio(value);
                break;
        }
    }

    private static float Num(string v) => float.Parse(v, NumberStyles.Float, CultureInfo.InvariantCulture);

    private static Length Len(string v)
    {
        v = v.Trim();
        if (v is "auto" or "none" or "normal")
        {
            return Length.Auto;
        }

        if (v.EndsWith('%'))
        {
            return Length.Percent(Num(v[..^1]));
        }

        if (v.EndsWith("px", StringComparison.Ordinal))
        {
            return Length.Px(Num(v[..^2]));
        }

        return Length.Px(Num(v));
    }

    private static float Ratio(string v)
    {
        v = v.Trim();
        if (v == "auto")
        {
            return 0;
        }

        var slash = v.IndexOf('/');
        var a = Num(slash < 0 ? v : v[..slash]);
        var b = slash < 0 ? 1 : Num(v[(slash + 1)..]);
        return a <= 0 || b <= 0 ? 0 : a / b;
    }

    private static ContentAlignment Content(string v) => v switch
    {
        "flex-start" => ContentAlignment.FlexStart,
        "flex-end" => ContentAlignment.FlexEnd,
        "center" => ContentAlignment.Center,
        "space-between" => ContentAlignment.SpaceBetween,
        "space-around" => ContentAlignment.SpaceAround,
        "space-evenly" => ContentAlignment.SpaceEvenly,
        "stretch" => ContentAlignment.Stretch,
        "start" => ContentAlignment.Start,
        "end" => ContentAlignment.End,
        "left" => ContentAlignment.Left,
        "right" => ContentAlignment.Right,
        _ => ContentAlignment.Normal,
    };

    private static ItemAlignment Item(string v) => v switch
    {
        "flex-start" => ItemAlignment.FlexStart,
        "flex-end" => ItemAlignment.FlexEnd,
        "center" => ItemAlignment.Center,
        "stretch" => ItemAlignment.Stretch,
        "baseline" => ItemAlignment.Baseline,
        "start" => ItemAlignment.Start,
        "end" => ItemAlignment.End,
        "normal" => ItemAlignment.Normal,
        _ => ItemAlignment.Auto,
    };
}
