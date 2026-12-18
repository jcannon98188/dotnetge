using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Content.Cases;
using DotNetGE.Graphics;
using DotNetGE.Graphics.Cases;
using DotNetGE.Hosting;
using DotNetGE.Particles;
using DotNetGE.Renderer2D;
using DotNetGE.Renderer3D;
using DotNetGE.Rhi;
using DotNetGE.Transforms;

namespace DotNetGE.FrameBench;

/// <summary>
/// What every GPU scene shares: a Graphics Service over the Device with an offscreen 1280 by 720 backbuffer (<c>PresentToSurface = false</c>, so no window is needed), and a frame that is begun, recorded into one
/// Command Encoder, submitted and ended the way a Game's render loop does. The time of a frame is what the CPU spent doing that, including the Device's own pacing when the GPU is behind.
/// </summary>
internal abstract class GpuScene : IFrameScene
{
    public const int Width = 1280;
    public const int Height = 720;
    public const TextureFormat Format = TextureFormat.Rgba8UnormSrgb;

    // DOTNETGE_FRAME_SPLIT=1 splits a frame's time into what the CPU spends recording (the scene's own update, the renderers and the encoder), handing the encoders to the Queue, and ending the Frame (which on a
    // Backend that translates at the end of the Frame includes the translation, and the wait for the GPU when it is behind). It prints the medians of the last SplitWindow frames to the error stream when the scene
    // is disposed, so the CPU side and the GPU's pacing can be told apart without a timestamp query. The timers allocate nothing.
    private const int SplitWindow = 300;
    protected static readonly bool Split = Environment.GetEnvironmentVariable("DOTNETGE_FRAME_SPLIT") == "1";
    private readonly long[] _recordTicks = new long[Split ? SplitWindow : 0];
    private readonly long[] _submitTicks = new long[Split ? SplitWindow : 0];
    private readonly long[] _endTicks = new long[Split ? SplitWindow : 0];
    private int _splitCount;
    private long _meanTicks;
    private long _meanFrames;
    private readonly TimeSpan _step = TimeSpan.FromSeconds(1.0 / 60);
    private TimeSpan _time;

    protected GpuScene(GpuContext gpu, int count, Color? clear)
    {
        Gpu = gpu;
        Count = count;
        Graphics = new GraphicsService(gpu.Device, new GraphicsOptions { PresentToSurface = false, OffscreenFormat = Format, ClearColor = clear });
    }

    public int Count { get; }

    public int Processed { get; protected set; }

    protected GpuContext Gpu { get; }

    protected GraphicsService Graphics { get; }

    /// <summary>The number of frames run, which is the scenes' clock: nothing reads the wall clock.</summary>
    protected int FrameNumber { get; private set; }

    public void Frame()
    {
        _time += _step;
        FrameNumber++;
        if (FrameNumber == AllocationProfile.FirstFrame)
        {
            AllocationProfile.Begin();
        }

        var start = Split ? Stopwatch.GetTimestamp() : 0;
        Graphics.BeginRender(new FrameRequest(_time, new SurfaceDescription(Width, Height, 1f, 1)));
        var encoder = Graphics.CreateCommandEncoder("frame bench");
        Record(encoder);
        encoder.Finish();
        var recorded = Split ? Stopwatch.GetTimestamp() : 0;
        Graphics.SubmitFinished();
        var submitted = Split ? Stopwatch.GetTimestamp() : 0;
        Graphics.EndRender();
        if (Split)
        {
            var slot = _splitCount++ % SplitWindow;
            _recordTicks[slot] = recorded - start;
            _submitTicks[slot] = submitted - recorded;
            var ended = Stopwatch.GetTimestamp();
            _endTicks[slot] = ended - submitted;
            if (FrameNumber >= AllocationProfile.FirstFrame)
            {
                _meanTicks += ended - start;
                _meanFrames++;
            }
        }
    }

    public abstract ulong StateHash();

