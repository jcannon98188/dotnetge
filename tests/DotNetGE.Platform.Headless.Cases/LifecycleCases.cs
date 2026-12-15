using System;
using System.Linq;
using DotNetGE.Hosting;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Platform.Headless.Cases;

/// <summary>The lifecycle contract of ADRs 0016 and 0033 on the headless layer: one final Suspending Frame, no Frames while suspended, a Resumed event, a zero-size Surface.</summary>
public static class LifecycleCases
{
    private static readonly TimeSpan Frame = TimeSpan.FromMilliseconds(20);

    [Case]
    public static void Suspend_runs_one_final_Frame_with_the_Suspending_lifecycle_at_the_current_time()
    {
        using var recorder = new Recorder();
        var layer = new HeadlessPlatformLayer();
        layer.Run(recorder.Game);
        layer.Step(Frame);

        layer.Suspend();

        Assert.Equal(2, recorder.Frames.Count);
        Assert.Equal(LifecycleState.Active, recorder.Frames[0].Lifecycle);
        Assert.Equal(LifecycleState.Suspending, recorder.Frames[1].Lifecycle);
        Assert.Equal(Frame, recorder.Frames[1].Timestamp);
        Assert.True(layer.IsSuspended, "suspended once the final Frame has run");
        Assert.Equal(2L, layer.FrameCount);
    }

    [Case]
    public static void No_Frame_runs_while_suspended_but_the_clock_keeps_moving()
    {
        using var recorder = new Recorder();
        var layer = new HeadlessPlatformLayer();
        layer.Run(recorder.Game);
        layer.Suspend();

        var ran = layer.Step(Frame);
        ran |= layer.Step(Frame);

        Assert.False(ran, "no Frame while suspended");
        Assert.Equal(1, recorder.Frames.Count);
        Assert.Equal(Frame + Frame, layer.Clock);
    }

    [Case]
    public static void Resume_delivers_a_Resumed_event_in_the_first_Frame_and_Frames_carry_on_Active()
    {
        using var recorder = new Recorder();
        var layer = new HeadlessPlatformLayer();
        layer.Run(recorder.Game);
        layer.Suspend();
        layer.Step(Frame);

        layer.Resume();
        Assert.False(layer.IsSuspended, "resumed");
        Assert.True(layer.Step(Frame), "Frames flow again");
        layer.Step(Frame);

        Assert.Equal(3, recorder.Frames.Count);
        Assert.Equal(LifecycleState.Active, recorder.Frames[1].Lifecycle);
        Assert.True(recorder.Frames[1].Has(InputEventKind.Resumed), "the first Frame after the resume carries Resumed");
        Assert.False(recorder.Frames[2].Has(InputEventKind.Resumed), "and only that Frame");
        Assert.Equal(Frame + Frame, recorder.Frames[1].Timestamp);
    }

    [Case]
    public static void Suspend_and_Resume_are_idempotent_and_need_a_Game()
    {
        var layer = new HeadlessPlatformLayer();
        Assert.Throws<InvalidOperationException>(() => layer.Suspend());

        using var recorder = new Recorder();
        layer.Run(recorder.Game);
        layer.Resume();
        Assert.False(layer.IsSuspended, "resuming a running layer does nothing");
        layer.Step(Frame);
        Assert.False(recorder.Frames.Any(f => f.Has(InputEventKind.Resumed)), "no Resumed event without a suspension");

        layer.Suspend();
        layer.Suspend();
        Assert.Equal(2, recorder.Frames.Count);
    }

    [Case]
    public static void A_zero_size_Surface_reaches_the_Game_with_a_new_generation_and_Frames_continue()
    {
        using var recorder = new Recorder();
        var layer = new HeadlessPlatformLayer();
        layer.Run(recorder.Game);
        layer.Step(Frame);

        layer.Resize(0, 0);
        layer.Step(Frame);
        layer.Resize(640, 480);
        layer.Step(Frame);

        Assert.Equal(3, recorder.Frames.Count);
        Assert.Equal(0, recorder.Frames[1].Surface.Width);
        Assert.Equal(0, recorder.Frames[1].Surface.Height);
        Assert.True(recorder.Frames[1].Surface.Generation > recorder.Frames[0].Surface.Generation, "zero size is a new generation");
        Assert.Equal(640, recorder.Frames[2].Surface.Width);
        Assert.True(recorder.Frames[2].Surface.Generation > recorder.Frames[1].Surface.Generation, "restoring is a new generation");
    }

    [Case]
    public static void A_negative_Surface_size_is_refused()
    {
        var layer = new HeadlessPlatformLayer();

        Assert.Throws<ArgumentOutOfRangeException>(() => layer.Resize(-1, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => layer.Resize(10, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => layer.Resize(10, 10, 0f));
    }
}
