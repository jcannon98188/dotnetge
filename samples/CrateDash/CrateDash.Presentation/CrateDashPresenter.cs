using System;
using System.Collections.Generic;
using System.Numerics;
using DotNetGE.EngineShaders;
using DotNetGE.Graphics;
using DotNetGE.Gui;
using DotNetGE.Gui.Renderer;
using DotNetGE.Particles;
using DotNetGE.Renderer2D;
using DotNetGE.Rhi;
using DotNetGE.Transforms;

namespace CrateDash.Presentation;

/// <summary>What a <see cref="CrateDashPresenter"/> drew in one Frame.</summary>
/// <param name="Sprites">The sprites of the world (a wall is a block of one-unit tiles, so there are more sprites than Visuals).</param>
/// <param name="ParticleDraws">The Particle Emitters drawn over the world.</param>
/// <param name="GuiCommands">The draw commands of the HUD.</param>
/// <param name="MissingGlyphs">The glyphs the HUD's text needed that were not in the font's atlas yet (they appear a Frame later).</param>
public readonly record struct CrateDashFrameStats(int Sprites, int ParticleDraws, int GuiCommands, int MissingGlyphs);

/// <summary>
/// Crate Dash's picture (ADR 0010, ADR 0012, ADR 0014; engine-v1-build/59): the Game's World drawn the way every Launcher draws it, into whatever backbuffer the Graphics Service has, over any Backend. The world
/// is one <see cref="SpriteRenderer"/> sprite for each <see cref="Visual"/> of the Game (a wall is a row or column of one-unit brick tiles) from the atlas of <see cref="CrateDashContent"/>, then the Particles of
/// <see cref="CrateDashEffects"/> by the <see cref="ParticleRenderer"/>, then the Game's own HUD (its restart button and two bars) laid out by the real layout pass, styled by the GUI Service's built-in dark Theme
/// and drawn by the <see cref="GuiRenderer"/>. The shaders are the engine's own (<see cref="EngineShaderModules"/>), so a Launcher supplies none.
/// </summary>
/// <remarks>
/// The camera shows 14 world units from top to bottom, centred on x 0 and y 6, so the arena (x -11 to 11, y -1 to 11) fills the bottom 12 units and the top two are the HUD's strip over the sky. At 20 pixels
/// to a unit (a 440 by 280 target) a world point (x, y) lands on column 220 + 20 x and row 260 - 20 y; every sprite is placed with its centre on a whole pixel of the art, so each edge falls on a boundary
/// of the art's pixels and, drawn at a whole multiple of 20 pixels to a unit, on a pixel boundary of the target, whatever the rasterizer. The HUD is drawn at the Surface's display scale.
/// </remarks>
public sealed class CrateDashPresenter : IDisposable
{
    /// <summary>The world units from the top of the picture to the bottom.</summary>
    public const float WorldHeight = 14f;

    /// <summary>The camera's centre in world units.</summary>
    public static readonly Vector2 CameraCentre = new(0f, 6f);

    /// <summary>The camera's clear color as linear floats: a sky blue that an sRGB target stores as (63, 124, 188).</summary>
    public static readonly Vector4 Sky = new(0.05f, 0.2f, 0.5f, 1f);

    private const int Ppu = CrateDashArt.PixelsPerUnit;
    private const string RestartLabel = "Restart";

    private readonly SpriteRenderer _sprites;
    private readonly ParticleRenderer _particles;
    private readonly GuiRenderer _gui;
    private readonly CrateDashContent _content;
    private readonly CrateDashEffects _effects;
    private readonly bool _hasFont;
    private readonly bool _encodes;
    private readonly List<SpriteCandidate> _candidates = [];
    private readonly List<GuiDrawCommand> _commands = [];
    private bool _labelled;
    private bool _disposed;

