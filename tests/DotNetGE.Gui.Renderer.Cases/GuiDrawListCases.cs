using System.Linq;
using System.Numerics;
using DotNetGE.Assets;
using DotNetGE.Ecs;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Gui.Renderer.Cases;

/// <summary>
/// The draw-command list (ADR 0012, ADR 0020): what a tree of nodes becomes in screen space, which is the whole interface between the GUI and its Renderer. The Cases build real trees, lay them out with the
/// real pass and read the commands; the Theme gives every state a colour of its own, so a colour in a command says which look the node was drawn with.
/// </summary>
public static class GuiDrawListCases
{
    private static GuiDrawCommand BackgroundOf(System.Collections.Generic.List<GuiDrawCommand> commands, Entity node) =>
        Fixtures.Of(commands, node).First(c => c.Kind == GuiDrawKind.Rect);

    [Case]
    public static void A_button_is_drawn_in_the_look_of_its_state_and_a_disabled_node_wins_over_every_state()
    {
        var (world, root) = Fixtures.Tree();
        var button = GuiNodes.Create(world, root, GuiRole.Button, Fixtures.Row(40f));
        Fixtures.Layout(world);
        var themes = Fixtures.Themes();

        void Expect(GuiStateFlags state, bool enabled, Vector4 color, string why)
        {
            world.Get<GuiState>(button).Flags = state;
            GuiNodes.SetEnabled(world, button, enabled);
            Assert.Equal(color, BackgroundOf(Fixtures.Commands(world, themes), button).Color, why);
        }

        Expect(GuiStateFlags.None, true, Fixtures.Idle, "idle");
        Expect(GuiStateFlags.Hovered, true, Fixtures.Hover, "hovered");
        Expect(GuiStateFlags.Hovered | GuiStateFlags.Focused, true, Fixtures.Focus, "Focus shows over hover");
        Expect(GuiStateFlags.Hovered | GuiStateFlags.Focused | GuiStateFlags.Pressed, true, Fixtures.Press, "a press shows over Focus and hover");
        Expect(GuiStateFlags.Pressed | GuiStateFlags.Hovered, false, Fixtures.Off, "a disabled node shows its own look whatever the pointer does");
        world.Dispose();
    }

    [Case]
    public static void A_node_is_drawn_where_layout_put_it_scaled_to_physical_pixels_by_the_display_scale_and_the_root_scale()
    {
        var (world, root) = Fixtures.Tree(scale: 1.5f);
        GuiNodes.Create(world, root, GuiRole.Container, Fixtures.Row(20f));
        var second = GuiNodes.Create(world, root, GuiRole.Container, Fixtures.Row(40f));
        Fixtures.Layout(world);

        var plain = BackgroundOf(Fixtures.Commands(world, Fixtures.Themes(), displayScale: 1f), second).Bounds;
        var scaled = BackgroundOf(Fixtures.Commands(world, Fixtures.Themes(), displayScale: 2f), second).Bounds;

        Assert.Equal(new GuiPixelRect(0f, 30f, 300f, 60f), plain, "20 units down, 40 high, 200 wide, at the root's 1.5");
        Assert.Equal(new GuiPixelRect(0f, 60f, 600f, 120f), scaled, "the display scale of 2 multiplies it again");
        world.Dispose();
    }

    [Case]
    public static void Parents_draw_before_their_children_siblings_in_sibling_order_and_roots_in_increasing_order()
    {
        var world = new World();
        var late = GuiNodes.CreateRoot(world, 200f, 100f, Fixtures.Column(), order: 5);
        var early = GuiNodes.CreateRoot(world, 200f, 100f, Fixtures.Column(), order: 1);
        var behind = GuiNodes.Create(world, early, GuiRole.Container, Fixtures.Row(10f), sibling: 2);
        var front = GuiNodes.Create(world, early, GuiRole.Container, Fixtures.Stack(10f), sibling: 1);
        var inner = GuiNodes.Create(world, front, GuiRole.Container, Fixtures.Row(5f));
        Fixtures.Layout(world);

        var drawn = Fixtures.Commands(world, Fixtures.Themes()).Select(c => c.Node).ToList();

        Assert.SequenceEqual(new[] { early, front, inner, behind, late }, drawn, "root order first; then each node's own commands before its children, siblings by Sibling");
        world.Dispose();
    }

