using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using DotNetGE.Graphics;
using DotNetGE.Hosting;
using DotNetGE.Platform.Desktop;
using DotNetGE.Rhi;
using DotNetGE.Rhi.D3D12;
using DotNetGE.Rhi.Vulkan;
using Stress3D;
using Stress3D.Presentation;

namespace Stress3D.Launcher;

/// <summary>
/// The desktop Launcher of the 3D stress demo (ADR 0029, ADR 0044): a thin program that opens the desktop Platform Layer's window, makes the Backend and the Graphics Service that present to it (Vulkan, or
/// Direct3D 12 with <c>--backend d3d12</c> on Windows), hands the Game the <see cref="StressScreen"/> that draws its World and its counter every Frame, and steps Frames until the player closes the window. The
/// Windows and Linux Launchers are this one file built twice, each for its own runtime identifier. There is no sleep between Frames when the demo draws: the swapchain paces them.
/// <c>--driver dummy</c> runs without a display (and so without drawing), <c>--frames N</c> ends the run after N Frames and prints a summary (how the build lane smoke-tests the published program),
/// <c>--level N</c> starts on a level, <c>--adapter NAME</c> names the GPU to use, and <c>--bench</c> is the measurement: it steps up the levels, holds each for <c>--hold N</c> Frames after
/// <c>--warm N</c> Frames of settling, prints the frame interval and the allocation of each, and says whether the target of ADR 0044 was met on this machine.
/// </summary>
internal static class Program
{
    private const int SleepMilliseconds = 16;

