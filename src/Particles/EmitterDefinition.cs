using System;
using System.Collections.Generic;
using System.Numerics;

namespace DotNetGE.Particles;

/// <summary>Where an Emitter's Particles are born (ADR 0014). The shape and its <see cref="EmitterDefinition.ShapeSize"/> are in the Emitter's own space.</summary>
[UnstableApi]
public enum EmitterShape : byte
{
    /// <summary>One point at the origin; Particles leave in every direction.</summary>
    Point = 0,

    /// <summary>A line along X from <c>-ShapeSize.X</c> to <c>ShapeSize.X</c>; Particles leave along +Y.</summary>
    Line = 1,

    /// <summary>A rectangle in the XY plane, <c>ShapeSize.X</c> and <c>ShapeSize.Y</c> either side of the origin; Particles leave along +Y.</summary>
    Rect = 2,

    /// <summary>A box, <c>ShapeSize</c> either side of the origin on each axis; Particles leave in every direction.</summary>
    Box = 3,

    /// <summary>A disc in the XY plane of radius <c>ShapeSize.X</c>; Particles leave along +Y.</summary>
    Disc = 4,

    /// <summary>The surface of a sphere of radius <c>ShapeSize.X</c>; Particles leave outward.</summary>
    Sphere = 5,

    /// <summary>A cone with its apex at the origin and its axis along +Y, half angle <c>ShapeSize.Y</c> in radians; Particles leave inside the cone.</summary>
    Cone = 6,
}

/// <summary>Which space the Particles of an Emitter simulate in.</summary>
[UnstableApi]
public enum ParticleSpace : byte
{
    /// <summary>World space: a Particle is born where the Emitter is and stays put when the Emitter moves.</summary>
    World = 0,

    /// <summary>The Emitter's space: Particles move with the Emitter.</summary>
    Local = 1,
}

/// <summary>How Particles blend with what is already drawn.</summary>
[UnstableApi]
public enum ParticleBlend : byte
{
    /// <summary>Straight alpha.</summary>
    Alpha = 0,

    /// <summary>Premultiplied alpha: the shader scales the color by its alpha before blending.</summary>
    Premultiplied = 1,

    /// <summary>Additive: color times alpha is added to the target.</summary>
    Additive = 2,
}

/// <summary>An inclusive range of values; each Particle draws one from it.</summary>
/// <param name="Min">The low end.</param>
/// <param name="Max">The high end.</param>
[UnstableApi]
public readonly record struct ParticleRange(float Min, float Max)
{
    /// <summary>A range that always gives <paramref name="value"/>.</summary>
    public static ParticleRange Of(float value) => new(value, value);
}

/// <summary>A burst: <paramref name="Count"/> Particles spawn together when the Emitter's time reaches <paramref name="Time"/>.</summary>
/// <param name="Time">Seconds into the Emitter's duration (each cycle, when it loops).</param>
/// <param name="Count">How many Particles.</param>
[UnstableApi]
public readonly record struct ParticleBurst(float Time, int Count);

/// <summary>An analytic plane Particles bounce off: the points <c>p</c> with <c>dot(Normal, p) &gt;= Offset</c> are the open side.</summary>
/// <param name="Normal">The unit normal, pointing to the open side.</param>
/// <param name="Offset">The distance of the plane from the origin along the normal.</param>
[UnstableApi]
public readonly record struct ParticlePlane(Vector3 Normal, float Offset);

/// <summary>
/// An Emitter Definition (ADR 0014): everything an Emitter plays. The Game registers it in an <see cref="EmitterRegistry"/> for a handle and an <see cref="Emitter"/> Component names the handle. The CPU computes
/// what the Game observes from the Definition alone (<see cref="EmitterPlayback"/>) and the GPU simulates the Particles from the same Definition and a seed, so the two never need to talk back.
/// </summary>
[UnstableApi]
public sealed class EmitterDefinition
{
    /// <summary>The most Planes a Definition may have.</summary>
    public const int MaxPlanes = 2;

