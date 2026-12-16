using System;
using System.Collections.Generic;
using System.Numerics;

namespace DotNetGE.Particles;

/// <summary>A key of a <see cref="ParticleCurve"/>: the <paramref name="Value"/> at a fraction of the Particle's life.</summary>
/// <param name="Time">The fraction of life, from 0 to 1.</param>
/// <param name="Value">The value there.</param>
[UnstableApi]
public readonly record struct ParticleCurveKey(float Time, float Value);

/// <summary>A key of a <see cref="ParticleGradient"/>: the <paramref name="Color"/> at a fraction of the Particle's life.</summary>
/// <param name="Time">The fraction of life, from 0 to 1.</param>
/// <param name="Color">The color (red, green, blue, alpha) there.</param>
[UnstableApi]
public readonly record struct ParticleGradientKey(float Time, Vector4 Color);

/// <summary>
/// A scalar curve over a Particle's life (ADR 0014): straight lines between keys, held before the first and after the last. The GPU never sees the keys: <see cref="Bake"/> samples the curve to a lookup
/// table of <see cref="EmitterDefinition.LutSize"/> entries, and the kernel reads the table with linear interpolation.
/// </summary>
[UnstableApi]
public sealed class ParticleCurve
{
    private readonly ParticleCurveKey[] _keys;

    /// <summary>Makes a curve from keys in increasing time order, at least one, with times from 0 to 1.</summary>
    public ParticleCurve(IReadOnlyList<ParticleCurveKey> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        if (keys.Count == 0)
        {
            throw new ArgumentException("A curve needs at least one key.", nameof(keys));
        }

        _keys = new ParticleCurveKey[keys.Count];
        for (var i = 0; i < _keys.Length; i++)
        {
            var key = keys[i];
            if (!(key.Time >= 0 && key.Time <= 1) || !float.IsFinite(key.Value) || (i > 0 && key.Time < _keys[i - 1].Time))
            {
                throw new ArgumentException("Curve keys need times from 0 to 1 in increasing order and finite values.", nameof(keys));
            }

            _keys[i] = key;
        }
    }

    /// <summary>The curve that is 1 all through the life.</summary>
    public static ParticleCurve One { get; } = new([new ParticleCurveKey(0, 1)]);

    /// <summary>The keys.</summary>
    public IReadOnlyList<ParticleCurveKey> Keys => _keys;

    /// <summary>The value at <paramref name="time"/>, a fraction of the life.</summary>
    public float Evaluate(float time)
    {
        if (time <= _keys[0].Time)
        {
            return _keys[0].Value;
        }

        for (var i = 1; i < _keys.Length; i++)
        {
            if (time <= _keys[i].Time)
            {
                var a = _keys[i - 1];
                var b = _keys[i];
                var span = b.Time - a.Time;
                return span > 0 ? a.Value + ((b.Value - a.Value) * ((time - a.Time) / span)) : b.Value;
            }
        }

        return _keys[^1].Value;
    }

    /// <summary>Writes the <see cref="EmitterDefinition.LutSize"/> samples of the curve, at <c>i / (LutSize - 1)</c>, into <paramref name="lut"/>.</summary>
    public void Bake(Span<float> lut)
    {
        if (lut.Length < EmitterDefinition.LutSize)
        {
            throw new ArgumentException("The table needs room for " + EmitterDefinition.LutSize + " samples.", nameof(lut));
        }

        for (var i = 0; i < EmitterDefinition.LutSize; i++)
        {
            lut[i] = Evaluate(i / (float)(EmitterDefinition.LutSize - 1));
        }
    }
}

/// <summary>A color over a Particle's life: straight lines between keys, held before the first and after the last, baked to a lookup table like <see cref="ParticleCurve"/>.</summary>
[UnstableApi]
public sealed class ParticleGradient
{
    private readonly ParticleGradientKey[] _keys;

    /// <summary>Makes a gradient from keys in increasing time order, at least one, with times from 0 to 1.</summary>
    public ParticleGradient(IReadOnlyList<ParticleGradientKey> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        if (keys.Count == 0)
        {
            throw new ArgumentException("A gradient needs at least one key.", nameof(keys));
        }

        _keys = new ParticleGradientKey[keys.Count];
        for (var i = 0; i < _keys.Length; i++)
        {
            var key = keys[i];
            var finite = float.IsFinite(key.Color.X) && float.IsFinite(key.Color.Y) && float.IsFinite(key.Color.Z) && float.IsFinite(key.Color.W);
            if (!(key.Time >= 0 && key.Time <= 1) || !finite || (i > 0 && key.Time < _keys[i - 1].Time))
            {
                throw new ArgumentException("Gradient keys need times from 0 to 1 in increasing order and finite colors.", nameof(keys));
            }

            _keys[i] = key;
        }
    }

    /// <summary>The gradient that is opaque white all through the life.</summary>
    public static ParticleGradient White { get; } = new([new ParticleGradientKey(0, Vector4.One)]);

    /// <summary>The keys.</summary>
    public IReadOnlyList<ParticleGradientKey> Keys => _keys;

    /// <summary>The color at <paramref name="time"/>, a fraction of the life.</summary>
    public Vector4 Evaluate(float time)
    {
        if (time <= _keys[0].Time)
        {
            return _keys[0].Color;
        }

        for (var i = 1; i < _keys.Length; i++)
        {
            if (time <= _keys[i].Time)
            {
                var a = _keys[i - 1];
                var b = _keys[i];
                var span = b.Time - a.Time;
                return span > 0 ? a.Color + ((b.Color - a.Color) * ((time - a.Time) / span)) : b.Color;
            }
        }

        return _keys[^1].Color;
    }

    /// <summary>Writes the <see cref="EmitterDefinition.LutSize"/> samples of the gradient, at <c>i / (LutSize - 1)</c>, into <paramref name="lut"/>.</summary>
    public void Bake(Span<Vector4> lut)
    {
        if (lut.Length < EmitterDefinition.LutSize)
        {
            throw new ArgumentException("The table needs room for " + EmitterDefinition.LutSize + " samples.", nameof(lut));
        }

        for (var i = 0; i < EmitterDefinition.LutSize; i++)
        {
            lut[i] = Evaluate(i / (float)(EmitterDefinition.LutSize - 1));
        }
    }
}
