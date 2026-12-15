using System.Collections.Generic;
using DotNetGE.Ecs;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Core.Cases;

/// <summary>
/// The Text Store against a naive reference model under random operation sequences (ADR 0020). The model is two plain collections: the text each
/// Entity's Label refers to, and every handle the store ever issued with the text it was issued for. After each sweep the store must agree with
/// the model on which handles are alive and what they read, and no handle value may ever be issued twice.
/// </summary>
public static class TextStoreModelCases
{
    [Case]
    public static void Random_text_operations_with_frequent_sweeps_match_the_reference_model()
    {
        foreach (var seed in new ulong[] { 1, 2, 3, 0xC0FFEE, 0xDEADBEEF })
        {
            Run(seed, steps: 1500, sweepEvery: 25, entityLimit: 40);
        }
    }

    [Case]
    public static void Random_text_operations_with_rare_sweeps_match_the_reference_model()
    {
        foreach (var seed in new ulong[] { 11, 12, 13 })
        {
            Run(seed, steps: 3000, sweepEvery: 400, entityLimit: 200);
        }
    }

    [Case]
    public static void Churning_a_few_Entities_reuses_slots_but_never_a_handle_value()
    {
        foreach (var seed in new ulong[] { 21, 22 })
        {
            Run(seed, steps: 800, sweepEvery: 3, entityLimit: 4);
        }
    }

    private static void Run(ulong seed, int steps, int sweepEvery, int entityLimit)
    {
        var random = new SeededRandom(seed);
        using var world = new World();
        var entities = new List<Entity>();
        var held = new Dictionary<Entity, TextHandle>();
        var issued = new Dictionary<ulong, string>();
        var serial = 0;

        TextHandle Issue()
        {
            var text = $"text {serial++} of seed {seed}";
            var handle = world.Text.Create(text);
            Assert.False(handle.IsNone, "a created text has a handle");
            Assert.True(issued.TryAdd(handle.Value, text),$"handle {handle.Value:X} was issued twice (seed {seed}, step {serial})");
            return handle;
        }

        for (var step = 1; step <= steps; step++)
        {
            switch (random.NextInt(6))
            {
                case 0 when entities.Count < entityLimit:
                    {
                        var entity = world.Create();
                        var handle = Issue();
                        world.Add(entity, new Label { Text = handle });
                        entities.Add(entity);
                        held[entity] = handle;
                        break;
                    }

                case 1 when entities.Count > 0:
                    {
                        var entity = entities[random.NextInt(entities.Count)];
                        var handle = Issue();
                        world.Get<Label>(entity).Text = handle;
                        held[entity] = handle;
                        break;
                    }

                case 2 when entities.Count > 1:
                    {
                        var from = entities[random.NextInt(entities.Count)];
                        var to = entities[random.NextInt(entities.Count)];
                        world.Get<Label>(to).Text = world.Get<Label>(from).Text;
                        held[to] = held[from];
                        break;
                    }

                case 3 when entities.Count > 0:
                    {
                        var entity = entities[random.NextInt(entities.Count)];
                        world.Get<Label>(entity).Text = default;
                        held[entity] = default;
                        break;
                    }

                case 4 when entities.Count > 0:
                    {
                        var at = random.NextInt(entities.Count);
                        world.Destroy(entities[at]);
                        held.Remove(entities[at]);
                        entities.RemoveAt(at);
                        break;
                    }

                default:
                    break;
            }

            if (step % sweepEvery == 0)
            {
                SweepAndCompare(world, held, issued, seed, step);
            }
            else
            {
                // Between sweeps nothing is freed: every handle ever issued since the last sweep, referenced or not, still reads its text.
                foreach (var handle in held.Values)
                {
                    if (!handle.IsNone)
                    {
                        Assert.Equal(issued[handle.Value], world.Text.Get(handle).Text);
                    }
                }
            }
        }

        SweepAndCompare(world, held, issued, seed, steps);
    }

    private static void SweepAndCompare(World world, Dictionary<Entity, TextHandle> held, Dictionary<ulong, string> issued, ulong seed, int step)
    {
        var referenced = new HashSet<ulong>();
        foreach (var handle in held.Values)
        {
            if (!handle.IsNone)
            {
                referenced.Add(handle.Value);
            }
        }

        world.SweepText();

        var where = $"seed {seed}, step {step}";
        Assert.Equal(referenced.Count, world.Text.Count);
        foreach (var (value, text) in issued)
        {
            var handle = new TextHandle(value);
            if (referenced.Contains(value))
            {
                Assert.True(world.Text.IsValid(handle), $"a referenced text was freed ({where})");
                Assert.Equal(text, world.Text.Get(handle).Text);
            }
            else
            {
                Assert.False(world.Text.IsValid(handle), $"an unreferenced text survived ({where})");
                Assert.Throws<StaleTextHandleException>(() => world.Text.Get(handle));
            }
        }

        foreach (var (entity, handle) in held)
        {
            Assert.Equal(handle.Value, world.Get<Label>(entity).Text.Value);
        }
    }
}
