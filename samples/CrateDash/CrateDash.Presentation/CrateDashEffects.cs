using System;
using System.Collections.Generic;
using System.Numerics;
using DotNetGE.Ecs;
using DotNetGE.Particles;
using DotNetGE.Transforms;

namespace CrateDash.Presentation;

/// <summary>
/// The Particles of Crate Dash, as a Game's code would run them (ADR 0014) but kept out of the Game: a burst of gold sparks where the Hero collects a crate. The Game's World, which a Recording hashes, is
/// left exactly as the rules made it; the Emitters live in a private World of their own, advanced on the CPU from the Definition alone (<see cref="ParticleSystems.Update"/>), so which Particles
/// are alive and where depends only on when the bursts were set off and how much time has passed since, and a picture of them can be taken on any machine. The GPU half is the <see cref="ParticleRenderer"/> of
/// a <see cref="CrateDashPresenter"/>, which is handed <see cref="Frames"/> each Frame.
/// </summary>
public sealed class CrateDashEffects : IDisposable
{
    /// <summary>The Particle pool's blocks of 64 slots: a burst takes one, and a few can overlap.</summary>
    public const int PoolBlocks = 16;

    /// <summary>How many sparks a burst throws.</summary>
    public const int SparksPerBurst = 40;

    /// <summary>The longest a spark lives, in seconds: a burst is over (and its Emitter gone) a little after this.</summary>
    public const float LongestSpark = 0.6f;

    private readonly EmitterRegistry _registry = new();
    private readonly ParticlePool _pool = new(PoolBlocks);
    private readonly List<ParticleEmitterFrame> _frames = [];
    private readonly CommandBuffer _commands = new();
    private readonly World _world = new();
    private readonly EmitterHandle _burst;
    private uint _seed = 1;
    private int _seenCollected = -1;

    private readonly List<ParticleEmitterFrame[]>? _history;

    /// <summary>Makes the Effects with their one Definition registered.</summary>
    /// <param name="keepHistory">True to keep every Frame that has gone by in <see cref="History"/>, for a Case that draws one Frame of a session it did not draw as it went. A Launcher keeps none.</param>
    /// <param name="encodedColors">True when the target does not encode the linear values the shaders write (<see cref="CrateDashColors.Encodes"/> is false for its format), so the sparks' colours are given encoded.</param>
    public CrateDashEffects(bool keepHistory = false, bool encodedColors = false)
    {
        _history = keepHistory ? [] : null;
        Vector4 Colour(Vector4 linear) => encodedColors ? CrateDashColors.Encode(linear) : linear;
        _burst = _registry.Register(new EmitterDefinition
        {
            Name = "crate-dash-collect",
            Duration = 0.05f,
            Bursts = [new ParticleBurst(0, SparksPerBurst)],
            MaxParticles = 64,
            Lifetime = new ParticleRange(0.35f, LongestSpark),
            Speed = new ParticleRange(3f, 6.5f),
            Size = new ParticleRange(0.18f, 0.3f),
            Rotation = new ParticleRange(0f, 3f),
            AngularVelocity = new ParticleRange(-6f, 6f),
            StartColorA = Colour(new Vector4(1f, 0.85f, 0.25f, 1f)),
            StartColorB = Colour(new Vector4(1f, 1f, 0.7f, 1f)),
            Shape = EmitterShape.Cone,
            ShapeSize = new Vector3(0.1f, 1.2f, 0f),
            Space = ParticleSpace.World,
            Acceleration = new Vector3(0f, -9f, 0f),
            Drag = 0.5f,
            SizeOverLife = new ParticleCurve([new ParticleCurveKey(0f, 1f), new ParticleCurveKey(1f, 0.25f)]),
            ColorOverLife = new ParticleGradient([new ParticleGradientKey(0f, Vector4.One), new ParticleGradientKey(0.7f, Vector4.One), new ParticleGradientKey(1f, new Vector4(1f, 1f, 1f, 0f))]),
            Blend = ParticleBlend.Alpha,
        });
    }

    /// <summary>What the Particle Renderer needs of each Emitter that is alive, as of the last <see cref="Advance"/>.</summary>
    public IReadOnlyList<ParticleEmitterFrame> Frames => _frames;

    /// <summary>The <see cref="Frames"/> of every Frame before the last <see cref="Advance"/>, oldest first, that had an Emitter alive (empty unless the Effects were made to keep history).</summary>
    public IReadOnlyList<ParticleEmitterFrame[]> History => _history ?? (IReadOnlyList<ParticleEmitterFrame[]>)[];

    /// <summary>The Emitters that are alive: a burst is one until its sparks have died.</summary>
    public int ActiveBursts { get; private set; }

    /// <summary>How many bursts have been set off in all.</summary>
    public int BurstsSetOff { get; private set; }

    /// <summary>The slices of the pool the Emitters hold.</summary>
    public ParticlePool Pool => _pool;

    /// <summary>
    /// Looks at the Game after a Frame and sets off a burst at the Hero when its score has gone up since the last look: that is what collecting a crate is. The first look only learns the score, and a
    /// score that went down (a restart) is learned too, with no burst.
    /// </summary>
    public void Observe(CrateDashHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        var hero = host.FindHero();
        if (hero.IsNull)
        {
            return;
        }

        var collected = host.Game.World.Get<Hero>(hero).Collected;
        if (_seenCollected >= 0 && collected > _seenCollected)
        {
            foreach (var visual in host.Visuals())
            {
                if (visual.Kind == VisualKind.Hero)
                {
                    Burst(visual.X, visual.Y);
                    break;
                }
            }
        }

        _seenCollected = collected;
    }

    /// <summary>Sets off a burst of sparks at a point of the world (in world units).</summary>
    public void Burst(float x, float y)
    {
        var entity = _world.Create();
        _world.Add(entity, Emitter.Create(_burst, _seed++, destroyOnComplete: true));
        _world.Add(entity, new WorldTransform { Matrix = Matrix4x4.CreateTranslation(x, y, 0f) });
        BurstsSetOff++;
    }

    /// <summary>Advances every Emitter by <paramref name="seconds"/> in the Frame numbered <paramref name="frame"/>, and gives the finished ones back to the pool.</summary>
    public void Advance(double seconds, long frame)
    {
        if (_history is not null && _frames.Count > 0)
        {
            _history.Add(_frames.ToArray());
        }

        _commands.Clear();
        ParticleSystems.Update(_world, _commands, _pool, _registry, seconds, frame, _frames);
        _world.Apply(_commands);
        ActiveBursts = _frames.Count;
    }

    /// <summary>Releases the private World.</summary>
    public void Dispose() => _world.Dispose();
}
