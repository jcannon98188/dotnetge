using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Recordings;
using DotNetGE.Systems;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Core.Cases;

/// <summary>
/// Resources, Events and Services as things a System takes (ADR 0003, ADR 0034): the World keeps Resources and Events, the Game keeps Services, and the
/// scheduler orders Systems by the access they declare to all three as it does for Components.
/// </summary>
public static class StoreCases
{
    private const string Prefix = "DotNetGE.Core.Cases.StoreSystems.";
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(20);

    [Case]
    public static void A_Resource_nobody_set_reads_as_its_default_and_exists_from_then_on()
    {
        using var world = new World();

        Assert.False(world.HasResource<Score>());
        Assert.Equal(0, world.GetResource<Score>().Points);
        Assert.True(world.HasResource<Score>());
    }

    [Case]
    public static void A_Resource_is_set_and_changed_in_place_and_removed()
    {
        using var world = new World();
        world.SetResource(new Score { Points = 5, Hits = 1 });

        ref var score = ref world.GetResource<Score>();
        score.Points += 2;

        Assert.Equal(7, world.GetResource<Score>().Points);
        Assert.Equal(1, world.GetResource<Score>().Hits);
        Assert.True(world.RemoveResource<Score>());
        Assert.False(world.RemoveResource<Score>());
        Assert.Equal(0, world.GetResource<Score>().Points);
    }

    [Case]
    public static void Resources_are_in_the_Snapshot_and_the_World_hash_and_survive_a_restore()
    {
        using var world = new World();
        var empty = world.TakeSnapshot();
        var emptyHash = WorldHash.Of(world);

        world.SetResource(new Score { Points = 11, Hits = 2 });
        var snapshot = world.TakeSnapshot();
        Assert.False(snapshot.Bytes.SequenceEqual(empty.Bytes), "a Resource must change the Snapshot");
        Assert.NotEqual(emptyHash, WorldHash.Of(world));

        using var restored = World.Restore(snapshot, GeneratedComponents.All);
        Assert.Equal(11, restored.GetResource<Score>().Points);
        Assert.Equal(2, restored.GetResource<Score>().Hits);
        Assert.True(restored.TakeSnapshot().Bytes.SequenceEqual(snapshot.Bytes), "restoring and snapshotting again must give the Snapshot back");
        Assert.Equal(WorldHash.Of(world), WorldHash.Of(restored));

        restored.GetResource<Score>().Points = 12;
        Assert.NotEqual(WorldHash.Of(world), WorldHash.Of(restored));
    }

    [Case]
    public static void A_World_without_Resources_and_Events_snapshots_to_the_bytes_it_always_did()
    {
        using var world = RandomSystems.MakeWorld(3, 50);
        var before = world.TakeSnapshot();

        world.GetResource<Score>();
        Assert.False(world.TakeSnapshot().Bytes.SequenceEqual(before.Bytes));
        world.RemoveResource<Score>();

        Assert.Equal(before.Length, world.TakeSnapshot().Length, "nothing in the stores, so nothing after the Text Store");
        Assert.True(world.TakeSnapshot().Bytes.SequenceEqual(before.Bytes));
    }

    [Case]
    public static void An_Event_channel_outlives_its_Events_so_a_reader_that_kept_up_misses_nothing_after_a_restore()
    {
        using var world = new World();
        world.GetEventWriter<Hit>().Send(new Hit { Amount = 1 });
        Assert.Equal(1, world.GetEventReader<Hit>().Count);
        world.EndEventFrame();
        world.EndEventFrame();
        Assert.True(world.GetEventReader<Hit>().IsEmpty);

        using var restored = World.Restore(world.TakeSnapshot(), GeneratedComponents.All);
        world.GetEventWriter<Hit>().Send(new Hit { Amount = 2 });
        restored.GetEventWriter<Hit>().Send(new Hit { Amount = 2 });

        Assert.Equal(1, world.GetEventReader<Hit>().Count);
        Assert.Equal(1, restored.GetEventReader<Hit>().Count, "the restored reader's position is still past the dropped Event");
        Assert.Equal(WorldHash.Of(world), WorldHash.Of(restored));
    }

