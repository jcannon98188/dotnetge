using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Hosting;
using DotNetGE.Systems;

namespace DotNetGE.Conformance.Platform;

/// <summary>What one Frame looked like to the Game: the Frame Request and the Input Batch's events (with the bytes of read results copied out).</summary>
internal sealed class FrameRecord
{
    public FrameRecord(FrameRequest request, InputEvent[] events, byte[][] data)
    {
        Timestamp = request.Timestamp;
        Lifecycle = request.Lifecycle;
        Surface = request.Surface;
        Events = events;
        Data = data;
    }

    public TimeSpan Timestamp { get; }

    public LifecycleState Lifecycle { get; }

    public SurfaceDescription Surface { get; }

    public InputEvent[] Events { get; }

    public byte[][] Data { get; }

    public bool Has(InputEventKind kind) => Events.Any(e => e.Kind == kind);

    public IEnumerable<InputEvent> Of(InputEventKind kind) => Events.Where(e => e.Kind == kind);
}

/// <summary>
/// The Game the Cases hand a layer: one System in the Input Phase records every Frame the layer delivers, and an optional action runs in that
/// Frame to issue Platform Commands, so a Case sees exactly what a real Game would.
/// </summary>
internal sealed class Observer : IDisposable
{
    public Observer(Action<PlatformService, int>? onFrame = null)
    {
        PlatformService? platform = null;
        Game = new Game(
        [
            new SystemDescriptor("Conformance.Observer", Phase.Input, (_, _) =>
            {
                var batch = platform!.Input;
                var events = batch.Events.ToArray();
                var data = events.Select(e => e.Kind == InputEventKind.StorageReadCompleted ? batch.DataOf(e).ToArray() : []).ToArray();
                Frames.Add(new FrameRecord(platform.Request, events, data));
                onFrame?.Invoke(platform, Frames.Count - 1);
            }),
        ]);
        platform = Game.Services.Get<PlatformService>();
    }

    public Game Game { get; }

    public List<FrameRecord> Frames { get; } = [];

    public void Dispose() => Game.Dispose();
}
