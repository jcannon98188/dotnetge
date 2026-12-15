using System.Globalization;
using DotNetGE.Ecs;
using DotNetGE.Systems;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Core.Cases;

/// <summary>
/// The Equivalence Harness with change tracking on (ADR 0003, ADR 0013). The harness compares the World's Change Version counter and every
/// per-column stamp of every chunk as well as the bytes, and the random Systems here read the stamps through the <c>Changed</c> filter, so their
/// results depend on which Systems took which versions. A candidate executor that assigned versions in another order gives another World.
/// </summary>
public static class ChangeEquivalenceCases
{
    private const int SeedCount = 32;

    [Case]
    public static void The_harness_sees_a_difference_in_Change_Versions_that_the_bytes_do_not_show()
    {
        using var first = RandomSystems.MakeWorld(5, 60);
        using var second = RandomSystems.MakeWorld(5, 60);
        Assert.True(EquivalenceHarness.Compare(first, second) is null, "the same seed gives the same Worlds, versions included");

        for (var a = 0; a < second.ArchetypeCount; a++)
        {
            var archetype = second.GetArchetype(a);
            if (archetype.Has(Health.Descriptor) && archetype.EntityCount > 0)
            {
                var entity = archetype.GetChunk(0).Entities[0];
                second.Add(entity, second.Get<Health>(entity));
                break;
            }
        }

        Assert.True(EquivalenceHarness.Compare(first, second, versions: false) is null, "the bytes are the same");
        var difference = EquivalenceHarness.Compare(first, second);
        Assert.True(difference is not null && difference.Contains("Change Version", System.StringComparison.Ordinal), difference ?? "the extra write went unnoticed");
    }

    [Case]
    public static void Change_tracking_gives_the_serial_result_and_versions_in_every_valid_order()
    {
        var filterMatters = false;
        for (ulong seed = 1; seed <= SeedCount; seed++)
        {
            var scenario = RandomSystems.RandomChangeScenario(seed, entities: 90);
            AssertEquivalent(scenario, new ShuffledExecutor(seed), "shuffled", seed);
            AssertEquivalent(scenario, new ShuffledExecutor(seed + 1000), "shuffled", seed);
            AssertEquivalent(scenario, new ShuffledExecutor(0, latestFirst: true), "latest first", seed);

            using var filtered = scenario.Run(new SerialExecutor());
            using var unfiltered = RandomSystems.RandomChangeScenario(seed, entities: 90, filtered: false).Run(new SerialExecutor());
            filterMatters |= EquivalenceHarness.Compare(filtered, unfiltered, versions: false) is not null;
        }

        Assert.True(filterMatters, "no Changed filter ever skipped a chunk, so the Cases never depended on the versions");
    }

    [Case]
    public static void Change_tracking_gives_the_serial_result_and_versions_across_many_chunks()
    {
        for (ulong seed = 1; seed <= 6; seed++)
        {
            var scenario = RandomSystems.RandomChangeScenario(seed + 500, entities: 1800, ticks: 3);
            AssertEquivalent(scenario, new ShuffledExecutor(seed), "shuffled", seed + 500);
            AssertEquivalent(scenario, new ShuffledExecutor(0, latestFirst: true), "latest first", seed + 500);
        }
    }

    [Case]
    public static void Change_tracking_gives_the_serial_result_and_versions_on_threads_where_the_platform_has_them()
    {
        if (!ParallelExecutor.IsSupported)
        {
            // Mono WASM: the default executor is the serial one, and running through it must give the serial result.
            for (ulong seed = 1; seed <= SeedCount; seed++)
            {
                AssertEquivalent(RandomSystems.RandomChangeScenario(seed, entities: 90), SystemExecutors.Default, "default", seed);
            }

            return;
        }

        for (ulong seed = 1; seed <= SeedCount; seed++)
        {
            var scenario = RandomSystems.RandomChangeScenario(seed, entities: 90);
            for (var repeat = 0; repeat < 3; repeat++)
            {
                AssertEquivalent(scenario, new ParallelExecutor(4), "parallel", seed);
            }
        }

        for (ulong seed = 1; seed <= 4; seed++)
        {
            AssertEquivalent(RandomSystems.RandomChangeScenario(seed + 500, entities: 1800, ticks: 3), new ParallelExecutor(), "parallel", seed + 500);
        }
    }

    private static void AssertEquivalent(Scenario scenario, ISystemExecutor candidate, string how, ulong seed)
    {
        var difference = EquivalenceHarness.Check(scenario, candidate);
        Assert.True(difference is null, $"[{how}, {scenario.Name}, seed {seed.ToString(CultureInfo.InvariantCulture)}] the Worlds differ: {difference}");
    }
}
