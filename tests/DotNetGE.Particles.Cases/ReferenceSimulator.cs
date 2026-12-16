using System;
using System.Numerics;

namespace DotNetGE.Particles.Cases;

/// <summary>One slot of the reference simulator's pool: what the kernel keeps for a Particle, in double precision.</summary>
public struct ReferenceParticle
{
    /// <summary>Position.</summary>
    public double PX, PY, PZ;

    /// <summary>Seconds since birth.</summary>
    public double Age;

    /// <summary>Velocity.</summary>
    public double VX, VY, VZ;

    /// <summary>How long the Particle lives; 0 for a slot that never held one.</summary>
    public double Life;

    /// <summary>Rotation in radians.</summary>
    public double Rotation;

    /// <summary>Radians per second.</summary>
    public double AngularVelocity;

    /// <summary>The size at birth.</summary>
    public double Size;

    /// <summary>The start color.</summary>
    public double R, G, B, A;

    /// <summary>True while the Particle is alive: it has a life and has not lived it out.</summary>
    public readonly bool Alive => Age < Life;
}

/// <summary>
/// The naive test-only reference simulator of the Particle kernel (ADR 0014, ADR 0020): the same Particles the GPU kernel makes, written plainly one slot at a time in double precision. Everything that is chosen
/// at random comes from the kernel's stateless hash of the Emitter's seed, the spawn index and a stream number, so the two agree on every Particle without sharing a line of code; the physics is the
/// kernel's integrator (exact for a constant acceleration, whatever the steps) with drag, turbulence and plane colliders. The Cases compare the GPU's pool with this one slot by slot.
/// </summary>
public sealed class ReferenceSimulator
{
    private readonly EmitterDefinition _definition;
    private readonly uint _seed;
    private readonly Matrix4x4 _world;
    private readonly int _capacity;

    /// <summary>Makes a simulator of one Emitter playing <paramref name="definition"/> with <paramref name="seed"/> at <paramref name="world"/>.</summary>
    public ReferenceSimulator(EmitterDefinition definition, uint seed, Matrix4x4 world)
    {
        _definition = definition;
        _seed = seed;
        _world = world;
        _capacity = definition.Capacity;
        Slots = new ReferenceParticle[_capacity];
    }

    /// <summary>The slots of the Emitter's slice.</summary>
    public ReferenceParticle[] Slots { get; }

