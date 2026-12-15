using System.Collections.Generic;
using DotNetGE.Physics;
using DotNetGE.Systems;

namespace DotNetGE.Physics2D;

/// <summary>
/// The Systems of the 2D physics package (ADR 0019). Add <see cref="All"/> to the Systems a Game is built with. The step is one Exclusive System in the published
/// System Set <see cref="PhysicsSystemSets.Step2D"/>: name that set as a Prediction Set to have the Client re-simulate Bodies after a correction, and order your own
/// Systems with <c>[Before]</c> and <c>[After]</c> against it.
/// </summary>
public static class PhysicsSystems2D
{
    /// <summary>The name of the step System.</summary>
    public const string StepName = "Physics2D.Step";

    /// <summary>
    /// One physics step per Fixed Update: reconciles the Physics Scene with the Body2D, Collider2D, Joint2D and PhysicsSettings2D Components, steps it, writes the
    /// pose, velocities and sleep state of moving Bodies back, and publishes the Contact Events. It declares <see cref="Pose2D"/> and <see cref="Body2D"/> as written,
    /// which is what a Prediction Set's Rewind Ring holds. During a re-run only <see cref="DotNetGE.Ecs.Predicted"/> Bodies move; the others are immovable.
    /// </summary>
    public static SystemDescriptor Step { get; } = new(
        StepName,
        Phase.FixedUpdate,
        static (world, _) => PhysicsScene2D.Step(world),
        writes: [Pose2D.Descriptor, Body2D.Descriptor],
        isExclusive: true,
        sets: [PhysicsSystemSets.Step2D]);

    /// <summary>Every System of the package.</summary>
    public static IReadOnlyList<SystemDescriptor> All { get; } = [Step];
}
