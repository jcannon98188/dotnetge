using System;
using System.Numerics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Gui.Cases;

/// <summary>Styles and Themes (ADR 0012): per-state looks grouped into swappable Themes. What a node's Style and Theme make of a drawn rectangle is the GUI Renderer Cases' business; these Cases read the lookups.</summary>
public static class GuiThemeCases
{
    private static readonly GuiVisual Idle = new(new Vector4(0.5f, 0f, 0f, 1f), Vector4.Zero, 0f, Vector4.One, Vector4.One);
    private static readonly GuiVisual Other = new(new Vector4(0f, 0.5f, 0f, 1f), Vector4.Zero, 0f, Vector4.One, Vector4.One);

    private static void Same(object expected, object actual, string? message = null) => Assert.True(ReferenceEquals(expected, actual), message ?? "not the same object");

    [Case]
    public static void A_Style_that_sets_no_state_looks_the_same_in_every_state()
    {
        var style = new GuiStyle(7, Idle);

        foreach (var state in new[] { GuiStateFlags.None, GuiStateFlags.Hovered, GuiStateFlags.Pressed, GuiStateFlags.Focused, GuiStateFlags.Hovered | GuiStateFlags.Pressed })
        {
            Assert.Equal(Idle, style.Resolve(state, disabled: false), state.ToString());
        }

        Assert.Equal(Idle, style.Resolve(GuiStateFlags.None, disabled: true));
    }

    [Case]
    public static void A_Style_picks_disabled_over_pressed_over_Focus_over_hover()
    {
        var look = (float r) => new GuiVisual(new Vector4(r, 0f, 0f, 1f), Vector4.Zero, 0f, Vector4.One, Vector4.One);
        var style = new GuiStyle(7, look(0.1f)) { Hovered = look(0.2f), Focused = look(0.3f), Pressed = look(0.4f), Disabled = look(0.5f) };
        var all = GuiStateFlags.Hovered | GuiStateFlags.Focused | GuiStateFlags.Pressed;

        Assert.Equal(0.5f, style.Resolve(all, disabled: true).Background.X, "disabled");
        Assert.Equal(0.4f, style.Resolve(all, disabled: false).Background.X, "pressed");
        Assert.Equal(0.3f, style.Resolve(GuiStateFlags.Hovered | GuiStateFlags.Focused, disabled: false).Background.X, "Focus");
        Assert.Equal(0.2f, style.Resolve(GuiStateFlags.Hovered, disabled: false).Background.X, "hover");
        Assert.Equal(0.1f, style.Resolve(GuiStateFlags.None, disabled: false).Background.X, "idle");
    }

    [Case]
    public static void A_Style_id_of_zero_is_refused_because_zero_means_the_default()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new GuiStyle(0, Idle));
    }

    [Case]
    public static void A_Theme_gives_a_node_the_Style_it_names_else_the_default_of_its_role_else_the_fallback()
    {
        var fallback = new GuiStyle(1, Idle);
        var buttons = new GuiStyle(2, Other);
        var named = new GuiStyle(3, Other);
        var theme = new GuiTheme(9, fallback).SetDefault(GuiRole.Button, buttons).Add(named);

        Same(named, theme.Resolve(GuiRole.Button, 3), "a named Style the Theme holds");
        Same(named, theme.Resolve(GuiRole.Text, 3), "whatever the role");
        Same(buttons, theme.Resolve(GuiRole.Button, 0), "no name: the role's default");
        Same(buttons, theme.Resolve(GuiRole.Button, 99), "a name the Theme does not hold is not an error: the role's default");
        Same(fallback, theme.Resolve(GuiRole.Slider, 0), "a role with no default: the fallback");
        Assert.True(theme.TryGetStyle(3, out var found) && ReferenceEquals(found, named));
        Assert.False(theme.TryGetStyle(99, out _));
        Assert.Equal(3, theme.Styles.Count, "the fallback, the default and the named Style");
    }

    [Case]
    public static void A_Theme_set_answers_the_Theme_of_an_id_and_the_default_for_zero_and_for_an_id_nobody_added()
    {
        var themes = new GuiThemeSet();
        var mine = new GuiTheme(5, new GuiStyle(1, Idle));
        themes.Add(mine);

        Same(mine, themes.Get(5));
        Same(themes.Default, themes.Get(0), "Theme 0 is the default");
        Same(themes.Default, themes.Get(6), "an id nobody added is the default too");
        Assert.Throws<ArgumentOutOfRangeException>(() => themes.Add(new GuiTheme(0, new GuiStyle(1, Idle))));

        var replacement = new GuiTheme(0, new GuiStyle(1, Other));
        themes.Default = replacement;
        Same(replacement, themes.Get(0), "a Game may replace the default");
    }

    [Case]
    public static void The_built_in_dark_and_light_Themes_are_opposites_in_their_text_and_both_mark_Focus_on_a_button()
    {
        var dark = GuiTheme.CreateDark(1);
        var light = GuiTheme.CreateLight(2);

        var darkText = dark.Resolve(GuiRole.Button, 0).Normal.Foreground;
        var lightText = light.Resolve(GuiRole.Button, 0).Normal.Foreground;
        Assert.True(darkText.X > 0.5f && lightText.X < 0.5f, "a dark Theme has light text and a light Theme dark text");
        foreach (var theme in new[] { dark, light })
        {
            var button = theme.Resolve(GuiRole.Button, 0);
            Assert.True(button.Focused.BorderWidth > button.Normal.BorderWidth, "Focus thickens the border");
            Assert.NotEqual(button.Normal.Border, button.Focused.Border, "and changes its colour");
            Assert.NotEqual(button.Normal.Background, button.Hovered.Background, "hover is visible");
            Assert.NotEqual(button.Normal.Background, button.Pressed.Background, "a press is visible");
            Assert.Equal(button.Normal.Background, theme.Resolve(GuiRole.Button, GuiTheme.ButtonStyleId).Normal.Background, "the default is the Style of the well-known id");
        }
    }
}
