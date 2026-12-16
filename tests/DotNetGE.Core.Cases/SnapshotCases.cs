using System;
using System.Globalization;
using System.IO;
using DotNetGE.Ecs;
using DotNetGE.Systems;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Core.Cases;

/// <summary>
/// Snapshot and restore of a World (ADR 0004, ADR 0018): a byte-level, session-local capture that rebuilds a World slot for slot, so the
/// Component bytes keep their Entity and text handle values and a run continues exactly as an uninterrupted one would (ADR 0020's Equivalence Harness).
/// </summary>
public static class SnapshotCases
{
    private const int SeedCount = 24;

    [Case]
    public static void A_restored_World_has_the_bytes_of_the_original()
    {
        using var original = RandomSystems.MakeWorld(9, 400);

        var snapshot = original.TakeSnapshot();
        using var restored = World.Restore(snapshot, GeneratedComponents.All);

        var difference = EquivalenceHarness.Compare(original, restored, versions: false);
        Assert.True(difference is null, difference ?? string.Empty);
        Assert.Equal(original.EntityCount, restored.EntityCount);
    }

    [Case]
    public static void Entity_handles_taken_before_the_Snapshot_mean_the_same_Entities_after_the_restore()
    {
        using var world = new World();
        var kept = world.Create();
        var destroyed = world.Create();
        var other = world.Create();
        world.Add(kept, new Health { Value = 41 });
        world.Add(other, new Position { X = 3, Y = 4 });
        world.Destroy(destroyed);

        using var restored = World.Restore(world.TakeSnapshot(), GeneratedComponents.All);

        Assert.True(restored.IsAlive(kept), "an Entity alive at the Snapshot must be alive after the restore");
        Assert.False(restored.IsAlive(destroyed), "a stale handle must stay stale: its generation was bumped before the Snapshot");
        Assert.Equal(41, restored.Get<Health>(kept).Value);
        Assert.Equal(4, restored.Get<Position>(other).Y);

        // The next Entity takes the reused slot with the bumped generation, exactly as it would have in the original.
        Assert.Equal(world.Create(), restored.Create());
    }

    [Case]
    public static void Text_handles_in_restored_Components_read_the_same_texts_and_stale_ones_stay_stale()
    {
        using var world = new World();
        var live = world.Text.Create("héllo", [new TextSpan(0, 2, 0xFF00FFFF, 12.5f, 400, 77UL)]);
        var lost = world.Text.Create("lost");
        var entity = world.Create();
        world.Add(entity, new Label { Before = 5, Text = live, After = 6 });
        world.SweepText();

        using var restored = World.Restore(world.TakeSnapshot(), GeneratedComponents.All);

        var label = restored.Get<Label>(entity);
        Assert.Equal(live, label.Text);
        Assert.Equal(5, label.Before);
        Assert.Equal(6, label.After);
        Assert.True(restored.Text.Get(live).Equals(world.Text.Get(live)), "the restored text must equal the original");
        Assert.False(restored.Text.IsValid(lost), "a text freed before the Snapshot must stay stale");
        Assert.Equal(world.Text.Create("next").Value, restored.Text.Create("next").Value);
        Assert.Equal(world.Text.AllocationsSinceSweep, restored.Text.AllocationsSinceSweep);
    }

    [Case]
    public static void The_whole_closed_span_attribute_set_survives_a_Snapshot()
    {
        // ADR 0024: colour, size, size multiplier, font, weight, italic, underline, strikethrough, language, inline image and link tag are all plain data of a span.
        using var world = new World();
        var span = new TextSpan(1, 2, 0xAABBCCDD, 12f, 700, 5UL, TextSpanStyle.Italic | TextSpanStyle.Underline | TextSpanStyle.Strikethrough, 1.25f, 7UL, 8UL, 9UL);
        var handle = world.Text.Create("abcd", [span]);
        var entity = world.Create();
        world.Add(entity, new Label { Before = 1, Text = handle, After = 2 });

        using var restored = World.Restore(world.TakeSnapshot(), GeneratedComponents.All);

        Assert.Equal(span, restored.Text.Get(restored.Get<Label>(entity).Text).Spans[0]);
    }

    [Case]
    public static void A_Snapshot_is_a_copy_and_taking_it_twice_gives_the_same_bytes()
    {
        using var world = RandomSystems.MakeWorld(4, 120);
        world.Text.Create("one");

        var first = world.TakeSnapshot();
        var second = world.TakeSnapshot();
        Assert.True(first.Bytes.SequenceEqual(second.Bytes), "two Snapshots of an unchanged World differ");

        world.Create();
        world.Text.Create("two");
        Assert.False(world.TakeSnapshot().Bytes.SequenceEqual(first.Bytes), "a change to the World did not reach a new Snapshot");
        using var restored = World.Restore(first, GeneratedComponents.All);
        Assert.Equal(first.Length, restored.TakeSnapshot().Length);
        Assert.True(restored.TakeSnapshot().Bytes.SequenceEqual(first.Bytes), "restoring and snapshotting again must give the Snapshot back");
    }

