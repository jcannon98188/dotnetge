using System;
using System.Numerics;
using DotNetGE.Assets;
using DotNetGE.Ecs;

namespace DotNetGE.Audio;

/// <summary>Switches on an <see cref="AudioSource"/>.</summary>
[Flags]
[UnstableApi]
public enum AudioSourceFlags : byte
{
    /// <summary>The source is silent. Clearing <see cref="Playing"/> stops its Voice.</summary>
    None = 0,

    /// <summary>The source plays. Setting it starts a Voice once the clip is loaded; a one-shot that finishes stays finished until the flag is cleared and set again.</summary>
    Playing = 1,

    /// <summary>The Voice loops.</summary>
    Loop = 2,

    /// <summary>The Voice is positioned at <see cref="AudioSource.Position"/>: distance attenuation and panning against the Audio Listener apply.</summary>
    Spatial = 4,
}

/// <summary>
/// A Component that plays a clip from an Entity (ADR 0025). The Audio Service reads every Audio Source once per Frame and reconciles one Voice against it: it
/// starts, updates and stops the Voice as the Component changes, and stops it when the Entity goes away. The Voice is cosmetic: it is never in a Snapshot,
/// so a Reload or a rewind does not carry it. Core has no Transform Component yet, so the source carries its own <see cref="Position"/>, which a Game copies from
/// wherever it keeps the Entity's place.
/// </summary>
[Component]
[UnstableApi]
public partial struct AudioSource
{
    /// <summary>The clip to play. The Game loads it through the Asset Service; the Voice starts when it is Ready.</summary>
    public AssetRef<AudioClip> Clip;

    /// <summary>A long sound to stream instead of <see cref="Clip"/> (ADR 0025): when it is not null the Voice plays this Audio Stream and the clip is ignored.</summary>
    public AssetRef<AudioStream> Stream;

    /// <summary>Where the source is, when <see cref="AudioSourceFlags.Spatial"/>.</summary>
    public Vector3 Position;

    /// <summary>The linear gain, 1 for unchanged.</summary>
    public float Gain;

    /// <summary>The playback rate as a multiple of the clip's own, 1 for unchanged.</summary>
    public float Pitch;

    /// <summary>For a non-spatial source: -1 (left) to 1 (right), 0 for centre; a mono clip is panned equal-power and a stereo clip is balanced.</summary>
    public float Pan;

    /// <summary>For a spatial source: the distance up to which the gain is 1.</summary>
    public float MinDistance;

    /// <summary>For a spatial source: the distance beyond which the gain stops falling.</summary>
    public float MaxDistance;

    /// <summary>For a spatial source: how fast the gain falls between the two distances; 1 is the inverse-distance law.</summary>
    public float Rolloff;

    /// <summary>The index of the Bus to play into in the service's <see cref="Mixer"/>; 0 is the master.</summary>
    public int Bus;

    /// <summary>When the service has more Voices than it may play, the lowest priority is stolen first.</summary>
    public int Priority;

    /// <summary>What the source does.</summary>
    public AudioSourceFlags Flags;

    /// <summary>A source that plays <paramref name="clip"/> once, at full gain and rate, centred, into the master Bus, with the default distances.</summary>
    public static AudioSource Create(AssetRef<AudioClip> clip) =>
        new()
        {
            Clip = clip,
            Gain = 1f,
            Pitch = 1f,
            MinDistance = 1f,
            MaxDistance = 50f,
            Rolloff = 1f,
            Flags = AudioSourceFlags.Playing,
        };

    /// <summary>A source that streams <paramref name="stream"/> once, with the same defaults as <see cref="Create(AssetRef{AudioClip})"/>.</summary>
    public static AudioSource Create(AssetRef<AudioStream> stream)
    {
        var source = Create(default(AssetRef<AudioClip>));
        source.Stream = stream;
        return source;
    }
}

/// <summary>
/// The one Audio Listener of a World (ADR 0025): where the Game hears from. If several exist the service uses the first it finds; if none exists it listens from the
/// origin, facing -Z with +Y up. Like <see cref="AudioSource"/> it carries its own place because Core has no Transform Component yet.
/// </summary>
[Component]
[UnstableApi]
public partial struct AudioListener
{
    /// <summary>Where the listener is.</summary>
    public Vector3 Position;

    /// <summary>The direction the listener faces.</summary>
    public Vector3 Forward;

    /// <summary>The direction that is up for the listener.</summary>
    public Vector3 Up;

    /// <summary>The listener's velocity in units per second, for the optional Doppler shift.</summary>
    public Vector3 Velocity;

    /// <summary>The linear gain of everything the listener hears, 1 for unchanged.</summary>
    public float Gain;

    /// <summary>A listener at the origin facing -Z with +Y up and a gain of 1.</summary>
    public static AudioListener Create() => new() { Forward = -Vector3.UnitZ, Up = Vector3.UnitY, Gain = 1f };
}