    /// <summary>Makes the Renderers on <paramref name="device"/>, for targets of <paramref name="format"/>.</summary>
    /// <param name="device">The Device the Graphics Service draws with.</param>
    /// <param name="format">The Service's <see cref="GraphicsService.BackbufferFormat"/>. When it does not encode (<see cref="CrateDashColors.Encodes"/>), the sky and the HUD are drawn encoded by hand.</param>
    /// <param name="content">The baked art, loaded for the same format (<see cref="CrateDashContent.Load"/>).</param>
    /// <param name="effects">The Particles, made for the same format (<see cref="CrateDashEffects"/>).</param>
    /// <param name="font">The bytes of a TrueType font for the HUD's text, or null for none (the button then has no label).</param>
    public CrateDashPresenter(Device device, TextureFormat format, CrateDashContent content, CrateDashEffects effects, ReadOnlyMemory<byte>? font = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(effects);
        _content = content;
        _effects = effects;
        _hasFont = font is { Length: > 0 };
        _encodes = CrateDashColors.Encodes(format);
        var fonts = new GuiFonts();
        if (font is { Length: > 0 } bytes)
        {
            fonts.Add(0, bytes.ToArray());
        }

        _sprites = new SpriteRenderer(device, EngineShaderModules.Get(EngineShader.Sprite, device), format);
        try
        {
            _particles = new ParticleRenderer(device, EngineShaderModules.Get(EngineShader.ParticleKernel, device), EngineShaderModules.Get(EngineShader.ParticleDraw, device), format, CrateDashEffects.PoolBlocks);
            try
            {
                _gui = new GuiRenderer(device, EngineShaderModules.Get(EngineShader.Gui, device), format, fonts, 1 << 22);
            }
            catch
            {
                _particles.Dispose();
                throw;
            }
        }
        catch
        {
            _sprites.Dispose();
            throw;
        }
    }

    /// <summary>The column of the world's x, as a whole pixel of the art (half a pixel rounds up), in world units: where a sprite's centre goes.</summary>
    public static float Snap(float coordinate) => MathF.Floor((coordinate * Ppu) + 0.5f) / Ppu;

