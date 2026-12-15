using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Hosting;
using DotNetGE.Systems;

namespace DotNetGE.Platform.Desktop.Tests;

/// <summary>What one Frame looked like to the Game: the Frame Request and the Input Batch's events, with the text and read bytes copied out.</summary>
internal sealed class RecordedFrame
{
    public RecordedFrame(FrameRequest request, InputBatch batch)
    {
        Request = request;
        Events = batch.Events.ToArray();
        Texts = Events.Select(e => e.Kind == InputEventKind.Text ? batch.TextOf(in e).ToString() : string.Empty).ToArray();
        Data = Events.Select(e => e.Kind == InputEventKind.StorageReadCompleted ? batch.DataOf(in e).ToArray() : []).ToArray();
    }

    public FrameRequest Request { get; }

    public InputEvent[] Events { get; }

    public string[] Texts { get; }

    public byte[][] Data { get; }

    public SurfaceDescription Surface => Request.Surface;

    public IEnumerable<InputEvent> Of(InputEventKind kind) => Events.Where(e => e.Kind == kind);
}

/// <summary>A Game with one System that records every Frame the layer delivers and may issue Platform Commands from inside the Frame, as a real Game does.</summary>
internal sealed class RecordingGame : IDisposable
{
    public RecordingGame(Action<PlatformService, int>? onFrame = null)
    {
        PlatformService? platform = null;
        Game = new Game(
        [
            new SystemDescriptor("Desktop.Tests.Recorder", Phase.Input, (_, _) =>
            {
                Frames.Add(new RecordedFrame(platform!.Request, platform.Input));
                onFrame?.Invoke(platform, Frames.Count - 1);
            }),
        ]);
        platform = Game.Services.Get<PlatformService>();
    }

    public Game Game { get; }

    public List<RecordedFrame> Frames { get; } = [];

    public void Dispose() => Game.Dispose();
}
