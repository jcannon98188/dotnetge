using System;
using Stress3D;
using Stress3D.Cases;
using Stress3D.Presentation;
using DotNetGE.Graphics;
using DotNetGE.Hosting;
using DotNetGE.Rhi;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Images.Cases;

/// <summary>
/// The 3D stress sample at a fixed Frame of its scripted session (ADR 0044): the real Game, played by <see cref="Session"/> for <see cref="Frames"/> Fixed Updates on the headless layer's virtual clock,
/// then drawn offline through the <see cref="StressPresenter"/> every Launcher uses: the arena's props and its crowd of skinned characters, lit by an ambient sky and a shadowed sun brighter than 1 and tone
/// mapped (ADR 0039), with the counter over them. The counter shows a fixed readout rather than the machine's frame time, so the picture is a function of the World and of nothing else.
/// </summary>
internal sealed class Stress3DScene : Scene
{
    /// <summary>The picture's size: wide enough for the counter's panel and the arena beside it.</summary>
    public const int TargetWidth = 480;

    /// <summary>The picture's size.</summary>
    public const int TargetHeight = 300;

    /// <summary>The readout the counter shows in every picture: twelve milliseconds a Frame, worst fourteen and a half, over a full window, the budget kept.</summary>
    public const double ShownMeanMs = 12.0;

    /// <summary>The worst Frame the counter shows.</summary>
    public const double ShownWorstMs = 14.5;

    /// <summary>The draw calls the counter shows (they are the previous picture's, so a still has to be told).</summary>
    public const int ShownDraws = 13;

    private readonly string _label;

    public Stress3DScene(string name, int frames, string label)
        : base(name, "(the 3D and sprite shaders)", TargetWidth, TargetHeight, new Rgba(0, 0, 0, 255))
    {
        Frames = frames;
        _label = label;
    }

    /// <summary>The Fixed Updates of <see cref="Session"/> the Game is played for before the picture.</summary>
    public int Frames { get; }

    /// <summary>The level the Game is on at <see cref="Frames"/>, worked out from the script (the Up key at frames 40, 90 and 140 raises it from 0).</summary>
    public int Level => Array.FindAll(Session.UpAt, at => at < Frames).Length;

    /// <summary>The sky the camera clears to, stored as sRGB: the Presenter's linear colour taken through the transfer function by the Cases' own oracle.</summary>
    public static Rgba SkyStored { get; } = new(ToneMapOracle.Srgb(StressPresenter.Sky.X), ToneMapOracle.Srgb(StressPresenter.Sky.Y), ToneMapOracle.Srgb(StressPresenter.Sky.Z), 255);

    /// <summary>The Game as the session has left it at <see cref="Frames"/>.</summary>
    public Rig Play()
    {
        var rig = new Rig();
        try
        {
            Session.Run(rig.Host, rig.Layer, rig.Frame, Frames);
            return rig;
        }
        catch
        {
            rig.Dispose();
            throw;
        }
    }

    /// <summary>What the counter is told in every picture.</summary>
    public static StressReadout Readout(Rig rig)
    {
        var stage = rig.World.GetResource<Stage>();
        return new StressReadout(stage.Level, Levels.Instances(stage.Level), Levels.Characters(stage.Level), ShownDraws, ShownMeanMs, ShownWorstMs, FrameMeter.Window, false);
    }

    /// <summary>What the Presenter reported for the last picture.</summary>
    public StressFrameStats LastStats { get; private set; }

    /// <summary>
    /// Runs Frames of the Game in <paramref name="rig"/>, a Fixed Update between each, until the Presenter's own work has allocated nothing in <paramref name="steady"/> of them in a row, and returns 0; or,
    /// when <paramref name="limit"/> Frames pass without such a run, the bytes the last Frame that allocated took. The work is the gather of the World into the Renderers' candidates and the crowd's poses and,
    /// when <paramref name="counter"/> is set, the counter's text, boxes and bars. The Renderers' recording and the Backends are not in it; they are the engine's, and the sample's bench measures them on the real
    /// Backends.
    /// <para>
    /// Steady state is found by running, not by a fixed count of warm-up Frames: the runtime's tiered compiler keeps replacing methods with faster ones for a while after they first run, each replacement allocates
    /// on the thread that triggers it, and how long that goes on depends on the machine and its load. A Presenter that allocated every Frame, or every few, would never string together a run of nothing.
    /// </para>
    /// </summary>
    public long UntilItAllocatesNothing(Device device, Rig rig, bool counter, int steady = 60, int limit = 20000)
    {
        var content = StressContent.Load(device);
        using var graphics = new GraphicsService(device, new GraphicsOptions { PresentToSurface = false, OffscreenFormat = TextureFormat.Rgba8UnormSrgb, ClearColor = null });
        using var presenter = new StressPresenter(device, TextureFormat.Rgba8UnormSrgb, graphics.TransientTextures, content);
        var readout = Readout(rig);
        var run = 0;
        var last = 0L;
        for (var frame = 0; frame < limit && run < steady; frame++)
        {
            rig.Step();
            var stage = rig.World.GetResource<Stage>();
            var before = GC.GetAllocatedBytesForCurrentThread();
            presenter.Gather(rig.World, in stage, out _);
            if (counter)
            {
                presenter.Hud(in readout, (uint)Width, (uint)Height);
            }

            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            if (allocated == 0)
            {
                run++;
            }
            else
            {
                run = 0;
                last = allocated;
            }
        }

        return run >= steady ? 0 : last;
    }

    /// <inheritdoc />
    public override byte[] Render(ImageContext context)
    {
        using var rig = Play();
        return Render(context, rig);
    }

    /// <summary>Draws the Game as it is in <paramref name="rig"/>.</summary>
    public byte[] Render(ImageContext context, Rig rig)
    {
        var device = context.Device;
        var content = StressContent.Load(device);
        using var graphics = BeginFrame(device, TextureFormat.Rgba8UnormSrgb);
        using var presenter = new StressPresenter(device, TextureFormat.Rgba8UnormSrgb, graphics.TransientTextures, content);
        var encoder = graphics.CreateCommandEncoder(_label);
        LastStats = presenter.Record(encoder, graphics.Backbuffer, (uint)Width, (uint)Height, rig.World, Readout(rig));
        encoder.Finish();
        return ReadBack(graphics);
    }
}
