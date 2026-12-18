using System;
using System.Numerics;
using DotNetGE.EngineShaders;
using DotNetGE.Graphics;
using DotNetGE.Particles;
using DotNetGE.Renderer2D;
using DotNetGE.Rhi;
using DotNetGE.Transforms;

namespace Stress2D.Presentation;

/// <summary>What a <see cref="StressPresenter"/> drew in one Frame.</summary>
/// <param name="Sprites">The sprites of the picture: the swarm, the balls, the counter's backing and its glyphs.</param>
/// <param name="ParticleDraws">The Particle draws over the world.</param>
/// <param name="Glyphs">The counter's glyphs among the sprites.</param>
public readonly record struct StressFrameStats(int Sprites, int ParticleDraws, int Glyphs);

/// <summary>
/// The stress demo's picture (ADR 0045): the Game's <see cref="DrawItem"/>s drawn the way every Launcher draws them, into whatever backbuffer the Graphics Service has, over any Backend. The swarm and the balls are
/// <see cref="SpriteRenderer"/> sprites from the atlas of <see cref="StressContent"/>, in one pass that clears the target; the Particles of <see cref="StressEffects"/> go over them through the <see cref="ParticleRenderer"/>;
/// then the on-screen counter, a dark backing and one glyph sprite for each character, in a second sprite pass that keeps what is there. The shaders are the engine's own (<see cref="EngineShaderModules"/>).
/// </summary>
/// <remarks>
/// The camera shows 18 world units from top to bottom, centred on the origin, so the arena (x -16 to 16, y -9 to 9) fills a 16 by 9 target of 1280 by 720 at 40 pixels to a unit. Every list the frame builds (the sprites, the
/// cameras) is kept and reused, and grows only when a step of the ladder adds to the World, so a frame of a step that has stopped adding allocates nothing in this class.
/// </remarks>
public sealed class StressPresenter : IDisposable
{
    /// <summary>The world units from the top of the picture to the bottom.</summary>
    public const float ViewHeight = 18f;

    /// <summary>Layout of the counter, in world units: where its first character's left edge goes.</summary>
    public const float TextLeft = -15.6f;

    /// <summary>Layout of the counter, in world units: the top of its first line.</summary>
    public const float TextTop = 8.6f;

    /// <summary>Layout of the counter: the distance from one character to the next, a glyph and a pixel's gap.</summary>
    public const float Advance = 0.4f;

    /// <summary>Layout of the counter: the distance from one line to the next.</summary>
    public const float LineHeight = 0.7f;

    /// <summary>The most glyph sprites the counter has: its lines of <see cref="StressReadout.Columns"/> columns.</summary>
    public const int MaxGlyphs = StressReadout.LineCount * StressReadout.Columns;

    private const float PanelLeft = -15.8f;
    private const float PanelWidth = 18.4f;
    private const float PanelTop = 8.8f;
    private const float PanelHeight = (StressReadout.LineCount * LineHeight) + 0.3f;

    private static readonly Vector4 Sky = new(0.02f, 0.02f, 0.06f, 1f);
    private static readonly Vector4 Plain = new(0.9f, 0.95f, 1f, 1f);
    private static readonly Vector4 Good = new(0.5f, 1f, 0.6f, 1f);
    private static readonly Vector4 Bad = new(1f, 0.4f, 0.35f, 1f);
    private static readonly Vector4 Amber = new(1f, 0.8f, 0.3f, 1f);
    private static readonly Vector4 Backing = new(0f, 0f, 0f, 0.65f);

    private readonly SpriteRenderer _sprites;
    private readonly SpriteRenderer _hudSprites;
    private readonly ParticleRenderer _particles;
    private readonly StressContent _content;
    private readonly StressEffects _effects;
    private readonly bool _encodes;
    private readonly Vector4[] _ballTints;
    private readonly Vector4[] _text;
    private readonly SpriteCameraInput[] _worldCamera;
    private readonly SpriteCameraInput[] _hudCamera;
    private readonly ParticleCameraInput[] _particleCamera;
    private SpriteCandidate[] _candidates = new SpriteCandidate[1024 + MaxGlyphs + 1];
    private bool _disposed;

    /// <summary>Makes the Renderers on <paramref name="device"/>, for targets of <paramref name="format"/>.</summary>
    /// <param name="device">The Device the Graphics Service draws with.</param>
    /// <param name="format">The Service's <see cref="GraphicsService.BackbufferFormat"/>. When it does not encode (<see cref="StressColors.Encodes"/>), the clear colour and the tints are given encoded.</param>
    /// <param name="content">The baked art, loaded for the same format (<see cref="StressContent.Load"/>).</param>
    /// <param name="effects">The Particles, made for the same format (<see cref="StressEffects"/>).</param>
    public StressPresenter(Device device, TextureFormat format, StressContent content, StressEffects effects)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(effects);
        _content = content;
        _effects = effects;
        _encodes = StressColors.Encodes(format);
        _ballTints = [Tint(new Vector4(1f, 0.35f, 0.3f, 1f)), Tint(new Vector4(0.4f, 1f, 0.5f, 1f)), Tint(new Vector4(0.45f, 0.6f, 1f, 1f))];
        _text = [Tint(Plain), Tint(Good), Tint(Bad), Tint(Amber)];
        var camera = Camera.Orthographic(ViewHeight / 2f);
        camera.ClearColor = Tint(Sky);
        var transform = new WorldTransform { Matrix = Matrix4x4.Identity };
        _worldCamera = [new SpriteCameraInput(camera, transform, 1)];
        var hud = camera;
        hud.Flags = CameraFlags.None;
        _hudCamera = [new SpriteCameraInput(hud, transform, 1)];
        _particleCamera = [new ParticleCameraInput(camera, transform, 1)];
        _sprites = new SpriteRenderer(device, EngineShaderModules.Get(EngineShader.Sprite, device), format);