    public virtual void Dispose()
    {
        if (Split && _splitCount > 0)
        {
            var window = Math.Min(_splitCount, SplitWindow);
            Console.Error.WriteLine($"split {GetType().Name} {Count}: record {MedianMs(_recordTicks, window):F3} ms, submit {MedianMs(_submitTicks, window):F3} ms, end frame {MedianMs(_endTicks, window):F3} ms (medians of the last {window} frames); mean frame {(_meanFrames > 0 ? _meanTicks * 1000.0 / Stopwatch.Frequency / _meanFrames : 0):F3} ms over {_meanFrames} frames");
        }

        if (FrameNumber > AllocationProfile.FirstFrame)
        {
            AllocationProfile.End($"{GetType().Name} {Count}", FrameNumber - AllocationProfile.FirstFrame);
        }

        Gpu.Device.EndFrame();
        Graphics.Dispose();
        Gpu.Device.EndFrame();
    }

    /// <summary>Records one frame's draws into <paramref name="encoder"/> and sets <see cref="Processed"/>.</summary>
    protected abstract void Record(CommandEncoder encoder);

    protected static double ToMs(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    protected static ulong Mix(ulong hash, double value) => (hash * 1_099_511_628_211UL) ^ (ulong)BitConverter.DoubleToInt64Bits(value);

    protected static double MedianMs(long[] ticks, int window)
    {
        var sorted = ticks.AsSpan(0, window).ToArray();
        Array.Sort(sorted);
        return sorted[window / 2] * 1000.0 / Stopwatch.Frequency;
    }
}

/// <summary>
/// The sprite scene: <c>count</c> sprites of four images baked into a pixel-art atlas by the Content Build, scattered with a fixed seed over a 16 by 9 view, each moving a little every frame and wrapping at the
/// edges, on four sort layers so the batcher has work to do, drawn by the <see cref="SpriteRenderer"/> in a single pass. A sprite is half a unit across, nine pixels of the 1280 by 720 target.
/// </summary>
internal sealed class SpriteScene : GpuScene
{
    private const float HalfWidth = 8f;
    private const float HalfHeight = 4.5f;
    private const float PixelsPerUnit = 4;
    private const float Scale = 0.25f;

    private readonly AssetService _assets;
    private readonly SpriteRenderer _renderer;
    private readonly SpriteCandidate[] _sprites;
    private readonly Vector2[] _positions;
    private readonly Vector2[] _velocities;
    private readonly SpriteCameraInput[] _cameras;
    private readonly long[][] _parts = new long[7][];
    private int _partCount;
    private readonly DotNetGE.Ecs.World? _world;
    private readonly List<SpriteCameraInput> _gatherCameras = [];
    private readonly List<SpriteCandidate> _gatherSprites = [];