    [Case]
    public static void A_hidden_node_and_its_subtree_draw_nothing()
    {
        var (world, root) = Fixtures.Tree();
        var group = GuiNodes.Create(world, root, GuiRole.Container, Fixtures.Row(40f));
        var child = GuiNodes.Create(world, group, GuiRole.Container, Fixtures.Row(10f));
        Fixtures.Layout(world);
        GuiNodes.SetVisible(world, group, false);
        Fixtures.Layout(world);

        var nodes = Fixtures.Commands(world, Fixtures.Themes()).Select(c => c.Node).Distinct().ToList();

        Assert.SequenceEqual(new[] { root }, nodes);
        Assert.True(child != group);
        world.Dispose();
    }

    [Case]
    public static void A_look_override_tints_and_fades_the_node_and_everything_below_it()
    {
        var (world, root) = Fixtures.Tree();
        var group = GuiNodes.Create(world, root, GuiRole.Container, Fixtures.Stack(60f));
        var button = GuiNodes.Create(world, group, GuiRole.Button, Fixtures.Row(40f));
        world.Get<GuiLook>(group) = new GuiLook { Tint = new Vector4(0.5f, 1f, 1f, 1f), Opacity = 0.5f };
        Fixtures.Layout(world);

        var color = BackgroundOf(Fixtures.Commands(world, Fixtures.Themes()), button).Color;

        Assert.Equal(new Vector4(0.25f, 0.25f, 0.75f, 0.5f), color, "the idle look (0.5, 0.25, 0.75, 1) times the tint, with half the opacity");
        world.Dispose();
    }

    [Case]
    public static void A_node_can_name_a_Style_of_its_Theme_and_a_Style_the_Theme_lacks_falls_back_to_the_default_for_its_role()
    {
        var (world, root) = Fixtures.Tree();
        var named = GuiNodes.Create(world, root, GuiRole.Button, Fixtures.Row(20f));
        var unknown = GuiNodes.Create(world, root, GuiRole.Button, Fixtures.Row(20f));
        var theme = Fixtures.Theme(0);
        var warning = new GuiStyle(20, new GuiVisual(new Vector4(1f, 0.5f, 0f, 1f), Vector4.Zero, 0f, Fixtures.Ink, Fixtures.Fill));
        theme.Add(warning);
        world.Get<GuiLook>(named).Style = 20;
        world.Get<GuiLook>(unknown).Style = 999;
        Fixtures.Layout(world);

        var commands = Fixtures.Commands(world, new GuiThemeSet { Default = theme });

        Assert.Equal(new Vector4(1f, 0.5f, 0f, 1f), BackgroundOf(commands, named).Color);
        Assert.Equal(Fixtures.Idle, BackgroundOf(commands, unknown).Color);
        world.Dispose();
    }

    [Case]
    public static void A_root_takes_the_Theme_it_names_so_swapping_a_Theme_restyles_the_tree_and_an_unknown_Theme_is_the_default()
    {
        var (world, root) = Fixtures.Tree();
        var button = GuiNodes.Create(world, root, GuiRole.Button, Fixtures.Row(20f));
        Fixtures.Layout(world);
        var themes = Fixtures.Themes();
        themes.Add(Fixtures.OtherTheme(7));

        Assert.Equal(Fixtures.Idle, BackgroundOf(Fixtures.Commands(world, themes), button).Color, "Theme 0 is the default");
        world.Get<GuiRoot>(root).Theme = 7;
        Assert.Equal(new Vector4(0.875f, 0.125f, 0.125f, 1f), BackgroundOf(Fixtures.Commands(world, themes), button).Color, "Theme 7");
        world.Get<GuiRoot>(root).Theme = 42;
        Assert.Equal(Fixtures.Idle, BackgroundOf(Fixtures.Commands(world, themes), button).Color, "a Theme nobody added is the default, not an error");
        world.Dispose();
    }

