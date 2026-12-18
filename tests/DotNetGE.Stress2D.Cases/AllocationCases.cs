using System;
using System.Collections.Generic;
using DotNetGE.Hosting;
using DotNetGE.Platform.Headless;
using DotNetGE.Systems;
using DotNetGE.Testing.Cases;

namespace Stress2D.Cases;

/// <summary>
/// The hot path of the stress demo allocates nothing in steady state (ADR 0045): once the ladder has stopped adding to the World, the Fixed Updates of its Systems and the physics step, the pass that gathers what there is
/// to draw, the counter's text and the frame meter add zero bytes. It is measured with <c>GC.GetAllocatedBytesForCurrentThread</c> after a warm-up. The Frames are handed to the Game directly (<see cref="Game.Frame"/>),
/// so the headless layer's own bookkeeping is not in the number, and what is left is compared with the same Frames of a Game that has no Systems: the engine's own Frame allocates a few hundred bytes (its
/// Input Service and Time), which belong to the engine and are not the demo's. The engine's GPU frame is measured where a GPU is, in tests/DotNetGE.Images.Cases.
/// </summary>
public static class AllocationCases
{
    private const int Warmup = 80;
    private const int Measured = 120;

    /// <summary>
    /// On Mono WASM the 80 Frames of the per-Case warm-up are not enough: before the process had run these paths for a long time, the 60-Frame measurement of a World of 20,000 sprites came to 352 bytes over the empty Game's
    /// (the cause on Mono was not found; the same Frames on CoreCLR and NativeAOT add nothing). The Cases run on all three
    /// runtimes, so before any of them measures, the process runs every path they measure for far longer than the per-Case warm-up, once. It is the same code that is measured afterwards, so a path that allocates in steady
    /// state still does, and the Cases still see it.
    /// </summary>
    private static bool _processWarm;

    private static void WarmProcess()
    {
        if (_processWarm)
        {
            return;
        }

        _processWarm = true;
        using (var empty = new Direct(new Game(new List<SystemDescriptor>(), StressHost.DefaultOptions())))
        {
            empty.Step(1_500);
        }

        using (var demo = Demo(new StressStep(400, 4_096, 30)))
        {
            var list = new DrawList(16);
            for (var i = 0; i < 1_500; i++)
            {
                demo.Step(1);
                demo.Host!.Fill(list);
            }
        }

        var readout = new StressReadout();
        var meter = new FrameBudget(StressLadder.Default.Count, StressLadder.SixtyHertzMs);
        for (var i = 0; i < 3_000; i++)
        {
            meter.Observe(i % 8, true, 10.0 + (i % 17));
            readout.Update(new StressCounts(i % 8, 8, 50_000, 32_768, 1_000, true, i % 5 == 0), meter, StressLadder.Default, StressLadder.Target);
        }
    }

    /// <summary>A Game with its layer attached, stepped by handing it Frames of one Fixed Update each.</summary>
    private sealed class Direct : IDisposable
    {
        private readonly HeadlessPlatformLayer _layer = new();
        private readonly SurfaceDescription _surface = new(64, 64);
        private TimeSpan _now = TimeSpan.FromSeconds(1);

        public Direct(Game game, StressHost? host = null)
        {
            Game = game;
            Host = host;
            _layer.Run(game);
        }

        public Game Game { get; }

        public StressHost? Host { get; }

        public void Step(int count)
        {
            var frame = Rig.Ms(Rig.FrameMs);
            for (var i = 0; i < count; i++)
            {
                _now += frame;
                Game.Frame(new FrameRequest(_now, _surface), default);
            }
        }

        public void Dispose() => Game.Dispose();
    }

