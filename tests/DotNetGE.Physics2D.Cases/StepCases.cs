using DotNetGE.Testing.Cases;

namespace DotNetGE.Physics2D.Cases;

/// <summary>
/// The world step against the Recorded Oracle Outputs of Box2D v3.1.1 (ADR 0020): each Case builds one recorded scene (<c>tests/recordings/box2d/step-*.txt</c>, made by
/// <c>eng/oracles/box2d/dump_step.c</c>), steps it, and compares body states, touching manifolds, events and awake flags with what Box2D reported. Integer outputs
/// (awake flags, events, contact counts, shape pairs) must match exactly; floats match within the named tolerances.
/// </summary>
public static class StepCases
{
    [Case(Name = "box2d-step-falling-box")]
    public static void FallingBox() => StepScenes.Run("falling-box");

    [Case(Name = "box2d-step-ball-bounce")]
    public static void BallBounce() => StepScenes.Run("ball-bounce");

    [Case(Name = "box2d-step-stack")]
    public static void Stack() => StepScenes.Run("stack");

    [Case(Name = "box2d-step-pyramid")]
    public static void Pyramid() => StepScenes.Run("pyramid");

    [Case(Name = "box2d-step-rolling")]
    public static void Rolling() => StepScenes.Run("rolling");

    [Case(Name = "box2d-step-mixed-shapes")]
    public static void MixedShapes() => StepScenes.Run("mixed-shapes");

    [Case(Name = "box2d-step-chain-ground")]
    public static void ChainGround() => StepScenes.Run("chain-ground");

    [Case(Name = "box2d-step-kinematic")]
    public static void Kinematic() => StepScenes.Run("kinematic");

    [Case(Name = "box2d-step-damping-gravity")]
    public static void DampingGravity() => StepScenes.Run("damping-gravity");

    [Case(Name = "box2d-step-filtering")]
    public static void Filtering() => StepScenes.Run("filtering");

    [Case(Name = "box2d-step-sleeping")]
    public static void Sleeping() => StepScenes.Run("sleeping");

    [Case(Name = "box2d-step-bullet")]
    public static void Bullet() => StepScenes.Run("bullet");

    [Case(Name = "box2d-step-sensor-events")]
    public static void SensorEvents() => StepScenes.Run("sensor-events");

    [Case(Name = "box2d-step-joint-revolute")]
    public static void JointRevolute() => StepScenes.Run("joint-revolute");

    [Case(Name = "box2d-step-joint-prismatic")]
    public static void JointPrismatic() => StepScenes.Run("joint-prismatic");

    [Case(Name = "box2d-step-joint-distance")]
    public static void JointDistance() => StepScenes.Run("joint-distance");

    [Case(Name = "box2d-step-joint-weld")]
    public static void JointWeld() => StepScenes.Run("joint-weld");

    [Case(Name = "box2d-step-joint-mouse")]
    public static void JointMouse() => StepScenes.Run("joint-mouse");

    [Case(Name = "box2d-step-joint-motor")]
    public static void JointMotor() => StepScenes.Run("joint-motor");

    /// <summary>The 200-body pile is chaotic: steps 1 to 10 use the standard tolerances, later steps the chaotic ones.</summary>
    [Case(Name = "box2d-step-pile")]
    public static void Pile() => StepScenes.Run("pile", chaoticFromStep: 11);
}
