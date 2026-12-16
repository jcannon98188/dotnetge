using System;
using System.Collections.Generic;
using DotNetGE.Graphics;
using DotNetGE.Hosting;
using DotNetGE.Systems;

namespace CrateDash.Presentation;

/// <summary>
/// What a Launcher with a screen adds to Crate Dash (ADR 0008, ADR 0029; engine-v1-build/59), the same on every Backend: the baked art, the Particles and the <see cref="CrateDashPresenter"/> over the Graphics
/// Service the Launcher made, and one Render System that draws the Game's picture into the Service's backbuffer every Frame the Service has one (a Frame with no surface, a minimised window, draws nothing and the
/// Game runs on). Usage: make the Screen, give <see cref="Systems"/> to <see cref="CrateDashOptions.ExtraSystems"/>, make the host, add the Graphics Service to the Game's Services (so the Game's Frames
/// begin and end the presentation), and <see cref="Attach"/> the host.
/// </summary>
public sealed class CrateDashScreen : IDisposable
{
    /// <summary>The name of the Render System that draws the picture.</summary>
    public const string DrawSystemName = "CrateDash.Present";

    private readonly GraphicsService _graphics;
    private readonly CrateDashContent _content;
    private readonly CrateDashEffects _effects;
    private readonly CrateDashPresenter _presenter;
    private CrateDashHost? _host;
    private TimeService? _time;
    private long _frame;
    private bool _disposed;

    /// <summary>Bakes the art onto the Service's Device and makes the Presenter for its backbuffer.</summary>
    /// <param name="graphics">The Graphics Service the Game's Frames will present through.</param>
    /// <param name="font">The bytes of a TrueType font for the HUD's text (the restart button's label), or null for none: the HUD is then drawn without text.</param>
    public CrateDashScreen(GraphicsService graphics, ReadOnlyMemory<byte>? font = null)
    {
        ArgumentNullException.ThrowIfNull(graphics);
        _graphics = graphics;
        var encodes = CrateDashColors.Encodes(graphics.BackbufferFormat);
        _content = CrateDashContent.Load(graphics.Device, preEncode: !encodes);
        _effects = new CrateDashEffects(encodedColors: !encodes);
        _presenter = new CrateDashPresenter(graphics.Device, graphics.BackbufferFormat, _content, _effects, font);
        Systems =
        [
            new SystemDescriptor(DrawSystemName, Phase.Render, (_, _) => Draw(), isExclusive: true),
        ];
    }

    /// <summary>The Systems to give <see cref="CrateDashOptions.ExtraSystems"/>.</summary>
    public IReadOnlyList<SystemDescriptor> Systems { get; }

    /// <summary>The Particles of the session.</summary>
    public CrateDashEffects Effects => _effects;

    /// <summary>What the last Frame that drew put on the screen; all zero until one has.</summary>
    public CrateDashFrameStats LastDraw { get; private set; }

    /// <summary>How many Frames have drawn.</summary>
    public long FramesDrawn { get; private set; }

    /// <summary>How many of the Frames that drew had sparks in them (a burst lasts a fraction of a second, so a Launcher that reports once in a while counts them to see that any were drawn).</summary>
    public long SparkFramesDrawn { get; private set; }

    /// <summary>Tells the Screen which Game it draws. The host's Game must have the Graphics Service among its Services.</summary>
    public void Attach(CrateDashHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        _host = host;
        _time = host.Game.Services.Get<TimeService>();
    }

    /// <summary>Waits for the GPU and releases the Presenter, the Effects and the Particle pool.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _graphics.Device.WaitIdle();
        _presenter.Dispose();
        _effects.Dispose();
    }

    private void Draw()
    {
        if (_host is not { } host || _time is not { } time || _disposed)
        {
            return;
        }

        if (!_graphics.HasBackbuffer)
        {
            return;
        }

        // The sparks go by the Frame's real time (a Fixed Update's worth at most is wrong for a slow Frame, and a long stall must not throw the burst away at once), but never more than a tenth of a second at a go.
        _effects.Observe(host);
        _effects.Advance(Math.Clamp(time.Delta.TotalSeconds, 0.0, 0.1), _frame++);
        var encoder = _graphics.CreateCommandEncoder("crate dash");
        LastDraw = _presenter.Record(encoder, _graphics.Backbuffer, _graphics.BackbufferWidth, _graphics.BackbufferHeight, _graphics.Request.Surface.DisplayScale, host);
        encoder.Finish();
        FramesDrawn++;
        if (LastDraw.ParticleDraws > 0)
        {
            SparkFramesDrawn++;
        }
    }
}