    [Case]
    public static void A_Snapshot_survives_a_trip_through_plain_bytes()
    {
        using var world = RandomSystems.MakeWorld(6, 90);
        world.Text.Create("bytes");
        var snapshot = world.TakeSnapshot();

        var copy = Snapshot.FromBytes(snapshot.Bytes);
        using var restored = World.Restore(copy, GeneratedComponents.All);

        var difference = EquivalenceHarness.Compare(world, restored, versions: false);
        Assert.True(difference is null, difference ?? string.Empty);
    }

    [Case]
    public static void A_damaged_or_foreign_Snapshot_is_refused_with_a_clear_error()
    {
        using var world = RandomSystems.MakeWorld(2, 60);
        world.Text.Create("x");
        var bytes = world.TakeSnapshot().Bytes.ToArray();

        Assert.Throws<InvalidDataException>(() => Snapshot.FromBytes([1, 2, 3]));
        var wrongMagic = (byte[])bytes.Clone();
        wrongMagic[0] ^= 0xFF;
        Assert.Throws<InvalidDataException>(() => Snapshot.FromBytes(wrongMagic));
        var wrongVersion = (byte[])bytes.Clone();
        wrongVersion[4] = 99;
        Assert.Throws<InvalidDataException>(() => Snapshot.FromBytes(wrongVersion));

        for (var cut = 8; cut < bytes.Length; cut += Math.Max(1, bytes.Length / 40))
        {
            var truncated = bytes.AsSpan(0, cut).ToArray();
            Assert.Throws<InvalidDataException>(() => World.Restore(Snapshot.FromBytes(truncated), GeneratedComponents.All).Dispose());
        }

        // A build that does not know a Component of the Snapshot cannot restore it: migrating by descriptor diff is Reload's job.
        Assert.Throws<InvalidDataException>(() => World.Restore(Snapshot.FromBytes(bytes), [Health.Descriptor]).Dispose());
    }

    [Case]
    public static void A_restored_run_continues_identically_to_an_uninterrupted_one()
    {
        for (ulong seed = 1; seed <= SeedCount; seed++)
        {
            var scenario = RandomSystems.RandomScenario(seed, entities: 90);
            for (var at = 1; at < scenario.Ticks.Length; at++)
            {
                AssertContinues(scenario, new SerialExecutor(), at, "serial", seed);
            }

            AssertContinues(scenario, new ShuffledExecutor(seed), 2, "shuffled", seed);
        }
    }

    [Case]
    public static void A_restored_run_continues_identically_across_many_chunks()
    {
        for (ulong seed = 1; seed <= 4; seed++)
        {
            var scenario = RandomSystems.RandomScenario(seed + 500, entities: 1800, minSystems: 4, maxSystems: 8, ticks: 4);
            AssertContinues(scenario, new ShuffledExecutor(seed), 2, "shuffled", seed + 500);
        }
    }

    [Case]
    public static void A_restored_run_continues_identically_on_threads_where_the_platform_has_them()
    {
        if (!ParallelExecutor.IsSupported)
        {
            Assert.True(SystemExecutors.Default is SerialExecutor, "the browser must fall back to the serial executor");
            return;
        }

        for (ulong seed = 1; seed <= 6; seed++)
        {
            AssertContinues(RandomSystems.RandomScenario(seed, entities: 120), new ParallelExecutor(4), 2, "parallel", seed);
        }
    }

    [Case]
    public static void A_restored_run_with_text_continues_identically_including_the_sweep()
    {
        var scenario = TextScenarios.Churn(ticks: 12);
        var swept = false;
        using (var probe = scenario.Run(new SerialExecutor()))
        {
            swept = probe.Text.Count < 100;
        }

        Assert.True(swept, "the scenario never freed a text, so it does not test the sweep");
        for (var at = 1; at < scenario.Ticks.Length; at++)
        {
            AssertContinues(scenario, new SerialExecutor(), at, "serial", 0);
        }

        AssertContinues(scenario, new ShuffledExecutor(5), 6, "shuffled", 5);
        if (ParallelExecutor.IsSupported)
        {
            AssertContinues(scenario, new ParallelExecutor(4), 6, "parallel", 0);
        }
    }

