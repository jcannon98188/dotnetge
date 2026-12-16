using System;
using DotNetGE.Ecs;
using DotNetGE.Input;
using DotNetGE.Physics2D;
using DotNetGE.Testing.Cases;

namespace CrateDash.Cases;

/// <summary>
/// The rules of Crate Dash as a player meets them (ADR 0020): keys go in through the Input Service, the Hero runs and jumps on real 2D physics, crates fall and are collected on
/// contact, time runs out and a round starts over. Every expected value is worked by hand from the constants of <see cref="CrateRules"/>, not read back from the code under test.
/// </summary>
public static class GameplayCases
{
    private static Entity HeroOf(Rig rig) => rig.Host.FindHero();

    [Case]
    public static void The_Hero_starts_on_the_ground_in_the_middle_with_nothing_collected()
    {
        using var rig = new Rig();

        rig.Step(2);

        var hero = HeroOf(rig);
        var pose = rig.World.Get<Pose2D>(hero);
        Assert.True(Math.Abs(pose.Position.X) < 0.01f, "the Hero starts in the middle of the arena");
        Assert.True(Math.Abs(pose.Position.Y - 0.5f) < 0.05f, "the Hero stands on the ground: a half-height of 0.5 above y 0, was " + pose.Position.Y);
        Assert.Equal(0, rig.World.Get<Hero>(hero).Collected);
        Assert.Equal(0, rig.World.Get<Hero>(hero).State);
    }

    [Case]
    public static void Holding_the_right_key_runs_the_Hero_right_at_run_speed()
    {
        using var rig = new Rig();
        rig.Step(2);
        var x0 = rig.World.Get<Pose2D>(HeroOf(rig)).Position.X;

        rig.Hold(rig.Layer.Clock.TotalMilliseconds, rig.Layer.Clock.TotalMilliseconds + 25 * Rig.FrameMs, Keys.D);
        rig.Step(25);

        // 25 ticks of 20 ms at 6 m/s is 3 m, less the tick the key takes to be seen.
        var travelled = rig.World.Get<Pose2D>(HeroOf(rig)).Position.X - x0;
        Assert.True(travelled > 2.6f && travelled < 3.1f, "travelled " + travelled + " m in half a second at 6 m/s");
    }

    [Case]
    public static void Jumping_lifts_the_Hero_and_it_lands_again_and_counts_the_jump()
    {
        using var rig = new Rig();
        rig.Step(2);
        var start = rig.Layer.Clock.TotalMilliseconds;

        rig.Hold(start, start + 3 * Rig.FrameMs, Keys.Space);
        var highest = 0f;
        for (var i = 0; i < 100; i++)
        {
            rig.Step();
            highest = Math.Max(highest, rig.World.Get<Pose2D>(HeroOf(rig)).Position.Y);
        }

        // v = 8 m/s against g = 10 m/s2 peaks at v^2/2g = 3.2 m above the 0.5 m it stood at, 3.7 m.
        Assert.True(highest > 3.0f && highest < 4.0f, "the jump peaked at " + highest + " m");
        Assert.True(Math.Abs(rig.World.Get<Pose2D>(HeroOf(rig)).Position.Y - 0.5f) < 0.05f, "back on the ground after 2 s: up and down take 2 * 8 / 10 = 1.6 s");
        Assert.Equal(1, rig.World.Get<Hero>(HeroOf(rig)).Jumps);
    }

    [Case]
    public static void The_Hero_cannot_run_out_of_the_arena()
    {
        using var rig = new Rig();
        rig.Hold(0, 200 * Rig.FrameMs, Keys.Right);

        rig.Step(150);

        var x = rig.World.Get<Pose2D>(HeroOf(rig)).Position.X;
        Assert.True(x < CrateRules.ArenaHalfWidth && x > CrateRules.ArenaHalfWidth - 1.5f, "stopped by the right wall at " + x);
    }

    [Case]
    public static void A_crate_that_lands_on_the_Hero_is_collected_and_scores()
    {
        using var rig = new Rig(o => o.LocalInput = false);

        // The Hero walks toward the first crate it can see (the Game's own view of where the crates are) until the score moves.
        var collected = 0;
        for (var tick = 0; tick < 1000 && collected == 0; tick++)
        {
            rig.Step();
            var crates = rig.Host.Crates();
            var dx = crates.Count == 0 ? 0f : crates[0].X - rig.World.Get<Pose2D>(HeroOf(rig)).Position.X;
            rig.Host.Drive(Math.Abs(dx) < 0.1f ? 0 : Math.Sign(dx));
            collected = rig.World.Get<Hero>(HeroOf(rig)).Collected;
        }

        Assert.Equal(CrateRules.CrateValue, collected);
    }

    [Case]
    public static void Time_runs_out_and_the_round_ends_and_restart_begins_a_new_one()
    {
        using var rig = new Rig(o => o.LocalInput = false);

        rig.Step(CrateRules.RoundTicks + 5);
        Assert.Equal(1, rig.World.Get<Hero>(HeroOf(rig)).State);

        rig.Host.Drive(0, restart: true);
        rig.Step(2);
        var hero = rig.World.Get<Hero>(HeroOf(rig));
        Assert.Equal(0, hero.State);
        Assert.Equal(1, hero.Restarts);
        Assert.True(hero.Ticks < 5, "the clock started over, at " + hero.Ticks);
    }
}