        // The counter has a Renderer of its own: a Sprite Renderer's Queue writes (the instances and the camera) are all made before the encoder runs, so a second Record on the same Renderer
        // in one encoder would overwrite the first's instances and the world would be drawn from the counter's.
        try
        {
            _hudSprites = new SpriteRenderer(device, EngineShaderModules.Get(EngineShader.Sprite, device), format);
        }
        catch
        {
            _sprites.Dispose();
            throw;
        }

        try
        {
            _particles = new ParticleRenderer(device, EngineShaderModules.Get(EngineShader.ParticleKernel, device), EngineShaderModules.Get(EngineShader.ParticleDraw, device), format, StressEffects.PoolBlocks);
        }
        catch
        {
            _hudSprites.Dispose();
            _sprites.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Records the picture of the Game as it is now into <paramref name="encoder"/>, over <paramref name="target"/>: the swarm and the balls, the Particles, then the counter. The caller finishes and submits the encoder.
    /// The Effects must have been advanced for the Frame.
    /// </summary>
    /// <param name="encoder">The Command Encoder to record into.</param>
    /// <param name="target">The texture to draw into: a render attachment of the format the Presenter was made for.</param>
    /// <param name="width">The target's width in pixels.</param>
    /// <param name="height">The target's height in pixels.</param>
    /// <param name="items">What the Game has to draw (<see cref="StressHost.Fill"/>).</param>
    /// <param name="readout">The counter's text.</param>
    public StressFrameStats Record(CommandEncoder encoder, TextureHandle target, uint width, uint height, DrawList items, StressReadout readout)
    {
        ArgumentNullException.ThrowIfNull(encoder);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(readout);
        ObjectDisposedException.ThrowIf(_disposed, this);
        var count = items.Count;
        if (count + MaxGlyphs + 1 > _candidates.Length)
        {
            Array.Resize(ref _candidates, Math.Max(_candidates.Length * 2, count + MaxGlyphs + 1));
        }

        var candidates = _candidates;
        var spans = items.Items;
        ulong entity = 1;
        for (var i = 0; i < count; i++)
        {
            var item = spans[i];
            var matrix = Matrix4x4.CreateTranslation(item.X, item.Y, 0f);
            candidates[i] = item.Kind == DrawKind.Swarmer
                ? new SpriteCandidate(entity++, matrix, _content.Swarm[item.Frame & (StressRules.FlipbookFrames - 1)], Vector4.One, 0, 0, SpriteFlags.None, StressArt.SwarmPixelsPerUnit)
                : new SpriteCandidate(entity++, matrix, _content.Ball, _ballTints[item.Frame % _ballTints.Length], 1, 0, SpriteFlags.None, StressArt.BallPixelsPerUnit);
        }

        var renderTarget = new SpriteRenderTarget(target, width, height);
        var worldStats = _sprites.Record(encoder, renderTarget, _worldCamera, new ReadOnlySpan<SpriteCandidate>(candidates, 0, count));

        var particleDraws = 0;
        var frames = _effects.Frames;
        if (frames.Length > 0)
        {
            _particles.Simulate(encoder, frames);
            particleDraws = _particles.Draw(encoder, new ParticleRenderTarget(target, width, height), _particleCamera).Draws;
        }

        var used = count;
        var panelAt = new Vector2(PanelLeft + (PanelWidth / 2f), PanelTop - (PanelHeight / 2f));
        candidates[used++] = new SpriteCandidate(
            entity++,
            Matrix4x4.CreateScale(PanelWidth / StressArt.PanelSize, PanelHeight / StressArt.PanelSize, 1f) * Matrix4x4.CreateTranslation(panelAt.X, panelAt.Y, 0f),
            _content.Panel,
            Backing,
            2,
            0,
            SpriteFlags.None,
            StressArt.PanelPixelsPerUnit);
        var glyphs = 0;
        for (var line = 0; line < StressReadout.LineCount; line++)
        {
            var tint = _text[LineTint(readout, line)];
            var text = readout.Line(line);
            for (var column = 0; column < text.Length; column++)
            {
                var index = StressFont.IndexOf(text[column]);
                if (index < 0 || _content.Glyphs[index] is not { } glyph)
                {
                    continue;
                }

                var x = TextLeft + (column * Advance) + (StressFont.GlyphWidth / StressArt.GlyphPixelsPerUnit / 2f);
                var y = TextTop - (line * LineHeight) - (StressFont.GlyphHeight / StressArt.GlyphPixelsPerUnit / 2f);
                candidates[used++] = new SpriteCandidate(entity++, Matrix4x4.CreateTranslation(x, y, 0f), glyph, tint, 3, 0, SpriteFlags.None, StressArt.GlyphPixelsPerUnit);
                glyphs++;
            }
        }

        var hudStats = _hudSprites.Record(encoder, renderTarget, _hudCamera, new ReadOnlySpan<SpriteCandidate>(candidates, count, used - count));
        return new StressFrameStats(worldStats.Sprites + hudStats.Sprites, particleDraws, glyphs);
    }

    /// <summary>Releases the Renderers. The caller waits for the GPU first.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _particles.Dispose();
        _hudSprites.Dispose();
        _sprites.Dispose();
    }

    private static int LineTint(StressReadout readout, int line) => line switch
    {
        1 => readout.FrameOver ? 2 : 1,
        3 => readout.Outcome switch
        {
            ReadoutOutcome.Met => 1,
            ReadoutOutcome.NotMet => 2,
            ReadoutOutcome.NotReached => 3,
            _ => 0,
        },
        _ => 0,
    };

    private Vector4 Tint(Vector4 linear) => _encodes ? linear : StressColors.Encode(linear);
}