    [Case]
    public static void A_text_a_Resource_holds_is_a_root_of_the_sweep_and_survives_a_restore()
    {
        using var world = new World();
        var kept = world.Text.Create("kept");
        var dropped = world.Text.Create("dropped");
        world.SetResource(new Banner { Version = 1, Text = kept });

        world.SweepText();

        Assert.True(world.Text.IsValid(kept), "a Resource refers to it");
        Assert.False(world.Text.IsValid(dropped), "nothing refers to it");

        using var restored = World.Restore(world.TakeSnapshot(), GeneratedComponents.All);
        restored.SweepText();
        Assert.True(restored.Text.IsValid(kept), "the restored World knows which bytes of the Resource are text handles");
        Assert.Equal("kept", restored.Text.Get(kept).Text);

        world.RemoveResource<Banner>();
        world.SweepText();
        Assert.False(world.Text.IsValid(kept), "nothing refers to it any more");
    }

    [Case]
    public static void Events_are_read_in_send_order_and_each_reader_sees_each_Event_once()
    {
        var ledger = new Ledger();
        var services = new Services();
        services.Add(ledger);
        using var world = new World { Services = services };
        var schedule = StoreSchedule();

        schedule.Run(Phase.Render, world, new SerialExecutor());
        Assert.Equal(7, world.GetResource<Score>().Points);
        Assert.Equal(2, world.GetResource<Score>().Hits);
        Assert.Equal(7L, ledger.Total, "the second reader saw the Events the first one had read");
        Assert.Equal(2, ledger.Calls);

        schedule.Run(Phase.Render, world, new SerialExecutor());
        Assert.Equal(14, world.GetResource<Score>().Points, "only the two new Events were read");
        Assert.Equal(4, world.GetResource<Score>().Hits);
        Assert.Equal(14L, ledger.Total);
        Assert.Equal(4, ledger.Calls);
    }

    [Case]
    public static void An_Event_keeps_its_order_and_its_data_through_a_reader()
    {
        using var world = new World();
        var writer = world.GetEventWriter<Hit>();
        writer.Send(new Hit { Amount = 1, Source = 10 });
        writer.Send(new Hit { Amount = 2, Source = 20 });
        writer.Send(new Hit { Amount = 3, Source = 30 });

        var reader = world.GetEventReader<Hit>();

        Assert.Equal(3, reader.Count);
        Assert.False(reader.IsEmpty);
        Assert.Equal(20, reader[1].Source);
        var amounts = new List<int>();
        foreach (var hit in reader)
        {
            amounts.Add(hit.Amount);
        }

        Assert.SequenceEqual([1, 2, 3], amounts);
        Assert.True(world.GetEventReader<Hit>().IsEmpty, "the reader consumed them");
        Assert.True(world.GetEventReader<Note>().IsEmpty, "an Event nobody sent has no Events");
    }

    [Case]
    public static void An_Event_stays_readable_through_the_Frame_after_it_was_sent_and_is_then_dropped()
    {
        using var world = new World();

        // Sent in Frame 1 and never read: still there in Frame 2, gone in Frame 3.
        world.GetEventWriter<Hit>().Send(new Hit { Amount = 1 });
        world.EndEventFrame();
        Assert.Equal(1, world.GetEventReader<Hit>().Count);

        world.GetEventWriter<Hit>().Send(new Hit { Amount = 2 });
        world.EndEventFrame();
        world.EndEventFrame();
        Assert.True(world.GetEventReader<Hit>().IsEmpty, "an Event two Frame boundaries old is dropped, read or not");
    }

    [Case]
    public static void The_Game_ends_a_Frame_for_Events_after_Render()
    {
        var seen = new List<string>();
        var sender = new SystemDescriptor(
            "Game.Send",
            Phase.Update,
            (world, _) =>
            {
                ref var score = ref world.GetResource<Score>();
                if (score.Hits == 0)
                {
                    score.Hits = 1;
                    world.GetEventWriter<Hit>().Send(new Hit { Amount = 9 });
                }
            },
            resourceWrites: [Score.Descriptor],
            eventSends: [Hit.Descriptor]);
        var early = new SystemDescriptor("Game.Early", Phase.Input, (world, _) => seen.Add("early:" + world.GetEventReader<Hit>().Count.ToString(CultureInfo.InvariantCulture)), eventReads: [Hit.Descriptor]);
        var late = new SystemDescriptor("Game.Late", Phase.Render, (world, _) => seen.Add("late:" + world.GetEventReader<Hit>().Count.ToString(CultureInfo.InvariantCulture)), eventReads: [Hit.Descriptor]);
        using var game = new Game([sender, early, late], new GameOptions { Executor = new SerialExecutor() });
        var surface = new SurfaceDescription(64, 64);

        for (var frame = 0; frame < 3; frame++)
        {
            game.Frame(new FrameRequest(Step * frame, surface), InputBatch.Empty);
        }

        // Frame 1: sent in Update, read by Render. Frame 2: the Input reader, which had not run since, still gets it. Frame 3: nothing is left.
        Assert.SequenceEqual(["early:0", "late:1", "early:1", "late:0", "early:0", "late:0"], seen);
    }