    public SpriteScene(GpuContext gpu, int count)
        : base(gpu, count, null)
    {
        for (var i = 0; i < _parts.Length; i++)
        {
            _parts[i] = new long[Split ? 300 : 0];
        }

        var device = gpu.Device;
        _assets = LoadAtlas(device);
        _renderer = new SpriteRenderer(device, ShaderCache.Descriptor(device, "sprites", SpriteShader.Wgsl, "sprites"), Format);
        var camera = Camera.Orthographic(HalfHeight);
        camera.ClearColor = new Vector4(0.02f, 0.02f, 0.06f, 1);
        _cameras = [new SpriteCameraInput(camera, new WorldTransform { Matrix = Matrix4x4.Identity }, 1)];

        var assets = new[] { Asset("sprites/red"), Asset("sprites/green"), Asset("sprites/blue"), Asset("sprites/white") };
        _sprites = new SpriteCandidate[count];
        _positions = new Vector2[count];
        _velocities = new Vector2[count];
        var random = new BenchRandom(0x5B01_0001);
        for (var i = 0; i < count; i++)
        {
            _positions[i] = new Vector2(random.NextSingle(-HalfWidth, HalfWidth), random.NextSingle(-HalfHeight, HalfHeight));
            _velocities[i] = new Vector2(random.NextSingle(-0.05f, 0.05f), random.NextSingle(-0.05f, 0.05f));
            _sprites[i] = new SpriteCandidate((ulong)(i + 1), Place(_positions[i]), assets[i & 3], Vector4.One, i & 3, 0, SpriteFlags.None, PixelsPerUnit);
        }

        if (Split)
        {
            // Only to time SpriteSystems.Gather over the same sprites (the part a Game pays that this scene, which holds ready-made candidates, does not); nothing here is drawn.
            _world = new DotNetGE.Ecs.World();
            var names = new[] { "sprites/red", "sprites/green", "sprites/blue", "sprites/white" };
            for (var i = 0; i < count; i++)
            {
                var entity = _world.Create();
                var sprite = Sprite.Create(BakedSprites.Sprite(names[i & 3]));
                sprite.SortLayer = i & 3;
                sprite.PixelsPerUnit = PixelsPerUnit;
                _world.Add(entity, sprite);
                _world.Add(entity, new WorldTransform { Matrix = Place(_positions[i]) });
            }
        }
    }

    public override ulong StateHash()
    {
        ulong hash = 14695981039346656037UL;
        for (var i = 0; i < _positions.Length; i++)
        {
            hash = Mix(hash, _positions[i].X);
            hash = Mix(hash, _positions[i].Y);
        }

        return hash;
    }

    public override void Dispose()
    {
        if (Split && _partCount > 0)
        {
            var window = Math.Min(_partCount, 300);
            Console.Error.WriteLine($"sprite parts {Count}: scene update {MedianMs(_parts[0], window):F3} ms, cull {MedianMs(_parts[1], window):F3} ms, sort {MedianMs(_parts[2], window):F3} ms, emit {MedianMs(_parts[3], window):F3} ms, upload {MedianMs(_parts[4], window):F3} ms, Record call {MedianMs(_parts[5], window):F3} ms, Gather over a World {MedianMs(_parts[6], window):F3} ms (medians)");
        }

        _renderer.Dispose();
        base.Dispose();
    }

    protected override void Record(CommandEncoder encoder)
    {
        var t0 = Split ? Stopwatch.GetTimestamp() : 0;
        for (var i = 0; i < _sprites.Length; i++)
        {
            var at = _positions[i] + _velocities[i];
            if (at.X > HalfWidth)
            {
                at.X -= 2 * HalfWidth;
            }
            else if (at.X < -HalfWidth)
            {
                at.X += 2 * HalfWidth;
            }

            if (at.Y > HalfHeight)
            {
                at.Y -= 2 * HalfHeight;
            }
            else if (at.Y < -HalfHeight)
            {
                at.Y += 2 * HalfHeight;
            }

            _positions[i] = at;
            _sprites[i] = _sprites[i] with { World = Place(at) };
        }

        var tg = Split ? Stopwatch.GetTimestamp() : 0;
        if (_world is not null)
        {
            SpriteSystems.Gather(_world, _assets, 0.5f, _gatherCameras, _gatherSprites);
        }

        var t1 = Split ? Stopwatch.GetTimestamp() : 0;
        var gather = t1 - tg;
        _renderer.MeasureParts = Split;
        var stats = _renderer.Record(encoder, new SpriteRenderTarget(Graphics.Backbuffer, Width, Height), _cameras, _sprites);
        Processed = stats.Sprites;
        if (Split)
        {
            var t2 = Stopwatch.GetTimestamp();
            var slot = _partCount++ % 300;
            var batch = _renderer.BatchTicks;
            _parts[0][slot] = tg - t0;
            _parts[1][slot] = batch.Cull;
            _parts[2][slot] = batch.Sort;
            _parts[3][slot] = batch.Emit;
            _parts[4][slot] = _renderer.UploadTicks;
            _parts[5][slot] = t2 - t1;
            _parts[6][slot] = gather;
        }
    }