    /// <summary>
    /// Records the picture of the Game as it is now into <paramref name="encoder"/>, over <paramref name="target"/>: the sky and the world, the Particles, then the HUD. The caller finishes and submits the encoder.
    /// The Effects must have been advanced for the Frame; the Game's World must have had its layout pass run (it is a System of the Game).
    /// </summary>
    /// <param name="encoder">The Command Encoder to record into.</param>
    /// <param name="target">The texture to draw into: a render attachment of the format the Presenter was made for.</param>
    /// <param name="width">The target's width in pixels.</param>
    /// <param name="height">The target's height in pixels.</param>
    /// <param name="displayScale">Physical pixels to a logical unit of the HUD; 0 counts as 1.</param>
    /// <param name="host">The Game.</param>
    public CrateDashFrameStats Record(CommandEncoder encoder, TextureHandle target, uint width, uint height, float displayScale, CrateDashHost host)
    {
        ArgumentNullException.ThrowIfNull(encoder);
        ArgumentNullException.ThrowIfNull(host);
        ObjectDisposedException.ThrowIf(_disposed, this);
        var world = host.Game.World;
        if (_hasFont && !_labelled && world.IsAlive(host.RestartButton))
        {
            // The label is presentation, added here and not by the Game, so a Recording of the Game without a screen hashes the same World as a Game with one.
            world.Add(host.RestartButton, new GuiText { Text = world.Text.Create(RestartLabel) });
            _labelled = true;
        }

        _candidates.Clear();
        ulong entity = 1;
        foreach (var visual in host.Visuals())
        {
            switch (visual.Kind)
            {
                case VisualKind.Wall:
                    // A wall is a block of one-unit tiles: the Visual's rectangle is a whole number of units on each side.
                    var columns = (int)MathF.Round(visual.HalfWidth * 2);
                    var rows = (int)MathF.Round(visual.HalfHeight * 2);
                    for (var j = 0; j < rows; j++)
                    {
                        for (var i = 0; i < columns; i++)
                        {
                            Place(_content.Wall, entity++, visual.X - visual.HalfWidth + 0.5f + i, visual.Y - visual.HalfHeight + 0.5f + j, 0);
                        }
                    }

                    break;
                case VisualKind.Crate:
                    Place(_content.Crate, entity++, Snap(visual.X), Snap(visual.Y), 1);
                    break;
                default:
                    Place(_content.Hero, entity++, Snap(visual.X), Snap(visual.Y), 2);
                    break;
            }
        }

        var camera = Camera.Orthographic(WorldHeight / 2f);
        camera.ClearColor = _encodes ? Sky : CrateDashColors.Encode(Sky);
        camera.LayerMask = 1u << 0;
        var cameraTransform = new WorldTransform { Matrix = Matrix4x4.CreateTranslation(CameraCentre.X, CameraCentre.Y, 0f) };
        var spriteStats = _sprites.Record(encoder, new SpriteRenderTarget(target, width, height), [new SpriteCameraInput(camera, cameraTransform, 1)], _candidates.ToArray());

        var particleDraws = 0;
        if (_effects.Frames.Count > 0)
        {
            Simulate(encoder, _effects.Frames);
            particleDraws = _particles.Draw(encoder, new ParticleRenderTarget(target, width, height), [new ParticleCameraInput(camera, cameraTransform, 1)]).Draws;
        }

        _commands.Clear();
        var scale = displayScale > 0f ? displayScale : 1f;
        GuiDrawList.Build(world, host.Gui.Themes, scale, _commands);
        if (!_encodes)
        {
            for (var i = 0; i < _commands.Count; i++)
            {
                _commands[i] = _commands[i] with { Color = CrateDashColors.Encode(_commands[i].Color) };
            }
        }

        var guiStats = _gui.Record(encoder, new GuiRenderTarget(target, width, height), _commands.ToArray(), world, _content.Assets);
        return new CrateDashFrameStats(spriteStats.Sprites, particleDraws, _commands.Count, guiStats.MissingGlyphs);
    }

    /// <summary>
    /// Records the GPU half of the Particles' Frame (<see cref="CrateDashEffects.Frames"/> is what <see cref="Record"/> hands it) into <paramref name="encoder"/> without drawing. The GPU pool is integrated a Frame at a time,
    /// so a picture of the Particles at a Frame needs every Frame before it simulated too: a Launcher gets that by recording every Frame, and a Case that only draws one replays <see cref="CrateDashEffects.History"/> through
    /// this, each Frame in an encoder of its own that it submits before the next.
    /// </summary>
    /// <param name="encoder">The Command Encoder to record into.</param>
    /// <param name="emitters">What the Particle Renderer needs of each Emitter alive in the Frame.</param>
    public void Simulate(CommandEncoder encoder, IReadOnlyList<ParticleEmitterFrame> emitters)
    {
        ArgumentNullException.ThrowIfNull(encoder);
        ArgumentNullException.ThrowIfNull(emitters);
        ObjectDisposedException.ThrowIf(_disposed, this);
        var frames = new ParticleEmitterFrame[emitters.Count];
        for (var i = 0; i < frames.Length; i++)
        {
            frames[i] = emitters[i];
        }

        _particles.Simulate(encoder, frames);
    }

    /// <summary>Releases the Renderers. The caller waits for the GPU first.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _gui.Dispose();
        _particles.Dispose();
        _sprites.Dispose();
    }

    private void Place(DotNetGE.Graphics.SpriteAsset asset, ulong entity, float x, float y, int sortLayer) =>
        _candidates.Add(new SpriteCandidate(entity, Matrix4x4.CreateTranslation(x, y, 0f), asset, Vector4.One, sortLayer, 0, SpriteFlags.None, Ppu));
}
