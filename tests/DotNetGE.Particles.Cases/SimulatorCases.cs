using System;
using System.Numerics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Particles.Cases;

/// <summary>
/// The reference simulator is the oracle the GPU kernel is held to, so it is itself held to values worked out on paper: a ballistic Particle against the closed form, a bounce against the numbers of a
/// bounce, the ring against the slot arithmetic, and the hash against its own spread. These run on every host; the GPU Cases compare the real kernel with the simulator.
/// </summary>
public static class SimulatorCases
{
    private const double Dt = 1.0 / 64;

    [Case]
    public static void A_ballistic_Particle_follows_the_closed_form_whatever_the_step()
    {
        // Born at the origin of a zero-width line, moving up at 3 units a second under -10: y(T) = 3 T - 5 T^2, x = z = 0, for any sequence of steps, because the integrator is exact for a constant force.
        var definition = new EmitterDefinition
        {
            Shape = EmitterShape.Line,
            ShapeSize = new Vector3(0, 1, 1),
            Speed = ParticleRange.Of(3),
            Lifetime = ParticleRange.Of(100),
            Acceleration = new Vector3(0, -10, 0),
            Space = ParticleSpace.Local,
        };
        var simulator = new ReferenceSimulator(definition, 11, Matrix4x4.Identity);
        simulator.Step(0, 0, 0, 1, true);
        var steps = new[] { 1.0 / 64, 1.0 / 16, 1.0 / 8, 1.0 / 64, 1.0 / 4, 1.0 / 32 };
        var time = 0.0;
        var tolerance = Tolerances.Of("ballistic-closed-form");
        foreach (var step in steps)
        {
            simulator.Step(step, time, 0, 0, false);
            time += step;
            var slot = simulator.Slots[0];
            Assert.Near(3 * time - (5 * time * time), slot.PY, tolerance, $"height at {time} s");
            Assert.Near(0, slot.PX, tolerance, $"x at {time} s");
            Assert.Near(0, slot.PZ, tolerance, $"z at {time} s");
            Assert.Near(3 - (10 * time), slot.VY, tolerance, $"vertical velocity at {time} s");
            Assert.Near(time, slot.Age, tolerance, $"age at {time} s");
        }
    }

    [Case]
    public static void A_Particle_dropped_on_a_plane_bounces_with_the_restitution_worked_out_by_hand()
    {
        // At rest at the origin under -8, with a floor at y = -1 and a restitution of a half. After n steps of 1/64 s: y = -4 (n/64)^2 and v = -8 n / 64. Step 32 lands exactly on the floor (d = 0, no bounce);
        // step 33 is at y = -4.0 * (33/64)^2 = -1.0634765625, below it, with v = -4.125: it is put back on the floor and leaves at +4.125 * 0.5 = 2.0625.
        var definition = new EmitterDefinition
        {
            Speed = ParticleRange.Of(0),
            Lifetime = ParticleRange.Of(100),
            Acceleration = new Vector3(0, -8, 0),
            Planes = [new ParticlePlane(new Vector3(0, 1, 0), -1)],
            Restitution = 0.5f,
            Space = ParticleSpace.Local,
        };
        var simulator = new ReferenceSimulator(definition, 3, Matrix4x4.Identity);
        simulator.Step(0, 0, 0, 1, true);
        for (var n = 1; n <= 32; n++)
        {
            simulator.Step(Dt, n * Dt, 0, 0, false);
        }

        Assert.Near(-1.0, simulator.Slots[0].PY, 1e-12, "step 32 is on the floor");
        Assert.Near(-4.0, simulator.Slots[0].VY, 1e-12, "and still falling at 4 a second");
        simulator.Step(Dt, 33 * Dt, 0, 0, false);
        Assert.Near(-1.0, simulator.Slots[0].PY, 1e-12, "step 33 is put back on the floor");
        Assert.Near(2.0625, simulator.Slots[0].VY, 1e-12, "and leaves at half the speed it arrived at");
    }

    [Case]
    public static void Drag_divides_the_velocity_each_step_and_turbulence_pushes_by_its_strength()
    {
        var drag = new EmitterDefinition { Speed = ParticleRange.Of(0), Lifetime = ParticleRange.Of(100), Acceleration = new Vector3(0, 0, 0), Drag = 2f, Space = ParticleSpace.Local };
        var simulator = new ReferenceSimulator(drag, 3, Matrix4x4.Identity);
        simulator.Step(0, 0, 0, 1, true);
        simulator.Slots[0].VX = 8;
        simulator.Step(0.5, 0, 0, 0, false);
        Assert.Near(4.0, simulator.Slots[0].VX, 1e-12, "8 / (1 + 2 * 0.5)");
        Assert.Near(4.0, simulator.Slots[0].PX, 1e-12, "moved 8 * 0.5 with the velocity of the start of the step");

        var turbulent = new EmitterDefinition { Speed = ParticleRange.Of(0), Lifetime = ParticleRange.Of(100), TurbulenceStrength = 6f, TurbulenceFrequency = 0f, Space = ParticleSpace.Local };
        simulator = new ReferenceSimulator(turbulent, 3, Matrix4x4.Identity);
        simulator.Step(0, 0, 0, 1, true);
        simulator.Step(1, 0, 0, 0, false);
        // With a frequency of 0 and no scroll the field is a constant: 6 * (sin 1.3, sin 2.1, sin 0.7).
        Assert.Near(6 * Math.Sin(1.3), simulator.Slots[0].VX, 1e-12, "the field along x");
        Assert.Near(6 * Math.Sin(2.1), simulator.Slots[0].VY, 1e-12, "the field along y");
        Assert.Near(6 * Math.Sin(0.7), simulator.Slots[0].VZ, 1e-12, "the field along z");
    }

