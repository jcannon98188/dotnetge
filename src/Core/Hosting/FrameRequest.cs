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

    /// <summary>The OS window the Surface is, which the Graphics Service makes a swapchain from. <see cref="SurfaceWindow.IsNone"/> for a layer with no window (the headless layer, a layer that has not made its window yet).</summary>
    public SurfaceWindow Window { get; private init; }

    /// <summary>The same Surface description with <paramref name="window"/> as its OS window. A desktop layer fills it in; the Game never reads it, only the Graphics Service does.</summary>
    public SurfaceDescription WithWindow(SurfaceWindow window) => this with { Window = window };
}

/// <summary>The window system a <see cref="SurfaceWindow"/> belongs to. Append-only.</summary>
[UnstableApi]
public enum SurfaceWindowKind
{
    /// <summary>No window.</summary>
    None = 0,

    /// <summary>A Win32 window: <see cref="SurfaceWindow.Display"/> is the <c>HINSTANCE</c> and <see cref="SurfaceWindow.Handle"/> the <c>HWND</c>.</summary>
    Win32 = 1,

    /// <summary>An X11 window: <see cref="SurfaceWindow.Display"/> is the <c>Display*</c> and <see cref="SurfaceWindow.Handle"/> the <c>Window</c> id.</summary>
    Xlib = 2,

    /// <summary>A Wayland surface: <see cref="SurfaceWindow.Display"/> is the <c>wl_display*</c> and <see cref="SurfaceWindow.Handle"/> the <c>wl_surface*</c>.</summary>
    Wayland = 3,

    /// <summary>A browser canvas (ADR 0021): <see cref="SurfaceWindow.Handle"/> is 1, the page's one canvas, and <see cref="SurfaceWindow.Display"/> is 0; the browser Platform Layer's page half owns the canvas and its executor configures it.</summary>
    Canvas = 4,
}

/// <summary>
/// The OS handles of the window a Platform Layer shows, as plain values so the Core needs no graphics types (ADR 0016). The Platform Layer owns the window; this is a
/// borrowed description of it, valid until the layer reports a new Surface generation.
/// </summary>
/// <param name="Kind">The window system.</param>
/// <param name="Display">The display or instance handle of the window system.</param>
/// <param name="Handle">The window handle.</param>
[UnstableApi]
public readonly record struct SurfaceWindow(SurfaceWindowKind Kind, nint Display, nint Handle)
{
    /// <summary>True when there is no window.</summary>
    public bool IsNone => Kind == SurfaceWindowKind.None || Handle == 0;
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
