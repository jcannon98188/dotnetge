using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using DotNetGE.Graphics;
using DotNetGE.Rhi;
using DotNetGE.Transforms;

namespace DotNetGE.Particles;

/// <summary>What the Renderer needs of one Emitter for one Frame: the Definition, where its slice is, and what the CPU computed (<see cref="EmitterPlayback"/>) for the Frame.</summary>
/// <param name="Definition">The Definition the Emitter plays.</param>
/// <param name="Seed">The Emitter's seed.</param>
/// <param name="FirstBlock">The first block of the Emitter's slice of the pool.</param>
/// <param name="SpawnStart">The spawn index (modulo 2^32) of the first Particle that spawns in the Frame.</param>
/// <param name="SpawnCount">How many Particles spawn in the Frame, at most the slice's capacity.</param>
/// <param name="DeltaSeconds">How long the Particles already alive move in the Frame, in seconds; 0 while the Emitter is paused.</param>
/// <param name="EmitterTime">The Emitter's time, which moves the turbulence.</param>
/// <param name="ClearSlice">True in the first Frame of the slice, so that what the slot held for a previous owner is dropped.</param>
/// <param name="World">The world matrix of the Emitter's Entity, row-vector convention.</param>
[UnstableApi]
public readonly record struct ParticleEmitterFrame(
    EmitterDefinition Definition,
    uint Seed,
    int FirstBlock,
    uint SpawnStart,
    uint SpawnCount,
    float DeltaSeconds,
    double EmitterTime,
    bool ClearSlice,
    Matrix4x4 World);

/// <summary>The texture a <see cref="ParticleRenderer"/> draws into: a render attachment of the format the renderer was made for, and its size in pixels.</summary>
/// <param name="Texture">The texture.</param>
/// <param name="Width">Its width in pixels.</param>
/// <param name="Height">Its height in pixels.</param>
[UnstableApi]
public readonly record struct ParticleRenderTarget(TextureHandle Texture, uint Width, uint Height);

/// <summary>A camera for the Particle Renderer: its Component, its world Transform, and its Entity, which orders cameras of the same <see cref="Camera.Order"/>.</summary>
/// <param name="Camera">The Camera Component.</param>
/// <param name="World">The world Transform of its Entity.</param>
/// <param name="Entity">The Entity's value.</param>
[UnstableApi]
public readonly record struct ParticleCameraInput(Camera Camera, WorldTransform World, ulong Entity) : ICameraInput;

/// <summary>What a <see cref="ParticleRenderer"/> recorded for a frame.</summary>
/// <param name="Passes">The render passes: one per camera, when anything was drawn.</param>
/// <param name="Draws">The instanced draws, one per Emitter per camera.</param>
[UnstableApi]
public readonly record struct ParticleRenderStats(int Passes, int Draws);

/// <summary>
/// The Particle Renderer (ADR 0014): it owns the one GPU pool and simulates and draws the Emitters of a Frame. <see cref="Simulate"/> writes the per-Emitter table the CPU computed, the block-owner table and
/// the lookup tables of the over-lifetime curves, then records one compute dispatch of the uber kernel over every block in use. <see cref="Draw"/> records, for each camera in increasing
/// <see cref="Camera.Order"/>, one render pass that draws every Emitter with one instanced draw over its slice's full capacity; blending is pipeline state, so an Emitter picks one of three pipelines. A Particle
/// is never read back: nothing the Game can observe comes from the GPU. The renderer owns its GPU objects and frees them in <see cref="Dispose"/>. All Emitters share one texture (<see cref="SetTexture"/>),
/// white by default, and every camera sees every Emitter.
/// </summary>
[UnstableApi]
public sealed partial class ParticleRenderer : IDisposable
{
    /// <summary>The number of blocks in the pool unless the Game asks for another: 1024 blocks of 64 slots is 65536 Particles.</summary>
    public const int DefaultPoolBlocks = 1024;

