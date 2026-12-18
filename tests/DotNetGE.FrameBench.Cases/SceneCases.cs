using System;
using System.Linq;
using DotNetGE.Testing.Cases;

namespace DotNetGE.FrameBench.Cases;

/// <summary>
/// The CPU scenes (ECS with Command Buffers, and 2D physics) and the registry of all five: deterministic for a given count (fixed seeds, no wall clock), the count is what the scene is made of, and the hot
/// path allocates no more than the budget the thresholds file gives it, which is a failing Case when it does.
/// </summary>
public static class SceneCases
{
    private static readonly BenchSettings Short = new(WarmupFrames: 30, WarmupMilliseconds: 100, Frames: 60, Repeats: 2);

    /// <summary>The ticket names ECS and Command Buffers, sprites, particles, meshes and 2D physics, each at three counts so a demo can pick a size.</summary>
    [Case]
    public static void The_registry_has_the_five_scenes_each_at_three_ascending_counts()
    {
        Assert.SequenceEqual(new[] { "ecs", "physics2d", "sprites", "particles", "meshes" }, BenchScenes.Names, "scene names");
        foreach (var scene in BenchScenes.All)
        {
            Assert.Equal(3, scene.Counts.Count, $"{scene.Name}: counts");
            Assert.True(scene.Counts[0] < scene.Counts[1] && scene.Counts[1] < scene.Counts[2], $"{scene.Name}: counts ascend");
            Assert.False(string.IsNullOrWhiteSpace(scene.Description), $"{scene.Name}: what a frame does is described");
        }

        Assert.False(BenchScenes.Find("ecs")!.NeedsGpu, "the ECS scene is on the CPU");
        Assert.True(BenchScenes.Find("meshes")!.NeedsGpu, "the mesh scene draws on a GPU");
        Assert.Null(BenchScenes.Find("nothing"), "an unknown name");
    }

    /// <summary>A GPU scene refuses to be built without a GPU context rather than failing somewhere inside the renderer.</summary>
    [Case]
    public static void A_GPU_scene_asks_for_a_context()
    {
        var error = Assert.Throws<InvalidOperationException>(() => BenchScenes.Find("sprites")!.Build(null, 10));
        Assert.True(error.Message.Contains("sprites", StringComparison.Ordinal), error.Message);
    }

    /// <summary>The same count run for the same number of frames ends in the same state, whichever run it is: the scenes use a fixed generator and a frame counter, never the clock or the runtime's random numbers.</summary>
    [Case]
    public static void The_CPU_scenes_are_the_same_on_every_build()
    {
        foreach (var name in new[] { "ecs", "physics2d" })
        {
            var scene = BenchScenes.Find(name)!;
            var count = scene.Counts[0] / 5;
            var first = Run(scene, count, 120);
            var second = Run(scene, count, 120);

            Assert.Equal(first.Hash, second.Hash, $"{name}: the state after 120 frames of {count}");
            Assert.NotEqual(first.Hash, Run(scene, count, 121).Hash, $"{name}: one more frame changes the state, so the hash sees the scene move");
            Assert.NotEqual(first.Hash, Run(scene, count + 7, 120).Hash, $"{name}: a different count is a different scene");
        }
    }

    /// <summary>The ECS scene retires one Entity in a hundred each frame and spawns its replacement through a Command Buffer, so after hundreds of frames it still holds exactly the count it was built with.</summary>
    [Case]
    public static void The_ECS_scene_replaces_entities_without_changing_their_number()
    {
        var scene = BenchScenes.Find("ecs")!;
        var run = Run(scene, 1_000, 350);

        Assert.Equal(1_000, run.Processed, "Entities after 350 frames of retiring and replacing one in a hundred");
        Assert.Equal(1_000, run.Count, "the count the scene reports");
    }

    /// <summary>The physics scene steps every body it was built with, and the pile moves from frame to frame (sleeping is off).</summary>
    [Case]
    public static void The_physics_scene_steps_every_body_and_the_pile_keeps_moving()
    {
        var scene = BenchScenes.Find("physics2d")!;
        using var built = scene.Build(null, 200);
        for (var i = 0; i < 100; i++)
        {
            built.Frame();
        }

        var before = built.StateHash();
        for (var i = 0; i < 20; i++)
        {
            built.Frame();
        }

        Assert.Equal(200, built.Processed, "bodies stepped");
        Assert.NotEqual(before, built.StateHash(), "the pile has not gone to sleep and stopped");
    }

