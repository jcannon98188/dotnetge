using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Systems;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Core.Cases;

/// <summary>
/// Prediction Sets, the Rewind Ring and re-running a sub-schedule (ADR 0013). The Systems are the generated <see cref="PredictedMotion"/> in the
/// System Set <c>Predict</c>: each tick Accelerate speeds an Entity up by its Health and then Integrate moves it, so the result depends on both
/// the order and the count of the ticks replayed.
/// </summary>
public static class PredictionCases
{
    private const int Ticks = 10;
    private const int RewindTo = 4;
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(20);
    private static readonly ComponentDescriptor[] PositionOnly = [Position.Descriptor];

    [Case]
    public static void An_Exclusive_System_re_simulates_a_Prediction_Set_over_a_rewound_ring_and_reproduces_the_original_run()
    {
        foreach (var (name, executor) in Executors())
        {
            using var expected = Build(out _, out _);
            LiveRun(expected, new Schedule(GeneratedSystems.All, ["Predict"]), null);

            using var actual = Build(out var predicted, out _);
            var ring = new Schedule(GeneratedSystems.All, ["Predict"]).CreateRewindRing("Predict");
            Schedule schedule = null!;
            var reconcile = Sys.Make("Net.Reconcile", Phase.Input, exclusive: true, run: (world, _) =>
            {
                Assert.True(ring.TryRestore(world, RewindTo), "the ring holds the tick");
                new PredictionRunner(schedule, world, Step, executor).Run("Predict", RewindTo, Ticks, ring);
            });
            schedule = new Schedule([.. GeneratedSystems.All, reconcile], ["Predict"]);
            LiveRun(actual, schedule, ring);
            Assert.True(EquivalenceHarness.Compare(expected, actual, versions: false) is null, $"[{name}] the live runs agree before anything is corrupted");

            // A misprediction: the Predicted Entities' state is wrong from some tick on.
            foreach (var entity in predicted)
            {
                actual.Get<Position>(entity).X += 999;
                actual.Get<Velocity>(entity).Dx -= 7;
            }

            Assert.True(EquivalenceHarness.Compare(expected, actual, versions: false) is not null, "the corruption must be visible, or the Case proves nothing");

            schedule.Run(Phase.Input, actual, new SerialExecutor());

            var difference = EquivalenceHarness.Compare(expected, actual, versions: false);
            Assert.True(difference is null, $"[{name}] the re-simulated World differs from the original run: {difference}");
            Assert.Equal((long)Ticks, ring.NewestTick, "the re-run captured the ticks it replayed");
        }
    }

    [Case]
    public static void A_re_run_changes_only_Predicted_Entities_and_stamps_only_their_chunks()
    {
        using var world = Build(out _, out var others);
        var schedule = new Schedule(GeneratedSystems.All, ["Predict"]);
        LiveRun(world, schedule, null);
        var positionsBefore = new List<Position>();
        foreach (var entity in others)
        {
            positionsBefore.Add(world.Get<Position>(entity));
        }

        var plainChunk = ChunkOf(world, others[0]);
        var plainStamp = plainChunk.GetVersion<Position>();
        var predictedStamp = ChunkOf(world, FirstPredicted(world)).GetVersion<Position>();
        var counter = world.ChangeVersion;

        new PredictionRunner(schedule, world, Step, new SerialExecutor()).Run("Predict", 5, 7);

        for (var i = 0; i < others.Count; i++)
        {
            var now = world.Get<Position>(others[i]);
            Assert.Equal((positionsBefore[i].X, positionsBefore[i].Y), (now.X, now.Y), "a write Query is narrowed to Predicted Entities during a re-run");
        }

        Assert.Equal(plainStamp, plainChunk.GetVersion<Position>(), "chunks without Predicted Entities are not stamped");
        Assert.True(ChunkOf(world, FirstPredicted(world)).GetVersion<Position>() > predictedStamp, "chunks of Predicted Entities are");
        Assert.Equal(counter + (3 * 2), world.ChangeVersion, "each replayed tick takes one version per System of the set");
    }

