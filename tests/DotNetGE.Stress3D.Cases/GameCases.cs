using System;
using System.Collections.Generic;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Input;
using DotNetGE.Systems;
using DotNetGE.Testing.Cases;

namespace Stress3D.Cases;

/// <summary>
/// The rules of the 3D stress sample (ADR 0044): the levels it steps through, what each one builds, the crowd that walks, and that a steady-state Frame allocates nothing. They run on the
/// headless layer's virtual clock with no renderer at all, so they say what the Game is and the Presenter's Cases say how it looks.
/// </summary>
public static class GameCases
{
    /// <summary>The scale levels are the numbers the demo reports its target against: instances and characters.</summary>
    [Case]
    public static void The_levels_climb_from_500_instances_to_128000_and_the_crowd_grows_with_them()
    {
        Assert.Equal(12, Levels.Count);
        int[] instances = [500, 1000, 2000, 4000, 8000, 16000, 24000, 32000, 48000, 64000, 96000, 128000];
        int[] characters = [8, 16, 32, 64, 128, 192, 224, 256, 320, 384, 512, 640];
        for (var level = 0; level < Levels.Count; level++)
        {
            Assert.Equal(instances[level], Levels.Instances(level), "instances at level " + level);
            Assert.Equal(characters[level], Levels.Characters(level), "characters at level " + level);
            Assert.Equal(instances[level] - characters[level], Levels.Props(level), "props at level " + level);
        }

        Assert.Equal(0, Levels.Clamp(-3), "below the lowest clamps to it");
        Assert.Equal(Levels.Highest, Levels.Clamp(99), "above the highest clamps to it");
    }

    /// <summary>The Game starts on level 0 and has built exactly the props and characters it asks for.</summary>
    [Case]
    public static void The_Game_builds_the_first_level_before_it_is_played()
    {
        using var rig = new Rig();

        rig.Step(2);

        Assert.Equal(0, rig.Host.Level);
        var (props, walkers) = Count(rig.World);
        Assert.Equal(Levels.Props(0), props, "props at level 0");
        Assert.Equal(Levels.Characters(0), walkers, "characters at level 0");
        Assert.Equal(Levels.Instances(0), props + walkers, "instances at level 0");
    }

    /// <summary>Stepping up builds what the next level adds, level by level, to the 128000 of the last.</summary>
    [Case]
    public static void Stepping_up_builds_each_level_and_stops_at_the_highest()
    {
        using var rig = new Rig(o => o.LocalInput = false);
        rig.Step(2);

        for (var level = 1; level < Levels.Count; level++)
        {
            rig.Host.RequestLevel(level);
            rig.Step(2);

            Assert.Equal(level, rig.Host.Level, "level after asking for " + level);
            var (props, walkers) = Count(rig.World);
            Assert.Equal(Levels.Props(level), props, "props at level " + level);
            Assert.Equal(Levels.Characters(level), walkers, "characters at level " + level);
            Assert.Equal(Levels.Instances(level), props + walkers, "instances at level " + level);
        }

        rig.Host.RequestLevel(Levels.Highest + 5);
        rig.Step(2);
        Assert.Equal(Levels.Highest, rig.Host.Level, "a request above the highest level stops at it");
    }

    /// <summary>Stepping down removes the highest-numbered props and characters, so what is left is exactly what the lower level has, the same ones it always had.</summary>
    [Case]
    public static void Stepping_down_removes_the_highest_numbered_props_and_characters()
    {
        using var rig = new Rig(o => o.LocalInput = false);
        rig.Host.RequestLevel(4);
        rig.Step(2);
        rig.Host.RequestLevel(1);
        rig.Step(2);

        Assert.Equal(1, rig.Host.Level);
        var props = new HashSet<int>();
        var walkers = new HashSet<int>();
        Indices(rig.World, props, walkers);
        Assert.Equal(Levels.Props(1), props.Count, "props left at level 1");
        Assert.Equal(Levels.Characters(1), walkers.Count, "characters left at level 1");
        for (var i = 0; i < Levels.Props(1); i++)
        {
            Assert.True(props.Contains(i), "prop " + i + " is still there");
        }

        for (var i = 0; i < Levels.Characters(1); i++)
        {
            Assert.True(walkers.Contains(i), "character " + i + " is still there");
        }

        rig.Host.RequestLevel(0);
        rig.Step(2);
        rig.Host.RequestLevel(-4);
        rig.Step(2);
        Assert.Equal(0, rig.Host.Level, "a request below the lowest level stops at it");
        Assert.Equal(Levels.Instances(0), Sum(Count(rig.World)), "the lowest level's instances");
    }

