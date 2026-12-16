namespace DotNetGE.Platform.Desktop;

/// <summary>How the desktop Platform Layer opens its window and where it keeps things. Every property has a default; tests set the ones they need.</summary>
[UnstableApi]
public sealed class DesktopOptions
{
    /// <summary>The window title. A Game changes it later with the set-window-title Platform Command.</summary>
    public string Title { get; init; } = "DotNetGE";

    /// <summary>The width of the window when it opens, in SDL window coordinates.</summary>
    public int InitialWidth { get; init; } = 1280;

    /// <summary>The height of the window when it opens, in SDL window coordinates.</summary>
    public int InitialHeight { get; init; } = 720;

    /// <summary>
    /// The SDL video driver to use (<c>windows</c>, <c>x11</c>, <c>wayland</c>, <c>dummy</c>, ...), or null to let SDL choose. The first layer of a
    /// process decides: SDL initialises its video subsystem once and shares it between layers.
    /// </summary>
    public string? VideoDriver { get; init; }

    /// <summary>
    /// The SDL audio driver to use (<c>wasapi</c>, <c>pulseaudio</c>, <c>dummy</c>, ...), or null to let SDL choose. <c>dummy</c> plays in real time into nowhere, which is
    /// how CI runs without a sound card. The first audio output of a process decides: SDL initialises its audio subsystem once and shares it between layers.
    /// </summary>
    public string? AudioDriver { get; init; }

    /// <summary>The directory the two Storage Areas live under, or null for the per-user application data directory SDL names for <see cref="Organization"/> and <see cref="Application"/>.</summary>
    public string? StorageRoot { get; init; }

    /// <summary>The full path of the SDL3 library to load, or null to search next to the application, then in <c>runtimes/&lt;rid&gt;/native/</c>, then the system.</summary>
    public string? LibraryPath { get; init; }

    /// <summary>The organisation part of the per-user data directory's name.</summary>
    public string Organization { get; init; } = "DotNetGE";

    /// <summary>The application part of the per-user data directory's name.</summary>
    public string Application { get; init; } = "Game";

    /// <summary>The most Frames per second <see cref="DesktopPlatformLayer.Run"/> starts, so a Game without a presentation to wait for does not spin; zero means no limit.</summary>
    public int MaxFrameRate { get; init; } = 60;

    /// <summary>Whether the user may resize the window.</summary>
    public bool Resizable { get; init; } = true;

    /// <summary>Whether the window opens hidden, for tests and tools that need the native window but no one watching it.</summary>
    public bool Hidden { get; init; }
}
