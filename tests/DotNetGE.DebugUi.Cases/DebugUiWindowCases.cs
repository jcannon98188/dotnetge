using System.Collections.Generic;
using DotNetGE.DebugUi;
using DotNetGE.Ecs;
using DotNetGE.Gui.Renderer;
using DotNetGE.Testing.Cases;

namespace DotNetGE.DebugUi.Cases;

/// <summary>
/// What the Debug UI draws for a panel (ADR 0012): the draw commands one panel makes, with the metrics worked out by hand from the layout the service documents (logical units times the
/// display scale: a 20 high title bar, 6 of padding, 16 high rows of 12 point text). The expected rectangles are literals, not recomputed from the service's own constants.
/// </summary>
public static class DebugUiWindowCases
{
    [Case]
    public static void A_hidden_Debug_UI_draws_nothing()
    {
        var ui = new DebugUiService { Font = 7 };
        ui.AddPanel("test", "Test", frame => frame.Label("hello"), x: 10, y: 20, width: 100);

        var commands = Draw(ui, 1f);

        Assert.Equal(0, commands.Count);
    }

    [Case]
    public static void A_visible_panel_is_a_background_a_title_bar_the_title_and_its_rows_in_order()
    {
        var ui = new DebugUiService { Font = 7, Visible = true };
        ui.AddPanel("test", "Test", frame => frame.Label("hello"), x: 10, y: 20, width: 100);

        var commands = Draw(ui, 1f);

        Assert.Equal(4, commands.Count);
        var window = new GuiPixelRect(10, 20, 100, 48);
        Assert.Equal(GuiDrawKind.Rect, commands[0].Kind);
        Assert.Equal(window, commands[0].Bounds);
        Assert.Equal(GuiDrawKind.Rect, commands[1].Kind);
        Assert.Equal(new GuiPixelRect(10, 20, 100, 20), commands[1].Bounds);
        Assert.NotEqual(commands[0].Color, commands[1].Color, "the title bar is told apart from the body");
        Assert.Equal(GuiDrawKind.Text, commands[2].Kind);
        Assert.Equal("- Test", commands[2].Literal!.Text);
        Assert.Equal(new GuiPixelRect(16, 20, 88, 20), commands[2].Bounds);
        Assert.Equal(GuiTextPlacement.MiddleLeft, commands[2].Placement);
        Assert.Equal(GuiDrawKind.Text, commands[3].Kind);
        Assert.Equal("hello", commands[3].Literal!.Text);
        Assert.Equal(new GuiPixelRect(16, 46, 88, 16), commands[3].Bounds);
        foreach (var command in commands)
        {
            Assert.Equal(window, command.Clip, "nothing is drawn outside the window");
            Assert.True(command.Node.IsNull, "the Debug UI has no nodes");
        }

        Assert.Equal(7ul, commands[3].Font);
        Assert.Equal(12f, commands[3].TextSize);
    }

    [Case]
    public static void Every_measure_of_a_panel_is_multiplied_by_the_display_scale()
    {
        var ui = new DebugUiService { Font = 7, Visible = true };
        ui.AddPanel("test", "Test", frame => frame.Label("hello"), x: 10, y: 20, width: 100);

        var commands = Draw(ui, 2f);

        Assert.Equal(new GuiPixelRect(20, 40, 200, 96), commands[0].Bounds);
        Assert.Equal(new GuiPixelRect(20, 40, 200, 40), commands[1].Bounds);
        Assert.Equal(new GuiPixelRect(32, 92, 176, 32), commands[3].Bounds);
        Assert.Equal(24f, commands[3].TextSize);
    }

    [Case]
    public static void Rows_stack_downwards_a_row_after_the_last()
    {
        var ui = new DebugUiService { Font = 7, Visible = true };
        ui.AddPanel("test", "Test", frame =>
        {
            frame.Label("one");
            frame.Label("two");
            frame.Label("three");
        }, x: 0, y: 0, width: 100);

        var commands = Draw(ui, 1f);

        Assert.Equal(new GuiPixelRect(0, 0, 100, 20 + 6 + 48 + 6), commands[0].Bounds);
        Assert.Equal(new GuiPixelRect(6, 26, 88, 16), commands[3].Bounds);
        Assert.Equal(new GuiPixelRect(6, 42, 88, 16), commands[4].Bounds);
        Assert.Equal(new GuiPixelRect(6, 58, 88, 16), commands[5].Bounds);
    }

