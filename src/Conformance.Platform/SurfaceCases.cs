using System.Linq;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Conformance.Platform;

/// <summary>The Surface contract of ADR 0016: a zero-size Surface is reported, not hidden, and the generation says when to recreate.</summary>
public static class SurfaceCases
{
    [Case(PlatformCapabilities.Core)]
    public static void A_zero_size_Surface_reaches_the_Game_with_a_new_generation_and_Frames_continue()
    {
        using var session = new Session();
        session.Harness.SetSurface(640, 480);
        session.Pump(1);
        var sized = session.Frames[^1].Surface;

        session.Harness.SetSurface(0, 0);
        var delivered = session.Pump(2);

        Assert.Equal(2, delivered);
        var zero = session.Frames[^1].Surface;
        Assert.Equal(0, zero.Width);
        Assert.Equal(0, zero.Height);
        Assert.NotEqual(sized.Generation, zero.Generation);
    }

    [Case(PlatformCapabilities.Core)]
    public static void Restoring_the_Surface_after_a_zero_size_is_a_new_generation_again()
    {
        using var session = new Session();
        session.Harness.SetSurface(0, 0);
        session.Pump(1);
        var zero = session.Frames[^1].Surface;

        session.Harness.SetSurface(800, 600);
        session.Pump(1);

        var restored = session.Frames[^1].Surface;
        Assert.Equal(800, restored.Width);
        Assert.Equal(600, restored.Height);
        Assert.NotEqual(zero.Generation, restored.Generation);
    }

    [Case(PlatformCapabilities.Core)]
    public static void The_Surface_generation_holds_still_while_the_Surface_does()
    {
        using var session = new Session();
        session.Harness.SetSurface(320, 200);
        session.Pump(4);

        var generations = session.Frames.Select(f => f.Surface.Generation).Distinct().ToArray();

        Assert.Equal(1, generations.Length);
        Assert.True(session.Frames.All(f => f.Surface.Width == 320 && f.Surface.Height == 200), "the size does not drift");
    }
}