    private const int SlotBytes = 64;
    private const int EmitterBytes = 288;
    private const int CameraStride = 256;
    private const int CameraSize = 112;

    private readonly int _blocks;
    private readonly BindGroupLayoutHandle _simulateLayout;
    private readonly BindGroupLayoutHandle _frameLayout;
    private readonly BindGroupLayoutHandle _textureLayout;
    private readonly PipelineLayoutHandle _simulatePipelineLayout;
    private readonly PipelineLayoutHandle _drawPipelineLayout;
    private readonly ShaderModuleHandle _kernel;
    private readonly ShaderModuleHandle _drawShader;
    private readonly ComputePipelineHandle _simulatePipeline;
    private readonly RenderPipelineHandle[] _drawPipelines = new RenderPipelineHandle[3];
    private readonly BufferHandle _pool;
    private readonly BufferHandle _emitterTable;
    private readonly BufferHandle _ownerTable;
    private readonly BufferHandle _colorLut;
    private readonly BufferHandle _sizeLut;
    private readonly BindGroupHandle _simulateGroup;
    private readonly TextureHandle _whiteTexture;
    private readonly SamplerHandle _whiteSampler;
    private readonly Dictionary<EmitterDefinition, Lut> _luts = new();
    private readonly List<ParticleCameraInput> _sortedCameras = [];
    private readonly List<EmitterDraw> _draws = [];
    private readonly byte[] _cameraBytes = new byte[CameraSize];
    private readonly uint[] _owners;
    private byte[] _tableBytes = new byte[EmitterBytes * 16];
    private Vector4[] _colors = new Vector4[EmitterDefinition.LutSize * 16];
    private float[] _sizes = new float[EmitterDefinition.LutSize * 16];
    private BufferHandle _cameraBuffer;
    private BindGroupHandle _frameGroup;
    private BindGroupHandle _textureGroup;
    private int _cameraCapacity;
    private bool _disposed;
    private bool _readyOnce;

    /// <summary>
    /// Makes a renderer that draws into targets of <paramref name="targetFormat"/>, with the modules of <see cref="ParticleKernel"/> and <see cref="ParticleDrawShader"/> in whatever format this Device's
    /// Backend takes, and a pool of <paramref name="poolBlocks"/> blocks of 64 slots.
    /// </summary>
    public ParticleRenderer(Device device, ShaderModuleDescriptor kernel, ShaderModuleDescriptor draw, TextureFormat targetFormat, int poolBlocks = DefaultPoolBlocks)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(kernel);
        ArgumentNullException.ThrowIfNull(draw);
        ArgumentOutOfRangeException.ThrowIfLessThan(poolBlocks, 1);
        Device = device;
        TargetFormat = targetFormat;
        _blocks = poolBlocks;
        Pool = new ParticlePool(poolBlocks);
        _owners = new uint[poolBlocks];

        var poolBytes = (ulong)poolBlocks * EmitterDefinition.BlockSize * SlotBytes;
        var poolUsage = BufferUsage.Storage | BufferUsage.CopyDst;
        poolUsage |= ReadbackUsage();
        _pool = device.CreateBuffer(new BufferDescriptor(poolBytes, poolUsage, "particle pool"));
        _emitterTable = device.CreateBuffer(new BufferDescriptor((ulong)poolBlocks * EmitterBytes, BufferUsage.Storage | BufferUsage.CopyDst, "particle emitters"));
        _ownerTable = device.CreateBuffer(new BufferDescriptor((ulong)poolBlocks * 4, BufferUsage.Storage | BufferUsage.CopyDst, "particle block owners"));
        _colorLut = device.CreateBuffer(new BufferDescriptor((ulong)poolBlocks * EmitterDefinition.LutSize * 16, BufferUsage.Storage | BufferUsage.CopyDst, "particle color tables"));
        _sizeLut = device.CreateBuffer(new BufferDescriptor((ulong)poolBlocks * EmitterDefinition.LutSize * 4, BufferUsage.Storage | BufferUsage.CopyDst, "particle size tables"));

