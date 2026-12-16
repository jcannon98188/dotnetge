using System;
using System.Collections.Generic;
using System.Numerics;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Systems;
using DotNetGE.Testing.Cases;
using DotNetGE.Transforms;

namespace DotNetGE.Core.Cases;

/// <summary>
/// The Transform Systems (ADR 0011) through the public API: world matrices resolved through parent links against the double-precision reference model, and the
/// previous-Transform capture that feeds interpolation, driven by a real Game on its fixed-step clock.
/// </summary>
public static class TransformSystemCases
{
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(20);

    private static Game NewGame(IEnumerable<SystemDescriptor>? extra = null, int fixedUpdatesPerSecond = 50)
    {
        var systems = new List<SystemDescriptor>(TransformSystems.Create());
        if (extra is not null)
        {
            systems.AddRange(extra);
        }

        return new Game(systems, new GameOptions { FixedUpdatesPerSecond = fixedUpdatesPerSecond, Executor = new SerialExecutor() });
    }

    private static void RunFrame(Game game, TimeSpan timestamp) => game.Frame(new FrameRequest(timestamp, new SurfaceDescription(64, 64)), InputBatch.Empty);

    private static LocalTransform Local(in RefTrs t) => new() { Position = t.PositionF, Rotation = t.RotationF, Scale = t.ScaleF };

    /// <summary>The reference world matrix of node <paramref name="index"/>: its local matrix times its parent's, up the chain to a root (a node whose parent index is negative).</summary>
    private static double[] ReferenceWorld(int index, RefTrs[] locals, int[] parents)
    {
        var matrix = TransformReference.Compose(locals[index]);
        for (var up = parents[index]; up >= 0; up = parents[up])
        {
            matrix = TransformReference.Multiply(matrix, TransformReference.Compose(locals[up]));
        }

        return matrix;
    }

    [Case]
    public static void World_Transforms_of_random_hierarchies_match_the_reference()
    {
        var seed = CaseSeed.Use();
        var rng = new SeededRandom(seed);
        var tolerance = CoreTolerances.Get("transform-propagation-matrix");
        for (var trial = 0; trial < 60; trial++)
        {
            using var game = NewGame();
            var world = game.World;
            var count = 1 + rng.NextInt(40);
            var locals = new RefTrs[count];
            var parents = new int[count];
            var entities = new Entity[count];
            for (var i = 0; i < count; i++)
            {
                // Scales stay in [0.6, 1.6] and a parent is always an earlier node, so the product of up to seven scales stays small.
                var position = new[] { TransformReference.Range(ref rng, -5, 5), TransformReference.Range(ref rng, -5, 5), TransformReference.Range(ref rng, -5, 5) };
                var scale = new[] { TransformReference.Range(ref rng, 0.6, 1.6), TransformReference.Range(ref rng, 0.6, 1.6), TransformReference.Range(ref rng, 0.6, 1.6) };
                locals[i] = new RefTrs(position, TransformReference.RandomRotation(ref rng), scale);
                parents[i] = i > 0 && rng.NextInt(4) != 0 ? Math.Max(i - 1 - rng.NextInt(Math.Min(i, 3)), 0) : -1;
            }

            // Create the Entities in a shuffled order so the order they sit in storage has nothing to do with the order of the hierarchy.
            var order = new int[count];
            for (var i = 0; i < count; i++)
            {
                order[i] = i;
            }

            for (var i = count - 1; i > 0; i--)
            {
                var j = rng.NextInt(i + 1);
                (order[i], order[j]) = (order[j], order[i]);
            }

            foreach (var i in order)
            {
                entities[i] = world.Create();
                world.Add(entities[i], Local(locals[i]));
            }

            for (var i = 0; i < count; i++)
            {
                if (parents[i] >= 0)
                {
                    world.Add(entities[i], new ParentLink { Value = entities[parents[i]] });
                }
            }

            RunFrame(game, TimeSpan.Zero);

            for (var i = 0; i < count; i++)
            {
                var difference = TransformReference.MaxDifference(ReferenceWorld(i, locals, parents), world.Get<WorldTransform>(entities[i]).Matrix);
                Assert.Near(0.0, difference, tolerance, $"trial {trial}, node {i}, seed {seed}.");
            }
        }
    }

    [Case]
    public static void Entities_on_a_parent_cycle_are_roots_and_their_children_follow_them()
    {
        using var game = NewGame();
        var world = game.World;
        var a = world.Create();
        var b = world.Create();
        var child = world.Create();
        world.Add(a, LocalTransform.FromPosition(new Vector3(1, 0, 0)));
        world.Add(b, LocalTransform.FromPosition(new Vector3(0, 2, 0)));
        world.Add(child, LocalTransform.FromPosition(new Vector3(0, 0, 3)));
        world.Add(a, new ParentLink { Value = b });
        world.Add(b, new ParentLink { Value = a });
        world.Add(child, new ParentLink { Value = a });

        RunFrame(game, TimeSpan.Zero);

        Assert.Equal(new Vector3(1, 0, 0), world.Get<WorldTransform>(a).Position, "each Entity on the cycle is a root, so its world is its local");
        Assert.Equal(new Vector3(0, 2, 0), world.Get<WorldTransform>(b).Position);
        Assert.Equal(new Vector3(1, 0, 3), world.Get<WorldTransform>(child).Position, "a child of a cycle member hangs from that member's world");
    }

