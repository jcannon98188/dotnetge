using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using DotNetGE.Ecs;
using DotNetGE.Particles;
using DotNetGE.Transforms;

namespace Stress2D.Presentation;

/// <summary>
/// The Particles of the stress demo, as a Game's code would run them (ADR 0014) but kept out of the Game: up to <see cref="StressLadder.MaxEmitters"/> looping Emitters that each hold <see cref="StressLadder.ParticlesPerEmitter"/> live
/// Particles in steady state, so a step of the ladder asks for as many Emitters as its Particle count needs. They live in a private World of their own, advanced on the CPU from the Definition alone
/// (<see cref="ParticleSystems.Update"/>), so the Game's World, which a Recording hashes, is left exactly as the rules made it. The GPU half is the <see cref="ParticleRenderer"/> of a <see cref="StressPresenter"/>, which is
/// handed <see cref="Frames"/> each Frame. Advancing the Emitters allocates nothing once they all exist.
/// </summary>
public sealed class StressEffects : IDisposable
{
    /// <summary>The Particle pool's blocks of 64 slots each Emitter takes: 2,048 Particles.</summary>
    public const int BlocksPerEmitter = StressLadder.ParticlesPerEmitter / 64;

    /// <summary>The Particle pool's blocks: room for every Emitter of the largest step.</summary>
    public const int PoolBlocks = StressLadder.MaxEmitters * BlocksPerEmitter;

    /// <summary>How long a Particle lives, in seconds: an Emitter's slice is full this long after it starts.</summary>
    public const float Lifetime = 2f;

    private const int Columns = 8;
    private const float Spacing = 4f;

    private readonly EmitterRegistry _registry = new();
    private readonly ParticlePool _pool = new(PoolBlocks);
    private readonly List<ParticleEmitterFrame> _frames = new(StressLadder.MaxEmitters);
    private readonly World _world = new();
    private readonly EmitterHandle[] _definitions = new EmitterHandle[2];
    private uint _seed = 1;

    /// <summary>Makes the Effects with their two Definitions (a warm one and a cool one, so the field has two colours) registered.</summary>
    /// <param name="encodedColors">True when the target does not encode the linear values the shaders write (<see cref="StressColors.Encodes"/> is false for its format), so the Particles' colours are given encoded.</param>
    public StressEffects(bool encodedColors = false)
    {
        Vector4 Colour(Vector4 linear) => encodedColors ? StressColors.Encode(linear) : linear;
        _definitions[0] = _registry.Register(Definition("stress-warm", Colour(new Vector4(1f, 0.6f, 0.2f, 0.8f)), Colour(new Vector4(1f, 0.85f, 0.35f, 0.8f))));
        _definitions[1] = _registry.Register(Definition("stress-cool", Colour(new Vector4(0.3f, 0.6f, 1f, 0.8f)), Colour(new Vector4(0.5f, 0.9f, 1f, 0.8f))));
    }

    /// <summary>What the Particle Renderer needs of each Emitter that is running, as of the last <see cref="Advance"/>.</summary>
    public ReadOnlySpan<ParticleEmitterFrame> Frames => CollectionsMarshal.AsSpan(_frames);

    /// <summary>How many Emitters have been started.</summary>
    public int Emitters { get; private set; }

    /// <summary>The slices of the pool the Emitters hold.</summary>
    public ParticlePool Pool => _pool;

    /// <summary>The centre of Emitter <paramref name="index"/> in world units: a grid of 8 columns over the arena, 4 units apart, the first row at height 4 so that the clouds sit below the counter.</summary>
    public static Vector2 Position(int index) => new(((index % Columns) - ((Columns - 1) / 2f)) * Spacing, 4f - ((index / Columns) * Spacing));

    /// <summary>Starts Emitters until <paramref name="count"/> are running (never more than <see cref="StressLadder.MaxEmitters"/>). The ladder only climbs, so none is stopped.</summary>
    public void Run(int count)
    {
        count = Math.Min(count, StressLadder.MaxEmitters);
        while (Emitters < count)
        {
            var entity = _world.Create();
            _world.Add(entity, Emitter.Create(_definitions[Emitters & 1], _seed++));
            var at = Position(Emitters);
            _world.Add(entity, new WorldTransform { Matrix = Matrix4x4.CreateTranslation(at.X, at.Y, 0f) });
            Emitters++;
        }
    }

    /// <summary>Advances every Emitter by <paramref name="seconds"/> in the Frame numbered <paramref name="frame"/>.</summary>
    public void Advance(double seconds, long frame) => ParticleSystems.Update(_world, null, _pool, _registry, seconds, frame, _frames);

    /// <summary>Releases the private World.</summary>
    public void Dispose() => _world.Dispose();

    private static EmitterDefinition Definition(string name, Vector4 colourA, Vector4 colourB)
    {
        var definition = new EmitterDefinition
        {
            Name = name,
            Looping = true,
            Duration = 1,
            Rate = StressLadder.ParticlesPerEmitter / Lifetime,
            MaxParticles = StressLadder.ParticlesPerEmitter,
            Lifetime = ParticleRange.Of(Lifetime),
            Speed = new ParticleRange(0.5f, 2f),
            Size = new ParticleRange(0.1f, 0.2f),
            Shape = EmitterShape.Sphere,
            ShapeSize = new Vector3(1.5f, 1.5f, 0f),
            Acceleration = new Vector3(0f, -0.4f, 0f),
            Space = ParticleSpace.World,
            Blend = ParticleBlend.Additive,
            StartColorA = colourA,
            StartColorB = colourB,
        };
        definition.Validate();
        return definition;
    }
}
