using System;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using DotNetGE.Graphics;
using DotNetGE.Hosting;
using DotNetGE.Platform.Desktop;
using DotNetGE.Platform.Headless;
using DotNetGE.Rhi;
using DotNetGE.Rhi.D3D12;
using DotNetGE.Rhi.Vulkan;
using Stress2D.Presentation;

namespace Stress2D.Launcher;

/// <summary>
/// The desktop Launcher of the 2D stress demo (ADR 0045, showcase-demos/13): a thin program that opens the desktop Platform Layer's window, makes the Backend and the Graphics Service that present to it (Vulkan, or Direct3D 12
/// with <c>--backend d3d12</c> on Windows), hands the Game the <see cref="StressScreen"/> that draws its World, its Particles and the counter every Frame, and steps Frames until the player closes the window. The Windows and Linux
/// Launchers are this one file built twice, each for its own runtime identifier.
/// <c>--driver dummy</c> runs without a display (and so without drawing), <c>--frames N</c> ends the run after N Frames and prints a short summary (how the build lane smoke-tests the published program), <c>--until-done</c>
/// ends it when the ladder has been climbed and the run's report is printed, and <c>--tolerance F</c> is how far over the 16.7 ms budget a step's median may be and still hold in a window that presents on the display's refresh.
/// <c>--report</c> is the measurement run: no window, a headless clock stepped as fast as the machine goes, the picture drawn into an offscreen target of 1280 by 720 on the chosen Backend, the whole ladder climbed, and the step table,
/// where the budget broke and whether the target was met printed with the adapter and the machine named.
/// </summary>
internal static class Program
{
    private const int FrameMilliseconds = 16;
    private const int ReportWidth = 1280;
    private const int ReportHeight = 720;
    private const long ReportFrameLimit = 100_000;

