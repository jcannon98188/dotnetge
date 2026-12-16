using System.Collections.Generic;
using System.Globalization;
using DotNetGE.Ecs;
using DotNetGE.Systems;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Core.Cases;

/// <summary>
/// The Equivalence Harness at work (ADR 0003, ADR 0020): random Systems with declared access run on random Worlds under the serial executor and
/// under other valid orders or threads, and the Worlds must have identical bytes. CI uses these fixed seeds on every commit; a failure prints
/// the seed and the first difference. The nightly run adds fresh seeds on top (see FreshSeeds).
/// </summary>
public static class EquivalenceCases
{
    /// <summary>Failing seeds, kept for ever as permanent regression cases: add a seed here when a run finds a bug, with a comment saying what it found.</summary>
    internal static readonly ulong[] RegressionSeeds = [];

    private const int SeedCount = 48;

    [Case]
    public static void The_harness_sees_a_difference_between_two_Worlds()
    {
        using var first = RandomSystems.MakeWorld(5, 60);
        using var second = RandomSystems.MakeWorld(5, 60);
        var same = EquivalenceHarness.Compare(first, second);
        Assert.True(same is null, same ?? string.Empty);

        for (var a = 0; a < second.ArchetypeCount; a++)
        {
            var archetype = second.GetArchetype(a);
            if (archetype.Has(Health.Descriptor) && archetype.EntityCount > 0)
            {
                archetype.GetChunk(0).GetColumn<Health>()[0].Value += 1;
                break;
            }
        }

        var difference = EquivalenceHarness.Compare(first, second);
        Assert.True(difference is not null && difference.Contains("differs at byte", System.StringComparison.Ordinal), difference ?? "no difference reported");

        second.Create();
        Assert.True(EquivalenceHarness.Compare(first, second)!.Contains("Entity count", System.StringComparison.Ordinal), "an extra Entity went unnoticed");
    }

    [Case]
    public static void Random_Systems_give_the_serial_result_in_every_valid_order()
    {
        var independent = false;
        var structural = false;
        var changed = true;
        foreach (var seed in Seeds())
        {
            var scenario = RandomSystems.RandomScenario(seed, entities: 90);
            independent |= HasIndependentSystems(scenario);
            AssertEquivalent(scenario, new ShuffledExecutor(seed), "shuffled", seed);
            AssertEquivalent(scenario, new ShuffledExecutor(seed + 1000), "shuffled", seed);
            AssertEquivalent(scenario, new ShuffledExecutor(0, latestFirst: true), "latest first", seed);

            using var start = scenario.CreateWorld();
            using var end = scenario.Run(new SerialExecutor());
            structural |= start.EntityCount != end.EntityCount;
            changed &= EquivalenceHarness.Compare(start, end) is not null;
        }

        Assert.True(independent, "no scenario had Systems without a dependency between them, so the order was never really free");
        Assert.True(structural, "no scenario created or destroyed an Entity, so sync points were never exercised");
        Assert.True(changed, "some scenario left the World untouched, so it proves nothing");
    }

    [Case]
    public static void Random_Systems_give_the_serial_result_across_many_chunks()
    {
        for (ulong seed = 1; seed <= 6; seed++)
        {
            var scenario = RandomSystems.RandomScenario(seed + 500, entities: 1800, minSystems: 4, maxSystems: 8, ticks: 3);
            AssertEquivalent(scenario, new ShuffledExecutor(seed), "shuffled", seed + 500);
            AssertEquivalent(scenario, new ShuffledExecutor(0, latestFirst: true), "latest first", seed + 500);
        }
    }

