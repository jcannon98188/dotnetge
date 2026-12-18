using System;
using System.Numerics;
using DotNetGE.Animation;
using DotNetGE.Ecs;
using DotNetGE.EngineShaders;
using DotNetGE.Graphics;
using DotNetGE.Renderer2D;
using DotNetGE.Renderer3D;
using DotNetGE.Rhi;
using DotNetGE.Transforms;

namespace Stress3D.Presentation;

/// <summary>What the on-screen counter shows: the Game's level and its counts, the Renderer's draw calls of the previous picture and the meter's frame time and verdict.</summary>
/// <param name="Level">The level, 0 to <see cref="Levels.Highest"/>.</param>
/// <param name="Instances">The mesh instances the Game asks for.</param>
/// <param name="Characters">How many of them are skinned characters.</param>
/// <param name="Draws">The Renderer's draw calls (lit and shadow) of the picture before this one.</param>
/// <param name="MeanMs">The mean frame time over the meter's window, in milliseconds.</param>
/// <param name="WorstMs">The worst frame time in the window, in milliseconds.</param>
/// <param name="Samples">How many frames the meter holds; below half a window there is no verdict.</param>
/// <param name="Broken">True when the budget is broken.</param>
public readonly record struct StressReadout(int Level, int Instances, int Characters, int Draws, double MeanMs, double WorstMs, int Samples, bool Broken);

/// <summary>What a <see cref="StressPresenter"/> drew in one Frame.</summary>
/// <param name="Instances">The mesh instances it gave the Renderer, ground, props and characters.</param>
/// <param name="Characters">How many of them were skinned characters.</param>
/// <param name="Meshes">What the 3D Renderer says it drew: its passes, its draw calls and instances, lit and in the shadow map.</param>
/// <param name="Sprites">The sprites of the counter.</param>
public readonly record struct StressFrameStats(int Instances, int Characters, MeshRenderStats Meshes, int Sprites)
{
    /// <summary>The draw calls of the picture, lit and shadow.</summary>
    public int Draws => Meshes.Draws + Meshes.ShadowDraws;
}

/// <summary>
/// The 3D stress demo's picture (ADR 0044), the same on every Backend: the Game's props and characters drawn by the 3D Renderer into whatever backbuffer the Graphics Service has (a shadowed sun and an
/// ambient sky, tone-mapped from the floating-point target), then the counter over it by the 2D Renderer. The camera goes round the arena by the Game's own clock, and every pose is a function of the Game's
/// tick, so the picture is a function of the World. The shaders are the engine's own (<see cref="EngineShaderModules"/>), so a Launcher supplies none.
/// </summary>
/// <remarks>
/// <para>
/// The Presenter keeps one candidate array for the Renderer: the ground, then the props by number, then the characters by number. The props are written when the World's props change (a level change) and the
/// characters every Frame, from the World's chunks, so in a steady state a Frame allocates nothing: the candidates, the eight walk poses (the crowd shares them by number), the lights, the counter's sprites
/// and its text are all made once.
/// </para>
/// </remarks>
public sealed class StressPresenter : IDisposable
{
    /// <summary>How many poses the crowd shares: character <c>n</c> uses pose <c>n % 8</c>, each a walk cycle an eighth of a second further on.</summary>
    public const int PoseCount = 8;

    /// <summary>The sky the ground ends in, as linear floats.</summary>
    public static readonly Vector4 Sky = new(0.30f, 0.46f, 0.72f, 1f);

    /// <summary>The sun's direction of travel.</summary>
    public static readonly Vector3 SunDirection = Vector3.Normalize(new Vector3(-0.45f, -1f, -0.3f));

    /// <summary>The sun's colour: brighter than 1 in every channel, so the tone mapping has something to do.</summary>
    public static readonly Vector3 SunColor = new(3.0f, 2.8f, 2.4f);

    /// <summary>The sky's ambient light.</summary>
    public static readonly Vector3 AmbientColor = new(0.45f, 0.55f, 0.75f);

