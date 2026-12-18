using System;
using System.Collections.Generic;
using System.Diagnostics;
using DotNetGE.Graphics;
using DotNetGE.Hosting;
using DotNetGE.Systems;

namespace Stress2D.Presentation;

/// <summary>
/// What a Launcher with a screen adds to the stress demo (ADR 0008, ADR 0044), the same on every Backend: the baked art, the Particles and the <see cref="StressPresenter"/> over the Graphics Service the Launcher made,
/// the <see cref="FrameBudget"/> that times every frame against the budget and the counter's text, and one Render System that draws the Game's picture into the Service's backbuffer every Frame the Service has one (a
/// Frame with no surface, a minimised window, draws nothing and the Game runs on). Usage: make the Screen, give <see cref="Systems"/> to <see cref="StressOptions.ExtraSystems"/>, make the host, add the Graphics Service to the
/// Game's Services (so the Game's Frames begin and end the presentation), and <see cref="Attach"/> the host.
/// </summary>
/// <remarks>
/// A frame's time is the time from one pass of the Render System to the next, which is everything the loop does between them: the Fixed Updates, the sprite batcher, the encoder, the submission and, when the Service
/// presents to a window, the wait for the display. A windowed run therefore reads the display's refresh period however light the load, which is what <paramref name="tolerance"/> is for.
/// </remarks>
public sealed class StressScreen : IDisposable
{
    /// <summary>The name of the Render System that draws the picture.</summary>
    public const string DrawSystemName = "Stress2D.Present";

    private readonly GraphicsService _graphics;
    private readonly StressContent _content;
    private readonly StressEffects _effects;
    private readonly StressPresenter _presenter;
    private readonly StressReadout _readout = new();
    private readonly DrawList _list = new();
    private readonly double _tolerance;
    private readonly Func<long> _timestamp;
    private readonly double _msPerTick;
    private StressHost? _host;
    private FrameBudget? _meter;
    private TimeService? _time;
    private long _last;
    private long _frame;
    private bool _disposed;

    /// <summary>Bakes the art onto the Service's Device and makes the Presenter for its backbuffer.</summary>
    /// <param name="graphics">The Graphics Service the Game's Frames will present through.</param>
    /// <param name="tolerance">How far over the budget a step's median may be and still hold, as a fraction; 0 for a run that is not paced by a display.</param>
    /// <param name="timestamp">The clock a frame's time is read from, in ticks of <paramref name="ticksPerSecond"/>; null for <see cref="Stopwatch.GetTimestamp"/>.</param>
    /// <param name="ticksPerSecond">The ticks in a second of <paramref name="timestamp"/>; ignored for the default clock.</param>
    public StressScreen(GraphicsService graphics, double tolerance = 0.0, Func<long>? timestamp = null, long ticksPerSecond = 1_000_000_000)
    {
        ArgumentNullException.ThrowIfNull(graphics);
        _graphics = graphics;
        _tolerance = tolerance;
        _timestamp = timestamp ?? Stopwatch.GetTimestamp;
        _msPerTick = 1000.0 / (timestamp is null ? Stopwatch.Frequency : ticksPerSecond);
        var encodes = StressColors.Encodes(graphics.BackbufferFormat);
        _content = StressContent.Load(graphics.Device, preEncode: !encodes);
        _effects = new StressEffects(encodedColors: !encodes);
        _presenter = new StressPresenter(graphics.Device, graphics.BackbufferFormat, _content, _effects);
        Systems =
        [
            new SystemDescriptor(DrawSystemName, Phase.Render, (_, _) => Draw(), isExclusive: true),
        ];
    }

    /// <summary>The Systems to give <see cref="StressOptions.ExtraSystems"/>.</summary>
    public IReadOnlyList<SystemDescriptor> Systems { get; }

    /// <summary>The Particles of the session.</summary>
    public StressEffects Effects => _effects;

    /// <summary>The frame times by step. Null until <see cref="Attach"/>.</summary>
    public FrameBudget? Meter => _meter;

    /// <summary>The counter's text as of the last frame.</summary>
    public StressReadout Readout => _readout;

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
        _meter = new FrameBudget(host.Steps.Count, StressLadder.Target.BudgetMs, _tolerance);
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
        if (_host is not { } host || _meter is not { } meter || _time is not { } time || _disposed)
        {
            return;
        }

        if (!_graphics.HasBackbuffer)
        {
            return;
        }

        var now = _timestamp();
        var counts = host.Counts();
        if (_last != 0)
        {
            meter.Observe(counts.Step, counts.Settled && !counts.Finished, (now - _last) * _msPerTick);
        }

        _last = now;
        _readout.Update(counts, meter, host.Steps, StressLadder.Target);
        _effects.Run(counts.Particles / StressLadder.ParticlesPerEmitter);
        _effects.Advance(Math.Clamp(time.Delta.TotalSeconds, 0.0, 0.1), _frame++);
        host.Fill(_list);
        var encoder = _graphics.CreateCommandEncoder("stress 2d");
        LastDraw = _presenter.Record(encoder, _graphics.Backbuffer, _graphics.BackbufferWidth, _graphics.BackbufferHeight, _list, _readout);
        encoder.Finish();
        FramesDrawn++;
    }
}