    [Case]
    public static void In_flight_Events_and_the_position_of_a_reader_survive_a_Snapshot()
    {
        using var world = new World();
        world.GetEventWriter<Hit>().Send(new Hit { Amount = 1 });
        world.GetEventWriter<Hit>().Send(new Hit { Amount = 2 });
        Assert.Equal(2, world.GetEventReader<Hit>().Count);
        world.GetEventWriter<Hit>().Send(new Hit { Amount = 3 });
        var snapshot = world.TakeSnapshot();

        using var restored = World.Restore(snapshot, GeneratedComponents.All);
        Assert.True(restored.TakeSnapshot().Bytes.SequenceEqual(snapshot.Bytes));

        var again = restored.GetEventReader<Hit>();
        Assert.Equal(1, again.Count, "the reader had consumed two before the Snapshot");
        Assert.Equal(3, again[0].Amount);
        var original = world.GetEventReader<Hit>();
        Assert.Equal(1, original.Count);
        Assert.Equal(WorldHash.Of(world), WorldHash.Of(restored), "the same reads leave the same World");
    }

    [Case]
    public static void A_text_an_Event_in_flight_carries_is_a_root_of_the_sweep_until_the_Event_is_dropped()
    {
        using var world = new World();
        var text = world.Text.Create("ping");
        var junk = world.Text.Create("junk");
        world.GetEventWriter<Note>().Send(new Note { Id = 1, Text = text });

        world.SweepText();
        Assert.True(world.Text.IsValid(text));
        Assert.False(world.Text.IsValid(junk));

        using var restored = World.Restore(world.TakeSnapshot(), GeneratedComponents.All);
        restored.SweepText();
        Assert.True(restored.Text.IsValid(text), "the restored World keeps the text of an Event in flight");
        Assert.Equal("ping", restored.Text.Get(restored.GetEventReader<Note>()[0].Text).Text);

        world.EndEventFrame();
        world.EndEventFrame();
        world.SweepText();
        Assert.False(world.Text.IsValid(text), "the Event was dropped, so nothing refers to the text");
    }

    [Case]
    public static void A_re_run_of_a_Prediction_Set_discards_the_Events_it_sends_and_reads_without_consuming()
    {
        var seen = new List<int>();
        var send = new SystemDescriptor(
            "P.Send",
            Phase.FixedUpdate,
            (world, _) => world.GetEventWriter<SignalA>().Send(new SignalA { Value = 1 }),
            eventSends: [SignalA.Descriptor],
            sets: ["Predict"]);
        var read = new SystemDescriptor(
            "P.Read",
            Phase.FixedUpdate,
            (world, _) => seen.Add(world.GetEventReader<SignalA>().Count),
            eventReads: [SignalA.Descriptor],
            sets: ["Predict"],
            after: ["P.Send"]);
        var schedule = new Schedule([send, read], ["Predict"]);
        using var world = new World();

        schedule.Run(Phase.FixedUpdate, world, new SerialExecutor());
        Assert.SequenceEqual([1], seen);
        world.GetEventWriter<SignalA>().Send(new SignalA { Value = 5 });
        var before = world.TakeSnapshot();

        new PredictionRunner(schedule, world, Step, new SerialExecutor()).Run("Predict", 5, 6);

        Assert.SequenceEqual([1, 1, 1], seen, "each replayed tick reads the unread Event: the re-run does not consume it");
        Assert.True(world.TakeSnapshot().Bytes.SequenceEqual(before.Bytes), "the re-run sent nothing and moved no reader");

        schedule.Run(Phase.FixedUpdate, world, new SerialExecutor());
        Assert.SequenceEqual([1, 1, 1, 2], seen, "a live run still sees the unread Event, plus its own send");
    }

