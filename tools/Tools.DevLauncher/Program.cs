using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using DotNetGE.Graphics.Assets;
using DotNetGE.Hosting;
using DotNetGE.Platform.Desktop;

namespace DotNetGE.Tools.DevLauncher;

/// <summary>
/// The dev launcher's command line (ADR 0004): <c>DotNetGE.Tools.DevLauncher &lt;module.dll&gt; [--driver name] [--frames n] [--title text] [--content folder] [--font ttf] [--backend vulkan|d3d12] [--no-render]</c>. It opens the desktop Platform
/// Layer's window, draws the Game's World with the engine's 2D, 3D and GUI Renderers over Vulkan, or over Direct3D 12 with <c>--backend d3d12</c> on Windows (<see cref="EngineRendering"/>; <c>--no-render</c> turns that off, <c>--font</c> is the font the GUI draws text with), runs the module and, whenever the built module changes on disk, reloads it between two Frames and carries on from the same Frame. <c>--frames</c> ends the run after
/// that many Frames (for a scripted run); <c>--driver dummy</c> runs without a display.
/// </summary>
internal static class Program
{
    private const int FrameMilliseconds = 16;

    /// <summary>The Backend a <c>--backend</c> value names, or null when it names none.</summary>
    internal static RenderBackendKind? ParseBackend(string value) => value.ToUpperInvariant() switch
    {
        "VULKAN" => RenderBackendKind.Vulkan,
        "D3D12" or "DIRECT3D12" => RenderBackendKind.D3D12,
        _ => null,
    };

    private static int Main(string[] args)
    {
        string? module = null;
        string? driver = null;
        string? contentDirectory = null;
        string? fontPath = null;
        var backendKind = RenderBackendKind.Vulkan;
        var noRender = false;
        string title = "DotNetGE dev";
        long maxFrames = long.MaxValue;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--driver" when i + 1 < args.Length:
                    driver = args[++i];
                    break;
                case "--content" when i + 1 < args.Length:
                    contentDirectory = args[++i];
                    break;
                case "--title" when i + 1 < args.Length:
                    title = args[++i];
                    break;
                case "--font" when i + 1 < args.Length:
                    fontPath = args[++i];
                    break;
                case "--backend" when i + 1 < args.Length && ParseBackend(args[i + 1]) is { } parsed:
                    backendKind = parsed;
                    i++;
                    break;
                case "--no-render":
                    noRender = true;
                    break;
                case "--frames" when i + 1 < args.Length && long.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out maxFrames):
                    i++;
                    break;
                case var other when !other.StartsWith("--", StringComparison.Ordinal) && module is null:
                    module = other;
                    break;
                default:
                    return Usage();
            }
        }

        if (module is null)
        {
            return Usage();
        }

        try
        {
            using var content = contentDirectory is null ? null : new ContentReloader(contentDirectory, TimeSpan.FromMilliseconds(300));
            EngineRendering? rendering = null;
            using var host = new DevHost(
                module,
                new GameOptions { ContentArea = content?.Area ?? new ReloadableContentArea() },
                hostComponents: EngineComponents.All,
                hostSystems: game =>
                {
                    rendering = noRender ? null : EngineRendering.TryCreate(game, fontPath, message => Console.Error.WriteLine(message), backendKind);
                    return rendering?.Systems ?? [];
                },
                worldReplaced: world => rendering?.UseWorld(world));

            // The rendering is released before the Game that runs it (the GPU is waited for, then the Renderers, the Service and the Backend go).
            using var renderingOwner = rendering;
            host.Game.Assets?.RegisterLoader(new ShaderAssetLoader());
            using var watcher = new ModuleWatcher(module, TimeSpan.FromMilliseconds(300));
            using var layer = new DesktopPlatformLayer(new DesktopOptions { Title = title, VideoDriver = driver });
            layer.Attach(host.Game);
            Console.WriteLine($"Running {host.ModuleName}. Rebuild the module to reload it.");
            var clock = Stopwatch.StartNew();
            for (long frames = 0; frames < maxFrames && !layer.QuitRequested; frames++)
            {
                var started = clock.ElapsedMilliseconds;
                if (watcher.TakeChange())
                {
                    Report(host.Reload());
                }

                if (content is not null && content.TakeChange())
                {
                    Report(content.Reload(host.Game.Assets));
                }

                layer.Step();
                var spare = FrameMilliseconds - (clock.ElapsedMilliseconds - started);
                if (spare > 0)
                {
                    Thread.Sleep((int)spare);
                }
            }

            host.Game.Shutdown();
            return 0;
        }
        catch (ContentBuildException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
        catch (ModuleLoadException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
        catch (StartupFailedException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static void Report(ContentReloadResult result)
    {
        if (!result.Applied)
        {
            Console.Error.WriteLine("The content was not baked; the previous content keeps running.");
        }
        else if (result.Changed.Count > 0)
        {
            Console.WriteLine($"Reloading {result.Changed.Count.ToString(CultureInfo.InvariantCulture)} Asset(s).");
        }

        foreach (var problem in result.Problems)
        {
            Console.Error.WriteLine("  " + problem);
        }
    }

    private static void Report(ReloadResult result)
    {
        if (result.Succeeded)
        {
            Console.WriteLine($"Reloaded at Frame {result.Frame.ToString(CultureInfo.InvariantCulture)}.");
        }
        else
        {
            Console.Error.WriteLine($"Reload failed at Frame {result.Frame.ToString(CultureInfo.InvariantCulture)}; the old build keeps running: {result.Error}");
        }

        foreach (var note in result.Notes)
        {
            Console.WriteLine("  " + note);
        }
    }

    private static int Usage()
    {
        Console.Error.WriteLine("Usage: DotNetGE.Tools.DevLauncher <module.dll> [--driver <sdl video driver>] [--frames <count>] [--title <text>] [--content <folder>] [--font <ttf>] [--backend vulkan|d3d12] [--no-render]");
        return 2;
    }
}