    [Case]
    public static void A_border_is_four_rectangles_inside_the_edge()
    {
        var (world, root) = Fixtures.Tree();
        var button = GuiNodes.Create(world, root, GuiRole.Button, Fixtures.Row(40f));
        Fixtures.Layout(world);

        var rects = Fixtures.Of(Fixtures.Commands(world, Fixtures.Themes(borderWidth: 2f)), button).Select(c => c.Bounds).ToList();

        Assert.SequenceEqual(
            new[]
            {
                new GuiPixelRect(0f, 0f, 200f, 40f),
                new GuiPixelRect(0f, 0f, 200f, 2f),
                new GuiPixelRect(0f, 38f, 200f, 2f),
                new GuiPixelRect(0f, 2f, 2f, 36f),
                new GuiPixelRect(198f, 2f, 2f, 36f),
            },
            rects,
            "the fill, then the top, bottom, left and right edges");
        world.Dispose();
    }

    [Case]
    public static void A_slider_fills_by_its_value_and_a_toggle_shows_its_mark_only_when_it_is_on()
    {
        var (world, root) = Fixtures.Tree();
        var slider = GuiNodes.Create(world, root, GuiRole.Slider, Fixtures.Row(40f));
        var toggle = GuiNodes.Create(world, root, GuiRole.Toggle, Fixtures.Row(40f));
        world.Get<GuiValue>(slider) = new GuiValue { Value = 5f, Min = 0f, Max = 20f };
        Fixtures.Layout(world);
        var themes = Fixtures.Themes();

        var sliderRects = Fixtures.Of(Fixtures.Commands(world, themes), slider).Where(c => c.Color == Fixtures.Fill).Select(c => c.Bounds).ToList();
        Assert.SequenceEqual(new[] { new GuiPixelRect(0f, 0f, 50f, 40f) }, sliderRects, "a quarter of the width");

        var off = Fixtures.Of(Fixtures.Commands(world, themes), toggle).Where(c => c.Color == Fixtures.Fill).ToList();
        Assert.Equal(0, off.Count, "an off toggle has no mark");

        world.Get<GuiValue>(toggle).Value = 1f;
        var on = Fixtures.Of(Fixtures.Commands(world, themes), toggle).Where(c => c.Color == Fixtures.Fill).Select(c => c.Bounds).ToList();
        Assert.SequenceEqual(new[] { new GuiPixelRect(10f, 50f, 20f, 20f) }, on, "an on toggle's mark is the middle half of its square");
        world.Dispose();
    }

