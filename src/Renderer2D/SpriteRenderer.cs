using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using DotNetGE.Graphics;
using DotNetGE.Rhi;
using DotNetGE.Transforms;

namespace DotNetGE.Renderer2D;

/// <summary>The texture a <see cref="SpriteRenderer"/> draws into: a render attachment of the format the renderer was made for, and its size in pixels.</summary>
/// <param name="Texture">The texture.</param>
/// <param name="Width">Its width in pixels.</param>
/// <param name="Height">Its height in pixels.</param>
[UnstableApi]
public readonly record struct SpriteRenderTarget(TextureHandle Texture, uint Width, uint Height);

/// <summary>A camera for the 2D Renderer: its Component, its world Transform, and its Entity, which orders cameras of the same <see cref="Camera.Order"/>.</summary>
/// <param name="Camera">The Camera Component.</param>
/// <param name="World">The world Transform of its Entity.</param>
/// <param name="Entity">The Entity's value.</param>
[UnstableApi]
public readonly record struct SpriteCameraInput(Camera Camera, WorldTransform World, ulong Entity) : ICameraInput;

/// <summary>What a <see cref="SpriteRenderer"/> recorded for a frame.</summary>
/// <param name="Passes">The render passes: one per camera that had something to draw or clear.</param>
/// <param name="Batches">The batches drawn, one draw call and one page bind each.</param>
/// <param name="Sprites">The sprites drawn, over all cameras.</param>
[UnstableApi]
public readonly record struct SpriteRenderStats(int Passes, int Batches, int Sprites);

/// <summary>
/// The 2D Renderer (ADR 0010): it draws the sprites of a frame through the RHI. For each camera, in increasing <see cref="Camera.Order"/>, it records one render pass that clears the target to
/// the camera's colour when the camera clears and covers the whole target (otherwise it keeps what is there), then draws the camera's batches as instanced quads with straight alpha blending and no
/// depth. All the sprites of a frame go through one storage buffer and each camera's matrix through one uniform buffer at its own dynamic offset, so a frame is a handful of buffer writes whatever the
/// sprite count; atlas pages are bound by bind groups kept between frames. The renderer owns its GPU objects and frees them in <see cref="Dispose"/>.
/// </summary>
[UnstableApi]
public sealed class SpriteRenderer : IDisposable
{
    private const int CameraStride = 256;
    private const int CameraSize = 80;
    private const int LitCameraSize = 112;
    private const int UnusedFramesBeforeEviction = 120;

    private readonly SpriteBatcher _batcher = new();
    private readonly BindGroupLayoutHandle _frameLayout;
    private readonly BindGroupLayoutHandle _pageLayout;
    private readonly PipelineLayoutHandle _pipelineLayout;
    private readonly ShaderModuleHandle _shader;
    private readonly RenderPipelineHandle _pipeline;
    private readonly BindGroupLayoutHandle _litFrameLayout;
    private readonly PipelineLayoutHandle _litPipelineLayout;
    private readonly ShaderModuleHandle _litShader;
    private readonly RenderPipelineHandle _litPipeline;
    private readonly bool _canLight;
    private readonly List<LightInstance> _lights = [];
    private readonly List<HullInstance> _hulls = [];
    private readonly List<Vector4> _edges = [];
    private readonly Dictionary<ISampledPages, PageGroups> _pageGroups = new();
    private readonly List<SpriteCameraInput> _sortedCameras = [];
    private readonly List<Pass> _passes = [];
    private readonly byte[] _cameraBytes = new byte[LitCameraSize];
    private BufferHandle _cameraBuffer;
    private BufferHandle _instanceBuffer;
    private BindGroupHandle _frameGroup;
    private BufferHandle _lightBuffer;
    private BufferHandle _hullBuffer;
    private BufferHandle _edgeBuffer;
    private BindGroupHandle _litFrameGroup;
    private int _cameraCapacity;
    private int _instanceCapacity;
    private int _lightCapacity;
    private int _hullCapacity;
    private int _edgeCapacity;
    private long _frame;
    private bool _disposed;