    /// <summary>The Up and Down keys step the scale, once per press, through the Input bridge.</summary>
    [Case]
    public static void The_keys_step_the_scale_once_per_press()
    {
        using var rig = new Rig();
        var step = Rig.Ms(Rig.FrameMs);
        rig.Step(2);

        var at = rig.Layer.Clock + step;
        rig.Layer.ScriptInput(at, new InputEvent(InputEventKind.KeyDown, at, Keys.Up, 0));
        rig.Step(10);
        Assert.Equal(1, rig.Host.Level, "a held Up key is one step, not a step a Frame");

        at = rig.Layer.Clock + step;
        rig.Layer.ScriptInput(at, new InputEvent(InputEventKind.KeyUp, at, Keys.Up));
        rig.Step(2);
        at = rig.Layer.Clock + step;
        rig.Layer.ScriptInput(at, new InputEvent(InputEventKind.KeyDown, at, Keys.Down, 0));
        rig.Step(2);
        Assert.Equal(0, rig.Host.Level, "the Down key steps back");
    }

    /// <summary>Props are scattered over the whole arena at every level, a quarter of them are foliage, and each has the position, kind and scale the layout gives its index.</summary>
    [Case]
    public static void Props_stand_where_the_layout_puts_them_and_a_quarter_are_foliage()
    {
        using var rig = new Rig(o => o.LocalInput = false);
        rig.Host.RequestLevel(3);
        rig.Step(2);

        var foliage = 0;
        var count = 0;
        var minX = float.MaxValue;
        var maxX = float.MinValue;
        var minZ = float.MaxValue;
        var maxZ = float.MinValue;
        ForEachProp(rig.World, prop =>
        {
            count++;
            var (x, z) = Layout.PropPosition(prop.Index);
            Assert.Equal(x, prop.X, "prop " + prop.Index + " x");
            Assert.Equal(z, prop.Z, "prop " + prop.Index + " z");
            Assert.Equal(Layout.PropKind(prop.Index), prop.Kind, "prop " + prop.Index + " kind");
            Assert.Equal(Layout.PropScale(prop.Index), prop.Scale, "prop " + prop.Index + " scale");
            Assert.True(prop.Scale >= 0.6f && prop.Scale <= 1.4f, "scale in range: " + prop.Scale);
            foliage += prop.Kind == Levels.FoliageKind ? 1 : 0;
            minX = Math.Min(minX, prop.X);
            maxX = Math.Max(maxX, prop.X);
            minZ = Math.Min(minZ, prop.Z);
            maxZ = Math.Max(maxZ, prop.Z);
        });

        Assert.Equal(Levels.Props(3), count, "props at level 3");
        Assert.Equal(count / 4, foliage, "a quarter of the props are foliage");
        Assert.True(minX < -Layout.ArenaHalf * 0.95f && maxX > Layout.ArenaHalf * 0.95f, "the props reach both sides of the arena in x: " + minX + " to " + maxX);
        Assert.True(minZ < -Layout.ArenaHalf * 0.95f && maxZ > Layout.ArenaHalf * 0.95f, "the props reach both sides of the arena in z: " + minZ + " to " + maxZ);
    }

    /// <summary>The crowd walks, and stays inside the arena for as long as it is watched.</summary>
    [Case]
    public static void The_crowd_walks_and_stays_inside_the_arena()
    {
        using var rig = new Rig(o => o.LocalInput = false);
        rig.Host.RequestLevel(2);
        rig.Step(2);
        var start = new Dictionary<int, (float X, float Z)>();
        ForEachWalker(rig.World, w => start[w.Index] = (w.X, w.Z));
        var limit = Layout.ArenaHalf - Layout.WalkMargin + 0.01f;

        var moved = 0;
        for (var round = 0; round < 10; round++)
        {
            rig.Step(100);
            ForEachWalker(rig.World, w =>
            {
                Assert.True(Math.Abs(w.X) <= limit && Math.Abs(w.Z) <= limit, "character " + w.Index + " is inside the arena: " + w.X + ", " + w.Z);
            });
        }

        ForEachWalker(rig.World, w =>
        {
            var (x, z) = start[w.Index];
            moved += Math.Abs(w.X - x) + Math.Abs(w.Z - z) > 1f ? 1 : 0;
        });
        Assert.Equal(Levels.Characters(2), start.Count, "characters at level 2");
        Assert.True(moved >= Levels.Characters(2) * 9 / 10, "the crowd moved: " + moved + " of " + start.Count + " characters are more than a metre from where they began");
    }

