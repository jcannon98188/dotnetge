using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using CrateDash;
using DotNetGE.Audio;
using DotNetGE.Hosting;
using DotNetGE.Platform.Desktop;

namespace CrateDash.Launcher;

/// <summary>
/// The desktop Launcher of Crate Dash (ADR 0029): a thin program that opens the desktop Platform Layer's window, hands it the Game, plays the cues through the layer's audio output and
/// steps Frames until the player closes the window. The Windows and Linux Launchers are this one file built twice, each for its own runtime identifier.
/// <c>--driver dummy</c> runs without a display or a sound device, and <c>--frames N</c> ends the run after N Frames and prints a one-line summary (how the build lane smoke-tests the
/// published program).
/// </summary>
internal static class Program
{
    private const int FrameMilliseconds = 16;

    private static int Main(string[] args)
    {
        string? driver = null;
        var title = "Crate Dash";
        var maxFrames = long.MaxValue;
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
                case "--frames" when i + 1 < args.Length && long.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out maxFrames):
                    i++;
                    break;
                default:
                    Console.Error.WriteLine("Usage: CrateDash.Launcher [--driver <sdl video driver>] [--frames <count>] [--title <text>]");
                    return 2;
            }
        }

        try
        {
            using var layer = new DesktopPlatformLayer(new DesktopOptions { Title = title, VideoDriver = driver });
            using var host = new CrateDashHost(CrateDashHost.DefaultOptions(), new CrateDashOptions());
            layer.Attach(host.Game);
            using var audio = AudioBackends.ForPlatform(layer);
            host.UseAudio(audio);

            var clock = Stopwatch.StartNew();
            long frames = 0;
            for (; frames < maxFrames && !layer.QuitRequested; frames++)
            {
                var started = clock.ElapsedMilliseconds;
                layer.Step();
                var spare = FrameMilliseconds - (clock.ElapsedMilliseconds - started);
                if (spare > 0)
                {
                    Thread.Sleep((int)spare);
                }
            }

            host.Game.Shutdown();
            if (maxFrames != long.MaxValue)
            {
                var hero = host.Game.World.Get<Hero>(host.FindHero());
                Console.WriteLine($"crate-dash: ran {frames.ToString(CultureInfo.InvariantCulture)} Frames, round tick {hero.Ticks.ToString(CultureInfo.InvariantCulture)}, {host.Game.World.EntityCount.ToString(CultureInfo.InvariantCulture)} Entities");
            }

            return 0;
        }
        catch (StartupFailedException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }
}