    private static int Main(string[] args)
    {
        string? driver = null;
        var title = "Stress 2D";
        var maxFrames = long.MaxValue;
        var untilDone = false;
        var report = false;
        var d3d12 = false;
        var tolerance = 0.10;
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
                case "--backend" when i + 1 < args.Length && (args[i + 1] == "vulkan" || args[i + 1] == "d3d12"):
                    d3d12 = args[++i] == "d3d12";
                    break;
                case "--tolerance" when i + 1 < args.Length && double.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out tolerance) && tolerance >= 0.0:
                    i++;
                    break;
                case "--until-done":
                    untilDone = true;
                    break;
                case "--report":
                    report = true;
                    break;
                case "--frames" when i + 1 < args.Length && long.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out maxFrames):
                    i++;
                    break;
                default:
                    Console.Error.WriteLine("Usage: Stress2D.Launcher [--backend vulkan|d3d12] [--report] [--driver <sdl video driver>] [--frames <count>] [--until-done] [--tolerance <fraction>] [--title <text>]");
                    return 2;
            }
        }

        try
        {
            return report ? Report(d3d12, Math.Min(maxFrames, ReportFrameLimit)) : Play(driver, title, d3d12, tolerance, maxFrames, untilDone);
        }
        catch (StartupFailedException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static int Play(string? driver, string title, bool d3d12, double tolerance, long maxFrames, bool untilDone)
    {
        using var layer = new DesktopPlatformLayer(new DesktopOptions { Title = title, VideoDriver = driver, InitialWidth = ReportWidth, InitialHeight = ReportHeight });

        // The dummy video driver has no window to present to: the Game runs and nothing is drawn.
        using var rendering = driver == "dummy" ? null : Rendering.TryCreate(d3d12, offscreen: false, tolerance, message => Console.Error.WriteLine(message));
        using var host = new StressHost(StressHost.DefaultOptions(), new StressOptions { ExtraSystems = rendering?.Screen.Systems });
        rendering?.Attach(host);
        layer.Attach(host.Game);

        var clock = Stopwatch.StartNew();
        long frames = 0;
        for (; frames < maxFrames && !layer.QuitRequested; frames++)
        {
            var started = clock.ElapsedMilliseconds;
            layer.Step();
            if (untilDone && host.Counts().Finished)
            {
                frames++;
                break;
            }

            var spare = FrameMilliseconds - (clock.ElapsedMilliseconds - started);
            if (spare > 0)
            {
                Thread.Sleep((int)spare);
            }
        }

        host.Game.Shutdown();
        if (maxFrames != long.MaxValue || untilDone)
        {
            var counts = host.Counts();
            Console.WriteLine($"stress-2d: ran {frames.ToString(CultureInfo.InvariantCulture)} Frames, step {(counts.Step + 1).ToString(CultureInfo.InvariantCulture)} of {host.Steps.Count.ToString(CultureInfo.InvariantCulture)}, {counts.Sprites.ToString(CultureInfo.InvariantCulture)} sprites, {counts.Particles.ToString(CultureInfo.InvariantCulture)} particles, {counts.Bodies.ToString(CultureInfo.InvariantCulture)} bodies, {host.Game.World.EntityCount.ToString(CultureInfo.InvariantCulture)} Entities");
            if (rendering is null)
            {
                Console.WriteLine("stress-2d: drew 0 Frames (no rendering)");
            }
            else
            {
                var draw = rendering.Screen.LastDraw;
                Console.WriteLine($"stress-2d: drew {rendering.Screen.FramesDrawn.ToString(CultureInfo.InvariantCulture)} Frames on {rendering.Name}, last frame {draw.Sprites.ToString(CultureInfo.InvariantCulture)} sprites, {draw.ParticleDraws.ToString(CultureInfo.InvariantCulture)} particle draws, {draw.Glyphs.ToString(CultureInfo.InvariantCulture)} counter glyphs");
                if (rendering.Screen.Meter is { } meter)
                {
                    meter.Finish();
                    Console.WriteLine($"stress-2d: window run, the presentation paces each Frame to the display, so the budget is judged with a tolerance of {tolerance.ToString("0.##", CultureInfo.InvariantCulture)}; the step table of a measurement is `--report`");
                    foreach (var line in meter.Report(StressLadder.Target, host.Steps))
                    {
                        Console.WriteLine(line);
                    }
                }
            }
        }

        return 0;
    }

    /// <summary>The measurement run: the whole ladder on a headless clock with the picture drawn offscreen, as fast as the machine goes, then the report. Returns 3 when there is no adapter for the Backend, 0 otherwise (met or not).</summary>
    private static int Report(bool d3d12, long frameLimit)
    {
        var layer = new HeadlessPlatformLayer();
        layer.Resize(ReportWidth, ReportHeight);
        using var rendering = Rendering.TryCreate(d3d12, offscreen: true, 0.0, message => Console.Error.WriteLine(message));
        if (rendering is null)
        {
            Console.Error.WriteLine("stress-2d: no rendering, so there is nothing to measure.");
            return 3;
        }

        using var host = new StressHost(StressHost.DefaultOptions(), new StressOptions { ExtraSystems = rendering.Screen.Systems });
        rendering.Attach(host);
        layer.Run(host.Game);

        // 20 ms of virtual time is one Fixed Update at 50 Hz, so every Frame runs the Systems once, however fast the real clock goes.
        var step = TimeSpan.FromMilliseconds(1000.0 / StressHost.Hz);
        long frames = 0;
        for (; frames < frameLimit && !host.Counts().Finished; frames++)
        {
            layer.Step(step);
        }

        host.Game.Shutdown();
        var meter = rendering.Screen.Meter!;
        meter.Finish();
        Console.WriteLine($"stress-2d: report on {rendering.Name}, adapter {rendering.Adapter}");
        Console.WriteLine($"stress-2d: machine {RuntimeInformation.OSDescription} {RuntimeInformation.OSArchitecture}, {Environment.ProcessorCount.ToString(CultureInfo.InvariantCulture)} logical processors, {RuntimeInformation.FrameworkDescription}");
        Console.WriteLine($"stress-2d: offscreen {ReportWidth.ToString(CultureInfo.InvariantCulture)}x{ReportHeight.ToString(CultureInfo.InvariantCulture)}, not paced by a display, {frames.ToString(CultureInfo.InvariantCulture)} Frames, one Fixed Update each");
        Console.WriteLine("stress-2d: load is not measured by this program: state what else the machine was running when these times are quoted");
        foreach (var line in meter.Report(StressLadder.Target, host.Steps))
        {
            Console.WriteLine(line);
        }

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

        /// <summary>
        /// Makes the rendering, or returns null (after saying why) when this machine has no adapter for the Backend or the Backend cannot start: the Game then runs without drawing.
        /// <paramref name="offscreen"/> draws into a texture of the Surface's size instead of presenting to a window.
        /// </summary>
        public static Rendering? TryCreate(bool d3d12, bool offscreen, double tolerance, Action<string> report)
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

                    var d3d = new D3D12Backend(new D3D12BackendOptions());
                    backend = d3d;
                    adapter = d3d.AdapterName;
                }
                else
                {
                    if (new VulkanAdapterSource().EnumerateAdapters().Count == 0)
                    {
                        report("There is no Vulkan 1.3 adapter on this machine; the Game runs without drawing.");
                        return null;
                    }

                    var vulkan = new VulkanBackend(new VulkanBackendOptions());
                    backend = vulkan;
                    adapter = vulkan.AdapterName;
                }

                var options = offscreen ? new GraphicsOptions { PresentToSurface = false, OffscreenFormat = TextureFormat.Bgra8Unorm } : null;
                graphics = new GraphicsService(DeviceFactory.Create(backend), options);
                var screen = new StressScreen(graphics, tolerance);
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