    [Case]
    public static void A_Service_comes_from_the_Services_of_the_World_and_an_optional_one_may_be_missing()
    {
        var services = new Services();
        var mixer = new Mixer();
        services.Add(mixer);
        using var world = new World { Services = services };

        Assert.True(ReferenceEquals(mixer, world.GetService<Mixer>()));
        Assert.True(ReferenceEquals(mixer, world.FindService<Mixer>()));
        Assert.Null(world.FindService<Ledger>());
        Assert.Throws<InvalidOperationException>(() => world.GetService<Ledger>());

        using var bare = new World();
        Assert.Null(bare.FindService<Mixer>());
        Assert.Throws<InvalidOperationException>(() => bare.GetService<Mixer>());

        var schedule = StoreSchedule();
        schedule.Run(Phase.Render, world, new SerialExecutor());
        Assert.Equal(mixer.Mix(7), world.GetResource<ChannelA>().Value, "Observe mixed the Score through the Mixer");
        schedule.Run(Phase.Render, bare, new SerialExecutor());
        Assert.Equal(7L, bare.GetResource<ChannelA>().Value, "with no Mixer it takes the Score as it is");
    }

    [Case]
    public static void The_generator_declares_Resource_Event_and_Service_access_from_the_parameters()
    {
        var all = GeneratedSystems.All.ToDictionary(s => s.Name);

        var announce = all[Prefix + "Announce"];
        Assert.SequenceEqual(["DotNetGE.Core.Cases.Hit"], announce.EventSends.Select(c => c.Name));
        Assert.Equal(0, announce.EventReads.Count);
        Assert.False(announce.HasQuery, "it names no Component, so it has no Query");

        var tally = all[Prefix + "Tally"];
        Assert.SequenceEqual(["DotNetGE.Core.Cases.Hit"], tally.EventReads.Select(c => c.Name));
        Assert.SequenceEqual(["DotNetGE.Core.Cases.Score"], tally.ResourceWrites.Select(c => c.Name));
        Assert.Equal(0, tally.ResourceReads.Count);

        var audit = all[Prefix + "Audit"];
        Assert.SequenceEqual([typeof(Ledger)], audit.ServiceExclusive);
        Assert.Equal(0, audit.ServiceShared.Count);

        var observe = all[Prefix + "Observe"];
        Assert.SequenceEqual(["DotNetGE.Core.Cases.Score"], observe.ResourceReads.Select(c => c.Name));
        Assert.SequenceEqual(["DotNetGE.Core.Cases.ChannelA"], observe.ResourceWrites.Select(c => c.Name));
        Assert.SequenceEqual([typeof(Mixer)], observe.ServiceShared);
    }

    [Case]
    public static void Conflicting_access_adds_a_dependency_edge_and_independent_Systems_stay_in_one_batch()
    {
        SystemDescriptor Make(string name, IReadOnlyList<ComponentDescriptor>? resourceReads = null, IReadOnlyList<ComponentDescriptor>? resourceWrites = null, IReadOnlyList<ComponentDescriptor>? eventSends = null, IReadOnlyList<ComponentDescriptor>? eventReads = null, IReadOnlyList<Type>? shared = null, IReadOnlyList<Type>? exclusive = null)
            => new(name, Phase.Update, (_, _) => { }, resourceReads: resourceReads, resourceWrites: resourceWrites, eventSends: eventSends, eventReads: eventReads, serviceShared: shared, serviceExclusive: exclusive);

        var schedule = new Schedule(
        [
            Make("A.WriteScore", resourceWrites: [Score.Descriptor]),
            Make("B.ReadScore", resourceReads: [Score.Descriptor]),
            Make("C.ReadScore", resourceReads: [Score.Descriptor]),
            Make("D.ReadOther", resourceReads: [ChannelA.Descriptor]),
            Make("E.SendHit", eventSends: [Hit.Descriptor]),
            Make("F.ReadHit", eventReads: [Hit.Descriptor]),
            Make("G.ReadHit", eventReads: [Hit.Descriptor]),
            Make("H.SendHit", eventSends: [Hit.Descriptor]),
            Make("I.Shared", shared: [typeof(Mixer)]),
            Make("J.Shared", shared: [typeof(Mixer)]),
            Make("K.Exclusive", exclusive: [typeof(Mixer)]),
            Make("L.OtherExclusive", exclusive: [typeof(Scratch)]),
        ]);

        var batches = schedule.Batches(Phase.Update);
        Assert.Equal(1, batches.Count, "nothing queues structural changes, so there is no sync point");
        var batch = batches[0];
        Assert.True(DependsOn(batch, "B.ReadScore", "A.WriteScore"), "a read follows the write that came before it in the order");
        Assert.True(DependsOn(batch, "C.ReadScore", "A.WriteScore"));
        Assert.False(DependsOn(batch, "C.ReadScore", "B.ReadScore"), "two readers of a Resource commute");
        Assert.Equal(0, batch.DependenciesOf(NameIndex(batch, "D.ReadOther")).Count, "a System that shares nothing depends on nothing");
        Assert.True(DependsOn(batch, "F.ReadHit", "E.SendHit"), "a reader waits for the sender");
        Assert.False(DependsOn(batch, "G.ReadHit", "F.ReadHit"), "two readers of an Event commute");
        Assert.True(DependsOn(batch, "H.SendHit", "E.SendHit"), "two senders would interleave their appends");
        Assert.True(DependsOn(batch, "H.SendHit", "F.ReadHit"), "a sender after a reader must not change what the reader saw");
        Assert.Equal(0, batch.DependenciesOf(NameIndex(batch, "I.Shared")).Count);
        Assert.False(DependsOn(batch, "J.Shared", "I.Shared"), "shared use of a Service commutes");
        Assert.True(DependsOn(batch, "K.Exclusive", "I.Shared"), "exclusive use waits for every other use");
        Assert.True(DependsOn(batch, "K.Exclusive", "J.Shared"));
        Assert.Equal(0, batch.DependenciesOf(NameIndex(batch, "L.OtherExclusive")).Count, "exclusive access to one Service does not touch another");
    }