    /// <summary>The same input on a fresh Game gives the same World, Frame for Frame (the Recording's whole premise).</summary>
    [Case]
    public static void Two_sessions_of_the_same_script_agree_on_every_World_hash()
    {
        using var first = new Rig();
        using var second = new Rig();
        Session.Run(first.Host, first.Layer, first.Frame, 120);
        Session.Run(second.Host, second.Layer, second.Frame, 120);

        var a = first.Record();
        var b = second.Record();

        Assert.Equal(a.Frames.Count, b.Frames.Count);
        for (var i = 0; i < a.Frames.Count; i++)
        {
            Assert.Equal(a.Frames[i].WorldHash, b.Frames[i].WorldHash, "World hash of Frame " + i);
        }
    }

    /// <summary>
    /// The Game's Systems allocate nothing in a Fixed Update once they have settled on a level, at the lowest level, a middle one and the highest: the crowd walks and the camera turns with no heap memory
    /// taken, however many props and characters there are (showcase-demos/14). The Systems are run through the Schedule on the serial executor, as the frame-time harness runs its scenes, so what is measured is
    /// the sample's own rules and not the Platform Layer's per-Frame bookkeeping, which the engine's frame baseline holds to its own budget. Every Fixed Update is measured on its own; the one that builds or
    /// removes a level's entities is not steady state and is not measured.
    /// </summary>
    [Case]
    public static void A_steady_state_Frame_of_the_Game_allocates_nothing_at_any_level()
    {
        foreach (var level in new[] { 0, 3, Levels.Highest })
        {
            using var world = new World();
            var schedule = new Schedule(Stress3D.GeneratedSystems.All, null);
            var executor = new SerialExecutor();
            schedule.Run(Phase.Startup, world, executor);
            world.SetResource(new StressInput { Wanted = level + 1 });
            for (var i = 0; i < 30; i++)
            {
                schedule.Run(Phase.FixedUpdate, world, executor);
            }

            var reached = world.GetResource<Stage>();
            Assert.Equal(level, reached.Level, "level reached: tick " + reached.Tick + ", changes " + reached.Changes + ", props " + reached.PropsBuilt + ", wanted " + world.GetResource<StressInput>().Wanted);
            // Steady state is found by running: a runtime's own compiler (the tiered JIT on CoreCLR, the interpreter's and the AOT's one-off work on Mono) allocates on the thread that triggers it, now and
            // then, for a while after a method first runs, and when that stops depends on the machine and its load. A rule that allocated every Fixed Update, or every few, would never string together a run of nothing.
            const int Steady = 100;
            var run = 0;
            var last = 0L;
            for (var i = 0; i < 20000 && run < Steady; i++)
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                schedule.Run(Phase.FixedUpdate, world, executor);
                var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                if (allocated == 0)
                {
                    run++;
                }
                else
                {
                    run = 0;
                    last = allocated;
                }
            }

            Assert.Equal(0L, run >= Steady ? 0L : last, "bytes the last Fixed Update that allocated took at level " + level + " (" + Levels.Instances(level) + " instances), with no run of " + Steady + " Fixed Updates that allocated nothing");
        }
    }

    private static int Sum((int Props, int Walkers) count) => count.Props + count.Walkers;

    private static (int Props, int Walkers) Count(World world)
    {
        var props = 0;
        var walkers = 0;
        ForEachProp(world, _ => props++);
        ForEachWalker(world, _ => walkers++);
        return (props, walkers);
    }

    private static void Indices(World world, HashSet<int> props, HashSet<int> walkers)
    {
        ForEachProp(world, p => props.Add(p.Index));
        ForEachWalker(world, w => walkers.Add(w.Index));
    }

    private static void ForEachProp(World world, Action<Prop> visit)
    {
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (!archetype.Has(Prop.Descriptor))
            {
                continue;
            }

            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.GetChunk(c);
                var column = chunk.GetColumn<Prop>();
                for (var i = 0; i < chunk.Count; i++)
                {
                    visit(column[i]);
                }
            }
        }
    }

    private static void ForEachWalker(World world, Action<Walker> visit)
    {
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (!archetype.Has(Walker.Descriptor))
            {
                continue;
            }

            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.GetChunk(c);
                var column = chunk.GetColumn<Walker>();
                for (var i = 0; i < chunk.Count; i++)
                {
                    visit(column[i]);
                }
            }
        }
    }
}
