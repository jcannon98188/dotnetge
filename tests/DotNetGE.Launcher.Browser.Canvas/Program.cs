using System;
using System.Globalization;
using System.Linq;
using System.Runtime.Versioning;
using DotNetGE.Audio;
using DotNetGE.Audio.Browser;
using DotNetGE.Graphics;
using DotNetGE.Hosting;
using DotNetGE.Platform.Browser;
using DotNetGE.Rhi;
using DotNetGE.Rhi.WebGpu;
using DotNetGE.Systems;

// A browser Launcher whose Game is seen and heard (ADR 0006, ADR 0021, ADR 0025, ADR 0033): the Graphics Service over the WebGPU Backend presents the 2D, 3D and GUI Renderers' picture to the page's
// canvas, and the Audio Service over the WebAudio Backend plays a tone through the page's AudioContext. The Requirements are the same as the Smoke Launcher's.
[assembly: SupportedOSPlatform("browser")]
[assembly: RequireFeature(Feature.DepthClipControl, Optional = true)]
[assembly: RequireFeature(Feature.TextureCompressionBc, Optional = true)]
[assembly: RequireLimit(Limit.MaxBindGroups, 4)]

namespace DotNetGE.Launcher.Browser.Canvas;

/// <summary>
/// The Game the browser lane publishes with Mono AOT and drives in headless Chromium to see a canvas frame and hear a tone. Its window title is how the driver reads what the Game knows: the Frame, the
/// backbuffer's size, the display scale it was drawn for, the passes the Renderers made, and the errors the Backend heard from the browser (<c>canvas:frame=N;bb=WxH;scale=S;draw=M/S/G;errors=E;bc=B</c>).
/// </summary>
internal static class Program
{
    /// <summary>The pitch of the tone the Game loops, in Hertz.</summary>
    private const double ToneHz = 440;

    private static int Main()
    {
        var backend = new WebGpuBackend(new BrowserExecutor());
        // The Device tells of a pipeline that is used before the Backend made it (ADR 0008); the scene waits on that to spawn its Particles.
        var notReady = 0;
        var device = DeviceFactory.Create(backend, new DeviceOptions { DiagnosticSink = d => { if (d.Error == ValidationError.PipelineNotReady) { notReady++; } } });
        // The sprite atlas is baked as BC7 blocks (ADR 0037): a browser whose adapter has texture-compression-bc is given the blocks and any other the decoded texels, and the title says which the Device was.
        var blocks = device.Features.Contains(FeatureNames.ToName(Feature.TextureCompressionBc)) ? 1 : 0;
        var graphics = new GraphicsService(device);
        var scene = CanvasScene.Create(device, graphics, () => notReady);
        var audio = new AudioService(new WebAudioBackend(new BrowserAudioHost()));
        var tone = Tone();

        PlatformService? platform = null;
        Game? game = null;
        var frame = 0;
        var lastFacts = string.Empty;
        var draw = new CanvasDraw(0, 0, 0);
        game = new Game(
        [
            new SystemDescriptor("Canvas.Audio", Phase.Update, (_, _) =>
            {
                if (frame == 0)
                {
                    // A loop held while the page's Audio Lock is on starts when a click lifts it (ADR 0025).
                    audio.Play(tone, PlayParameters.Default with { Loop = true, Gain = 0.4f });
                }

                audio.Update(game!);
            }),
            new SystemDescriptor("Canvas.Draw", Phase.Render, (_, _) =>
            {
                draw = graphics.HasBackbuffer ? scene.Render(graphics, frame) : new CanvasDraw(0, 0, 0);
                var facts = string.Create(
                    CultureInfo.InvariantCulture,
                    $"bb={graphics.BackbufferWidth}x{graphics.BackbufferHeight};scale={graphics.Request.Surface.DisplayScale:0.##};draw={draw.MeshPasses}/{draw.SpritePasses}/{draw.GuiQuads}/{draw.ParticleDraws}/{draw.DebugUiWindows};errors={backend.Errors.Count};bc={blocks}");
                if (frame % 30 == 0 || facts != lastFacts)
                {
                    platform!.SetWindowTitle(string.Create(CultureInfo.InvariantCulture, $"canvas:frame={frame};{facts}"));
                    lastFacts = facts;
                }

                frame++;
            }),
        ]);
        game.Services.Add(graphics);
        platform = game.Services.Get<PlatformService>();
        BrowserHost.Start(game);
        return 0;
    }

    /// <summary>One second of a sine at <see cref="ToneHz"/>, 16-bit mono at 22.05 kHz, which the Game loops.</summary>
    private static AudioClip Tone()
    {
        const int rate = 22050;
        var samples = new short[rate];
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = (short)(Math.Sin(2 * Math.PI * ToneHz * i / rate) * 0.5 * short.MaxValue);
        }

        return new AudioClip(samples, 1, rate);
    }
}
