using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Content.Cases;
using DotNetGE.Ecs;
using DotNetGE.Graphics.Cases;
using DotNetGE.Gui.Layout;

namespace DotNetGE.Gui.Renderer.Cases;

/// <summary>The menus and Themes the GUI Renderer Cases look at. Every colour is a short binary fraction, so tints and opacities multiply exactly and Cases compare colours as they are.</summary>
internal static class Fixtures
{
    public static readonly Vector4 Idle = new(0.5f, 0.25f, 0.75f, 1f);
    public static readonly Vector4 Hover = new(0.25f, 0.5f, 0.75f, 1f);
    public static readonly Vector4 Press = new(0.75f, 0.5f, 0.25f, 1f);
    public static readonly Vector4 Focus = new(0.25f, 0.75f, 0.5f, 1f);
    public static readonly Vector4 Off = new(0.5f, 0.5f, 0.5f, 0.5f);
    public static readonly Vector4 Ink = new(1f, 0.5f, 0.25f, 1f);
    public static readonly Vector4 Fill = new(0.125f, 0.875f, 0.5f, 1f);

    /// <summary>A Theme whose one Style gives a different background to each state, no border, and a distinct ink and fill, so a Case can tell which look was picked.</summary>
    public static GuiTheme Theme(ulong id, float borderWidth = 0f)
    {
        GuiVisual Look(Vector4 background) => new(background, Vector4.One, borderWidth, Ink, Fill);
        var style = new GuiStyle(10, Look(Idle))
        {
            Hovered = Look(Hover),
            Pressed = Look(Press),
            Focused = Look(Focus),
            Disabled = Look(Off),
            FontSize = 10f,
            Padding = 4f,
        };
        return new GuiTheme(id, style);
    }

    /// <summary>A second Theme: the same shape in other colours.</summary>
    public static GuiTheme OtherTheme(ulong id)
    {
        var other = new Vector4(0.875f, 0.125f, 0.125f, 1f);
        var style = new GuiStyle(10, new GuiVisual(other, Vector4.Zero, 0f, Ink, Fill));
        return new GuiTheme(id, style);
    }

    public static GuiThemeSet Themes(float borderWidth = 0f) => new() { Default = Theme(0, borderWidth) };

    /// <summary>A clip that clips nothing the 200 by 100 target shows.</summary>
    public static readonly GuiPixelRect Unclipped = new(-1e7f, -1e7f, 2e7f, 2e7f);

    /// <summary>Two opaque images on one page: a is 20 by 12 and b is 9 by 17.</summary>
    public static SpriteRig OnePage()
    {
        var files = new MemoryFiles().AddPng("sprites/a.png", 20, 12, 1).AddPng("sprites/b.png", 9, 17, 2);
        return SpriteRig.Load("{ \"images\": [\"sprites/\"] }", TextureCompression.None, files);
    }

    public static AssetId SpriteId(string name) => AssetId.FromPath(SpriteRig.AtlasPath, name);

    public static GuiDrawCommand Solid(GuiPixelRect bounds, Vector4 color, GuiPixelRect? clip = null) =>
        new(GuiDrawKind.Rect, default, bounds, clip ?? Unclipped, color);

    public static GuiDrawCommand Picture(AssetId image, GuiPixelRect bounds, Vector4 tint, GuiPixelRect? clip = null) =>
        new(GuiDrawKind.Image, default, bounds, clip ?? Unclipped, tint, Image: image);

    public static GuiDrawCommand Words(TextHandle text, GuiPixelRect bounds, Vector4 color, float size, GuiPixelRect? clip = null, GuiTextPlacement placement = GuiTextPlacement.TopLeft) =>
        new(GuiDrawKind.Text, default, bounds, clip ?? Unclipped, color, Text: text, TextSize: size, Placement: placement);

    /// <summary>Text that is carried by the command itself rather than stored in the World: what a Service with no World of its own (the Debug UI) draws.</summary>
    public static GuiDrawCommand Literal(string text, GuiPixelRect bounds, Vector4 color, float size, GuiPixelRect? clip = null, GuiTextPlacement placement = GuiTextPlacement.TopLeft) =>
        new(GuiDrawKind.Text, default, bounds, clip ?? Unclipped, color, TextSize: size, Placement: placement, Literal: new TextValue(text));

    public static LayoutStyle Row(float height)
    {
        var style = LayoutStyle.Default;
        style.Height = Length.Px(height);
        style.FlexShrink = 0f;
        return style;
    }

    /// <summary>A node of that height that stacks its children vertically, so a child with no size of its own is as wide as it.</summary>
    public static LayoutStyle Stack(float height)
    {
        var style = Row(height);
        style.FlexDirection = FlexDirection.Column;
        return style;
    }

    public static LayoutStyle Column()
    {
        var style = LayoutStyle.Default;
        style.FlexDirection = FlexDirection.Column;
        return style;
    }

    /// <summary>A 200 by 100 tree: a column root with the nodes the Case adds, laid out.</summary>
    public static (World World, Entity Root) Tree(float width = 200f, float height = 100f, float scale = 1f, int order = 0)
    {
        var world = new World();
        var root = GuiNodes.CreateRoot(world, width, height, Column(), scale, order);
        return (world, root);
    }

    public static void Layout(World world) => GuiLayoutPass.Compute(world, 200f, 100f);

    public static List<GuiDrawCommand> Commands(World world, GuiThemeSet themes, float displayScale = 1f)
    {
        var commands = new List<GuiDrawCommand>();
        GuiDrawList.Build(world, themes, displayScale, commands);
        return commands;
    }

    /// <summary>The commands a node made, in order.</summary>
    public static List<GuiDrawCommand> Of(IEnumerable<GuiDrawCommand> commands, Entity node) => commands.Where(c => c.Node == node).ToList();
}