    private static int Main(string[] args)
    {
        string? driver = null;
        string? adapter = null;
        var title = "3D Stress";
        var maxFrames = long.MaxValue;
        var level = 0;
        var d3d12 = false;
        var bench = false;
        var hold = 240;
        var warm = 120;
        var width = 1280;
        var height = 720;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--driver" when i + 1 < args.Length:
                    driver = args[++i];
                    break;
                case "--title" when i + 1 < args.Length:
                    title = args[++i];
                    break;
                case "--adapter" when i + 1 < args.Length:
                    adapter = args[++i];
                    break;
                case "--backend" when i + 1 < args.Length && (args[i + 1] == "vulkan" || args[i + 1] == "d3d12"):
                    d3d12 = args[++i] == "d3d12";
                    break;
                case "--bench":
                    bench = true;
                    break;
                case "--size" when i + 1 < args.Length && TrySize(args[i + 1], out width, out height):
                    i++;
                    break;
                case "--hold" when i + 1 < args.Length && int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out hold) && hold > 0:
                    i++;
                    break;
                case "--warm" when i + 1 < args.Length && int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out warm):
                    i++;
                    break;
                case "--level" when i + 1 < args.Length && int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out level):
                    i++;
                    break;
                case "--frames" when i + 1 < args.Length && long.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out maxFrames):
                    i++;
                    break;
                default:
                    Console.Error.WriteLine("Usage: Stress3D.Launcher [--backend vulkan|d3d12] [--adapter <gpu name>] [--driver <sdl video driver>] [--frames <count>] [--level <0-11>] [--size <width>x<height>] [--bench [--hold <frames>] [--warm <frames>]] [--title <text>]");
                    return 2;
            }
        }

        try
        {
            using var layer = new DesktopPlatformLayer(new DesktopOptions { Title = title, VideoDriver = driver, InitialWidth = width, InitialHeight = height });

            // The dummy video driver has no window to present to: the Game runs and nothing is drawn.
            using var rendering = driver == "dummy" ? null : Rendering.TryCreate(d3d12, adapter, message => Console.Error.WriteLine(message));
            using var host = new StressHost(StressHost.DefaultOptions(), new StressOptions { ExtraSystems = rendering?.Screen.Systems });
            rendering?.Attach(host);
            layer.Attach(host.Game);
            host.RequestLevel(level);

            if (bench)
            {
                return Bench(layer, host, rendering, hold, warm);
            }

            var clock = Stopwatch.StartNew();
            long frames = 0;
            for (; frames < maxFrames && !layer.QuitRequested; frames++)
            {
                var started = clock.ElapsedMilliseconds;
                layer.Step();

                // With a screen the swapchain paces the Frames; without one there is nothing to wait on.
                var spare = SleepMilliseconds - (clock.ElapsedMilliseconds - started);
                if (rendering is null && spare > 0)
                {
                    Thread.Sleep((int)spare);
                }
            }

            host.Game.Shutdown();
            if (maxFrames != long.MaxValue)
            {
                var stage = host.Game.World.GetResource<Stage>();
                Console.WriteLine($"stress-3d: ran {frames.ToString(CultureInfo.InvariantCulture)} Frames, level {stage.Level.ToString(CultureInfo.InvariantCulture)} ({Levels.Instances(stage.Level).ToString(CultureInfo.InvariantCulture)} instances, {Levels.Characters(stage.Level).ToString(CultureInfo.InvariantCulture)} characters), tick {stage.Tick.ToString(CultureInfo.InvariantCulture)}, {host.Game.World.EntityCount.ToString(CultureInfo.InvariantCulture)} Entities");
                Console.WriteLine(rendering is null
                    ? "stress-3d: drew 0 Frames (no rendering)"
                    : $"stress-3d: drew {rendering.Screen.FramesDrawn.ToString(CultureInfo.InvariantCulture)} Frames on {rendering.Name} ({rendering.Adapter}), {rendering.Screen.LastDraw.Draws.ToString(CultureInfo.InvariantCulture)} draw calls in the last, frame time {rendering.Screen.Meter.MeanMs.ToString("0.00", CultureInfo.InvariantCulture)} ms");
            }

            return 0;
        }
        catch (StartupFailedException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static bool TrySize(string text, out int width, out int height)
    {
        width = 0;
        height = 0;
        var parts = text.Split('x');
        return parts.Length == 2
            && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out width)
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out height)
            && width >= 160
            && height >= 120;
    }

    /// <summary>
    /// Steps up the levels, holding each for <paramref name="hold"/> Frames after <paramref name="warm"/> of settling (the Game builds the level's props, the Renderers size their buffers and the runtime's
    /// tiered compiler catches up), and prints what the frames took. The frame interval is the time from one <c>Step</c> to the next, which the swapchain's pacing is part of: a display that refreshes at 60 Hz
    /// cannot show an interval under 16.7 ms, and a Frame that is late shows as a longer one. The allocation is what the thread running the Frames allocated, which is the Game, the Presenter, the Renderers and the
    /// Backend's recording; the buffers it holds are made before the first measured Frame.
    /// </summary>
    private static int Bench(DesktopPlatformLayer layer, StressHost host, Rendering? rendering, int hold, int warm)
    {
        var ci = CultureInfo.InvariantCulture;
        Console.WriteLine($"stress-3d: bench on {rendering?.Name ?? "no rendering"} ({rendering?.Adapter ?? "none"}), {hold.ToString(ci)} Frames held per level after {warm.ToString(ci)} Frames of settling, budget {Budget.FrameMs.ToString("0.00", ci)} ms + {Budget.ToleranceMs.ToString("0.0", ci)} ms");
        Console.WriteLine("stress-3d: level instances characters  draws  mean ms  median  p95     max     alloc/frame (median, worst)  budget");
        var intervals = new double[hold];
        var allocated = new long[hold];
        var results = new LevelResult[Levels.Count];
        var clock = Stopwatch.StartNew();
        for (var level = 0; level < Levels.Count && !layer.QuitRequested; level++)
        {
            host.RequestLevel(level);
            var settled = 0;
            while (!layer.QuitRequested && (host.Level != level || settled < warm))
            {
                layer.Step();
                settled = host.Level == level ? settled + 1 : 0;
            }

            var last = clock.Elapsed;
            var measured = 0;
            while (measured < hold && !layer.QuitRequested)
            {
                var bytes = GC.GetAllocatedBytesForCurrentThread();
                layer.Step();
                var now = clock.Elapsed;
                allocated[measured] = GC.GetAllocatedBytesForCurrentThread() - bytes;
                intervals[measured] = (now - last).TotalMilliseconds;
                last = now;
                measured++;
            }

            var result = BenchStats.Summarize(level, rendering?.Screen.LastDraw.Draws ?? 0, intervals.AsSpan(0, measured), allocated.AsSpan(0, measured));
            results[level] = result;
            Console.WriteLine(
                $"stress-3d: {level.ToString(ci),5} {result.Instances.ToString(ci),9} {result.Characters.ToString(ci),10} {result.Draws.ToString(ci),6} {result.MeanMs.ToString("0.00", ci),8} {result.MedianMs.ToString("0.00", ci),7} {result.P95Ms.ToString("0.00", ci),6} {result.MaxMs.ToString("0.00", ci),7} {result.AllocatedMedianBytes.ToString(ci),9} B, {result.AllocatedMaxBytes.ToString(ci),9} B  {(result.HeldBudget ? "held" : "BROKEN")}");
        }

        host.Game.Shutdown();
        var broken = BenchStats.FirstBroken(results);
        Console.WriteLine(broken < 0 ? "stress-3d: the budget held at every level measured" : $"stress-3d: the budget first broke at level {broken.ToString(ci)} ({Levels.Instances(broken).ToString(ci)} instances, {Levels.Characters(broken).ToString(ci)} characters)");
        var target = results[Budget.TargetLevel];
        Console.WriteLine(
            $"stress-3d: target {Budget.TargetInstances.ToString(ci)} instances, {Budget.TargetCharacters.ToString(ci)} characters at {Budget.FrameMs.ToString("0.00", ci)} ms (level {Budget.TargetLevel.ToString(ci)}): {(BenchStats.TargetMet(results) ? "MET" : "NOT MET")}, measured mean {target.MeanMs.ToString("0.00", ci)} ms, {target.Draws.ToString(ci)} draw calls");
        return 0;
    }

    /// <summary>The Backend, the Graphics Service and the Screen of a Launcher that draws; released in the opposite order.</summary>
    private sealed class Rendering : IDisposable
    {
        private readonly IBackend _backend;
        private readonly GraphicsService _graphics;
        private bool _disposed;

        private Rendering(string name, string adapter, IBackend backend, GraphicsService graphics, StressScreen screen)
        {
            Name = name;
            Adapter = adapter;
            _backend = backend;
            _graphics = graphics;
            Screen = screen;
        }

        public string Name { get; }

        public string Adapter { get; }

        public StressScreen Screen { get; }

        /// <summary>Makes the rendering, or returns null (after saying why) when this machine has no adapter for the Backend or the Backend cannot start: the Game then runs without drawing.</summary>
        public static Rendering? TryCreate(bool d3d12, string? adapterName, Action<string> report)
        {
            var name = d3d12 ? "Direct3D 12" : "Vulkan";
            IBackend? backend = null;
            GraphicsService? graphics = null;
            try
            {
                string adapter;
                if (d3d12)
                {
                    if (!OperatingSystem.IsWindows() || new D3D12AdapterSource().EnumerateAdapters().Count == 0)
                    {
                        report("There is no Direct3D 12 adapter (feature level 11_0) on this machine; the Game runs without drawing.");
                        return null;
                    }

                    var d3d = new D3D12Backend(new D3D12BackendOptions { AdapterName = adapterName });
                    adapter = d3d.AdapterName;
                    backend = d3d;
                }
                else
                {
                    if (new VulkanAdapterSource().EnumerateAdapters().Count == 0)
                    {
                        report("There is no Vulkan 1.3 adapter on this machine; the Game runs without drawing.");
                        return null;
                    }

                    var vulkan = new VulkanBackend(new VulkanBackendOptions { AdapterName = adapterName });
                    adapter = vulkan.AdapterName;
                    backend = vulkan;
                }

                graphics = new GraphicsService(DeviceFactory.Create(backend));
                var screen = new StressScreen(graphics);
                return new Rendering(name, adapter, backend, graphics, screen);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                report($"The {name} Backend could not start; the Game runs without drawing: " + exception.Message);
                graphics?.Device.WaitIdle();
                graphics?.Dispose();
                (backend as IDisposable)?.Dispose();
                return null;
            }
        }

        /// <summary>Tells the Screen which Game it draws and makes the Graphics Service one of the Game's Services, so the Game's Frames begin and end the presentation.</summary>
        public void Attach(StressHost host)
        {
            Screen.Attach(host);
            host.Game.Services.Add(_graphics);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Screen.Dispose();
            _graphics.Dispose();
            (_backend as IDisposable)?.Dispose();
        }
    }
}