        _simulateLayout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor(
        [
            new BindGroupLayoutEntry(0, ShaderStage.Compute, BindingKind.ReadOnlyStorageBuffer),
            new BindGroupLayoutEntry(1, ShaderStage.Compute, BindingKind.ReadOnlyStorageBuffer),
            new BindGroupLayoutEntry(2, ShaderStage.Compute, BindingKind.StorageBuffer),
        ],
            "particle simulate"));
        _simulatePipelineLayout = device.CreatePipelineLayout(new PipelineLayoutDescriptor([_simulateLayout], "particle simulate"));
        _kernel = device.CreateShaderModule(kernel);
        _simulatePipeline = device.CreateComputePipeline(new ComputePipelineDescriptor(_simulatePipelineLayout, new ProgrammableStage(_kernel, ParticleKernel.Entry), "particle simulate"));
        _simulateGroup = device.CreateBindGroup(new BindGroupDescriptor(
            _simulateLayout,
            [BindGroupEntry.ForBuffer(0, _emitterTable), BindGroupEntry.ForBuffer(1, _ownerTable), BindGroupEntry.ForBuffer(2, _pool)],
            "particle simulate"));

        const ShaderStage Vertex = ShaderStage.Vertex;
        _frameLayout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor(
        [
            new BindGroupLayoutEntry(0, Vertex | ShaderStage.Fragment, BindingKind.UniformBuffer, HasDynamicOffset: true, MinBindingSize: CameraSize),
            new BindGroupLayoutEntry(1, Vertex, BindingKind.ReadOnlyStorageBuffer),
            new BindGroupLayoutEntry(2, Vertex, BindingKind.ReadOnlyStorageBuffer),
            new BindGroupLayoutEntry(3, Vertex, BindingKind.ReadOnlyStorageBuffer),
            new BindGroupLayoutEntry(4, Vertex, BindingKind.ReadOnlyStorageBuffer),
            new BindGroupLayoutEntry(5, Vertex, BindingKind.ReadOnlyStorageBuffer),
        ],
            "particle frame"));
        _textureLayout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor(
        [
            new BindGroupLayoutEntry(0, ShaderStage.Fragment, BindingKind.SampledTexture),
            new BindGroupLayoutEntry(1, ShaderStage.Fragment, BindingKind.Sampler),
        ],
            "particle texture"));
        _drawPipelineLayout = device.CreatePipelineLayout(new PipelineLayoutDescriptor([_frameLayout, _textureLayout], "particles"));
        _drawShader = device.CreateShaderModule(draw);
        var blends = new[] { BlendMode.Alpha, BlendMode.Premultiplied, BlendMode.Additive };
        for (var i = 0; i < blends.Length; i++)
        {
            _drawPipelines[i] = device.CreateRenderPipeline(new RenderPipelineDescriptor(_drawPipelineLayout, new ProgrammableStage(_drawShader, ParticleDrawShader.VertexEntry))
            {
                Fragment = new ProgrammableStage(_drawShader, ParticleDrawShader.FragmentEntry),
                ColorFormats = [targetFormat],
                Blend = blends[i],
                Label = "particles " + blends[i],
            });
        }

        _whiteTexture = device.CreateTexture(new TextureDescriptor(1, 1, TextureFormat.Rgba8Unorm, TextureUsage.TextureBinding | TextureUsage.CopyDst, Label: "particle white"));
        device.Queue.WriteTexture(_whiteTexture, new TextureWriteRegion(0, 0, 0, 1, 1, 4), [255, 255, 255, 255]);
        _whiteSampler = device.CreateSampler(new SamplerDescriptor { Label = "particle white" });
        _textureGroup = device.CreateBindGroup(new BindGroupDescriptor(_textureLayout, [BindGroupEntry.ForTexture(0, _whiteTexture), BindGroupEntry.ForSampler(1, _whiteSampler)], "particle texture"));
    }

    /// <summary>The Device the renderer draws with.</summary>
    public Device Device { get; }

    /// <summary>The format of the targets the renderer draws into.</summary>
    public TextureFormat TargetFormat { get; }

    /// <summary>The book of the pool's slices, which the Update System keeps.</summary>
    public ParticlePool Pool { get; }

    /// <summary>Makes every Emitter draw with <paramref name="texture"/> (a flipbook sheet when a Definition has columns and rows) sampled by <paramref name="sampler"/>. White is the default.</summary>
    public void SetTexture(TextureHandle texture, SamplerHandle sampler)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Device.Destroy(_textureGroup);
        _textureGroup = Device.CreateBindGroup(new BindGroupDescriptor(_textureLayout, [BindGroupEntry.ForTexture(0, texture), BindGroupEntry.ForSampler(1, sampler)], "particle texture"));
    }

    /// <summary>
    /// Whether the renderer's pipelines (the simulation's and the draws') can be used yet. A browser makes pipelines asynchronously, and a step recorded before they are ready is refused by the RHI; the burst an
    /// Emitter spawned in that step would be lost, so a caller that advances Emitters (<see cref="ParticleSystems"/>) waits for this to be true first. Always true on Vulkan and Direct3D 12.
    /// </summary>
    public bool IsReady
    {
        get
        {
            if (_readyOnce)
            {
                return true;
            }

            if (!Device.IsPipelineReady(_simulatePipeline))
            {
                return false;
            }

            foreach (var pipeline in _drawPipelines)
            {
                if (pipeline.Value != 0 && !Device.IsPipelineReady(pipeline))
                {
                    return false;
                }
            }

            // A pipeline that is ready stays ready, so the answer is asked of the Backend no more once it is yes.
            _readyOnce = true;
            return true;
        }
    }

    /// <summary>
    /// Records the simulation of <paramref name="emitters"/> into <paramref name="encoder"/>, and the Queue writes that feed it. Every Emitter that has a slice has to be in the list every Frame (a paused one
    /// with a <see cref="ParticleEmitterFrame.DeltaSeconds"/> of 0), because the block-owner table is rewritten from it. The caller finishes and submits the encoder.
    /// </summary>
    public void Simulate(CommandEncoder encoder, ReadOnlySpan<ParticleEmitterFrame> emitters)
    {
        ArgumentNullException.ThrowIfNull(encoder);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (emitters.Length > _blocks)
        {
            throw new ArgumentException($"{emitters.Length} Emitters cannot be in a pool of {_blocks} blocks.", nameof(emitters));
        }

        _draws.Clear();
        Array.Clear(_owners);
        EnsureScratch(emitters.Length);
        var highest = 0;
        for (var i = 0; i < emitters.Length; i++)
        {
            var frame = emitters[i];
            var definition = frame.Definition;
            var blocks = definition.Blocks;
            if (frame.FirstBlock < 0 || frame.FirstBlock + blocks > _blocks)
            {
                throw new ArgumentException($"{definition.Name}: the slice at block {frame.FirstBlock} of {blocks} blocks is outside the pool of {_blocks}.", nameof(emitters));
            }

            for (var b = 0; b < blocks; b++)
            {
                _owners[frame.FirstBlock + b] = (uint)(i + 1);
            }

            highest = Math.Max(highest, frame.FirstBlock + blocks);
            WriteEmitter(_tableBytes.AsSpan(i * EmitterBytes, EmitterBytes), frame);
            var lut = LutOf(definition);
            lut.Sizes.CopyTo(_sizes, i * EmitterDefinition.LutSize);
            lut.Colors.CopyTo(_colors, i * EmitterDefinition.LutSize);
            _draws.Add(new EmitterDraw(frame.FirstBlock * EmitterDefinition.BlockSize, definition.Capacity, (int)definition.Blend, definition.Name));
        }

        if (emitters.Length == 0)
        {
            return;
        }

        var queue = Device.Queue;
        queue.WriteBuffer(_emitterTable, 0, _tableBytes.AsSpan(0, emitters.Length * EmitterBytes));
        queue.WriteBuffer(_ownerTable, 0, MemoryMarshal.AsBytes(_owners.AsSpan(0, highest)));
        queue.WriteBuffer(_colorLut, 0, MemoryMarshal.AsBytes(_colors.AsSpan(0, emitters.Length * EmitterDefinition.LutSize)));
        queue.WriteBuffer(_sizeLut, 0, MemoryMarshal.AsBytes(_sizes.AsSpan(0, emitters.Length * EmitterDefinition.LutSize)));
        var pass = encoder.BeginComputePass("particle simulate");
        pass.SetPipeline(_simulatePipeline);
        pass.SetBindGroup(0, _simulateGroup);
        pass.Dispatch((uint)highest);
        pass.End();
    }

    /// <summary>
    /// Records the draw of the Emitters of the last <see cref="Simulate"/> as seen by <paramref name="cameras"/> into <paramref name="encoder"/>: one render pass per camera that keeps what the target
    /// holds (<see cref="LoadOp.Load"/>), so Particles draw over the Renderer that ran before. A camera with an empty viewport is skipped.
    /// </summary>
    public ParticleRenderStats Draw(CommandEncoder encoder, in ParticleRenderTarget target, ReadOnlySpan<ParticleCameraInput> cameras)
    {
        ArgumentNullException.ThrowIfNull(encoder);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_draws.Count == 0)
        {
            return default;
        }

        CameraOrder.Collect(cameras, _sortedCameras);

        if (_sortedCameras.Count == 0)
        {
            return default;
        }

        EnsureCameraStorage(_sortedCameras.Count);
        var passes = 0;
        var draws = 0;
        for (var c = 0; c < _sortedCameras.Count; c++)
        {
            var input = _sortedCameras[c];
            WriteCamera(c, input, target);
            var pass = encoder.BeginRenderPass(new RenderPassDescriptor(
                [new RenderPassColorAttachment(target.Texture, LoadOp.Load, StoreOp.Store)],
                Label: "particles"));
            passes++;
            pass.SetBindGroup(0, _frameGroup, [(uint)(c * CameraStride)]);
            pass.SetBindGroup(1, _textureGroup);
            var current = -1;
            foreach (var draw in _draws)
            {
                if (draw.Blend != current)
                {
                    pass.SetPipeline(_drawPipelines[draw.Blend]);
                    current = draw.Blend;
                }

                pass.Draw(6, (uint)draw.Capacity, 0, (uint)draw.FirstSlot);
                draws++;
            }

            pass.End();
        }

        return new ParticleRenderStats(passes, draws);
    }

    /// <summary>Destroys the renderer's GPU objects. The Device frees them once the frames in flight are done with them.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_frameGroup.Value != 0)
        {
            Device.Destroy(_frameGroup);
        }

        if (_cameraBuffer.Value != 0)
        {
            Device.Destroy(_cameraBuffer);
        }

        Device.Destroy(_textureGroup);
        Device.Destroy(_simulateGroup);
        foreach (var pipeline in _drawPipelines)
        {
            Device.Destroy(pipeline);
        }

        Device.Destroy(_simulatePipeline);
        Device.Destroy(_drawShader);
        Device.Destroy(_kernel);
        Device.Destroy(_drawPipelineLayout);
        Device.Destroy(_simulatePipelineLayout);
        Device.Destroy(_textureLayout);
        Device.Destroy(_frameLayout);
        Device.Destroy(_simulateLayout);
        Device.Destroy(_sizeLut);
        Device.Destroy(_colorLut);
        Device.Destroy(_ownerTable);
        Device.Destroy(_emitterTable);
        Device.Destroy(_pool);
        Device.Destroy(_whiteSampler);
        Device.Destroy(_whiteTexture);
    }

    private static void WriteEmitter(Span<byte> bytes, in ParticleEmitterFrame frame)
    {
        var d = frame.Definition;
        var w = new TableWriter(bytes);
        var flags = (frame.ClearSlice ? 1u : 0u) | (d.Space == ParticleSpace.Local ? 2u : 0u);
        w.U((uint)(frame.FirstBlock * EmitterDefinition.BlockSize));
        w.U((uint)d.Capacity);
        w.U(frame.SpawnStart);
        w.U(frame.SpawnCount);
        w.U(frame.Seed);
        w.U(flags);
        w.U((uint)d.Planes.Count);
        w.U((uint)d.Shape);
        w.F(frame.DeltaSeconds);
        w.F(d.Drag);
        w.F(d.Restitution);
        w.F(d.TurbulenceStrength);
        w.V3(d.Acceleration, d.TurbulenceFrequency);
        w.F(d.TurbulenceScroll);
        w.F((float)frame.EmitterTime);
        w.F(0);
        w.F(0);
        w.F(d.Lifetime.Min);
        w.F(d.Lifetime.Max);
        w.F(d.Speed.Min);
        w.F(d.Speed.Max);
        w.F(d.Size.Min);
        w.F(d.Size.Max);
        w.F(d.Rotation.Min);
        w.F(d.Rotation.Max);
        w.F(d.AngularVelocity.Min);
        w.F(d.AngularVelocity.Max);
        w.F(0);
        w.F(0);
        w.V3(d.ShapeSize, 0);
        w.V4(d.StartColorA);
        w.V4(d.StartColorB);
        w.V3(d.Planes.Count > 0 ? d.Planes[0].Normal : Vector3.UnitY, d.Planes.Count > 0 ? d.Planes[0].Offset : 0);
        w.V3(d.Planes.Count > 1 ? d.Planes[1].Normal : Vector3.UnitY, d.Planes.Count > 1 ? d.Planes[1].Offset : 0);
        w.F(d.VelocityStretch);
        w.F(d.FlipbookColumns);
        w.F(d.FlipbookRows);
        w.F((float)d.Blend);

        // System.Numerics' row-vector matrix as it is, which the shader reads as its transpose.
        w.M(frame.World);
    }

    private ref struct TableWriter(Span<byte> bytes)
    {
        private readonly Span<byte> _bytes = bytes;
        private int _at;

        public void U(uint value)
        {
            MemoryMarshal.Write(_bytes.Slice(_at, 4), in value);
            _at += 4;
        }

        public void F(float value)
        {
            MemoryMarshal.Write(_bytes.Slice(_at, 4), in value);
            _at += 4;
        }

        public void V3(Vector3 value, float w)
        {
            F(value.X);
            F(value.Y);
            F(value.Z);
            F(w);
        }

        public void V4(Vector4 value)
        {
            F(value.X);
            F(value.Y);
            F(value.Z);
            F(value.W);
        }

        public void M(in Matrix4x4 value)
        {
            MemoryMarshal.Write(_bytes.Slice(_at, 64), in value);
            _at += 64;
        }
    }
    private Lut LutOf(EmitterDefinition definition)
    {
        if (_luts.TryGetValue(definition, out var lut))
        {
            return lut;
        }

        lut = new Lut(new float[EmitterDefinition.LutSize], new Vector4[EmitterDefinition.LutSize]);
        definition.SizeOverLife.Bake(lut.Sizes);
        definition.ColorOverLife.Bake(lut.Colors);
        _luts.Add(definition, lut);
        return lut;
    }

    private void EnsureScratch(int emitters)
    {
        if (_tableBytes.Length < emitters * EmitterBytes)
        {
            var capacity = Math.Max(emitters, _tableBytes.Length / EmitterBytes * 2);
            Array.Resize(ref _tableBytes, capacity * EmitterBytes);
            Array.Resize(ref _colors, capacity * EmitterDefinition.LutSize);
            Array.Resize(ref _sizes, capacity * EmitterDefinition.LutSize);
        }
    }

    private void WriteCamera(int slot, in ParticleCameraInput input, in ParticleRenderTarget target)
    {
        var camera = input.Camera;
        var clip = ClipMatrix(camera, input.World, target.Width, target.Height);
        var view = CameraMath.View(input.World);
        var viewport = CameraMath.ViewportPixels(camera, target.Width, target.Height);
        MemoryMarshal.Write(_cameraBytes.AsSpan(0, 64), in clip);
        var rect = new Vector4(viewport.X, viewport.Y, viewport.X + viewport.Width, viewport.Y + viewport.Height);
        MemoryMarshal.Write(_cameraBytes.AsSpan(64, 16), in rect);

        // The view matrix takes a world point p to p * view, so its first column is the world direction of the camera's right and its second column that of its up.
        var right = new Vector4(view.M11, view.M21, view.M31, 0);
        var up = new Vector4(view.M12, view.M22, view.M32, 0);
        MemoryMarshal.Write(_cameraBytes.AsSpan(80, 16), in right);
        MemoryMarshal.Write(_cameraBytes.AsSpan(96, 16), in up);
        Device.Queue.WriteBuffer(_cameraBuffer, (ulong)(slot * CameraStride), _cameraBytes);
    }

    /// <summary>The matrix from world to clip space, followed by the map that squeezes clip space into the camera's viewport of the target (as the 2D Renderer does).</summary>
    private static Matrix4x4 ClipMatrix(in Camera camera, in WorldTransform world, uint targetWidth, uint targetHeight)
    {
        var viewProjection = CameraMath.ViewProjection(camera, world, targetWidth, targetHeight);
        var scaleX = camera.ViewportWidth;
        var scaleY = camera.ViewportHeight;
        var shiftX = (2 * camera.ViewportX) + camera.ViewportWidth - 1;
        var shiftY = 1 - (2 * camera.ViewportY) - camera.ViewportHeight;
        var remap = new Matrix4x4(
            scaleX, 0, 0, 0,
            0, scaleY, 0, 0,
            0, 0, 1, 0,
            shiftX, shiftY, 0, 1);
        return viewProjection * remap;
    }

    private void EnsureCameraStorage(int cameras)
    {
        if (cameras <= _cameraCapacity && _frameGroup.Value != 0)
        {
            return;
        }

        var capacity = Math.Max(4, Math.Max(cameras, _cameraCapacity * 2));
        if (_frameGroup.Value != 0)
        {
            Device.Destroy(_frameGroup);
        }

        if (_cameraBuffer.Value != 0)
        {
            Device.Destroy(_cameraBuffer);
        }

        _cameraBuffer = Device.CreateBuffer(new BufferDescriptor((ulong)(capacity * CameraStride), BufferUsage.Uniform | BufferUsage.CopyDst, "particle cameras"));
        _cameraCapacity = capacity;
        _frameGroup = Device.CreateBindGroup(new BindGroupDescriptor(
            _frameLayout,
            [
                BindGroupEntry.ForBuffer(0, _cameraBuffer, 0, CameraSize),
                BindGroupEntry.ForBuffer(1, _pool),
                BindGroupEntry.ForBuffer(2, _ownerTable),
                BindGroupEntry.ForBuffer(3, _emitterTable),
                BindGroupEntry.ForBuffer(4, _colorLut),
                BindGroupEntry.ForBuffer(5, _sizeLut),
            ],
            "particle frame"));
    }

    private static BufferUsage ReadbackUsage()
    {
#if DOTNETGE_PARTICLE_READBACK
        return BufferUsage.CopySrc;
#else
        return BufferUsage.None;
#endif
    }

    private readonly record struct Lut(float[] Sizes, Vector4[] Colors);

    private readonly record struct EmitterDraw(int FirstSlot, int Capacity, int Blend, string Name);
}