    [Case]
    public static void An_Entity_whose_parent_is_gone_or_has_no_Transform_is_a_root()
    {
        using var game = NewGame();
        var world = game.World;
        var parent = world.Create();
        var orphan = world.Create();
        var bare = world.Create();
        var underBare = world.Create();
        world.Add(orphan, LocalTransform.FromPosition(new Vector3(4, 0, 0)));
        world.Add(orphan, new ParentLink { Value = parent });
        world.Add(underBare, LocalTransform.FromPosition(new Vector3(0, 5, 0)));
        world.Add(underBare, new ParentLink { Value = bare });
        world.Destroy(parent);

        RunFrame(game, TimeSpan.Zero);

        Assert.Equal(new Vector3(4, 0, 0), world.Get<WorldTransform>(orphan).Position);
        Assert.Equal(new Vector3(0, 5, 0), world.Get<WorldTransform>(underBare).Position);
    }

    [Case]
    public static void A_moved_parent_moves_its_children_in_the_same_Frame()
    {
        using var game = NewGame();
        var world = game.World;
        var parent = world.Create();
        var child = world.Create();
        world.Add(parent, LocalTransform.FromPosition(new Vector3(10, 0, 0)));
        world.Add(child, LocalTransform.FromPosition(new Vector3(0, 1, 0)));
        world.Add(child, new ParentLink { Value = parent });
        RunFrame(game, TimeSpan.Zero);
        Assert.Equal(new Vector3(10, 1, 0), world.Get<WorldTransform>(child).Position);

        world.Get<LocalTransform>(parent).Position = new Vector3(20, 0, 0);
        RunFrame(game, Step / 2);

        Assert.Equal(new Vector3(20, 1, 0), world.Get<WorldTransform>(child).Position);
    }

    private static SystemDescriptor Mover(float perTick) => new(
        "Cases.Mover",
        Phase.FixedUpdate,
        (world, _) =>
        {
            for (var a = 0; a < world.ArchetypeCount; a++)
            {
                var archetype = world.GetArchetype(a);
                if (!archetype.Has(Velocity.Descriptor) || !archetype.Has(LocalTransform.Descriptor))
                {
                    continue;
                }

                for (var c = 0; c < archetype.ChunkCount; c++)
                {
                    var chunk = archetype.GetChunk(c);
                    var locals = chunk.GetColumn<LocalTransform>();
                    for (var i = 0; i < chunk.Count; i++)
                    {
                        locals[i].Position.X += perTick;
                    }
                }
            }
        },
        writes: [LocalTransform.Descriptor],
        reads: [Velocity.Descriptor],
        after: [TransformSystems.CaptureSet],
        before: [TransformSystems.PropagateSet]);

    [Case]
    public static void An_interpolated_Entity_is_drawn_between_its_last_two_Fixed_Update_positions()
    {
        using var game = NewGame([Mover(1f)]);
        var world = game.World;
        var time = game.Services.Get<TimeService>();
        var interpolated = world.Create();
        world.Add(interpolated, LocalTransform.Identity);
        world.Add(interpolated, new Velocity());
        world.Add<Interpolated>(interpolated);
        var plain = world.Create();
        world.Add(plain, LocalTransform.Identity);
        world.Add(plain, new Velocity());

        // Frames of 7 ms against a 20 ms Fixed Update step: most Frames own no tick or one, and the Interpolation Alpha walks through the step.
        var timestamp = TimeSpan.Zero;
        RunFrame(game, timestamp);
        for (var frame = 1; frame <= 120; frame++)
        {
            timestamp += TimeSpan.FromMilliseconds(7);
            RunFrame(game, timestamp);

            var ticks = time.FixedUpdateCount;
            var alpha = (float)time.InterpolationAlpha;
            Assert.Equal((float)ticks, world.Get<WorldTransform>(interpolated).Position.X, $"frame {frame}: the Entity has moved once per tick.");
            Assert.Equal((float)ticks, world.Get<WorldTransform>(plain).Position.X);
            if (ticks == 0)
            {
                continue;
            }

            Assert.True(world.Has<PreviousWorldTransform>(interpolated), "an interpolated Entity gets a previous Transform");
            Assert.False(world.Has<PreviousWorldTransform>(plain), "an Entity without the Tag does not");
            var drawn = TransformMath.Interpolate(world.Get<PreviousWorldTransform>(interpolated), world.Get<WorldTransform>(interpolated), alpha).Translation.X;
            Assert.Near((double)(ticks - 1 + alpha), drawn, CoreTolerances.Get("transform-interpolation-matrix"), $"frame {frame}, tick {ticks}, alpha {alpha}.");
        }
    }

    [Case]
    public static void A_new_interpolated_Entity_is_drawn_where_it_is_until_it_has_a_previous_Transform()
    {
        using var game = NewGame([Mover(1f)]);
        var world = game.World;
        var time = game.Services.Get<TimeService>();
        RunFrame(game, TimeSpan.Zero);

        var spawned = world.Create();
        world.Add(spawned, LocalTransform.FromPosition(new Vector3(100, 0, 0)));
        world.Add(spawned, new Velocity());
        world.Add<Interpolated>(spawned);

        RunFrame(game, Step + TimeSpan.FromMilliseconds(5));
        Assert.Equal(1L, time.FixedUpdateCount);
        Assert.Equal(101f, world.Get<WorldTransform>(spawned).Position.X);
        var first = world.Get<PreviousWorldTransform>(spawned);
        var drawn = TransformMath.Interpolate(first, world.Get<WorldTransform>(spawned), 0.25f).Translation.X;
        Assert.Equal(101f, drawn, "no slide in from the origin: until a previous Transform is captured the Entity is drawn at its current one");

        RunFrame(game, (2 * Step) + TimeSpan.FromMilliseconds(5));
        Assert.Equal(2L, time.FixedUpdateCount);
        Assert.Equal(101f, world.Get<PreviousWorldTransform>(spawned).Position.X, "the next Fixed Update captures where the Entity was");
        Assert.Equal(102f, world.Get<WorldTransform>(spawned).Position.X);
    }
}
