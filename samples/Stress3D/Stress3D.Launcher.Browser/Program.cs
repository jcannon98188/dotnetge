using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using DotNetGE.Graphics;
using DotNetGE.Hosting;
using DotNetGE.Platform.Browser;
using DotNetGE.Platform.Headless;
using DotNetGE.Recordings;
using DotNetGE.Rhi;
using DotNetGE.Rhi.WebGpu;
using Stress3D.Presentation;

// The Requirements of the 2D and 3D Renderers over the WebGPU Backend (ADR 0021, ADR 0022, ADR 0023): the bind groups their pipelines use, depth clip control where the adapter has it, and block-compressed
// textures (BC7) where the adapter has them; an adapter without them is given the decoded textures (ADR 0040).
[assembly: SupportedOSPlatform("browser")]
[assembly: RequireFeature(Feature.DepthClipControl, Optional = true)]
[assembly: RequireFeature(Feature.TextureCompressionBc, Optional = true)]
[assembly: RequireLimit(Limit.MaxBindGroups, 4)]

namespace Stress3D.BrowserLauncher;

/// <summary>
/// The browser Launcher of the 3D stress demo (ADR 0006, ADR 0029, ADR 0044): the Game, seen in a page. The Graphics Service over the WebGPU Backend presents the <see cref="StressScreen"/>'s picture (the lit,
/// shadowed, instanced world, the crowd of skinned characters and the counter) to the page's canvas every Frame. <see cref="BrowserHost.Start"/> returns at once while the Worker Host drives the Game's Frames.
/// Before it starts, the Launcher replays the Recording embedded in it (the one the Merge Gate replays on every host) into a Game of its own, so the page can see that the published build computes the same World as the
/// one the Recording was made on. Every thirtieth Frame the window title carries what the Game knows (<see cref="Facts"/>), which the browser lane's driver reads back. The page's keys reach the Game through the Shim
/// like any other input (Up, Right or Space step the scale up; Down or Left step it down).
/// </summary>
internal static class Program
{
    private const string RecordingResource = "recording/stress-3d-session.dnrec";

    private static StressHost? s_host;
    private static StressScreen? s_screen;
    private static WebGpuBackend? s_backend;
    private static string s_replay = "replay=none";
    private static string s_textures = "bc=0";
    private static int s_frame;

    private static int Main()
    {
        s_replay = Replay();
        s_backend = new WebGpuBackend(new BrowserExecutor());
        var device = DeviceFactory.Create(s_backend);
        s_textures = device.Features.Contains(FeatureNames.ToName(Feature.TextureCompressionBc)) ? "bc=1" : "bc=0";
        var graphics = new GraphicsService(device);
        s_screen = new StressScreen(graphics);
        s_host = new StressHost(StressHost.DefaultOptions(), new StressOptions { OnInput = Title, ExtraSystems = s_screen.Systems });
        s_screen.Attach(s_host);
        s_host.Game.Services.Add(graphics);
        BrowserHost.Start(s_host.Game);
        return 0;
    }

    /// <summary>What the title says: <c>stress-3d:frame:N:tick:T</c>, then the facts the lane checks, each as <c>name=value</c> after a semicolon.</summary>
    internal static string Facts(int frame, StressHost host, StressScreen screen, int backendErrors, string replay, string textures, int width, int height, float scale)
    {
        var stage = host.Game.World.GetResource<Stage>();
        var draw = screen.LastDraw;
        var meter = screen.Meter;
        return string.Create(
            CultureInfo.InvariantCulture,
            $"stress-3d:frame:{frame}:tick:{stage.Tick};bb={width}x{height};scale={scale:0.##};level={stage.Level};instances={draw.Instances};characters={draw.Characters};draws={draw.Draws};drawn={screen.FramesDrawn};ms={meter.MeanMs:0.0};broken={(meter.Broken ? 1 : 0)};{textures};{replay};errors={backendErrors}");
    }

    private static void Title(PlatformService platform)
    {
        var frame = s_frame++;
        if (frame % 30 != 0 || s_host is null || s_screen is null || s_backend is null)
        {
            return;
        }

        var graphics = s_host.Game.Services.Get<GraphicsService>();
        platform.SetWindowTitle(Facts(frame, s_host, s_screen, s_backend.Errors.Count, s_replay, s_textures, (int)graphics.BackbufferWidth, (int)graphics.BackbufferHeight, graphics.Request.Surface.DisplayScale));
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
            var result = RecordingReplayer.Replay(recording, options => new StressHost(options, new StressOptions()).Game, StressHost.Components);
            var ok = result.Succeeded && result.CheckpointsVerified == recording.Frames.Count;
            return string.Create(CultureInfo.InvariantCulture, $"replay={recording.Frames.Count}/{result.CheckpointsVerified}/{(ok ? "ok" : "FAILED")}");
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return "replay=0/0/FAILED";
        }
    }
}
