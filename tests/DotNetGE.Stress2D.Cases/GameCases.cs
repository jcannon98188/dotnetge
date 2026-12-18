using System;
using DotNetGE.Physics2D;
using DotNetGE.Testing.Cases;

namespace Stress2D.Cases;

/// <summary>
/// The stress Game on the headless layer's virtual clock (ADR 0044): the ladder puts the step's sprites and bodies into the World, steps on every StepTicks, finishes on the last, and the Systems keep what is in the World
/// in its arena. The oracle is the ladder written out by hand (<see cref="StressLadder.Scripted"/>: 40 sprites and 6 bodies, 120 and 12, 300 and 24) and the arena's size, not the code that fills it.
/// </summary>
public static class GameCases
{
    [Case]
    public static void The_first_step_puts_its_sprites_and_bodies_into_the_World_in_the_first_Fixed_Updates()
    {
        using var rig = new Rig();

        rig.Step(3);

        var counts = rig.Host.Counts();
        Assert.Equal(0, counts.Step);
        Assert.Equal(40, counts.Sprites);
        Assert.Equal(6, counts.Bodies);
        Assert.Equal(0, counts.Particles);
        var list = new DrawList();
        rig.Host.Fill(list);
        Assert.Equal(46, list.Count, "what there is to draw is the sprites and the bodies");
    }

    [Case]
    public static void A_step_does_not_count_as_settled_until_its_first_Fixed_Updates_are_over()
    {
        using var rig = new Rig();

        rig.Step(Rig.SettleTicks - 2);
        Assert.False(rig.Host.Counts().Settled);

        rig.Step(4);
        Assert.True(rig.Host.Counts().Settled);
    }

    [Case]
    public static void The_ladder_climbs_one_step_every_StepTicks_and_finishes_on_the_last()
    {
        using var rig = new Rig();

        rig.Step(Rig.StepTicks - 2);
        Assert.Equal(0, rig.Host.Counts().Step);

        rig.Step(4);
        var second = rig.Host.Counts();
        Assert.Equal(1, second.Step);
        Assert.Equal(120, second.Sprites);
        Assert.Equal(12, second.Bodies);
        Assert.Equal(2_048, second.Particles);
        Assert.False(second.Finished);
        Assert.False(second.Settled, "the new step is filling again");

        rig.Step(Rig.StepTicks);
        var third = rig.Host.Counts();
        Assert.Equal(2, third.Step);
        Assert.Equal(300, third.Sprites);
        Assert.Equal(24, third.Bodies);
        Assert.Equal(4_096, third.Particles);

        rig.Step(Rig.StepTicks * 3);
        var done = rig.Host.Counts();
        Assert.True(done.Finished);
        Assert.Equal(2, done.Step, "the ladder stays on its last step");
        Assert.Equal(300, done.Sprites);
        Assert.Equal(24, done.Bodies);
    }

    [Case]
    public static void A_step_adds_at_most_a_number_of_sprites_and_bodies_to_the_World_each_Fixed_Update()
    {
        using var rig = new Rig(o =>
        {
            o.SpritesPerTick = 10;
            o.BodiesPerTick = 2;
        });

        rig.Step(1);
        Assert.Equal(0, rig.Host.Counts().Sprites, "the first Frame builds the World and runs no Fixed Update");

        rig.Step(1);
        Assert.Equal(10, rig.Host.Counts().Sprites);
        Assert.Equal(2, rig.Host.Counts().Bodies);

        rig.Step(2);
        Assert.Equal(30, rig.Host.Counts().Sprites);
        Assert.Equal(6, rig.Host.Counts().Bodies);

        rig.Step(10);
        Assert.Equal(40, rig.Host.Counts().Sprites);
        Assert.Equal(6, rig.Host.Counts().Bodies);
    }

    [Case]
    public static void The_swarm_stays_inside_the_view_however_long_it_flies()
    {
        using var rig = new Rig();
        rig.Step(Rig.StepTicks * 3 + 400);
        var list = new DrawList();

        rig.Host.Fill(list);

        var swarmers = 0;
        foreach (var item in list.Items)
        {
            if (item.Kind != DrawKind.Swarmer)
            {
                continue;
            }

            swarmers++;
            Assert.True(Math.Abs(item.X) <= StressRules.HalfWidth + 1e-3f, "x " + item.X);
            Assert.True(Math.Abs(item.Y) <= StressRules.HalfHeight + 1e-3f, "y " + item.Y);
        }

        Assert.Equal(300, swarmers);
    }