    /// <summary>The distance of the camera from the arena's centre along the ground, in metres.</summary>
    public const float OrbitRadius = 82f;

    /// <summary>The height of the camera, in metres.</summary>
    public const float OrbitHeight = 46f;

    private const int HudSprites = 640;
    private const ulong WalkerEntityBase = 1_000_000;

    private readonly MeshRenderer _meshes;
    private readonly SpriteRenderer _sprites;
    private readonly StressContent _content;
    private readonly MeshCandidate[] _candidates = new MeshCandidate[1 + Levels.MaxInstances];
    private readonly MeshLight[] _lights;
    private readonly SkeletonPose[] _poses;
    private readonly SpriteCandidate[] _hud = new SpriteCandidate[HudSprites];
    private readonly char[] _text = new char[64];
    private int _propCount;
    private int _propsStamp = -1;
    private int _hudCount;
    private bool _disposed;

    /// <summary>Makes the Renderers on <paramref name="device"/>, for targets of <paramref name="format"/>.</summary>
    /// <param name="device">The Device the Graphics Service draws with.</param>
    /// <param name="format">The Service's <see cref="GraphicsService.BackbufferFormat"/>.</param>
    /// <param name="pool">The Service's transient textures, which the 3D Renderer's shadow map and floating-point target come from.</param>
    /// <param name="content">The baked art, loaded onto the same Device (<see cref="StressContent.Load"/>).</param>
    /// <param name="shadowMapSize">The side of the shadow map in texels.</param>
    public StressPresenter(Device device, TextureFormat format, TransientTexturePool pool, StressContent content, uint shadowMapSize = 2048)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(pool);
        ArgumentNullException.ThrowIfNull(content);
        _content = content;
        _meshes = new MeshRenderer(
            device,
            EngineShaderModules.Get(EngineShader.Pbr, device),
            EngineShaderModules.Get(EngineShader.Shadow, device),
            EngineShaderModules.Get(EngineShader.ToneMap, device),
            format,
            pool,
            shadowMapSize,
            EngineShaderModules.Get(EngineShader.PbrSkinned, device),
            EngineShaderModules.Get(EngineShader.ShadowSkinned, device));
        try
        {
            _sprites = new SpriteRenderer(device, EngineShaderModules.Get(EngineShader.Sprite, device), format);
        }
        catch
        {
            _meshes.Dispose();
            throw;
        }

        _lights =
        [
            new(MeshLightKind.Ambient, Vector3.Zero, Vector3.Zero, AmbientColor, 0, false),
            new(MeshLightKind.Directional, Vector3.Zero, SunDirection, SunColor, 0, true),
        ];
        _poses = new SkeletonPose[PoseCount];
        for (var i = 0; i < PoseCount; i++)
        {
            _poses[i] = new SkeletonPose(content.Skeleton);
        }

