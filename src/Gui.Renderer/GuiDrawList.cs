using System;
using System.Collections.Generic;
using System.Numerics;
using DotNetGE.Ecs;

namespace DotNetGE.Gui.Renderer;

/// <summary>
/// Makes the draw-command list of a World's GUI trees (ADR 0012). It is a pure function of the World, the Themes and the display scale: it reads the <see cref="GuiRect"/> the layout pass wrote,
/// the node's role, state, value and look, and says what to draw in physical pixels. Roots are drawn in increasing <see cref="GuiRoot.Order"/>; a node draws its own parts and then its children
/// in sibling order, so a later sibling is over an earlier one. A Scroll Area clips its children to its rectangle; a hidden node and its subtree draw nothing; <see cref="GuiLook.Tint"/> and
/// <see cref="GuiLook.Opacity"/> apply to the node and everything below it.
/// </summary>
[UnstableApi]
public static class GuiDrawList
{
    /// <summary>The width of a Scroll Area's bar and of a Slider's thumb, in logical units.</summary>
    public const float BarWidth = 4f;

    /// <summary>The side of the mark of an "on" Toggle and the inset of a Slider or Progress Bar's fill, as a fraction of the node's smaller side.</summary>
    private const float MarkInset = 0.25f;

    /// <summary>Appends the commands for every GUI tree of <paramref name="world"/> to <paramref name="commands"/>.</summary>
    /// <param name="world">The World.</param>
    /// <param name="themes">The Themes; a root names one by <see cref="GuiRoot.Theme"/>.</param>
    /// <param name="displayScale">Physical pixels per logical unit of the Surface; 0 counts as 1. A root's own <see cref="GuiRoot.Scale"/> multiplies it.</param>
    /// <param name="commands">Where the commands go.</param>
    public static void Build(World world, GuiThemeSet themes, float displayScale, List<GuiDrawCommand> commands)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(themes);
        ArgumentNullException.ThrowIfNull(commands);
        var index = GuiTreeIndex.Build(world);
        var roots = new List<Entity>(index.Roots);
        var order = new Dictionary<Entity, int>(roots.Count);
        foreach (var root in roots)
        {
            order[root] = world.Get<GuiRoot>(root).Order;
        }

        // A stable sort by Order: roots arrive in creation order, and ties keep it.
        for (var i = 1; i < roots.Count; i++)
        {
            var item = roots[i];
            var j = i - 1;
            while (j >= 0 && order[roots[j]] > order[item])
            {
                roots[j + 1] = roots[j];
                j--;
            }

            roots[j + 1] = item;
        }