    private static Matrix4x4 Place(Vector2 at) => Matrix4x4.CreateScale(Scale) * Matrix4x4.CreateTranslation(at.X, at.Y, 0);

    private SpriteAsset Asset(string name) =>
        _assets.TryGet(BakedSprites.Sprite(name), out var asset) && asset is not null
            ? asset
            : throw new InvalidOperationException($"the sprite '{name}' did not load: {_assets.GetStatus(AssetId.FromPath(BakedSprites.AtlasPath, name)).Message}");

    private static AssetService LoadAtlas(Device device)
    {
        var files = new MemoryFiles()
            .AddRgba("sprites/red.png", 8, 8, Solid(255, 40, 40))
            .AddRgba("sprites/green.png", 8, 8, Solid(40, 255, 40))
            .AddRgba("sprites/blue.png", 8, 8, Solid(60, 90, 255))
            .AddRgba("sprites/white.png", 8, 8, Solid(255, 255, 255));
        var area = BakedSprites.Bake("{ \"preset\": \"pixel\", \"images\": [\"sprites/\"] }", TextureCompression.None, files);
        var assets = new AssetService(area);
        assets.RegisterLoader(new SpriteAtlasLoader(device));
        assets.RegisterLoader(new SpriteLoader());
        assets.Mount();
        assets.Load(BakedSprites.Everything);
        BakedSprites.Settle(assets);
        return assets;
    }

    private static byte[] Solid(byte r, byte g, byte b)
    {
        var pixels = new byte[8 * 8 * 4];
        for (var i = 0; i < 64; i++)
        {
            pixels[i * 4] = r;
            pixels[(i * 4) + 1] = g;
            pixels[(i * 4) + 2] = b;
            pixels[(i * 4) + 3] = 255;
        }

        return pixels;
    }
}

/// <summary>
/// The particle scene: one looping Emitter whose pool holds <c>count</c> Particles (rounded up to whole blocks of 64), spawning at the rate that keeps it full, simulated by the GPU kernel and drawn as one instanced
/// draw with additive blending. The CPU side is the real playback (<see cref="EmitterPlayback"/>) and the real renderer; nothing is read back.
/// </summary>
internal sealed class ParticleScene : GpuScene
{
    private const float Lifetime = 2f;
    private const double Step = 1.0 / 60;

    private readonly ParticleRenderer _renderer;
    private readonly EmitterDefinition _definition;
    private readonly ParticleEmitterFrame[] _frames = new ParticleEmitterFrame[1];
    private readonly ParticleCameraInput[] _cameras;
    private readonly int _first;
    private readonly Matrix4x4 _world = Matrix4x4.Identity;
    private Emitter _emitter;
    private long _frame;

    public ParticleScene(GpuContext gpu, int count)
        : base(gpu, count, new Color(0.02f, 0.02f, 0.06f, 1))
    {
        var device = gpu.Device;
        _definition = new EmitterDefinition
        {
            Name = "bench",
            Looping = true,
            Duration = 1,
            Rate = count / Lifetime,
            MaxParticles = count,
            Lifetime = ParticleRange.Of(Lifetime),
            Speed = new ParticleRange(0.5f, 2f),
            Size = new ParticleRange(0.04f, 0.08f),
            Shape = EmitterShape.Sphere,
            ShapeSize = new Vector3(1.5f, 1.5f, 0),
            Acceleration = new Vector3(0, -0.4f, 0),
            Space = ParticleSpace.World,
            Blend = ParticleBlend.Additive,
            StartColorA = new Vector4(1, 0.6f, 0.2f, 0.5f),
            StartColorB = new Vector4(0.3f, 0.6f, 1, 0.5f),
        };
        _definition.Validate();
        var blocks = _definition.Blocks;
        var kernel = ShaderCache.Descriptor(device, "particle-kernel", ParticleKernel.Wgsl, "particle kernel");
        var draw = ShaderCache.Descriptor(device, "particle-draw", ParticleDrawShader.Wgsl, "particle draw");
        _renderer = new ParticleRenderer(device, kernel, draw, Format, blocks);
        if (!_renderer.Pool.TryAllocate(blocks, out _first))
        {
            throw new InvalidOperationException("the pool has no room for the Emitter");
        }

        _emitter = Emitter.Create(new EmitterHandle(1), 0xB011_0001);
        _emitter.FirstBlock = _first;
        var camera = Camera.Orthographic(4.5f);
        _cameras = [new ParticleCameraInput(camera, new WorldTransform { Matrix = Matrix4x4.Identity }, 1)];
    }

