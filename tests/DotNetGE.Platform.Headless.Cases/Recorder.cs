using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Hosting;
using DotNetGE.Systems;

namespace DotNetGE.Platform.Headless.Cases;

/// <summary>What one Frame looked like to the Game: the Frame Request and the events of the Input Batch (with their byte payloads copied out).</summary>
internal sealed record FrameRecord(TimeSpan Timestamp, LifecycleState Lifecycle, SurfaceDescription Surface, IReadOnlyList<InputEvent> Events, IReadOnlyList<byte[]> Data)
{
    public bool Has(InputEventKind kind) => Events.Any(e => e.Kind == kind);

    public IEnumerable<InputEvent> Of(InputEventKind kind) => Events.Where(e => e.Kind == kind);
}

/// <summary>A Game whose Input-phase System records every Frame it is given, and optionally runs an action in that Frame (to issue Platform Commands, say).</summary>
internal sealed class Recorder : IDisposable
{
    public Recorder(Action<PlatformService, int>? onFrame = null)
    {
        PlatformService? platform = null;
        Game = new Game(
        [
            new SystemDescriptor("Recorder.Input", Phase.Input, (_, _) =>
            {
                var batch = platform!.Input;
                var events = batch.Events.ToArray();
                var data = events.Select(e => e.Kind == InputEventKind.StorageReadCompleted ? batch.DataOf(e).ToArray() : []).ToArray();
                Frames.Add(new FrameRecord(platform.Request.Timestamp, platform.Request.Lifecycle, platform.Request.Surface, events, data));
                onFrame?.Invoke(platform, Frames.Count - 1);
            }),
        ]);
        platform = Game.Services.Get<PlatformService>();
    }

    public Game Game { get; }

    public List<FrameRecord> Frames { get; } = [];

    public void Dispose() => Game.Dispose();
}
