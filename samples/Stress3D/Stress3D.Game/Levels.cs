using System;

namespace Stress3D;

/// <summary>
/// The scale levels of the stress demo (ADR 0044): each is a number of mesh instances the Renderer is asked for every Frame and how many of them are skinned, animated characters. The demo
/// starts on level 0 and the player steps up and down; the on-screen counter shows the level, its instance count, the Renderer's draw calls and the frame time against the budget, so the
/// level at which the budget breaks is seen, not guessed. The numbers are the Game's rules, so a Recording of a session steps through the same levels every time.
/// </summary>
public static class Levels
{
    private static readonly int[] s_instances = [500, 1000, 2000, 4000, 8000, 16000, 24000, 32000, 48000, 64000, 96000, 128000];
    private static readonly int[] s_characters = [8, 16, 32, 64, 128, 192, 224, 256, 320, 384, 512, 640];

    /// <summary>How many levels there are.</summary>
    public const int Count = 12;

    /// <summary>The highest level.</summary>
    public const int Highest = Count - 1;

    /// <summary>The most mesh instances any level asks for: every prop, every blade of foliage and every character.</summary>
    public const int MaxInstances = 128000;

    /// <summary>The most characters any level has.</summary>
    public const int MaxCharacters = 640;

    /// <summary>The most props (rigid meshes, foliage among them) any level has.</summary>
    public const int MaxProps = MaxInstances - MaxCharacters;

    /// <summary>How many kinds of prop there are: three rigid solids and the alpha-masked foliage.</summary>
    public const int PropKinds = 4;

    /// <summary>The kind of prop that is foliage: a pair of crossed, alpha-masked quads.</summary>
    public const int FoliageKind = 3;

    /// <summary>Clamps a level into <c>0..Highest</c>.</summary>
    public static int Clamp(int level) => Math.Clamp(level, 0, Highest);

    /// <summary>How many mesh instances the Renderer is given at <paramref name="level"/>: the props and the characters.</summary>
    public static int Instances(int level) => s_instances[Clamp(level)];

    /// <summary>How many of those are skinned characters.</summary>
    public static int Characters(int level) => s_characters[Clamp(level)];

    /// <summary>How many of those are props: the rigid solids and the foliage.</summary>
    public static int Props(int level) => Instances(level) - Characters(level);
}
