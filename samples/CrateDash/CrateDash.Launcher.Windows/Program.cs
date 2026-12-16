using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using CrateDash;
using CrateDash.Presentation;
using DotNetGE.Audio;
using DotNetGE.Graphics;
using DotNetGE.Hosting;
using DotNetGE.Platform.Desktop;
using DotNetGE.Rhi;
using DotNetGE.Rhi.D3D12;
using DotNetGE.Rhi.Vulkan;

namespace CrateDash.Launcher;

/// <summary>
/// The desktop Launcher of Crate Dash (ADR 0029, engine-v1-build/59): a thin program that opens the desktop Platform Layer's window, makes the Backend and the Graphics Service that present to it (Vulkan, or Direct3D 12
/// with <c>--backend d3d12</c> on Windows), hands the Game the <see cref="CrateDashScreen"/> that draws its World, the sparks and the HUD every Frame, plays the cues through the layer's audio output and steps Frames until
/// the player closes the window. The Windows and Linux Launchers are this one file built twice, each for its own runtime identifier.
/// <c>--driver dummy</c> runs without a display or a sound device (and so without drawing), <c>--frames N</c> ends the run after N Frames and prints a one-line summary (how the build lane smoke-tests the
/// published program), <c>--until-over</c> ends it when the round is over, and <c>--font FILE</c> names the TrueType font the HUD's label is drawn with (the system's UI font when it is not given).
/// </summary>
internal static class Program
{
    private const int FrameMilliseconds = 16;

    private static int Main(string[] args)
    {
        string? driver = null;
        string? fontPath = null;
        var title = "Crate Dash";
        var maxFrames = long.MaxValue;
        var untilOver = false;
        var d3d12 = false;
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
                case "--font" when i + 1 < args.Length:
                    fontPath = args[++i];
                    break;
                case "--backend" when i + 1 < args.Length && (args[i + 1] == "vulkan" || args[i + 1] == "d3d12"):
                    d3d12 = args[++i] == "d3d12";
                    break;
                case "--until-over":
                    untilOver = true;
                    break;
                case "--frames" when i + 1 < args.Length && long.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out maxFrames):
                    i++;
                    break;
                default:
                    Console.Error.WriteLine("Usage: CrateDash.Launcher [--backend vulkan|d3d12] [--font <ttf file>] [--driver <sdl video driver>] [--frames <count>] [--until-over] [--title <text>]");
                    return 2;
            }
        }

        try
        {
            using var layer = new DesktopPlatformLayer(new DesktopOptions { Title = title, VideoDriver = driver, InitialWidth = 880, InitialHeight = 560 });

            // The dummy video driver has no window to present to: the Game runs and nothing is drawn.
            using var rendering = driver == "dummy" ? null : Rendering.TryCreate(d3d12, fontPath, message => Console.Error.WriteLine(message));
            using var host = new CrateDashHost(CrateDashHost.DefaultOptions(), new CrateDashOptions { ExtraSystems = rendering?.Screen.Systems });
            rendering?.Attach(host);
            layer.Attach(host.Game);
            using var audio = AudioBackends.ForPlatform(layer);
            host.UseAudio(audio);

            var clock = Stopwatch.StartNew();
            long frames = 0;
            for (; frames < maxFrames && !layer.QuitRequested; frames++)
            {
                var started = clock.ElapsedMilliseconds;
                layer.Step();
                if (untilOver && host.Game.World.Get<Hero>(host.FindHero()).State != 0)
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
            if (maxFrames != long.MaxValue || untilOver)
            {
                var hero = host.Game.World.Get<Hero>(host.FindHero());
                Console.WriteLine($"crate-dash: ran {frames.ToString(CultureInfo.InvariantCulture)} Frames, round tick {hero.Ticks.ToString(CultureInfo.InvariantCulture)}, {host.Game.World.EntityCount.ToString(CultureInfo.InvariantCulture)} Entities");
                Console.WriteLine($"crate-dash: collected {hero.Collected.ToString(CultureInfo.InvariantCulture)}, jumps {hero.Jumps.ToString(CultureInfo.InvariantCulture)}, round {(hero.State == 0 ? "on" : "over")}, restarts {hero.Restarts.ToString(CultureInfo.InvariantCulture)}");
                Console.WriteLine($"crate-dash: cues played through {audio.GetType().Name}: collect {host.CollectCues.ToString(CultureInfo.InvariantCulture)}, jump {host.JumpCues.ToString(CultureInfo.InvariantCulture)}, end {host.EndCues.ToString(CultureInfo.InvariantCulture)}");
                Console.WriteLine(rendering is null
                    ? "crate-dash: drew 0 Frames (no rendering)"
                    : $"crate-dash: drew {rendering.Screen.FramesDrawn.ToString(CultureInfo.InvariantCulture)} Frames on {rendering.Name}, {rendering.Screen.Effects.BurstsSetOff.ToString(CultureInfo.InvariantCulture)} spark bursts");
            }

            return 0;
        }
        catch (StartupFailedException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    /// <summary>The Backend, the Graphics Service and the Screen of a Launcher that draws; released in the opposite order.</summary>
    private sealed class Rendering : IDisposable
    {
        private readonly IBackend _backend;
        private readonly GraphicsService _graphics;
        private bool _disposed;

        private Rendering(string name, IBackend backend, GraphicsService graphics, CrateDashScreen screen)
        {
            Name = name;
            _backend = backend;
            _graphics = graphics;
            Screen = screen;
        }

        public string Name { get; }

        public CrateDashScreen Screen { get; }

        /// <summary>Makes the rendering, or returns null (after saying why) when this machine has no adapter for the Backend or the Backend cannot start: the Game then runs without drawing.</summary>
        public static Rendering? TryCreate(bool d3d12, string? fontPath, Action<string> report)
        {
            var name = d3d12 ? "Direct3D 12" : "Vulkan";
            IBackend? backend = null;
            GraphicsService? graphics = null;
            try
            {
                if (d3d12)
                {
                    if (!OperatingSystem.IsWindows() || new D3D12AdapterSource().EnumerateAdapters().Count == 0)
                    {
                        report("There is no Direct3D 12 adapter (feature level 11_0) on this machine; the Game runs without drawing.");
                        return null;
                    }

                    backend = new D3D12Backend(new D3D12BackendOptions());
                }
                else
                {
                    if (new VulkanAdapterSource().EnumerateAdapters().Count == 0)
                    {
                        report("There is no Vulkan 1.3 adapter on this machine; the Game runs without drawing.");
                        return null;
                    }

                    backend = new VulkanBackend(new VulkanBackendOptions());
                }

                graphics = new GraphicsService(DeviceFactory.Create(backend));
                var font = FindFont(fontPath, report);
                var screen = new CrateDashScreen(graphics, font);
                return new Rendering(name, backend, graphics, screen);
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
        public void Attach(CrateDashHost host)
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

        private static ReadOnlyMemory<byte>? FindFont(string? fontPath, Action<string> report)
        {
            if (fontPath is not null)
            {
                return File.ReadAllBytes(fontPath);
            }

            string[] candidates =
            [
                @"C:\Windows\Fonts\segoeui.ttf",
                @"C:\Windows\Fonts\arial.ttf",
                "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",
                "/usr/share/fonts/TTF/DejaVuSans.ttf",
                "/usr/share/fonts/truetype/liberation/LiberationSans-Regular.ttf",
            ];
            foreach (var candidate in candidates)
            {
                if (File.Exists(candidate))
                {
                    return File.ReadAllBytes(candidate);
                }
            }

            report("No font was found for the HUD's label (give one with --font); the HUD is drawn without text.");
            return null;
        }
    }
}
