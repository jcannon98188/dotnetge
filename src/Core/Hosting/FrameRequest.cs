using System;

namespace DotNetGE.Hosting;

/// <summary>
/// What a Platform Layer hands the Game with each Frame (ADR 0016): a timestamp from the layer's own clock, the current Surface description and
/// the lifecycle state. Together with the <see cref="InputBatch"/> it is everything the platform tells the Game; the Game never reads a clock.
/// Append-only: new fields are added at the end and a Game ignores what it does not know.
/// </summary>
[UnstableApi]
public readonly struct FrameRequest
{
    /// <summary>Creates a Frame Request.</summary>
    public FrameRequest(TimeSpan timestamp, SurfaceDescription surface, LifecycleState lifecycle = LifecycleState.Active)
    {
        Timestamp = timestamp;
        Surface = surface;
        Lifecycle = lifecycle;
    }

    /// <summary>A monotonic timestamp from the Platform Layer's own clock. Only differences between timestamps mean anything.</summary>
    public TimeSpan Timestamp { get; }

    /// <summary>The Surface as it is for this Frame.</summary>
    public SurfaceDescription Surface { get; }

    /// <summary>The lifecycle state of the application.</summary>
    public LifecycleState Lifecycle { get; }
}

/// <summary>The lifecycle state a Frame Request reports.</summary>
[UnstableApi]
public enum LifecycleState
{
    /// <summary>The application is in the foreground and running normally.</summary>
    Active = 0,

    /// <summary>The application keeps running but its Surface is not visible (a minimised desktop window).</summary>
    Hidden = 1,

    /// <summary>The final Frame before the OS may freeze or end the process: save now. The layer then withholds Frames until the application is resumed.</summary>
    Suspending = 2,
}

/// <summary>
/// The Surface a Game draws into as a plain value, created without regard to the Backend (ADR 0016). The Graphics Service compares
/// <see cref="Generation"/> to know when to recreate its swapchain. Append-only: native handles, orientation, refresh rate and safe-area insets
/// are added by later tickets.
/// </summary>
[UnstableApi]
public readonly struct SurfaceDescription
{
    /// <summary>Creates a Surface description.</summary>
    /// <param name="width">The width in physical pixels.</param>
    /// <param name="height">The height in physical pixels.</param>
    /// <param name="displayScale">Physical pixels per logical pixel.</param>
    /// <param name="generation">Changes whenever the Surface must be recreated.</param>
    public SurfaceDescription(int width, int height, float displayScale = 1f, uint generation = 0)
    {
        Width = width;
        Height = height;
        DisplayScale = displayScale;
        Generation = generation;
    }

    /// <summary>Creates a Surface description that also says how the display is turned and how dense it is (ADR 0033).</summary>
    /// <param name="width">The width in physical pixels, already in the display's current rotation.</param>
    /// <param name="height">The height in physical pixels.</param>
    /// <param name="displayScale">Physical pixels per logical pixel.</param>
    /// <param name="generation">Changes whenever the Surface must be recreated.</param>
    /// <param name="orientation">The current display rotation.</param>
    /// <param name="physicalDpi">Physical pixels per inch of the display, or zero when the platform does not know.</param>
    public SurfaceDescription(int width, int height, float displayScale, uint generation, SurfaceOrientation orientation, float physicalDpi)
        : this(width, height, displayScale, generation)
    {
        Orientation = orientation;
        PhysicalDpi = physicalDpi;
    }

    /// <summary>The current display rotation. The Surface size is already post-rotation. <see cref="SurfaceOrientation.Unknown"/> when the platform does not say.</summary>
    public SurfaceOrientation Orientation { get; }

    /// <summary>Physical pixels per inch of the display (ADR 0033), from which Gesture thresholds derive; zero when the platform does not know. A desktop layer may only be able to approximate it.</summary>
    public float PhysicalDpi { get; }

    /// <summary>The width in physical pixels; zero when the Surface has no area (a minimised window).</summary>
    public int Width { get; }

    /// <summary>The height in physical pixels.</summary>
    public int Height { get; }

    /// <summary>Physical pixels per logical pixel.</summary>
    public float DisplayScale { get; }

    /// <summary>Changes whenever the Surface must be recreated.</summary>
    public uint Generation { get; }
}

/// <summary>The rotation of the display a Surface is on (ADR 0033). The values match SDL3's <c>SDL_DisplayOrientation</c>.</summary>
[UnstableApi]
public enum SurfaceOrientation
{
    /// <summary>The platform does not say (the default).</summary>
    Unknown = 0,

    /// <summary>Wider than tall, in the display's natural position.</summary>
    Landscape = 1,

    /// <summary>Wider than tall, turned half a turn.</summary>
    LandscapeFlipped = 2,

    /// <summary>Taller than wide, in the display's natural position.</summary>
    Portrait = 3,

    /// <summary>Taller than wide, turned half a turn.</summary>
    PortraitFlipped = 4,
}
