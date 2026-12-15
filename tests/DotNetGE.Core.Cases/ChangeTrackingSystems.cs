using DotNetGE.Ecs;
using DotNetGE.Systems;

namespace DotNetGE.Core.Cases;

/// <summary>
/// Generated Systems for the change-tracking Cases (ADR 0013). They live in Phases no other generated System uses (Render and FixedUpdate), so the
/// hand-worked results of <see cref="GeneratedSystemCases"/> stay as they are.
/// </summary>
public static class ChangeTrackingSystems
{
    /// <summary>Runs over the chunks whose Position was written since it last ran, and copies the Position's X into Health.</summary>
    [System(Phase.Render)]
    [Changed<Position>]
    public static void Mirror(in Position position, ref Health health)
    {
        health.Value = position.X;
    }
}

/// <summary>
/// A tiny motion model in the System Set <c>Predict</c>, the Prediction Set the Cases re-run. Accelerate runs before Integrate, so the order of the
/// two matters and a re-run that mixes them up gives another result.
/// </summary>
public static class PredictedMotion
{
    /// <summary>Speeds each Entity up by its Health.</summary>
    [System(Phase.FixedUpdate)]
    [InSet("Predict")]
    [Before("PredictedMotion.Integrate")]
    public static void Accelerate(ref Velocity velocity, in Health health)
    {
        velocity.Dx += health.Value;
        velocity.Dy -= 1;
    }

    /// <summary>Moves each Entity by its Velocity.</summary>
    [System(Phase.FixedUpdate)]
    [InSet("Predict")]
    public static void Integrate(ref Position position, in Velocity velocity)
    {
        position.X += (int)velocity.Dx;
        position.Y += (int)velocity.Dy;
    }
}
