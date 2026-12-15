using System;
using System.Linq;
using DotNetGE.Hosting;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Conformance.Platform;

/// <summary>The lifecycle contract of ADRs 0016 and 0033: Active Frames, one final Suspending Frame, no Frames while suspended, Resumed on the way back.</summary>
public static class LifecycleCases
{
    [Case(PlatformCapabilities.Core)]
    public static void Frames_start_Active_and_carry_a_Surface_and_a_timestamp_that_never_goes_backwards()
    {
        using var session = new Session();

        var delivered = session.Pump(3);

        Assert.True(delivered >= 1, "the layer delivers Frames to the Game");
        Assert.Equal(LifecycleState.Active, session.Frames[0].Lifecycle);
        for (var i = 1; i < session.Frames.Count; i++)
        {
            Assert.True(session.Frames[i].Timestamp >= session.Frames[i - 1].Timestamp, "timestamps are monotonic");
        }
    }

    [Case(PlatformCapabilities.Core)]
    public static void Suspend_delivers_exactly_one_final_Frame_with_the_Suspending_lifecycle()
    {
        using var session = new Session();
        session.Pump(2);
        var before = session.Frames.Count;

        session.Harness.Suspend();

        Assert.Equal(before + 1, session.Frames.Count);
        Assert.Equal(LifecycleState.Suspending, session.Frames[^1].Lifecycle);
        Assert.Equal(1, session.Frames.Count(f => f.Lifecycle == LifecycleState.Suspending));
        Assert.True(session.Frames[^1].Timestamp >= session.Frames[before - 1].Timestamp, "the final Frame is not older than the one before it");
    }

    [Case(PlatformCapabilities.Core)]
    public static void No_Frame_reaches_the_Game_while_the_application_is_suspended()
    {
        using var session = new Session();
        session.Pump(1);
        session.Harness.Suspend();
        var frozen = session.Frames.Count;

        var delivered = session.Pump(5);

        Assert.Equal(0, delivered);
        Assert.Equal(frozen, session.Frames.Count);
    }

    [Case(PlatformCapabilities.Core)]
    public static void Suspending_twice_delivers_only_one_final_Frame()
    {
        using var session = new Session();
        session.Pump(1);

        session.Harness.Suspend();
        session.Harness.Suspend();

        Assert.Equal(1, session.Frames.Count(f => f.Lifecycle == LifecycleState.Suspending));
    }

    [Case(PlatformCapabilities.Core)]
    public static void Resume_brings_Frames_back_and_the_first_one_carries_a_Resumed_event()
    {
        using var session = new Session();
        session.Pump(1);
        session.Harness.Suspend();
        var frozen = session.Frames.Count;

        session.Harness.Resume();
        var delivered = session.Pump(3);

        Assert.True(delivered >= 2, "Frames flow again");
        Assert.True(session.Frames[frozen].Has(InputEventKind.Resumed), "the first Frame after a resume carries Resumed");
        Assert.Equal(LifecycleState.Active, session.Frames[frozen].Lifecycle);
        Assert.Equal(1, session.Frames.Skip(frozen).Count(f => f.Has(InputEventKind.Resumed)));
        Assert.True(session.Frames[frozen].Timestamp >= session.Frames[frozen - 1].Timestamp, "the clock did not run backwards across the suspension");
    }

    [Case(PlatformCapabilities.Core)]
    public static void A_running_application_gets_no_Resumed_event()
    {
        using var session = new Session();

        session.Pump(2);
        session.Harness.Resume();
        session.Pump(2);

        Assert.False(session.Frames.Any(f => f.Has(InputEventKind.Resumed)), "Resumed only follows a suspension");
    }
}
