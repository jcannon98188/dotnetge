using System;
using System.Collections.Generic;
using DotNetGE.Graphics;
using DotNetGE.Hosting;
using DotNetGE.Systems;

namespace Stress3D.Presentation;

/// <summary>
/// What a Launcher with a screen adds to the 3D stress demo (ADR 0008, ADR 0029, ADR 0044), the same on every Backend: the baked art and the <see cref="StressPresenter"/> over the Graphics Service the
/// Launcher made, one Render System that draws the Game's picture into the Service's backbuffer every Frame the Service has one (a Frame with no surface, a minimised window, draws nothing and the Game runs
/// on), and the <see cref="FrameMeter"/> that the counter's frame time and its verdict come from. Usage: make the Screen, give <see cref="Systems"/> to <see cref="StressOptions.ExtraSystems"/>, make the host,
/// add the Graphics Service to the Game's Services (so the Game's Frames begin and end the presentation), and <see cref="Attach"/> the host.
/// </summary>
public sealed class StressScreen : IDisposable
{
    /// <summary>The name of the Render System that draws the picture.</summary>
    public const string DrawSystemName = "Stress3D.Present";

    private readonly GraphicsService _graphics;
    private readonly StressPresenter _presenter;
    private readonly FrameMeter _meter = new();
    private StressHost? _host;
    private TimeService? _time;
    private int _lastDraws;
    private int _meterLevel = -1;
    private bool _disposed;

    /// <summary>Bakes the art onto the Service's Device and makes the Presenter for its backbuffer.</summary>
    /// <param name="graphics">The Graphics Service the Game's Frames will present through.</param>
    public StressScreen(GraphicsService graphics)
    {
        ArgumentNullException.ThrowIfNull(graphics);
        _graphics = graphics;
        var content = StressContent.Load(graphics.Device);
        try
        {
            _presenter = new StressPresenter(graphics.Device, graphics.BackbufferFormat, graphics.TransientTextures, content);
        }
        catch
        {
            graphics.Device.WaitIdle();
            throw;
        }

        Systems =
        [
            new SystemDescriptor(DrawSystemName, Phase.Render, (_, _) => Draw(), isExclusive: true),
        ];
    }

    /// <summary>The Systems to give <see cref="StressOptions.ExtraSystems"/>.</summary>
    public IReadOnlyList<SystemDescriptor> Systems { get; }

    /// <summary>The frame time of the last <see cref="FrameMeter.Window"/> Frames; it starts again when the level changes.</summary>
    public FrameMeter Meter => _meter;

    /// <summary>What the last Frame that drew put on the screen; all zero until one has.</summary>
    public StressFrameStats LastDraw { get; private set; }

    /// <summary>How many Frames have drawn.</summary>
    public long FramesDrawn { get; private set; }

    /// <summary>Tells the Screen which Game it draws. The host's Game must have the Graphics Service among its Services.</summary>
    public void Attach(StressHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        _host = host;
        _time = host.Game.Services.Get<TimeService>();
    }

    /// <summary>Waits for the GPU and releases the Presenter.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _graphics.Device.WaitIdle();
        _presenter.Dispose();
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

        // The frame time is the interval between Frames as the Game's clock saw it, which the swapchain's pacing is part of: a Frame the GPU is late with shows in the next one's interval. The first Frames
        // after a change of level are not representative (the Game builds the props, the Renderer sizes its buffers), so the window starts again.
        var level = host.Level;
        if (level != _meterLevel)
        {
            _meterLevel = level;
            _meter.Reset();
        }
        else
        {
            _meter.Record(time.Delta.TotalMilliseconds);
        }

        var readout = new StressReadout(level, Levels.Instances(level), Levels.Characters(level), _lastDraws, _meter.MeanMs, _meter.WorstMs, _meter.Count, _meter.Broken);
        var encoder = _graphics.CreateCommandEncoder("stress 3d");
        LastDraw = _presenter.Record(encoder, _graphics.Backbuffer, _graphics.BackbufferWidth, _graphics.BackbufferHeight, host.Game.World, readout);
        encoder.Finish();
        _lastDraws = LastDraw.Draws;
        FramesDrawn++;
    }
}
