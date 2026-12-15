using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Ecs;
using DotNetGE.Systems;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Core.Cases;

/// <summary>Batches, declared-access dependencies, sync points and executors (ADR 0003).</summary>
public static class ScheduleRunCases
{
    private static readonly ComponentDescriptor[] PositionOnly = [Position.Descriptor];
    private static readonly ComponentDescriptor[] VelocityOnly = [Velocity.Descriptor];
    private static readonly ComponentDescriptor[] HealthOnly = [Health.Descriptor];

    [Case]
    public static void A_serial_run_executes_every_System_once_in_the_serial_order()
    {
        var log = new List<string>();
        var schedule = new Schedule(
        [
            Sys.Make("B", Phase.Update, after: ["A"], run: (_, _) => log.Add("B")),
            Sys.Make("A", Phase.Update, run: (_, _) => log.Add("A")),
            Sys.Make("Elsewhere", Phase.Render, run: (_, _) => log.Add("Elsewhere")),
        ]);
        using var world = new World();

        schedule.Run(Phase.Update, world);

        Assert.SequenceEqual(["A", "B"], log);
    }

    [Case]
    public static void Systems_that_touch_different_Components_have_no_dependency()
    {
        var schedule = new Schedule(
        [
            Sys.Make("MoveThings", Phase.Update, reads: VelocityOnly, writes: PositionOnly),
            Sys.Make("Heal", Phase.Update, writes: HealthOnly),
            Sys.Make("Look", Phase.Update, reads: VelocityOnly),
        ]);

        var batches = schedule.Batches(Phase.Update);

        Assert.Equal(1, batches.Count);
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(0, batches[0].DependenciesOf(i).Count, $"System {i}");
        }
    }

    [Case]
    public static void A_write_conflicts_with_a_read_or_a_write_of_the_same_Component_and_the_earlier_System_goes_first()
    {
        var schedule = new Schedule(
        [
            Sys.Make("WritePosition", Phase.Update, writes: PositionOnly),
            Sys.Make("ReadPosition", Phase.Update, reads: PositionOnly),
            Sys.Make("ReadPositionToo", Phase.Update, reads: PositionOnly),
            Sys.Make("WritePositionAgain", Phase.Update, writes: PositionOnly),
        ]);

        var batch = schedule.Batches(Phase.Update).Single();

        Assert.SequenceEqual([], batch.DependenciesOf(0));
        Assert.SequenceEqual([0], batch.DependenciesOf(1));
        Assert.SequenceEqual([0], batch.DependenciesOf(2));
        Assert.SequenceEqual([0, 1, 2], batch.DependenciesOf(3));
    }

    [Case]
    public static void An_Exclusive_System_conflicts_with_every_other_System()
    {
        var schedule = new Schedule(
        [
            Sys.Make("Before", Phase.Update, writes: HealthOnly),
            Sys.Make("Alone", Phase.Update, exclusive: true),
            Sys.Make("After", Phase.Update),
        ]);

        var batch = schedule.Batches(Phase.Update).Single();

        Assert.SequenceEqual([0], batch.DependenciesOf(1));
        Assert.SequenceEqual([1], batch.DependenciesOf(2));
    }

    [Case]
    public static void An_explicit_constraint_is_a_dependency_even_without_a_conflict()
    {
        var schedule = new Schedule(
        [
            Sys.Make("Second", Phase.Update, after: ["First"]),
            Sys.Make("First", Phase.Update),
        ]);

        var batch = schedule.Batches(Phase.Update).Single();

        Assert.SequenceEqual(["First", "Second"], batch.Systems.Select(s => s.Name));
        Assert.SequenceEqual([0], batch.DependenciesOf(1));
    }

    [Case]
    public static void A_sync_point_goes_before_the_first_Query_that_follows_a_Command_Buffer_user()
    {
        var schedule = new Schedule(
        [
            Sys.Make("Spawns", Phase.Update, commands: true),
            Sys.Make("Unrelated", Phase.Update),
            Sys.Make("Queries", Phase.Update, reads: PositionOnly),
            Sys.Make("QueriesToo", Phase.Update, reads: VelocityOnly),
        ]);

        var batches = schedule.Batches(Phase.Update);

        Assert.Equal(2, batches.Count);
        Assert.SequenceEqual(["Spawns", "Unrelated"], batches[0].Systems.Select(s => s.Name));
        Assert.SequenceEqual(["Queries", "QueriesToo"], batches[1].Systems.Select(s => s.Name));
    }

    [Case]
    public static void No_sync_point_is_needed_when_nothing_later_iterates_Entities()
    {
        var schedule = new Schedule([Sys.Make("Spawns", Phase.Update, commands: true), Sys.Make("Logs", Phase.Update)]);

        Assert.Equal(1, schedule.Batches(Phase.Update).Count);
    }

    [Case]
    public static void An_Exclusive_System_after_a_Command_Buffer_user_gets_a_sync_point_first()
    {
        var schedule = new Schedule([Sys.Make("Spawns", Phase.Update, commands: true), Sys.Make("Alone", Phase.Update, exclusive: true)]);

        Assert.Equal(2, schedule.Batches(Phase.Update).Count);
    }

    [Case]
    public static void Command_Buffers_apply_at_the_sync_point_in_System_order_and_later_Systems_see_the_result()
    {
        var seen = new List<int>();
        var schedule = new Schedule(
        [
            Sys.Make("SpawnFirst", Phase.Update, commands: true, run: (_, commands) => commands!.Add(commands.Create(), new Health { Value = 1 })),
            Sys.Make("SpawnSecond", Phase.Update, commands: true, run: (_, commands) => commands!.Add(commands.Create(), new Health { Value = 2 })),
            Sys.Make("Count", Phase.Update, reads: HealthOnly, run: (world, _) => CollectHealth(world, seen)),
        ]);
        using var world = new World();

        schedule.Run(Phase.Update, world);
        Assert.SequenceEqual([1, 2], seen);

        // The buffers were cleared after applying, so a second run adds exactly two more and the first run's Entities are still there.
        seen.Clear();
        schedule.Run(Phase.Update, world);
        Assert.SequenceEqual([1, 2, 1, 2], seen);
    }

    [Case]
    public static void Commands_recorded_in_the_last_batch_are_applied_at_the_end_of_the_Phase()
    {
        var schedule = new Schedule([Sys.Make("Spawns", Phase.Update, commands: true, run: (_, commands) => commands!.Create())]);
        using var world = new World();

        schedule.Run(Phase.Update, world);

        Assert.Equal(1, world.EntityCount);
    }

    [Case]
    public static void A_batch_refuses_a_System_whose_dependency_has_not_run()
    {
        var schedule = new Schedule([Sys.Make("Writes", Phase.Update, writes: HealthOnly), Sys.Make("Reads", Phase.Update, reads: HealthOnly)]);
        using var world = new World();

        var error = Assert.Throws<InvalidOperationException>(() => schedule.Run(Phase.Update, world, new ReverseExecutor()));

        Assert.True(error.Message.Contains("Writes", StringComparison.Ordinal), error.Message);
    }

    [Case]
    public static void A_batch_refuses_to_run_a_System_twice_or_to_finish_with_one_unrun()
    {
        var schedule = new Schedule([Sys.Make("Only", Phase.Update)]);
        using var world = new World();

        Assert.Throws<InvalidOperationException>(() => schedule.Run(Phase.Update, world, new DoubleExecutor()));
        Assert.Throws<InvalidOperationException>(() => schedule.Run(Phase.Update, world, new SkippingExecutor()));
    }

    [Case]
    public static void The_parallel_executor_gives_the_serial_result_where_threads_exist()
    {
        if (!ParallelExecutor.IsSupported)
        {
            Assert.Throws<PlatformNotSupportedException>(() => new ParallelExecutor());
            Assert.True(SystemExecutors.Default is SerialExecutor, "the default executor is the serial one when threads are unavailable");
            return;
        }

        Assert.True(SystemExecutors.Default is ParallelExecutor, "the default executor is the parallel one where threads exist");
        var serial = RunTwiceWith(new SerialExecutor());
        var parallel = RunTwiceWith(new ParallelExecutor(4));

        Assert.SequenceEqual(serial, parallel);
    }

    private static List<int> RunTwiceWith(ISystemExecutor executor)
    {
        var seen = new List<int>();
        var schedule = new Schedule(
        [
            Sys.Make("Spawn", Phase.Update, commands: true, run: (_, commands) => commands!.Add(commands.Create(), new Health { Value = 7 })),
            Sys.Make("Triple", Phase.Update, writes: HealthOnly, run: (world, _) => ForEachHealth(world, (ref Health h) => h.Value *= 3)),
            Sys.Make("Plus", Phase.Update, writes: HealthOnly, run: (world, _) => ForEachHealth(world, (ref Health h) => h.Value += 1)),
            Sys.Make("Read", Phase.Update, reads: HealthOnly, run: (world, _) => CollectHealth(world, seen)),
        ]);
        using var world = new World();
        schedule.Run(Phase.Update, world, executor);
        schedule.Run(Phase.Update, world, executor);
        return seen;
    }

    private delegate void HealthAction(ref Health health);

    private static void ForEachHealth(World world, HealthAction action)
    {
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (!archetype.Has(Health.Descriptor))
            {
                continue;
            }

            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                var column = archetype.GetChunk(c).GetColumn<Health>();
                for (var i = 0; i < column.Length; i++)
                {
                    action(ref column[i]);
                }
            }
        }
    }

    private static void CollectHealth(World world, List<int> into) => ForEachHealth(world, (ref Health h) => into.Add(h.Value));

    private sealed class ReverseExecutor : ISystemExecutor
    {
        public void Execute(SystemBatch batch, World world)
        {
            for (var i = batch.Systems.Count - 1; i >= 0; i--)
            {
                batch.Run(world, i);
            }
        }
    }

    private sealed class DoubleExecutor : ISystemExecutor
    {
        public void Execute(SystemBatch batch, World world)
        {
            batch.Run(world, 0);
            batch.Run(world, 0);
        }
    }

    private sealed class SkippingExecutor : ISystemExecutor
    {
        public void Execute(SystemBatch batch, World world)
        {
        }
    }
}