    [Case]
    public static void A_Prediction_Set_System_that_writes_a_Resource_is_refused_and_one_that_reads_it_is_not()
    {
        var writer = new SystemDescriptor("P.Write", Phase.FixedUpdate, (_, _) => { }, resourceWrites: [Score.Descriptor], sets: ["Predict"]);
        var error = Assert.Throws<ScheduleException>(() => new Schedule([writer], ["Predict"]));
        Assert.Equal("DNGECO025", error.Code);
        Assert.True(error.Message.Contains("P.Write", StringComparison.Ordinal), error.Message);

        var reader = new SystemDescriptor("P.Read", Phase.FixedUpdate, (_, _) => { }, resourceReads: [Score.Descriptor], sets: ["Predict"]);
        var schedule = new Schedule([reader], ["Predict"]);
        Assert.SequenceEqual(["Predict"], schedule.PredictionSets);

        // Outside a Prediction Set the same write is ordinary.
        var live = new Schedule([new SystemDescriptor("Live.Write", Phase.FixedUpdate, (_, _) => { }, resourceWrites: [Score.Descriptor])]);
        Assert.Equal(1, live.Order(Phase.FixedUpdate).Count);
    }

    [Case]
    public static void A_System_cannot_declare_one_thing_two_ways()
    {
        Assert.Throws<ArgumentException>(() => new SystemDescriptor("X", Phase.Update, (_, _) => { }, resourceReads: [Score.Descriptor], resourceWrites: [Score.Descriptor]));
        Assert.Throws<ArgumentException>(() => new SystemDescriptor("X", Phase.Update, (_, _) => { }, eventSends: [Hit.Descriptor], eventReads: [Hit.Descriptor]));
        Assert.Throws<ArgumentException>(() => new SystemDescriptor("X", Phase.Update, (_, _) => { }, serviceShared: [typeof(Ledger)], serviceExclusive: [typeof(Ledger)]));
    }

    [Case]
    public static void Random_Systems_over_Resources_Events_and_Services_give_the_serial_result()
    {
        for (ulong seed = 1; seed <= 24; seed++)
        {
            var scenario = StoreScenarios.RandomScenario(seed);
            AssertEquivalent(scenario, new ShuffledExecutor(seed), "shuffled", seed);
            AssertEquivalent(scenario, new ShuffledExecutor(seed + 1000), "shuffled", seed);
            AssertEquivalent(scenario, new ShuffledExecutor(0, latestFirst: true), "latest first", seed);
        }
    }

    [Case]
    public static void Random_store_Systems_give_the_serial_result_on_threads_where_the_platform_has_them()
    {
        if (!ParallelExecutor.IsSupported)
        {
            Assert.True(SystemExecutors.Default is SerialExecutor, "the browser must fall back to the serial executor");
            return;
        }

        for (ulong seed = 1; seed <= 12; seed++)
        {
            AssertEquivalent(StoreScenarios.RandomScenario(seed, minSystems: 8, maxSystems: 14), new ParallelExecutor(4), "parallel", seed);
        }
    }