    /// <summary>The Particles the Emitter's slice can hold.</summary>
    public int Capacity => _definition.Capacity;

    public override ulong StateHash() => Mix(Mix(14695981039346656037UL, _emitter.Time), _emitter.Spawned);

    public override void Dispose()
    {
        _renderer.Dispose();
        base.Dispose();
    }

    protected override void Record(CommandEncoder encoder)
    {
        _frame++;
        EmitterPlayback.Advance(_definition, ref _emitter, Step, _frame);
        _frames[0] = new ParticleEmitterFrame(_definition, 0xB011_0001, _first, _emitter.SpawnStart, _emitter.SpawnCount, (float)Step, _emitter.Time, _frame == 1, _world);
        _renderer.Simulate(encoder, _frames);
        var stats = _renderer.Draw(encoder, new ParticleRenderTarget(Graphics.Backbuffer, Width, Height), _cameras);
        Processed = stats.Draws;
    }
}

/// <summary>
/// The mesh scene: <c>count</c> PBR boxes (24 vertices each) in a flat wall facing a perspective camera that is placed so the whole wall is in view, each turning about its own vertical axis a little every
/// frame, lit by an ambient light and a sun, drawn by the <see cref="MeshRenderer"/> into a single pass without shadows. The model is a glTF written in memory, baked by the Content Build and loaded by the model loaders.
/// </summary>
internal sealed class MeshScene : GpuScene
{
    private const string ModelPath = "models/boxes.gltf";

    private readonly BakedModels _models;
    private readonly MeshRenderer _renderer;
    private readonly MeshCandidate[] _meshes;
    private readonly Vector3[] _origins;
    private readonly float[] _turns;
    private readonly MeshCameraInput[] _cameras;
    private readonly MeshLight[] _lights;

    public MeshScene(GpuContext gpu, int count)
        : base(gpu, count, null)
    {
        var device = gpu.Device;
        _models = BakedModels.Load(device, null, ModelPath, Model(), new MemoryFiles(), TextureCompression.None);
        var box = _models.GetMesh("Box");
        _renderer = new MeshRenderer(
            device,
            ShaderCache.Descriptor(device, "pbr", PbrShader.Wgsl, "pbr"),
            ShaderCache.Descriptor(device, "pbr-shadow", ShadowShader.Wgsl, "pbr shadow"),
            ShaderCache.Descriptor(device, "tone-map", ToneMapShader.Wgsl, "tone map"),
            Format,
            Graphics.TransientTextures,
            1024);

        const float Spacing = 1.5f;
        var columns = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(count * (double)Width / Height)));
        var rows = (count + columns - 1) / columns;
        _meshes = new MeshCandidate[count];
        _origins = new Vector3[count];
        _turns = new float[count];
        var random = new BenchRandom(0x3E01_0001);
        for (var i = 0; i < count; i++)
        {
            _origins[i] = new Vector3(((i % columns) - ((columns - 1) / 2f)) * Spacing, (((rows - 1) / 2f) - (i / columns)) * Spacing, 0);
            _turns[i] = random.NextSingle(0, MathF.Tau);
            _meshes[i] = new MeshCandidate((ulong)(i + 1), Matrix4x4.Identity, box, null, 0, MeshInstanceFlags.NoCastShadows, null);
        }

