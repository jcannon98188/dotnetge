using System;
using System.Collections.Generic;
using DotNetGE.Hosting;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Platform.Headless.Cases;

/// <summary>A headless Game run Frame by Frame on the virtual clock (ADRs 0001, 0016).</summary>
public static class FrameCases
{
    private static readonly TimeSpan Twenty = TimeSpan.FromMilliseconds(20);

    [Case]
    public static void A_headless_Game_runs_N_Frames_deterministically_on_the_virtual_clock()
    {
        // 60 Hz fixed rate, 20 ms Frames: 1.2 Fixed Updates per Frame. The first Frame has no elapsed time (the Game has no earlier timestamp),
        // so it runs Startup and no Fixed Update. After that the whole-step count follows the running total: 1.2, 2.4, 3.6, 4.8, 6.0, 7.2, 8.4, 9.6, 10.8.
        int[] fixedPerFrame = [0, 1, 1, 1, 1, 2, 1, 1, 1, 1];

        var first = RunFrames(Twenty, fixedPerFrame.Length);
        var second = RunFrames(Twenty, fixedPerFrame.Length);

        Assert.SequenceEqual(Expected(fixedPerFrame), first);
        Assert.SequenceEqual(first, second, "the same Frame Requests give the same Frames");
    }

    private static List<string> RunFrames(TimeSpan delta, int count)
    {
        using var probe = new Probe();
        var frames = new List<string>();
        for (var i = 0; i < count; i++)
        {
            probe.Layer.Step(delta);
            frames.Add(probe.Take());
        }

        return frames;
    }

    /// <summary>The Phases of each Frame written out from the expected Fixed Update counts: Startup only in the first Frame, Input once, the Fixed Updates, then Update and Render.</summary>
    private static List<string> Expected(int[] fixedPerFrame)
    {
        var frames = new List<string>();
        for (var i = 0; i < fixedPerFrame.Length; i++)
        {
            var tokens = new List<string>();
            if (i == 0)
            {
                tokens.Add("S");
            }

            tokens.Add("I");
            for (var n = 0; n < fixedPerFrame[i]; n++)
            {
                tokens.Add("F");
            }

            tokens.Add("U");
            tokens.Add("R");
            frames.Add(string.Join(' ', tokens));
        }

        return frames;
    }
}
