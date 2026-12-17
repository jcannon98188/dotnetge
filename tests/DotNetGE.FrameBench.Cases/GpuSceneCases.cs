using System;
using System.Linq;
using DotNetGE.Testing.Cases;

namespace DotNetGE.FrameBench.Cases;

/// <summary>
/// The GPU scenes (sprites, particles, meshes) on each Backend whose adapter the machine lists, through the real Graphics Service and renderers into an offscreen 1280 by 720 target: they draw what they were
/// built with, are the same on every build, and a warm frame allocates no more than the budget in <c>eng/frame-bench.json</c>.
/// </summary>
public static class GpuSceneCases
{
    private static readonly BenchSettings Short = new(WarmupFrames: 30, WarmupMilliseconds: 100, Frames: 60, Repeats: 2);

    [Case(FrameBenchCapabilities.Vulkan)]
    public static void The_GPU_scenes_draw_what_they_are_built_with_and_are_the_same_on_every_build_on_Vulkan() => DrawWhatTheyAreBuiltWith(BenchBackend.Vulkan);

    [Case(FrameBenchCapabilities.D3D12)]
    public static void The_GPU_scenes_draw_what_they_are_built_with_and_are_the_same_on_every_build_on_Direct3D_12() => DrawWhatTheyAreBuiltWith(BenchBackend.D3D12);

    /// <summary>A warm frame of a GPU scene allocates no more than its budget; the budget is zero unless <c>eng/frame-bench.json</c> gives a reason, so an allocation the engine's frame path gains is a failure here.</summary>
    [Case(FrameBenchCapabilities.Vulkan)]
    public static void The_GPU_scenes_do_not_allocate_on_the_hot_path_beyond_their_budget_on_Vulkan() => StayInsideTheirBudget(BenchBackend.Vulkan);

    [Case(FrameBenchCapabilities.D3D12)]
    public static void The_GPU_scenes_do_not_allocate_on_the_hot_path_beyond_their_budget_on_Direct3D_12() => StayInsideTheirBudget(BenchBackend.D3D12);

    /// <summary>A result names its adapter's driver: on Windows a real adapter's driver version is read from the system, so a baseline never says "unknown" for the one thing that differs between two runs of one GPU.</summary>
    [Case(FrameBenchCapabilities.Vulkan)]
    public static void A_real_adapter_on_Windows_has_its_driver_version_in_its_identity()
    {
        using var gpu = GpuContext.Open(BenchBackend.Vulkan);
        if (!OperatingSystem.IsWindows() || gpu.Identity.Kind == "Software")
        {
            return;
        }

        Assert.True(System.Text.RegularExpressions.Regex.IsMatch(gpu.Identity.Driver, @"^\d+(\.\d+)+$"), $"the driver version of {gpu.Identity.Adapter} is '{gpu.Identity.Driver}'");
    }

    private static void DrawWhatTheyAreBuiltWith(BenchBackend kind)
    {
        using var gpu = GpuContext.Open(kind);
        foreach (var scene in BenchScenes.All.Where(s => s.NeedsGpu))
        {
            var count = scene.Counts[0];
            var (firstHash, processed) = Run(scene, gpu, count);
            var (secondHash, _) = Run(scene, gpu, count);

            Assert.True(processed > 0, $"{scene.Name} on {kind}: nothing was handed to the renderer");
            Assert.Equal(firstHash, secondHash, $"{scene.Name} on {kind}: the state after 40 frames at {count}");
            if (scene.Name == "sprites")
            {
                Assert.Equal(count, processed, $"{scene.Name} on {kind}: every sprite is on screen, so every sprite is drawn");
            }

            if (scene.Name == "meshes")
            {
                Assert.True(processed >= 1, $"{scene.Name} on {kind}: at least one draw");
            }
        }
    }

    private static void StayInsideTheirBudget(BenchBackend kind)
    {
        var config = BenchRepo.LoadConfig();
        using var gpu = GpuContext.Open(kind);
        foreach (var scene in BenchScenes.All.Where(s => s.NeedsGpu))
        {
            var counts = scene.Counts.Take(2).Select(c => BenchRunner.MeasureCount(scene, gpu, c, Short)).ToArray();
            var findings = BenchRunner.AllocationFindings(new SceneResult(scene.Name, kind.ToString(), gpu.Adapter.Name, counts), config);

            Assert.True(findings.Count == 0, "hot-path allocation: " + string.Join("; ", findings));
        }
    }

    private static (ulong Hash, int Processed) Run(BenchScene scene, GpuContext gpu, int count)
    {
        using var built = scene.Build(gpu, count);
        for (var i = 0; i < 40; i++)
        {
            built.Frame();
        }

        return (built.StateHash(), built.Processed);
    }
}