    [Case]
    public static void A_re_run_discards_Command_Buffers_and_gives_Systems_the_tick_scoped_time()
    {
        var spawned = 0;
        var seenTicks = new List<long>();
        var seenReRun = new List<bool>();
        var seenStep = new List<TimeSpan>();
        var schedule = new Schedule(
        [
            Sys.Make("P.Spawn", Phase.FixedUpdate, sets: ["Predict"], commands: true, run: (_, commands) =>
            {
                spawned++;
                commands!.Create();
                seenTicks.Add(SystemContext.Time.Tick);
                seenReRun.Add(SystemContext.IsReRun);
                seenStep.Add(SystemContext.Time.FixedStep);
            }),
        ],
        ["Predict"]);
        using var world = new World();

        for (var tick = 1; tick <= 3; tick++)
        {
            schedule.Run(Phase.FixedUpdate, world, new SerialExecutor());
        }

        Assert.Equal(3, world.EntityCount, "the live run applies the Command Buffer");
        Assert.SequenceEqual([false, false, false], seenReRun);
        Assert.SequenceEqual([0L, 0L, 0L], seenTicks, "outside a re-run the scheduler has no tick-scoped time");

        seenTicks.Clear();
        seenReRun.Clear();
        seenStep.Clear();
        new PredictionRunner(schedule, world, Step, new SerialExecutor()).Run("Predict", 5, 7);

        Assert.Equal(6, spawned, "the System ran for each replayed tick");
        Assert.Equal(3, world.EntityCount, "but what it recorded was discarded");
        Assert.SequenceEqual([5L, 6L, 7L], seenTicks);
        Assert.SequenceEqual([true, true, true], seenReRun);
        Assert.SequenceEqual([Step, Step, Step], seenStep);
        Assert.False(SystemContext.IsReRun, "the context does not leak out of the run");
    }

    [Case]
    public static void The_ring_holds_the_last_Depth_ticks_and_refuses_one_it_no_longer_has_without_changing_anything()
    {
        var schedule = new Schedule(GeneratedSystems.All, ["Predict"]);
        var ring = schedule.CreateRewindRing("Predict", depth: 4);
        using var world = Build(out _, out _);
        LiveRun(world, schedule, ring);
        using var untouched = Build(out _, out _);
        LiveRun(untouched, schedule, null);

        Assert.Equal(4, ring.Count);
        Assert.Equal(7L, ring.OldestTick);
        Assert.Equal(10L, ring.NewestTick);
        Assert.False(ring.Contains(6));
        Assert.False(ring.TryRestore(world, 6), "tick 6 fell out of the ring: the Client skips the re-run and snaps");
        Assert.False(ring.TryRestore(world, 99));
        Assert.True(EquivalenceHarness.Compare(untouched, world) is null, "a refused restore changes neither bytes nor versions");
        Assert.True(ring.TryRestore(world, 7));
        Assert.SequenceEqual([Position.Descriptor.Name, Velocity.Descriptor.Name], ring.Columns.Select(c => c.Name).OrderBy(n => n, StringComparer.Ordinal), "the ring holds exactly the columns the set writes");
    }

    [Case]
    public static void Rewinding_restores_what_the_ring_held_and_leaves_destroyed_and_new_Entities_alone()
    {
        var schedule = new Schedule(GeneratedSystems.All, ["Predict"]);
        var ring = schedule.CreateRewindRing("Predict");
        using var world = Build(out var predicted, out var others);
        var atRewind = new Dictionary<Entity, (Position, Velocity)>();
        for (var tick = 1; tick <= Ticks; tick++)
        {
            if (tick == RewindTo)
            {
                foreach (var entity in predicted)
                {
                    atRewind[entity] = (world.Get<Position>(entity), world.Get<Velocity>(entity));
                }
            }

            ring.Capture(world, tick);
            schedule.Run(Phase.FixedUpdate, world, new SerialExecutor());
        }

        var victim = predicted[0];
        world.Destroy(victim);
        var newcomer = world.Create();
        world.Add(newcomer, new Position { X = 77, Y = 78 });
        world.Add(newcomer, new Velocity { Dx = 1, Dy = 2, Dz = 3 });
        world.Add<Predicted>(newcomer);
        var otherAtEnd = world.Get<Position>(others[0]);
        var healthAtEnd = world.Get<Health>(predicted[1]);

        Assert.True(ring.TryRestore(world, RewindTo));

        for (var i = 1; i < predicted.Count; i++)
        {
            var (position, velocity) = atRewind[predicted[i]];
            var restoredPosition = world.Get<Position>(predicted[i]);
            var restoredVelocity = world.Get<Velocity>(predicted[i]);
            Assert.Equal((position.X, position.Y), (restoredPosition.X, restoredPosition.Y), "Position back to the start of the tick");
            Assert.Equal((velocity.Dx, velocity.Dy, velocity.Dz), (restoredVelocity.Dx, restoredVelocity.Dy, restoredVelocity.Dz), "Velocity too");
        }

        Assert.Equal((77, 78), (world.Get<Position>(newcomer).X, world.Get<Position>(newcomer).Y), "an Entity created since is not in the ring");
        Assert.Equal((otherAtEnd.X, otherAtEnd.Y), (world.Get<Position>(others[0]).X, world.Get<Position>(others[0]).Y), "an Entity that is not Predicted is never rewound");
        Assert.Equal(healthAtEnd.Value, world.Get<Health>(predicted[1]).Value, "a column the set does not write is not rewound");
        Assert.False(world.IsAlive(victim));
    }

