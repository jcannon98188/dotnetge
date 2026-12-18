using System;
using System.Globalization;
using System.Runtime.Versioning;
using DotNetGE.Graphics;
using DotNetGE.Hosting;
using DotNetGE.Platform.Browser;
using DotNetGE.Rhi;
using DotNetGE.Rhi.WebGpu;
using Stress2D.Presentation;

// The Requirements of the 2D and Particle Renderers over the WebGPU Backend (ADR 0021, ADR 0023): none of the optional Features, and the bind groups the Renderers' pipelines use.
[assembly: SupportedOSPlatform("browser")]
[assembly: RequireLimit(Limit.MaxBindGroups, 4)]

namespace Stress2D.BrowserLauncher;

/// <summary>
/// The browser Launcher of the 2D stress demo (ADR 0006, ADR 0045; showcase-demos/13): the Game, seen. The Graphics Service over the WebGPU Backend presents the <see cref="StressScreen"/>'s picture (the swarm, the pile,
/// the Particles and the on-screen counter) to the page's canvas every Frame, and <see cref="BrowserHost.Start"/> returns at once while the Worker Host drives the Game's Frames. The page presents on the display's refresh,
/// so the budget is judged with the same tolerance as a desktop window's (<see cref="Tolerance"/>). Every thirtieth Frame the window title carries what the Game knows (<see cref="Facts"/>), which the browser lane's driver reads back.
/// </summary>
internal static class Program
{
    /// <summary>How far over the 16.7 ms budget a step's median may be and still hold, as on the desktop: a page that presents on the display's refresh reads the refresh period.</summary>
    internal const double Tolerance = 0.10;

    private static StressHost? s_host;
    private static StressScreen? s_screen;
    private static WebGpuBackend? s_backend;
    private static int s_frame;

    private static int Main()
    {
        s_backend = new WebGpuBackend(new BrowserExecutor());
        var graphics = new GraphicsService(DeviceFactory.Create(s_backend));
        s_screen = new StressScreen(graphics, Tolerance);
        s_host = new StressHost(StressHost.DefaultOptions(), new StressOptions { OnInput = Title, ExtraSystems = s_screen.Systems });
        s_screen.Attach(s_host);
        s_host.Game.Services.Add(graphics);
        BrowserHost.Start(s_host.Game);
        return 0;
    }

    /// <summary>What the title says: <c>stress-2d:frame:N</c>, then the facts the lane checks, each as <c>name=value</c> after a semicolon.</summary>
    internal static string Facts(int frame, StressHost host, StressScreen screen, int backendErrors, int width, int height, float scale)
    {
        var counts = host.Counts();
        var draw = screen.LastDraw;
        var ms = screen.Meter?.SmoothedMs ?? 0.0;
        return string.Create(
            CultureInfo.InvariantCulture,
            $"stress-2d:frame:{frame};step={counts.Step + 1}/{counts.StepCount};load={counts.Sprites}/{counts.Particles}/{counts.Bodies};bb={width}x{height};scale={scale:0.##};draw={draw.Sprites}/{draw.ParticleDraws}/{draw.Glyphs};ms={ms:0.0};over={(screen.Readout.FrameOver ? 1 : 0)};done={(counts.Finished ? 1 : 0)};errors={backendErrors}");
    }

    private static void Title(PlatformService platform)
    {
        var frame = s_frame++;
        if (frame % 30 != 0 || s_host is null || s_screen is null || s_backend is null)
        {
            return;
        }

        var graphics = s_host.Game.Services.Get<GraphicsService>();
        platform.SetWindowTitle(Facts(frame, s_host, s_screen, s_backend.Errors.Count, (int)graphics.BackbufferWidth, (int)graphics.BackbufferHeight, graphics.Request.Surface.DisplayScale));
    }
}
