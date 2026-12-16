using System.Linq;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Core.Cases;

/// <summary>The nightly run's fresh seeds (ADR 0027): off for the Merge Gate, on when the run is salted or forced, and reproducible from the Case's seed.</summary>
public static class FreshSeedCases
{
    [Case]
    public static void A_run_with_no_salt_and_no_forced_seed_adds_no_seeds()
    {
        Assert.False(FreshSeeds.Enabled(null, null, null));
        Assert.False(FreshSeeds.Enabled(null, string.Empty, string.Empty));
    }

    [Case]
    public static void A_salt_a_forced_seed_variable_or_a_seed_flag_asks_for_fresh_seeds()
    {
        Assert.True(FreshSeeds.Enabled(null, null, "nightly-42-1"));
        Assert.True(FreshSeeds.Enabled(null, "7", null));
        Assert.True(FreshSeeds.Enabled(7UL, null, null));
    }

    [Case]
    public static void The_same_Case_seed_draws_the_same_fresh_seeds_and_another_draws_others()
    {
        var first = FreshSeeds.Draw(1234, 48);

        Assert.Equal(48, first.Count);
        Assert.SequenceEqual(first, FreshSeeds.Draw(1234, 48));
        Assert.Equal(48, first.Distinct().Count());
        Assert.False(first.SequenceEqual(FreshSeeds.Draw(1235, 48)), "A different night must draw different seeds.");
    }
}
