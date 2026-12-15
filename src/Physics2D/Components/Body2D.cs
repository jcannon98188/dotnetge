using System;
using System.Numerics;
using DotNetGE.Ecs;
using DotNetGE.Physics;

namespace DotNetGE.Physics2D;

/// <summary>Switches of a <see cref="Body2D"/>.</summary>
[Flags]
public enum BodyFlags : ushort
{
    /// <summary>No switch set: a Body that is asleep, may sleep, has no events and rotates freely.</summary>
    None = 0,

    /// <summary>The Body is awake. The step clears it when the Body's island falls asleep; setting it wakes the Body.</summary>
    Awake = 1,

    /// <summary>The Body never falls asleep.</summary>
    DisableSleep = 2,

    /// <summary>The Body does not rotate.</summary>
    FixedRotation = 4,

    /// <summary>The Body gets continuous collision against other dynamic Bodies too, not only against static ones.</summary>
    Bullet = 8,

    /// <summary>The step reports Contact Events for this Body's solid Colliders (ADR 0019).</summary>
    ContactEvents = 16,

    /// <summary>The step reports Sensor events for Sensors on this Body and for this Body's Colliders that enter a Sensor.</summary>
    SensorEvents = 32,

    /// <summary>Rotation is not clamped per step, so very fast spinning Bodies are allowed (but continuous collision is weaker).</summary>
    AllowFastRotation = 64,

    /// <summary>The Body takes no part in the simulation until the flag is cleared.</summary>
    Disabled = 128,
}

/// <summary>
/// Makes an Entity a physics Body (ADR 0019): static, kinematic or dynamic. This is the authoritative state of the Body that is not its pose:
/// velocity, damping, and sleep state. Mass, centre of mass and inertia are derived from the Colliders and never stored. The Entity needs a
/// <see cref="Pose2D"/> too. A dynamic Body must have no parent.
/// </summary>
[Component]
public partial struct Body2D
{
    /// <summary>How the Body moves.</summary>
    public BodyType Type;

    /// <summary>The Body's switches.</summary>
    public BodyFlags Flags;

    /// <summary>The linear velocity of the centre of mass in metres per second.</summary>
    public Vector2 LinearVelocity;

    /// <summary>The angular velocity in radians per second.</summary>
    public float AngularVelocity;

    /// <summary>Linear damping, in 1/s; 0 for none.</summary>
    public float LinearDamping;

    /// <summary>Angular damping, in 1/s; 0 for none.</summary>
    public float AngularDamping;

    /// <summary>The scale of the world's gravity on this Body; 1 is normal gravity.</summary>
    public float GravityScale;

    /// <summary>The speed below which the Body may sleep, in metres per second.</summary>
    public float SleepThreshold;

    /// <summary>How long the Body has been below its sleep threshold, in seconds. Part of the sleep state a Client rewinds.</summary>
    public float SleepTime;

    /// <summary>A dynamic, awake Body at rest with normal gravity.</summary>
    public static Body2D Dynamic() => new()
    {
        Type = BodyType.Dynamic,
        Flags = BodyFlags.Awake,
        GravityScale = 1f,
        SleepThreshold = 0.05f,
    };

    /// <summary>A static Body.</summary>
    public static Body2D Static() => new()
    {
        Type = BodyType.Static,
        Flags = BodyFlags.Awake,
        GravityScale = 1f,
        SleepThreshold = 0.05f,
    };

    /// <summary>A kinematic Body: moved by its velocity, never by forces or contacts.</summary>
    public static Body2D Kinematic() => new()
    {
        Type = BodyType.Kinematic,
        Flags = BodyFlags.Awake,
        GravityScale = 1f,
        SleepThreshold = 0.05f,
    };

    /// <summary>True when the <see cref="BodyFlags.Awake"/> flag is set.</summary>
    public readonly bool IsAwake => (Flags & BodyFlags.Awake) != 0;
}

/// <summary>The world-level settings of the 2D simulation, as a singleton Component on any one Entity (Resources arrive with their own ticket). Absent, the defaults apply.</summary>
[Component]
public partial struct PhysicsSettings2D
{
    /// <summary>The gravity in metres per second squared.</summary>
    public Vector2 Gravity;

    /// <summary>The substeps of one Fixed Update; Box2D's default is 4.</summary>
    public int SubStepCount;

    /// <summary>Below this impact speed a collision does not bounce, in metres per second.</summary>
    public float RestitutionThreshold;

    /// <summary>The speed above which a body is clamped, in metres per second.</summary>
    public float MaximumLinearSpeed;

    /// <summary>The stiffness of contact softening in Hertz.</summary>
    public float ContactHertz;

    /// <summary>The damping ratio of contact softening.</summary>
    public float ContactDampingRatio;

    /// <summary>The stiffness of joint softening in Hertz.</summary>
    public float JointHertz;

    /// <summary>The damping ratio of joint softening.</summary>
    public float JointDampingRatio;

    /// <summary>The speed at which contacts push bodies apart, in metres per second.</summary>
    public float ContactPushMaxVelocity;

    /// <summary>
    /// The duration of one step in seconds when the step runs live; a Prediction re-run uses the step of the tick it replays. It must equal the Fixed Update
    /// period of the game, because the Time Service is not available to a System body. 0 means 1/60 live and the replayed tick's step in a re-run.
    /// </summary>
    public float TimeStep;

    /// <summary>Non-zero makes the step use the scalar contact solver instead of the SIMD one. Both give identical results; the switch exists so Cases can prove it.</summary>
    public byte DisableSimd;

    /// <summary>False disables sleeping for the whole simulation.</summary>
    public byte EnableSleep;

    /// <summary>False disables continuous collision for the whole simulation.</summary>
    public byte EnableContinuous;

    /// <summary>Box2D's defaults: gravity (0, -10), 4 substeps.</summary>
    public static PhysicsSettings2D Default() => new()
    {
        Gravity = new Vector2(0f, -10f),
        SubStepCount = 4,
        RestitutionThreshold = 1f,
        MaximumLinearSpeed = 400f,
        ContactHertz = 30f,
        ContactDampingRatio = 10f,
        JointHertz = 60f,
        JointDampingRatio = 2f,
        ContactPushMaxVelocity = 3f,
        TimeStep = 1f / 60f,
        EnableSleep = 1,
        EnableContinuous = 1,
    };
}
