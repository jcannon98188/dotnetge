using System;
using DotNetGE.Ecs;
using DotNetGE.Gui;
using DotNetGE.Testing.Cases;

namespace CrateDash.Cases;

/// <summary>
/// The HUD of Crate Dash (ADR 0018): a row of a restart button and two bars laid out by the GUI Service's flexbox pass, bars that follow the Hero, and a click on the button that
/// starts the round over. The expected rectangles are worked by hand from the sizes the HUD asks for (100, 160 and 160 wide, 40 tall, in a row).
/// </summary>
public static class HudCases
{
    private static void AssertRect(Rig rig, Entity node, float x, float y, float width, float height, string name)
    {
        var rect = rig.World.Get<GuiRect>(node);
        Assert.True(
            Math.Abs(rect.X - x) < 0.01f && Math.Abs(rect.Y - y) < 0.01f && Math.Abs(rect.Width - width) < 0.01f && Math.Abs(rect.Height - height) < 0.01f,
            name + " is at (" + rect.X + ", " + rect.Y + ") " + rect.Width + " x " + rect.Height + ", expected (" + x + ", " + y + ") " + width + " x " + height);
    }

    [Case]
    public static void The_HUD_lays_the_button_and_two_bars_out_in_a_row()
    {
        using var rig = new Rig();

        rig.Step(2);

        AssertRect(rig, rig.Host.RestartButton, 0f, 0f, 100f, 40f, "the restart button");
        AssertRect(rig, rig.Host.ScoreBar, 100f, 0f, 160f, 40f, "the score bar");
        AssertRect(rig, rig.Host.ClockBar, 260f, 0f, 160f, 40f, "the clock bar");
    }

    [Case]
    public static void The_bars_follow_the_Hero()
    {
        using var rig = new Rig();

        rig.Step(30);

        var hero = rig.World.Get<Hero>(rig.Host.FindHero());
        Assert.True(hero.Ticks > 0, "the round has begun");
        Assert.Equal((float)hero.Ticks, rig.World.Get<GuiValue>(rig.Host.ClockBar).Value);
        Assert.Equal((float)hero.Collected, rig.World.Get<GuiValue>(rig.Host.ScoreBar).Value);
        Assert.Equal((float)CrateRules.RoundTicks, rig.World.Get<GuiValue>(rig.Host.ClockBar).Max);
    }

    [Case]
    public static void Clicking_the_restart_button_starts_the_round_over()
    {
        using var rig = new Rig();
        rig.Step(20);
        Assert.Equal(0, rig.World.Get<Hero>(rig.Host.FindHero()).Restarts);

        // The point (50, 20) is inside the 100 x 40 button at the top left.
        rig.Click(rig.Layer.Clock.TotalMilliseconds + Rig.FrameMs, 50, 20);
        rig.Step(5);

        var hero = rig.World.Get<Hero>(rig.Host.FindHero());
        Assert.Equal(1, hero.Restarts);
        Assert.True(hero.Ticks < 10, "the clock began again: " + hero.Ticks);
    }

    [Case]
    public static void Clicking_outside_the_button_does_not_restart()
    {
        using var rig = new Rig();
        rig.Step(20);

        // (300, 20) is over the clock bar, which is not a button.
        rig.Click(rig.Layer.Clock.TotalMilliseconds + Rig.FrameMs, 300, 20);
        rig.Step(5);

        Assert.Equal(0, rig.World.Get<Hero>(rig.Host.FindHero()).Restarts);
    }
}