    /// <summary>Makes a renderer that draws into targets of <paramref name="targetFormat"/>, with the module of <see cref="SpriteShader"/> in whatever format this Device's Backend takes.</summary>
    public SpriteRenderer(Device device, ShaderModuleDescriptor shader, TextureFormat targetFormat)
        : this(device, shader, null, targetFormat)
    {
    }

    /// <summary>
    /// Makes a renderer that can also draw lit frames: <paramref name="litShader"/> is the module of <see cref="LitSpriteShader"/> in the format this Device's Backend takes, or null for a renderer
    /// that fails when it is given a <see cref="SpriteLighting"/>.
    /// </summary>
    public SpriteRenderer(Device device, ShaderModuleDescriptor shader, ShaderModuleDescriptor? litShader, TextureFormat targetFormat)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(shader);
        Device = device;
        TargetFormat = targetFormat;
        _frameLayout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor(
        [
            new BindGroupLayoutEntry(0, ShaderStage.Vertex | ShaderStage.Fragment, BindingKind.UniformBuffer, HasDynamicOffset: true, MinBindingSize: CameraSize),
            new BindGroupLayoutEntry(1, ShaderStage.Vertex, BindingKind.ReadOnlyStorageBuffer),
        ],
            "sprite frame"));
        _pageLayout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor(
        [
            new BindGroupLayoutEntry(0, ShaderStage.Fragment, BindingKind.SampledTexture),
            new BindGroupLayoutEntry(1, ShaderStage.Fragment, BindingKind.Sampler),
        ],
            "sprite page"));
        _pipelineLayout = device.CreatePipelineLayout(new PipelineLayoutDescriptor([_frameLayout, _pageLayout], "sprites"));
        _shader = device.CreateShaderModule(shader);
        _pipeline = device.CreateRenderPipeline(new RenderPipelineDescriptor(_pipelineLayout, new ProgrammableStage(_shader, SpriteShader.VertexEntry))
        {
            Fragment = new ProgrammableStage(_shader, SpriteShader.FragmentEntry),
            ColorFormats = [targetFormat],
            Blend = BlendMode.Alpha,
            Label = "sprites",
        });
        if (litShader is not null)
        {
            _canLight = true;
            _litFrameLayout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor(
            [
                new BindGroupLayoutEntry(0, ShaderStage.Vertex | ShaderStage.Fragment, BindingKind.UniformBuffer, HasDynamicOffset: true, MinBindingSize: LitCameraSize),
                new BindGroupLayoutEntry(1, ShaderStage.Vertex, BindingKind.ReadOnlyStorageBuffer),
                new BindGroupLayoutEntry(2, ShaderStage.Fragment, BindingKind.ReadOnlyStorageBuffer),
                new BindGroupLayoutEntry(3, ShaderStage.Fragment, BindingKind.ReadOnlyStorageBuffer),
                new BindGroupLayoutEntry(4, ShaderStage.Fragment, BindingKind.ReadOnlyStorageBuffer),
            ],
                "lit sprite frame"));
            _litPipelineLayout = device.CreatePipelineLayout(new PipelineLayoutDescriptor([_litFrameLayout, _pageLayout], "lit sprites"));
            _litShader = device.CreateShaderModule(litShader);
            _litPipeline = device.CreateRenderPipeline(new RenderPipelineDescriptor(_litPipelineLayout, new ProgrammableStage(_litShader, LitSpriteShader.VertexEntry))
            {
                Fragment = new ProgrammableStage(_litShader, LitSpriteShader.FragmentEntry),
                ColorFormats = [targetFormat],
                Blend = BlendMode.Alpha,
                Label = "lit sprites",
            });
        }
    }

    /// <summary>
    /// Whether the renderer times the parts of a frame into <see cref="BatchTicks"/> and <see cref="UploadTicks"/>. Off by default, and the clock is then not read: a measurement hook of the
    /// frame-time harness (showcase-demos/18), which nothing in a Game uses.
    /// </summary>
    internal bool MeasureParts { get => _batcher.MeasureParts; set => _batcher.MeasureParts = value; }

    /// <summary>The ticks the last upload took, when <see cref="MeasureParts"/> is on; zero otherwise.</summary>
    internal long UploadTicks { get; private set; }

    /// <summary>The ticks the batcher spent in the cull, the sort and the emit, when <see cref="MeasureParts"/> is on; zero otherwise.</summary>
    internal (long Cull, long Sort, long Emit) BatchTicks => _batcher.Ticks;

    /// <summary>The Device the renderer draws with.</summary>
    public Device Device { get; }

    /// <summary>The format of the targets the renderer draws into.</summary>
    public TextureFormat TargetFormat { get; }

    /// <summary>Whether the renderer was made with a lit shader, so it can draw a frame with a <see cref="SpriteLighting"/>.</summary>
    public bool CanLight => _canLight;

    /// <summary>
    /// Records the draw of <paramref name="sprites"/> as seen by <paramref name="cameras"/> into <paramref name="encoder"/>, and the Queue writes that feed it. The caller finishes and submits the
    /// encoder. A renderer records once into an encoder: the Queue writes of every call land before the encoder runs and each call writes its instances and camera from the start of the same buffers, so a second call into
    /// the same encoder would have the first call's draws read the second's data (put all the cameras of the frame in one call, or use a renderer for each). A camera with an empty viewport is skipped; a camera with a part of the target as its viewport draws only there, but does not clear (the RHI has no scissor, so a partial
    /// clear cannot be made).
    /// </summary>
    public SpriteRenderStats Record(CommandEncoder encoder, in SpriteRenderTarget target, ReadOnlySpan<SpriteCameraInput> cameras, ReadOnlySpan<SpriteCandidate> sprites) =>
        Record(encoder, target, cameras, sprites, default);

    /// <summary>The same with the tile layers of <paramref name="maps"/> drawn among the sprites (see <see cref="SpriteBatcher"/>).</summary>
    public SpriteRenderStats Record(CommandEncoder encoder, in SpriteRenderTarget target, ReadOnlySpan<SpriteCameraInput> cameras, ReadOnlySpan<SpriteCandidate> sprites, ReadOnlySpan<TilemapCandidate> maps) =>
        Record(encoder, target, cameras, sprites, maps, null);

    /// <summary>
    /// The same with <paramref name="lighting"/>: every sprite and tile of the frame is lit by it with the lit shader. A null <paramref name="lighting"/> draws unlit, as the overloads without it do;
    /// the renderer must have been made with a lit shader to take one.
    /// </summary>
    public SpriteRenderStats Record(
        CommandEncoder encoder, in SpriteRenderTarget target, ReadOnlySpan<SpriteCameraInput> cameras, ReadOnlySpan<SpriteCandidate> sprites, ReadOnlySpan<TilemapCandidate> maps,
        SpriteLighting? lighting)
    {
        ArgumentNullException.ThrowIfNull(encoder);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (lighting is not null && !_canLight)
        {
            throw new InvalidOperationException("The renderer was made without a lit shader, so it cannot draw a lit frame.");
        }

        _frame++;

        CameraOrder.Collect(cameras, _sortedCameras);

        // The batcher keeps every camera's quads and batches one after the other (FirstInstance counts from the first quad of all of them), so they go to the GPU from where it built them.
        _passes.Clear();
        _batcher.Reset();
        var total = 0;
        for (var c = 0; c < _sortedCameras.Count; c++)
        {
            var input = _sortedCameras[c];
            var view = SpriteCameraView.Create(input.Camera, input.World, target.Width, target.Height);
            var firstBatch = _batcher.Batches.Count;
            total += _batcher.BuildAppending(view, sprites, maps);
            _passes.Add(new Pass(c, view, firstBatch, _batcher.Batches.Count - firstBatch));
        }

        EnsureCameraStorage(_sortedCameras.Count);
        EnsureInstanceBuffer(total);
        var u0 = MeasureParts ? Stopwatch.GetTimestamp() : 0;
        if (total > 0)
        {
            Device.Queue.WriteBuffer(_instanceBuffer, 0, MemoryMarshal.AsBytes(_batcher.Instances));
        }

        if (MeasureParts)
        {
            UploadTicks = Stopwatch.GetTimestamp() - u0;
        }

        var lit = lighting is not null;
        if (lighting is not null)
        {
            lighting.Pack(_lights, _hulls, _edges);
            EnsureLightBuffers();
            if (_lights.Count > 0)
            {
                Device.Queue.WriteBuffer(_lightBuffer, 0, MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(_lights)));
            }

            if (_hulls.Count > 0)
            {
                Device.Queue.WriteBuffer(_hullBuffer, 0, MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(_hulls)));
                Device.Queue.WriteBuffer(_edgeBuffer, 0, MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(_edges)));
            }
        }

        var drawn = 0;
        var batchesDrawn = 0;
        var passes = 0;
        foreach (var pass in _passes)
        {
            var input = _sortedCameras[pass.Camera];
            var camera = input.Camera;
            var viewport = CameraMath.ViewportPixels(camera, target.Width, target.Height);
            var coversTarget = camera.ViewportX <= 0 && camera.ViewportY <= 0 && camera.ViewportWidth >= 1 && camera.ViewportHeight >= 1;
            var clears = (camera.Flags & CameraFlags.ClearsColor) != 0 && coversTarget;
            if (!clears && pass.BatchCount == 0)
            {
                continue;
            }

            WriteCamera(pass.Camera, pass.View.ViewProjection, viewport, lighting);
            var clearColor = new Color(camera.ClearColor.X, camera.ClearColor.Y, camera.ClearColor.Z, camera.ClearColor.W);
            var encoderPass = encoder.BeginRenderPass(new RenderPassDescriptor(
                [new RenderPassColorAttachment(target.Texture, clears ? LoadOp.Clear : LoadOp.Load, StoreOp.Store, clearColor)],
                Label: "sprites"));
            passes++;
            if (pass.BatchCount > 0)
            {
                encoderPass.SetPipeline(lit ? _litPipeline : _pipeline);
                encoderPass.SetBindGroup(0, lit ? _litFrameGroup : _frameGroup, [(uint)(pass.Camera * CameraStride)]);
                for (var b = 0; b < pass.BatchCount; b++)
                {
                    var batch = _batcher.Batches[pass.FirstBatch + b];
                    encoderPass.SetBindGroup(1, PageGroup(batch.Pages, batch.Page));
                    encoderPass.Draw(6, (uint)batch.InstanceCount, 0, (uint)batch.FirstInstance);
                    drawn += batch.InstanceCount;
                    batchesDrawn++;
                }
            }

            encoderPass.End();
        }

        EvictUnusedPageGroups();
        return new SpriteRenderStats(passes, batchesDrawn, drawn);
    }

    /// <summary>Destroys the renderer's GPU objects. The Device frees them once the frames in flight are done with them.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var groups in _pageGroups.Values)
        {
            groups.Destroy(Device);
        }

        _pageGroups.Clear();
        DestroyFrameResources();
        Device.Destroy(_pipeline);
        Device.Destroy(_shader);
        Device.Destroy(_pipelineLayout);
        if (_canLight)
        {
            Device.Destroy(_litPipeline);
            Device.Destroy(_litShader);
            Device.Destroy(_litPipelineLayout);
            Device.Destroy(_litFrameLayout);
        }

        Device.Destroy(_pageLayout);
        Device.Destroy(_frameLayout);
    }

    private void WriteCamera(int slot, in Matrix4x4 clip, in CameraViewport viewport, SpriteLighting? lighting)
    {
        MemoryMarshal.Write(_cameraBytes.AsSpan(0, 64), in clip);
        var rect = new Vector4(viewport.X, viewport.Y, viewport.X + viewport.Width, viewport.Y + viewport.Height);
        MemoryMarshal.Write(_cameraBytes.AsSpan(64, 16), in rect);
        if (lighting is null)
        {
            Device.Queue.WriteBuffer(_cameraBuffer, (ulong)(slot * CameraStride), _cameraBytes.AsSpan(0, CameraSize));
            return;
        }

        var ambient = new Vector4(lighting.Ambient, 0);
        MemoryMarshal.Write(_cameraBytes.AsSpan(80, 16), in ambient);
        var counts = new CameraCounts((uint)_lights.Count, (uint)_hulls.Count, 0, 0);
        MemoryMarshal.Write(_cameraBytes.AsSpan(96, 16), in counts);
        Device.Queue.WriteBuffer(_cameraBuffer, (ulong)(slot * CameraStride), _cameraBytes);
    }

    private BindGroupHandle PageGroup(ISampledPages atlas, int page)
    {
        if (!_pageGroups.TryGetValue(atlas, out var groups))
        {
            groups = new PageGroups(atlas.PageCount);
            _pageGroups.Add(atlas, groups);
        }

        groups.LastUsed = _frame;
        var group = groups.Groups[page];
        if (group.Value == 0)
        {
            group = Device.CreateBindGroup(new BindGroupDescriptor(
                _pageLayout,
                [BindGroupEntry.ForTexture(0, atlas.PageTexture(page)), BindGroupEntry.ForSampler(1, atlas.Sampler)],
                "sampled page"));
            groups.Groups[page] = group;
        }

        return group;
    }

    private void EvictUnusedPageGroups()
    {
        List<ISampledPages>? stale = null;
        foreach (var (atlas, groups) in _pageGroups)
        {
            if (_frame - groups.LastUsed > UnusedFramesBeforeEviction)
            {
                (stale ??= []).Add(atlas);
            }
        }

        if (stale is null)
        {
            return;
        }

        foreach (var atlas in stale)
        {
            _pageGroups[atlas].Destroy(Device);
            _pageGroups.Remove(atlas);
        }
    }

    private void EnsureCameraStorage(int cameras)
    {
        if (cameras <= _cameraCapacity)
        {
            EnsureFrameGroup();
            return;
        }

        var capacity = Math.Max(4, Math.Max(cameras, _cameraCapacity * 2));
        if (_cameraBuffer.Value != 0)
        {
            Device.Destroy(_cameraBuffer);
        }

        _cameraBuffer = Device.CreateBuffer(new BufferDescriptor((ulong)(capacity * CameraStride), BufferUsage.Uniform | BufferUsage.CopyDst, "sprite cameras"));
        _cameraCapacity = capacity;
        InvalidateFrameGroup();
        EnsureFrameGroup();
    }

    private void EnsureInstanceBuffer(int sprites)
    {
        if (sprites <= _instanceCapacity && _instanceBuffer.Value != 0)
        {
            return;
        }

        var capacity = Math.Max(256, Math.Max(sprites, _instanceCapacity * 2));
        if (_instanceBuffer.Value != 0)
        {
            Device.Destroy(_instanceBuffer);
        }

        _instanceBuffer = Device.CreateBuffer(new BufferDescriptor((ulong)capacity * SpriteInstance.Size, BufferUsage.Storage | BufferUsage.CopyDst, "sprite instances"));
        _instanceCapacity = capacity;
        InvalidateFrameGroup();
        EnsureFrameGroup();
    }

    private void InvalidateFrameGroup()
    {
        if (_frameGroup.Value != 0)
        {
            Device.Destroy(_frameGroup);
            _frameGroup = default;
        }

        if (_litFrameGroup.Value != 0)
        {
            Device.Destroy(_litFrameGroup);
            _litFrameGroup = default;
        }
    }

    private void EnsureFrameGroup()
    {
        if (_frameGroup.Value == 0 && _cameraBuffer.Value != 0 && _instanceBuffer.Value != 0)
        {
            _frameGroup = Device.CreateBindGroup(new BindGroupDescriptor(
                _frameLayout,
                [BindGroupEntry.ForBuffer(0, _cameraBuffer, 0, CameraSize), BindGroupEntry.ForBuffer(1, _instanceBuffer)],
                "sprite frame"));
        }

        if (_canLight && _litFrameGroup.Value == 0 && _cameraBuffer.Value != 0 && _instanceBuffer.Value != 0 && _lightBuffer.Value != 0)
        {
            _litFrameGroup = Device.CreateBindGroup(new BindGroupDescriptor(
                _litFrameLayout,
                [
                    BindGroupEntry.ForBuffer(0, _cameraBuffer, 0, LitCameraSize),
                    BindGroupEntry.ForBuffer(1, _instanceBuffer),
                    BindGroupEntry.ForBuffer(2, _lightBuffer),
                    BindGroupEntry.ForBuffer(3, _hullBuffer),
                    BindGroupEntry.ForBuffer(4, _edgeBuffer),
                ],
                "lit sprite frame"));
        }
    }

    // The light buffers always hold at least one element, because a binding may not be empty; the shader reads only as many as the camera's counts say.
    private void EnsureLightBuffers()
    {
        var grown = false;
        grown |= EnsureStorage(ref _lightBuffer, ref _lightCapacity, _lights.Count, LightInstance.Size, "sprite lights");
        grown |= EnsureStorage(ref _hullBuffer, ref _hullCapacity, _hulls.Count, HullInstance.Size, "sprite hulls");
        grown |= EnsureStorage(ref _edgeBuffer, ref _edgeCapacity, _edges.Count, 16, "sprite hull edges");
        if (grown)
        {
            if (_litFrameGroup.Value != 0)
            {
                Device.Destroy(_litFrameGroup);
                _litFrameGroup = default;
            }
        }

        EnsureFrameGroup();
    }

    private bool EnsureStorage(ref BufferHandle buffer, ref int capacity, int count, int stride, string label)
    {
        if (buffer.Value != 0 && count <= capacity)
        {
            return false;
        }

        var wanted = Math.Max(4, Math.Max(count, capacity * 2));
        if (buffer.Value != 0)
        {
            Device.Destroy(buffer);
        }

        buffer = Device.CreateBuffer(new BufferDescriptor((ulong)wanted * (ulong)stride, BufferUsage.Storage | BufferUsage.CopyDst, label));
        capacity = wanted;
        return true;
    }

    private void DestroyFrameResources()
    {
        InvalidateFrameGroup();
        if (_cameraBuffer.Value != 0)
        {
            Device.Destroy(_cameraBuffer);
            _cameraBuffer = default;
        }

        if (_instanceBuffer.Value != 0)
        {
            Device.Destroy(_instanceBuffer);
            _instanceBuffer = default;
        }

        DestroyStorage(ref _lightBuffer, ref _lightCapacity);
        DestroyStorage(ref _hullBuffer, ref _hullCapacity);
        DestroyStorage(ref _edgeBuffer, ref _edgeCapacity);
    }

    private void DestroyStorage(ref BufferHandle buffer, ref int capacity)
    {
        if (buffer.Value != 0)
        {
            Device.Destroy(buffer);
            buffer = default;
        }

        capacity = 0;
    }

    private readonly record struct CameraCounts(uint Lights, uint Hulls, uint Reserved0, uint Reserved1);

    private readonly record struct Pass(int Camera, SpriteCameraView View, int FirstBatch, int BatchCount);

    private sealed class PageGroups(int pages)
    {
        public BindGroupHandle[] Groups { get; } = new BindGroupHandle[pages];

        public long LastUsed { get; set; }

        public void Destroy(Device device)
        {
            foreach (var group in Groups)
            {
                if (group.Value != 0)
                {
                    device.Destroy(group);
                }
            }
        }
    }
}
