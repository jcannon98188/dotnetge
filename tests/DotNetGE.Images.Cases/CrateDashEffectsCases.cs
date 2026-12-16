using System;
using System.Collections.Generic;
using CrateDash;
using CrateDash.Cases;
using CrateDash.Presentation;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Images.Cases;

/// <summary>
/// The sparks of Crate Dash (ADR 0014, engine-v1-build/59), on the CPU: a burst for every crate the bot collects, none for anything else, and each over by the time the longest spark has lived. What the sparks
/// look like on a GPU is the golden's business (<see cref="CrateDashCases"/>); this is the part that is the same on every machine.
/// </summary>
public static class CrateDashEffectsCases
{
    private const double Step = 1.0 / CrateDashHost.Hz;

    [Case]
    public static void A_burst_is_set_off_for_each_crate_the_bot_collects_and_for_nothing_else()
    {
        using var rig = new Rig();
        using var effects = new CrateDashEffects();
        var scores = new List<int>();
        var bursts = new List<int>();
        var last = -1;
        long number = 0;
        Session.Run(rig.Host, rig.Layer, operation =>
        {
            rig.Frame(operation);
            effects.Observe(rig.Host);
            effects.Advance(Step, number++);
            var collected = rig.World.Get<Hero>(rig.Host.FindHero()).Collected;
            if (last >= 0 && collected > last)
            {
                scores.Add((int)number);
            }

            last = collected;
            if (effects.BurstsSetOff > bursts.Count)
            {
                bursts.Add((int)number);
            }
        });

        Assert.True(scores.Count > 0, "the bot collects crates in the session");
        Assert.Equal(string.Join(",", scores), string.Join(",", bursts));
        Assert.Equal("93,123,153,247,352,380,419,440", string.Join(",", scores));
    }

    [Case]
    public static void A_burst_lives_until_its_longest_spark_has_died_and_then_its_pool_slots_are_free_again()
    {
        using var effects = new CrateDashEffects();
        effects.Burst(2f, 3f);
        long number = 0;
        for (var i = 0; i < 11; i++)
        {
            effects.Advance(Step, number++);
        }

        Assert.Equal(1, effects.ActiveBursts);
        Assert.Equal(1, effects.Frames.Count);
        Assert.True(effects.Pool.UsedBlocks == 1, "the burst holds one block of the pool: " + effects.Pool.UsedBlocks);

        var afterLongestSpark = (int)Math.Ceiling(CrateDashEffects.LongestSpark / Step) + 4;
        for (var i = 11; i < afterLongestSpark; i++)
        {
            effects.Advance(Step, number++);
        }

        Assert.Equal(0, effects.ActiveBursts);
        Assert.Equal(0, effects.Frames.Count);
        Assert.True(effects.Pool.UsedBlocks == 0, "the pool has its block back: " + effects.Pool.UsedBlocks);
    }

    [Case]
    public static void A_restart_that_takes_the_score_back_to_zero_sets_off_no_burst()
    {
        using var rig = new Rig();
        using var effects = new CrateDashEffects();
        long number = 0;
        var sets = 0;
        Session.Run(rig.Host, rig.Layer, operation =>
        {
            rig.Frame(operation);
            effects.Observe(rig.Host);
            effects.Advance(Step, number++);
            if (number == 300)
            {
                sets = effects.BurstsSetOff;
            }
        }, Session.Frames);

        // The bot clicks restart at Frame 300 (the score goes to zero) and collects again after it: the bursts are the collections, 4 before and 4 after.
        Assert.Equal(4, sets);
        Assert.Equal(8, effects.BurstsSetOff);
    }
}