    /// <summary>The number of slots whose Particle is alive.</summary>
    public int Alive
    {
        get
        {
            var count = 0;
            foreach (var slot in Slots)
            {
                if (slot.Alive)
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>The hash the kernel draws every random number from: a number in [0, 1) that depends on the seed, the spawn index and the stream.</summary>
    public static float Hash(uint seed, uint index, uint stream) => unchecked((Pcg(seed + Pcg(index + Pcg(stream))) >> 8) * (1f / 16777216f));

    /// <summary>The PCG output hash of one 32-bit value.</summary>
    public static uint Pcg(uint value)
    {
        unchecked
        {
            var state = (value * 747796405u) + 2891336453u;
            var word = ((state >> (int)((state >> 28) + 4u)) ^ state) * 277803737u;
            return (word >> 22) ^ word;
        }
    }

    /// <summary>
    /// One Frame: when <paramref name="clear"/> every slot is emptied first; the Particles with spawn indices <paramref name="spawnStart"/> up to <paramref name="spawnStart"/> plus
    /// <paramref name="spawnCount"/> are born (index <c>i</c> in slot <c>i mod capacity</c>, over the Particle that was there) and every other Particle that was alive at the start of the Frame lives
    /// <paramref name="dt"/> seconds. <paramref name="emitterTime"/> is the Emitter's time, which moves the turbulence.
    /// </summary>
    public void Step(double dt, double emitterTime, uint spawnStart, uint spawnCount, bool clear)
    {
        if (clear)
        {
            Array.Clear(Slots);
        }

        var spawned = new bool[_capacity];
        for (uint k = 0; k < spawnCount; k++)
        {
            var index = unchecked(spawnStart + k);
            var slot = (int)(index % (uint)_capacity);
            Slots[slot] = Spawn(index);
            spawned[slot] = true;
        }

        for (var i = 0; i < _capacity; i++)
        {
            if (!spawned[i] && Slots[i].Alive)
            {
                Advance(ref Slots[i], dt, emitterTime);
            }
        }
    }

    private ReferenceParticle Spawn(uint index)
    {
        var d = _definition;
        float H(uint stream) => Hash(_seed, index, stream);
        var life = d.Lifetime.Min + ((d.Lifetime.Max - d.Lifetime.Min) * H(0));
        var speed = d.Speed.Min + ((d.Speed.Max - d.Speed.Min) * H(1));
        var size = d.Size.Min + ((d.Size.Max - d.Size.Min) * H(2));
        var rotation = d.Rotation.Min + ((d.Rotation.Max - d.Rotation.Min) * H(3));
        var spin = d.AngularVelocity.Min + ((d.AngularVelocity.Max - d.AngularVelocity.Min) * H(4));
        var mix = H(5);
        var color = d.StartColorA + ((d.StartColorB - d.StartColorA) * mix);

        Vector3 position;
        Vector3 direction;
        var shape = d.ShapeSize;
        switch (d.Shape)
        {
            case EmitterShape.Line:
                position = new Vector3(((2f * H(6)) - 1f) * shape.X, 0, 0);
                direction = new Vector3(0, 1, 0);
                break;
            case EmitterShape.Rect:
                position = new Vector3(((2f * H(6)) - 1f) * shape.X, ((2f * H(7)) - 1f) * shape.Y, 0);
                direction = new Vector3(0, 1, 0);
                break;
            case EmitterShape.Box:
                position = new Vector3(((2f * H(6)) - 1f) * shape.X, ((2f * H(7)) - 1f) * shape.Y, ((2f * H(8)) - 1f) * shape.Z);
                direction = UnitSphere(H(9), H(10));
                break;
            case EmitterShape.Disc:
            {
                var radius = shape.X * MathF.Sqrt(H(6));
                var angle = 6.2831855f * H(7);
                position = new Vector3(radius * MathF.Cos(angle), radius * MathF.Sin(angle), 0);
                direction = new Vector3(0, 1, 0);
                break;
            }

            case EmitterShape.Sphere:
                direction = UnitSphere(H(6), H(7));
                position = direction * shape.X;
                break;
            case EmitterShape.Cone:
            {
                var theta = shape.Y * H(6);
                var phi = 6.2831855f * H(7);
                position = Vector3.Zero;
                direction = new Vector3(MathF.Sin(theta) * MathF.Cos(phi), MathF.Cos(theta), MathF.Sin(theta) * MathF.Sin(phi));
                break;
            }

            default:
                position = Vector3.Zero;
                direction = UnitSphere(H(6), H(7));
                break;
        }

        var velocity = direction * speed;
        if (d.Space == ParticleSpace.World)
        {
            position = Vector3.Transform(position, _world);
            velocity = Vector3.TransformNormal(velocity, _world);
        }

        return new ReferenceParticle
        {
            PX = position.X,
            PY = position.Y,
            PZ = position.Z,
            Age = 0,
            VX = velocity.X,
            VY = velocity.Y,
            VZ = velocity.Z,
            Life = life,
            Rotation = rotation,
            AngularVelocity = spin,
            Size = size,
            R = color.X,
            G = color.Y,
            B = color.Z,
            A = color.W,
        };
    }

    private static Vector3 UnitSphere(float a, float b)
    {
        var z = (2f * a) - 1f;
        var s = MathF.Sqrt(MathF.Max(0f, 1f - (z * z)));
        var phi = 6.2831855f * b;
        return new Vector3(s * MathF.Cos(phi), s * MathF.Sin(phi), z);
    }

    private void Advance(ref ReferenceParticle p, double dt, double emitterTime)
    {
        var d = _definition;
        double ax = d.Acceleration.X, ay = d.Acceleration.Y, az = d.Acceleration.Z;
        if (d.TurbulenceStrength != 0)
        {
            double strength = d.TurbulenceStrength;
            double frequency = d.TurbulenceFrequency;
            var drift = (double)d.TurbulenceScroll * emitterTime;
            ax += strength * Math.Sin((frequency * p.PY) + drift + 1.3);
            ay += strength * Math.Sin((frequency * p.PZ) + drift + 2.1);
            az += strength * Math.Sin((frequency * p.PX) + drift + 0.7);
        }

        var half = 0.5 * dt * dt;
        p.PX += (p.VX * dt) + (ax * half);
        p.PY += (p.VY * dt) + (ay * half);
        p.PZ += (p.VZ * dt) + (az * half);
        var damping = 1.0 + (d.Drag * dt);
        p.VX = (p.VX + (ax * dt)) / damping;
        p.VY = (p.VY + (ay * dt)) / damping;
        p.VZ = (p.VZ + (az * dt)) / damping;
        for (var i = 0; i < d.Planes.Count; i++)
        {
            var plane = d.Planes[i];
            double nx = plane.Normal.X, ny = plane.Normal.Y, nz = plane.Normal.Z;
            var distance = (nx * p.PX) + (ny * p.PY) + (nz * p.PZ) - plane.Offset;
            if (distance < 0)
            {
                p.PX -= nx * distance;
                p.PY -= ny * distance;
                p.PZ -= nz * distance;
                var into = (nx * p.VX) + (ny * p.VY) + (nz * p.VZ);
                if (into < 0)
                {
                    var change = into * (1.0 + d.Restitution);
                    p.VX -= nx * change;
                    p.VY -= ny * change;
                    p.VZ -= nz * change;
                }
            }
        }

        p.Rotation += p.AngularVelocity * dt;
        p.Age += dt;
    }
}
