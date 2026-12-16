using System;
using System.Collections.Generic;

namespace DotNetGE.Hosting;

/// <summary>
/// The Platform Layer SPI (ADR 0016): a layer owns the loop and talks to the <see cref="Game"/> only in data, handing it a Frame Request and an
/// Input Batch per Frame and applying the Platform Commands it records. The launcher constructs the layer and the Game and calls
/// <see cref="Run"/>. The interface is public so layers can live out of tree, and unstable: it carries one <see cref="InterfaceVersion"/>
/// that is checked at start-up.
/// </summary>
[UnstableApi]
public interface IPlatformLayer
{
    /// <summary>The version of this SPI the layer was written against; <see cref="PlatformInterface.Version"/> is the one this build of the engine speaks.</summary>
    int InterfaceVersion { get; }

    /// <summary>The static description of the layer.</summary>
    PlatformInfo Info { get; }

    /// <summary>
    /// Starts driving <paramref name="game"/>. It need not block and need not return: a desktop layer loops here until the Game quits, a browser or
    /// mobile layer returns at once and calls <see cref="Game.Frame"/> from the host's own callbacks, and the headless layer returns at once and
    /// is stepped by the caller. The Game thread is whichever thread calls <see cref="Game.Frame"/>.
    /// </summary>
    void Run(Game game);
}

/// <summary>The constants of the Platform Layer SPI.</summary>
[UnstableApi]
public static class PlatformInterface
{
    /// <summary>The Interface Version of the Platform Layer SPI, bumped on every breaking change to it.</summary>
    public const int Version = 1;
}

/// <summary>The static description of a Platform Layer that the Game reads at start-up. Append-only: capability flags are added by later tickets.</summary>
[UnstableApi]
public sealed class PlatformInfo
{
    /// <summary>Creates a description.</summary>
    public PlatformInfo(string name, PlatformKind kind)
    {
        Name = name;
        Kind = kind;
        PreferredLocales = Array.Empty<string>();
    }

    /// <summary>
    /// The user's preferred locales as BCP 47 tags, most preferred first (ADR 0024). The Game matches them against its supported locales at start-up; a layer that
    /// cannot tell leaves the list empty, and the Game then uses its default locale. A change of the platform's language arrives as an
    /// <see cref="InputEventKind.LocaleChanged"/> event.
    /// </summary>
    public IReadOnlyList<string> PreferredLocales { get; init; }

    /// <summary>
    /// True when the layer can play audio: it implements <see cref="IAudioSinkProvider"/> (a real device behind an Audio Sink) or the Audio package has a Backend for
    /// it (the browser). Append-only (ADR 0025); a layer that leaves it false plays silently.
    /// </summary>
    public bool AudioOutput { get; init; }

    /// <summary>The layer's name, for logs and diagnostics.</summary>
    public string Name { get; }

    /// <summary>The kind of layer.</summary>
    public PlatformKind Kind { get; }
}

/// <summary>The kinds of Platform Layer.</summary>
[UnstableApi]
public enum PlatformKind
{
    /// <summary>The managed reference layer with a virtual clock and no window.</summary>
    Headless = 0,

    /// <summary>A desktop window.</summary>
    Desktop = 1,

    /// <summary>A browser page.</summary>
    Browser = 2,

    /// <summary>Anything else, such as an out-of-tree layer.</summary>
    Other = 3,
}