    [Case]
    public static void A_Prediction_Set_must_name_a_System_Set_that_has_Systems()
    {
        var error = Assert.Throws<ScheduleException>(() => new Schedule(GeneratedSystems.All, ["Nothing.Like.This"]));
        Assert.True(error.Message.Contains("Nothing.Like.This", StringComparison.Ordinal), error.Message);
        var schedule = new Schedule(GeneratedSystems.All, ["Predict"]);
        Assert.SequenceEqual(["Predict"], schedule.PredictionSets);
        Assert.Throws<ArgumentException>(() => schedule.CreateRewindRing("Other"));
    }

    [Case]
    public static void The_tick_to_version_table_records_Fixed_Updates_and_a_re_run_never_touches_it()
    {
        var options = new GameOptions { FixedUpdatesPerSecond = 50, Executor = new SerialExecutor() };
        var tick = new SystemDescriptor("Tick.Write", Phase.FixedUpdate, (_, _) => { }, writes: PositionOnly, sets: ["Predict"]);
        using var game = new Game([tick], options);
        var surface = new SurfaceDescription(64, 64);
        for (var frame = 0; frame <= 6; frame++)
        {
            game.Frame(new FrameRequest(Step * frame, surface), InputBatch.Empty);
        }

        for (long t = 1; t <= 6; t++)
        {
            Assert.True(game.World.TryGetTickVersion(t, out var version), $"tick {t} is recorded");
            Assert.Equal((ulong)t, version, "one System, so one version per tick");
        }

        Assert.False(game.World.TryGetTickVersion(7, out _));
        Assert.False(game.World.TryGetTickVersion(0, out _));

        var schedule = new Schedule([tick], ["Predict"]);
        new PredictionRunner(schedule, game.World, Step, new SerialExecutor()).Run("Predict", 2, 4);

        Assert.True(game.World.TryGetTickVersion(2, out var two));
        Assert.Equal(2UL, two, "a re-run does not rewrite what the table says about the tick it replays");
        Assert.False(game.World.TryGetTickVersion(7, out _), "or add ticks");
        Assert.Equal(9UL, game.World.ChangeVersion, "but its versions come from the same counter");
    }

    [Case]
    public static void The_tick_to_version_table_keeps_the_latest_TickVersionCapacity_ticks()
    {
        var options = new GameOptions { FixedUpdatesPerSecond = 50, Executor = new SerialExecutor() };
        using var game = new Game([], options);
        var surface = new SurfaceDescription(64, 64);
        var total = World.TickVersionCapacity + 6;
        for (var frame = 0; frame <= total; frame++)
        {
            game.Frame(new FrameRequest(Step * frame, surface), InputBatch.Empty);
        }

        Assert.False(game.World.TryGetTickVersion(6, out _), "the oldest ticks are forgotten");
        Assert.True(game.World.TryGetTickVersion(7, out _));
        Assert.True(game.World.TryGetTickVersion(total, out _));
        Assert.False(game.World.TryGetTickVersion(total + 1, out _));
    }

    private static World Build(out List<Entity> predicted, out List<Entity> others)
    {
        var world = new World();
        predicted = [];
        others = [];
        for (var i = 0; i < 10; i++)
        {
            var entity = world.Create();
            world.Add(entity, new Position { X = i, Y = 2 * i });
            world.Add(entity, new Velocity { Dx = i, Dy = 0, Dz = 0 });
            world.Add(entity, new Health { Value = 1 + (i % 3) });
            if (i % 2 == 1)
            {
                world.Add<Marker>(entity);
            }

            if (i < 6)
            {
                world.Add<Predicted>(entity);
                predicted.Add(entity);
            }
            else
            {
                others.Add(entity);
            }
        }

        return world;
    }

    /// <summary>Runs <see cref="Ticks"/> Fixed Updates, capturing each tick into <paramref name="ring"/> first when one is given.</summary>
    private static void LiveRun(World world, Schedule schedule, RewindRing? ring)
    {
        for (var tick = 1; tick <= Ticks; tick++)
        {
            ring?.Capture(world, tick);
            schedule.Run(Phase.FixedUpdate, world, new SerialExecutor());
        }
    }

    private static IEnumerable<(string Name, ISystemExecutor Executor)> Executors()
    {
        yield return ("serial", new SerialExecutor());
        yield return ("shuffled", new ShuffledExecutor(3));
        yield return ("latest first", new ShuffledExecutor(0, latestFirst: true));
        if (ParallelExecutor.IsSupported)
        {
            yield return ("parallel", new ParallelExecutor(4));
        }
    }

    private static Entity FirstPredicted(World world)
    {
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (archetype.Has(Predicted.Descriptor) && archetype.EntityCount > 0)
            {
                return archetype.GetChunk(0).Entities[0];
            }
        }

        Assert.Fail("no Predicted Entity");
        return default;
    }

    private static Chunk ChunkOf(World world, Entity entity)
    {
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.GetChunk(c);
                for (var i = 0; i < chunk.Count; i++)
                {
                    if (chunk.Entities[i] == entity)
                    {
                        return chunk;
                    }
                }
            }
        }

        Assert.Fail("the Entity is in no chunk");
        return null!;
    }
}
