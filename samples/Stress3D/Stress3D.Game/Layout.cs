using System;

namespace Stress3D;

/// <summary>
/// Where things stand in the stress arena, as a pure function of an index (ADR 0044). Props are scattered over the arena by the R2 low-discrepancy sequence, which fills the square evenly
/// whatever its length: level 0's 500 props already cover the whole arena and each level fills in between them, so the picture keeps its shape while the count grows. It uses double
/// arithmetic of addition, multiplication and floor only, so a replay on any platform gets the same bits.
/// </summary>
public static class Layout
{
    /// <summary>Half the side of the square arena, in metres.</summary>
    public const float ArenaHalf = 64f;

    /// <summary>How far in from the arena's edge a character turns back, in metres.</summary>
    public const float WalkMargin = 6f;

    /// <summary>How fast a character walks, in metres per second.</summary>
    public const float WalkSpeed = 1.4f;

    private const double A1 = 0.7548776662466927;
    private const double A2 = 0.5698402909980532;

    /// <summary>The ground position of prop <paramref name="index"/> (X, Z), anywhere in the arena.</summary>
    public static (float X, float Z) PropPosition(int index)
    {
        var u = Frac(0.5 + (index * A1));
        var v = Frac(0.5 + (index * A2));
        return ((float)(((u * 2) - 1) * ArenaHalf), (float)(((v * 2) - 1) * ArenaHalf));
    }

    /// <summary>The kind of prop <paramref name="index"/>: 0, 1 and 2 are rigid solids and <see cref="Levels.FoliageKind"/> is foliage.</summary>
    public static int PropKind(int index) => index % Levels.PropKinds;

    /// <summary>The uniform scale of prop <paramref name="index"/>, between 0.6 and 1.4.</summary>
    public static float PropScale(int index) => (float)(0.6 + (0.8 * Frac(index * 0.6180339887498949)));

    /// <summary>The turn of prop <paramref name="index"/> about the vertical, in radians, between 0 and 2 pi.</summary>
    public static float PropYaw(int index) => (float)(Frac(index * 0.41421356237309503) * 2 * Math.PI);

    /// <summary>Where character <paramref name="index"/> starts (X, Z): scattered over the arena inside the walking margin by the same sequence the props use.</summary>
    public static (float X, float Z) WalkerStart(int index)
    {
        var u = Frac(0.5 + (index * A1));
        var v = Frac(0.5 + (index * A2));
        var span = ArenaHalf - WalkMargin;
        return ((float)(((u * 2) - 1) * span), (float)(((v * 2) - 1) * span));
    }

    private static double Frac(double value) => value - Math.Floor(value);
}
