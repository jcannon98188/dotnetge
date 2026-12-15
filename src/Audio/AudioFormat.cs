using System;
using System.Runtime.CompilerServices;

namespace DotNetGE.Audio;

/// <summary>
/// The constants of the internal mix format (ADR 0025): float samples at 48 kHz, mixed in blocks of a fixed length, over at most eight output channels.
/// Every Audio Backend mixes in this format and negotiates the real device rate and layout on its own side.
/// </summary>
[UnstableApi]
public static class AudioFormat
{
    /// <summary>The internal mix rate in Hz.</summary>
    public const int MixRate = 48000;

    /// <summary>The number of frames in one mix block: the unit a gain change is smoothed across, and the unit a mix clock advances in.</summary>
    public const int MixBlockFrames = 256;

    /// <summary>The most output channels any layout has (7.1).</summary>
    public const int MaxChannels = 8;

    /// <summary>The speed of sound in metres per second, used by the optional Doppler shift.</summary>
    public const float SpeedOfSound = 343f;

    /// <summary>The number of channels of <paramref name="layout"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The layout is not a defined one.</exception>
    public static int ChannelCount(AudioLayout layout) =>
        layout switch
        {
            AudioLayout.Mono => 1,
            AudioLayout.Stereo => 2,
            AudioLayout.Surround51 => 6,
            AudioLayout.Surround71 => 8,
            _ => throw new ArgumentOutOfRangeException(nameof(layout), layout, "Not a defined audio layout."),
        };

    /// <summary>
    /// The mix-clock frame that the layer-clock time <paramref name="ticks"/> (<see cref="TimeSpan.Ticks"/>) falls on, rounded to the nearest frame. The
    /// arithmetic is integral, so every host computes the same frame.
    /// </summary>
    public static long FramesFromTicks(long ticks) => ((ticks * MixRate) + (TimeSpan.TicksPerSecond / 2)) / TimeSpan.TicksPerSecond;
}

/// <summary>The speaker layouts an Audio Backend can mix to (ADR 0025). The value is the channel count.</summary>
[UnstableApi]
public enum AudioLayout
{
    /// <summary>One channel.</summary>
    Mono = 1,

    /// <summary>Front left, front right.</summary>
    Stereo = 2,

    /// <summary>Front left, front right, centre, low-frequency effects, side left, side right.</summary>
    Surround51 = 6,

    /// <summary>Front left, front right, centre, low-frequency effects, back left, back right, side left, side right.</summary>
    Surround71 = 8,
}

/// <summary>One gain per output channel, in the channel order of the <see cref="AudioLayout"/> (eight slots; the ones past the layout's channel count are ignored).</summary>
[UnstableApi]
[InlineArray(AudioFormat.MaxChannels)]
public struct AudioGains
{
    private float _element;
}