    [Case]
    public static void The_swarm_moves_and_the_flipbook_turns_through_all_its_frames()
    {
        using var rig = new Rig();
        rig.Step(3);
        var before = new DrawList();
        var after = new DrawList();
        rig.Host.Fill(before);
        var seen = new bool[StressRules.FlipbookFrames];

        for (var tick = 0; tick < StressRules.FlipbookTicks * StressRules.FlipbookFrames; tick++)
        {
            rig.Step(1);
            rig.Host.Fill(after);
            foreach (var item in after.Items)
            {
                if (item.Kind == DrawKind.Swarmer)
                {
                    Assert.True(item.Frame >= 0 && item.Frame < StressRules.FlipbookFrames, "frame " + item.Frame);
                    seen[item.Frame] = true;
                }
            }
        }

        Assert.True(Array.TrueForAll(seen, s => s), "every frame of the flipbook was shown");
        var moved = 0;
        var firstBefore = before.Items;
        var firstAfter = after.Items;
        for (var i = 0; i < 40; i++)
        {
            if (firstBefore[i].X != firstAfter[i].X || firstBefore[i].Y != firstAfter[i].Y)
            {
                moved++;
            }
        }

        Assert.True(moved >= 35, "the sprites fly: " + moved + " of 40 are not where they were");
    }

    [Case]
    public static void The_bodies_fall_and_pile_up_on_the_floor_inside_the_walls()
    {
        using var rig = new Rig();
        rig.Step(Rig.StepTicks * 3);
        var list = new DrawList();

        rig.Host.Fill(list);

        var balls = 0;
        foreach (var item in list.Items)
        {
            if (item.Kind != DrawKind.Ball)
            {
                continue;
            }

            balls++;
            Assert.True(item.Y >= -StressRules.HalfHeight + StressRules.BallRadius - 0.05f, "a ball does not sink into the floor: y " + item.Y);
            Assert.True(Math.Abs(item.X) <= StressRules.HalfWidth + 0.01f, "a ball stays between the walls: x " + item.X);
            Assert.True(item.Frame >= 0 && item.Frame < StressRules.BallTints, "tint " + item.Frame);
        }

        Assert.Equal(24, balls);
    }

    [Case]
    public static void A_ball_dropped_from_the_top_row_reaches_the_floor()
    {
        using var rig = new Rig(o => o.Steps = [new StressStep(0, 0, 134)]);
        rig.Step(250);
        var list = new DrawList();

        rig.Host.Fill(list);

        var lowest = float.MaxValue;
        var highest = float.MinValue;
        foreach (var item in list.Items)
        {
            lowest = Math.Min(lowest, item.Y);
            highest = Math.Max(highest, item.Y);
        }

        Assert.Equal(134, list.Count);
        Assert.Near(-StressRules.HalfHeight + StressRules.BallRadius, lowest, 0.05f, "the pile rests on the floor");
        Assert.True(highest < -StressRules.HalfHeight + 0.4f + 2 * StressRules.BallRadius * 2f, "two rows of balls: " + highest);
    }

    [Case]
    public static void The_same_options_give_the_same_World_and_a_different_seed_gives_another()
    {
        using var a = new Rig();
        using var b = new Rig();
        using var c = new Rig(o => o.Seed = 7);

        a.Step(60);
        b.Step(60);
        c.Step(60);

        Assert.Equal(DotNetGE.Recordings.WorldHash.Of(a.Game), DotNetGE.Recordings.WorldHash.Of(b.Game));
        Assert.NotEqual(DotNetGE.Recordings.WorldHash.Of(a.Game), DotNetGE.Recordings.WorldHash.Of(c.Game));
    }

    [Case]
    public static void The_physics_settings_run_one_step_per_Fixed_Update()
    {
        using var rig = new Rig();
        rig.Step(2);
        var found = false;
        var world = rig.World;
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (!archetype.Has(PhysicsSettings2D.Descriptor))
            {
                continue;
            }

            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.GetChunk(c);
                for (var i = 0; i < chunk.Count; i++)
                {
                    found = true;
                    Assert.Near(1f / StressHost.Hz, world.Get<PhysicsSettings2D>(chunk.Entities[i]).TimeStep, 1e-6f);
                }
            }
        }

        Assert.True(found, "the World holds the physics settings");
    }

    [Case]
    public static void A_ladder_with_no_steps_is_refused()
    {
        Assert.Throws<ArgumentException>(() => new StressHost(StressHost.DefaultOptions(), new StressOptions { Steps = [] }));
    }
}
