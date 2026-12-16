using System;
using DotNetGE.Assets;
using DotNetGE.Ecs;

namespace DotNetGE.Animation;

/// <summary>State bits of a <see cref="SpriteAnimator"/>.</summary>
[Flags]
[UnstableApi]
public enum SpriteAnimatorFlags : byte
{
    /// <summary>Not playing: the animator holds where it is.</summary>
    None = 0,

    /// <summary>Playing: the clock advances each Frame.</summary>
    Playing = 1,

    /// <summary>A clip that does not loop played to its end and stopped there. <see cref="Playing"/> is clear.</summary>
    Finished = 2,

    /// <summary>The animation system has run the animator at least once on its current clip, so a marker at the very start has already fired.</summary>
    Started = 4,
}

/// <summary>
/// The Sprite Animator Component (ADR 0028): it plays a <see cref="SpriteClip"/> on an Entity and, each Frame, the animation system writes the clip's current sprite into the Entity's
/// <see cref="DotNetGE.Graphics.Sprite"/> and raises the clip's Animation Events. It is plain unmanaged data. It is cosmetic: a Server never needs it, and it is never replicated or predicted, so a Game
/// that wants the same animation on every machine drives it from replicated state. Make one with <see cref="Create"/>; to restart a clip set <see cref="Elapsed"/> to 0 and <see cref="Flags"/> to <see cref="SpriteAnimatorFlags.Playing"/>.
/// </summary>
[Component]
[UnstableApi]
public partial struct SpriteAnimator
{
    /// <summary>The clip to play. Changing it starts the new clip from the beginning.</summary>
    public AssetRef<SpriteClip> Clip;

    /// <summary>The clip the animation system last advanced, so it can tell that <see cref="Clip"/> was changed. Leave it alone.</summary>
    public AssetRef<SpriteClip> ActiveClip;

    /// <summary>Seconds of playback so far, already scaled by <see cref="Speed"/>, counted from the start of the clip's first pass. The animation system advances it.</summary>
    public double Elapsed;

    /// <summary>How fast time passes for this animator: 1 is real time, 2 twice as fast, 0 holds. A negative value counts as 0.</summary>
    public float Speed;

    /// <summary>The index of the frame the animation system last wrote, or -1 before it has written one.</summary>
    public int Frame;

    /// <summary>What the animator is doing.</summary>
    public SpriteAnimatorFlags Flags;

    /// <summary>An animator that plays <paramref name="clip"/> from its start at normal speed.</summary>
    public static SpriteAnimator Create(AssetRef<SpriteClip> clip) => new()
    {
        Clip = clip,
        Speed = 1f,
        Frame = -1,
        Flags = SpriteAnimatorFlags.Playing,
    };
}