    [Case]
    public static void A_scroll_area_clips_what_it_holds_and_what_it_hides_entirely_makes_no_command()
    {
        var (world, root) = Fixtures.Tree();
        var area = GuiNodes.Create(world, root, GuiRole.ScrollArea, Column(60f));
        var items = new Entity[3];
        for (var i = 0; i < items.Length; i++)
        {
            items[i] = GuiNodes.Create(world, area, GuiRole.Button, Fixtures.Row(40f));
        }

        Fixtures.Layout(world);
        var themes = Fixtures.Themes();
        var areaBounds = new GuiPixelRect(0f, 0f, 200f, 60f);

        var top = Fixtures.Commands(world, themes);
        Assert.Equal(areaBounds, BackgroundOf(top, items[0]).Clip, "an item is clipped to the area");
        Assert.Equal(new GuiPixelRect(0f, 40f, 200f, 40f), BackgroundOf(top, items[1]).Bounds, "the half-visible item keeps its own rectangle; the geometry stage cuts it");
        Assert.Equal(0, Fixtures.Of(top, items[2]).Count, "the item at 80 to 120 is below the area: nothing to draw");
        Assert.True(BackgroundOf(top, area).Clip.Width > 1e6f, "the area's own background is clipped by nothing outside it");

        world.Get<GuiScroll>(area).Y = 40f;
        Fixtures.Layout(world);
        var scrolled = Fixtures.Commands(world, themes);
        Assert.Equal(0, Fixtures.Of(scrolled, items[0]).Count, "scrolled off the top");
        Assert.Equal(new GuiPixelRect(0f, 0f, 200f, 40f), BackgroundOf(scrolled, items[1]).Bounds);
        Assert.Equal(new GuiPixelRect(0f, 40f, 200f, 40f), BackgroundOf(scrolled, items[2]).Bounds);
        world.Dispose();

        static DotNetGE.Gui.Layout.LayoutStyle Column(float height)
        {
            var style = Fixtures.Row(height);
            style.FlexDirection = DotNetGE.Gui.Layout.FlexDirection.Column;
            return style;
        }
    }

    [Case]
    public static void A_scroll_area_with_more_content_than_room_draws_a_bar_whose_place_follows_the_offset()
    {
        var (world, root) = Fixtures.Tree();
        var area = GuiNodes.Create(world, root, GuiRole.ScrollArea, Row(60f));
        for (var i = 0; i < 3; i++)
        {
            GuiNodes.Create(world, area, GuiRole.Container, Fixtures.Row(40f));
        }

        Fixtures.Layout(world);
        var themes = Fixtures.Themes();

        GuiPixelRect Bar() => Fixtures.Of(Fixtures.Commands(world, themes), area).Last(c => c.Color == Fixtures.Fill).Bounds;

        // Content 120 in an area 60 high: the bar is half the height; the offset reaches 60, which puts the bar at the bottom.
        Assert.Equal(new GuiPixelRect(196f, 0f, 4f, 30f), Bar());
        world.Get<GuiScroll>(area).Y = 60f;
        Fixtures.Layout(world);
        Assert.Equal(new GuiPixelRect(196f, 30f, 4f, 30f), Bar());
        world.Dispose();

        static DotNetGE.Gui.Layout.LayoutStyle Row(float height)
        {
            var style = Fixtures.Row(height);
            style.FlexDirection = DotNetGE.Gui.Layout.FlexDirection.Column;
            return style;
        }
    }

    [Case]
    public static void Text_is_placed_by_the_role_of_its_node_at_the_physical_size_of_its_font()
    {
        var (world, root) = Fixtures.Tree();
        var label = GuiNodes.Create(world, root, GuiRole.Text, Fixtures.Row(20f));
        var button = GuiNodes.Create(world, root, GuiRole.Button, Fixtures.Row(20f));
        var input = GuiNodes.Create(world, root, GuiRole.TextInput, Fixtures.Row(20f));
        var big = GuiNodes.Create(world, root, GuiRole.Text, Fixtures.Row(20f));
        foreach (var node in new[] { label, button, input, big })
        {
            world.Add(node, new GuiText { Text = world.Text.Create("Hi") });
        }

        world.Get<GuiText>(big).Size = 24f;
        Fixtures.Layout(world);

        var commands = Fixtures.Commands(world, Fixtures.Themes(), displayScale: 2f);
        GuiDrawCommand TextOf(Entity node) => Fixtures.Of(commands, node).Single(c => c.Kind == GuiDrawKind.Text);

        Assert.Equal((GuiTextPlacement.TopLeft, true, 20f), (TextOf(label).Placement, TextOf(label).Wrap, TextOf(label).TextSize), "a label wraps at its width; the Style's 10 units are 20 pixels at scale 2");
        Assert.Equal((GuiTextPlacement.Center, false), (TextOf(button).Placement, TextOf(button).Wrap), "a button centres its text");
        Assert.Equal(GuiTextPlacement.MiddleLeft, TextOf(input).Placement, "an input starts at the left");
        Assert.Equal(new GuiPixelRect(8f, 88f, 384f, 24f), TextOf(input).Bounds, "the input is 40 to 60 units down and 200 wide, so 80 to 120 and 400 pixels; the Style's padding of 4 units is 8 pixels on every side");
        Assert.Equal(48f, TextOf(big).TextSize, "a node's own size is in logical units too");
        Assert.Equal(Fixtures.Ink, TextOf(label).Color);
        world.Dispose();
    }

