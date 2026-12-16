using System;
using System.Collections.Generic;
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
public readonly record struct SpriteCameraInput(Camera Camera, WorldTransform World, ulong Entity);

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
    private const int UnusedFramesBeforeEviction = 120;

    private readonly SpriteBatcher _batcher = new();
    private readonly BindGroupLayoutHandle _frameLayout;
    private readonly BindGroupLayoutHandle _pageLayout;
    private readonly PipelineLayoutHandle _pipelineLayout;
    private readonly ShaderModuleHandle _shader;
    private readonly RenderPipelineHandle _pipeline;
    private readonly Dictionary<ISampledPages, PageGroups> _pageGroups = new();
    private readonly List<SpriteCameraInput> _sortedCameras = [];
    private readonly List<Pass> _passes = [];
    private readonly List<SpriteBatch> _batches = [];
    private readonly byte[] _cameraBytes = new byte[CameraSize];
    private SpriteInstance[] _instances = new SpriteInstance[256];
    private BufferHandle _cameraBuffer;
    private BufferHandle _instanceBuffer;
    private BindGroupHandle _frameGroup;
    private int _cameraCapacity;
    private int _instanceCapacity;
    private long _frame;
    private bool _disposed;

    /// <summary>Makes a renderer that draws into targets of <paramref name="targetFormat"/>, with the module of <see cref="SpriteShader"/> in whatever format this Device's Backend takes.</summary>
    public SpriteRenderer(Device device, ShaderModuleDescriptor shader, TextureFormat targetFormat)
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
    }

    /// <summary>The Device the renderer draws with.</summary>
    public Device Device { get; }

    /// <summary>The format of the targets the renderer draws into.</summary>
    public TextureFormat TargetFormat { get; }

    /// <summary>
    /// Records the draw of <paramref name="sprites"/> as seen by <paramref name="cameras"/> into <paramref name="encoder"/>, and the Queue writes that feed it. The caller finishes and submits the
    /// encoder. A camera with an empty viewport is skipped; a camera with a part of the target as its viewport draws only there, but does not clear (the RHI has no scissor, so a partial
    /// clear cannot be made).
    /// </summary>
    public SpriteRenderStats Record(CommandEncoder encoder, in SpriteRenderTarget target, ReadOnlySpan<SpriteCameraInput> cameras, ReadOnlySpan<SpriteCandidate> sprites) =>
        Record(encoder, target, cameras, sprites, default);

    /// <summary>The same with the tile layers of <paramref name="maps"/> drawn among the sprites (see <see cref="SpriteBatcher"/>).</summary>
    public SpriteRenderStats Record(CommandEncoder encoder, in SpriteRenderTarget target, ReadOnlySpan<SpriteCameraInput> cameras, ReadOnlySpan<SpriteCandidate> sprites, ReadOnlySpan<TilemapCandidate> maps)
    {
        ArgumentNullException.ThrowIfNull(encoder);
        ObjectDisposedException.ThrowIf(_disposed, this);
        _frame++;

        _sortedCameras.Clear();
        foreach (var camera in cameras)
        {
            if (camera.Camera.ViewportWidth > 0 && camera.Camera.ViewportHeight > 0)
            {
                _sortedCameras.Add(camera);
            }
        }

        // Insertion sort keeps equal orders in the order given and allocates nothing; cameras are few.
        for (var i = 1; i < _sortedCameras.Count; i++)
        {
            var item = _sortedCameras[i];
            var j = i - 1;
            while (j >= 0 && Compare(_sortedCameras[j], item) > 0)
            {
                _sortedCameras[j + 1] = _sortedCameras[j];
                j--;
            }

            _sortedCameras[j + 1] = item;
        }

        _passes.Clear();
        _batches.Clear();
        var total = 0;
        for (var c = 0; c < _sortedCameras.Count; c++)
        {
            var input = _sortedCameras[c];
            var view = SpriteCameraView.Create(input.Camera, input.World, target.Width, target.Height);
            var count = _batcher.Build(view, sprites, maps);
            EnsureInstanceStorage(total + count);
            _batcher.Instances.CopyTo(_instances.AsSpan(total));
            var firstBatch = _batches.Count;
            foreach (var batch in _batcher.Batches)
            {
                _batches.Add(batch with { FirstInstance = batch.FirstInstance + total });
            }

            _passes.Add(new Pass(c, view, firstBatch, _batches.Count - firstBatch));
            total += count;
        }

        EnsureCameraStorage(_sortedCameras.Count);
        EnsureInstanceBuffer(total);
        if (total > 0)
        {
            Device.Queue.WriteBuffer(_instanceBuffer, 0, MemoryMarshal.AsBytes(_instances.AsSpan(0, total)));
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

            WriteCamera(pass.Camera, pass.View.ViewProjection, viewport);
            var clearColor = new Color(camera.ClearColor.X, camera.ClearColor.Y, camera.ClearColor.Z, camera.ClearColor.W);
            var encoderPass = encoder.BeginRenderPass(new RenderPassDescriptor(
                [new RenderPassColorAttachment(target.Texture, clears ? LoadOp.Clear : LoadOp.Load, StoreOp.Store, clearColor)],
                Label: "sprites"));
            passes++;
            if (pass.BatchCount > 0)
            {
                encoderPass.SetPipeline(_pipeline);
                encoderPass.SetBindGroup(0, _frameGroup, [(uint)(pass.Camera * CameraStride)]);
                for (var b = 0; b < pass.BatchCount; b++)
                {
                    var batch = _batches[pass.FirstBatch + b];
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
        Device.Destroy(_pageLayout);
        Device.Destroy(_frameLayout);
    }

    private static int Compare(in SpriteCameraInput a, in SpriteCameraInput b)
    {
        var order = a.Camera.Order.CompareTo(b.Camera.Order);
        return order != 0 ? order : a.Entity.CompareTo(b.Entity);
    }

    private void WriteCamera(int slot, in Matrix4x4 clip, in CameraViewport viewport)
    {
        MemoryMarshal.Write(_cameraBytes.AsSpan(0, 64), in clip);
        var rect = new Vector4(viewport.X, viewport.Y, viewport.X + viewport.Width, viewport.Y + viewport.Height);
        MemoryMarshal.Write(_cameraBytes.AsSpan(64, 16), in rect);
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

    private void EnsureInstanceStorage(int count)
    {
        if (_instances.Length < count)
        {
            Array.Resize(ref _instances, Math.Max(count, _instances.Length * 2));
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
    }

    private void EnsureFrameGroup()
    {
        if (_frameGroup.Value != 0 || _cameraBuffer.Value == 0 || _instanceBuffer.Value == 0)
        {
            return;
        }

        _frameGroup = Device.CreateBindGroup(new BindGroupDescriptor(
            _frameLayout,
            [BindGroupEntry.ForBuffer(0, _cameraBuffer, 0, CameraSize), BindGroupEntry.ForBuffer(1, _instanceBuffer)],
            "sprite frame"));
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
    }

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