    /// <summary>The number of Particle slots in one block, the unit a slice is made of. It is the kernel's workgroup size.</summary>
    public const int BlockSize = 64;

    /// <summary>The number of samples an over-lifetime curve is baked to.</summary>
    public const int LutSize = 32;

    /// <summary>A name for logs and warnings.</summary>
    public string Name { get; init; } = "emitter";

    /// <summary>How long the Emitter spawns, in seconds, above 0. When <see cref="Looping"/> it is the length of a cycle.</summary>
    public float Duration { get; init; } = 1f;

    /// <summary>True to start another cycle when the duration ends, until the Emitter is stopped.</summary>
    public bool Looping { get; init; }

    /// <summary>Particles per second, spread evenly over the duration; the first spawns at time 0.</summary>
    public float Rate { get; init; }

    /// <summary>Bursts of Particles at fixed times.</summary>
    public IReadOnlyList<ParticleBurst> Bursts { get; init; } = [];

    /// <summary>The most Particles alive at once, from 1; rounded up to a whole number of blocks as <see cref="Capacity"/>.</summary>
    public int MaxParticles { get; init; } = BlockSize;

    /// <summary>How long a Particle lives, in seconds, above 0.</summary>
    public ParticleRange Lifetime { get; init; } = ParticleRange.Of(1f);

    /// <summary>The speed a Particle starts with, in units per second.</summary>
    public ParticleRange Speed { get; init; } = ParticleRange.Of(1f);

    /// <summary>The size of a Particle at birth, in units.</summary>
    public ParticleRange Size { get; init; } = ParticleRange.Of(0.1f);

    /// <summary>The rotation of a Particle at birth, in radians.</summary>
    public ParticleRange Rotation { get; init; } = ParticleRange.Of(0f);

    /// <summary>How fast a Particle turns, in radians per second.</summary>
    public ParticleRange AngularVelocity { get; init; } = ParticleRange.Of(0f);

    /// <summary>One end of the start color (straight alpha); each Particle blends between the two ends.</summary>
    public Vector4 StartColorA { get; init; } = Vector4.One;

    /// <summary>The other end of the start color.</summary>
    public Vector4 StartColorB { get; init; } = Vector4.One;

    /// <summary>Where Particles are born.</summary>
    public EmitterShape Shape { get; init; }

    /// <summary>The size of the shape; see <see cref="EmitterShape"/> for what each part means.</summary>
    public Vector3 ShapeSize { get; init; } = Vector3.One;

    /// <summary>The space Particles simulate in.</summary>
    public ParticleSpace Space { get; init; }

    /// <summary>A constant acceleration, in units per second squared (gravity, wind).</summary>
    public Vector3 Acceleration { get; init; }

    /// <summary>Drag: a Particle's velocity is divided by <c>1 + Drag * dt</c> each step.</summary>
    public float Drag { get; init; }

    /// <summary>The strength of the turbulence, as an acceleration. 0 turns it off.</summary>
    public float TurbulenceStrength { get; init; }

    /// <summary>How fast the turbulence varies over space, in radians per unit.</summary>
    public float TurbulenceFrequency { get; init; } = 1f;

    /// <summary>How fast the turbulence field drifts over time, in radians per second.</summary>
    public float TurbulenceScroll { get; init; }

    /// <summary>Up to <see cref="MaxPlanes"/> planes Particles bounce off.</summary>
    public IReadOnlyList<ParticlePlane> Planes { get; init; } = [];

    /// <summary>How much of its speed into a plane a Particle keeps when it bounces, from 0 to 1.</summary>
    public float Restitution { get; init; }

    /// <summary>Scales the size of a Particle over its life.</summary>
    public ParticleCurve SizeOverLife { get; init; } = ParticleCurve.One;

    /// <summary>Multiplies the color of a Particle over its life.</summary>
    public ParticleGradient ColorOverLife { get; init; } = ParticleGradient.White;

    /// <summary>How Particles blend.</summary>
    public ParticleBlend Blend { get; init; }

    /// <summary>How much a Particle stretches along its velocity: its length grows by this much per unit of speed. 0 draws a plain quad.</summary>
    public float VelocityStretch { get; init; }

