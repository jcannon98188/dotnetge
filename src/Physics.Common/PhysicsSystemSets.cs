namespace DotNetGE.Physics;

/// <summary>
/// The names of the System Sets the physics packages publish so that authors can order their own Systems against the step (ADR 0019): for example
/// <c>[Before(PhysicsSystemSets.Step2D)]</c> on a System that sets a Body's velocity. Each step runs once per Fixed Update and is a member of the
/// Prediction Set of the same name when a Client lists it (ADR 0013).
/// </summary>
public static class PhysicsSystemSets
{
    /// <summary>The System Set of the Physics2D step.</summary>
    public const string Step2D = "Physics2D.Step";

    /// <summary>The System Set of the Physics3D step.</summary>
    public const string Step3D = "Physics3D.Step";
}