    [Case]
    public static void Random_Systems_give_the_serial_result_on_threads_where_the_platform_has_them()
    {
        if (!ParallelExecutor.IsSupported)
        {
            // Mono WASM: the Default executor is the serial one, and running through it must give the serial result.
            Assert.True(SystemExecutors.Default is SerialExecutor, "the browser must fall back to the serial executor");
            foreach (var seed in Seeds())
            {
                AssertEquivalent(RandomSystems.RandomScenario(seed, entities: 90), SystemExecutors.Default, "default", seed);
            }

            Assert.Throws<System.PlatformNotSupportedException>(() => new ParallelExecutor());
            return;
        }

        Assert.True(SystemExecutors.Default is ParallelExecutor, "threads exist, so the default executor should be the parallel one");
        foreach (var seed in Seeds())
        {
            var scenario = RandomSystems.RandomScenario(seed, entities: 90);
            for (var repeat = 0; repeat < 3; repeat++)
            {
                AssertEquivalent(scenario, new ParallelExecutor(4), "parallel", seed);
            }
        }

        for (ulong seed = 1; seed <= 4; seed++)
        {
            AssertEquivalent(RandomSystems.RandomScenario(seed + 500, entities: 1800, minSystems: 4, maxSystems: 8, ticks: 3), new ParallelExecutor(), "parallel", seed + 500);
        }
    }

    [Case]
    public static void The_generated_Systems_give_the_serial_result()
    {
        var schedule = new Schedule(GeneratedSystems.All);
        Phase[][] ticks = [[Phase.Startup], [Phase.Update], [Phase.Update], [Phase.Update], [Phase.Shutdown]];
        var scenario = new Scenario("generated Systems", () => new World(), schedule, ticks);

        AssertEquivalent(scenario, new ShuffledExecutor(1), "shuffled", 1);
        AssertEquivalent(scenario, new ShuffledExecutor(0, latestFirst: true), "latest first", 1);
        if (ParallelExecutor.IsSupported)
        {
            AssertEquivalent(scenario, new ParallelExecutor(4), "parallel", 1);
        }
    }

    [Case]
    public static void A_System_that_under_declares_its_access_is_caught()
    {
        // S00 writes Position. S01 really reads Position and writes Health, but declares only the write to Health, so the scheduler thinks they commute.
        var writer = new SystemSpec("S00", Phase.Update, 1, SystemKind.Query, [], [0], false, false, []);
        var reader = new SystemSpec("S01", Phase.Update, 2, SystemKind.Query, [0], [1], false, false, []);

        Scenario Build(bool honest) => new(
            "under-declared",
            () => RandomSystems.MakeWorld(11, 80),
            new Schedule([RandomSystems.Describe(writer), honest ? RandomSystems.Describe(reader) : RandomSystems.Describe(reader, [], [1])]),
            [[Phase.Update], [Phase.Update]]);

        var honestDifference = EquivalenceHarness.Check(Build(honest: true), new ShuffledExecutor(0, latestFirst: true));
        Assert.True(honestDifference is null, honestDifference ?? string.Empty);
        var difference = EquivalenceHarness.Check(Build(honest: false), new ShuffledExecutor(0, latestFirst: true));
        Assert.True(difference is not null, "the harness did not notice a System that reads a Component it did not declare");
    }

    private static IEnumerable<ulong> Seeds()
    {
        for (ulong seed = 1; seed <= SeedCount; seed++)
        {
            yield return seed;
        }

        foreach (var seed in RegressionSeeds)
        {
            yield return seed;
        }

        // The nightly run salts the seeds (ADR 0027): the same number again, drawn fresh. The failure message names the seed, and the Case's rerun command reproduces it.
        foreach (var seed in FreshSeeds.For(SeedCount))
        {
            yield return seed;
        }
    }

    private static void AssertEquivalent(Scenario scenario, ISystemExecutor candidate, string how, ulong seed)
    {
        var difference = EquivalenceHarness.Check(scenario, candidate);
        Assert.True(difference is null, $"[{how}, {scenario.Name}, seed {seed.ToString(CultureInfo.InvariantCulture)}] the Worlds differ: {difference}");
    }

    /// <summary>True when some batch holds a System with no dependency on an earlier System of that batch (so a different order is possible).</summary>
    private static bool HasIndependentSystems(Scenario scenario)
    {
        foreach (var tick in scenario.Ticks)
        {
            foreach (var phase in tick)
            {
                foreach (var batch in scenario.Schedule.Batches(phase))
                {
                    for (var i = 1; i < batch.Systems.Count; i++)
                    {
                        if (batch.DependenciesOf(i).Count == 0)
                        {
                            return true;
                        }
                    }
                }
            }
        }

        return false;
    }
}