    [Case]
    public static void A_restored_run_of_random_store_Systems_continues_identically()
    {
        for (ulong seed = 1; seed <= 16; seed++)
        {
            var scenario = StoreScenarios.RandomScenario(seed);
            for (var at = 1; at < scenario.Ticks.Length; at++)
            {
                AssertContinues(scenario, new SerialExecutor(), at, "serial", seed);
            }

            AssertContinues(scenario, new ShuffledExecutor(seed), 3, "shuffled", seed);
        }

        if (ParallelExecutor.IsSupported)
        {
            for (ulong seed = 1; seed <= 4; seed++)
            {
                AssertContinues(StoreScenarios.RandomScenario(seed, minSystems: 8, maxSystems: 12), new ParallelExecutor(4), 2, "parallel", seed);
            }
        }
    }

    [Case]
    public static void The_generated_store_Systems_give_the_serial_result_and_a_restore_continues_identically()
    {
        Phase[][] ticks = [[Phase.Render], [Phase.Render], [Phase.Render], [Phase.Render], [Phase.Render]];
        var scenario = new Scenario("generated store Systems", () => new World(), StoreSchedule(), ticks)
        {
            AfterTick = world => world.EndEventFrame(),
            CreateServices = StoreScenarios.MakeServices,
        };

        AssertEquivalent(scenario, new ShuffledExecutor(1), "shuffled", 1);
        AssertEquivalent(scenario, new ShuffledExecutor(0, latestFirst: true), "latest first", 1);
        for (var at = 1; at < ticks.Length; at++)
        {
            AssertContinues(scenario, new SerialExecutor(), at, "serial", 0);
        }

        if (ParallelExecutor.IsSupported)
        {
            AssertEquivalent(scenario, new ParallelExecutor(4), "parallel", 1);
            AssertContinues(scenario, new ParallelExecutor(4), 2, "parallel", 0);
        }
    }

    [Case]
    public static void A_System_that_under_declares_its_Resource_or_Event_access_is_caught_by_the_harness()
    {
        // T00 writes ChannelA and sends SignalA. T01 really reads both and writes ChannelB, but declares neither read, so the scheduler thinks they commute.
        var writer = new StoreSpec("T00", Phase.Update, 1, [], [0], 0, -1, StoreService.None, []);
        var reader = new StoreSpec("T01", Phase.Update, 2, [0], [1], -1, 0, StoreService.None, []);
        var declaredReader = reader with { ResourceReads = [], ReadChannel = -1 };

        var caught = 0;
        for (ulong seed = 1; seed <= 16; seed++)
        {
            var scenario = StoreScenarios.Make("under-declared", [writer, reader], [writer, declaredReader], seed, 3);
            if (EquivalenceHarness.Check(scenario, new ShuffledExecutor(seed)) is not null)
            {
                caught++;
            }
        }

        Assert.True(caught > 0, "no seed ran the two Systems in the other order, so the harness proves nothing about Resources and Events");

        var honest = StoreScenarios.Make("declared", [writer, reader], [writer, reader], 1, 3);
        for (ulong seed = 1; seed <= 16; seed++)
        {
            Assert.True(EquivalenceHarness.Check(honest, new ShuffledExecutor(seed)) is null, "with the access declared the order is fixed");
        }
    }

    private static Schedule StoreSchedule() => new(GeneratedSystems.All.Where(s => s.Name.StartsWith(Prefix, StringComparison.Ordinal)).ToList());

    private static int NameIndex(SystemBatch batch, string name)
    {
        for (var i = 0; i < batch.Systems.Count; i++)
        {
            if (batch.Systems[i].Name == name)
            {
                return i;
            }
        }

        throw new InvalidOperationException("No System named " + name);
    }

    private static bool DependsOn(SystemBatch batch, string system, string dependency) => batch.DependenciesOf(NameIndex(batch, system)).Contains(NameIndex(batch, dependency));

    private static void AssertEquivalent(Scenario scenario, ISystemExecutor candidate, string how, ulong seed)
    {
        var difference = EquivalenceHarness.Check(scenario, candidate);
        Assert.True(difference is null, $"[{how}, {scenario.Name}, seed {seed.ToString(CultureInfo.InvariantCulture)}] the Worlds differ: {difference}");
    }

    private static void AssertContinues(Scenario scenario, ISystemExecutor executor, int restoreAfterTick, string how, ulong seed)
    {
        var difference = EquivalenceHarness.CheckRestore(scenario, executor, restoreAfterTick);
        Assert.True(difference is null, $"[restore at tick {restoreAfterTick.ToString(CultureInfo.InvariantCulture)}, {how}, {scenario.Name}, seed {seed.ToString(CultureInfo.InvariantCulture)}] the runs differ: {difference}");
    }
}