    /// <summary>The columns of the flipbook in the texture; 1 for no flipbook.</summary>
    public int FlipbookColumns { get; init; } = 1;

    /// <summary>The rows of the flipbook in the texture.</summary>
    public int FlipbookRows { get; init; } = 1;

    /// <summary>The number of blocks of <see cref="BlockSize"/> slots the Emitter's slice takes.</summary>
    public int Blocks => (MaxParticles + BlockSize - 1) / BlockSize;

    /// <summary>The number of Particle slots the Emitter's slice has: <see cref="MaxParticles"/> rounded up to whole blocks. It is the ring the Particles spawn into.</summary>
    public int Capacity => Blocks * BlockSize;

    /// <summary>Checks the Definition and throws <see cref="ArgumentException"/> naming the first thing wrong.</summary>
    public void Validate()
    {
        static bool Finite(float value) => float.IsFinite(value);
        static bool Finite3(Vector3 v) => Finite(v.X) && Finite(v.Y) && Finite(v.Z);
        static bool Finite4(Vector4 v) => Finite(v.X) && Finite(v.Y) && Finite(v.Z) && Finite(v.W);
        static bool Ordered(ParticleRange range) => Finite(range.Min) && Finite(range.Max) && range.Min <= range.Max;

        if (!(Duration > 0) || !Finite(Duration))
        {
            throw new ArgumentException($"{Name}: the duration must be above 0.", nameof(Duration));
        }

        if (!(Rate >= 0) || !Finite(Rate))
        {
            throw new ArgumentException($"{Name}: the rate must be 0 or more.", nameof(Rate));
        }

        if (MaxParticles < 1 || MaxParticles > 1 << 20)
        {
            throw new ArgumentException($"{Name}: MaxParticles must be from 1 to {1 << 20}.", nameof(MaxParticles));
        }

        foreach (var burst in Bursts)
        {
            if (!(burst.Time >= 0) || !Finite(burst.Time) || burst.Count < 0)
            {
                throw new ArgumentException($"{Name}: a burst needs a time of 0 or more and a count of 0 or more.", nameof(Bursts));
            }
        }

        if (!Ordered(Lifetime) || !(Lifetime.Min > 0))
        {
            throw new ArgumentException($"{Name}: the lifetime range must be above 0 and ordered.", nameof(Lifetime));
        }

        if (!Ordered(Speed) || !Ordered(Size) || !Ordered(Rotation) || !Ordered(AngularVelocity))
        {
            throw new ArgumentException($"{Name}: a range must be finite and ordered (Min at most Max).");
        }

        if (!Finite4(StartColorA) || !Finite4(StartColorB) || !Finite3(ShapeSize) || !Finite3(Acceleration))
        {
            throw new ArgumentException($"{Name}: colors, the shape size and the acceleration must be finite.");
        }

        if (!(Drag >= 0) || !Finite(TurbulenceStrength) || !Finite(TurbulenceFrequency) || !Finite(TurbulenceScroll) || !Finite(VelocityStretch) || VelocityStretch < 0)
        {
            throw new ArgumentException($"{Name}: drag and stretch must be 0 or more and the turbulence settings finite.");
        }

        if (Planes.Count > MaxPlanes)
        {
            throw new ArgumentException($"{Name}: at most {MaxPlanes} planes.", nameof(Planes));
        }

        foreach (var plane in Planes)
        {
            if (!Finite3(plane.Normal) || !Finite(plane.Offset) || Math.Abs(plane.Normal.Length() - 1f) > 1e-3f)
            {
                throw new ArgumentException($"{Name}: a plane needs a unit normal and a finite offset.", nameof(Planes));
            }
        }

        if (!(Restitution >= 0 && Restitution <= 1))
        {
            throw new ArgumentException($"{Name}: restitution must be from 0 to 1.", nameof(Restitution));
        }

        if (FlipbookColumns < 1 || FlipbookRows < 1)
        {
            throw new ArgumentException($"{Name}: a flipbook needs at least one column and one row.");
        }
    }
}
