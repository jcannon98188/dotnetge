using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.Versioning;
using CrateDash.Presentation;
using DotNetGE.Audio.Browser;
using DotNetGE.Graphics;
using DotNetGE.Hosting;
using DotNetGE.Platform.Browser;
using DotNetGE.Platform.Headless;
using DotNetGE.Recordings;
using DotNetGE.Rhi;
using DotNetGE.Rhi.WebGpu;

// The Requirements of the 2D, Particle and GUI Renderers over the WebGPU Backend (ADR 0021, ADR 0023): none of the optional Features, and the bind groups the Renderers' pipelines use.
[assembly: SupportedOSPlatform("browser")]
[assembly: RequireLimit(Limit.MaxBindGroups, 4)]

namespace CrateDash.BrowserLauncher;

/// <summary>
/// The browser Launcher of Crate Dash (ADR 0006, ADR 0029; engine-v1-build/59): the Game, seen and heard. The Graphics Service over the WebGPU Backend presents the <see cref="CrateDashScreen"/>'s picture (the
/// sprites, the sparks and the HUD) to the page's canvas every Frame, and the cues play through the WebAudio Backend, which the page's Audio Lock holds until a click or a key. <see cref="BrowserHost.Start"/>
/// returns at once while the Worker Host drives the Game's Frames. Before it starts, the Launcher replays the Recording embedded in it (the one the Merge Gate replays on every host) into a Game of its own, so the
/// page can see that the published build computes the same World as the one the Recording was made on.
/// Every thirtieth Frame the window title carries what the Game knows (<see cref="Facts"/>), which the browser lane's driver reads back; the HUD is drawn without its label here, because a browser page
/// has no font to hand the Game. A player's keys and the HUD's button reach the Game through the Shim like any other input.
/// </summary>
internal static class Program
{
    private const string RecordingResource = "recording/crate-dash-session.dnrec";

    private static CrateDashHost? s_host;
    private static CrateDashScreen? s_screen;
    private static WebGpuBackend? s_backend;
    private static string s_replay = "replay=none";
    private static int s_frame;

    private static int Main()
    {
        s_replay = Replay();
        s_backend = new WebGpuBackend(new BrowserExecutor());
        var graphics = new GraphicsService(DeviceFactory.Create(s_backend));
        s_screen = new CrateDashScreen(graphics);
        s_host = new CrateDashHost(
            CrateDashHost.DefaultOptions(),
            new CrateDashOptions { OnInput = Title, ExtraSystems = s_screen.Systems, AudioBackend = new WebAudioBackend(new BrowserAudioHost()) });
        s_screen.Attach(s_host);
        s_host.Game.Services.Add(graphics);
        BrowserHost.Start(s_host.Game);
        return 0;
    }

    /// <summary>What the title says: <c>crate-dash:frame:N:tick:T</c>, then the facts the lane checks, each as <c>name=value</c> after a semicolon.</summary>
    internal static string Facts(int frame, CrateDashHost host, CrateDashScreen screen, int backendErrors, string replay, int width, int height, float scale)
    {
        var hero = host.FindHero();
        var state = hero.IsNull ? default : host.Game.World.Get<Hero>(hero);
        var draw = screen.LastDraw;
        return string.Create(
            CultureInfo.InvariantCulture,
            $"crate-dash:frame:{frame}:tick:{state.Ticks};bb={width}x{height};scale={scale:0.##};draw={draw.Sprites}/{draw.ParticleDraws}/{draw.GuiCommands};bursts={screen.Effects.BurstsSetOff};sparks={screen.SparkFramesDrawn};hero={state.Collected}/{state.Jumps}/{state.Restarts}/{state.State};cues={host.CollectCues}/{host.JumpCues}/{host.EndCues};{replay};errors={backendErrors}");
    }

    private static void Title(PlatformService platform)
    {
        var frame = s_frame++;
        if (frame % 30 != 0 || s_host is null || s_screen is null || s_backend is null)
        {
            return;
        }

        var graphics = s_host.Game.Services.Get<GraphicsService>();
        platform.SetWindowTitle(Facts(frame, s_host, s_screen, s_backend.Errors.Count, s_replay, (int)graphics.BackbufferWidth, (int)graphics.BackbufferHeight, graphics.Request.Surface.DisplayScale));
    }

    /// <summary>Replays the embedded Recording into a Game of its own, on the headless layer, and says how it went: <c>replay=FRAMES/CHECKPOINTS/ok</c> or <c>replay=FRAMES/CHECKPOINTS/FAILED</c>.</summary>
    private static string Replay()
    {
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(RecordingResource) ?? throw new InvalidOperationException("the Recording is not embedded");
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            var recording = Recording.FromBytes(memory.ToArray());
            var result = RecordingReplayer.Replay(recording, options => new CrateDashHost(options, new CrateDashOptions()).Game, CrateDashHost.Components);
            var ok = result.Succeeded && result.CheckpointsVerified == recording.Frames.Count;
            return string.Create(CultureInfo.InvariantCulture, $"replay={recording.Frames.Count}/{result.CheckpointsVerified}/{(ok ? "ok" : "FAILED")}");
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return "replay=0/0/FAILED";
        }
    }
}