    /// <summary>What <paramref name="frames"/> Frames allocate in a Game with no Systems, after a warm-up: the engine's own Frame, which the demo's Systems must not add to.</summary>
    private static long Baseline(int frames, int warmup = Warmup)
    {
        using var empty = new Direct(new Game(new List<SystemDescriptor>(), StressHost.DefaultOptions()));
        empty.Step(warmup);
        var before = GC.GetAllocatedBytesForCurrentThread();
        empty.Step(frames);
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    private static Direct Demo(StressStep step, Action<GameOptions>? configure = null)
    {
        var options = StressHost.DefaultOptions();
        configure?.Invoke(options);
        var host = new StressHost(options, new StressOptions { Steps = [step], StepTicks = 1_000_000 });
        return new Direct(host.Game, host);
    }

    [Case]
    public static void A_Fixed_Update_of_the_Game_adds_no_allocation_once_the_ladder_has_stopped_adding()
    {
        WarmProcess();
        var baseline = Baseline(Measured);
        using var demo = Demo(new StressStep(400, 4_096, 30));
        demo.Step(Warmup);

        var before = GC.GetAllocatedBytesForCurrentThread();
        demo.Step(Measured);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(allocated <= baseline, "the demo adds nothing to the engine's own Frame: " + allocated + " bytes against " + baseline + " for " + Measured + " Frames of a Game with no Systems");
    }

    [Case]
    public static void A_Fixed_Update_adds_no_allocation_with_thousands_of_sprites_and_a_pile_of_bodies()
    {
        WarmProcess();
        var baseline = Baseline(Measured / 2, Warmup + 40);
        using var demo = Demo(new StressStep(20_000, 16_384, 300));
        demo.Step(Warmup + 40);

        var before = GC.GetAllocatedBytesForCurrentThread();
        demo.Step(Measured / 2);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(allocated <= baseline, "20000 sprites and 300 bodies add nothing to the engine's own Frame: " + allocated + " bytes against " + baseline);
    }

    [Case]
    public static void Gathering_what_to_draw_adds_no_allocation_once_the_list_has_grown_to_fit()
    {
        WarmProcess();
        var baseline = Baseline(Measured);
        using var demo = Demo(new StressStep(400, 4_096, 30));
        var list = new DrawList(16);
        for (var i = 0; i < Warmup; i++)
        {
            demo.Step(1);
            demo.Host!.Fill(list);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < Measured; i++)
        {
            demo.Step(1);
            demo.Host!.Fill(list);
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(430, list.Count);
        Assert.True(allocated <= baseline, "a Fixed Update and a gathering add nothing to the engine's own Frame: " + allocated + " bytes against " + baseline);
    }

    [Case]
    public static void Gathering_a_step_that_added_to_the_World_grows_the_list_once_and_then_stops_allocating()
    {
        using var demo = Demo(new StressStep(5_000, 0, 0));
        var list = new DrawList(16);
        demo.Step(5);
        demo.Host!.Fill(list);
        Assert.Equal(5_000, list.Count);

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < Measured; i++)
        {
            demo.Host.Fill(list);
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before, "a list that has grown to fit is refilled without allocating");
    }

    [Case]
    public static void The_counter_and_the_meter_allocate_nothing_when_they_are_rewritten_every_frame()
    {
        WarmProcess();
        var readout = new StressReadout();
        var meter = new FrameBudget(StressLadder.Default.Count, StressLadder.SixtyHertzMs);
        var steps = StressLadder.Default;
        var target = StressLadder.Target;
        for (var i = 0; i < Warmup; i++)
        {
            meter.Observe(i % 8, true, 10.0 + i);
            readout.Update(new StressCounts(i % 8, 8, 50_000, 32_768, 1_000, true, i % 5 == 0), meter, steps, target);
        }

        long Frames(int count)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < count; i++)
            {
                meter.Observe(5, true, 10.0 + (i % 17));
                readout.Update(new StressCounts(5, 8, 50_000, 32_768, 1_000, true, i % 5 == 0), meter, steps, target);
            }

            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        var allocated = Frames(1_000);
        if (!OperatingSystem.IsBrowser())
        {
            Assert.Equal(0L, allocated, "bytes allocated by 1000 frames of metering and counter text");
            return;
        }

        // Mono's counter shows a few bytes, 136 at most in any run measured, once in a while in this loop, whatever the warm-up (a single object, not tied to the number of frames). What a frame must not do is allocate for each
        // frame, so on Mono WASM the Case holds that: four times the frames may not allocate more than the same few bytes more.
        var longer = Frames(4_000);
        Assert.True(longer <= allocated + 256, "bytes allocated by 4000 frames of metering and counter text, " + longer + ", against " + allocated + " for 1000: it grows with the frames");
    }

    [Case]
    public static void An_allocation_is_seen_when_there_is_one()
    {
        // The measure itself: a Case that cannot see an allocation proves nothing about the ones above. A ladder that is still adding sprites allocates, and so does the engine's parallel executor, for every batch it runs.
        WarmProcess();
        var baseline = Baseline(Measured);
        using var growing = Demo(new StressStep(50_000, 0, 0));
        growing.Step(3);
        var before = GC.GetAllocatedBytesForCurrentThread();
        growing.Step(10);
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before > 4096, "a ladder still adding sprites allocates");

        if (!ParallelExecutor.IsSupported)
        {
            // The browser has no usable threads, so the default executor there is the serial one (SystemExecutors.Default) and has no batch to allocate for; the half below is about threads and is held where there are some.
            return;
        }

        using var parallel = Demo(new StressStep(400, 0, 30), o => o.Executor = null);
        parallel.Step(Warmup);
        before = GC.GetAllocatedBytesForCurrentThread();
        parallel.Step(Measured);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated > baseline, "the same Game on the default executor allocates for each batch of each Fixed Update: " + allocated + " bytes against " + baseline);
    }
}
