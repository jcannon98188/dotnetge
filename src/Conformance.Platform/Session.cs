using System;
using System.Linq;
using DotNetGE.Hosting;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Conformance.Platform;

/// <summary>One Case's view of the layer under test: a fresh harness with the recording Game already handed to the layer.</summary>
internal sealed class Session : IDisposable
{
    /// <summary>How many Frames a Case lets a layer take to deliver something it is allowed to deliver late (a Storage completion).</summary>
    private const int Patience = 30;

    private readonly Observer _observer;

    public Session(Action<PlatformService, int>? onFrame = null)
    {
        Harness = PlatformConformance.NewHarness();
        _observer = new Observer(onFrame);
        Harness.Layer.Run(_observer.Game);
    }

    public IPlatformLayerHarness Harness { get; }

    public System.Collections.Generic.List<FrameRecord> Frames => _observer.Frames;

    /// <summary>Lets the layer deliver up to <paramref name="frames"/> more Frames and returns how many arrived.</summary>
    public int Pump(int frames) => Harness.Pump(frames);

    /// <summary>Pumps one Frame at a time until a Frame satisfies <paramref name="found"/> (searching only Frames after <paramref name="after"/>), or the layer has had its patience.</summary>
    public FrameRecord? PumpUntil(Func<FrameRecord, bool> found, int after)
    {
        for (var i = 0; i < Patience; i++)
        {
            for (var f = after + 1; f < Frames.Count; f++)
            {
                if (found(Frames[f]))
                {
                    return Frames[f];
                }
            }

            after = Math.Max(after, Frames.Count - 1);
            if (Pump(1) == 0)
            {
                break;
            }
        }

        return Frames.Skip(after + 1).FirstOrDefault(found);
    }

    public void Dispose()
    {
        _observer.Dispose();
        Harness.Dispose();
    }
}
