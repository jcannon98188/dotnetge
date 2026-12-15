using System.Collections.Generic;
using System.Linq;
using DotNetGE.Ecs;
using DotNetGE.Systems;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Core.Cases;

/// <summary>The generated Systems of <see cref="TestSystems"/> run through the real scheduler on this host.</summary>
public static class GeneratedSystemCases
{
    [Case]
    public static void The_generator_derives_declared_access_from_the_parameters()
    {
        var all = GeneratedSystems.All.ToDictionary(s => s.Name);

        var move = all["DotNetGE.Core.Cases.TestSystems.Move"];
        Assert.SequenceEqual(["DotNetGE.Core.Cases.Position"], move.Writes.Select(c => c.Name));
        Assert.SequenceEqual(["DotNetGE.Core.Cases.Velocity"], move.Reads.Select(c => c.Name));
        Assert.SequenceEqual(["Motion"], move.Sets);
        Assert.False(move.UsesCommands);
        Assert.False(move.IsExclusive);

        var reap = all["DotNetGE.Core.Cases.TestSystems.Reap"];
        Assert.SequenceEqual(["DotNetGE.Core.Cases.Health"], reap.Reads.Select(c => c.Name));
        Assert.Equal(0, reap.Writes.Count);
        Assert.True(reap.UsesCommands);
        Assert.SequenceEqual(["Vitals"], reap.After);

        var spawn = all["DotNetGE.Core.Cases.TestSystems.Spawn"];
        Assert.False(spawn.HasQuery);
        Assert.Equal(Phase.Startup, spawn.Phase);

        var count = all["DotNetGE.Core.Cases.TestSystems.CountRun"];
        Assert.True(count.IsExclusive);
        Assert.Equal(Phase.Shutdown, count.Phase);
    }

    [Case]
    public static void The_registry_is_in_full_name_order()
    {
        var names = GeneratedSystems.All.Select(s => s.Name).ToList();

        Assert.SequenceEqual(names.OrderBy(n => n, System.StringComparer.Ordinal), names);
    }

    [Case]
    public static void Generated_Systems_run_in_constraint_order_with_a_sync_point_before_the_Query_after_Reap()
    {
        var schedule = new Schedule(GeneratedSystems.All);

        Assert.SequenceEqual(
            ["DotNetGE.Core.Cases.TestSystems.Decay", "DotNetGE.Core.Cases.TestSystems.Move", "DotNetGE.Core.Cases.TestSystems.Reap", "DotNetGE.Core.Cases.TestSystems.Shift"],
            schedule.Order(Phase.Update).Select(s => s.Name));
        Assert.Equal(2, schedule.Batches(Phase.Update).Count);
        Assert.SequenceEqual(["DotNetGE.Core.Cases.TestSystems.Shift"], schedule.Batches(Phase.Update)[1].Systems.Select(s => s.Name));
    }

    [Case]
    public static void Generated_Systems_produce_the_hand_worked_result()
    {
        var schedule = new Schedule(GeneratedSystems.All);
        using var world = new World();

        schedule.Run(Phase.Startup, world, new SerialExecutor());
        Assert.SequenceEqual(["0,0,2", "10,10,1", "5,5,3"], Describe(world).OrderBy(s => s, System.StringComparer.Ordinal));

        // Worked by hand. Decay: healths 1, 0, 2. Move (the statue is Frozen and stays): walker (1,2), runner (4,5).
        // Reap queues the statue (health 0); the sync point destroys it. Shift adds health to Y: walker (1,3), runner (4,7).
        schedule.Run(Phase.Update, world, new SerialExecutor());
        Assert.SequenceEqual(["1,3,1", "4,7,2"], Describe(world).OrderBy(s => s, System.StringComparer.Ordinal));

        // Second run: healths 0 and 1, walker moves to (2,5) and is reaped, runner moves to (3,7) and Shift makes it (3,8).
        schedule.Run(Phase.Update, world, new SerialExecutor());
        Assert.SequenceEqual(["3,8,1"], Describe(world));
        Assert.Equal(1, world.EntityCount);
    }

    [Case]
    public static void An_Exclusive_System_gets_the_whole_World()
    {
        var schedule = new Schedule(GeneratedSystems.All);
        using var world = new World();
        schedule.Run(Phase.Startup, world);
        TestSystems.ExclusiveRuns = 0;

        schedule.Run(Phase.Shutdown, world);

        Assert.Equal(3, TestSystems.ExclusiveRuns);
    }

    private static List<string> Describe(World world)
    {
        var rows = new List<string>();
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (!archetype.Has(Position.Descriptor) || !archetype.Has(Health.Descriptor))
            {
                continue;
            }

            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.GetChunk(c);
                var positions = chunk.GetColumn<Position>();
                var healths = chunk.GetColumn<Health>();
                for (var i = 0; i < chunk.Count; i++)
                {
                    rows.Add($"{positions[i].X},{positions[i].Y},{healths[i].Value}");
                }
            }
        }

        return rows;
    }
}