        foreach (var root in roots)
        {
            var data = world.Get<GuiRoot>(root);
            var factor = (displayScale > 0f ? displayScale : 1f) * (data.Scale > 0f ? data.Scale : 1f);
            var everywhere = new GuiPixelRect(float.MinValue / 4f, float.MinValue / 4f, float.MaxValue / 2f, float.MaxValue / 2f);
            var context = new Context(world, index, themes.Get(data.Theme), factor, commands);
            Visit(context, root, everywhere, Vector4.One, 1f, Placement.Identity);
        }
    }

    private static void Visit(Context context, Entity node, GuiPixelRect clip, Vector4 inheritedTint, float inheritedOpacity, Placement inherited)
    {
        var world = context.World;
        var info = context.Index.Nodes[node];
        if ((info.Node.Flags & GuiNodeFlags.Hidden) != 0)
        {
            return;
        }

        var look = world.Has<GuiLook>(node) ? world.Get<GuiLook>(node) : default;
        var tint = inheritedTint * (look.Tint == Vector4.Zero ? Vector4.One : look.Tint);
        var opacity = inheritedOpacity * (look.Opacity > 0f ? Math.Min(look.Opacity, 1f) : 1f);
        var rect = world.Get<GuiRect>(node);
        var layout = new GuiPixelRect(rect.X * context.Factor, rect.Y * context.Factor, rect.Width * context.Factor, rect.Height * context.Factor);
        var placement = world.Has<GuiTransform>(node) ? Placement.Of(world.Get<GuiTransform>(node), layout, context.Factor, inherited) : inherited;
        var bounds = placement.Apply(layout);

        // Sizes that are not a rectangle (border widths, font sizes, the scroll bar) follow the smaller scale of the node, so a scaled node keeps its look.
        var factor = context.Factor * placement.Uniform;
        var childClip = clip;
        if (!bounds.IsEmpty)
        {
            var flags = world.Has<GuiState>(node) ? world.Get<GuiState>(node).Flags : GuiStateFlags.None;
            var disabled = (info.Node.Flags & GuiNodeFlags.Disabled) != 0;
            var style = context.Theme.Resolve(info.Node.Role, look.Style);
            var visual = style.Resolve(flags, disabled);
            var tinted = new Painter(context, node, clip, tint, opacity);
            DrawSelf(context, tinted, node, info.Node.Role, bounds, style, visual, factor, ref childClip);
        }

        foreach (var child in context.Index.ChildrenOf(node))
        {
            Visit(context, child, childClip, tint, opacity, placement);
        }

        if (info.Node.Role == GuiRole.ScrollArea && !bounds.IsEmpty && world.Has<GuiScroll>(node))
        {
            DrawScrollBar(new Painter(context, node, clip, tint, opacity), world.Get<GuiScroll>(node), bounds, context.Theme.Resolve(info.Node.Role, look.Style), factor);
        }
    }

    private static void DrawSelf(Context context, Painter paint, Entity node, GuiRole role, GuiPixelRect bounds, GuiStyle style, GuiVisual visual, float factor, ref GuiPixelRect childClip)
    {
        var world = context.World;
        paint.Fill(bounds, visual.Background);
        paint.Border(bounds, visual.Border, visual.BorderWidth * factor);
        var inner = Inset(bounds, visual.BorderWidth * factor);
        var text = world.Has<GuiText>(node) ? world.Get<GuiText>(node) : default;
        var size = (text.Size > 0f ? text.Size : style.FontSize) * factor;
        switch (role)
        {
            case GuiRole.Text:
                paint.Text(bounds, text, style.Font, size, visual.Foreground, GuiTextPlacement.TopLeft, wrap: true);
                break;
            case GuiRole.Image:
                if (world.Has<GuiImage>(node) && !world.Get<GuiImage>(node).Image.IsNull)
                {
                    var image = world.Get<GuiImage>(node);
                    paint.Image(bounds, image.Image, image.Tint == Vector4.Zero ? Vector4.One : image.Tint);
                }

                break;
            case GuiRole.Button:
                paint.Text(inner, text, style.Font, size, visual.Foreground, GuiTextPlacement.Center, wrap: false);
                break;
            case GuiRole.Toggle:
                var value = world.Has<GuiValue>(node) ? world.Get<GuiValue>(node) : default;
                if (value.Value > value.Min + ((value.Max - value.Min) * 0.5f))
                {
                    var side = Math.Min(inner.Width, inner.Height);
                    var mark = Inset(new GuiPixelRect(inner.X, inner.Y, side, side), side * MarkInset);
                    paint.Fill(mark, visual.Accent);
                }

                paint.Text(Inset(inner, style.Padding * factor), text, style.Font, size, visual.Foreground, GuiTextPlacement.Center, wrap: false);
                break;
            case GuiRole.Slider:
            case GuiRole.ProgressBar:
                var range = world.Has<GuiValue>(node) ? world.Get<GuiValue>(node) : default;
                var span = range.Max - range.Min;
                var fraction = span > 0f ? Math.Clamp((range.Value - range.Min) / span, 0f, 1f) : 0f;
                var track = inner;
                var filled = new GuiPixelRect(track.X, track.Y, track.Width * fraction, track.Height);
                paint.Fill(filled, visual.Accent);
                if (role == GuiRole.Slider)
                {
                    var thumbWidth = BarWidth * factor;
                    var thumbX = Math.Clamp(track.X + (track.Width * fraction) - (thumbWidth * 0.5f), track.X, Math.Max(track.X, track.Right - thumbWidth));
                    paint.Fill(new GuiPixelRect(thumbX, track.Y, thumbWidth, track.Height), visual.Foreground);
                }

                break;
            case GuiRole.TextInput:
                paint.Text(Inset(inner, style.Padding * factor), text, style.Font, size, visual.Foreground, GuiTextPlacement.MiddleLeft, wrap: false);
                break;
            case GuiRole.ScrollArea:
                childClip = childClip.Intersect(bounds);
                break;
        }
    }

    private static void DrawScrollBar(Painter paint, GuiScroll scroll, GuiPixelRect bounds, GuiStyle style, float factor)
    {
        if (scroll.ContentHeight <= 0f || scroll.ContentHeight <= bounds.Height / factor)
        {
            return;
        }

        var visible = bounds.Height / (scroll.ContentHeight * factor);
        var thumbHeight = Math.Max(bounds.Height * visible, Math.Min(bounds.Height, 12f * factor));
        var scrollable = scroll.ContentHeight - (bounds.Height / factor);
        var travel = bounds.Height - thumbHeight;
        var top = scrollable > 0f ? travel * Math.Clamp(scroll.Y / scrollable, 0f, 1f) : 0f;
        var width = BarWidth * factor;
        paint.Fill(new GuiPixelRect(bounds.Right - width, bounds.Y + top, width, thumbHeight), style.Normal.Accent);
    }

    private static GuiPixelRect Inset(GuiPixelRect rect, float by)
    {
        var width = Math.Max(0f, rect.Width - (2f * by));
        var height = Math.Max(0f, rect.Height - (2f * by));
        return new GuiPixelRect(rect.X + by, rect.Y + by, width, height);
    }

    /// <summary>
    /// Where a node and its subtree are drawn relative to where layout put them: every x becomes <c>x * ScaleX + MoveX</c> and every y <c>y * ScaleY + MoveY</c>, in physical pixels. A node's own
    /// <see cref="GuiTransform"/> scales about its centre and then moves, and its parents' placements apply after it, so a scaled parent scales its children's own offsets too.
    /// </summary>
    private readonly record struct Placement(float ScaleX, float ScaleY, float MoveX, float MoveY)
    {
        public static Placement Identity => new(1f, 1f, 0f, 0f);

        /// <summary>The smaller of the two scales: what a size that is not a rectangle is multiplied by.</summary>
        public float Uniform => Math.Min(ScaleX, ScaleY);

        public static Placement Of(GuiTransform transform, GuiPixelRect layout, float factor, Placement parent)
        {
            var sx = transform.Scale.X > 0f ? transform.Scale.X : 1f;
            var sy = transform.Scale.Y > 0f ? transform.Scale.Y : 1f;
            var cx = layout.X + (layout.Width * 0.5f);
            var cy = layout.Y + (layout.Height * 0.5f);
            var mx = cx - (sx * cx) + (transform.Offset.X * factor);
            var my = cy - (sy * cy) + (transform.Offset.Y * factor);

            // The node's own placement first, then the parent's: parent(own(x)) = parent.Scale * (sx * x + mx) + parent.Move.
            return new Placement(parent.ScaleX * sx, parent.ScaleY * sy, (parent.ScaleX * mx) + parent.MoveX, (parent.ScaleY * my) + parent.MoveY);
        }

        public GuiPixelRect Apply(GuiPixelRect rect) => new((rect.X * ScaleX) + MoveX, (rect.Y * ScaleY) + MoveY, rect.Width * ScaleX, rect.Height * ScaleY);
    }

    private sealed class Context(World world, GuiTreeIndex index, GuiTheme theme, float factor, List<GuiDrawCommand> commands)
    {
        public World World { get; } = world;

        public GuiTreeIndex Index { get; } = index;

        public GuiTheme Theme { get; } = theme;

        public float Factor { get; } = factor;

        public List<GuiDrawCommand> Commands { get; } = commands;
    }

    /// <summary>Adds commands for one node: it applies the node's inherited tint and opacity and drops what the clip hides entirely.</summary>
    private readonly struct Painter(Context context, Entity node, GuiPixelRect clip, Vector4 tint, float opacity)
    {
        public void Fill(GuiPixelRect rect, Vector4 color)
        {
            var final = Colour(color);
            if (final.W <= 0f || rect.IsEmpty || rect.Intersect(clip).IsEmpty)
            {
                return;
            }

            context.Commands.Add(new GuiDrawCommand(GuiDrawKind.Rect, node, rect, clip, final));
        }

        public void Border(GuiPixelRect rect, Vector4 color, float width)
        {
            if (width <= 0f || color.W <= 0f)
            {
                return;
            }

            var w = Math.Min(width, Math.Min(rect.Width, rect.Height) * 0.5f);
            Fill(new GuiPixelRect(rect.X, rect.Y, rect.Width, w), color);
            Fill(new GuiPixelRect(rect.X, rect.Bottom - w, rect.Width, w), color);
            Fill(new GuiPixelRect(rect.X, rect.Y + w, w, rect.Height - (2f * w)), color);
            Fill(new GuiPixelRect(rect.Right - w, rect.Y + w, w, rect.Height - (2f * w)), color);
        }

        public void Image(GuiPixelRect rect, DotNetGE.Assets.AssetId image, Vector4 color)
        {
            var final = Colour(color);
            if (final.W <= 0f || rect.IsEmpty || rect.Intersect(clip).IsEmpty)
            {
                return;
            }

            context.Commands.Add(new GuiDrawCommand(GuiDrawKind.Image, node, rect, clip, final, Image: image));
        }

        public void Text(GuiPixelRect rect, GuiText text, ulong font, float size, Vector4 color, GuiTextPlacement placement, bool wrap)
        {
            var final = Colour(color);
            if (text.Text.IsNone || size <= 0f || final.W <= 0f || rect.IsEmpty || rect.Intersect(clip).IsEmpty)
            {
                return;
            }

            context.Commands.Add(new GuiDrawCommand(GuiDrawKind.Text, node, rect, clip, final, Text: text.Text, Font: font, TextSize: size, Placement: placement, Wrap: wrap));
        }

        private Vector4 Colour(Vector4 color)
        {
            var multiplied = color * tint;
            return new Vector4(multiplied.X, multiplied.Y, multiplied.Z, multiplied.W * opacity);
        }
    }
}