    [Case]
    public static void The_harness_notices_a_restore_that_loses_state()
    {
        var scenario = TextScenarios.Churn(ticks: 6);
        using var uninterrupted = scenario.Run(new SerialExecutor());

        // A restore after which the World is changed once (one extra text), as a faulty Snapshot that lost or invented state would leave it.
        using var lossy = scenario.RunWithRestore(new SerialExecutor(), 3, damage: world => world.Text.Create("an extra text the original never had"));

        var difference = EquivalenceHarness.Compare(uninterrupted, lossy, versions: false);
        Assert.True(difference is not null, "the harness did not notice that the restored World diverged");
    }

    private static void AssertContinues(Scenario scenario, ISystemExecutor executor, int restoreAfterTick, string how, ulong seed)
    {
        var difference = EquivalenceHarness.CheckRestore(scenario, executor, restoreAfterTick);
        Assert.True(difference is null, $"[restore at Frame {restoreAfterTick.ToString(CultureInfo.InvariantCulture)}, {how}, {scenario.Name}, seed {seed.ToString(CultureInfo.InvariantCulture)}] the runs differ: {difference}");
    }
}

/// <summary>Scenarios whose Systems create, replace and drop texts, so the Equivalence Harness covers the Text Store and its sweep.</summary>
internal static class TextScenarios
{
    /// <summary>
    /// Forty Entities with a Label each. Every Update an exclusive System replaces each text by a longer one (a new value, as ADR 0018 requires), another
    /// destroys some Entities and spawns new ones with fresh texts; the World sweeps after every tick when the allocation count says so. Nothing is kept in a
    /// closure, so the whole state is in the World and a Snapshot can carry it.
    /// </summary>
    public static Scenario Churn(int ticks)
    {
        var rewrite = new SystemDescriptor(
            "Text.Rewrite",
            Phase.Update,
            (world, _) =>
            {
                for (var a = 0; a < world.ArchetypeCount; a++)
                {
                    var archetype = world.GetArchetype(a);
                    if (!archetype.Has(Label.Descriptor))
                    {
                        continue;
                    }

                    for (var c = 0; c < archetype.ChunkCount; c++)
                    {
                        var labels = archetype.GetChunk(c).GetColumn<Label>();
                        for (var i = 0; i < labels.Length; i++)
                        {
                            var old = world.Text.Get(labels[i].Text);
                            labels[i].Before += 1;
                            labels[i].Text = world.Text.Create(old.Text + (char)('a' + (labels[i].Before % 26)), old.Spans);
                        }
                    }
                }
            },
            [],
            [Label.Descriptor],
            hasQuery: true,
            isExclusive: true,
            usesCommands: false,
            after: []);
        var churn = new SystemDescriptor(
            "Text.Churn",
            Phase.Update,
            (world, _) =>
            {
                var victims = new System.Collections.Generic.List<Entity>();
                for (var a = 0; a < world.ArchetypeCount; a++)
                {
                    var archetype = world.GetArchetype(a);
                    if (!archetype.Has(Label.Descriptor))
                    {
                        continue;
                    }

                    for (var c = 0; c < archetype.ChunkCount; c++)
                    {
                        var chunk = archetype.GetChunk(c);
                        var labels = chunk.GetColumn<Label>();
                        for (var i = 0; i < chunk.Count; i++)
                        {
                            if ((labels[i].Before + chunk.Entities[i].Index) % 5 == 0)
                            {
                                victims.Add(chunk.Entities[i]);
                            }
                        }
                    }
                }

                foreach (var victim in victims)
                {
                    world.Destroy(victim);
                }

                for (var n = 0; n < victims.Count; n++)
                {
                    var entity = world.Create();
                    world.Add(entity, new Label { Before = n, Text = world.Text.Create("spawn" + n.ToString(CultureInfo.InvariantCulture), [new TextSpan(0, 5, 0xFFFFFFFF, 10f, 400, 0UL)]) });
                }
            },
            [],
            [Label.Descriptor],
            hasQuery: true,
            isExclusive: true,
            usesCommands: false,
            after: ["Text.Rewrite"]);

        var phases = new Phase[ticks][];
        for (var t = 0; t < ticks; t++)
        {
            phases[t] = [Phase.Update];
        }

        return new Scenario("text churn", MakeWorld, new Schedule([rewrite, churn]), phases)
        {
            AfterTick = world =>
            {
                if (world.Text.IsSweepDue)
                {
                    world.SweepText();
                }
            },
        };
    }

    private static World MakeWorld()
    {
        var world = new World();
        world.Text.SweepThreshold = 24;
        for (var n = 0; n < 40; n++)
        {
            var entity = world.Create();
            world.Add(entity, new Label { Before = n, Text = world.Text.Create("t" + n.ToString(CultureInfo.InvariantCulture)) });
        }

        return world;
    }
}