        const float Fov = MathF.PI / 3;
        var tan = MathF.Tan(Fov / 2);
        var distance = Math.Max(columns * Spacing / (2 * tan * Width / Height), rows * Spacing / (2 * tan)) + 1f;
        var camera = Camera.Perspective(Fov, 0.1f, distance + 10f);
        camera.ClearColor = new Vector4(0.02f, 0.02f, 0.06f, 1);
        Matrix4x4.Invert(Matrix4x4.CreateLookAt(new Vector3(0, 0, distance), Vector3.Zero, Vector3.UnitY), out var world);
        _cameras = [new MeshCameraInput(camera, new WorldTransform { Matrix = world }, 1)];
        _lights =
        [
            new MeshLight(MeshLightKind.Ambient, Vector3.Zero, Vector3.Zero, new Vector3(0.2f), 0, false),
            new MeshLight(MeshLightKind.Directional, Vector3.Zero, Vector3.Normalize(new Vector3(0.4f, -0.5f, -1)), Vector3.One, 0, false),
        ];
    }

    public override ulong StateHash()
    {
        ulong hash = 14695981039346656037UL;
        for (var i = 0; i < _turns.Length; i++)
        {
            hash = Mix(hash, _turns[i]);
        }

        return hash;
    }

    public override void Dispose()
    {
        _renderer.Dispose();
        base.Dispose();
    }

    protected override void Record(CommandEncoder encoder)
    {
        for (var i = 0; i < _meshes.Length; i++)
        {
            _turns[i] += 0.01f;
            _meshes[i] = _meshes[i] with { World = Matrix4x4.CreateRotationY(_turns[i]) * Matrix4x4.CreateTranslation(_origins[i]) };
        }

        var stats = _renderer.Record(encoder, new MeshRenderTarget(Graphics.Backbuffer, Width, Height), _cameras, _meshes, _lights);
        Processed = stats.Draws;
    }

    /// <summary>A glTF with one mesh, "Box": a one-metre cube of six faces of four vertices.</summary>
    private static byte[] Model()
    {
        var b = new GltfBuilder();
        var positions = new List<float>();
        var normals = new List<float>();
        var indices = new List<ushort>();
        (Vector3 N, Vector3 U, Vector3 V)[] faces =
        [
            (Vector3.UnitX, -Vector3.UnitZ, Vector3.UnitY),
            (-Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY),
            (Vector3.UnitY, Vector3.UnitX, -Vector3.UnitZ),
            (-Vector3.UnitY, Vector3.UnitX, Vector3.UnitZ),
            (Vector3.UnitZ, Vector3.UnitX, Vector3.UnitY),
            (-Vector3.UnitZ, -Vector3.UnitX, Vector3.UnitY),
        ];
        foreach (var (n, u, v) in faces)
        {
            var first = (ushort)(positions.Count / 3);
            foreach (var (su, sv) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) })
            {
                var corner = (n * 0.5f) + (u * (su * 0.5f)) + (v * (sv * 0.5f));
                positions.AddRange([corner.X, corner.Y, corner.Z]);
                normals.AddRange([n.X, n.Y, n.Z]);
            }

            indices.AddRange([first, (ushort)(first + 1), (ushort)(first + 2), first, (ushort)(first + 2), (ushort)(first + 3)]);
        }

        var position = b.Floats([.. positions], "VEC3");
        var normal = b.Floats([.. normals], "VEC3");
        var index = b.Indices16([.. indices]);
        var stone = b.Material("Stone", "\"pbrMetallicRoughness\":{\"baseColorFactor\":[0.8,0.5,0.3,1],\"metallicFactor\":0,\"roughnessFactor\":0.7}");
        b.Mesh("Box", GltfBuilder.Primitive(position, normal, indices: index, material: stone));
        return b.ToGltf();
    }
}
