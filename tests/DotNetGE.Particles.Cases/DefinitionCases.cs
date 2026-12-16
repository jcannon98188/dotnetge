using System;
using System.Numerics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Particles.Cases;

/// <summary>
/// Emitter Definitions (ADR 0014): what the registry accepts and hands back, and the over-lifetime tables baked from curves and gradients. A table sample is compared with the straight-line formula between
/// the two keys it falls in, worked out here from the keys and not by calling the curve.
/// </summary>
public static class DefinitionCases
{
    [Case]
    public static void The_registry_hands_out_handles_from_one_and_gives_the_same_Definition_back()
    {
        var registry = new EmitterRegistry();
        var a = new EmitterDefinition { Name = "a" };
        var b = new EmitterDefinition { Name = "b" };

        var first = registry.Register(a);
        var second = registry.Register(b);

        Assert.Equal(1, first.Value);
        Assert.Equal(2, second.Value);
        Assert.Equal(2, registry.Count);
        Assert.True(ReferenceEquals(a, registry.Get(first)), "the registry returns the object it was given");
        Assert.True(ReferenceEquals(b, registry.Get(second)));
        Assert.True(new EmitterHandle(0).IsNull, "handle 0 is no Definition");
        Assert.False(first.IsNull, "a registered handle is a handle");
        Assert.False(registry.TryGet(new EmitterHandle(0), out _), "0 is not registered");
        Assert.False(registry.TryGet(new EmitterHandle(3), out _), "3 is past the end");
        Assert.False(registry.TryGet(new EmitterHandle(-1), out _), "a negative handle is not registered");
        Assert.Throws<ArgumentException>(() => registry.Get(new EmitterHandle(3)));
    }

    [Case]
    public static void A_Definition_that_cannot_play_is_refused_when_it_is_registered_and_not_added()
    {
        var invalid = new (string What, EmitterDefinition Definition)[]
        {
            ("no duration", new EmitterDefinition { Duration = 0 }),
            ("a negative rate", new EmitterDefinition { Rate = -1 }),
            ("a rate that is not a number", new EmitterDefinition { Rate = float.NaN }),
            ("no capacity", new EmitterDefinition { MaxParticles = 0 }),
            ("a capacity beyond the pool format", new EmitterDefinition { MaxParticles = (1 << 20) + 1 }),
            ("a burst before time 0", new EmitterDefinition { Bursts = [new ParticleBurst(-1, 5)] }),
            ("a burst of a negative count", new EmitterDefinition { Bursts = [new ParticleBurst(0, -5)] }),
            ("a lifetime of 0", new EmitterDefinition { Lifetime = ParticleRange.Of(0) }),
            ("an unordered range", new EmitterDefinition { Speed = new ParticleRange(2, 1) }),
            ("an infinite size", new EmitterDefinition { Size = new ParticleRange(0, float.PositiveInfinity) }),
            ("an infinite acceleration", new EmitterDefinition { Acceleration = new Vector3(0, float.PositiveInfinity, 0) }),
            ("negative drag", new EmitterDefinition { Drag = -0.1f }),
            ("three planes", new EmitterDefinition { Planes = [new ParticlePlane(Vector3.UnitY, 0), new ParticlePlane(Vector3.UnitX, 0), new ParticlePlane(Vector3.UnitZ, 0)] }),
            ("a plane whose normal is not a unit vector", new EmitterDefinition { Planes = [new ParticlePlane(new Vector3(0, 2, 0), 0)] }),
            ("a restitution above 1", new EmitterDefinition { Restitution = 1.5f }),
            ("a flipbook with no rows", new EmitterDefinition { FlipbookRows = 0 }),
        };

        foreach (var (what, definition) in invalid)
        {
            var registry = new EmitterRegistry();
            var threw = false;
            try
            {
                registry.Register(definition);
            }
            catch (ArgumentException)
            {
                threw = true;
            }

            Assert.True(threw, $"{what} is refused");
            Assert.Equal(0, registry.Count, $"{what} leaves nothing registered");
        }

        Assert.Throws<ArgumentNullException>(() => new EmitterRegistry().Register(null!));
    }

