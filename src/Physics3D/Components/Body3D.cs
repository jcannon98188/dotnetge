using System;
using System.Numerics;
using DotNetGE.Ecs;
using DotNetGE.Physics;

namespace DotNetGE.Physics3D;

/// <summary>Switches of a <see cref="Body3D"/>.</summary>
[Flags]
public enum BodyFlags3D : ushort
{
    /// <summary>No switch set: a Body that is asleep, may sleep, has no events and rotates freely.</summary>
    None = 0,

    /// <summary>The Body is awake. The step clears it when the Body's island falls asleep; setting it wakes the Body.</summary>
    Awake = 1,

    /// <summary>The Body never falls asleep.</summary>
    DisableSleep = 2,

    /// <summary>The Body does not rotate.</summary>
    FixedRotation = 4,

    /// <summary>The Body gets continuous collision against static and kinematic Bodies, so it does not tunnel through thin ones at speed.</summary>
    Bullet = 8,

    /// <summary>The step reports Contact Events for this Body's solid Colliders (ADR 0019).</summary>
    ContactEvents = 16,

    /// <summary>The step reports Sensor events for Sensors on this Body and for this Body's Colliders that enter a Sensor.</summary>
    SensorEvents = 32,

    /// <summary>The Body takes no part in the simulation until the flag is cleared.</summary>
    Disabled = 64,
}

/// <summary>
/// Makes an Entity a physics Body (ADR 0019): static, kinematic or dynamic. This is the authoritative state of the Body that is not its pose: velocity, damping, and
/// sleep state. Mass, centre of mass and inertia are derived from the Colliders and never stored. The Entity needs a <see cref="Pose3D"/> too. A dynamic Body must
/// have no parent.
/// </summary>
[Component]
public partial struct Body3D
{
    /// <summary>How the Body moves.</summary>
    public BodyType Type;

    /// <summary>The Body's switches.</summary>
    public BodyFlags3D Flags;

    /// <summary>The linear velocity of the centre of mass in metres per second.</summary>
    public Vector3 LinearVelocity;

    /// <summary>The angular velocity in radians per second, as an axis scaled by the rate.</summary>
    public Vector3 AngularVelocity;

    /// <summary>Linear damping, in 1/s; 0 for none.</summary>
    public float LinearDamping;

    /// <summary>Angular damping, in 1/s; 0 for none.</summary>
    public float AngularDamping;

    /// <summary>The scale of the world's gravity on this Body; 1 is normal gravity.</summary>
    public float GravityScale;

    /// <summary>How long the Body has been below the engine's sleep threshold, in seconds. Part of the sleep state a Client rewinds.</summary>
    public float SleepTime;

    /// <summary>A dynamic, awake Body at rest with normal gravity and Jolt's default damping of 0.05 per second.</summary>
    public static Body3D Dynamic() => new()
    {
        Type = BodyType.Dynamic,
        Flags = BodyFlags3D.Awake,
        GravityScale = 1f,
        LinearDamping = 0.05f,
        AngularDamping = 0.05f,
    };

    /// <summary>A static Body.</summary>
    public static Body3D Static() => new()
    {
        Type = BodyType.Static,
        Flags = BodyFlags3D.Awake,
        GravityScale = 1f,
    };

    /// <summary>A kinematic Body: moved by its velocity, never by forces or contacts.</summary>
    public static Body3D Kinematic() => new()
    {
        Type = BodyType.Kinematic,
        Flags = BodyFlags3D.Awake,
        GravityScale = 1f,
    };

    /// <summary>True when the <see cref="BodyFlags3D.Awake"/> flag is set.</summary>
    public readonly bool IsAwake => (Flags & BodyFlags3D.Awake) != 0;
}

/// <summary>The world-level settings of the 3D simulation, as a singleton Component on any one Entity (Resources arrive with their own ticket). Absent, the defaults apply.</summary>
[Component]
public partial struct PhysicsSettings3D
{
    /// <summary>The gravity in metres per second squared.</summary>
    public Vector3 Gravity;

    /// <summary>The velocity iterations of a step; Jolt's default is 10. Zero means the default.</summary>
    public int VelocitySteps;

    /// <summary>The position iterations of a step; Jolt's default is 2. Zero means the default.</summary>
    public int PositionSteps;

    /// <summary>
    /// The duration of one step in seconds when the step runs live; a Prediction re-run uses the step of the tick it replays. It must equal the Fixed Update
    /// period of the game, because the Time Service is not available to a System body. 0 means 1/60 live and the replayed tick's step in a re-run.
    /// </summary>
    public float TimeStep;

    /// <summary>Non-zero makes the step use the scalar support functions instead of the SIMD ones. Both give identical results; the switch exists so Cases can prove it.</summary>
    public byte DisableSimd;

    /// <summary>False disables sleeping for the whole simulation.</summary>
    public byte EnableSleep;

    /// <summary>False disables continuous collision for the whole simulation.</summary>
    public byte EnableContinuous;

    /// <summary>Jolt's defaults: gravity (0, -9.81, 0), 10 velocity and 2 position iterations.</summary>
    public static PhysicsSettings3D Default() => new()
    {
        Gravity = new Vector3(0f, -9.81f, 0f),
        VelocitySteps = 10,
        PositionSteps = 2,
        TimeStep = 1f / 60f,
        EnableSleep = 1,
        EnableContinuous = 1,
    };
}