    [Case]
    public static void A_collapsed_panel_is_only_its_title_bar_and_says_so()
    {
        var ui = new DebugUiService { Font = 7, Visible = true };
        ui.AddPanel("test", "Test", frame => frame.Label("hello"), x: 10, y: 20, width: 100);
        ui.SetCollapsed("test", true);

        var commands = Draw(ui, 1f);

        Assert.True(ui.IsCollapsed("test"));
        Assert.Equal(3, commands.Count);
        Assert.Equal(new GuiPixelRect(10, 20, 100, 20), commands[0].Bounds);
        Assert.Equal("+ Test", commands[2].Literal!.Text);
    }

    [Case]
    public static void Panels_are_drawn_in_the_order_they_were_added_each_over_the_last()
    {
        var ui = new DebugUiService { Font = 7, Visible = true };
        ui.AddPanel("a", "A", frame => frame.Label("a"), x: 0, y: 0, width: 100);
        ui.AddPanel("b", "B", frame => frame.Label("b"), x: 50, y: 0, width: 100);

        var commands = Draw(ui, 1f);

        Assert.Equal(8, commands.Count);
        Assert.Equal("- A", commands[2].Literal!.Text);
        Assert.Equal("- B", commands[6].Literal!.Text);
        Assert.Equal(new GuiPixelRect(50, 0, 100, 48), commands[4].Bounds);
    }

    [Case]
    public static void A_button_is_a_row_with_a_body_and_the_highlighted_one_has_another_colour()
    {
        var ui = new DebugUiService { Font = 7, Visible = true };
        ui.AddPanel("test", "Test", frame =>
        {
            frame.Button("go", "Go");
            frame.Button("stop", "Stop", highlighted: true);
        }, x: 0, y: 0, width: 100);

        var commands = Draw(ui, 1f);

        Assert.Equal(7, commands.Count);
        Assert.Equal(GuiDrawKind.Rect, commands[3].Kind);
        Assert.Equal(new GuiPixelRect(6, 26, 88, 16), commands[3].Bounds);
        Assert.Equal(new GuiPixelRect(10, 26, 80, 16), commands[4].Bounds);
        Assert.Equal("Go", commands[4].Literal!.Text);
        Assert.Equal(new GuiPixelRect(6, 42, 88, 16), commands[5].Bounds);
        Assert.Equal("Stop", commands[6].Literal!.Text);
        Assert.NotEqual(commands[3].Color, commands[5].Color, "a highlighted button is told apart");
    }

    [Case]
    public static void A_graph_is_a_backing_rectangle_and_one_bar_per_value_as_tall_as_its_share_of_the_maximum()
    {
        var ui = new DebugUiService { Font = 7, Visible = true };
        ui.AddPanel("test", "Test", frame => frame.Graph([10f, 20f, 40f, 80f], max: 40f), x: 0, y: 0, width: 100);

        var commands = Draw(ui, 1f);

        Assert.Equal(3 + 1 + 4, commands.Count);
        Assert.Equal(new GuiPixelRect(0, 0, 100, 20 + 6 + 40 + 6), commands[0].Bounds);
        Assert.Equal(new GuiPixelRect(6, 26, 88, 40), commands[3].Bounds);
        Assert.Equal(new GuiPixelRect(6, 56, 22, 10), commands[4].Bounds);
        Assert.Equal(new GuiPixelRect(28, 46, 22, 20), commands[5].Bounds);
        Assert.Equal(new GuiPixelRect(50, 26, 22, 40), commands[6].Bounds);
        Assert.Equal(new GuiPixelRect(72, 26, 22, 40), commands[7].Bounds, "a value over the maximum is clamped to the full height");
    }

    [Case]
    public static void A_panel_is_drawn_again_every_frame_so_what_it_says_follows_what_it_reads()
    {
        var ui = new DebugUiService { Font = 7, Visible = true };
        var count = 0;
        ui.AddPanel("test", "Test", frame => frame.Label("n=" + count), x: 0, y: 0, width: 100);

        Assert.Equal("n=0", Draw(ui, 1f)[3].Literal!.Text);
        count = 5;
        Assert.Equal("n=5", Draw(ui, 1f)[3].Literal!.Text);
    }

    [Case]
    public static void A_panel_cannot_be_added_twice_under_one_id()
    {
        var ui = new DebugUiService();
        ui.AddPanel("test", "Test", _ => { });

        Assert.Throws<System.ArgumentException>(() => ui.AddPanel("test", "Other", _ => { }));
    }

    internal static List<GuiDrawCommand> Draw(DebugUiService ui, float displayScale)
    {
        using var world = new World();
        var commands = new List<GuiDrawCommand>();
        ui.Append(world, displayScale, commands);
        return commands;
    }
}
