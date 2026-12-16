using System;
using DotNetGE.Ecs;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Core.Cases;

/// <summary>
/// Random operation sequences run against the ECS and the naive <see cref="ReferenceModel"/> (ADR 0020). CI uses these fixed seeds on every
/// commit; a failure prints "[profile seed N] step S (operation)". The nightly run adds fresh seeds on top (see FreshSeeds).
/// </summary>
public static class RandomOperationCases
{
    /// <summary>Failing seeds, kept for ever as permanent regression cases: add a seed here when a run finds a bug, with a comment saying what it found. Run by every profile Case.</summary>
    internal static readonly long[] RegressionSeeds = [];

    private static readonly Profile Mixed = new("mixed", [0, 1, 2, 3, 4, 5, 6], MaxEntities: 150, Steps: 400, CreateWeight: 15, DestroyWeight: 8, AddWeight: 30, RemoveWeight: 18, BufferWeight: 25);

    private static readonly Profile Dense = new("dense", [4, 4, 4, 4, 5], MaxEntities: 900, Steps: 1600, CreateWeight: 40, DestroyWeight: 4, AddWeight: 40, RemoveWeight: 2, BufferWeight: 14);

    private static readonly Profile Churn = new("churn", [0, 1, 2, 3, 4, 5, 6], MaxEntities: 10, Steps: 600, CreateWeight: 25, DestroyWeight: 25, AddWeight: 20, RemoveWeight: 10, BufferWeight: 20);

    [Case]
    public static void Mixed_sequences_match_the_reference_model()
    {
        RunSeeds(Mixed, 24, _ => { });
    }

    [Case]
    public static void Dense_sequences_that_spill_across_chunks_match_the_reference_model()
    {
        var spilled = false;
        RunSeeds(Dense, 6, run => spilled |= run.MaxChunks > 1);
        Assert.True(spilled, "no run ever filled more than one chunk, so the dense profile is not testing chunk spill");
    }

    [Case]
    public static void Churning_sequences_that_reuse_slots_match_the_reference_model()
    {
        var reused = false;
        RunSeeds(Churn, 24, run =>
        {
            foreach (var entity in run.EverIssued)
            {
                reused |= entity.Generation > 1;
            }
        });
        Assert.True(reused, "no run ever reused a slot, so the churn profile is not testing stale handles");
    }

    [Case]
    public static void One_seed_gives_byte_identical_worlds()
    {
        using var first = RandomOperations.Run(7, Mixed).World;
        using var second = RandomOperations.Run(7, Mixed).World;

        Assert.Equal(first.EntityCount, second.EntityCount);
        Assert.Equal(first.ArchetypeCount, second.ArchetypeCount);
        for (var a = 0; a < first.ArchetypeCount; a++)
        {
            var x = first.GetArchetype(a);
            var y = second.GetArchetype(a);
            Assert.Equal(x.ChunkCount, y.ChunkCount);
            for (var c = 0; c < x.ChunkCount; c++)
            {
                Assert.True(x.GetChunk(c).Memory.SequenceEqual(y.GetChunk(c).Memory), $"archetype {a} chunk {c} differs between two runs of one seed");
            }
        }
    }

    [Case]
    public static void The_comparison_detects_a_world_that_differs_from_the_model()
    {
        var run = RandomOperations.Run(3, Mixed);
        using var world = run.World;
        var model = run.Model;
        var victim = default(Entity);
        foreach (var entity in model.Live)
        {
            if (model.Has(entity, 2))
            {
                victim = entity;
                break;
            }
        }

        Assert.False(victim.IsNull, "seed 3 should leave an Entity with Health");
        RandomOperations.CompareWorld(world, model, run.Destroyed);

        ComponentOps.All[2].Corrupt(world, victim);
        Assert.Throws<CaseAssertionException>(() => RandomOperations.CompareWorld(world, model, run.Destroyed));

        ComponentOps.All[2].Add(world, victim, model.Value(victim, 2));
        RandomOperations.CompareWorld(world, model, run.Destroyed);
        world.Destroy(victim);
        Assert.Throws<CaseAssertionException>(() => RandomOperations.CompareWorld(world, model, run.Destroyed));
    }

    private static void RunSeeds(Profile profile, int count, Action<RandomOperations> inspect)
    {
        for (long seed = 1; seed <= count; seed++)
        {
            RunOne(seed, profile, inspect);
        }

        foreach (var seed in RegressionSeeds)
        {
            RunOne(seed, profile, inspect);
        }

        // The nightly run salts the seeds (ADR 0027): the same number again, drawn fresh. A failure prints "[profile seed N]", and the Case's rerun command reproduces it.
        foreach (var seed in FreshSeeds.For(count))
        {
            RunOne((long)(seed >> 1), profile, inspect);
        }
    }

    private static void RunOne(long seed, Profile profile, Action<RandomOperations> inspect)
    {
        var run = RandomOperations.Run(seed, profile);
        try
        {
            inspect(run);
        }
        finally
        {
            run.World.Dispose();
        }
    }
}