    [Case]
    public static void An_image_node_asks_for_its_sprite_over_its_rectangle_with_its_tint_and_a_node_without_an_image_draws_none()
    {
        var (world, root) = Fixtures.Tree();
        var picture = GuiNodes.Create(world, root, GuiRole.Image, Fixtures.Row(40f));
        var empty = GuiNodes.Create(world, root, GuiRole.Image, Fixtures.Row(40f));
        var sprite = AssetId.FromPath("sprites/hero.atlas", "sprites/a");
        world.Add(picture, new GuiImage { Image = sprite, Tint = new Vector4(1f, 0.5f, 1f, 1f) });
        world.Add(empty, default(GuiImage));
        Fixtures.Layout(world);

        var commands = Fixtures.Commands(world, Fixtures.Themes());

        var image = Fixtures.Of(commands, picture).Single(c => c.Kind == GuiDrawKind.Image);
        Assert.Equal((sprite, new GuiPixelRect(0f, 0f, 200f, 40f), new Vector4(1f, 0.5f, 1f, 1f)), (image.Image, image.Bounds, image.Color));
        Assert.Equal(0, Fixtures.Of(commands, empty).Count(c => c.Kind == GuiDrawKind.Image));
        world.Dispose();
    }

    private static GuiPixelRect BoundsOf(World world, Entity node, GuiThemeSet? themes = null, float displayScale = 1f) =>
        BackgroundOf(Fixtures.Commands(world, themes ?? Fixtures.Themes(), displayScale), node).Bounds;

    [Case]
    public static void A_transform_offset_moves_the_node_and_its_subtree_in_physical_pixels_and_leaves_its_siblings()
    {
        var (world, root) = Fixtures.Tree();
        var moved = GuiNodes.Create(world, root, GuiRole.Container, Fixtures.Stack(40f));
        var inner = GuiNodes.Create(world, moved, GuiRole.Container, Fixtures.Row(10f));
        var other = GuiNodes.Create(world, root, GuiRole.Container, Fixtures.Row(40f));
        world.Add(moved, new GuiTransform { Offset = new Vector2(5f, 7f) });
        Fixtures.Layout(world);

        Assert.Equal(new GuiPixelRect(5f, 7f, 200f, 40f), BoundsOf(world, moved));
        Assert.Equal(new GuiPixelRect(5f, 7f, 200f, 10f), BoundsOf(world, inner), "the subtree goes with it");
        Assert.Equal(new GuiPixelRect(0f, 40f, 200f, 40f), BoundsOf(world, other), "a sibling stays");
        Assert.Equal(new GuiPixelRect(10f, 14f, 400f, 80f), BoundsOf(world, moved, displayScale: 2f), "the offset is in logical units, so the display scale multiplies it");
        world.Dispose();
    }