        _candidates[0] = new MeshCandidate(1, Matrix4x4.Identity, content.Ground, null, 0, MeshInstanceFlags.NoCastShadows);
    }

    /// <summary>The 3D Renderer, for a Launcher that wants to say what it was built with.</summary>
    public MeshRenderer Meshes => _meshes;

    /// <summary>Where the camera stands when the Game's orbit is <paramref name="orbit"/> radians: the inverse of its view.</summary>
    public static Matrix4x4 CameraWorld(float orbit)
    {
        var eye = new Vector3(MathF.Cos(orbit) * OrbitRadius, OrbitHeight, MathF.Sin(orbit) * OrbitRadius);
        Matrix4x4.Invert(Matrix4x4.CreateLookAt(eye, new Vector3(0, 1.5f, 0), Vector3.UnitY), out var world);
        return world;
    }

    /// <summary>The model matrix of a prop: its scale, its turn about the vertical and its place on the ground.</summary>
    public static Matrix4x4 PropMatrix(float x, float z, float yaw, float scale) =>
        Matrix4x4.CreateScale(scale) * Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(x, 0, z);

    /// <summary>
    /// The model matrix of a walker: it faces along the way it walks. Direction 0 is +X and each step turns an eighth toward +Z; the figure faces +Z in its own space, which a turn of
    /// <c>pi/2 - direction pi/4</c> about the vertical sends along that heading.
    /// </summary>
    public static Matrix4x4 WalkerMatrix(float x, float z, int direction) =>
        Matrix4x4.CreateScale(WalkerScale) * Matrix4x4.CreateRotationY((MathF.PI / 2) - (direction * (MathF.PI / 4))) * Matrix4x4.CreateTranslation(x, 0, z);

    /// <summary>
    /// How much larger than life the characters are drawn: the arena is 128 metres across and the camera 100 metres off, so a figure of its own 2.45 metres would be a few pixels. Only the drawing is scaled: the
    /// Game's positions and directions are untouched.
    /// </summary>
    public const float WalkerScale = 2.5f;

    /// <summary>
    /// Records the picture of the Game as it is now into <paramref name="encoder"/>, over <paramref name="target"/>: the arena and its crowd, then the counter. The caller finishes and submits the encoder.
    /// </summary>
    /// <param name="encoder">The Command Encoder to record into.</param>
    /// <param name="target">The texture to draw into: a render attachment of the format the Presenter was made for.</param>
    /// <param name="width">The target's width in pixels.</param>
    /// <param name="height">The target's height in pixels.</param>
    /// <param name="world">The Game's World.</param>
    /// <param name="readout">What the counter shows; pass <see langword="null"/> for a picture with no counter.</param>
    public StressFrameStats Record(CommandEncoder encoder, TextureHandle target, uint width, uint height, World world, in StressReadout? readout)
    {
        ArgumentNullException.ThrowIfNull(encoder);
        ArgumentNullException.ThrowIfNull(world);
        ObjectDisposedException.ThrowIf(_disposed, this);
        var stage = world.GetResource<Stage>();
        var characters = Gather(world, in stage, out var count);

        var camera = Camera.Perspective(MathF.PI / 3, 0.5f, 400f);
        camera.ClearColor = Sky;
        var meshStats = _meshes.Record(
            encoder,
            new MeshRenderTarget(target, width, height),
            [new MeshCameraInput(camera, new WorldTransform { Matrix = CameraWorld(stage.Orbit) }, 1)],
            _candidates.AsSpan(0, count),
            _lights);
        var spriteCount = 0;
        if (readout is { } shown)
        {
            Hud(in shown, width, height);
            var hudCamera = Camera.Orthographic(height / 2f);
            hudCamera.Flags = CameraFlags.None;
            hudCamera.Order = 1;
            var spriteStats = _sprites.Record(
                encoder,
                new SpriteRenderTarget(target, width, height),
                [new SpriteCameraInput(hudCamera, new WorldTransform { Matrix = Matrix4x4.CreateTranslation(width / 2f, height / 2f, 0) }, 2)],
                _hud.AsSpan(0, _hudCount));
            spriteCount = spriteStats.Sprites;
        }
        return new StressFrameStats(count, characters, meshStats, spriteCount);
    }

    /// <summary>Releases the Renderers. The caller waits for the GPU first.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _sprites.Dispose();
        _meshes.Dispose();
    }

    // The World -----------------------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Fills the candidate array from the World: the props when they have changed, the characters always. Returns the number of characters and the number of candidates in use.
    /// </summary>
    internal int Gather(World world, in Stage stage, out int count)
    {
        var props = 0;
        var walkers = 0;
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            var hasProp = archetype.Has(Prop.Descriptor);
            var hasWalker = archetype.Has(Walker.Descriptor);
            if (!hasProp && !hasWalker)
            {
                continue;
            }

            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.GetChunk(c);
                props += hasProp ? chunk.Count : 0;
                walkers += hasWalker ? chunk.Count : 0;
            }
        }

        // The props are rewritten when their number or the Game's count of level changes has moved: a level change makes and removes props, and nothing else does.
        var stamp = (stage.Changes * 65536) + props;
        if (stamp != _propsStamp)
        {
            _propsStamp = stamp;
            _propCount = props;
            WriteProps(world);
        }
        PoseTheCrowd(in stage);
        WriteWalkers(world);
        count = 1 + _propCount + walkers;
        return walkers;
    }

    private void WriteProps(World world)
    {
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (!archetype.Has(Prop.Descriptor))
            {
                continue;
            }

            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                var column = archetype.GetChunk(c).GetColumn<Prop>();
                for (var i = 0; i < column.Length; i++)
                {
                    ref readonly var prop = ref column[i];
                    _candidates[1 + prop.Index] = new MeshCandidate(
                        (ulong)prop.Index + 2,
                        PropMatrix(prop.X, prop.Z, prop.Yaw, prop.Scale),
                        _content.Props[prop.Kind],
                        null,
                        0,
                        MeshInstanceFlags.None);
                }
            }
        }
    }

    private void PoseTheCrowd(in Stage stage)
    {
        var cycle = stage.Tick / (double)StressRules.Hz;
        for (var i = 0; i < PoseCount; i++)
        {
            var time = (cycle + (i / (double)PoseCount)) % StressArt.ClipSeconds;
            _poses[i].Evaluate([new PoseLayer(_content.Walk, time, 1f)]);
        }
    }

    private void WriteWalkers(World world)
    {
        var first = 1 + _propCount;
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (!archetype.Has(Walker.Descriptor))
            {
                continue;
            }

            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                var column = archetype.GetChunk(c).GetColumn<Walker>();
                for (var i = 0; i < column.Length; i++)
                {
                    ref readonly var walker = ref column[i];
                    _candidates[first + walker.Index] = new MeshCandidate(
                        WalkerEntityBase + (ulong)walker.Index,
                        WalkerMatrix(walker.X, walker.Z, walker.Direction),
                        _content.Walker,
                        null,
                        0,
                        MeshInstanceFlags.None,
                        new MeshDeformation(_content.Skin, _poses[walker.Index % PoseCount].Skin, default));
                }
            }
        }
    }

    // The counter ---------------------------------------------------------------------------------------------------------------------------------------------------

    private static readonly Vector4 s_panel = new(0.02f, 0.03f, 0.05f, 0.62f);
    private static readonly Vector4 s_text = new(0.92f, 0.94f, 1f, 1f);
    private static readonly Vector4 s_good = new(0.18f, 0.85f, 0.35f, 1f);
    private static readonly Vector4 s_bad = new(1f, 0.22f, 0.16f, 1f);
    private static readonly Vector4 s_wait = new(0.6f, 0.62f, 0.7f, 1f);

    internal void Hud(in StressReadout r, uint width, uint height)
    {
        _hudCount = 0;
        // The counter is a panel in the top left corner: seven lines of text, a row of boxes for the level and a bar for the frame time against the budget. A pixel of the font is `scale` pixels of the target.
        var scale = Math.Clamp((int)(height / 190), 2, 6);
        var margin = 2 * scale;
        var lineHeight = 8 * scale;
        var panelWidth = (30 * 4 * scale) + (2 * margin);
        var panelHeight = (9 * lineHeight) + (2 * margin);
        var left = margin * 2;
        var top = height - (margin * 2);
        Solid(left, top - panelHeight, panelWidth, panelHeight, s_panel, 0);

        var x = left + margin;
        var y = top - margin;
        var verdict = r.Samples < FrameMeter.Window / 2 ? s_wait : (r.Broken ? s_bad : s_good);

        var n = Put(0, "LEVEL ");
        n = PutInt(n, r.Level + 1);
        n = Put(n, "/");
        n = PutInt(n, Levels.Count);
        Line(n, x, y, scale, s_text);
        y -= lineHeight;

        n = Put(0, "INSTANCES ");
        n = PutInt(n, r.Instances);
        Line(n, x, y, scale, s_text);
        y -= lineHeight;

        n = Put(0, "CHARACTERS ");
        n = PutInt(n, r.Characters);
        Line(n, x, y, scale, s_text);
        y -= lineHeight;

        n = Put(0, "DRAWS ");
        n = PutInt(n, r.Draws);
        Line(n, x, y, scale, s_text);
        y -= lineHeight;

        n = Put(0, "FRAME ");
        n = r.Samples == 0 ? Put(n, "--") : PutTenths(n, r.MeanMs);
        n = Put(n, " MS");
        Line(n, x, y, scale, verdict);
        y -= lineHeight;

        n = Put(0, "WORST ");
        n = r.Samples == 0 ? Put(n, "--") : PutTenths(n, r.WorstMs);
        n = Put(n, " MS");
        Line(n, x, y, scale, s_text);
        y -= lineHeight;

        n = Put(0, "BUDGET ");
        n = PutTenths(n, Budget.FrameMs);
        n = Put(n, r.Samples < FrameMeter.Window / 2 ? " WAIT" : (r.Broken ? " BROKEN" : " OK"));
        Line(n, x, y, scale, verdict);
        y -= lineHeight;

        // The level: a box a level, filled up to this one.
        var box = 4 * scale;
        for (var i = 0; i < Levels.Count; i++)
        {
            var lit = i <= r.Level;
            Solid(x + (i * (box + scale)), y - box, box, box, lit ? s_text : new Vector4(0.25f, 0.27f, 0.33f, 1f), 1);
        }

        y -= lineHeight;

        // The frame time against the budget: the bar is two budgets long, its mark is where one budget ends.
        var barWidth = 28 * 4 * scale;
        var filled = r.Samples == 0 ? 0 : (int)Math.Min(barWidth, barWidth * r.MeanMs / (2 * Budget.FrameMs));
        Solid(x, y - box, barWidth, box, new Vector4(0.15f, 0.16f, 0.2f, 1f), 1);
        Solid(x, y - box, filled, box, verdict, 2);
        Solid(x + (barWidth / 2) - (scale / 2), y - box - scale, scale, box + (2 * scale), s_text, 3);
    }

    private int Put(int at, ReadOnlySpan<char> text)
    {
        text.CopyTo(_text.AsSpan(at));
        return at + text.Length;
    }

    private int PutInt(int at, int value)
    {
        var digits = 1;
        for (var v = value; v >= 10; v /= 10)
        {
            digits++;
        }

        for (var i = digits - 1; i >= 0; i--)
        {
            _text[at + i] = (char)('0' + (value % 10));
            value /= 10;
        }

        return at + digits;
    }

    private int PutTenths(int at, double value)
    {
        var tenths = (int)Math.Round(Math.Max(0, value) * 10);
        at = PutInt(at, tenths / 10);
        _text[at++] = '.';
        _text[at++] = (char)('0' + (tenths % 10));
        return at;
    }

    private void Line(int length, float x, float top, int scale, Vector4 tint)
    {
        for (var i = 0; i < length; i++)
        {
            var c = _text[i];
            if (c >= 128 || _content.Glyphs[c] is not { } glyph || _hudCount >= HudSprites)
            {
                continue;
            }

            var centre = new Vector2(x + (i * 4 * scale) + (1.5f * scale), top - (2.5f * scale));
            _hud[_hudCount++] = new SpriteCandidate(
                (ulong)(_hudCount + 1),
                Matrix4x4.CreateScale(scale) * Matrix4x4.CreateTranslation(centre.X, centre.Y, 0),
                glyph,
                tint,
                4,
                0,
                SpriteFlags.None,
                1f);
        }
    }

    private void Solid(float x, float y, float width, float height, Vector4 tint, int layer)
    {
        if (width <= 0 || height <= 0 || _hudCount >= HudSprites)
        {
            return;
        }

        // The white square is 2 by 2 pixels at one pixel to a unit, so a scale of half the size makes the rectangle.
        _hud[_hudCount++] = new SpriteCandidate(
            (ulong)(_hudCount + 1),
            Matrix4x4.CreateScale(width / 2f, height / 2f, 1f) * Matrix4x4.CreateTranslation(x + (width / 2f), y + (height / 2f), 0),
            _content.Solid,
            tint,
            layer,
            0,
            SpriteFlags.None,
            1f);
    }
}