    /// <summary>
    /// A frame of a CPU scene allocates no more than its budget in <c>eng/frame-bench.json</c>, at each of its counts. The budget is zero unless the file gives a reason, so a new allocation on the hot path is a
    /// failure of this Case with the scene, the count and the bytes in the message, not a number someone has to notice in a table.
    /// </summary>
    [Case]
    public static void The_CPU_scenes_do_not_allocate_on_the_hot_path_beyond_their_budget()
    {
        var config = BenchRepo.LoadConfig();
        foreach (var scene in BenchScenes.All.Where(s => !s.NeedsGpu))
        {
            var counts = scene.Counts.Take(2).Select(c => BenchRunner.MeasureCount(scene, null, c, Short)).ToArray();
            var result = new SceneResult(scene.Name, "cpu", string.Empty, counts);
            var findings = BenchRunner.AllocationFindings(result, config);

            Assert.True(findings.Count == 0, "hot-path allocation: " + string.Join("; ", findings));
        }
    }

    /// <summary>
    /// A frame of the ECS scene allocates nothing, structural changes included: it retires and replaces an Entity in a hundred each frame through a Command Buffer, and runs two generated Queries over the rest. The
    /// zero is asserted here and not read from <c>eng/frame-bench.json</c>, so a budget entry cannot loosen it (showcase-demos/10). The scene is warmed for 400 frames, which is more than one full lifetime of its Entities, so
    /// every archetype and chunk the replacements pass through already exists and every Command Buffer has reached its full size.
    /// </summary>
    [Case]
    public static void The_ECS_scene_allocates_nothing_in_a_frame_that_replaces_entities()
    {
        var scene = BenchScenes.Find("ecs")!;
        foreach (var count in new[] { 1_000, 20_000 })
        {
            using var built = scene.Build(null, count);
            for (var i = 0; i < 400; i++)
            {
                built.Frame();
            }

            var worst = 0L;
            for (var i = 0; i < 200; i++)
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                built.Frame();
                worst = Math.Max(worst, GC.GetAllocatedBytesForCurrentThread() - before);
            }

            Assert.Equal(0L, worst, $"bytes the worst of 200 frames allocated with {count} Entities (one in a hundred replaced each frame)");
        }
    }

    /// <summary>
    /// A frame of the physics scene allocates nothing once the scene is warm, at each of its three counts, while the pile is still forming (sleeping is off, so at 4,000 bodies the pile is still falling and spreading for
    /// the whole run). The zero is asserted here and not read from <c>eng/frame-bench.json</c>, so a budget entry cannot loosen it (showcase-demos/17: the Scene sizes the engine's pools from its Components). Every frame is
    /// measured on its own, because a lump of 2 MiB in one frame is a few bytes a frame on average.
    /// </summary>
    [Case]
    public static void The_physics_scene_allocates_nothing_in_any_warm_frame_at_any_count()
    {
        var scene = BenchScenes.Find("physics2d")!;
        foreach (var count in scene.Counts)
        {
            using var built = scene.Build(null, count);
            for (var i = 0; i < 60; i++)
            {
                built.Frame();
            }

            var worst = 0L;
            var worstFrame = 0;
            for (var i = 0; i < 200; i++)
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                built.Frame();
                var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                if (allocated > worst)
                {
                    worst = allocated;
                    worstFrame = i;
                }
            }

            Assert.Equal(0L, worst, $"bytes the worst of 200 frames allocated with {count} bodies (frame {worstFrame} after a 60 frame warm-up)");
        }
    }

    private static (ulong Hash, int Processed, int Count) Run(BenchScene scene, int count, int frames)
    {
        using var built = scene.Build(null, count);
        for (var i = 0; i < frames; i++)
        {
            built.Frame();
        }

        return (built.StateHash(), built.Processed, built.Count);
    }
}