    [Case]
    public static void A_transform_scale_scales_about_the_centre_of_the_node_and_the_offset_moves_the_scaled_result()
    {
        var (world, root) = Fixtures.Tree();
        var node = GuiNodes.Create(world, root, GuiRole.Container, Fixtures.Stack(40f));
        var inner = GuiNodes.Create(world, node, GuiRole.Container, Fixtures.Row(10f));
        world.Add(node, new GuiTransform { Scale = new Vector2(0.5f, 2f) });
        Fixtures.Layout(world);

        Assert.Equal(new GuiPixelRect(50f, -20f, 100f, 80f), BoundsOf(world, node), "the 200 by 40 node about its centre (100, 20)");
        Assert.Equal(new GuiPixelRect(50f, -20f, 100f, 20f), BoundsOf(world, inner), "its child is scaled with it about the same centre");

        world.Get<GuiTransform>(node).Offset = new Vector2(3f, 4f);
        Assert.Equal(new GuiPixelRect(53f, -16f, 100f, 80f), BoundsOf(world, node), "the offset is added after the scale");
        world.Dispose();
    }

    [Case]
    public static void A_scale_of_zero_on_an_axis_counts_as_one_and_a_node_with_no_transform_is_drawn_where_layout_put_it()
    {
        var (world, root) = Fixtures.Tree();
        var plain = GuiNodes.Create(world, root, GuiRole.Container, Fixtures.Row(40f));
        var zeroed = GuiNodes.Create(world, root, GuiRole.Container, Fixtures.Row(40f));
        var half = GuiNodes.Create(world, root, GuiRole.Container, Fixtures.Row(20f));
        world.Add(zeroed, default(GuiTransform));
        world.Add(half, new GuiTransform { Scale = new Vector2(0.5f, 0f) });
        Fixtures.Layout(world);

        Assert.Equal(new GuiPixelRect(0f, 0f, 200f, 40f), BoundsOf(world, plain));
        Assert.Equal(new GuiPixelRect(0f, 40f, 200f, 40f), BoundsOf(world, zeroed), "the zero value is the identity");
        Assert.Equal(new GuiPixelRect(50f, 80f, 100f, 20f), BoundsOf(world, half), "only the X axis is scaled");
        world.Dispose();
    }

    [Case]
    public static void A_scaled_parent_scales_its_children_s_own_offsets_and_a_border_scales_with_the_node()
    {
        var (world, root) = Fixtures.Tree();
        var parent = GuiNodes.Create(world, root, GuiRole.Container, Fixtures.Stack(40f));
        var child = GuiNodes.Create(world, parent, GuiRole.Container, Fixtures.Row(10f));
        world.Add(parent, new GuiTransform { Scale = new Vector2(2f, 2f) });
        world.Add(child, new GuiTransform { Offset = new Vector2(1f, 1f) });
        Fixtures.Layout(world);

        Assert.Equal(new GuiPixelRect(-100f, -20f, 400f, 80f), BoundsOf(world, parent));
        Assert.Equal(new GuiPixelRect(-98f, -18f, 400f, 20f), BoundsOf(world, child), "the child's offset of 1 is moved on by the parent's scale of 2");

        var edges = Fixtures.Of(Fixtures.Commands(world, Fixtures.Themes(borderWidth: 1f)), parent).Select(c => c.Bounds).ToList();
        Assert.Equal(new GuiPixelRect(-100f, -20f, 400f, 2f), edges[1], "a border of 1 unit is 2 pixels thick on a node drawn twice as large");
        world.Dispose();
    }

    [Case]
    public static void A_scroll_area_clips_to_where_its_transform_draws_it()
    {
        var (world, root) = Fixtures.Tree();
        var area = GuiNodes.Create(world, root, GuiRole.ScrollArea, Fixtures.Stack(40f));
        var item = GuiNodes.Create(world, area, GuiRole.Container, Fixtures.Row(100f));
        world.Add(area, new GuiTransform { Offset = new Vector2(20f, 10f) });
        Fixtures.Layout(world);

        var command = BackgroundOf(Fixtures.Commands(world, Fixtures.Themes()), item);

        Assert.Equal(new GuiPixelRect(20f, 10f, 200f, 40f), command.Clip, "the area's clip is the rectangle it is drawn in");
        Assert.Equal(new GuiPixelRect(20f, 10f, 200f, 100f), command.Bounds);
        world.Dispose();
    }
}