    [Case]
    public static void A_Definitions_slice_is_whole_blocks_of_64_that_hold_its_capacity()
    {
        foreach (var (max, blocks) in new[] { (1, 1), (64, 1), (65, 2), (128, 2), (129, 3), (1000, 16) })
        {
            var definition = new EmitterDefinition { MaxParticles = max };
            Assert.Equal(blocks, definition.Blocks, $"{max} Particles");
            Assert.Equal(blocks * 64, definition.Capacity, $"{max} Particles");
        }
    }

    [Case]
    public static void A_baked_curve_follows_the_lines_between_its_keys_and_holds_beyond_them()
    {
        var tolerance = Tolerances.Of("lut-bake");
        // Worked by hand: 0 to 0.5 rises from 0.2 to 1.0 (slope 1.6), 0.5 to 1 falls from 1.0 to 0.25 (slope -1.5).
        var curve = new ParticleCurve([new ParticleCurveKey(0, 0.2f), new ParticleCurveKey(0.5f, 1f), new ParticleCurveKey(1, 0.25f)]);
        var lut = new float[EmitterDefinition.LutSize];

        curve.Bake(lut);

        for (var i = 0; i < lut.Length; i++)
        {
            var t = i / (double)(EmitterDefinition.LutSize - 1);
            var expected = t <= 0.5 ? 0.2 + (1.6 * t) : 1.0 - (1.5 * (t - 0.5));
            Assert.Near(expected, lut[i], tolerance, $"sample {i} at {t}");
        }

        Assert.Near(0.2, lut[0], tolerance, "the first sample is the first key");
        Assert.Near(0.25, lut[^1], tolerance, "the last sample is the last key");

        var held = new ParticleCurve([new ParticleCurveKey(0.25f, 3f), new ParticleCurveKey(0.75f, 5f)]);
        held.Bake(lut);
        Assert.Near(3.0, lut[0], tolerance, "held before the first key");
        Assert.Near(5.0, lut[^1], tolerance, "held after the last key");
        Assert.Near(4.0, held.Evaluate(0.5f), tolerance, "halfway between the keys");
    }

    [Case]
    public static void A_baked_gradient_blends_each_channel_between_its_keys()
    {
        var tolerance = Tolerances.Of("lut-bake");
        // Opaque red at the start, transparent blue at 0.5, held to the end: the channels move together in a straight line.
        var gradient = new ParticleGradient([new ParticleGradientKey(0, new Vector4(1, 0, 0, 1)), new ParticleGradientKey(0.5f, new Vector4(0, 0, 1, 0))]);
        var lut = new Vector4[EmitterDefinition.LutSize];

        gradient.Bake(lut);

        for (var i = 0; i < lut.Length; i++)
        {
            var t = i / (double)(EmitterDefinition.LutSize - 1);
            var w = Math.Min(t / 0.5, 1.0);
            Assert.Near(1 - w, lut[i].X, tolerance, $"red at sample {i}");
            Assert.Near(0, lut[i].Y, tolerance, $"green at sample {i}");
            Assert.Near(w, lut[i].Z, tolerance, $"blue at sample {i}");
            Assert.Near(1 - w, lut[i].W, tolerance, $"alpha at sample {i}");
        }
    }

    [Case]
    public static void Curves_and_gradients_refuse_keys_that_are_out_of_order_or_out_of_range()
    {
        Assert.Throws<ArgumentException>(() => new ParticleCurve([]));
        Assert.Throws<ArgumentException>(() => new ParticleCurve([new ParticleCurveKey(0.5f, 1), new ParticleCurveKey(0.25f, 1)]));
        Assert.Throws<ArgumentException>(() => new ParticleCurve([new ParticleCurveKey(1.5f, 1)]));
        Assert.Throws<ArgumentException>(() => new ParticleCurve([new ParticleCurveKey(0, float.NaN)]));
        Assert.Throws<ArgumentException>(() => new ParticleGradient([]));
        Assert.Throws<ArgumentException>(() => new ParticleGradient([new ParticleGradientKey(-0.5f, Vector4.One)]));
        Assert.Throws<ArgumentException>(() => new ParticleGradient([new ParticleGradientKey(0, new Vector4(float.PositiveInfinity, 0, 0, 0))]));
        Assert.Throws<ArgumentException>(() => ParticleCurve.One.Bake(new float[EmitterDefinition.LutSize - 1]));
        Assert.Throws<ArgumentException>(() => ParticleGradient.White.Bake(new Vector4[EmitterDefinition.LutSize - 1]));
    }
}