    [Case]
    public static void Spawn_index_i_goes_to_slot_i_modulo_the_capacity_and_replaces_the_oldest()
    {
        var definition = new EmitterDefinition { MaxParticles = 64, Lifetime = ParticleRange.Of(100), Speed = ParticleRange.Of(0), Space = ParticleSpace.Local };
        var simulator = new ReferenceSimulator(definition, 5, Matrix4x4.Identity);
        simulator.Step(0, 0, 0, 64, true);
        Assert.Equal(64, simulator.Alive, "a full ring");
        simulator.Step(Dt, 0, 0, 0, false);
        var before = simulator.Slots[7].Age;
        simulator.Step(Dt, 0, 64 + 7, 1, false);
        Assert.Equal(0.0, simulator.Slots[7].Age, "index 71 is born in slot 7 over the Particle that was there");
        Assert.Equal(Dt, before, "which was a step old");
        Assert.Equal(Dt * 2, simulator.Slots[8].Age, "the others lived the step on");
        simulator.Step(Dt, 0, 0, 0, true);
        Assert.Equal(0, simulator.Alive, "a clear empties the slice");
    }

    [Case]
    public static void A_Particle_starts_inside_its_ranges_and_the_world_transform_places_it()
    {
        var definition = new EmitterDefinition
        {
            Shape = EmitterShape.Sphere,
            ShapeSize = new Vector3(2, 0, 0),
            Speed = new ParticleRange(1, 3),
            Lifetime = new ParticleRange(0.5f, 2),
            Size = new ParticleRange(0.1f, 0.4f),
            StartColorA = new Vector4(0, 0, 0, 1),
            StartColorB = new Vector4(1, 1, 1, 1),
            MaxParticles = 640,
            Space = ParticleSpace.World,
        };
        var world = Matrix4x4.CreateTranslation(10, 20, 30);
        var simulator = new ReferenceSimulator(definition, 99, world);
        simulator.Step(0, 0, 0, 640, true);
        foreach (var slot in simulator.Slots)
        {
            Assert.True(slot.Life >= 0.5 && slot.Life <= 2, $"life {slot.Life} is in its range");
            Assert.True(slot.Size >= 0.1f && slot.Size <= 0.4f, $"size {slot.Size} is in its range");
            var speed = Math.Sqrt((slot.VX * slot.VX) + (slot.VY * slot.VY) + (slot.VZ * slot.VZ));
            Assert.True(speed >= 1 - 1e-5 && speed <= 3 + 1e-5, $"speed {speed} is in its range");
            var radius = Math.Sqrt(((slot.PX - 10) * (slot.PX - 10)) + ((slot.PY - 20) * (slot.PY - 20)) + ((slot.PZ - 30) * (slot.PZ - 30)));
            Assert.Near(2.0, radius, 1e-5, "born on the sphere of radius 2 around the Emitter");
            Assert.True(slot.R >= 0 && slot.R <= 1 && Math.Abs(slot.R - slot.G) < 1e-6, "a color on the line between the two ends");
        }
    }

    [Case]
    public static void The_hash_is_deterministic_spread_over_zero_to_one_and_differs_by_stream_and_index()
    {
        var sum = 0.0;
        var buckets = new int[10];
        const int Count = 100_000;
        for (uint i = 0; i < Count; i++)
        {
            var value = ReferenceSimulator.Hash(7, i, 3);
            Assert.True(value >= 0f && value < 1f, $"{value} is in [0, 1)");
            Assert.Equal(value, ReferenceSimulator.Hash(7, i, 3), "the same inputs give the same number");
            sum += value;
            buckets[(int)(value * 10)]++;
        }

        Assert.Near(0.5, sum / Count, 0.005, "the mean");
        foreach (var bucket in buckets)
        {
            Assert.Near(Count / 10.0, bucket, Count / 10.0 * 0.05, "each tenth gets its share");
        }

        Assert.NotEqual(ReferenceSimulator.Hash(7, 1, 3), ReferenceSimulator.Hash(7, 2, 3), "the index changes the number");
        Assert.NotEqual(ReferenceSimulator.Hash(7, 1, 3), ReferenceSimulator.Hash(7, 1, 4), "the stream changes the number");
        Assert.NotEqual(ReferenceSimulator.Hash(7, 1, 3), ReferenceSimulator.Hash(8, 1, 3), "the seed changes the number");
    }
}
